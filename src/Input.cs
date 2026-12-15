using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class Input
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Mouse
    {
        public int x, y, data;
        public uint flags, time;
        public UIntPtr extra;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Keyboard
    {
        public ushort key, scan;
        public uint flags, time;
        public UIntPtr extra;
    }
    [StructLayout(LayoutKind.Explicit)]
    private struct Payload
    {
        [FieldOffset(0)] public Mouse mouse;
        [FieldOffset(0)] public Keyboard keyboard;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Event
    {
        public uint type;
        public Payload payload;
    }
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Event[] events, int size);

    private static void Send(Event[] events)
    {
        if (events.Length == 0) throw new ArgumentException(Strings.ErrorInput);
        if (SendInput((uint)events.Length, events, Marshal.SizeOf(typeof(Event))) != events.Length)
            throw new Win32Exception(Marshal.GetLastWin32Error(), Strings.ErrorIncomplete);
    }

    private static Event Pointer(int x, int y, uint flags)
    {
        return new Event { payload = new Payload { mouse = new Mouse { x = x, y = y, flags = flags } } };
    }

    public static Point Relative(int dx, int dy)
    {
        if (dx < -32767 || dx > 32767 || dy < -32767 || dy > 32767)
            throw new ArgumentOutOfRangeException("dx/dy");
        Send(new[] { Pointer(dx, dy, 1) });
        System.Threading.Thread.Sleep(8);
        return Cursor.Position;
    }

    public static void PointAt(int x, int y, bool click)
    {
        Rectangle area = Screen.PrimaryScreen.Bounds;
        if (!area.Contains(x, y)) throw new ArgumentOutOfRangeException("coordinates");
        // Pixel centers in the 16-bit normalized coordinate space of the primary display.
        Event move = Pointer((int)((x + 0.5) * 65536 / area.Width),
                             (int)((y + 0.5) * 65536 / area.Height), 0x8001);
        if (click) Send(new[] { move, Pointer(0, 0, 2), Pointer(0, 0, 4) });
        else Send(new[] { move });
    }

    // Preview and privileged CLI requests share a worker. Losing window focus
    // must only clean up gestures that originated in the preview.
    private static readonly HashSet<int> cli = new HashSet<int>();
    private static readonly HashSet<int> preview = new HashSet<int>();

    private static int PhysicalCode(int code)
    {
        if (code == (int)Keys.ControlKey) return (int)Keys.LControlKey;
        if (code == (int)Keys.ShiftKey) return (int)Keys.LShiftKey;
        if (code == (int)Keys.Menu) return (int)Keys.LMenu;
        return code;
    }

    private static void Transition(int code, bool down, bool manual, Event input)
    {
        var owner = manual ? preview : cli;
        var other = manual ? cli : preview;
        // A global release may also have come from the other worker.
        if (!down && other.Contains(code) && GetAsyncKeyState(code) < 0)
        {
            owner.Remove(code);
            return;
        }
        Send(new[] { input });
        if (down) owner.Add(code); else owner.Remove(code);
    }

    public static void VerifyPosition(int x, int y)
    {
        var expected = new Point(x, y);
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (Cursor.Position == expected) return;
            System.Threading.Thread.Sleep(2);
        }
        if (Cursor.Position != expected) throw new InvalidOperationException(Strings.PointerDidNotMove);
    }

    public static void Button(string button, bool down, bool manual = false)
    {
        uint flag;
        int code;
        switch ((button ?? "").ToLowerInvariant())
        {
            case "left": flag = 2u; code = 1; break;
            case "right": flag = 8u; code = 2; break;
            case "middle": flag = 32u; code = 4; break;
            default: throw new ArgumentException(Strings.ErrorButton);
        }
        Transition(code, down, manual, Pointer(0, 0, down ? flag : flag << 1));
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int code);

    public static object ReleaseAll()
    {
        var events = new List<Event>();
        var released = new List<int>();
        // Include keys held by other input sources in this desktop, not just our own list.
        for (int code = 1; code <= 254; code++)
        {
            bool down = GetAsyncKeyState(code) < 0 || cli.Contains(code) || preview.Contains(code);
            if (!down) continue;
            switch (code)
            {
                case 1: events.Add(Pointer(0, 0, 4)); break;
                case 2: events.Add(Pointer(0, 0, 16)); break;
                case 4: events.Add(Pointer(0, 0, 64)); break;
                case 5: case 6:
                    Event mouse = Pointer(0, 0, 256);
                    mouse.payload.mouse.data = code - 4;
                    events.Add(mouse);
                    break;
                default: events.Add(Key((ushort)code, 0, Flags((Keys)code) | 2)); break;
            }
            released.Add(code);
        }
        if (events.Count > 0) Send(events.ToArray());
        cli.Clear();
        preview.Clear();
        return new { ok = true, released };
    }

    public static void Release(bool manual)
    {
        foreach (int code in new List<int>(manual ? preview : cli))
        {
            try
            {
                if (code == 1 || code == 2 || code == 4)
                    Button(code == 1 ? "left" : code == 2 ? "right" : "middle", false, manual);
                else PhysicalKey(code, false, manual);
            }
            catch (Win32Exception) { } // Still attempt the remaining key-up events.
        }
    }

    public static void ValidateWheel(int delta, int deltaX = 0)
    {
        if ((delta == 0 && deltaX == 0) || delta < -12000 || delta > 12000 || deltaX < -12000 || deltaX > 12000)
            throw new ArgumentOutOfRangeException("delta");
    }

    public static void Wheel(int delta, int deltaX = 0)
    {
        ValidateWheel(delta, deltaX);
        var events = new List<Event>();
        if (delta != 0)
        {
            Event vertical = Pointer(0, 0, 0x800);
            vertical.payload.mouse.data = delta;
            events.Add(vertical);
        }
        if (deltaX != 0)
        {
            Event horizontal = Pointer(0, 0, 0x1000);
            horizontal.payload.mouse.data = deltaX;
            events.Add(horizontal);
        }
        Send(events.ToArray());
    }

    public static void Click(int x, int y, string button = "left", int count = 1, string[] modifiers = null)
    {
        if (count < 1 || count > 3) throw new ArgumentOutOfRangeException("count");
        string normalized = string.IsNullOrEmpty(button) ? "left" : button.ToLowerInvariant();
        if (normalized != "left" && normalized != "right" && normalized != "middle")
            throw new ArgumentException(Strings.ErrorButton);
        var held = new List<int>();
        try
        {
            if (modifiers != null && modifiers.Length > 0)
            {
                string[] names = Expand(modifiers);
                foreach (string name in names)
                {
                    int code = KeyCode(name);
                    int physical = PhysicalCode(code);
                    if (GetAsyncKeyState(physical) >= 0)
                    {
                        PhysicalKey(code, true);
                        held.Add(code);
                    }
                }
            }
            PointAt(x, y, false);
            for (int i = 0; i < count; i++)
            {
                Button(normalized, true);
                Button(normalized, false);
            }
        }
        finally
        {
            for (int i = held.Count - 1; i >= 0; i--)
                PhysicalKey(held[i], false);
        }
    }

    public static void Drag(int x, int y, int endX, int endY, string button = "left")
    {
        DragPath(new[] { new Point(x, y), new Point(endX, endY) }, button);
    }

    public static void DragPath(Point[] path, string button = "left")
    {
        if (path == null || path.Length < 2) throw new ArgumentException(Strings.ErrorDestination);
        Rectangle area = Screen.PrimaryScreen.Bounds;
        foreach (Point pt in path)
            if (!area.Contains(pt)) throw new ArgumentOutOfRangeException("destination");
        string normalized = string.IsNullOrEmpty(button) ? "left" : button.ToLowerInvariant();
        if (normalized != "left" && normalized != "right" && normalized != "middle")
            throw new ArgumentException(Strings.ErrorButton);
        PointAt(path[0].X, path[0].Y, false);
        Button(normalized, true);
        try
        {
            int stepsPerSegment = Math.Max(4, 16 / (path.Length - 1));
            for (int seg = 0; seg < path.Length - 1; seg++)
            {
                Point start = path[seg], end = path[seg + 1];
                for (int step = 1; step <= stepsPerSegment; step++)
                {
                    System.Threading.Thread.Sleep(16);
                    PointAt(start.X + (end.X - start.X) * step / stepsPerSegment,
                            start.Y + (end.Y - start.Y) * step / stepsPerSegment, false);
                }
            }
        }
        finally { Button(normalized, false); }
    }

    private static Event Key(ushort key, ushort scan, uint flags)
    {
        // Chromium builds KeyboardEvent.code from the scan field even for a
        // virtual-key event. Preserve virtual-key semantics while supplying
        // the physical position. Unicode and scan-only events have wVk == 0.
        if (key != 0 && scan == 0)
            scan = (ushort)(MapVirtualKeyEx(key, 4, ForegroundLayout(Session.GetForegroundWindow())) & 255);
        return new Event { type = 1, payload = new Payload {
            keyboard = new Keyboard { key = key, scan = scan, flags = flags } } };
    }

    public static void Text(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 4096)
            throw new ArgumentException(Strings.ErrorTextLength);
        var events = new List<Event>();
        foreach (char c in text)
        {
            events.Add(Key(0, c, 4)); // KEYEVENTF_UNICODE
            events.Add(Key(0, c, 6)); // KEYEVENTF_UNICODE | KEYEVENTF_KEYUP
        }
        Send(events.ToArray());
    }

    private static uint Flags(Keys key)
    {
        return (key >= Keys.PageUp && key <= Keys.Down) || key == Keys.Delete ||
            key == Keys.Insert || key == Keys.RControlKey || key == Keys.RMenu || key == Keys.Divide ||
            key == Keys.LWin || key == Keys.RWin ? 1u : 0u;
    }

    public static void PhysicalKey(int code, bool down, bool manual = false)
    {
        if (code < 8 || code > 254) throw new ArgumentOutOfRangeException("code");
        Transition(PhysicalCode(code), down, manual, Key((ushort)code, 0, Flags((Keys)code) | (down ? 0u : 2u)));
    }

    public static int KeyCode(string name)
    {
        if (name == null) throw new ArgumentException(Strings.ErrorKey);
        string raw = name.Trim();
        if (raw.Length == 1)
        {
            char ch = raw[0];
            if (ch >= '0' && ch <= '9') return ch;
            switch (ch)
            {
                case '+': case '=': return (int)Keys.Oemplus;
                case '-': return (int)Keys.OemMinus;
                case ',': return (int)Keys.Oemcomma;
                case '.': return (int)Keys.OemPeriod;
                case '/': return (int)Keys.OemQuestion;
                case '\\': return (int)Keys.Oem5;
                case ';': return (int)Keys.Oem1;
                case '\'': return (int)Keys.Oem7;
                case '[': return (int)Keys.OemOpenBrackets;
                case ']': return (int)Keys.Oem6;
                case '`': return (int)Keys.Oemtilde;
            }
        }
        switch (raw.ToLowerInvariant())
        {
            case "plus": case "equal": case "equals": return (int)Keys.Oemplus;
            case "minus": case "hyphen": return (int)Keys.OemMinus;
            case "comma": return (int)Keys.Oemcomma;
            case "period": case "dot": return (int)Keys.OemPeriod;
            case "slash": return (int)Keys.OemQuestion;
            case "backslash": return (int)Keys.Oem5;
            case "semicolon": return (int)Keys.Oem1;
            case "apostrophe": case "quote": return (int)Keys.Oem7;
            case "bracketleft": return (int)Keys.OemOpenBrackets;
            case "bracketright": return (int)Keys.Oem6;
            case "grave": case "backquote": return (int)Keys.Oemtilde;
            case "ctrl": case "control": return (int)Keys.ControlKey;
            case "control_l": case "lctrl": case "controlleft": return (int)Keys.LControlKey;
            case "control_r": case "rctrl": case "controlright": return (int)Keys.RControlKey;
            case "alt": case "option": return (int)Keys.Menu;
            case "alt_l": case "lalt": case "altleft": return (int)Keys.LMenu;
            case "alt_r": case "ralt": case "altright": case "altgr": return (int)Keys.RMenu;
            case "win": case "win_l": case "lwin": case "super": case "super_l":
            case "meta": case "meta_l": case "metaleft": case "cmd": case "command": case "windows":
                return (int)Keys.LWin;
            case "win_r": case "rwin": case "super_r": case "meta_r": case "metaright":
                return (int)Keys.RWin;
            case "shift": return (int)Keys.ShiftKey;
            case "shift_l": case "lshift": case "shiftleft": return (int)Keys.LShiftKey;
            case "shift_r": case "rshift": case "shiftright": return (int)Keys.RShiftKey;
            case "esc": case "escape": return (int)Keys.Escape;
            case "backspace": case "back_space": case "bs": return (int)Keys.Back;
            case "kp_enter": case "numpadenter": return (int)Keys.Return;
            case "spacebar": return (int)Keys.Space;
            case "del": return (int)Keys.Delete;
            case "ins": return (int)Keys.Insert;
            case "arrowup": return (int)Keys.Up;
            case "arrowdown": return (int)Keys.Down;
            case "arrowleft": return (int)Keys.Left;
            case "arrowright": return (int)Keys.Right;
            case "page_up": case "pgup": case "prior": return (int)Keys.PageUp;
            case "page_down": case "pgdn": case "next": return (int)Keys.PageDown;
            case "caps_lock": case "capslock": return (int)Keys.Capital;
            case "num_lock": case "numlock": return (int)Keys.NumLock;
            case "scroll_lock": case "scrolllock": return (int)Keys.Scroll;
            case "print": case "printscreen": case "prtsc": case "sys_req": return (int)Keys.PrintScreen;
            case "break": return (int)Keys.Pause;
            case "contextmenu": return (int)Keys.Apps;
        }
        Keys key;
        if (string.IsNullOrEmpty(raw) || !char.IsLetter(raw[0]) || raw.Contains(",") ||
            !Enum.TryParse(raw, true, out key) || (int)key < 8 || (int)key > 254 || !Enum.IsDefined(typeof(Keys), key))
            throw new ArgumentException(Strings.ErrorKey);
        return (int)key;
    }

    private static string[] Expand(string[] keys)
    {
        if (keys == null) throw new ArgumentException(Strings.ErrorMissingKeys);
        var result = new List<string>();
        foreach (string group in keys)
        {
            if (group == null) throw new ArgumentException(Strings.ErrorKey);
            string trimmed = group.Trim();
            if (trimmed == "+") { result.Add("+"); continue; }
            bool trailingPlus = trimmed.EndsWith("++", StringComparison.Ordinal);
            string body = trailingPlus ? trimmed.Substring(0, trimmed.Length - 2) : trimmed;
            if (body.Length > 0)
                foreach (string name in body.Split('+')) result.Add(name.Trim());
            if (trailingPlus) result.Add("+");
        }
        if (result.Count < 1 || result.Count > 8) throw new ArgumentException(Strings.ErrorChord);
        var distinct = new HashSet<int>();
        foreach (string key in result)
            if (!distinct.Add(PhysicalCode(KeyCode(key)))) throw new ArgumentException(Strings.ErrorHeldKey);
        return result.ToArray();
    }

    public static string[] NormalizeChord(string[] keys, string name)
    {
        if (keys != null && keys.Length > 0) return keys;
        if (!string.IsNullOrEmpty(name)) return new[] { name };
        throw new ArgumentException(Strings.ErrorMissingKeys);
    }

    public static void Hold(string[] chord, bool down)
    {
        string[] names = Expand(chord);
        if (!down) Array.Reverse(names);
        foreach (string key in names) PhysicalKey(KeyCode(key), down);
    }

    public static void Hold(string chord, bool down)
    {
        Hold(new[] { chord }, down);
    }

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr pid);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyEx(uint code, uint map, IntPtr layout);

    private static IntPtr ForegroundLayout(IntPtr window)
    {
        return GetKeyboardLayout(GetWindowThreadProcessId(window, IntPtr.Zero));
    }

    public static object Timed(string[] chord, int duration, bool scan, IntPtr window, Action check)
    {
        if (duration < 1 || duration > 10000) throw new ArgumentOutOfRangeException("duration");
        string[] names = Expand(chord);
        var down = new Event[names.Length];
        var up = new Event[names.Length];
        IntPtr layout = ForegroundLayout(window);
        for (int i = 0; i < names.Length; i++)
        {
            int code = KeyCode(names[i]);
            if (GetAsyncKeyState(code) < 0)
                throw new ArgumentException(Strings.ErrorHeldKey);
            uint flags = Flags((Keys)code);
            ushort vk = (ushort)code;
            uint mapped = MapVirtualKeyEx(vk, 4, layout); // MAPVK_VK_TO_VSC_EX
            ushort hardware = (ushort)(mapped & 255);
            if (scan)
            {
                if (hardware == 0 || (mapped >> 8) == 0xe1) throw new ArgumentException(Strings.ErrorKey);
                vk = 0;
                flags = 8u | ((mapped >> 8) == 0xe0 ? 1u : 0u);
            }
            down[i] = Key(vk, hardware, flags);
            up[up.Length - 1 - i] = Key(vk, hardware, flags | 2u);
        }
        check();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            Send(down);
            for (;;)
            {
                int remaining = duration - (int)timer.ElapsedMilliseconds;
                if (remaining <= 0) break;
                System.Threading.Thread.Sleep(Math.Min(remaining, 40));
                check();
            }
        }
        finally { Send(up); }
        return new { ok = true, elapsedMs = timer.ElapsedMilliseconds };
    }

    public static void Chord(string[] keys)
    {
        keys = Expand(keys);
        var down = new List<Event>();
        var up = new List<Event>();
        foreach (string name in keys)
        {
            var key = (Keys)KeyCode(name);
            uint flags = Flags(key);
            int code = PhysicalCode((int)key);
            bool held = (cli.Contains(code) || preview.Contains(code)) && GetAsyncKeyState(code) < 0;
            down.Add(Key((ushort)key, 0, flags));
            if (!held) up.Add(Key((ushort)key, 0, flags | 2u));
        }
        up.Reverse();
        down.AddRange(up);
        Send(down.ToArray());
    }
}
