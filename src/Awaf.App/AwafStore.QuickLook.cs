using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class AwafStore
{
    public const int QuickLookZoomMin = 50;
    public const int QuickLookZoomMax = 400;
    public const int QuickLookZoomStep = 25;
    public const int QuickLookZoomDefault = 100;
    public static string PreviewTextCopiedMessage => Awaf.Core.Loc.T("已复制文本");

    /// <summary>Current Quick Look image zoom percentage (100 = fit to the Quick Look stage).</summary>
    public State<int> QuickLookZoomPercent { get; } = new(QuickLookZoomDefault);

    /// <summary>The most recent preview text handed to the clipboard (kept for diagnostics and tests).</summary>
    public State<string?> LastCopiedText { get; } = new((string?)null);

    /// <summary>Scroll container of the Quick Look content stage, used for keyboard paging.</summary>
    public Ref<Element> QuickLookScrollRef { get; } = new();

    public int QuickLookZoom => QuickLookZoomPercent.Peek();

    public void ZoomQuickLookIn() => SetQuickLookZoom(QuickLookZoomPercent.Peek() + QuickLookZoomStep);

    public void ZoomQuickLookOut() => SetQuickLookZoom(QuickLookZoomPercent.Peek() - QuickLookZoomStep);

    public void ZoomQuickLookReset() => SetQuickLookZoom(QuickLookZoomDefault);

    public void SetQuickLookZoom(int percent)
    {
        int clamped = Math.Clamp(percent, QuickLookZoomMin, QuickLookZoomMax);
        if (QuickLookZoomPercent.Peek() == clamped) return;
        QuickLookZoomPercent.Value = clamped;
    }

    public void ResetQuickLookZoom()
    {
        if (QuickLookZoomPercent.Peek() == QuickLookZoomDefault) return;
        QuickLookZoomPercent.Value = QuickLookZoomDefault;
    }

    /// <summary>Returns the loaded Quick Look image when the current target is a decodable inline image.</summary>
    public PreviewData? TryGetQuickLookImage()
    {
        if (!QuickLookOpen.Peek()) return null;
        var target = QuickLook.Value;
        if (target.Loading) return null;
        var data = target.Data;
        if (data is null || data.Kind != PreviewKind.Image) return null;
        if (data.ImageBytes is null || data.ImageBytes.Length == 0) return null;
        return data;
    }

    /// <summary>Returns the loaded Quick Look text/markdown/source preview when it has text to copy.</summary>
    public PreviewData? TryGetQuickLookText()
    {
        if (!QuickLookOpen.Peek()) return null;
        var target = QuickLook.Value;
        if (target.Loading) return null;
        var data = target.Data;
        if (data is null || data.Kind != PreviewKind.Text || string.IsNullOrEmpty(data.Text)) return null;
        return data;
    }

    /// <summary>
    /// Resolves the text that a copy action should place on the clipboard. Text previews copy the
    /// bounded raw preview text (including Markdown source); other preview kinds have nothing to copy.
    /// </summary>
    public static string? PreviewCopyText(PreviewData? data) =>
        data is { Kind: PreviewKind.Text } && !string.IsNullOrEmpty(data.Text) ? data.Text : null;

    public string? ResolvePreviewCopyText(PreviewData? data) => PreviewCopyText(data);

    public bool CopyPreviewText(PreviewData? data)
    {
        string? text = PreviewCopyText(data);
        if (text is null)
        {
            Notify(Awaf.Core.Loc.T("没有可复制的文本。"), NoticeKind.Info);
            return false;
        }
        LastCopiedText.Value = text;
        _ = CopyTextAsync(text, PreviewTextCopiedMessage);
        return true;
    }

    /// <summary>Returns keyboard focus to the app root after Quick Look closes, even when a portal button was focused.</summary>
    public void RestoreAppFocusSoon()
    {
        void FocusRoot()
        {
            var root = AppRootRef.Current ?? FindAppRootElement();
            root?.Focus();
        }
        FocusRoot();
        _uiRoot?.RequestAfterLayout(FocusRoot);
    }

    Element? FindAppRootElement()
    {
        var start = _uiRoot?.RootElement;
        if (start is null) return null;
        var stack = new Stack<Element>();
        stack.Push(start);
        while (stack.Count > 0)
        {
            var element = stack.Pop();
            if (string.Equals(element.Id, "app-root", StringComparison.Ordinal)) return element;
            for (int i = element.Children.Count - 1; i >= 0; i--) stack.Push(element.Children[i]);
        }
        return start;
    }

    public double QuickLookScrollOffsetY => ResolveQuickLookScrollController()?.OffsetY ?? 0;

    public bool ScrollQuickLookPage(int direction)
    {
        var controller = ResolveQuickLookScrollController();
        if (controller is null || direction == 0) return false;
        double max = Math.Max(0, controller.MaxOffset.Y);
        if (max <= 0.5) return false;
        double viewport = controller.ViewportSize.Height;
        double step = viewport > 0 ? Math.Max(48, viewport * 0.85) : 360;
        double target = Math.Clamp(controller.OffsetY + direction * step, 0, max);
        controller.JumpTo(controller.OffsetX, target);
        return true;
    }

    public bool ScrollQuickLookToEdge(bool end)
    {
        var controller = ResolveQuickLookScrollController();
        if (controller is null) return false;
        double max = Math.Max(0, controller.MaxOffset.Y);
        double target = end ? max : 0;
        if (Math.Abs(controller.OffsetY - target) < 0.5) return true;
        controller.JumpTo(controller.OffsetX, target);
        return true;
    }

    ScrollController? ResolveQuickLookScrollController()
    {
        var element = QuickLookScrollRef.Current;
        if (element is null) return null;
        return element.ScrollController ?? element.GetScrollContainer();
    }
}
