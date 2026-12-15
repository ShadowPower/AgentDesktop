using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

// Zero-dependency Model Context Protocol (MCP) server over stdio (JSON-RPC 2.0).
// Connects to DesktopManager per tool call so CLI commands can interleave while
// the child worker stays alive for UIA target IDs and held keys.
internal static class McpServer
{
    private const string DefaultProtocolVersion = "2025-03-26";

    private static Dictionary<string, object> Prop(string type, string description)
    {
        return new Dictionary<string, object> { { "type", type }, { "description", description } };
    }

    private static Dictionary<string, object> EnumProp(string type, string description, params string[] values)
    {
        return new Dictionary<string, object> { { "type", type }, { "description", description }, { "enum", values } };
    }

    private static Dictionary<string, object> ArrayProp(string itemType, string description)
    {
        return new Dictionary<string, object> {
            { "type", "array" },
            { "description", description },
            { "items", new Dictionary<string, object> { { "type", itemType } } }
        };
    }

    private static Dictionary<string, object> Schema(Dictionary<string, object> properties, params string[] required)
    {
        var schema = new Dictionary<string, object> {
            { "type", "object" },
            { "properties", properties }
        };
        if (required != null && required.Length > 0) schema["required"] = required;
        return schema;
    }

    private static void AddGuards(Dictionary<string, object> props, bool withCoordSpace)
    {
        props["session"] = Prop("integer", "Optional child session ID guard from desktop_info.");
        props["pid"] = Prop("integer", "Optional foreground PID guard from desktop_info.");
        if (withCoordSpace)
            props["coordSpace"] = EnumProp("string", "Coordinate space: pixel (physical pixels, default) or norm1000 (0..1000 normalized grid).", "pixel", "norm1000");
    }

    private static object Tool(string name, string description, Dictionary<string, object> inputSchema)
    {
        return new Dictionary<string, object> {
            { "name", name },
            { "description", description },
            { "inputSchema", inputSchema }
        };
    }

    internal static object[] BuildTools()
    {
        var infoProps = new Dictionary<string, object>();
        AddGuards(infoProps, false);

        var shotProps = new Dictionary<string, object> {
            { "region", ArrayProp("integer", "Optional crop region [x, y, width, height].") },
            { "maxWidth", Prop("integer", "Optional maximum output image width (64..4096). Downscales proportionally.") },
            { "maxHeight", Prop("integer", "Optional maximum output image height (64..4096). Downscales proportionally.") }
        };
        AddGuards(shotProps, true);

        var observeProps = new Dictionary<string, object> {
            { "desktop", Prop("boolean", "Inspect entire desktop (taskbar, menus, dialogs) instead of only the foreground window.") },
            { "role", Prop("string", "Optional UIA ControlType role filter such as Button, Edit, TabItem.") },
            { "maxNodes", Prop("integer", "Maximum UIA nodes to visit (1..1000, default 400).") },
            { "region", ArrayProp("integer", "Optional screenshot crop region [x, y, width, height].") },
            { "maxWidth", Prop("integer", "Optional maximum PNG width (64..4096).") },
            { "maxHeight", Prop("integer", "Optional maximum PNG height (64..4096).") }
        };
        AddGuards(observeProps, true);

        var treeProps = new Dictionary<string, object> {
            { "name", Prop("string", "Optional case-insensitive substring filter on element name.") },
            { "role", Prop("string", "Optional UIA ControlType role filter.") },
            { "desktop", Prop("boolean", "Inspect all windows instead of only the foreground window.") },
            { "maxNodes", Prop("integer", "Maximum UIA nodes to visit (1..1000, default 400).") },
            { "x", Prop("integer", "If both x and y are provided, inspect the single element at that point.") },
            { "y", Prop("integer", "If both x and y are provided, inspect the single element at that point.") }
        };
        AddGuards(treeProps, true);

        var controlProps = new Dictionary<string, object> {
            { "id", Prop("string", "Element id from desktop_observe or desktop_tree.") },
            { "action", EnumProp("string", "Action to perform on the verified element.", "click", "double", "right", "focus", "type") },
            { "text", Prop("string", "Text to type when action is type (1..4096 UTF-16 units).") },
            { "clear", Prop("boolean", "Select all and clear before typing when action is type.") }
        };
        AddGuards(controlProps, false);

