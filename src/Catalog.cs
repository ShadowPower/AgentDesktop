using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

// Only entries in Desktop can be forwarded over the manager pipe. CLI switches,
// human-readable examples and protocol descriptions use the same definitions.
internal sealed class Page
{
    public readonly string Command, Usage, Title, Body;
    public readonly string[] Examples, Returns;
    public readonly List<Parameter> Parameters = new List<Parameter>();
    public string Operation
    {
        get
        {
            if (Command == "hotkey") return "key";
            if (Command == "type") return "text";
            return Command;
        }
    }

    public Page(string usage, string title, string body, string fields, params string[] examples)
    {
        Command = usage.Split(' ')[0];
        Usage = usage;
        Title = title;
        Body = body;
        Returns = fields.Split(' ');
        Examples = examples;
    }
}

internal static class Catalog
{
    public static readonly Page[] Desktop = {
        new Page("info", Strings.HelpInfoTitle, Strings.HelpInfoBody, "ok session width height mouseX mouseY pid process windowClass left top right bottom workerElevated foregroundElevated inputRestricted", "info"),
        new Page("screenshot FILE.png", Strings.HelpScreenshotTitle, Strings.HelpScreenshotBody, "ok session width height imageWidth imageHeight region file", "screenshot screen01.png", "screenshot crop01.png --region 100,100,400,300 --max-width 640"),
        new Page("observe FILE.png [desktop]", Strings.HelpObserveTitle, Strings.HelpObserveBody, "ok session width height imageWidth imageHeight region file scope truncated nodes", "observe page1.png", "observe desktop1.png desktop"),
        new Page("tree [desktop]", Strings.HelpTreeTitle, Strings.HelpTreeBody, "ok session width height scope truncated nodes", "tree", "tree desktop", "tree --role Button"),
        new Page("find NAME [desktop]", Strings.HelpFindTitle, Strings.HelpFindBody, "ok session width height scope truncated nodes", "find \"Save as\"", "find \"Edge\" desktop"),
        new Page("inspect X Y [SESSION]", Strings.HelpInspectTitle, Strings.HelpInspectBody, "ok session x y pid role name automationId enabled focused value checked selected bounds", "inspect 25 175"),
        new Page("pixel X Y [SESSION]", Strings.HelpPixelTitle, Strings.HelpPixelBody, "ok session x y rgb elapsedMs", "pixel 25 175"),
        new Page("find-color RRGGBB [TOLERANCE] [X Y WIDTH HEIGHT]", Strings.HelpFindColorTitle, Strings.HelpFindColorBody, "ok session count x y rgb bounds", "find-color 27D8A0", "find-color 27D8A0 8 100 100 400 300"),
        new Page("wait-pixel X Y RRGGBB [TOLERANCE] [MS]", Strings.HelpWaitPixelTitle, Strings.HelpWaitPixelBody, "ok session x y rgb elapsedMs", "wait-pixel 250 175 27D8A0 8 2000"),
        new Page("run PROGRAM [--] [ARG...]", Strings.HelpRunTitle, Strings.HelpRunBody, "ok session pid process",
            "run notepad.exe", "run msedge.exe https://news.baidu.com/",
            @"run ""C:\Program Files\Example\App.exe"" ""C:\My Files\notes.txt""",
            "run app.exe --session 4 -- --pid 123"),
        new Page("windows", Strings.HelpWindowsTitle, Strings.HelpWindowsBody, "ok session windows", "windows"),
        new Page("focus HWND", Strings.HelpFocusTitle, Strings.HelpFocusBody, "ok hwnd", "focus 65810"),
        new Page("wait PROCESS [MS]", Strings.HelpWaitTitle, Strings.HelpWaitBody, "ok pid process elapsedMs", "wait notepad", "wait msedge 8000"),
        new Page("sleep MS", Strings.HelpSleepTitle, Strings.HelpSleepBody, "ok session elapsedMs", "sleep 500"),
        new Page("clipboard [STRING]", Strings.HelpClipboardTitle, Strings.HelpClipboardBody, "ok session hasText text truncated length cleared", "clipboard", "clipboard \"Hello child\"", "clipboard --clear"),
        new Page("click-id ID", Strings.HelpClickIdTitle, Strings.HelpClickIdBody, "ok session x y", "click-id 4-ef0dff82b1-95"),
        new Page("double-id ID", Strings.HelpDoubleIdTitle, Strings.HelpDoubleIdBody, "ok session x y", "double-id 4-ef0dff82b1-95"),
        new Page("right-id ID", Strings.HelpRightIdTitle, Strings.HelpRightIdBody, "ok session x y", "right-id 4-ef0dff82b1-95"),
        new Page("focus-id ID", Strings.HelpFocusIdTitle, Strings.HelpFocusIdBody, "ok session x y", "focus-id 4-ef0dff82b1-95"),
        new Page("type-id ID STRING", Strings.HelpTypeIdTitle, Strings.HelpTypeIdBody, "ok session x y", "type-id 4-ef0dff82b1-95 \"Hello\"", "type-id 4-ef0dff82b1-95 \"Replace\" --clear"),
        new Page("move X Y [SESSION]", Strings.HelpMoveTitle, Strings.HelpMoveBody, "ok", "move 25 175"),
        new Page("move-by DX DY [SESSION]", Strings.HelpMoveByTitle, Strings.HelpMoveByBody, "ok session mouseX mouseY", "move-by 35 -12"),
        new Page("click X Y [SESSION]", Strings.HelpClickTitle, Strings.HelpClickBody, "ok", "click 25 175", "click 25 175 4", "click 25 175 --session 4 --pid 5620", "click 25 175 --modifiers Ctrl"),
        new Page("double X Y [SESSION]", Strings.HelpDoubleTitle, Strings.HelpDoubleBody, "ok", "double 25 175"),
        new Page("triple X Y [SESSION]", Strings.HelpTripleTitle, Strings.HelpTripleBody, "ok", "triple 25 175"),
        new Page("right X Y [SESSION]", Strings.HelpRightTitle, Strings.HelpRightBody, "ok", "right 350 270"),
        new Page("middle X Y [SESSION]", Strings.HelpMiddleTitle, Strings.HelpMiddleBody, "ok", "middle 350 270"),
        new Page("drag X Y END_X END_Y [SESSION]", Strings.HelpDragTitle, Strings.HelpDragBody, "ok", "drag 320 90 520 185"),
        new Page("scroll X Y DELTA [SESSION]", Strings.HelpScrollTitle, Strings.HelpScrollBody, "ok", "scroll 600 420 -360", "scroll 600 420 120", "scroll 600 420 --direction down --amount 3"),
        new Page("hscroll X Y DELTA [SESSION]", Strings.HelpHScrollTitle, Strings.HelpHScrollBody, "ok", "hscroll 600 420 240", "hscroll 600 420 -240"),
        new Page("press BUTTON X Y [SESSION]", Strings.HelpPressTitle, Strings.HelpPressBody, "ok", "press left 320 90", "press middle 320 90"),
        new Page("lift BUTTON X Y [SESSION]", Strings.HelpLiftTitle, Strings.HelpLiftBody, "ok", "lift left 520 185"),
        new Page("key KEY[+KEY...]", Strings.HelpKeyTitle, Strings.HelpKeyBody, "ok", "key Ctrl+C", "key Ctrl+V", "key Ctrl+Shift+S", "key Win+R", "key Return"),
        new Page("hotkey KEY[+KEY...]", Strings.HelpHotkeyTitle, Strings.HelpHotkeyBody, "ok", "hotkey Ctrl+Shift+Esc", "hotkey Alt+Tab"),
        new Page("keydown KEY[+KEY...]", Strings.HelpKeydownTitle, Strings.HelpKeydownBody, "ok", "keydown Ctrl", "keydown Ctrl+Shift"),
        new Page("keyup KEY[+KEY...]", Strings.HelpKeyupTitle, Strings.HelpKeyupBody, "ok", "keyup Ctrl", "keyup Ctrl+Shift"),
        new Page("hold KEY[+KEY...] MS", Strings.HelpHoldTitle, Strings.HelpHoldBody, "ok elapsedMs", "hold Shift+W 350"),
        new Page("scan KEY[+KEY...] [MS]", Strings.HelpScanTitle, Strings.HelpScanBody, "ok elapsedMs", "scan Space", "scan Shift+W 350"),
        new Page("release", Strings.HelpReleaseTitle, Strings.HelpReleaseBody, "ok released", "release"),
        new Page("text [--] STRING", Strings.HelpTextTitle, Strings.HelpTextBody, "ok", "text \"你好，世界！\"", "text \"Hello Windows\"", "text -- --help", "text Hello --pid 5620"),
        new Page("type [--] STRING", Strings.HelpTypeTitle, Strings.HelpTypeBody, "ok", "type \"Hello Windows\""),
        new Page("audio [mute/unmute]", Strings.HelpAudioTitle, Strings.HelpAudioBody, "ok name id form remote muted", "audio", "audio mute", "audio unmute"),
        new Page("batch ACTIONS_JSON", Strings.HelpBatchTitle, Strings.HelpBatchBody, "ok session completed results", "batch '[{\"op\":\"move\",\"x\":100,\"y\":100},{\"op\":\"sleep\",\"duration\":100}]'"),
        new Page("computer ACTION", Strings.HelpComputerTitle, Strings.HelpComputerBody, "ok session", "computer cursor_position", "computer left_click --x 25 --y 175", "computer scroll --x 600 --y 420 --direction down --amount 3"),
    };

