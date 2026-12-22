namespace Awaf.Core;

/// <summary>Persisted window bounds and maximized state (headless-safe plain data).</summary>
public sealed class WindowPlacementSettings
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; } = WindowPlacementRules.DefaultWidth;
    public int Height { get; set; } = WindowPlacementRules.DefaultHeight;
    public bool Maximized { get; set; }

    public WindowPlacementSettings Copy() => new()
    {
        X = X,
        Y = Y,
        Width = Width,
        Height = Height,
        Maximized = Maximized,
    };
}

/// <summary>Virtual-screen bounds in physical pixels; X/Y may be negative for monitors left/above the primary.</summary>
public readonly record struct ScreenRect(int X, int Y, int Width, int Height)
{
    public bool IsValid => Width > 0 && Height > 0;
}

/// <summary>
/// Pure normalization/clamping rules for persisted window placement. Kept free of Win32 so it can be
/// verified headlessly; the desktop host supplies the real virtual-screen rectangle.
/// </summary>
public static class WindowPlacementRules
{
    public const int MinWidth = 1120;
    public const int MinHeight = 700;
    public const int MaxWidth = 4096;
    public const int MaxHeight = 4096;
    public const int DefaultWidth = 1440;
    public const int DefaultHeight = 900;
    public const int VisibleTitleWidth = 160;
    public const int VisibleTitleHeight = 36;

    public static readonly ScreenRect DefaultScreen = new(0, 0, 1920, 1080);

    /// <summary>Normalizes width/height for storage without touching monitor-relative coordinates.</summary>
    public static WindowPlacementSettings? NormalizeForStorage(WindowPlacementSettings? raw)
    {
        if (raw is null) return null;
        return new WindowPlacementSettings
        {
            X = raw.X,
            Y = raw.Y,
            Width = ClampDimension(raw.Width, MinWidth, MaxWidth, DefaultWidth),
            Height = ClampDimension(raw.Height, MinHeight, MaxHeight, DefaultHeight),
            Maximized = raw.Maximized,
        };
    }

    /// <summary>
    /// Returns clamped bounds guaranteeing at least a visible title-area strip inside the virtual screen.
    /// A null placement produces the default 1440x900 centered on <paramref name="virtualScreen"/>.
    /// </summary>
    public static WindowPlacementSettings Normalize(WindowPlacementSettings? raw, ScreenRect? virtualScreen = null)
    {
        ScreenRect screen = virtualScreen is { IsValid: true } provided ? provided : DefaultScreen;
        int width = ClampDimension(raw?.Width ?? DefaultWidth, MinWidth, MaxWidth, DefaultWidth);
        int height = ClampDimension(raw?.Height ?? DefaultHeight, MinHeight, MaxHeight, DefaultHeight);
        int rawX;
        int rawY;
        if (raw is null)
        {
            rawX = screen.X + (screen.Width - width) / 2;
            rawY = screen.Y + (screen.Height - height) / 2;
        }
        else
        {
            rawX = raw.X;
            rawY = raw.Y;
        }

        long left = screen.X;
        long top = screen.Y;
        long right = (long)screen.X + screen.Width;
        long bottom = (long)screen.Y + screen.Height;

        long minX = left - width + VisibleTitleWidth;
        long maxX = right - VisibleTitleWidth;
        long minY = top;
        long maxY = bottom - VisibleTitleHeight;

        int x = minX > maxX ? (int)Math.Clamp(left, int.MinValue, int.MaxValue) : (int)Math.Clamp(rawX, minX, maxX);
        int y = minY > maxY ? (int)Math.Clamp(top, int.MinValue, int.MaxValue) : (int)Math.Clamp(rawY, minY, maxY);

        return new WindowPlacementSettings
        {
            X = x,
            Y = y,
            Width = width,
            Height = height,
            Maximized = raw?.Maximized ?? false,
        };
    }

    static int ClampDimension(int value, int min, int max, int fallback)
    {
        if (value <= 0) value = fallback;
        return Math.Clamp(value, min, max);
    }
}

public sealed partial class AwafSettings
{
    /// <summary>Show the notification-area icon while Awaf is running (default on).</summary>
    public bool EnableTrayIcon { get; set; } = true;

    /// <summary>When on, minimizing hides the window to the tray instead of the taskbar (default off).</summary>
    public bool MinimizeToTray { get; set; }

    /// <summary>Last window bounds/state; null for legacy profiles so the default 1440x900 placement is used.</summary>
    public WindowPlacementSettings? WindowPlacement { get; set; }
}