        var clickProps = new Dictionary<string, object> {
            { "action", EnumProp("string", "Mouse action (default click).", "click", "double", "triple", "right", "middle", "move", "move_by", "press", "lift") },
            { "x", Prop("integer", "Target X coordinate.") },
            { "y", Prop("integer", "Target Y coordinate.") },
            { "coordinate", ArrayProp("integer", "Alternative [x, y] coordinate pair.") },
            { "dx", Prop("integer", "Relative X delta for move_by (-32767..32767).") },
            { "dy", Prop("integer", "Relative Y delta for move_by (-32767..32767).") },
            { "button", EnumProp("string", "Mouse button for click/press/lift.", "left", "right", "middle") },
            { "count", Prop("integer", "Click count (1..3) when action is click.") },
            { "modifiers", ArrayProp("string", "Optional modifier keys held during click, e.g. [\"Ctrl\"].") }
        };
        AddGuards(clickProps, true);

        var dragProps = new Dictionary<string, object> {
            { "x", Prop("integer", "Start X coordinate.") },
            { "y", Prop("integer", "Start Y coordinate.") },
            { "endX", Prop("integer", "End X coordinate.") },
            { "endY", Prop("integer", "End Y coordinate.") },
            { "path", ArrayProp("object", "Alternative multi-point path [{\"x\":..,\"y\":..}, ...].") },
            { "button", EnumProp("string", "Mouse button to hold during drag (default left).", "left", "right", "middle") }
        };
        AddGuards(dragProps, true);

        var scrollProps = new Dictionary<string, object> {
            { "x", Prop("integer", "Target X coordinate.") },
            { "y", Prop("integer", "Target Y coordinate.") },
            { "coordinate", ArrayProp("integer", "Alternative [x, y] coordinate pair.") },
            { "direction", EnumProp("string", "Scroll direction.", "up", "down", "left", "right") },
            { "amount", Prop("integer", "Scroll notches when direction is specified (default 3, 1 notch = 120 units).") },
            { "delta", Prop("integer", "Raw vertical wheel delta (positive up, negative down, -12000..12000).") },
            { "deltaX", Prop("integer", "Raw horizontal wheel delta (positive right, negative left, -12000..12000).") }
        };
        AddGuards(scrollProps, true);

        var keyProps = new Dictionary<string, object> {
            { "action", EnumProp("string", "Keyboard action.", "text", "key", "keydown", "keyup", "hold", "scan", "release") },
            { "text", Prop("string", "Unicode text to type when action is text (1..4096 chars).") },
            { "keys", ArrayProp("string", "Key names or chords (e.g. [\"Ctrl+C\"] or [\"Ctrl\", \"Shift\", \"S\"]). Accepts Windows, Web (ArrowDown), and X11 (Page_Down, Control_L, Super) names.") },
            { "duration", Prop("integer", "Hold duration in ms for hold/scan (1..10000).") }
        };
        AddGuards(keyProps, false);

        var batchProps = new Dictionary<string, object> {
            { "actions", ArrayProp("object", "1 to 16 desktop action objects executed in order (stops on first error). Each object uses either AgentDesktop op fields or computer action fields.") },
            { "screenshot", Prop("boolean", "Capture and return a PNG screenshot after all actions succeed.") },
            { "observe", Prop("boolean", "Capture PNG and UIA tree after all actions succeed.") },
            { "desktop", Prop("boolean", "Include all desktop windows when observe is true.") },
            { "maxWidth", Prop("integer", "Optional maximum PNG width when screenshot or observe is true.") },
            { "maxHeight", Prop("integer", "Optional maximum PNG height when screenshot or observe is true.") }
        };
        AddGuards(batchProps, true);