    private static readonly Page[] Local = {
        new Page("schema [COMMAND]", Strings.HelpSchemaTitle, Strings.HelpSchemaBody, "ok version commands", "schema", "schema click"),
        new Page("attach", Strings.HelpAttachTitle, Strings.HelpAttachBody, "ok ready parent child", "attach"),
        new Page("mcp [install|uninstall|config] [CLIENT]", Strings.HelpMcpTitle, Strings.HelpMcpBody, "jsonrpc id result ok action clients",
            "mcp", "mcp --norm1000", "mcp install", "mcp install codex", "mcp config", "mcp uninstall"),
        new Page("status", Strings.HelpStatusTitle, Strings.HelpStatusBody, "ok session enabled child childState", "status"),
        new Page("serve [--resume] [--ask-once]", Strings.HelpServeTitle, Strings.HelpServeBody, "ok ready parent child", "serve --resume --ask-once"),
        new Page("enable", Strings.HelpEnableTitle, Strings.HelpEnableBody, "ok session enabled child childState", "enable"),
        new Page("disable", Strings.HelpDisableTitle, Strings.HelpDisableBody, "ok session enabled child childState", "disable"),
        new Page("logoff ID", Strings.HelpLogoffTitle, Strings.HelpLogoffBody, "ok loggedOff", "logoff 4"),
    };

