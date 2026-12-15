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
    private readonly int maxNodes;
    private string query, roleFilter;
    private int visited;
    private bool truncated;

    public ChildAutomation(int width, int height, int maxNodes = 400)
    {
        screen = new Rect(0, 0, width, height);
        this.maxNodes = maxNodes < 1 ? 400 : Math.Min(maxNodes, 1000);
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

    private static string Truncate(string text, int max)
    {
        if (string.IsNullOrEmpty(text)) return null;
        return text.Length > max ? text.Substring(0, max) : text;
    }

    private static string ReadValue(AutomationElement element, bool isPassword)
    {
        if (isPassword) return null;
        try
        {
            if (!true.Equals(element.GetCurrentPropertyValue(AutomationElement.IsValuePatternAvailableProperty))) return null;
            var pattern = element.GetCurrentPattern(ValuePattern.Pattern) as ValuePattern;
            if (pattern == null) return null;
            string value = pattern.Current.Value;
            if (value == null) return null;
            return value.Length > 160 ? value.Substring(0, 160) : value;
        }
        catch (ElementNotAvailableException) { return null; }
        catch (InvalidOperationException) { return null; }
        catch (COMException) { return null; }
    }

    private static object ReadChecked(AutomationElement element)
    {
        try
        {
            if (!true.Equals(element.GetCurrentPropertyValue(AutomationElement.IsTogglePatternAvailableProperty))) return null;
            var pattern = element.GetCurrentPattern(TogglePattern.Pattern) as TogglePattern;
            if (pattern == null) return null;
            ToggleState state = pattern.Current.ToggleState;
            if (state == ToggleState.On) return true;
            if (state == ToggleState.Off) return false;
            return "indeterminate";
        }
        catch (ElementNotAvailableException) { return null; }
        catch (InvalidOperationException) { return null; }
        catch (COMException) { return null; }
    }

    private static bool? ReadSelected(AutomationElement element)
    {
        try
        {
            if (!true.Equals(element.GetCurrentPropertyValue(AutomationElement.IsSelectionItemPatternAvailableProperty))) return null;
            var pattern = element.GetCurrentPattern(SelectionItemPattern.Pattern) as SelectionItemPattern;
            return pattern == null ? (bool?)null : pattern.Current.IsSelected;
        }
        catch (ElementNotAvailableException) { return null; }
        catch (InvalidOperationException) { return null; }
        catch (COMException) { return null; }
    }

    private bool Limit()
    {
        if (visited >= maxNodes || watch.ElapsedMilliseconds > 4500) truncated = true;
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
                string role = type.ProgrammaticName.Substring("ControlType.".Length);
                bool enabled = info.IsEnabled;
                string name = info.IsPassword ? "" : info.Name ?? "";
                string automationId = Truncate(info.AutomationId, 80);
                bool focused = info.HasKeyboardFocus;
                int left = (int)Math.Floor(clipped.Left), top = (int)Math.Floor(clipped.Top);
                int right = (int)Math.Ceiling(clipped.Right), bottom = (int)Math.Ceiling(clipped.Bottom);
                bool nameMatch = query == null || name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                bool roleMatch = roleFilter == null || string.Equals(role, roleFilter, StringComparison.OrdinalIgnoreCase);
                if (nameMatch && roleMatch)
                {
                    int? x = null, y = null;
                    string id = null;
                    if (enabled && (Candidate(type) || true.Equals(element.GetCurrentPropertyValue(AutomationElement.IsInvokePatternAvailableProperty))))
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
                    nodes.Add(new {
                        index,
                        parent,
                        role,
                        name = name.Length > 160 ? name.Substring(0, 160) : name,
                        automationId,
                        enabled,
                        focused,
                        value = ReadValue(element, info.IsPassword),
                        @checked = ReadChecked(element),
                        selected = ReadSelected(element),
                        bounds = new[] { left, top, right, bottom },
                        x,
                        y,
                        id
                    });
                }
            }
            if (depth == 24) return;
            for (var item = walker.GetFirstChild(element); item != null && !Limit(); item = walker.GetNextSibling(item))
                Visit(item, depth + 1, nextParent);
        }
        catch (ElementNotAvailableException) { }
        catch (InvalidOperationException) { }
        catch (COMException) { }
    }

    public object Observe(IntPtr hwnd, bool desktop, string png, string filter = null, string role = null,
        int? imageWidth = null, int? imageHeight = null, int[] region = null)
    {
        query = filter;
        roleFilter = string.IsNullOrEmpty(role) ? null : role;
        targets.Clear();
        var root = desktop ? AutomationElement.RootElement : AutomationElement.FromHandle(hwnd);
        Visit(root, 0, null);
        return new {
            ok = true,
            session = Session.Current,
            width = (int)screen.Width,
            height = (int)screen.Height,
            imageWidth = imageWidth ?? (int)screen.Width,
            imageHeight = imageHeight ?? (int)screen.Height,
            region,
            scope = desktop ? "desktop" : "foreground",
            truncated,
            nodes,
            png
        };
    }

    public object At(int x, int y)
    {
        if (x < 0 || y < 0 || x >= screen.Width || y >= screen.Height) throw new ArgumentOutOfRangeException("coordinates");
        var element = AutomationElement.FromPoint(new Point(x, y));
        var info = element.Current;
        var rect = Rect.Intersect(info.BoundingRectangle, screen);
        return new {
            ok = true,
            session = Session.Current,
            x,
            y,
            pid = info.ProcessId,
            role = info.ControlType.ProgrammaticName.Substring(12),
            name = info.IsPassword ? "" : info.Name,
            automationId = Truncate(info.AutomationId, 80),
            enabled = info.IsEnabled,
            focused = info.HasKeyboardFocus,
            value = ReadValue(element, info.IsPassword),
            @checked = ReadChecked(element),
            selected = ReadSelected(element),
            bounds = rect.IsEmpty ? null : new[] { rect.Left, rect.Top, rect.Right, rect.Bottom }
        };
    }

    private static Target Verify(string id, int? expectedPid)
    {
        Target target;
        if (id == null || !targets.TryGetValue(id, out target))
            throw new InvalidOperationException(Strings.ErrorExpired);
        var info = target.element.Current;
        if (!info.IsEnabled || info.IsOffscreen || info.BoundingRectangle != target.bounds ||
            (!info.IsPassword && (info.Name ?? "") != target.name) || !Hit(target.element, target.x, target.y))
            throw new InvalidOperationException(Strings.ErrorMoved);
        Worker.CheckPoint(target.x, target.y, expectedPid);
        return target;
    }

    public static object Click(string id, int? expectedPid)
    {
        return Interact(id, "click", expectedPid);
    }

    public static object Interact(string id, string action, int? expectedPid, string text = null, bool clear = false)
    {
        Target target = Verify(id, expectedPid);
        switch (action)
        {
            case "click":
                Input.Click(target.x, target.y, "left", 1);
                break;
            case "double":
                Input.Click(target.x, target.y, "left", 2);
                break;
            case "right":
                Input.Click(target.x, target.y, "right", 1);
                break;
            case "focus":
                try { target.element.SetFocus(); }
                catch (InvalidOperationException) { Input.Click(target.x, target.y, "left", 1); }
                catch (COMException) { Input.Click(target.x, target.y, "left", 1); }
                break;
            case "type":
                if (string.IsNullOrEmpty(text) || text.Length > 4096)
                    throw new ArgumentException(Strings.ErrorTextLength);
                Input.Click(target.x, target.y, "left", 1);
                if (clear)
                {
                    Input.Chord(new[] { "Ctrl+A" });
                    Input.Chord(new[] { "Backspace" });
                }
                Input.Text(text);
                break;
            default:
                throw new ArgumentException(Strings.ErrorOperation);
        }
        return new { ok = true, session = Session.Current, x = target.x, y = target.y };
    }
}
