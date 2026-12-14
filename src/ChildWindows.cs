using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal static class ChildWindows
{
    private delegate bool Visitor(IntPtr hwnd, IntPtr param);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Visitor visitor, IntPtr param);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder title, int capacity);

    public static object ListOrFocus(long? handle)
    {
        var windows = new List<object>();
        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr hwnd, IntPtr unused) {
            if (!IsWindowVisible(hwnd)) return true;
            int pid;
            GetWindowThreadProcessId(hwnd, out pid);
            var title = new StringBuilder(512);
            if (GetWindowText(hwnd, title, title.Capacity) == 0) return true;
            try
            {
                using (var process = Process.GetProcessById(pid))
                {
                    if (process.SessionId != Session.Current) return true;
                    if (hwnd.ToInt64() == handle) found = hwnd;
                    windows.Add(new { hwnd = hwnd.ToInt64(), pid, process = process.ProcessName,
                        title = title.ToString(), minimized = IsIconic(hwnd), active = hwnd == Session.GetForegroundWindow() });
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return true;
        }, IntPtr.Zero);
        if (!handle.HasValue) return new { ok = true, session = Session.Current, windows };
        if (found == IntPtr.Zero) throw new ArgumentException(Strings.ErrorWindow);
        if (IsIconic(found)) { ShowWindowAsync(found, 9); Thread.Sleep(120); }
        SetForegroundWindow(found);
        Thread.Sleep(80);
        if (Session.GetForegroundWindow() != found) throw new InvalidOperationException(Strings.ErrorFocus);
        return new { ok = true, hwnd = handle };
    }

    public static object Wait(string name, int timeout)
    {
        if (string.IsNullOrWhiteSpace(name) || timeout < 0 || timeout > 10000)
            throw new ArgumentException(Strings.ErrorWait);
        var watch = Stopwatch.StartNew();
        do
        {
            int pid;
            GetWindowThreadProcessId(Session.GetForegroundWindow(), out pid);
            try
            {
                using (var p = Process.GetProcessById(pid))
                    if (string.Equals(p.ProcessName, name, StringComparison.OrdinalIgnoreCase))
                        return new { ok = true, pid, process = name, elapsedMs = watch.ElapsedMilliseconds };
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            Thread.Sleep(75);
        } while (watch.ElapsedMilliseconds < timeout);
        throw new TimeoutException(Strings.ErrorWaitTimeout);
    }
}
