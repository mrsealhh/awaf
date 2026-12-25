using Awaf.Core;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Rubber-band selection for file lists: pressing on blank space and dragging draws a rectangle
/// intersecting rendered item rows. Plain drag replaces the selection; Ctrl+drag unions with the
/// selection that existed when the drag began.
/// </summary>
public sealed partial class AwafStore
{
    sealed record MarqueePending(Point Start, long PointerId, KeyModifiers Modifiers, PaneSide Pane, string ContainerId);

    MarqueePending? _marqueePending;
    bool _marqueeActive;
    bool _marqueeAdditive;
    PaneSide _marqueePane = PaneSide.Primary;
    string _marqueeContainerId = "";
    Point _marqueeStart;
    Point _marqueeCurrent;
    HashSet<string> _marqueeBaseSelection = new(StringComparer.OrdinalIgnoreCase);
    long _marqueePointerId;
    bool _marqueePointerCaptured;
    double _marqueeLeft;
    double _marqueeTop;
    double _marqueeWidth;
    double _marqueeHeight;

    /// <summary>Bumped when the marquee overlay rectangle/visibility changes.</summary>
    public State<int> MarqueeVersion { get; } = new(0);

    public bool IsMarqueeActive => _marqueeActive;
    public double MarqueeLeft => _marqueeLeft;
    public double MarqueeTop => _marqueeTop;
    public double MarqueeWidth => _marqueeWidth;
    public double MarqueeHeight => _marqueeHeight;

    /// <summary>True when the pointer target (or an ancestor) belongs to a file row/item.</summary>
    public static bool HasFileRowTarget(Element? target)
    {
        for (var cur = target; cur is not null; cur = cur.Parent)
        {
            string? path = cur.GetAttribute("data-row-path");
            if (!string.IsNullOrEmpty(path)) return true;
        }
        return false;
    }

    /// <summary>Arms a rubber-band gesture on blank file-list background; movement past the threshold activates it.</summary>
    public void ArmMarqueeSelection(Point start, long pointerId, KeyModifiers modifiers, PaneSide pane, string containerId)
    {
        if (_disposed || string.IsNullOrEmpty(containerId)) return;
        if (pane == PaneSide.Secondary && !DualPaneEnabled.Peek()) return;
        if (ActivePane.Peek() != pane) ActivatePane(pane);
        _marqueePending = new MarqueePending(start, pointerId, modifiers, pane, containerId);
        _marqueeActive = false;
    }

    /// <summary>Routes root pointer-move events while a marquee gesture is pending or active.</summary>
    public bool HandleMarqueePointerMove(Point position, PointerButtons buttons, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (_disposed) return false;
        bool leftDown = (buttons & PointerButtons.Left) != 0;
        if (_marqueePending is { } pending)
        {
            if (!leftDown) { _marqueePending = null; return false; }
            if (Math.Max(Math.Abs(position.X - pending.Start.X), Math.Abs(position.Y - pending.Start.Y)) < 4.0)
                return true;
            _marqueePending = null;
            _marqueeActive = true;
            _marqueePane = pending.Pane;
            _marqueeContainerId = pending.ContainerId;
            _marqueePointerId = pending.PointerId;
            _marqueeStart = pending.Start;
            _marqueeCurrent = position;
            _marqueeAdditive = (pending.Modifiers & KeyModifiers.Control) != 0;
            _marqueeBaseSelection = _marqueeAdditive ? SnapshotPaneSelection(pending.Pane) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CaptureMarqueePointer();
            UpdateMarquee(position);
            return true;
        }
        if (_marqueeActive)
        {
            if (!leftDown)
            {
                CompleteMarquee(position);
                return true;
            }
            UpdateMarquee(position);
            return true;
        }
        return false;
    }

    /// <summary>Routes root pointer-up events: finishes an active marquee and suppresses the follow-up click.</summary>
    public bool HandleMarqueePointerUp(long pointerId, Point position, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (_disposed) return false;
        if (_marqueePending is not null)
        {
            _marqueePending = null;
            return false;
        }
        if (!_marqueeActive) return false;
        UpdateMarquee(position);
        CompleteMarquee(position);
        return true;
    }

