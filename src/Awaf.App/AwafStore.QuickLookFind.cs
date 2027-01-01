using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class AwafStore
{
    public static string QuickLookFindUnsupportedMessage => Awaf.Core.Loc.T("当前内容不支持文本搜索");
    public static string QuickLookFindLoadingMessage => Awaf.Core.Loc.T("正在准备预览…");

    sealed record QuickLookFindMatch(int Offset, int Length, int Line, int Block);

    readonly List<QuickLookFindMatch> _quickLookFindMatches = [];

    /// <summary>Whether the Quick Look find bar is open.</summary>
    public State<bool> QuickLookFindOpen { get; } = new(false);

    /// <summary>Current find query (raw, spaces preserved).</summary>
    public State<string> QuickLookFindQuery { get; } = new("");

    /// <summary>Total number of non-overlapping matches in the current preview content.</summary>
    public State<int> QuickLookFindMatchCount { get; } = new(0);

    /// <summary>Zero-based active match index, or -1 when there is no active match.</summary>
    public State<int> QuickLookFindActiveIndex { get; } = new(-1);

    /// <summary>Character offset of the active match in the searched text (rendered block text for Markdown).</summary>
    public State<int> QuickLookFindActiveOffset { get; } = new(-1);

    /// <summary>One-based raw line number of the active match for plain text/source previews, or -1 for Markdown.</summary>
    public State<int> QuickLookFindActiveLine { get; } = new(-1);

    /// <summary>Zero-based rendered Markdown block index of the active match, or -1 for plain text/source previews.</summary>
    public State<int> QuickLookFindActiveBlock { get; } = new(-1);

    /// <summary>True when the current Quick Look preview has text content that can be searched.</summary>
    public State<bool> QuickLookFindSupported { get; } = new(false);

    /// <summary>Friendly explanation shown by the find bar (empty unless unsupported/loading).</summary>
    public State<string> QuickLookFindMessage { get; } = new("");

    /// <summary>Last vertical scroll offset applied when jumping to the active match (for diagnostics/tests).</summary>
    public State<double> QuickLookFindScrollOffsetY { get; } = new(0);

    public Ref<Element> QuickLookFindInputRef { get; } = new();
    public Ref<Element> QuickLookFindToggleRef { get; } = new();

    /// <summary>Formatted count shown in the find bar: "current/total", "无匹配" or "不可搜索".</summary>
    public string QuickLookFindStatusText
    {
        get
        {
            if (!QuickLookFindSupported.Value) return Awaf.Core.Loc.T("不可搜索");
            int count = QuickLookFindMatchCount.Value;
            if (count == 0) return QuickLookFindQuery.Value.Length == 0 ? "0 / 0" : Awaf.Core.Loc.T("无匹配");
            int active = QuickLookFindActiveIndex.Value;
            return $"{Math.Max(0, active) + 1} / {count}";
        }
    }

    public void OpenQuickLookFind()
    {
        if (!QuickLookOpen.Peek()) return;
        if (QuickLookFindOpen.Peek())
        {
            FocusQuickLookFindInput();
            return;
        }
        ResetQuickLookFindData();
        QuickLookFindOpen.Value = true;
        RefreshQuickLookFindMatches();
        FocusQuickLookFindInput();
    }

    public void CloseQuickLookFind()
    {
        bool wasOpen = QuickLookFindOpen.Peek();
        QuickLookFindOpen.Value = false;
        ResetQuickLookFindData();
        QuickLookFindSupported.Value = false;
        if (!wasOpen) return;
        if (!QuickLookOpen.Peek()) return;
        var toggle = QuickLookFindToggleRef.Current;
        if (toggle is not null) toggle.Focus();
        FocusLater(QuickLookFindToggleRef);
    }

    public void ToggleQuickLookFind()
    {
        if (QuickLookFindOpen.Peek()) CloseQuickLookFind();
        else OpenQuickLookFind();
    }

    /// <summary>Clears the query, matches and active selection while keeping the find bar state unchanged.</summary>
    public void ResetQuickLookFind()
    {
        ResetQuickLookFindData();
        if (QuickLookFindOpen.Peek()) RefreshQuickLookFindMatches();
        else QuickLookFindSupported.Value = false;
    }

    public void SetQuickLookFindQuery(string? value)
    {
        if (!QuickLookOpen.Peek()) return;
        QuickLookFindQuery.Value = value ?? "";
        RefreshQuickLookFindMatches();
    }

    public bool QuickLookFindNext() => StepQuickLookFind(1);

    public bool QuickLookFindPrevious() => StepQuickLookFind(-1);

    public bool IsQuickLookFindMatchLine(int lineNumber)
    {
        if (lineNumber <= 0 || _quickLookFindMatches.Count == 0) return false;
        foreach (var match in _quickLookFindMatches)
            if (match.Line == lineNumber) return true;
        return false;
    }

    public bool IsQuickLookFindMatchBlock(int blockIndex)
    {
        if (blockIndex < 0 || _quickLookFindMatches.Count == 0) return false;
        foreach (var match in _quickLookFindMatches)
            if (match.Block == blockIndex) return true;
        return false;
    }

    /// <summary>Handles keys while the find input is focused; printable keys return false so the input receives them.</summary>
    public bool HandleQuickLookFindInputKey(KeyEvent e)
    {
        if (!QuickLookFindOpen.Peek()) return false;
        string key = e.Key;
        if (string.IsNullOrEmpty(key)) return false;
        bool ctrl = (e.Modifiers & AwAUI.Platform.KeyModifiers.Control) != 0;
        bool shift = (e.Modifiers & AwAUI.Platform.KeyModifiers.Shift) != 0;
        if (key.Equals("Escape", StringComparison.OrdinalIgnoreCase))
        {
            CloseQuickLookFind();
            return true;
        }
        if (key.Equals("Enter", StringComparison.OrdinalIgnoreCase))
        {
            if (shift) QuickLookFindPrevious();
            else QuickLookFindNext();
            return true;
        }
        if (key.Equals("F3", StringComparison.OrdinalIgnoreCase))
        {
            if (shift) QuickLookFindPrevious();
            else QuickLookFindNext();
            return true;
        }
        if (ctrl && key.Equals("F", StringComparison.OrdinalIgnoreCase))
        {
            FocusQuickLookFindInput();
            return true;
        }
        return false;
    }

    /// <summary>Scrolls the Quick Look content stage so the active match line/block is visible. Deterministic (no animation).</summary>
    public bool ScrollQuickLookToActiveFind()
    {
        if (!QuickLookOpen.Peek() || QuickLookFindActiveIndex.Peek() < 0) return false;
        var controller = ResolveQuickLookScrollController();
        if (controller is null) return false;
        var target = FindQuickLookElement("ql-find-current-line") ?? FindQuickLookElement("ql-find-current-block");
        if (target is null) return false;
        double max = Math.Max(0, controller.MaxOffset.Y);
        if (max <= 0.5)
        {
            QuickLookFindScrollOffsetY.Value = controller.OffsetY;
            return false;
        }
        var viewportElement = QuickLookScrollRef.Current ?? controller.Element;
        double viewportTop = viewportElement?.BoundingRect.Y ?? 0;
        double viewportHeight = controller.ViewportSize.Height;
        double targetTop = target.BoundingRect.Y - viewportTop + controller.OffsetY;
        double targetHeight = target.BoundingRect.Height;
        double visible = Math.Max(0, viewportHeight);
        double centering = Math.Max(24, (visible - Math.Min(targetHeight, visible > 0 ? visible : targetHeight)) * 0.35);
        double desired = Math.Clamp(targetTop - centering, 0, max);
        bool moved = Math.Abs(desired - controller.OffsetY) > 0.5;
        if (moved) controller.JumpTo(controller.OffsetX, desired);
        QuickLookFindScrollOffsetY.Value = controller.OffsetY;
        return moved;
    }

    void FocusQuickLookFindInput()
    {
        QuickLookFindInputRef.Current?.Focus();
        FocusLater(QuickLookFindInputRef);
    }

    void ResetQuickLookFindData()
    {
        QuickLookFindQuery.Value = "";
        _quickLookFindMatches.Clear();
        QuickLookFindMatchCount.Value = 0;
        QuickLookFindActiveIndex.Value = -1;
        QuickLookFindActiveOffset.Value = -1;
        QuickLookFindActiveLine.Value = -1;
        QuickLookFindActiveBlock.Value = -1;
        QuickLookFindMessage.Value = "";
        QuickLookFindScrollOffsetY.Value = 0;
    }

    void ResetQuickLookFindForContentChange()
    {
        if (!QuickLookFindOpen.Peek() && QuickLookFindQuery.Peek().Length == 0 && _quickLookFindMatches.Count == 0 && !QuickLookFindSupported.Peek())
            return;
        QuickLookFindOpen.Value = false;
        ResetQuickLookFindData();
        QuickLookFindSupported.Value = false;
    }

    bool TryGetQuickLookSearchTarget(out PreviewData? data, out bool loading)
    {
        data = null;
        loading = false;
        if (!QuickLookOpen.Peek()) return false;
        var target = QuickLook.Value;
        if (target.Loading)
        {
            loading = true;
            return false;
        }
        var current = target.Data;
        if (current is null || !string.Equals(current.Path, target.Path, StringComparison.OrdinalIgnoreCase)) return false;
        if (current.Kind != PreviewKind.Text || current.Text is null) return false;
        data = current;
        return true;
    }

    void RefreshQuickLookFindMatches()
    {
        _quickLookFindMatches.Clear();
        bool supported = TryGetQuickLookSearchTarget(out var data, out bool loading);
        QuickLookFindSupported.Value = supported;
        string query = QuickLookFindQuery.Peek();
        if (QuickLookFindOpen.Peek())
            QuickLookFindMessage.Value = supported ? "" : (loading ? QuickLookFindLoadingMessage : QuickLookFindUnsupportedMessage);
        else
            QuickLookFindMessage.Value = "";

        if (supported && data is not null && query.Length > 0)
        {
            if (PreviewUi.IsMarkdownPreview(data)) CollectQuickLookFindMarkdownMatches(data.Text ?? "", query);
            else CollectQuickLookFindTextMatches(data.Text ?? "", query);
        }

        QuickLookFindMatchCount.Value = _quickLookFindMatches.Count;
        if (_quickLookFindMatches.Count == 0)
        {
            QuickLookFindActiveIndex.Value = -1;
            QuickLookFindActiveOffset.Value = -1;
            QuickLookFindActiveLine.Value = -1;
            QuickLookFindActiveBlock.Value = -1;
            QuickLookFindScrollOffsetY.Value = 0;
            return;
        }
        ApplyQuickLookFindActive(0);
    }

    // Plain text / source previews: search the bounded raw preview text (same content Copy Preview Text returns),
    // ordinal case-insensitive, non-overlapping matches, mapping each match to its one-based raw line number.
    void CollectQuickLookFindTextMatches(string text, string query)
    {
        int start = 0;
        int scan = 0;
        int line = 1;
        while (start <= text.Length - query.Length)
        {
            int index = text.IndexOf(query, start, StringComparison.OrdinalIgnoreCase);
            if (index < 0) break;
            for (int i = scan; i < index; i++)
                if (text[i] == '\n') line++;
            scan = index;
            _quickLookFindMatches.Add(new QuickLookFindMatch(index, query.Length, line, -1));
            start = index + query.Length;
        }
    }

    // Markdown previews: search the rendered plain text of the first MarkdownQuickBlocks blocks (inline syntax markers
    // such as ** are stripped, code-fence content is included) so matches correspond to visible blocks; each match maps
    // to a zero-based rendered block index (QuickLookFindActiveLine stays -1 for Markdown).
    void CollectQuickLookFindMarkdownMatches(string text, string query)
    {
        var doc = MarkdownDocument.Parse(text);
        int limit = Math.Min(doc.Blocks.Count, PreviewUi.MarkdownQuickBlocks);
        int cumulative = 0;
        for (int blockIndex = 0; blockIndex < limit; blockIndex++)
        {
            string blockText = PreviewUi.MarkdownBlockPlainText(doc.Blocks[blockIndex]);
            if (blockText.Length >= query.Length)
            {
                int start = 0;
                while (start <= blockText.Length - query.Length)
                {
                    int index = blockText.IndexOf(query, start, StringComparison.OrdinalIgnoreCase);
                    if (index < 0) break;
                    _quickLookFindMatches.Add(new QuickLookFindMatch(cumulative + index, query.Length, -1, blockIndex));
                    start = index + query.Length;
                }
            }
            cumulative += blockText.Length + 1;
        }
    }

    bool StepQuickLookFind(int delta)
    {
        if (!QuickLookFindOpen.Peek()) return false;
        int count = _quickLookFindMatches.Count;
        if (count == 0) return false;
        int current = QuickLookFindActiveIndex.Peek();
        int next = current < 0
            ? (delta >= 0 ? 0 : count - 1)
            : (current + delta % count + count) % count;
        ApplyQuickLookFindActive(next);
        return true;
    }

    void ApplyQuickLookFindActive(int index)
    {
        var match = _quickLookFindMatches[index];
        QuickLookFindActiveIndex.Value = index;
        QuickLookFindActiveOffset.Value = match.Offset;
        QuickLookFindActiveLine.Value = match.Line;
        QuickLookFindActiveBlock.Value = match.Block;
        _uiRoot?.RequestAfterLayout(() => ScrollQuickLookToActiveFind());
    }

    Element? FindQuickLookElement(string id)
    {
        var start = _uiRoot?.RootElement ?? AppRootRef.Current;
        if (start is null) return null;
        var stack = new Stack<Element>();
        stack.Push(start);
        while (stack.Count > 0)
        {
            var element = stack.Pop();
            if (string.Equals(element.Id, id, StringComparison.Ordinal)) return element;
            for (int i = element.Children.Count - 1; i >= 0; i--) stack.Push(element.Children[i]);
        }
        return null;
    }
}
