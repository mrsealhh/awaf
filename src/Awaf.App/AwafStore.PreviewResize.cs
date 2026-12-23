using Awaf.Core;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Pointer-driven horizontal resizing for the preview pane. The drag handle sits on the left edge of the
/// preview shell; width changes clamp to <see cref="ThemeSettingValues.MinPreviewPaneWidth"/>..
/// <see cref="ThemeSettingValues.MaxPreviewPaneWidth"/> (and never squeezes the file area below a small floor),
/// persist on release, and can be cancelled with Esc restoring the pre-drag width.
/// </summary>
public sealed partial class AwafStore
{
    bool _previewResizeActive;
    double _previewResizeStartX;
    double _previewResizeStartWidth;
    long _previewResizePointerId;

    public bool IsResizingPreview => _previewResizeActive;
    public double PreviewPaneWidthValue => PreviewPaneWidth.Peek();

    public void BeginPreviewResize(double pointerX, long pointerId = 0)
    {
        if (_disposed) return;
        CancelDragInternal(suppressClick: false);
        _previewResizeActive = true;
        _previewResizeStartX = pointerX;
        _previewResizeStartWidth = PreviewPaneWidth.Peek();
        _previewResizePointerId = pointerId;
        if (pointerId != 0)
        {
            try { AppRootRef.Current?.SetPointerCapture(pointerId); }
            catch { _previewResizePointerId = 0; }
        }
    }

    public void UpdatePreviewResize(double pointerX)
    {
        if (!_previewResizeActive || _disposed) return;
        double delta = _previewResizeStartX - pointerX;
        double max = ThemeSettingValues.MaxPreviewPaneWidth;
        try
        {
            double rootWidth = _uiRoot?.RootElement.BoundingRect.Width ?? 0;
            if (rootWidth > 0)
            {
                double dynamicMax = Math.Max(ThemeSettingValues.MinPreviewPaneWidth, rootWidth - 420);
                max = Math.Min(max, dynamicMax);
            }
        }
        catch { }
        double next = Math.Clamp(_previewResizeStartWidth + delta, ThemeSettingValues.MinPreviewPaneWidth, max);
        next = Math.Round(next);
        if (Math.Abs(next - PreviewPaneWidth.Peek()) >= 0.5)
            PreviewPaneWidth.Value = next;
    }

    public bool HandlePreviewResizeMove(Point position)
    {
        if (!_previewResizeActive) return false;
        UpdatePreviewResize(position.X);
        return true;
    }

    public bool HandlePreviewResizeUp(long pointerId, Point position)
    {
        if (!_previewResizeActive) return false;
        UpdatePreviewResize(position.X);
        EndPreviewResize();
        return true;
    }

    public void EndPreviewResize()
    {
        if (!_previewResizeActive) return;
        _previewResizeActive = false;
        ReleasePreviewResizeCapture();
        Persist();
    }

    public bool CancelPreviewResize()
    {
        if (!_previewResizeActive) return false;
        _previewResizeActive = false;
        PreviewPaneWidth.Value = _previewResizeStartWidth;
        ReleasePreviewResizeCapture();
        return true;
    }

    public void ResetPreviewPaneWidth()
    {
        if (_disposed) return;
        PreviewPaneWidth.Value = ThemeSettingValues.DefaultPreviewPaneWidth;
        Persist();
    }

    void ReleasePreviewResizeCapture()
    {
        long pointerId = _previewResizePointerId;
        _previewResizePointerId = 0;
        if (pointerId == 0) return;
        try { AppRootRef.Current?.ReleasePointerCapture(pointerId); } catch { }
    }
}