    /// <summary>Aborts an in-progress marquee gesture without changing selection further (pointer cancel / new press).</summary>
    public void CancelMarquee()
    {
        if (!_marqueeActive && _marqueePending is null) return;
        _marqueePending = null;
        _marqueeActive = false;
        ReleaseMarqueePointer();
        _marqueeBaseSelection.Clear();
        _marqueeWidth = 0;
        _marqueeHeight = 0;
        MarqueeVersion.Value++;
    }

    void CompleteMarquee(Point position)
    {
        if (!_marqueeActive) return;
        UpdateMarquee(position);
        _marqueeActive = false;
        ReleaseMarqueePointer();
        _marqueeBaseSelection.Clear();
        _marqueeWidth = 0;
        _marqueeHeight = 0;
        MarqueeVersion.Value++;
        // The click synthesized after pointer-up must not clear or toggle the marquee result.
        _suppressClickAfterDrag = true;
    }

    HashSet<string> SnapshotPaneSelection(PaneSide pane)
    {
        var snapshot = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (pane == PaneSide.Secondary)
        {
            foreach (string path in _secondarySelected) snapshot.Add(path);
        }
        else
        {
            foreach (string path in _selected) snapshot.Add(path);
        }
        return snapshot;
    }

    void UpdateMarquee(Point position)
    {
        var root = _uiRoot;
        var container = root?.RootElement is { } rootElement ? FindElementById(rootElement, _marqueeContainerId) : null;
        if (container is null) return;
        var bounds = container.BoundingRect;
        if (bounds.Width <= 0.5 || bounds.Height <= 0.5) return;
        _marqueeCurrent = position;
        double x1 = Math.Clamp(Math.Min(_marqueeStart.X, position.X), bounds.X, bounds.X + bounds.Width);
        double x2 = Math.Clamp(Math.Max(_marqueeStart.X, position.X), bounds.X, bounds.X + bounds.Width);
        double y1 = Math.Clamp(Math.Min(_marqueeStart.Y, position.Y), bounds.Y, bounds.Y + bounds.Height);
        double y2 = Math.Clamp(Math.Max(_marqueeStart.Y, position.Y), bounds.Y, bounds.Y + bounds.Height);
        double left = x1, top = y1;
        double width = Math.Max(0, x2 - x1), height = Math.Max(0, y2 - y1);
        if (Math.Abs(left - _marqueeLeft) > 0.01 || Math.Abs(top - _marqueeTop) > 0.01 ||
            Math.Abs(width - _marqueeWidth) > 0.01 || Math.Abs(height - _marqueeHeight) > 0.01)
        {
            _marqueeLeft = left;
            _marqueeTop = top;
            _marqueeWidth = width;
            _marqueeHeight = height;
            MarqueeVersion.Value++;
        }
        if (height <= 0.5 || width <= 0.5)
        {
            ApplyMarqueeSelection([]);
            return;
        }
        var hits = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectMarqueeHits(container, left, top, width, height, hits, seen);
        ApplyMarqueeSelection(hits);
    }

    static void CollectMarqueeHits(Element container, double left, double top, double width, double height,
        List<string> hits, HashSet<string> seen)
    {
        double right = left + width;
        double bottom = top + height;
        var stack = new Stack<Element>();
        for (int i = container.Children.Count - 1; i >= 0; i--) stack.Push(container.Children[i]);
        while (stack.Count > 0)
        {
            var element = stack.Pop();
            string? path = element.GetAttribute("data-row-path");
            if (!string.IsNullOrEmpty(path))
            {
                var rect = element.BoundingRect;
                if (rect.Width > 0.5 && rect.Height > 0.5 &&
                    rect.X < right && rect.X + rect.Width > left &&
                    rect.Y < bottom && rect.Y + rect.Height > top &&
                    seen.Add(path))
                {
                    hits.Add(path);
                }
                // Rows do not nest other rows; skip their descendants for speed.
                continue;
            }
            for (int i = element.Children.Count - 1; i >= 0; i--) stack.Push(element.Children[i]);
        }
    }

