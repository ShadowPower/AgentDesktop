using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;

// All UIA providers and hit tests run on the child worker's MTA thread.
internal sealed class ChildAutomation
{
    private sealed class Target
    {
        public AutomationElement element;
        public Rect bounds;
        public string name;
        public int x, y;
    }
    private static readonly Dictionary<string, Target> targets = new Dictionary<string, Target>();
    private static readonly TreeWalker walker = TreeWalker.ControlViewWalker;
    private readonly List<object> nodes = new List<object>();
    private readonly string prefix = Session.Current + "-" + Guid.NewGuid().ToString("N").Substring(0, 10) + "-";
    private readonly Stopwatch watch = Stopwatch.StartNew();
    private readonly Rect screen;
    private string query;
    private int visited;
    private bool truncated;

    public ChildAutomation(int width, int height)
    {
        screen = new Rect(0, 0, width, height);
    }

    private static bool Hit(AutomationElement element, int x, int y)
    {
        var current = AutomationElement.FromPoint(new Point(x, y));
        for (int i = 0; current != null && i < 6; i++)
        {
            if (Automation.Compare(current, element)) return true;
            current = TreeWalker.RawViewWalker.GetParent(current);
        }
        return false;
    }

    private static bool Candidate(ControlType type)
    {
        return type != ControlType.Window && type != ControlType.Pane && type != ControlType.TitleBar &&
            type != ControlType.Group && type != ControlType.ToolBar && type != ControlType.MenuBar &&
            type != ControlType.Separator && type != ControlType.StatusBar && type != ControlType.ScrollBar &&
            type != ControlType.List && type != ControlType.Tree && type != ControlType.Table &&
            type != ControlType.Text && type != ControlType.Image;
    }

    private bool Limit()
    {
        if (visited >= 400 || watch.ElapsedMilliseconds > 4500) truncated = true;
        return truncated;
    }

    private void Visit(AutomationElement element, int depth, int? parent)
    {
        if (Limit() || depth > 24) return;
        visited++;
        int? nextParent = parent;
        try
        {
            var info = element.Current;
            Rect bounds = info.BoundingRectangle;
            Rect clipped = Rect.Intersect(bounds, screen);
            if (!info.IsOffscreen && !clipped.IsEmpty && clipped.Width >= 1 && clipped.Height >= 1)
            {
                int index = visited - 1;
                nextParent = index;
                ControlType type = info.ControlType;
                bool enabled = info.IsEnabled;
                string name = info.IsPassword ? "" : info.Name ?? "";
                int left = (int)Math.Floor(clipped.Left), top = (int)Math.Floor(clipped.Top);
                int right = (int)Math.Ceiling(clipped.Right), bottom = (int)Math.Ceiling(clipped.Bottom);
                int? x = null, y = null;
                string id = null;
                if (enabled && (Candidate(type) || (bool)element.GetCurrentPropertyValue(AutomationElement.IsInvokePatternAvailableProperty)))
                {
                    int cx = (left + right) / 2, cy = (top + bottom) / 2;
                    Point point;
                    if (element.TryGetClickablePoint(out point) && clipped.Contains(point))
                    {
                        cx = (int)point.X;
                        cy = (int)point.Y;
                    }
                    if (cx >= left && cx < right && cy >= top && cy < bottom && Hit(element, cx, cy))
                    {
                        x = cx;
                        y = cy;
                        id = prefix + index;
                        targets[id] = new Target { element = element, bounds = bounds, name = name, x = cx, y = cy };
                    }
                }
                if (query == null || name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    nodes.Add(new { index, parent, role = type.ProgrammaticName.Substring("ControlType.".Length),
                    name = name.Length > 160 ? name.Substring(0, 160) : name, enabled,
                    bounds = new[] { left, top, right, bottom }, x, y, id });
            }
            if (depth == 24) return;
            for (var item = walker.GetFirstChild(element); item != null && !Limit(); item = walker.GetNextSibling(item))
                Visit(item, depth + 1, nextParent);
        }
        catch (ElementNotAvailableException) { }
        catch (InvalidOperationException) { }
        catch (COMException) { }
    }

    public object Observe(IntPtr hwnd, bool desktop, string png, string filter = null)
    {
        query = filter;
        targets.Clear();
        var root = desktop ? AutomationElement.RootElement : AutomationElement.FromHandle(hwnd);
        Visit(root, 0, null);
        return new { ok = true, session = Session.Current, width = (int)screen.Width, height = (int)screen.Height,
            scope = desktop ? "desktop" : "foreground", truncated, nodes, png };
    }

    public object At(int x, int y)
    {
        if (x < 0 || y < 0 || x >= screen.Width || y >= screen.Height) throw new ArgumentOutOfRangeException("coordinates");
        var info = AutomationElement.FromPoint(new Point(x, y)).Current;
        var rect = Rect.Intersect(info.BoundingRectangle, screen);
        return new { ok = true, session = Session.Current, x, y, pid = info.ProcessId,
            role = info.ControlType.ProgrammaticName.Substring(12), name = info.IsPassword ? "" : info.Name,
            enabled = info.IsEnabled, bounds = rect.IsEmpty ? null : new[] { rect.Left, rect.Top, rect.Right, rect.Bottom } };
    }

    public static object Click(string id, int? expectedPid)
    {
        Target target;
        if (id == null || !targets.TryGetValue(id, out target))
            throw new InvalidOperationException(Strings.ErrorExpired);
        var info = target.element.Current;
        if (!info.IsEnabled || info.IsOffscreen || info.BoundingRectangle != target.bounds ||
            (!info.IsPassword && (info.Name ?? "") != target.name) || !Hit(target.element, target.x, target.y))
            throw new InvalidOperationException(Strings.ErrorMoved);
        Worker.CheckPoint(target.x, target.y, expectedPid);
        targets.Clear();
        Input.PointAt(target.x, target.y, true);
        return new { ok = true, session = Session.Current, x = target.x, y = target.y };
    }
}
