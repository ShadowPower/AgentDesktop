using System;
using System.Collections;
using System.Collections.Generic;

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
        if (point == ", " && command.ContainsKey("coordinate") && command["coordinate"] is IList)
        {
            var coord = (IList)command["coordinate"];
            if (coord.Count == 2) point = coord[0] + ", " + coord[1];
        }
        string key = get("name");
        if (command.ContainsKey("keys"))
        {
            string single = command["keys"] as string;
            if (single != null) key = single;
            else if (command["keys"] is IEnumerable)
            {
                var names = new List<string>();
                foreach (object item in (IEnumerable)command["keys"]) names.Add(Convert.ToString(item));
                key = string.Join("+", names);
            }
        }
        string rawButton = get("button").ToLowerInvariant();
        string button = rawButton == "right" ? Strings.HistoryRight : rawButton == "middle" ? Strings.HistoryMiddle : Strings.HistoryLeft;
        string scope = get("desktop") == "True" ? Strings.HistoryDesktop : Strings.HistoryForeground;
        switch (op)
        {
            case "key": case "hotkey": return Strings.HistoryKey(key);
            case "hold": return Strings.HistoryHold(key, get("duration") == "" ? get("timeout") : get("duration"));
            case "scan": return Strings.HistoryScan(key, get("duration") == "" ? "80" : get("duration"));
            case "keydown": return Strings.HistoryKeyDown(key);
            case "keyup": return Strings.HistoryKeyUp(key);
            case "release": return Strings.ReleaseAll;
            case "click": return Strings.HistoryClick(point);
            case "right": return Strings.HistoryRightClick(point);
            case "middle": return Strings.HistoryMiddleClick(point);
            case "double": return Strings.HistoryDouble(point);
            case "triple": return Strings.HistoryTriple(point);
            case "move": return Strings.HistoryMove(point);
            case "move-by": return Strings.HistoryRelative(get("dx"), get("dy"));
            case "pixel": return Strings.HistoryPixel(point);
            case "wait-pixel": return Strings.HistoryWaitPixel(point, get("rgb"));
            case "find-color": return Strings.HistoryFindColor(get("rgb"));
            case "press": return Strings.HistoryPress(button, point);
            case "lift": return Strings.HistoryLift(button, point);
            case "drag":
                {
                    string startPt = point, endPt = get("endX") + ", " + get("endY");
                    object sc;
                    if ((command.TryGetValue("startCoordinate", out sc) || command.TryGetValue("start_coordinate", out sc)) && sc is IList && ((IList)sc).Count == 2)
                    {
                        startPt = ((IList)sc)[0] + ", " + ((IList)sc)[1];
                        endPt = point;
                    }
                    else if (command.ContainsKey("path") && command["path"] is IList && ((IList)command["path"]).Count >= 2)
                    {
                        var path = (IList)command["path"];
                        var first = path[0] as IDictionary<string, object>;
                        var last = path[path.Count - 1] as IDictionary<string, object>;
                        if (first != null && last != null && first.ContainsKey("x") && first.ContainsKey("y") && last.ContainsKey("x") && last.ContainsKey("y"))
                        {
                            startPt = first["x"] + ", " + first["y"];
                            endPt = last["x"] + ", " + last["y"];
                        }
                    }
                    return Strings.HistoryDrag(startPt, endPt);
                }
            case "scroll":
                {
                    string dir = get("direction");
                    if (dir == "") dir = get("scroll_direction");
                    if (dir != "") return Strings.HistoryScrollDirection(dir, point);
                    string rawY = get("delta");
                    if (rawY == "") rawY = get("dy");
                    if (rawY == "") rawY = get("scrollY");
                    if (rawY == "") rawY = get("scroll_y");
                    long delta;
                    if (long.TryParse(rawY, out delta) && delta != 0)
                    {
                        if (get("delta") == "" && get("dy") == "") delta = -delta;
                        return delta < 0 ? Strings.HistoryDown(-delta, point) : Strings.HistoryUp(delta, point);
                    }
                    string rawX = get("deltaX");
                    if (rawX == "") rawX = get("dx");
                    if (rawX == "") rawX = get("scrollX");
                    if (rawX == "") rawX = get("scroll_x");
                    if (rawX != "") return Strings.HistoryHorizontalScroll(rawX, point);
                    return Strings.HistoryUp(0, point);
                }
            case "hscroll":
                {
                    string dir = get("direction");
                    if (dir == "") dir = get("scroll_direction");
                    if (dir != "") return Strings.HistoryScrollDirection(dir, point);
                    string rawX = get("delta");
                    if (rawX == "") rawX = get("deltaX");
                    if (rawX == "") rawX = get("dx");
                    return Strings.HistoryHorizontalScroll(rawX, point);
                }
            case "text": case "type": return Strings.HistoryText(get("text").Length);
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
            case "double-id": return Strings.HistoryDoubleId(get("id"));
            case "right-id": return Strings.HistoryRightId(get("id"));
            case "focus-id": return Strings.HistoryFocusId(get("id"));
            case "type-id": return Strings.HistoryTypeId(get("id"), get("text").Length);
            case "wait": return Strings.HistoryWait(key);
            case "sleep": return Strings.HistorySleep(get("duration") == "" ? get("timeout") : get("duration"));
            case "clipboard":
                if (get("clear") == "True") return Strings.HistoryClipboardClear;
                return command.ContainsKey("text") ? Strings.HistoryClipboardWrite(get("text").Length) : Strings.HistoryClipboardRead;
            case "batch":
                var list = command.ContainsKey("actions") ? command["actions"] as IList : null;
                return Strings.HistoryBatch(list == null ? 0 : list.Count);
            case "computer":
                return Strings.HistoryComputer(get("action") == "" ? "batch" : get("action"));
            case "audio": return get("mute") == "" ? Strings.HistoryAudio :
                get("mute") == "True" ? Strings.HistoryMute : Strings.HistoryUnmute;
            default: return op;
        }
    }
}