        var computerProps = new Dictionary<string, object> {
            { "action", EnumProp("string", "Unified computer-use action name (OpenAI/Anthropic/Gemini compatible).",
                "screenshot", "zoom", "cursor_position", "click", "left_click", "double_click", "triple_click",
                "right_click", "middle_click", "move", "mouse_move", "left_mouse_down", "left_mouse_up",
                "drag", "left_click_drag", "scroll", "type", "keypress", "key", "hold_key", "key_down", "key_up", "wait") },
            { "actions", ArrayProp("object", "Optional batch of computer action objects (OpenAI Responses style).") },
            { "x", Prop("integer", "X coordinate.") },
            { "y", Prop("integer", "Y coordinate.") },
            { "endX", Prop("integer", "End X coordinate for drag.") },
            { "endY", Prop("integer", "End Y coordinate for drag.") },
            { "coordinate", ArrayProp("integer", "Anthropic-style [x, y] coordinate.") },
            { "start_coordinate", ArrayProp("integer", "Anthropic-style [x, y] drag start coordinate.") },
            { "path", ArrayProp("object", "OpenAI-style drag path [{\"x\":..,\"y\":..}, ...].") },
            { "region", ArrayProp("integer", "Region for zoom [x1, y1, x2, y2] or screenshot [x, y, width, height].") },
            { "button", EnumProp("string", "Mouse button.", "left", "right", "middle") },
            { "modifiers", ArrayProp("string", "Modifier keys held during click.") },
            { "keys", ArrayProp("string", "Key names or chords.") },
            { "text", Prop("string", "Text for type or key name.") },
            { "direction", EnumProp("string", "Scroll direction.", "up", "down", "left", "right") },
            { "amount", Prop("integer", "Scroll notches.") },
            { "delta", Prop("integer", "Raw vertical scroll delta.") },
            { "deltaX", Prop("integer", "Raw horizontal scroll delta.") },
            { "duration", Prop("integer", "Duration in ms for wait or hold_key (0..10000).") },
            { "maxWidth", Prop("integer", "Optional max output width for screenshot/zoom.") },
            { "maxHeight", Prop("integer", "Optional max output height for screenshot/zoom.") },
            { "screenshot", Prop("boolean", "Return a screenshot after actions[] batch completes.") }
        };
        AddGuards(computerProps, true);

        var runProps = new Dictionary<string, object> {
            { "program", Prop("string", "Executable name (e.g. notepad.exe, msedge.exe) or absolute path.") },
            { "args", ArrayProp("string", "Optional argument list passed directly without shell expansion.") }
        };
        AddGuards(runProps, false);

        var windowsProps = new Dictionary<string, object> {
            { "action", EnumProp("string", "Window/wait action (default list).", "list", "focus", "wait", "sleep") },
            { "hwnd", Prop("integer", "Window handle from list when action is focus.") },
            { "process", Prop("string", "Process name without .exe when action is wait.") },
            { "timeout", Prop("integer", "Milliseconds to wait (0..10000) for wait or sleep.") }
        };
        AddGuards(windowsProps, false);

        var clipboardProps = new Dictionary<string, object> {
            { "text", Prop("string", "If provided, writes UTF-16 text to the child desktop clipboard (max 8192 chars).") },
            { "clear", Prop("boolean", "If true, clears the child desktop clipboard.") }
        };
        AddGuards(clipboardProps, false);

        var pixelProps = new Dictionary<string, object> {
            { "action", EnumProp("string", "Pixel operation.", "sample", "find_color", "wait_pixel") },
            { "x", Prop("integer", "Pixel X coordinate for sample or wait_pixel.") },
            { "y", Prop("integer", "Pixel Y coordinate for sample or wait_pixel.") },
            { "rgb", Prop("string", "Six hex RGB digits without #, e.g. 27D8A0.") },
            { "tolerance", Prop("integer", "Per-channel tolerance 0..255 (default 0).") },
            { "region", ArrayProp("integer", "Optional search region [x, y, width, height] for find_color.") },
            { "timeout", Prop("integer", "Timeout in ms for wait_pixel (0..10000, default 3000).") }
        };
        AddGuards(pixelProps, true);

