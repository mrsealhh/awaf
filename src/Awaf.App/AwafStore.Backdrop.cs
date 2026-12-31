using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class AwafStore
{
    // ---- Workspace backdrop ----------------------------------------------------------------------------

    readonly BackdropImageService _backdropService = new();
    bool _backdropSuspendedForMinimize;

    /// <summary>True while the decoded backdrop was released on minimize and will reload lazily on restore.</summary>
    public bool BackdropSuspendedForMinimize => _backdropSuspendedForMinimize;

    /// <summary>Decoded backdrop image for the current file, or null when no backdrop is active.</summary>
    public ImageSource? BackdropSource => _backdropService.CurrentSource;
    public int BackdropReadCount => _backdropService.ReadCount;
    public int BackdropDecodeCount => _backdropService.DecodeCount;
    public bool HasBackdrop => BackdropImagePath.Peek().Length > 0 && _backdropService.CurrentSource is not null;

    /// <summary>
    /// Validates and applies a custom backdrop image. On any validation failure the current backdrop is
    /// cleared, <see cref="BackdropError"/> is updated with a friendly reason and false is returned.
    /// </summary>
    public bool SetBackdropImage(string? path) => SetBackdropImage(path, out _);

    public bool SetBackdropImage(string? path, out string error)
    {
        error = "";
        if (_disposed)
        {
            error = Awaf.Core.Loc.T("应用已关闭。");
            return false;
        }

        bool solid = SolidMode.Peek();
        ImageSource? previousSource = _backdropService.CurrentSource;
        if (_backdropService.TryLoad(path, out BackdropImageInfo? info, out string loadError) && info is not null)
        {
            string previousPath = BackdropImagePath.Peek();
            bool pathChanged = !string.Equals(previousPath, info.Path, StringComparison.OrdinalIgnoreCase);
            bool sourceChanged = !solid && !ReferenceEquals(previousSource, info.Source);
            bool hadError = BackdropError.Peek().Length > 0;
            // Solid mode hides the workspace backdrop: validate/apply the path but never retain the decoded styled bitmap.
            if (solid) _backdropService.Clear();
            BackdropImagePath.Value = info.Path;
            BackdropError.Value = "";
            ThemeBackdropDraft.Value = info.Path;
            if (pathChanged || sourceChanged || hadError) BackdropVersion.Value++;
            ThemeRuntime.ApplyDynamicTheme(this);
            if (pathChanged || sourceChanged || hadError) Persist();
            return true;
        }

        error = loadError;
        bool hadBackdrop = BackdropImagePath.Peek().Length > 0 || _backdropService.HasCached;
        _backdropService.Clear();
        BackdropImagePath.Value = "";
        BackdropError.Value = loadError;
        BackdropVersion.Value++;
        ThemeRuntime.ApplyDynamicTheme(this);
        if (hadBackdrop) Persist();
        return false;
    }

    public void ClearBackdropImage()
    {
        if (_disposed) return;
        bool hadPath = BackdropImagePath.Peek().Length > 0;
        bool hadCache = _backdropService.HasCached;
        bool hadError = BackdropError.Peek().Length > 0;
        bool hadDraft = ThemeBackdropDraft.Peek().Length > 0;
        _backdropService.Clear();
        BackdropImagePath.Value = "";
        BackdropError.Value = "";
        ThemeBackdropDraft.Value = "";
        if (hadPath || hadCache) BackdropVersion.Value++;
        if (hadPath || hadCache || hadError || hadDraft)
        {
            ThemeRuntime.ApplyDynamicTheme(this);
            Persist();
        }
    }

    public void SetBackdropOpacity(double opacity)
    {
        if (_disposed) return;
        opacity = ThemeRuntime.NormalizeBackdropOpacity(opacity);
        if (Math.Abs(BackdropOpacity.Peek() - opacity) < 0.0001) return;
        BackdropOpacity.Value = opacity;
        ThemeRuntime.ApplyDynamicTheme(this);
        Persist();
    }

    /// <summary>
    /// Re-checks the current backdrop file on disk. Unchanged files reuse the cache without reading;
    /// rewritten files reload, and a vanished/invalid file silently clears the backdrop.
    /// </summary>
    public bool RefreshBackdrop()
    {
        if (_disposed) return false;
        string path = BackdropImagePath.Peek();
        if (path.Length == 0) return false;

        bool solid = SolidMode.Peek();
        BackdropImageInfo? before = _backdropService.Current;
        if (_backdropService.TryLoad(path, out BackdropImageInfo? info, out _) && info is not null)
        {
            bool sourceChanged = !solid && !ReferenceEquals(before?.Source, info.Source);
            bool pathChanged = !string.Equals(before?.Path ?? path, info.Path, StringComparison.OrdinalIgnoreCase);
            if (solid) _backdropService.Clear();
            if (!sourceChanged && !pathChanged) return false;
            BackdropImagePath.Value = info.Path;
            ThemeBackdropDraft.Value = info.Path;
            BackdropError.Value = "";
            BackdropVersion.Value++;
            ThemeRuntime.ApplyDynamicTheme(this);
            Persist();
            return true;
        }

        _backdropService.Clear();
        BackdropImagePath.Value = "";
        ThemeBackdropDraft.Value = "";
        BackdropError.Value = "";
        BackdropVersion.Value++;
        ThemeRuntime.ApplyDynamicTheme(this);
        Persist();
        return true;
    }

    void ApplyBackdropFromSettings(string normalizedPath)
    {
        _backdropService.Clear();
        BackdropError.Value = "";
        bool solid = SolidMode.Peek();
        if (normalizedPath.Length > 0 && _backdropService.TryLoad(normalizedPath, out BackdropImageInfo? info, out _) && info is not null)
        {
            if (solid) _backdropService.Clear();
            BackdropImagePath.Value = info.Path;
            ThemeBackdropDraft.Value = info.Path;
        }
        else
        {
            // Missing / unreadable / invalid files at startup silently fall back to the themed background.
            BackdropImagePath.Value = "";
            ThemeBackdropDraft.Value = "";
        }
        BackdropVersion.Value++;
    }

    /// <summary>
    /// Releases the decoded backdrop bitmap when entering solid mode and reloads it lazily when returning to styled mode.
    /// The saved path is preserved across the switch so the styled visual returns exactly as configured.
    /// </summary>
    void SyncBackdropForSolidMode(bool solidMode)
    {
        if (solidMode)
        {
            bool hadDecoded = _backdropService.HasCached || _backdropService.CurrentSource is not null;
            if (hadDecoded) _backdropService.Clear();
            if (hadDecoded) BackdropVersion.Value++;
            ThemeRuntime.ApplyDynamicTheme(this);
            return;
        }
        string path = BackdropImagePath.Peek();
        if (path.Length == 0) return;
        if (_backdropService.CurrentSource is not null) return;
        if (_backdropService.TryLoad(path, out BackdropImageInfo? info, out _) && info is not null)
        {
            BackdropImagePath.Value = info.Path;
            ThemeBackdropDraft.Value = info.Path;
            BackdropError.Value = "";
        }
        else
        {
            _backdropService.Clear();
            BackdropImagePath.Value = "";
            ThemeBackdropDraft.Value = "";
            BackdropError.Value = "";
        }
        BackdropVersion.Value++;
        ThemeRuntime.ApplyDynamicTheme(this);
    }

    bool ResetBackdropForAppearance()
    {
        bool changed = false;
        if (BackdropImagePath.Peek().Length > 0) { BackdropImagePath.Value = ""; changed = true; }
        if (BackdropError.Peek().Length > 0) { BackdropError.Value = ""; changed = true; }
        if (ThemeBackdropDraft.Peek().Length > 0) { ThemeBackdropDraft.Value = ""; changed = true; }
        if (_backdropService.HasCached) { _backdropService.Clear(); changed = true; }
        if (Math.Abs(BackdropOpacity.Peek() - ThemeRuntime.DefaultBackdropOpacity) > 0.0001)
        {
            BackdropOpacity.Value = ThemeRuntime.DefaultBackdropOpacity;
            changed = true;
        }
        if (changed) BackdropVersion.Value++;
        return changed;
    }

    /// <summary>
    /// Releases the decoded styled backdrop bitmap while the window is minimized (solid mode already keeps none).
    /// The saved path stays intact and <see cref="RestoreBackdropAfterMinimize"/> reloads it when the window returns.
    /// </summary>
    internal void SuspendBackdropForMinimize()
    {
        if (_disposed || SolidMode.Peek()) return;
        if (_backdropService.CurrentSource is null && !_backdropService.HasCached) return;
        _backdropService.Clear();
        _backdropSuspendedForMinimize = true;
    }

    /// <summary>Reloads the styled backdrop bitmap suspended by <see cref="SuspendBackdropForMinimize"/> on restore.</summary>
    internal void RestoreBackdropAfterMinimize()
    {
        if (!_backdropSuspendedForMinimize) return;
        _backdropSuspendedForMinimize = false;
        if (_disposed || SolidMode.Peek()) return;
        if (_backdropService.CurrentSource is not null) return;
        string path = BackdropImagePath.Peek();
        if (path.Length == 0) return;
        if (_backdropService.TryLoad(path, out BackdropImageInfo? info, out _) && info is not null)
        {
            BackdropVersion.Value++;
            ThemeRuntime.ApplyDynamicTheme(this);
            return;
        }
        // The file vanished or became invalid while minimized: mirror RefreshBackdrop's silent fallback.
        _backdropService.Clear();
        BackdropImagePath.Value = "";
        ThemeBackdropDraft.Value = "";
        BackdropError.Value = "";
        BackdropVersion.Value++;
        ThemeRuntime.ApplyDynamicTheme(this);
    }

    void DisposeBackdrop()
    {
        _backdropSuspendedForMinimize = false;
        _backdropService.Dispose();
    }
}
