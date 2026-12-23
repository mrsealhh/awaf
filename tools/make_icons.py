"""Build AWAF icon assets from the supplied future-glass orbit folder artwork.

The source artwork has a pure black backdrop around the rounded-square icon tile.
This script flood-fills that backdrop to alpha=0, crops to the tile and writes:
  - src/Awaf.App/Assets/awaf-icon.png   (window / title bar / About)
  - src/Awaf.App/Assets/awaf.ico        (Win32 executable icon, multi-resolution)
  - docs/assets/awaf-icon.png           (README artwork)
"""
from __future__ import annotations

from collections import deque
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
SOURCE = ROOT / "docs" / "assets" / "icon-source.png"
APP_ASSETS = ROOT / "src" / "Awaf.App" / "Assets"
DOC_ASSETS = ROOT / "docs" / "assets"


def make_transparent(source: Image.Image, threshold: int = 26) -> Image.Image:
    rgb = source.convert("RGB")
    w, h = rgb.size
    px = rgb.load()
    outside = bytearray(w * h)
    queue: deque[tuple[int, int]] = deque()

    def is_backdrop(x: int, y: int) -> bool:
        r, g, b = px[x, y]
        return max(r, g, b) <= threshold

    def seed(x: int, y: int) -> None:
        if is_backdrop(x, y) and not outside[y * w + x]:
            outside[y * w + x] = 1
            queue.append((x, y))

    for x in range(w):
        seed(x, 0)
        seed(x, h - 1)
    for y in range(h):
        seed(0, y)
        seed(w - 1, y)
    while queue:
        x, y = queue.popleft()
        if x > 0:
            seed(x - 1, y)
        if x + 1 < w:
            seed(x + 1, y)
        if y > 0:
            seed(x, y - 1)
        if y + 1 < h:
            seed(x, y + 1)

    rgba = Image.new("RGBA", (w, h))
    out = rgba.load()
    for y in range(h):
        row = y * w
        for x in range(w):
            r, g, b = px[x, y]
            if outside[row + x]:
                out[x, y] = (0, 0, 0, 0)
            else:
                out[x, y] = (r, g, b, 255)

    bbox = rgba.getbbox()
    if bbox is None:
        raise SystemExit("No icon content found in source image")
    return rgba.crop(bbox)


def area_downscale(image: Image.Image, size: int) -> Image.Image:
    """Area-average premultiplied downscale matching AppIcon.Scale in the app."""
    src = image.convert("RGBA")
    w, h = src.size
    px = src.load()
    out = Image.new("RGBA", (size, size))
    op = out.load()
    for y in range(size):
        y0 = y * h // size
        y1 = max(y0 + 1, (y + 1) * h // size)
        for x in range(size):
            x0 = x * w // size
            x1 = max(x0 + 1, (x + 1) * w // size)
            r = g = b = a = n = 0
            for sy in range(y0, y1):
                for sx in range(x0, x1):
                    pr, pg, pb, pa = px[sx, sy]
                    r += pr * pa
                    g += pg * pa
                    b += pb * pa
                    a += pa
                    n += 1
            if a > 0:
                op[x, y] = (r // a, g // a, b // a, a // max(1, n))
    return out


def main() -> None:
    APP_ASSETS.mkdir(parents=True, exist_ok=True)
    DOC_ASSETS.mkdir(parents=True, exist_ok=True)

    source = Image.open(SOURCE)
    icon = make_transparent(source)

    # A tiny transparent margin keeps a clean antialiased edge when the OS scales the icon.
    square = Image.new("RGBA", (icon.width + 16, icon.height + 16), (0, 0, 0, 0))
    square.alpha_composite(icon, (8, 8))

    large = square.resize((512, 512), Image.Resampling.LANCZOS)
    large.save(DOC_ASSETS / "awaf-icon.png", optimize=True)

    # The app only displays a 64 px window icon and a 296 px hero bitmap, so embed a
    # pre-scaled 296 px asset (area-average matches AppIcon.Scale) to keep Awaf.exe smaller.
    area_downscale(large, 296).save(APP_ASSETS / "awaf-icon.png", optimize=True)

    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    frames = [square.resize((s, s), Image.Resampling.LANCZOS) for s in sizes]
    frames[-1].save(
        APP_ASSETS / "awaf.ico",
        format="ICO",
        sizes=[(s, s) for s in sizes],
        append_images=frames[:-1],
    )
    print(f"icon extracted: {icon.width}x{icon.height}; wrote PNG(512) and ICO({', '.join(map(str, sizes))})")


if __name__ == "__main__":
    main()