        return new[] {
            Tool("desktop_computer", "Unified computer-use tool compatible with OpenAI, Anthropic, and Gemini action schemas. Supports single actions and actions[] batches on the isolated Windows background desktop.", Schema(computerProps)),
            Tool("desktop_info", "Read child desktop dimensions, session ID, mouse position, foreground process/PID, and elevation/inputRestricted status.", Schema(infoProps)),
            Tool("desktop_screenshot", "Capture the child desktop (full screen or cropped region) and return the PNG image directly.", Schema(shotProps)),
            Tool("desktop_observe", "Capture a PNG screenshot and UI Automation control tree together, including element IDs, roles, names, values, checked/selected/focused states, and coordinates.", Schema(observeProps)),
            Tool("desktop_tree", "Read or search the UI Automation control tree, or inspect the element at (x, y) without capturing a PNG.", Schema(treeProps)),
            Tool("desktop_control", "Click, double-click, right-click, focus, or type into a verified UI Automation element ID from desktop_observe/desktop_tree.", Schema(controlProps, "id")),
            Tool("desktop_click", "Perform mouse click, double/triple/right/middle click, move, relative move_by, press, or lift.", Schema(clickProps)),
            Tool("desktop_drag", "Drag the mouse between two coordinates or along a multi-point path.", Schema(dragProps)),
            Tool("desktop_scroll", "Scroll vertically or horizontally at (x, y) using direction/amount or raw wheel deltas.", Schema(scrollProps)),
            Tool("desktop_keyboard", "Type Unicode text, send key chords, hold/release keys, send hardware scan codes, or release all held inputs.", Schema(keyProps, "action")),
            Tool("desktop_batch", "Execute 1 to 16 desktop actions in sequence with optional final screenshot or observation.", Schema(batchProps, "actions")),
            Tool("desktop_run", "Launch a program on the child desktop with separate arguments and no shell expansion.", Schema(runProps, "program")),
            Tool("desktop_windows", "List top-level windows, focus a window by hwnd, wait for a foreground process, or sleep for a duration.", Schema(windowsProps)),
            Tool("desktop_clipboard", "Read, write, or clear the isolated child desktop clipboard without affecting the parent desktop.", Schema(clipboardProps)),
            Tool("desktop_pixel", "Sample one pixel, locate a color in the screen/region, or wait for a pixel color change (for canvases and fullscreen apps).", Schema(pixelProps, "action"))
        };
    }

    private static void CopyIfPresent(Dictionary<string, object> src, Dictionary<string, object> dst, params string[] keys)
    {
        foreach (string key in keys)
        {
            object val;
            if (src.TryGetValue(key, out val) && val != null) dst[key] = val;
        }
    }

    private static string GetString(Dictionary<string, object> args, string key, string fallback = null)
    {
        object val;
        if (args != null && args.TryGetValue(key, out val) && val is string) return (string)val;
        return fallback;
    }

