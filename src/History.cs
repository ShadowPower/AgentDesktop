using System;
using System.Collections.Generic;
using System.Collections;

internal static class History
{
    public static string Format(Dictionary<string, object> command)
    {
        Func<string, string> get = delegate(string field) {
            object value;
            return command.TryGetValue(field, out value) && value != null ? value.ToString() : "";
        };
        string op = get("op");
        string point = get("x") + ", " + get("y");
        string key = get("name");
        if (command.ContainsKey("keys") && command["keys"] is IEnumerable)
        {
            var names = new List<string>();
            foreach (object item in (IEnumerable)command["keys"]) names.Add(Convert.ToString(item));
            key = string.Join("+", names);
        }
        string button = get("button") == "right" ? Strings.HistoryRight : Strings.HistoryLeft;
        string scope = get("desktop") == "True" ? Strings.HistoryDesktop : Strings.HistoryForeground;
        switch (op)
        {
            case "key": return Strings.HistoryKey(key);
            case "hold": return Strings.HistoryHold(key, get("duration"));
            case "scan": return Strings.HistoryScan(key, get("duration") == "" ? "80" : get("duration"));
            case "keydown": return Strings.HistoryKeyDown(key);
            case "keyup": return Strings.HistoryKeyUp(key);
            case "release": return Strings.ReleaseAll;
            case "click": return Strings.HistoryClick(point);
            case "right": return Strings.HistoryRightClick(point);
            case "double": return Strings.HistoryDouble(point);
            case "move": return Strings.HistoryMove(point);
            case "move-by": return Strings.HistoryRelative(get("dx"), get("dy"));
            case "pixel": return Strings.HistoryPixel(point);
            case "wait-pixel": return Strings.HistoryWaitPixel(point, get("rgb"));
            case "find-color": return Strings.HistoryFindColor(get("rgb"));
            case "press": return Strings.HistoryPress(button, point);
            case "lift": return Strings.HistoryLift(button, point);
            case "drag": return Strings.HistoryDrag(point, get("endX") + ", " + get("endY"));
            case "scroll":
                int delta;
                int.TryParse(get("delta"), out delta);
                return delta < 0 ? Strings.HistoryDown(-(long)delta, point) : Strings.HistoryUp(delta, point);
            case "text": return Strings.HistoryText(get("text").Length);
            case "info": return Strings.HistoryInfo;
            case "screenshot": return Strings.HistoryCapture;
            case "tree": return Strings.HistoryTree(scope);
            case "observe": return Strings.HistoryObserve(scope);
            case "find": return Strings.HistoryFind(key);
            case "inspect": return Strings.HistoryInspect(point);
            case "run":
                string program = get("program").Replace('/', '\\');
                return Strings.HistoryRun(program.Substring(program.LastIndexOf('\\') + 1));
            case "windows": return Strings.HistoryWindows;
            case "focus": return Strings.HistoryFocus(get("hwnd"));
            case "click-id": return Strings.HistoryClickId(get("id"));
            case "wait": return Strings.HistoryWait(key);
            case "audio": return get("mute") == "" ? Strings.HistoryAudio :
                get("mute") == "True" ? Strings.HistoryMute : Strings.HistoryUnmute;
            default: return op;
        }
    }
}