    public static readonly Dictionary<string, Page> All = Desktop.Concat(Local).ToDictionary(p => p.Command);
    static Catalog()
    {
        foreach (Page page in Desktop)
        {
            bool optional = false;
            foreach (string word in page.Usage.Split(' ').Skip(1))
            {
                if (word.StartsWith("[")) optional = true;
                if (word != "[--]") page.Parameters.Add(new Parameter(optional ? word.Trim('[', ']') : word, page.Operation, optional));
                if (word.EndsWith("]")) optional = false;
            }
        }
    }

    private static readonly HashSet<string> Operations = new HashSet<string>(Desktop.Select(p => p.Operation));

    public static bool Allowed(string operation) { return operation != null && Operations.Contains(operation); }

    private static bool IsInt(object value) { return value is int; }
    private static bool IsPositiveInt(object value) { return value is int && (int)value > 0; }
    private static bool IsBool(object value) { return value is bool; }

    private static bool IsIntPair(object value)
    {
        var list = value as IList;
        return list != null && list.Count == 2 && list[0] is int && list[1] is int;
    }

    private static bool IsIntQuad(object value)
    {
        var list = value as IList;
        return list != null && list.Count == 4 && list[0] is int && list[1] is int && list[2] is int && list[3] is int;
    }

    private static bool IsKeysValue(object value)
    {
        string single = value as string;
        if (single != null) return !string.IsNullOrWhiteSpace(single);
        var list = value as IList;
        return list != null && list.Count > 0 && list.Count <= 8 &&
            list.Cast<object>().All(k => k is string && !string.IsNullOrWhiteSpace((string)k));
    }

    private static bool IsCoordSpace(object value)
    {
        string s = value as string;
        if (s == null) return false;
        string lower = s.ToLowerInvariant();
        return lower == "pixel" || lower == "pixels" || lower == "norm1000" || lower == "normalized";
    }

    private static bool IsButton(object value)
    {
        string s = value as string;
        if (s == null) return false;
        string lower = s.ToLowerInvariant();
        return lower == "left" || lower == "right" || lower == "middle";
    }