    private static Dictionary<string, object> TranslateToolCall(string name, Dictionary<string, object> args, string defaultCoordSpace)
    {
        args = args ?? new Dictionary<string, object>();
        var req = new Dictionary<string, object>();
        CopyIfPresent(args, req, "session", "pid");

        bool usesCoords = false;
        switch (name)
        {
            case "desktop_info":
                req["op"] = "info";
                break;
            case "desktop_screenshot":
                req["op"] = "screenshot";
                CopyIfPresent(args, req, "x", "y", "width", "height", "region", "maxWidth", "maxHeight", "coordSpace");
                usesCoords = true;
                break;
            case "desktop_observe":
                req["op"] = "observe";
                CopyIfPresent(args, req, "desktop", "role", "maxNodes", "x", "y", "width", "height", "region", "maxWidth", "maxHeight", "coordSpace");
                usesCoords = true;
                break;
            case "desktop_tree":
                if (args.ContainsKey("x") && args["x"] != null && args.ContainsKey("y") && args["y"] != null)
                {
                    req["op"] = "inspect";
                    CopyIfPresent(args, req, "x", "y", "coordSpace");
                    usesCoords = true;
                }
                else if (args.ContainsKey("name") && args["name"] != null)
                {
                    req["op"] = "find";
                    CopyIfPresent(args, req, "name", "desktop", "role", "maxNodes");
                }
                else
                {
                    req["op"] = "tree";
                    CopyIfPresent(args, req, "desktop", "role", "maxNodes");
                }
                break;
            case "desktop_control":
                {
                    string action = (GetString(args, "action", "click") ?? "click").ToLowerInvariant();
                    switch (action)
                    {
                        case "click": req["op"] = "click-id"; break;
                        case "double": req["op"] = "double-id"; break;
                        case "right": req["op"] = "right-id"; break;
                        case "focus": req["op"] = "focus-id"; break;
                        case "type":
                            req["op"] = "type-id";
                            CopyIfPresent(args, req, "text", "clear");
                            break;
                        default: throw new ArgumentException(Strings.ErrorOperation);
                    }
                    CopyIfPresent(args, req, "id");
                    break;
                }
            case "desktop_click":
                {
                    string action = (GetString(args, "action", "click") ?? "click").ToLowerInvariant();
                    switch (action)
                    {
                        case "click":
                            req["op"] = "click";
                            CopyIfPresent(args, req, "x", "y", "coordinate", "button", "count", "modifiers", "coordSpace");
                            usesCoords = true;
                            break;
                        case "double":
                        case "triple":
                        case "right":
                        case "middle":
                            req["op"] = action;
                            CopyIfPresent(args, req, "x", "y", "coordinate", "modifiers", "coordSpace");
                            usesCoords = true;
                            break;
                        case "move":
                            req["op"] = "move";
                            CopyIfPresent(args, req, "x", "y", "coordinate", "coordSpace");
                            usesCoords = true;
                            break;
                        case "move_by":
                        case "move-by":
                            req["op"] = "move-by";
                            CopyIfPresent(args, req, "dx", "dy");
                            break;
                        case "press":
                        case "lift":
                            req["op"] = action;
                            req["button"] = GetString(args, "button", "left");
                            CopyIfPresent(args, req, "x", "y", "coordinate", "coordSpace");
                            usesCoords = true;
                            break;
                        default: throw new ArgumentException(Strings.ErrorOperation);
                    }
                    break;
                }
            case "desktop_drag":
                req["op"] = "drag";
                CopyIfPresent(args, req, "x", "y", "endX", "endY", "path", "coordinate", "startCoordinate", "start_coordinate", "button", "coordSpace");
                usesCoords = true;
                break;
            case "desktop_scroll":
                req["op"] = "scroll";
                CopyIfPresent(args, req, "x", "y", "coordinate", "delta", "deltaX", "dx", "dy", "scrollX", "scrollY", "scroll_x", "scroll_y",
                    "direction", "scroll_direction", "amount", "scroll_amount", "coordSpace");
                usesCoords = true;
                break;
            case "desktop_keyboard":
                {
                    string action = (GetString(args, "action", "") ?? "").ToLowerInvariant();
                    switch (action)
                    {
                        case "text":
                        case "type":
                            req["op"] = "text";
                            CopyIfPresent(args, req, "text");
                            break;
                        case "key":
                        case "keypress":
                        case "hotkey":
                            req["op"] = "key";
                            CopyIfPresent(args, req, "keys", "name");
                            break;
                        case "keydown":
                        case "keyup":
                            req["op"] = action;
                            CopyIfPresent(args, req, "keys", "name");
                            break;
                        case "hold":
                        case "scan":
                            req["op"] = action;
                            CopyIfPresent(args, req, "keys", "name", "duration", "timeout");
                            break;
                        case "release":
                            req["op"] = "release";
                            break;
                        default: throw new ArgumentException(Strings.ErrorOperation);
                    }
                    break;
                }
            case "desktop_batch":
                req["op"] = "batch";
                CopyIfPresent(args, req, "actions", "screenshot", "observe", "desktop", "role", "maxNodes", "maxWidth", "maxHeight", "coordSpace");
                usesCoords = true;
                break;
            case "desktop_computer":
                req["op"] = "computer";
                CopyIfPresent(args, req, "action", "actions", "x", "y", "endX", "endY", "width", "height",
                    "coordinate", "startCoordinate", "start_coordinate", "path", "region", "button", "count",
                    "modifiers", "keys", "name", "text", "delta", "deltaX", "dx", "dy", "scrollX", "scrollY",
                    "scroll_x", "scroll_y", "direction", "scroll_direction", "amount", "scroll_amount",
                    "duration", "timeout", "maxWidth", "maxHeight", "maxNodes", "role", "observe", "screenshot",
                    "desktop", "coordSpace", "coord_space");
                usesCoords = true;
                break;
            case "desktop_run":
                req["op"] = "run";
                CopyIfPresent(args, req, "program", "args");
                break;
            case "desktop_windows":
                {
                    string action = (GetString(args, "action", "list") ?? "list").ToLowerInvariant();
                    switch (action)
                    {
                        case "list": req["op"] = "windows"; break;
                        case "focus":
                            req["op"] = "focus";
                            CopyIfPresent(args, req, "hwnd");
                            break;
                        case "wait":
                            req["op"] = "wait";
                            {
                                object proc;
                                if (args.TryGetValue("process", out proc) && proc != null) req["name"] = proc;
                                else CopyIfPresent(args, req, "name");
                            }
                            CopyIfPresent(args, req, "timeout", "duration");
                            break;
                        case "sleep":
                            req["op"] = "sleep";
                            {
                                object val;
                                if (args.TryGetValue("timeout", out val) && val != null) req["duration"] = val;
                                else if (args.TryGetValue("duration", out val) && val != null) req["duration"] = val;
                                else req["duration"] = 1000;
                            }
                            break;
                        default: throw new ArgumentException(Strings.ErrorOperation);
                    }
                    break;
                }
            case "desktop_clipboard":
                req["op"] = "clipboard";
                CopyIfPresent(args, req, "text", "clear");
                break;
            case "desktop_pixel":
                {
                    string action = (GetString(args, "action", "sample") ?? "sample").ToLowerInvariant();
                    switch (action)
                    {
                        case "sample":
                        case "pixel":
                            req["op"] = "pixel";
                            CopyIfPresent(args, req, "x", "y", "coordinate", "coordSpace");
                            usesCoords = true;
                            break;
                        case "find_color":
                        case "find-color":
                            req["op"] = "find-color";
                            CopyIfPresent(args, req, "rgb", "tolerance", "x", "y", "width", "height", "region", "coordSpace");
                            usesCoords = true;
                            break;
                        case "wait_pixel":
                        case "wait-pixel":
                            req["op"] = "wait-pixel";
                            CopyIfPresent(args, req, "x", "y", "coordinate", "rgb", "tolerance", "timeout", "duration", "coordSpace");
                            usesCoords = true;
                            break;
                        default: throw new ArgumentException(Strings.ErrorOperation);
                    }
                    break;
                }
            default:
                throw new ArgumentException(Strings.UnknownCommand(name));
        }

        if (usesCoords && !string.IsNullOrEmpty(defaultCoordSpace) &&
            !req.ContainsKey("coordSpace") && !req.ContainsKey("coord_space"))
            req["coordSpace"] = defaultCoordSpace;

        return req;
    }

