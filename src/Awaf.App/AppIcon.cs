using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Embedded application icon (future-glass orbit folder artwork).</summary>
public static class AppIcon
{
    const string ResourceName = "Awaf.App.Assets.awaf-icon.png";

    /// <summary>Window/taskbar icon edge: 64 px covers 100–200% DPI caption and taskbar slots without keeping a 512 px bitmap resident.</summary>
    public const int WindowIconSize = 64;

    /// <summary>Hero/in-app icon edge: the embedded PNG is pre-scaled to 296 px (148 CSS px at 200% DPI)
    /// so startup decodes only the size the UI needs instead of a full 512 px bitmap.</summary>
    public const int SourceIconSize = 296;

    sealed class IconBitmaps(Bitmap window, Bitmap source)
    {
        public Bitmap Window { get; } = window;
        public Bitmap Source { get; } = source;
    }

    static readonly Lazy<byte[]> s_png = new(LoadPng, isThreadSafe: true);
    static readonly Lazy<IconBitmaps> s_bitmaps = new(CreateBitmaps, isThreadSafe: true);
    static readonly Lazy<ImageSource> s_source = new(() => ImageSource.FromBitmap(s_bitmaps.Value.Source), isThreadSafe: true);

    public static byte[] PngBytes => s_png.Value;
    public static ImageSource Source => s_source.Value;
    public static Bitmap WindowBitmap => s_bitmaps.Value.Window;

    static byte[] LoadPng()
    {
        using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("Embedded app icon resource is missing: " + ResourceName);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    static IconBitmaps CreateBitmaps()
    {
        using var full = PngCodec.Decode(s_png.Value);
        byte[] source = full.ToRgbaUnpremultiplied();
        int srcW = full.Width;
        int srcH = full.Height;
        return new IconBitmaps(Scale(source, srcW, srcH, WindowIconSize), Scale(source, srcW, srcH, SourceIconSize));
    }

    static Bitmap Scale(byte[] source, int srcW, int srcH, int requested)
    {
        int targetW = Math.Min(requested, srcW);
        int targetH = Math.Min(requested, srcH);
        if (srcW == targetW && srcH == targetH)
            return Bitmap.FromRgbaUnpremultiplied(source, new PixelSize(targetW, targetH), PixelFormat.Rgba8888);

        // Area-average downscale so the retained bitmaps stay bounded (64 px = 16 KB, 296 px = 342 KB) instead of 1 MB.
        byte[] scaled = new byte[targetW * targetH * 4];
        for (int y = 0; y < targetH; y++)
        {
            int y0 = y * srcH / targetH;
            int y1 = Math.Max(y0 + 1, (y + 1) * srcH / targetH);
            for (int x = 0; x < targetW; x++)
            {
                int x0 = x * srcW / targetW;
                int x1 = Math.Max(x0 + 1, (x + 1) * srcW / targetW);
                int r = 0, g = 0, b = 0, a = 0, n = 0;
                for (int sy = y0; sy < y1; sy++)
                {
                    int row = sy * srcW * 4;
                    for (int sx = x0; sx < x1; sx++)
                    {
                        int p = row + sx * 4;
                        int alpha = source[p + 3];
                        r += source[p] * alpha;
                        g += source[p + 1] * alpha;
                        b += source[p + 2] * alpha;
                        a += alpha;
                        n++;
                    }
                }
                int o = (y * targetW + x) * 4;
                if (a > 0)
                {
                    scaled[o] = (byte)(r / a);
                    scaled[o + 1] = (byte)(g / a);
                    scaled[o + 2] = (byte)(b / a);
                    scaled[o + 3] = (byte)(a / Math.Max(1, n));
                }
            }
        }
        return Bitmap.FromRgbaUnpremultiplied(scaled, new PixelSize(targetW, targetH), PixelFormat.Rgba8888);
    }
}