    private static bool IsDirection(object value)
    {
        string s = value as string;
        if (s == null) return false;
        string lower = s.ToLowerInvariant();
        return lower == "up" || lower == "down" || lower == "left" || lower == "right";
    }

    private static bool IsPathList(object value)
    {
        var list = value as IList;
        if (list == null || list.Count < 2 || list.Count > 32) return false;
        foreach (object item in list)
        {
            var pt = item as IDictionary<string, object>;
            if (pt == null || pt.Count != 2 || !pt.ContainsKey("x") || !pt.ContainsKey("y") ||
                !(pt["x"] is int) || !(pt["y"] is int))
                return false;
        }
        return true;
    }

    private static bool IsActionsList(object value, int depth)
    {
        if (depth > 0) return false;
        var list = value as IList;
        if (list == null || list.Count < 1 || list.Count > 16) return false;
        foreach (object item in list)
        {
            var step = item as Dictionary<string, object>;
            if (step == null) return false;
            var check = step;
            if (!step.ContainsKey("op") && step.ContainsKey("action"))
            {
                check = new Dictionary<string, object>(step);
                check["op"] = "computer";
            }
            object stepOp;
            if (!check.TryGetValue("op", out stepOp) || (stepOp as string) == "batch") return false;
            if (!ValidRequest(check, depth + 1)) return false;
        }
        return true;
    }

    private static bool ValidExtraField(string op, string key, object value, int depth)
    {
        if (key == "coordSpace" || key == "coord_space")
        {
            if (op == "click" || op == "double" || op == "triple" || op == "right" || op == "middle" ||
                op == "move" || op == "drag" || op == "scroll" || op == "hscroll" || op == "press" || op == "lift" ||
                op == "inspect" || op == "pixel" || op == "wait-pixel" || op == "find-color" ||
                op == "screenshot" || op == "observe" || op == "batch" || op == "computer")
                return IsCoordSpace(value);
            return false;
        }
        switch (op)
        {
            case "screenshot":
                if (key == "x" || key == "y" || key == "width" || key == "height") return IsInt(value);
                if (key == "region") return IsIntQuad(value);
                if (key == "maxWidth" || key == "maxHeight") return IsPositiveInt(value);
                return false;
            case "observe":
                if (key == "x" || key == "y" || key == "width" || key == "height") return IsInt(value);
                if (key == "region") return IsIntQuad(value);
                if (key == "maxWidth" || key == "maxHeight" || key == "maxNodes") return IsPositiveInt(value);
                if (key == "role") return value is string;
                return false;
            case "tree":
            case "find":
                if (key == "maxNodes") return IsPositiveInt(value);
                if (key == "role") return value is string;
                return false;
            case "find-color":
                if (key == "region") return IsIntQuad(value);
                return false;
            case "wait":
                if (key == "duration") return IsInt(value);
                return false;
            case "wait-pixel":
                if (key == "duration") return IsInt(value);
                if (key == "coordinate") return IsIntPair(value);
                return false;
            case "sleep":
                if (key == "timeout") return IsInt(value);
                return false;
            case "clipboard":
                if (key == "clear") return IsBool(value);
                return false;
            case "type-id":
                if (key == "clear") return IsBool(value);
                return false;
            case "click":
                if (key == "button") return IsButton(value);
                if (key == "count") return value is int && (int)value >= 1 && (int)value <= 3;
                if (key == "modifiers") return IsKeysValue(value);
                if (key == "coordinate") return IsIntPair(value);
                return false;
            case "double":
            case "triple":
            case "right":
            case "middle":
                if (key == "modifiers") return IsKeysValue(value);
                if (key == "coordinate") return IsIntPair(value);
                return false;
            case "move":
            case "inspect":
            case "pixel":
            case "press":
            case "lift":
                if (key == "coordinate") return IsIntPair(value);
                return false;
            case "drag":
                if (key == "button") return IsButton(value);
                if (key == "path") return IsPathList(value);
                if (key == "coordinate" || key == "startCoordinate" || key == "start_coordinate") return IsIntPair(value);
                return false;
            case "scroll":
            case "hscroll":
                if (key == "delta" || key == "deltaX" || key == "dx" || key == "dy" ||
                    key == "scrollX" || key == "scrollY" || key == "scroll_x" || key == "scroll_y")
                    return IsInt(value);
                if (key == "direction" || key == "scroll_direction") return IsDirection(value);
                if (key == "amount" || key == "scroll_amount") return IsPositiveInt(value);
                if (key == "coordinate") return IsIntPair(value);
                return false;
            case "key":
            case "keydown":
            case "keyup":
                if (key == "name") return value is string && !string.IsNullOrWhiteSpace((string)value);
                if (key == "keys") return IsKeysValue(value);
                return false;
            case "hold":
            case "scan":
                if (key == "name") return value is string && !string.IsNullOrWhiteSpace((string)value);
                if (key == "keys") return IsKeysValue(value);
                if (key == "timeout") return IsInt(value);
                return false;
            case "batch":
                if (key == "actions") return IsActionsList(value, depth);
                if (key == "observe" || key == "screenshot" || key == "desktop") return IsBool(value);
                if (key == "maxWidth" || key == "maxHeight" || key == "maxNodes") return IsPositiveInt(value);
                if (key == "role") return value is string;
                return false;
            case "computer":
                if (key == "action") return value is string && !string.IsNullOrWhiteSpace((string)value);
                if (key == "actions") return IsActionsList(value, depth);
                if (key == "x" || key == "y" || key == "endX" || key == "endY" || key == "width" || key == "height" ||
                    key == "delta" || key == "deltaX" || key == "dx" || key == "dy" ||
                    key == "scrollX" || key == "scrollY" || key == "scroll_x" || key == "scroll_y" ||
                    key == "duration" || key == "timeout")
                    return IsInt(value);
                if (key == "maxWidth" || key == "maxHeight" || key == "maxNodes" || key == "amount" || key == "scroll_amount")
                    return IsPositiveInt(value);
                if (key == "count") return value is int && (int)value >= 1 && (int)value <= 3;
                if (key == "coordinate" || key == "startCoordinate" || key == "start_coordinate") return IsIntPair(value);
                if (key == "region") return IsIntQuad(value);
                if (key == "path") return IsPathList(value);
                if (key == "button") return IsButton(value);
                if (key == "direction" || key == "scroll_direction") return IsDirection(value);
                if (key == "keys" || key == "modifiers") return IsKeysValue(value);
                if (key == "name" || key == "text" || key == "role") return value is string;
                if (key == "observe" || key == "screenshot" || key == "desktop") return IsBool(value);
                return false;
            default:
                return false;
        }
    }