    private static object JsonRpcResult(object id, object result)
    {
        return new Dictionary<string, object> {
            { "jsonrpc", "2.0" },
            { "id", id },
            { "result", result }
        };
    }

    private static object JsonRpcError(object id, int code, string message)
    {
        return new Dictionary<string, object> {
            { "jsonrpc", "2.0" },
            { "id", id },
            { "error", new Dictionary<string, object> { { "code", code }, { "message", message } } }
        };
    }

    private static object HandleToolCall(Dictionary<string, object> parameters, string defaultCoordSpace)
    {
        try
        {
            string name = GetString(parameters, "name");
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException(Strings.ErrorOperation);
            object rawArgs;
            Dictionary<string, object> args = parameters != null && parameters.TryGetValue("arguments", out rawArgs)
                ? rawArgs as Dictionary<string, object> : null;
            Dictionary<string, object> request = TranslateToolCall(name, args, defaultCoordSpace);
            if (!Catalog.ValidRequest(request))
                throw new ArgumentException(Strings.ErrorAgent);
            Dictionary<string, object> reply = Commands.Send(request);
            bool ok = reply.ContainsKey("ok") && true.Equals(reply["ok"]);
            var images = new List<string>();
            object topPng;
            if (reply.TryGetValue("png", out topPng))
            {
                if (ok && topPng is string && ((string)topPng).Length > 0)
                    images.Add((string)topPng);
                reply.Remove("png");
            }
            object rawResults;
            if (reply.TryGetValue("results", out rawResults) && rawResults is IList)
            {
                foreach (object item in (IList)rawResults)
                {
                    var stepDict = item as IDictionary<string, object>;
                    object stepPng;
                    if (stepDict != null && stepDict.TryGetValue("png", out stepPng))
                    {
                        if (stepPng is string && ((string)stepPng).Length > 0)
                            images.Add((string)stepPng);
                        stepDict.Remove("png");
                    }
                }
            }
            var content = new List<object> {
                new Dictionary<string, object> { { "type", "text" }, { "text", Link.Encode(reply) } }
            };
            foreach (string png in images)
            {
                content.Add(new Dictionary<string, object> {
                    { "type", "image" },
                    { "data", png },
                    { "mimeType", "image/png" }
                });
            }
            return new Dictionary<string, object> {
                { "content", content.ToArray() },
                { "isError", !ok }
            };
        }
        catch (Exception ex)
        {
            var errPayload = Link.Encode(new { ok = false, code = "mcp_error", error = ex.Message });
            return new Dictionary<string, object> {
                { "content", new object[] { new Dictionary<string, object> { { "type", "text" }, { "text", errPayload } } } },
                { "isError", true }
            };
        }
    }

