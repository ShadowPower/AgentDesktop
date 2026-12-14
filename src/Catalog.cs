using System;
using System.Collections.Generic;
using System.Linq;

// Only entries in Desktop can be forwarded over the manager pipe. CLI switches,
// human-readable examples and protocol descriptions use the same definitions.
internal sealed class Page
{
    public readonly string Command, Usage, Title, Body;
    public readonly string[] Examples, Returns;
    public readonly List<Parameter> Parameters = new List<Parameter>();
    public string Operation { get { return Command == "hotkey" ? "key" : Command; } }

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
        new Page("screenshot FILE.png", Strings.HelpScreenshotTitle, Strings.HelpScreenshotBody, "ok session width height file", "screenshot screen01.png"),
        new Page("observe FILE.png [desktop]", Strings.HelpObserveTitle, Strings.HelpObserveBody, "ok session width height file scope truncated nodes", "observe page1.png", "observe desktop1.png desktop"),
        new Page("tree [desktop]", Strings.HelpTreeTitle, Strings.HelpTreeBody, "ok session width height scope truncated nodes", "tree", "tree desktop"),
        new Page("find NAME [desktop]", Strings.HelpFindTitle, Strings.HelpFindBody, "ok session width height scope truncated nodes", "find \"Save as\"", "find \"Edge\" desktop"),
        new Page("inspect X Y [SESSION]", Strings.HelpInspectTitle, Strings.HelpInspectBody, "ok session x y pid role name enabled bounds", "inspect 25 175"),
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
        new Page("click-id ID", Strings.HelpClickIdTitle, Strings.HelpClickIdBody, "ok session x y", "click-id 4-ef0dff82b1-95"),
        new Page("move X Y [SESSION]", Strings.HelpMoveTitle, Strings.HelpMoveBody, "ok", "move 25 175"),
        new Page("move-by DX DY [SESSION]", Strings.HelpMoveByTitle, Strings.HelpMoveByBody, "ok session mouseX mouseY", "move-by 35 -12"),
        new Page("click X Y [SESSION]", Strings.HelpClickTitle, Strings.HelpClickBody, "ok", "click 25 175", "click 25 175 4", "click 25 175 --session 4 --pid 5620"),
        new Page("double X Y [SESSION]", Strings.HelpDoubleTitle, Strings.HelpDoubleBody, "ok", "double 25 175"),
        new Page("right X Y [SESSION]", Strings.HelpRightTitle, Strings.HelpRightBody, "ok", "right 350 270"),
        new Page("drag X Y END_X END_Y [SESSION]", Strings.HelpDragTitle, Strings.HelpDragBody, "ok", "drag 320 90 520 185"),
        new Page("scroll X Y DELTA [SESSION]", Strings.HelpScrollTitle, Strings.HelpScrollBody, "ok", "scroll 600 420 -360", "scroll 600 420 120"),
        new Page("press BUTTON X Y [SESSION]", Strings.HelpPressTitle, Strings.HelpPressBody, "ok", "press left 320 90"),
        new Page("lift BUTTON X Y [SESSION]", Strings.HelpLiftTitle, Strings.HelpLiftBody, "ok", "lift left 520 185"),
        new Page("key KEY[+KEY...]", Strings.HelpKeyTitle, Strings.HelpKeyBody, "ok", "key Ctrl+C", "key Ctrl+V", "key Ctrl+Shift+S", "key Win+R", "key Return"),
        new Page("hotkey KEY[+KEY...]", Strings.HelpHotkeyTitle, Strings.HelpHotkeyBody, "ok", "hotkey Ctrl+Shift+Esc", "hotkey Alt+Tab"),
        new Page("keydown KEY[+KEY...]", Strings.HelpKeydownTitle, Strings.HelpKeydownBody, "ok", "keydown Ctrl", "keydown Ctrl+Shift"),
        new Page("keyup KEY[+KEY...]", Strings.HelpKeyupTitle, Strings.HelpKeyupBody, "ok", "keyup Ctrl", "keyup Ctrl+Shift"),
        new Page("hold KEY[+KEY...] MS", Strings.HelpHoldTitle, Strings.HelpHoldBody, "ok elapsedMs", "hold Shift+W 350"),
        new Page("scan KEY[+KEY...] [MS]", Strings.HelpScanTitle, Strings.HelpScanBody, "ok elapsedMs", "scan Space", "scan Shift+W 350"),
        new Page("release", Strings.HelpReleaseTitle, Strings.HelpReleaseBody, "ok released", "release"),
        new Page("text [--] STRING", Strings.HelpTextTitle, Strings.HelpTextBody, "ok", "text \"你好，世界！\"", "text \"Hello Windows\"", "text -- --help", "text Hello --pid 5620"),
        new Page("audio [mute/unmute]", Strings.HelpAudioTitle, Strings.HelpAudioBody, "ok name id form remote muted", "audio", "audio mute", "audio unmute"),
    };

    private static readonly Page[] Local = {
        new Page("schema [COMMAND]", Strings.HelpSchemaTitle, Strings.HelpSchemaBody, "ok version commands", "schema", "schema click"),
        new Page("attach", Strings.HelpAttachTitle, Strings.HelpAttachBody, "ok ready parent child", "attach"),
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

    public static bool Allowed(string operation) { return Operations.Contains(operation); }

    // Do not silently ignore a misspelled guard or default a missing position to zero.
    public static bool ValidRequest(Dictionary<string, object> request)
    {
        object value;
        if (!request.TryGetValue("op", out value) || !Allowed(value as string)) return false;
        Page page = All[(string)value];
        int region = 0;
        foreach (var pair in request)
        {
            if (pair.Key == "op") continue;
            if (pair.Key == "session" || pair.Key == "pid")
            {
                if (pair.Value != null && (!(pair.Value is int) || (int)pair.Value <= 0)) return false;
                continue;
            }
            var param = page.Parameters.Find(p => p.field == pair.Key);
            if (param == null || !param.Accepts(pair.Value)) return false;
            if (page.Command == "find-color" && param.type == "integer" && pair.Key != "tolerance") region++;
        }
        return (region == 0 || region == 4) && page.Parameters.TrueForAll(p =>
            p.field == null || p.optional || request.ContainsKey(p.field));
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
    public readonly bool optional;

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
                var list = value as System.Collections.IList;
                if (field == "args")
                    return list != null && list.Cast<object>().All(a => a is string && ((string)a).IndexOf('\0') < 0);
                return list != null && list.Count > 0 && list.Count <= 8 && list.Cast<object>().All(k => k is string);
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
            case "ARG...": field = "args"; type = "string[]"; break;
            case "PROCESS": field = "name"; type = "string"; break;
            case "KEY[+KEY...]":
                field = op == "key" ? "keys" : "name";
                type = op == "key" ? "string[]" : "string";
                break;
            case "MS": field = op == "scan" || op == "hold" ? "duration" : "timeout"; break;
            case "RRGGBB": field = "rgb"; type = "string"; break;
            case "STRING": field = "text"; type = "string"; break;
            case "ID": case "NAME": case "BUTTON": type = "string"; break;
            case "END_X": field = "endX"; break;
            case "END_Y": field = "endY"; break;
            case "X": case "Y": case "DX": case "DY": case "WIDTH": case "HEIGHT":
            case "DELTA": case "SESSION": case "TOLERANCE": break;
            default: throw new InvalidOperationException(token);
        }
    }
}