    // Do not silently ignore a misspelled guard or default a missing position to zero.
    public static bool ValidRequest(Dictionary<string, object> request)
    {
        return ValidRequest(request, 0);
    }

    private static bool ValidRequest(Dictionary<string, object> request, int depth)
    {
        if (request == null || depth > 2) return false;
        object value;
        if (!request.TryGetValue("op", out value)) return false;
        string rawOp = value as string;
        if (rawOp == "hotkey") rawOp = "key";
        else if (rawOp == "type") rawOp = "text";
        if (!Allowed(rawOp)) return false;
        Page page = All[rawOp];
        int regionCoords = 0;
        foreach (var pair in request)
        {
            if (pair.Key == "op") continue;
            if (pair.Key == "session" || pair.Key == "pid")
            {
                if (pair.Value != null && (!(pair.Value is int) || (int)pair.Value <= 0)) return false;
                continue;
            }
            var param = page.Parameters.Find(p => p.field == pair.Key);
            if (rawOp == "batch" && pair.Key == "actions")
            {
                if (!IsActionsList(pair.Value, depth)) return false;
            }
            else if (param != null)
            {
                if (!param.Accepts(pair.Value)) return false;
            }
            else if (!ValidExtraField(rawOp, pair.Key, pair.Value, depth))
            {
                return false;
            }
            if ((rawOp == "find-color" || rawOp == "screenshot" || rawOp == "observe") &&
                (pair.Key == "x" || pair.Key == "y" || pair.Key == "width" || pair.Key == "height"))
                regionCoords++;
        }
        if (regionCoords != 0 && regionCoords != 4) return false;

        if (rawOp == "batch")
            return request.ContainsKey("actions");
        if (rawOp == "computer")
            return request.ContainsKey("action") || request.ContainsKey("actions");
        if (rawOp == "scroll" || rawOp == "hscroll")
        {
            bool hasPoint = (request.ContainsKey("x") && request.ContainsKey("y")) || request.ContainsKey("coordinate");
            bool hasMotion = request.ContainsKey("delta") || request.ContainsKey("deltaX") ||
                request.ContainsKey("dx") || request.ContainsKey("dy") ||
                request.ContainsKey("scrollX") || request.ContainsKey("scrollY") ||
                request.ContainsKey("scroll_x") || request.ContainsKey("scroll_y") ||
                request.ContainsKey("direction") || request.ContainsKey("scroll_direction");
            return hasPoint && hasMotion;
        }
        if (rawOp == "drag")
        {
            bool hasEndpoints = (request.ContainsKey("x") && request.ContainsKey("y") &&
                request.ContainsKey("endX") && request.ContainsKey("endY")) ||
                (request.ContainsKey("coordinate") && (request.ContainsKey("startCoordinate") || request.ContainsKey("start_coordinate")));
            return hasEndpoints || request.ContainsKey("path");
        }
        if (rawOp == "key" || rawOp == "keydown" || rawOp == "keyup" || rawOp == "hold" || rawOp == "scan")
        {
            bool hasKeys = request.ContainsKey("keys") || request.ContainsKey("name");
            if (!hasKeys) return false;
            if (rawOp == "hold" && !request.ContainsKey("duration") && !request.ContainsKey("timeout")) return false;
            return true;
        }
        if (rawOp == "sleep")
            return request.ContainsKey("duration") || request.ContainsKey("timeout");

        bool hasCoordinatePair = request.ContainsKey("coordinate");
        return page.Parameters.TrueForAll(p => {
            if (p.field == null || p.optional) return true;
            if (hasCoordinatePair && (p.field == "x" || p.field == "y")) return true;
            return request.ContainsKey(p.field);
        });
    }

