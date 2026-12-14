using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal static class Worker
{
    private sealed class InputBlockedException : InvalidOperationException
    {
        public InputBlockedException() : base(Strings.AdminInputBlocked) { }
    }

    // SendInput can report a full event count even though Windows discards
    // input for a higher-integrity foreground window.
    private static void CheckInput(int pid)
    {
        if (!Privileges.Administrator && (pid <= 0 || Privileges.Elevated(pid) != false))
            throw new InputBlockedException();
    }

    internal static void CheckPoint(int x, int y, int? expected = null)
    {
        if (expected.HasValue || !Privileges.Administrator)
        {
            int target;
            GetWindowThreadProcessId(WindowFromPoint(new Point(x, y)), out target);
            if (expected.HasValue && target != expected.Value)
                throw new GuardException("target_changed", Strings.ErrorTarget);
            CheckInput(target);
        }
    }

    private sealed class Request
    {
        public long? hwnd { get; set; }
        public int? timeout { get; set; }
        public int? duration { get; set; }
        public int tolerance { get; set; }
        public string rgb { get; set; }
        public int? dx { get; set; }
        public int? dy { get; set; }
        public int? width { get; set; }
        public int? height { get; set; }
        public string name { get; set; }
        public string program { get; set; }
        public string[] args { get; set; }
        public string button { get; set; }
        public bool? mute { get; set; }
        public int code { get; set; }
        public int delta { get; set; }
        public int? endX { get; set; }
        public int? endY { get; set; }
        public string op { get; set; }
        public int? x { get; set; }
        public int? y { get; set; }
        public string text { get; set; }
        public string[] keys { get; set; }
        public string id { get; set; }
        public bool manual { get; set; }
        public bool desktop { get; set; }
        public int? session { get; set; }
        public int? pid { get; set; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int left, top, right, bottom; }
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int length);
    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Point point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(IntPtr dest, int x, int y, int width, int height, IntPtr src, int sx, int sy, uint op);
    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr mode);

    internal static void CopyPixels(Bitmap bitmap, int x = 0, int y = 0)
    {
        using (var g = Graphics.FromImage(bitmap))
        {
            IntPtr source = GetDC(IntPtr.Zero);
            if (source == IntPtr.Zero) throw new InvalidOperationException(Strings.ErrorCapture);
            try
            {
                IntPtr dest = g.GetHdc();
                try
                {
                    if (!BitBlt(dest, 0, 0, bitmap.Width, bitmap.Height, source, x, y, 0x40CC0020))
                        throw new System.ComponentModel.Win32Exception(); // SRCCOPY | CAPTUREBLT
                }
                finally { g.ReleaseHdc(dest); }
            }
            finally { ReleaseDC(IntPtr.Zero, source); }
        }
    }

    private static string Capture(Rectangle area, bool preview = false)
    {
        using (var png = new MemoryStream())
        using (var bitmap = new Bitmap(area.Width, area.Height, PixelFormat.Format24bppRgb))
        {
            CopyPixels(bitmap);
            bitmap.Save(png, preview ? ImageFormat.Jpeg : ImageFormat.Png);
            return Convert.ToBase64String(png.ToArray());
        }
    }

    private sealed class GuardException : InvalidOperationException
    {
        public readonly string Code;
        public GuardException(string code, string error) : base(error) { Code = code; }
    }

    private static void CheckForeground(int? expected)
    {
        if (!expected.HasValue) return;
        int actual;
        GetWindowThreadProcessId(Session.GetForegroundWindow(), out actual);
        if (actual <= 0 || expected != actual)
            throw new GuardException("foreground_changed", Strings.ErrorForeground);
    }

    private static object Execute(Request request)
    {
        if (request == null) throw new ArgumentException(Strings.ErrorJson);
        if (request.session.HasValue && request.session.Value != Session.Current)
            throw new GuardException("stale_session", Strings.ErrorStale);
        IntPtr hwnd = Session.GetForegroundWindow();
        int pid;
        GetWindowThreadProcessId(hwnd, out pid);
        if (request.pid.HasValue && (pid <= 0 || request.pid.Value != pid))
            throw new GuardException("foreground_changed", Strings.ErrorForeground);
        Rectangle area = Screen.PrimaryScreen.Bounds;
        switch (request.op)
        {
            case "run": return ChildProcess.Start(request.program, request.args);
            case "windows": return ChildWindows.ListOrFocus(null);
            case "focus":
                if (!request.hwnd.HasValue) throw new ArgumentException(Strings.ErrorHwnd);
                return ChildWindows.ListOrFocus(request.hwnd);
            case "wait": return ChildWindows.Wait(request.name, request.timeout ?? 3000);
            case "pixel":
            case "wait-pixel":
                if (request.op == "wait-pixel" && request.rgb == null) throw new ArgumentException(Strings.ErrorColor);
                return Pixels.Sample(area, request.x.Value, request.y.Value, request.rgb, request.tolerance,
                    request.timeout ?? 3000, () => CheckForeground(request.pid));
            case "find-color":
                var region = request.x.HasValue || request.y.HasValue || request.width.HasValue || request.height.HasValue
                    ? new Rectangle(request.x.Value, request.y.Value, request.width.Value, request.height.Value) : area;
                return Pixels.Find(area, request.rgb, request.tolerance, region);
            case "inspect": return new ChildAutomation(area.Width, area.Height).At(request.x.Value, request.y.Value);
            case "find": return new ChildAutomation(area.Width, area.Height).Observe(hwnd, request.desktop, null, request.name);
            case "audio": return Audio.Query(request.mute);
            case "info":
                Rect rect;
                if (!GetWindowRect(hwnd, out rect) || pid == 0)
                    throw new InvalidOperationException(Strings.ErrorNoWindow);
                using (var process = Process.GetProcessById(pid))
                {
                    Point mouse = Cursor.Position;
                    var name = new System.Text.StringBuilder(256);
                    GetClassName(hwnd, name, name.Capacity);
                    bool? foregroundElevated = Privileges.Elevated(pid);
                    return new { ok = true, session = Session.Current, width = area.Width, height = area.Height,
                        workerElevated = Privileges.Administrator, foregroundElevated,
                        inputRestricted = !Privileges.Administrator && foregroundElevated != false,
                        pid, process = process.ProcessName, windowClass = name.ToString(), rect.left, rect.top, rect.right, rect.bottom,
                        mouseX = mouse.X, mouseY = mouse.Y };
                }
            case "tree":
            case "observe":
                return new ChildAutomation(area.Width, area.Height).Observe(hwnd, request.desktop,
                    request.op == "observe" ? Capture(area) : null);
            case "click-id":
                CheckInput(pid);
                return ChildAutomation.Click(request.id, request.pid);
            case "screenshot":
                return new { ok = true, session = Session.Current, width = area.Width, height = area.Height, png = Capture(area) };
            case "keydown":
            case "keyup":
                if (request.op == "keydown") CheckInput(pid);
                if (request.name != null) Input.Hold(request.name, request.op == "keydown");
                else Input.PhysicalKey(request.code, request.op == "keydown", true);
                break;
            case "release": return Input.ReleaseAll();
            case "release-preview": Input.Release(true); break;
            case "move-by":
                CheckInput(pid);
                Point pos = Input.Relative(request.dx.Value, request.dy.Value);
                return new { ok = true, session = Session.Current, mouseX = pos.X, mouseY = pos.Y };
            case "hold":
            case "scan":
                CheckInput(pid);
                return Input.Timed(request.name, request.duration ?? (request.op == "scan" ? 80 : 0),
                    request.op == "scan", hwnd, () => CheckForeground(pid));
            case "press":
            case "lift":
            case "scroll":
            case "drag":
            case "right":
            case "double":
            case "click":
            case "move":
                if (!request.x.HasValue || !request.y.HasValue) throw new ArgumentException(Strings.ErrorCoordinates);
                int x = request.x.Value, y = request.y.Value;
                if (!area.Contains(x, y)) throw new ArgumentOutOfRangeException("coordinates");
                if ((request.op == "press" || request.op == "lift") && request.button != "left" && request.button != "right")
                    throw new ArgumentException(Strings.ErrorButton);
                if (request.op == "scroll" && (request.delta == 0 || request.delta < -12000 || request.delta > 12000))
                    throw new ArgumentOutOfRangeException("delta");
                if (request.op != "lift")
                {
                    CheckInput(pid);
                    CheckPoint(x, y, request.op == "move" ? null : request.pid);
                }
                else if (request.pid.HasValue) CheckPoint(x, y, request.pid);
                if (request.op == "drag")
                {
                    if (!request.endX.HasValue || !request.endY.HasValue) throw new ArgumentException(Strings.ErrorDestination);
                    CheckPoint(request.endX.Value, request.endY.Value);
                    Input.Drag(x, y, request.endX.Value, request.endY.Value);
                    break;
                }
                Input.PointAt(x, y, request.op == "click" || request.op == "double");
                if (request.op == "move") Input.VerifyPosition(x, y);
                if (request.op == "double") Input.PointAt(x, y, true);
                if (request.op == "press" || request.op == "lift") Input.Button(request.button, request.op == "press", request.manual);
                if (request.op == "right") { Input.Button("right", true); Input.Button("right", false); }
                if (request.op == "scroll") Input.Wheel(request.delta);
                break;
            case "text": CheckInput(pid); Input.Text(request.text); break;
            case "key": CheckInput(pid); Input.Chord(request.keys); break;
            default: throw new ArgumentException(Strings.ErrorOperation);
        }
        return new { ok = true };
    }

    [MTAThread]
    private static int Main(string[] args)
    {
        try
        {
            try { if (!SetProcessDpiAwarenessContext(new IntPtr(-4))) Session.SetProcessDPIAware(); }
            catch (EntryPointNotFoundException) { Session.SetProcessDPIAware(); }
            int parent, child;
            if ((args.Length != 3 && args.Length != 4) || !int.TryParse(args[0], out parent) || !int.TryParse(args[1], out child) ||
                child <= 0 || child == parent || child != Session.Current || child == Session.WTSGetActiveConsoleSessionId())
                return 2;
            bool standard = args.Length == 4 && args[3] == "--standard";
            if (standard && Privileges.Administrator) return 2;
            using (var pipe = new NamedPipeClientStream(".", args[2], PipeDirection.InOut,
                PipeOptions.None, TokenImpersonationLevel.Identification))
            {
                pipe.Connect(15000);
                Link.VerifyPeer(pipe, parent, false);
                if (!standard)
                {
                    // Audio components are optional on some Windows editions.
                    try { Audio.Query(true); }
                    catch (Exception) { }
                }
                if (!standard && args.Length == 4)
                {
                    var thread = new System.Threading.Thread(() => FrameStream.Run(args[3], parent));
                    thread.IsBackground = true;
                    thread.Start();
                }
                var reader = new StreamReader(pipe, Link.Utf8);
                var writer = new StreamWriter(pipe, Link.Utf8) { AutoFlush = true };
                var json = new JavaScriptSerializer { MaxJsonLength = 65536, RecursionLimit = 8 };
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (Session.State(child) != 0 || child == Session.WTSGetActiveConsoleSessionId())
                        return 3;
                    string response;
                    try
                    {
                        var command = json.Deserialize<Request>(line);
                        response = command != null && command.op == "preview"
                            ? "JPEG " + Capture(Screen.PrimaryScreen.Bounds, true) : Link.Encode(Execute(command));
                    }
                    catch (InputBlockedException e)
                    {
                        response = Link.Encode(new { ok = false, code = "input_restricted", error = e.Message });
                    }
                    catch (GuardException e) { response = Link.Encode(new { ok = false, code = e.Code, error = e.Message }); }
                    catch (TimeoutException e) { response = Link.Encode(new { ok = false, code = "timeout", error = e.Message }); }
                    catch (ArgumentException e) { response = Link.Encode(new { ok = false, code = "invalid_argument", error = e.Message }); }
                    catch (Exception e) { response = Link.Encode(new { ok = false, code = "operation_failed", error = e.Message }); }
                    writer.WriteLine(response);
                }
            }
            return 0;
        }
        catch (Exception) { return 1; }
        finally { Input.Release(true); Input.Release(false); }
    }
}
