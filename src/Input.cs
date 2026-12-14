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
        uint flag = button == "right" ? 8u : button == "left" ? 2u : 0u;
        if (flag == 0) throw new ArgumentException(Strings.ErrorButton);
        Transition(flag == 2 ? 1 : 2, down, manual, Pointer(0, 0, down ? flag : flag << 1));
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
                if (code == 1 || code == 2) Button(code == 1 ? "left" : "right", false, manual);
                else PhysicalKey(code, false, manual);
            }
            catch (Win32Exception) { } // Still attempt the remaining key-up events.
        }
    }

    public static void Wheel(int delta)
    {
        if (delta == 0 || delta < -12000 || delta > 12000) throw new ArgumentOutOfRangeException("delta");
        Event e = Pointer(0, 0, 0x800);
        e.payload.mouse.data = delta;
        Send(new[] { e });
    }

    public static void Drag(int x, int y, int endX, int endY)
    {
        if (!Screen.PrimaryScreen.Bounds.Contains(endX, endY)) throw new ArgumentOutOfRangeException("destination");
        PointAt(x, y, false);
        Button("left", true);
        try
        {
            for (int step = 1; step <= 16; step++)
            {
                System.Threading.Thread.Sleep(16);
                PointAt(x + (endX - x) * step / 16, y + (endY - y) * step / 16, false);
            }
        }
        finally { Button("left", false); }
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
        switch ((name ?? "").ToLowerInvariant())
        {
            case "plus": return (int)Keys.Oemplus;
            case "minus": return (int)Keys.OemMinus;
            case "ctrl": case "control": return (int)Keys.ControlKey;
            case "alt": return (int)Keys.Menu;
            case "win": return (int)Keys.LWin;
            case "shift": return (int)Keys.ShiftKey;
            case "esc": return (int)Keys.Escape;
            case "backspace": return (int)Keys.Back;
        }
        Keys key;
        if (name != null && name.Length == 1 && name[0] >= '0' && name[0] <= '9') return name[0];
        if (string.IsNullOrEmpty(name) || !char.IsLetter(name[0]) || name.Contains(",") ||
            !Enum.TryParse(name, true, out key) || (int)key < 8 || (int)key > 254 || !Enum.IsDefined(typeof(Keys), key))
            throw new ArgumentException(Strings.ErrorKey);
        return (int)key;
    }

    private static string[] Expand(string[] keys)
    {
        if (keys == null) throw new ArgumentException(Strings.ErrorMissingKeys);
        var result = new List<string>();
        foreach (string group in keys)
            foreach (string name in group.Split('+')) result.Add(name.Trim());
        if (result.Count < 1 || result.Count > 8) throw new ArgumentException(Strings.ErrorChord);
        var distinct = new HashSet<int>();
        foreach (string key in result)
            if (!distinct.Add(PhysicalCode(KeyCode(key)))) throw new ArgumentException(Strings.ErrorHeldKey);
        return result.ToArray();
    }

    public static void Hold(string chord, bool down)
    {
        string[] names = Expand(new[] { chord });
        if (!down) Array.Reverse(names);
        foreach (string key in names) PhysicalKey(KeyCode(key), down);
    }

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr pid);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyEx(uint code, uint map, IntPtr layout);

    private static IntPtr ForegroundLayout(IntPtr window)
    {
        return GetKeyboardLayout(GetWindowThreadProcessId(window, IntPtr.Zero));
    }

    public static object Timed(string chord, int duration, bool scan, IntPtr window, Action check)
    {
        if (duration < 1 || duration > 10000) throw new ArgumentOutOfRangeException("duration");
        string[] names = Expand(new[] { chord });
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