    public static Page Lookup(string command)
    {
        Page page;
        if (!All.TryGetValue(command, out page)) throw new ArgumentException(Strings.UnknownCommand(command));
        return page;
    }
}

// A token in a desktop command's usage line has a single wire name and type.
// Screenshot output paths remain local to the caller.
internal sealed class Parameter
{
    public readonly string token, field, type;
    public readonly bool optional, variadic;

    public bool Accepts(object value)
    {
        switch (type)
        {
            case "integer": return value is int;
            case "int64": return value is int || value is long;
            case "boolean": return value is bool || (field == "mute" && value == null);
            case "string":
                if (field != "program") return value is string;
                string program = value as string;
                return !string.IsNullOrWhiteSpace(program) && program.IndexOf('\0') < 0 &&
                    program != "--" && program != "--session" && program != "--pid";
            case "string[]":
                if (field == "keys" && value is string) return !string.IsNullOrWhiteSpace((string)value);
                var list = value as IList;
                if (field == "args")
                    return list != null && list.Cast<object>().All(a => a is string && ((string)a).IndexOf('\0') < 0);
                return list != null && list.Count > 0 && list.Count <= 8 &&
                    list.Cast<object>().All(k => k is string && !string.IsNullOrWhiteSpace((string)k));
            case "object[]":
                return value is IList;
            default: return false;
        }
    }

    public Parameter(string token, string op, bool optional)
    {
        this.token = token;
        this.optional = optional;
        field = token.ToLowerInvariant();
        type = "integer";
        switch (token)
        {
            case "FILE.png": field = null; type = "path"; break;
            case "desktop": type = "boolean"; break;
            case "mute/unmute": field = "mute"; type = "boolean"; break;
            case "HWND": type = "int64"; break;
            case "PROGRAM": type = "string"; break;
            case "ARG...": field = "args"; type = "string[]"; variadic = true; break;
            case "PROCESS": field = "name"; type = "string"; break;
            case "KEY[+KEY...]":
                field = "keys";
                type = "string[]";
                variadic = op == "key";
                break;
            case "MS": field = op == "scan" || op == "hold" || op == "sleep" ? "duration" : "timeout"; break;
            case "RRGGBB": field = "rgb"; type = "string"; break;
            case "STRING": field = "text"; type = "string"; break;
            case "ID": case "NAME": case "BUTTON": case "ACTION": type = "string"; break;
            case "ACTIONS_JSON": field = "actions"; type = "object[]"; break;
            case "END_X": field = "endX"; break;
            case "END_Y": field = "endY"; break;
            case "X": case "Y": case "DX": case "DY": case "WIDTH": case "HEIGHT":
            case "DELTA": case "SESSION": case "TOLERANCE": break;
            default: throw new InvalidOperationException(token);
        }
    }
}
