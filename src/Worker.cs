using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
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

    private sealed class PointInput
    {
        public int? x { get; set; }
        public int? y { get; set; }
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
        public int? deltaX { get; set; }
        public int? scrollX { get; set; }
        public int? scrollY { get; set; }
        public int? scroll_x { get; set; }
        public int? scroll_y { get; set; }
        public string direction { get; set; }
        public string scroll_direction { get; set; }
        public int? amount { get; set; }
        public int? scroll_amount { get; set; }
        public int? width { get; set; }
        public int? height { get; set; }
        public int? maxWidth { get; set; }
        public int? maxHeight { get; set; }
        public int? maxNodes { get; set; }
        public string role { get; set; }
        public string name { get; set; }
        public string program { get; set; }
        public string[] args { get; set; }
        public string button { get; set; }
        public int? count { get; set; }
        public bool? mute { get; set; }
        public int code { get; set; }
        public int? delta { get; set; }
        public int? endX { get; set; }
        public int? endY { get; set; }
        public string op { get; set; }
        public string action { get; set; }
        public int? x { get; set; }
        public int? y { get; set; }
        public int[] coordinate { get; set; }
        public int[] startCoordinate { get; set; }
        public int[] start_coordinate { get; set; }
        public int[] region { get; set; }
        public PointInput[] path { get; set; }
        public string text { get; set; }
        public object keys { get; set; }
        public object modifiers { get; set; }
        public string id { get; set; }
        public string coordSpace { get; set; }
        public string coord_space { get; set; }
        public bool clear { get; set; }
        public bool manual { get; set; }
        public bool desktop { get; set; }
        public bool observe { get; set; }
        public bool screenshot { get; set; }
        public Request[] actions { get; set; }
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

    private static string Capture(Rectangle area, bool preview, Rectangle? crop, int? maxWidth, int? maxHeight,
        out int imageWidth, out int imageHeight)
    {
        Rectangle src = crop ?? area;
        if (src.Width <= 0 || src.Height <= 0 || src.Width > area.Width || src.Height > area.Height ||
            !area.Contains(src.Location) || !area.Contains(src))
            throw new ArgumentOutOfRangeException("region");
        if ((maxWidth.HasValue && (maxWidth.Value < 64 || maxWidth.Value > 4096)) ||
            (maxHeight.HasValue && (maxHeight.Value < 64 || maxHeight.Value > 4096)))
            throw new ArgumentOutOfRangeException("maxWidth/maxHeight");

        imageWidth = src.Width;
        imageHeight = src.Height;
        double scale = 1.0;
        if (maxWidth.HasValue && src.Width > maxWidth.Value)
            scale = Math.Min(scale, (double)maxWidth.Value / src.Width);
        if (maxHeight.HasValue && src.Height > maxHeight.Value)
            scale = Math.Min(scale, (double)maxHeight.Value / src.Height);
        if (scale < 1.0)
        {
            imageWidth = Math.Max(1, (int)Math.Round(src.Width * scale));
            imageHeight = Math.Max(1, (int)Math.Round(src.Height * scale));
        }

        using (var png = new MemoryStream())
        using (var captured = new Bitmap(src.Width, src.Height, PixelFormat.Format24bppRgb))
        {
            CopyPixels(captured, src.X, src.Y);
            if (imageWidth == src.Width && imageHeight == src.Height)
            {
                captured.Save(png, preview ? ImageFormat.Jpeg : ImageFormat.Png);
            }
            else
            {
                using (var scaled = new Bitmap(imageWidth, imageHeight, PixelFormat.Format24bppRgb))
                using (var g = Graphics.FromImage(scaled))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.DrawImage(captured, new Rectangle(0, 0, imageWidth, imageHeight),
                        new Rectangle(0, 0, src.Width, src.Height), GraphicsUnit.Pixel);
                    scaled.Save(png, preview ? ImageFormat.Jpeg : ImageFormat.Png);
                }
            }
            return Convert.ToBase64String(png.ToArray());
        }
    }

    private static string Capture(Rectangle area, bool preview = false)
    {
        int w, h;
        return Capture(area, preview, null, null, null, out w, out h);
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

    private static bool IsNorm1000(Request request)
    {
        string value = request.coordSpace ?? request.coord_space;
        if (string.IsNullOrEmpty(value)) return false;
        string lower = value.ToLowerInvariant();
        if (lower == "pixel" || lower == "pixels") return false;
        if (lower == "norm1000" || lower == "normalized") return true;
        throw new ArgumentException(Strings.ErrorCoordSpace);
    }

    private static int MapX(int value, Rectangle area, bool norm)
    {
        if (!norm) return value;
        if (value < 0 || value > 1000) throw new ArgumentOutOfRangeException("coordinates");
        return Math.Min(area.Width - 1, Math.Max(0, (int)Math.Round(value * (area.Width - 1) / 1000.0)));
    }

    private static int MapY(int value, Rectangle area, bool norm)
    {
        if (!norm) return value;
        if (value < 0 || value > 1000) throw new ArgumentOutOfRangeException("coordinates");
        return Math.Min(area.Height - 1, Math.Max(0, (int)Math.Round(value * (area.Height - 1) / 1000.0)));
    }

    private static Rectangle MapRegion(Rectangle area, int x, int y, int width, int height, bool norm)
    {
        if (!norm)
        {
            if (width <= 0 || height <= 0 || width > area.Width || height > area.Height)
                throw new ArgumentOutOfRangeException("region");
            var r = new Rectangle(x, y, width, height);
            if (!area.Contains(r.Location) || !area.Contains(r))
                throw new ArgumentOutOfRangeException("region");
            return r;
        }
        if (x < 0 || y < 0 || width <= 0 || height <= 0 || (long)x + width > 1000L || (long)y + height > 1000L)
            throw new ArgumentOutOfRangeException("region");
        int px = Math.Min(area.Width - 1, (int)Math.Round(x * area.Width / 1000.0));
        int py = Math.Min(area.Height - 1, (int)Math.Round(y * area.Height / 1000.0));
        int pw = Math.Max(1, Math.Min(area.Width - px, (int)Math.Round(width * area.Width / 1000.0)));
        int ph = Math.Max(1, Math.Min(area.Height - py, (int)Math.Round(height * area.Height / 1000.0)));
        return new Rectangle(px, py, pw, ph);
    }

    private static Rectangle? ResolveCrop(Request request, Rectangle area, bool norm, bool boxMode = false)
    {
        if (request.region != null)
        {
            if (request.region.Length != 4) throw new ArgumentException(Strings.ErrorRegion);
            int rx = request.region[0], ry = request.region[1];
            long lw = boxMode ? (long)request.region[2] - rx : request.region[2];
            long lh = boxMode ? (long)request.region[3] - ry : request.region[3];
            if (lw <= 0 || lh <= 0 || lw > int.MaxValue || lh > int.MaxValue)
                throw new ArgumentOutOfRangeException("region");
            return MapRegion(area, rx, ry, (int)lw, (int)lh, norm);
        }
        if (request.x.HasValue || request.y.HasValue || request.width.HasValue || request.height.HasValue)
        {
            if (!request.x.HasValue || !request.y.HasValue || !request.width.HasValue || !request.height.HasValue)
                throw new ArgumentException(Strings.ErrorRegion);
            return MapRegion(area, request.x.Value, request.y.Value, request.width.Value, request.height.Value, norm);
        }
        return null;
    }

    private static string[] AsStringArray(object value)
    {
        if (value == null) return null;
        string single = value as string;
        if (single != null) return new[] { single };
        var list = value as IEnumerable;
        if (list == null) throw new ArgumentException(Strings.ErrorKey);
        var items = new List<string>();
        foreach (object item in list)
        {
            string s = item as string;
            if (s == null) throw new ArgumentException(Strings.ErrorKey);
            items.Add(s);
        }
        return items.ToArray();
    }

    private static void ResolvePoint(Request request, Rectangle area, bool norm, out int x, out int y)
    {
        int rawX, rawY;
        if (request.x.HasValue && request.y.HasValue)
        {
            rawX = request.x.Value;
            rawY = request.y.Value;
        }
        else if (request.coordinate != null && request.coordinate.Length == 2)
        {
            rawX = request.coordinate[0];
            rawY = request.coordinate[1];
        }
        else throw new ArgumentException(Strings.ErrorCoordinates);
        x = MapX(rawX, area, norm);
        y = MapY(rawY, area, norm);
        if (!area.Contains(x, y)) throw new ArgumentOutOfRangeException("coordinates");
    }

    private static int NegateScrollY(int value)
    {
        if (value == int.MinValue) throw new ArgumentOutOfRangeException("delta");
        return -value;
    }

    private static void ResolvePointOrCursor(Request request, Rectangle area, bool norm, out int x, out int y)
    {
        if ((request.x.HasValue && request.y.HasValue) || (request.coordinate != null && request.coordinate.Length == 2))
        {
            ResolvePoint(request, area, norm, out x, out y);
            return;
        }
        Point current = Cursor.Position;
        if (!area.Contains(current)) throw new ArgumentOutOfRangeException("coordinates");
        x = current.X;
        y = current.Y;
    }

    private static void ResolveScroll(Request request, bool horizontalOp, out int dy, out int dx)
    {
        // Win32 MOUSEEVENTF_WHEEL uses positive=up; OpenAI scroll_y/scrollY uses positive=down.
        int? openaiY = request.scrollY ?? request.scroll_y;
        dy = request.delta ?? (openaiY.HasValue ? NegateScrollY(openaiY.Value) : (request.dy ?? 0));
        dx = request.deltaX ?? request.scrollX ?? request.scroll_x ?? request.dx ?? 0;
        if (horizontalOp && request.delta.HasValue)
        {
            dx = request.delta.Value;
            dy = 0;
        }
        string dir = request.direction ?? request.scroll_direction;
        if (!string.IsNullOrEmpty(dir))
        {
            int notches = request.amount ?? request.scroll_amount ?? 3;
            if (notches < 1 || notches > 100) throw new ArgumentOutOfRangeException("amount");
            int units = notches * 120;
            switch (dir.ToLowerInvariant())
            {
                case "up": dy = units; dx = 0; break;
                case "down": dy = -units; dx = 0; break;
                case "right": dx = units; dy = 0; break;
                case "left": dx = -units; dy = 0; break;
                default: throw new ArgumentException(Strings.ErrorDirection);
            }
        }
    }

    private static bool TryReadFailure(object reply, out string code, out string error)
    {
        code = "operation_failed";
        error = Strings.Failure;
        if (reply == null) return false;
        var type = reply.GetType();
        var okProp = type.GetProperty("ok");
        if (okProp == null || !false.Equals(okProp.GetValue(reply, null))) return false;
        var codeProp = type.GetProperty("code");
        var errProp = type.GetProperty("error");
        if (codeProp != null) code = codeProp.GetValue(reply, null) as string ?? code;
        if (errProp != null) error = errProp.GetValue(reply, null) as string ?? error;
        return true;
    }

    private static object Sleep(int duration, int? expectedPid)
    {
        if (duration < 0 || duration > 10000) throw new ArgumentOutOfRangeException("duration");
        var watch = Stopwatch.StartNew();
        while (true)
        {
            CheckForeground(expectedPid);
            int remaining = duration - (int)watch.ElapsedMilliseconds;
            if (remaining <= 0) break;
            Thread.Sleep(Math.Min(remaining, 40));
        }
        return new { ok = true, session = Session.Current, elapsedMs = watch.ElapsedMilliseconds };
    }

    private static object ExecuteBatch(Request request, int depth)
    {
        if (depth > 0) throw new ArgumentException(Strings.ErrorBatchNested);
        if (request.actions == null || request.actions.Length < 1 || request.actions.Length > 16)
            throw new ArgumentException(Strings.ErrorBatchCount);
        if ((request.screenshot || request.observe) &&
            ((request.maxWidth.HasValue && (request.maxWidth.Value < 64 || request.maxWidth.Value > 4096)) ||
             (request.maxHeight.HasValue && (request.maxHeight.Value < 64 || request.maxHeight.Value > 4096))))
            throw new ArgumentOutOfRangeException("maxWidth/maxHeight");

        long timedBudget = 0;
        for (int i = 0; i < request.actions.Length; i++)
        {
            Request step = request.actions[i];
            if (step == null) throw new ArgumentException(Strings.ErrorJson);
            string op = string.IsNullOrEmpty(step.op) && !string.IsNullOrEmpty(step.action) ? "computer" : step.op;
            if (op == "batch" || (step.actions != null && step.actions.Length > 0))
                throw new ArgumentException(Strings.ErrorBatchNested);
            string act = (step.action ?? "").ToLowerInvariant();
            long stepWait = 0;
            bool isTimed = false;
            if (op == "sleep" || (op == "computer" && (act == "wait" || act == "sleep")))
            {
                stepWait = step.duration ?? step.timeout ?? 1000;
                if (stepWait < 0 || stepWait > 10000) throw new ArgumentOutOfRangeException("duration");
                isTimed = true;
            }
            else if (op == "wait" || op == "wait-pixel")
            {
                stepWait = step.timeout ?? step.duration ?? 3000;
                if (stepWait < 0 || stepWait > 10000) throw new ArgumentOutOfRangeException("timeout");
                isTimed = true;
            }
            else if (op == "hold" || (op == "computer" && (act == "hold_key" || act == "hold")))
            {
                stepWait = step.duration ?? step.timeout ?? (op == "computer" ? 500 : 0);
                if (stepWait < 1 || stepWait > 10000) throw new ArgumentOutOfRangeException("duration");
                isTimed = true;
            }
            else if (op == "scan")
            {
                stepWait = step.duration ?? step.timeout ?? 80;
                if (stepWait < 1 || stepWait > 10000) throw new ArgumentOutOfRangeException("duration");
                isTimed = true;
            }
            if (isTimed)
            {
                timedBudget += stepWait;
                if (timedBudget > 10000L) throw new ArgumentOutOfRangeException("duration");
            }
        }

        var results = new List<object>();
        for (int i = 0; i < request.actions.Length; i++)
        {
            Request step = request.actions[i];
            if (!step.session.HasValue) step.session = request.session;
            if (!step.pid.HasValue) step.pid = request.pid;
            if (string.IsNullOrEmpty(step.coordSpace) && string.IsNullOrEmpty(step.coord_space))
                step.coordSpace = request.coordSpace ?? request.coord_space;
            if (string.IsNullOrEmpty(step.op) && !string.IsNullOrEmpty(step.action))
                step.op = "computer";
            try
            {
                object stepResult = Execute(step, depth + 1);
                string failCode, failError;
                if (TryReadFailure(stepResult, out failCode, out failError))
                    return new { ok = false, code = failCode, error = failError, failedIndex = i, completed = i, failedResult = stepResult, results };
                results.Add(stepResult);
            }
            catch (InputBlockedException e)
            {
                return new { ok = false, code = "input_restricted", error = e.Message, failedIndex = i, completed = i, results };
            }
            catch (GuardException e)
            {
                return new { ok = false, code = e.Code, error = e.Message, failedIndex = i, completed = i, results };
            }
            catch (TimeoutException e)
            {
                return new { ok = false, code = "timeout", error = e.Message, failedIndex = i, completed = i, results };
            }
            catch (ArgumentException e)
            {
                return new { ok = false, code = "invalid_argument", error = e.Message, failedIndex = i, completed = i, results };
            }
            catch (Exception e)
            {
                return new { ok = false, code = "operation_failed", error = e.Message, failedIndex = i, completed = i, results };
            }
        }
        Rectangle area = Screen.PrimaryScreen.Bounds;
        if (request.observe)
        {
            int iw, ih;
            string png = Capture(area, false, null, request.maxWidth, request.maxHeight, out iw, out ih);
            IntPtr hwnd = Session.GetForegroundWindow();
            object view = new ChildAutomation(area.Width, area.Height, request.maxNodes ?? 400)
                .Observe(hwnd, request.desktop, null, null, request.role, iw, ih, null);
            return new { ok = true, session = Session.Current, completed = results.Count, results,
                width = area.Width, height = area.Height, imageWidth = iw, imageHeight = ih, png,
                observation = view };
        }
        if (request.screenshot)
        {
            int iw, ih;
            string png = Capture(area, false, null, request.maxWidth, request.maxHeight, out iw, out ih);
            return new { ok = true, session = Session.Current, completed = results.Count, results,
                width = area.Width, height = area.Height, imageWidth = iw, imageHeight = ih, png };
        }
        return new { ok = true, session = Session.Current, completed = results.Count, results };
    }

    private static object ExecuteComputer(Request request, Rectangle area, int pid, int depth)
    {
        if (request.actions != null && request.actions.Length > 0)
            return ExecuteBatch(request, depth);
        string act = (request.action ?? "").ToLowerInvariant();
        if (string.IsNullOrEmpty(act)) throw new ArgumentException(Strings.ErrorOperation);
        bool norm = IsNorm1000(request);
        switch (act)
        {
            case "screenshot":
                {
                    Rectangle? crop = ResolveCrop(request, area, norm, false);
                    int iw, ih;
                    string png = Capture(area, false, crop, request.maxWidth, request.maxHeight, out iw, out ih);
                    int[] reg = crop.HasValue ? new[] { crop.Value.X, crop.Value.Y, crop.Value.Width, crop.Value.Height } : null;
                    return new { ok = true, session = Session.Current, width = area.Width, height = area.Height,
                        imageWidth = iw, imageHeight = ih, region = reg, png };
                }
            case "zoom":
                {
                    // Anthropic zoom passes region=[x1,y1,x2,y2]; x/y/width/height also accepted.
                    Rectangle? crop = ResolveCrop(request, area, norm, request.region != null);
                    if (!crop.HasValue) throw new ArgumentException(Strings.ErrorRegion);
                    int iw, ih;
                    string png = Capture(area, false, crop, request.maxWidth, request.maxHeight, out iw, out ih);
                    int[] reg = new[] { crop.Value.X, crop.Value.Y, crop.Value.Width, crop.Value.Height };
                    return new { ok = true, session = Session.Current, width = area.Width, height = area.Height,
                        imageWidth = iw, imageHeight = ih, region = reg, png };
                }
            case "cursor_position":
                {
                    Point mouse = Cursor.Position;
                    return new { ok = true, session = Session.Current, width = area.Width, height = area.Height,
                        mouseX = mouse.X, mouseY = mouse.Y };
                }
            case "click":
            case "left_click":
            case "double_click":
            case "triple_click":
            case "right_click":
            case "middle_click":
                {
                    int x, y;
                    ResolvePoint(request, area, norm, out x, out y);
                    CheckInput(pid);
                    CheckPoint(x, y, request.pid);
                    string button = request.button;
                    int count = request.count ?? 1;
                    if (act == "left_click") button = "left";
                    else if (act == "double_click") { button = "left"; count = 2; }
                    else if (act == "triple_click") { button = "left"; count = 3; }
                    else if (act == "right_click") button = "right";
                    else if (act == "middle_click") button = "middle";
                    string[] mods = AsStringArray(request.modifiers ?? request.keys);
                    Input.Click(x, y, button ?? "left", count, mods);
                    return new { ok = true, session = Session.Current, x, y };
                }
            case "move":
            case "mouse_move":
            case "hover":
                {
                    int x, y;
                    ResolvePoint(request, area, norm, out x, out y);
                    CheckInput(pid);
                    CheckPoint(x, y, null);
                    Input.PointAt(x, y, false);
                    Input.VerifyPosition(x, y);
                    return new { ok = true, session = Session.Current, x, y };
                }
            case "left_mouse_down":
            case "mouse_down":
                {
                    int x, y;
                    ResolvePointOrCursor(request, area, norm, out x, out y);
                    CheckInput(pid);
                    CheckPoint(x, y, request.pid);
                    string button = act == "left_mouse_down" ? "left" : (request.button ?? "left");
                    Input.PointAt(x, y, false);
                    Input.Button(button, true, request.manual);
                    return new { ok = true, session = Session.Current, x, y };
                }
            case "left_mouse_up":
            case "mouse_up":
                {
                    int x, y;
                    ResolvePointOrCursor(request, area, norm, out x, out y);
                    if (request.pid.HasValue) CheckPoint(x, y, request.pid);
                    string button = act == "left_mouse_up" ? "left" : (request.button ?? "left");
                    Input.PointAt(x, y, false);
                    Input.Button(button, false, request.manual);
                    return new { ok = true, session = Session.Current, x, y };
                }
            case "drag":
            case "left_click_drag":
                {
                    CheckInput(pid);
                    Point[] points = ResolveDragPath(request, area, norm);
                    CheckPoint(points[0].X, points[0].Y, request.pid);
                    CheckPoint(points[points.Length - 1].X, points[points.Length - 1].Y);
                    string button = act == "left_click_drag" ? "left" : (request.button ?? "left");
                    Input.DragPath(points, button);
                    return new { ok = true, session = Session.Current };
                }
            case "scroll":
                {
                    int x, y;
                    ResolvePoint(request, area, norm, out x, out y);
                    int dy, dx;
                    ResolveScroll(request, false, out dy, out dx);
                    Input.ValidateWheel(dy, dx);
                    CheckInput(pid);
                    CheckPoint(x, y, request.pid);
                    Input.PointAt(x, y, false);
                    Input.Wheel(dy, dx);
                    return new { ok = true, session = Session.Current, x, y, delta = dy, deltaX = dx };
                }
            case "type":
            case "text":
                CheckInput(pid);
                Input.Text(request.text);
                return new { ok = true };
            case "key":
            case "keypress":
            case "hotkey":
                CheckInput(pid);
                Input.Chord(Input.NormalizeChord(AsStringArray(request.keys), request.name ?? request.text));
                return new { ok = true };
            case "key_down":
            case "keydown":
                CheckInput(pid);
                Input.Hold(Input.NormalizeChord(AsStringArray(request.keys), request.name ?? request.text), true);
                return new { ok = true };
            case "key_up":
            case "keyup":
                Input.Hold(Input.NormalizeChord(AsStringArray(request.keys), request.name ?? request.text), false);
                return new { ok = true };
            case "hold_key":
            case "hold":
                CheckInput(pid);
                return Input.Timed(Input.NormalizeChord(AsStringArray(request.keys), request.name ?? request.text),
                    request.duration ?? request.timeout ?? 500, false, Session.GetForegroundWindow(), () => CheckForeground(pid));
            case "wait":
            case "sleep":
                return Sleep(request.duration ?? request.timeout ?? 1000, request.pid);
            default:
                throw new ArgumentException(Strings.ErrorOperation);
        }
    }

    private static Point[] ResolveDragPath(Request request, Rectangle area, bool norm)
    {
        if (request.path != null && request.path.Length >= 2)
        {
            if (request.path.Length > 32) throw new ArgumentOutOfRangeException("path");
            var pts = new Point[request.path.Length];
            for (int i = 0; i < request.path.Length; i++)
            {
                if (request.path[i] == null || !request.path[i].x.HasValue || !request.path[i].y.HasValue)
                    throw new ArgumentException(Strings.ErrorDestination);
                int px = MapX(request.path[i].x.Value, area, norm);
                int py = MapY(request.path[i].y.Value, area, norm);
                if (!area.Contains(px, py)) throw new ArgumentOutOfRangeException("destination");
                pts[i] = new Point(px, py);
            }
            return pts;
        }
        int sx, sy, ex, ey;
        int[] startCoord = request.startCoordinate ?? request.start_coordinate;
        if (startCoord != null && startCoord.Length == 2 && request.coordinate != null && request.coordinate.Length == 2)
        {
            sx = MapX(startCoord[0], area, norm);
            sy = MapY(startCoord[1], area, norm);
            ex = MapX(request.coordinate[0], area, norm);
            ey = MapY(request.coordinate[1], area, norm);
        }
        else if (request.x.HasValue && request.y.HasValue && request.endX.HasValue && request.endY.HasValue)
        {
            sx = MapX(request.x.Value, area, norm);
            sy = MapY(request.y.Value, area, norm);
            ex = MapX(request.endX.Value, area, norm);
            ey = MapY(request.endY.Value, area, norm);
        }
        else throw new ArgumentException(Strings.ErrorDestination);
        if (!area.Contains(sx, sy) || !area.Contains(ex, ey)) throw new ArgumentOutOfRangeException("destination");
        return new[] { new Point(sx, sy), new Point(ex, ey) };
    }

    private static object Execute(Request request, int depth = 0)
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
        bool norm = IsNorm1000(request);
        switch (request.op)
        {
            case "batch": return ExecuteBatch(request, depth);
            case "computer": return ExecuteComputer(request, area, pid, depth);
            case "sleep": return Sleep(request.duration ?? request.timeout ?? 1000, request.pid);
            case "clipboard":
                if (request.clear) return ChildClipboard.Clear();
                if (request.text != null) return ChildClipboard.Write(request.text);
                return ChildClipboard.Read();
            case "run": return ChildProcess.Start(request.program, request.args);
            case "windows": return ChildWindows.ListOrFocus(null);
            case "focus":
                if (!request.hwnd.HasValue) throw new ArgumentException(Strings.ErrorHwnd);
                return ChildWindows.ListOrFocus(request.hwnd);
            case "wait": return ChildWindows.Wait(request.name, request.timeout ?? request.duration ?? 3000);
            case "pixel":
            case "wait-pixel":
                {
                    if (request.op == "wait-pixel" && request.rgb == null) throw new ArgumentException(Strings.ErrorColor);
                    int px, py;
                    ResolvePoint(request, area, norm, out px, out py);
                    return Pixels.Sample(area, px, py, request.rgb, request.tolerance,
                        request.timeout ?? request.duration ?? 3000, () => CheckForeground(request.pid));
                }
            case "find-color":
                {
                    Rectangle? crop = ResolveCrop(request, area, norm, false);
                    return Pixels.Find(area, request.rgb, request.tolerance, crop ?? area);
                }
            case "inspect":
                {
                    int ix, iy;
                    ResolvePoint(request, area, norm, out ix, out iy);
                    return new ChildAutomation(area.Width, area.Height).At(ix, iy);
                }
            case "find":
                return new ChildAutomation(area.Width, area.Height, request.maxNodes ?? 400)
                    .Observe(hwnd, request.desktop, null, request.name, request.role);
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
                {
                    int iw = area.Width, ih = area.Height;
                    string png = null;
                    Rectangle? crop = null;
                    if (request.op == "observe")
                    {
                        crop = ResolveCrop(request, area, norm, false);
                        png = Capture(area, false, crop, request.maxWidth, request.maxHeight, out iw, out ih);
                    }
                    int[] reg = crop.HasValue ? new[] { crop.Value.X, crop.Value.Y, crop.Value.Width, crop.Value.Height } : null;
                    return new ChildAutomation(area.Width, area.Height, request.maxNodes ?? 400)
                        .Observe(hwnd, request.desktop, png, null, request.role, iw, ih, reg);
                }
            case "click-id":
                CheckInput(pid);
                return ChildAutomation.Interact(request.id, "click", request.pid);
            case "double-id":
                CheckInput(pid);
                return ChildAutomation.Interact(request.id, "double", request.pid);
            case "right-id":
                CheckInput(pid);
                return ChildAutomation.Interact(request.id, "right", request.pid);
            case "focus-id":
                CheckInput(pid);
                return ChildAutomation.Interact(request.id, "focus", request.pid);
            case "type-id":
                CheckInput(pid);
                return ChildAutomation.Interact(request.id, "type", request.pid, request.text, request.clear);
            case "screenshot":
                {
                    Rectangle? crop = ResolveCrop(request, area, norm, false);
                    int iw, ih;
                    string png = Capture(area, false, crop, request.maxWidth, request.maxHeight, out iw, out ih);
                    int[] reg = crop.HasValue ? new[] { crop.Value.X, crop.Value.Y, crop.Value.Width, crop.Value.Height } : null;
                    return new { ok = true, session = Session.Current, width = area.Width, height = area.Height,
                        imageWidth = iw, imageHeight = ih, region = reg, png };
                }
            case "keydown":
            case "keyup":
                if (request.op == "keydown") CheckInput(pid);
                if (request.keys != null || request.name != null)
                    Input.Hold(Input.NormalizeChord(AsStringArray(request.keys), request.name), request.op == "keydown");
                else Input.PhysicalKey(request.code, request.op == "keydown", true);
                break;
            case "release": return Input.ReleaseAll();
            case "release-preview": Input.Release(true); break;
            case "move-by":
                if (!request.dx.HasValue || !request.dy.HasValue) throw new ArgumentException(Strings.ErrorCoordinates);
                CheckInput(pid);
                Point pos = Input.Relative(request.dx.Value, request.dy.Value);
                return new { ok = true, session = Session.Current, mouseX = pos.X, mouseY = pos.Y };
            case "hold":
            case "scan":
                CheckInput(pid);
                return Input.Timed(Input.NormalizeChord(AsStringArray(request.keys), request.name),
                    request.duration ?? request.timeout ?? (request.op == "scan" ? 80 : 0),
                    request.op == "scan", hwnd, () => CheckForeground(pid));
            case "drag":
                {
                    CheckInput(pid);
                    Point[] pts = ResolveDragPath(request, area, norm);
                    CheckPoint(pts[0].X, pts[0].Y, request.pid);
                    CheckPoint(pts[pts.Length - 1].X, pts[pts.Length - 1].Y);
                    Input.DragPath(pts, request.button ?? "left");
                    break;
                }
            case "press":
            case "lift":
            case "scroll":
            case "hscroll":
            case "right":
            case "middle":
            case "double":
            case "triple":
            case "click":
            case "move":
                {
                    int x, y;
                    ResolvePoint(request, area, norm, out x, out y);
                    string button = string.IsNullOrEmpty(request.button) ? "left" : request.button.ToLowerInvariant();
                    if ((request.op == "press" || request.op == "lift") &&
                        button != "left" && button != "right" && button != "middle")
                        throw new ArgumentException(Strings.ErrorButton);
                    if (request.op != "lift")
                    {
                        CheckInput(pid);
                        CheckPoint(x, y, request.op == "move" ? null : request.pid);
                    }
                    else if (request.pid.HasValue) CheckPoint(x, y, request.pid);

                    if (request.op == "move")
                    {
                        Input.PointAt(x, y, false);
                        Input.VerifyPosition(x, y);
                    }
                    else if (request.op == "press" || request.op == "lift")
                    {
                        Input.PointAt(x, y, false);
                        Input.Button(button, request.op == "press", request.manual);
                    }
                    else if (request.op == "click")
                    {
                        Input.Click(x, y, button, request.count ?? 1, AsStringArray(request.modifiers));
                    }
                    else if (request.op == "double") Input.Click(x, y, "left", 2, AsStringArray(request.modifiers));
                    else if (request.op == "triple") Input.Click(x, y, "left", 3, AsStringArray(request.modifiers));
                    else if (request.op == "right") Input.Click(x, y, "right", 1, AsStringArray(request.modifiers));
                    else if (request.op == "middle") Input.Click(x, y, "middle", 1, AsStringArray(request.modifiers));
                    else if (request.op == "scroll" || request.op == "hscroll")
                    {
                        int dy, dx;
                        ResolveScroll(request, request.op == "hscroll", out dy, out dx);
                        Input.ValidateWheel(dy, dx);
                        Input.PointAt(x, y, false);
                        Input.Wheel(dy, dx);
                    }
                    break;
                }
            case "text":
            case "type":
                CheckInput(pid);
                Input.Text(request.text);
                break;
            case "key":
            case "hotkey":
                CheckInput(pid);
                Input.Chord(Input.NormalizeChord(AsStringArray(request.keys), request.name));
                break;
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
                var json = new JavaScriptSerializer { MaxJsonLength = 131072, RecursionLimit = 12 };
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
