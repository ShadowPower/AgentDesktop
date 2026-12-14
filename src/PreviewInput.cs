using System;
using System.Windows;
using System.Windows.Input;

internal sealed class PreviewInput
{
    private readonly FrameworkElement surface;
    private readonly DesktopClient client;
    private readonly Func<bool> enabled;
    private readonly Func<Size> size;
    private readonly Action<string> error;
    private string held;
    private bool moving;
    private int serial;
    private PointerShape pointer = PointerShape.Arrow;
    private readonly System.Collections.Generic.HashSet<int> keys = new System.Collections.Generic.HashSet<int>();

    public PreviewInput(FrameworkElement surface, DesktopClient client, Func<bool> enabled,
                        Func<Size> size, Action<string> error)
    {
        this.surface = surface;
        this.client = client;
        this.enabled = enabled;
        this.size = size;
        this.error = error;
        surface.Focusable = true;
        InputMethod.SetIsInputMethodEnabled(surface, false);
        surface.PreviewKeyDown += ForwardKey;
        surface.PreviewKeyUp += ForwardKey;
        surface.LostKeyboardFocus += delegate { Release(); };
        surface.MouseDown += Down;
        surface.MouseUp += Up;
        surface.MouseMove += Move;
        surface.MouseWheel += Wheel;
        surface.QueryCursor += QueryCursor;
        surface.LostMouseCapture += delegate { if (held != null) Release(); };
        surface.IsVisibleChanged += delegate { if (!surface.IsVisible) Release(); };
    }

    // The letterbox, history and controls must retain their own system cursors.
    private bool LocalPointer
    {
        get
        {
            if (!enabled() || !surface.IsMouseOver) return false;
            int x, y;
            return Map(Mouse.GetPosition(surface), out x, out y, false);
        }
    }

    public void SetPointer(PointerShape shape)
    {
        if (pointer == shape) return;
        pointer = shape;
        if (surface.IsMouseOver) Mouse.UpdateCursor();
    }

    private void QueryCursor(object sender, QueryCursorEventArgs e)
    {
        if (!LocalPointer) return;
        switch (pointer)
        {
            case PointerShape.Text: e.Cursor = Cursors.IBeam; break;
            case PointerShape.Wait: e.Cursor = Cursors.Wait; break;
            case PointerShape.Cross: e.Cursor = Cursors.Cross; break;
            case PointerShape.Up: e.Cursor = Cursors.UpArrow; break;
            case PointerShape.DiagonalNW: e.Cursor = Cursors.SizeNWSE; break;
            case PointerShape.DiagonalNE: e.Cursor = Cursors.SizeNESW; break;
            case PointerShape.Horizontal: e.Cursor = Cursors.SizeWE; break;
            case PointerShape.Vertical: e.Cursor = Cursors.SizeNS; break;
            case PointerShape.Move: e.Cursor = Cursors.SizeAll; break;
            case PointerShape.No: e.Cursor = Cursors.No; break;
            case PointerShape.Hand: e.Cursor = Cursors.Hand; break;
            case PointerShape.Busy: e.Cursor = Cursors.AppStarting; break;
            case PointerShape.Help: e.Cursor = Cursors.Help; break;
            default: e.Cursor = Cursors.Arrow; break;
        }
        e.Handled = true;
    }

    private void ForwardKey(object sender, KeyEventArgs e)
    {
        if (!enabled() || !surface.IsKeyboardFocused) return;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        int code = KeyInterop.VirtualKeyFromKey(key);
        if (code < 8 || code > 254) return;
        e.Handled = true;
        bool down = e.RoutedEvent == Keyboard.PreviewKeyDownEvent;
        if (down) keys.Add(code);
        else if (!keys.Remove(code)) return;
        Send(new { op = down ? "keydown" : "keyup", code });
    }

    private bool Map(MouseEventArgs e, out int x, out int y)
    {
        return Map(e.GetPosition(surface), out x, out y, held != null);
    }

    private bool Map(Point pos, out int x, out int y, bool clamp)
    {
        Size pixels = size();
        double scale = Math.Min(surface.ActualWidth / pixels.Width, surface.ActualHeight / pixels.Height);
        x = (int)Math.Floor((pos.X - surface.ActualWidth / 2) / scale + pixels.Width / 2);
        y = (int)Math.Floor((pos.Y - surface.ActualHeight / 2) / scale + pixels.Height / 2);
        if (clamp)
        {
            x = Math.Max(0, Math.Min((int)pixels.Width - 1, x));
            y = Math.Max(0, Math.Min((int)pixels.Height - 1, y));
        }
        return enabled() && x >= 0 && y >= 0 && x < pixels.Width && y < pixels.Height;
    }

    private async void Send(object command)
    {
        try
        {
            var reply = DesktopClient.Decode(await client.Request(Link.Encode(command)));
            if (!(bool)reply["ok"]) error(reply["error"].ToString());
        }
        catch (Exception ex) { error(ex.Message); }
    }

    private void Down(object sender, MouseButtonEventArgs e)
    {
        int x, y;
        if (held != null || !Map(e, out x, out y)) return;
        if (e.ChangedButton != MouseButton.Left && e.ChangedButton != MouseButton.Right) return;
        Keyboard.Focus(surface);
        if (!surface.CaptureMouse()) return;
        serial++;
        held = e.ChangedButton == MouseButton.Left ? "left" : "right";
        Send(new { op = "press", x, y, button = held, manual = true });
        e.Handled = true;
    }

    private void Up(object sender, MouseButtonEventArgs e)
    {
        if (held == null || (held == "left" ? MouseButton.Left : MouseButton.Right) != e.ChangedButton) return;
        int x, y;
        serial++;
        if (Map(e, out x, out y)) Send(new { op = "lift", x, y, button = held, manual = true });
        else Release();
        held = null;
        surface.ReleaseMouseCapture();
        e.Handled = true;
    }

    public void Release()
    {
        if (held == null && keys.Count == 0) return;
        keys.Clear();
        serial++;
        held = null;
        if (surface.IsMouseCaptured) surface.ReleaseMouseCapture();
        if (client.Online) Send(new { op = "release-preview" });
    }

    // Keep at most one move in flight. Button transitions are never dropped.
    private async void Move(object sender, MouseEventArgs e)
    {
        if (moving || !enabled()) return;
        int x, y;
        if (!Map(e, out x, out y)) return;
        int sequence = serial;
        moving = true;
        try
        {
            while (true)
            {
                await client.Request(Link.Encode(new { op = "move", x, y }));
                int nx, ny;
                if (sequence != serial || !Map(e, out nx, out ny) || (x == nx && y == ny)) return;
                x = nx;
                y = ny;
            }
        }
        catch (Exception ex) { error(ex.Message); }
        finally { moving = false; }
    }

    private void Wheel(object sender, MouseWheelEventArgs e)
    {
        int x, y;
        if (!Map(e, out x, out y)) return;
        Send(new { op = "scroll", x, y, delta = e.Delta });
        e.Handled = true;
    }
}