    internal static object HandleMessage(Dictionary<string, object> message, string defaultCoordSpace)
    {
        if (message == null) return JsonRpcError(null, -32600, "Invalid Request");
        bool hasId = message.ContainsKey("id");
        object id = hasId ? message["id"] : null;
        string method = GetString(message, "method");
        if (string.IsNullOrEmpty(method))
            return hasId ? JsonRpcError(id, -32600, "Invalid Request") : null;

        object rawParams;
        Dictionary<string, object> parameters = message.TryGetValue("params", out rawParams)
            ? rawParams as Dictionary<string, object> : null;

        if (!hasId)
        {
            // JSON-RPC notifications (e.g. notifications/initialized) receive no response.
            return null;
        }

        switch (method)
        {
            case "initialize":
                {
                    string version = typeof(McpServer).Assembly.GetName().Version.ToString(3);
                    string protocol = GetString(parameters, "protocolVersion", DefaultProtocolVersion);
                    if (string.IsNullOrEmpty(protocol)) protocol = DefaultProtocolVersion;
                    string coordNote = string.IsNullOrEmpty(defaultCoordSpace) ? "pixel" : defaultCoordSpace;
                    return JsonRpcResult(id, new Dictionary<string, object> {
                        { "protocolVersion", protocol },
                        { "capabilities", new Dictionary<string, object> { { "tools", new Dictionary<string, object>() } } },
                        { "serverInfo", new Dictionary<string, object> { { "name", "agent-desktop" }, { "version", version } } },
                        { "instructions", "Operates the connected Windows background child desktop without disturbing the parent desktop. Default coordinate space is " + coordNote + ". Call desktop_info first to read session, resolution, and elevation status; pass session and pid guards on input calls. Use desktop_observe for UIA control IDs + PNG, or desktop_computer for OpenAI/Anthropic/Gemini-style actions." }
                    });
                }
            case "ping":
                return JsonRpcResult(id, new Dictionary<string, object>());
            case "tools/list":
                return JsonRpcResult(id, new Dictionary<string, object> { { "tools", BuildTools() } });
            case "tools/call":
                return JsonRpcResult(id, HandleToolCall(parameters, defaultCoordSpace));
            default:
                return JsonRpcError(id, -32601, "Method not found: " + method);
        }
    }

    public static void Run(string[] args, TextWriter output)
    {
        if (McpSetup.TryRun(args, output)) return;
        string defaultCoordSpace = null;
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--norm1000") defaultCoordSpace = "norm1000";
            else if (args[i] == "--coord-space" && i + 1 < args.Length)
            {
                string val = args[++i].ToLowerInvariant();
                if (val != "pixel" && val != "pixels" && val != "norm1000" && val != "normalized")
                    throw new ArgumentException(Strings.ErrorCoordSpace);
                defaultCoordSpace = val;
            }
            else throw new ArgumentException(Strings.ErrorSyntax);
        }

        var reader = new StreamReader(Console.OpenStandardInput(), Link.Utf8);
        var writer = new StreamWriter(Console.OpenStandardOutput(), Link.Utf8) { AutoFlush = true };
        var serializer = new JavaScriptSerializer { MaxJsonLength = 16000000, RecursionLimit = 16 };
        string line;
        while ((line = reader.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            object response;
            try
            {
                var message = serializer.Deserialize<Dictionary<string, object>>(line);
                response = HandleMessage(message, defaultCoordSpace);
            }
            catch (Exception ex)
            {
                response = JsonRpcError(null, -32700, "Parse error: " + ex.Message);
            }
            if (response != null) writer.WriteLine(Link.Encode(response));
        }
    }
}