    void ApplyMarqueeSelection(IReadOnlyList<string> hits)
    {
        var target = new HashSet<string>(hits, StringComparer.OrdinalIgnoreCase);
        if (_marqueeAdditive)
        {
            foreach (string path in _marqueeBaseSelection) target.Add(path);
        }
        if (_marqueePane == PaneSide.Secondary)
        {
            if (SameSelectionSet(_secondarySelected, target)) return;
            _secondarySelected.Clear();
            foreach (string path in hits) _secondarySelected.Add(path);
            if (_marqueeAdditive)
            {
                foreach (string path in _marqueeBaseSelection) _secondarySelected.Add(path);
            }
            UpdateMarqueeAnchors(_secondarySelected, SecondaryRows, secondary: true);
            OnSecondarySelectionChanged();
            return;
        }
        if (SameSelectionSet(_selected, target)) return;
        _selected.Clear();
        foreach (string path in hits) _selected.Add(path);
        if (_marqueeAdditive)
        {
            foreach (string path in _marqueeBaseSelection) _selected.Add(path);
        }
        UpdateMarqueeAnchors(_selected, CurrentRows, secondary: false);
        OnSelectionChanged();
    }

    void UpdateMarqueeAnchors(HashSet<string> selection, IReadOnlyList<FileEntry> rows, bool secondary)
    {
        string first = "";
        for (int i = 0; i < rows.Count; i++)
        {
            if (!selection.Contains(rows[i].Path)) continue;
            first = rows[i].Path;
            break;
        }
        if (first.Length == 0)
        {
            if (secondary)
            {
                _secondarySelectionAnchor = "";
                _secondarySelectionAnchorIndex = -1;
                _secondarySelectionCursorIndex = -1;
            }
            else
            {
                _selectionAnchor = "";
                _selectionAnchorIndex = -1;
                _selectionCursorIndex = -1;
            }
            return;
        }
        int firstIndex = IndexOfRow(rows, first);
        int cursorIndex = firstIndex;
        for (int i = rows.Count - 1; i >= 0; i--)
        {
            if (selection.Contains(rows[i].Path)) { cursorIndex = i; break; }
        }
        if (secondary)
        {
            _secondarySelectionAnchor = first;
            _secondarySelectionAnchorIndex = firstIndex;
            _secondarySelectionCursorIndex = cursorIndex;
        }
        else
        {
            _selectionAnchor = first;
            _selectionAnchorIndex = firstIndex;
            _selectionCursorIndex = cursorIndex;
        }
    }

    static bool SameSelectionSet(HashSet<string> current, HashSet<string> next)
    {
        if (current.Count != next.Count) return false;
        foreach (string path in current)
            if (!next.Contains(path)) return false;
        return true;
    }

    void CaptureMarqueePointer()
    {
        _marqueePointerCaptured = false;
        if (_marqueePointerId == 0) return;
        try
        {
            var root = AppRootRef.Current;
            if (root is null) return;
            root.SetPointerCapture(_marqueePointerId);
            _marqueePointerCaptured = true;
        }
        catch { _marqueePointerCaptured = false; }
    }

    void ReleaseMarqueePointer()
    {
        if (!_marqueePointerCaptured) return;
        _marqueePointerCaptured = false;
        long pointerId = _marqueePointerId;
        _marqueePointerId = 0;
        if (pointerId == 0) return;
        try { AppRootRef.Current?.ReleasePointerCapture(pointerId); } catch { }
    }

    void CancelMarqueeForPointerDown()
    {
        _marqueePending = null;
        if (_marqueeActive) CancelMarquee();
    }
}

/// <summary>Fixed, click-through rubber-band rectangle overlay; only this small component tracks MarqueeVersion.</summary>
public sealed class MarqueeOverlayView : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        _ = store.MarqueeVersion.Value;
        bool visible = store.IsMarqueeActive && store.MarqueeWidth > 0.5 && store.MarqueeHeight > 0.5;
        string style = visible
            ? $"left:{store.MarqueeLeft.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}px;" +
              $"top:{store.MarqueeTop.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}px;" +
              $"width:{store.MarqueeWidth.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}px;" +
              $"height:{store.MarqueeHeight.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}px;"
            : "display:none;";
        var box = new Div
        {
            Id = "marquee-box",
            Class = (ClassValue)"marquee-box",
            Style = style,
        };
        box.Attributes["aria-hidden"] = "true";
        return box;
    }
}
