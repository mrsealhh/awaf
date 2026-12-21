"""Generate the deterministic demo workspace used by Awaf.Preview and README screenshots."""
from __future__ import annotations

import math
import os
import random
import time
import zipfile
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parent.parent
STUDIO = ROOT / "demo" / "Studio"


def lerp(a, b, t):
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(3))


def hex_rgb(value: str):
    value = value.lstrip("#")
    return tuple(int(value[i:i + 2], 16) for i in (0, 2, 4))


def landscape(path: Path, size=(1280, 760), top="#0f4c81", horizon="#6fd6f2", sun="#fff3c4",
              ranges=("#7b5ea7", "#533d7d", "#2d234a", "#15122b"), seed=1, sun_xy=(0.68, 0.32)):
    w, h = size
    rng = random.Random(seed)
    img = Image.new("RGB", size)
    px = img.load()
    top_c, hor_c = hex_rgb(top), hex_rgb(horizon)
    horizon_y = int(h * 0.62)
    for y in range(h):
        if y < horizon_y:
            t = y / horizon_y
            c = lerp(top_c, hor_c, t ** 1.3)
        else:
            t = (y - horizon_y) / max(1, h - horizon_y)
            c = lerp(tuple(int(v * 0.48) for v in hex_rgb(ranges[-1])), hex_rgb(ranges[-1]), t)
        for x in range(w):
            px[x, y] = c

    # Sun glow
    sx, sy = int(w * sun_xy[0]), int(h * sun_xy[1])
    glow = Image.new("RGBA", size, (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    r = int(w * 0.16)
    gd.ellipse([sx - r, sy - r, sx + r, sy + r], fill=(*hex_rgb(sun), 70))
    glow = glow.filter(ImageFilter.GaussianBlur(int(w * 0.045)))
    img = Image.alpha_composite(img.convert("RGBA"), glow).convert("RGB")
    draw = ImageDraw.Draw(img)
    sr = int(w * 0.048)
    draw.ellipse([sx - sr, sy - sr, sx + sr, sy + sr], fill=hex_rgb(sun))

    # Layered mountains
    base_y = horizon_y
    for idx, color in enumerate(ranges):
        pts = [(0, h)]
        y = base_y + idx * int(h * 0.055)
        step = max(60, int(w / 9))
        prev = y + rng.randint(-int(h * 0.05), int(h * 0.05))
        pts.append((0, prev))
        for x in range(step, w + step, step):
            ridge = math.sin(x * 0.006 + idx * 1.7 + seed) * h * 0.07
            ny = y + ridge + rng.randint(-int(h * 0.075), int(h * 0.075))
            pts.append((min(x, w), int(ny)))
        pts.append((w, h))
        draw.polygon(pts, fill=hex_rgb(color))
        # mist band
        band_y = y + int(h * 0.02)
        mist = Image.new("RGBA", size, (0, 0, 0, 0))
        md = ImageDraw.Draw(mist)
        md.rectangle([0, band_y, w, band_y + int(h * 0.06)], fill=(*hex_rgb(horizon), 34 - idx * 6))
        mist = mist.filter(ImageFilter.GaussianBlur(int(h * 0.03)))
        img = Image.alpha_composite(img.convert("RGBA"), mist).convert("RGB")
        draw = ImageDraw.Draw(img)

    # subtle vignette
    vig = Image.new("L", size, 0)
    vd = ImageDraw.Draw(vig)
    vd.rectangle([0, 0, w, h], fill=140)
    vd.ellipse([-int(w * 0.2), -int(h * 0.25), int(w * 1.2), int(h * 1.15)], fill=0)
    vig = vig.filter(ImageFilter.GaussianBlur(int(w * 0.08)))
    dark = Image.new("RGB", size, (5, 10, 22))
    img = Image.composite(img, dark, vig.point(lambda v: 255 - min(255, v * 2)))
    path.parent.mkdir(parents=True, exist_ok=True)
    img.save(path, "PNG", optimize=True)


def write_text(rel: str, text: str, mtime_offset_hours: float = 0.0):
    path = STUDIO / rel
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text.strip() + "\n", encoding="utf-8", newline="\n")
    touch(path, mtime_offset_hours)


def write_bytes(rel: str, data: bytes, mtime_offset_hours: float = 0.0):
    path = STUDIO / rel
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(data)
    touch(path, mtime_offset_hours)


def touch(path: Path, offset_hours: float):
    stamp = time.time() - offset_hours * 3600
    os.utime(path, (stamp, stamp))


def main():
    STUDIO.mkdir(parents=True, exist_ok=True)

    # Artwork
    landscape(STUDIO / "Cover art.png", top="#103c8f", horizon="#76e5f0", sun="#fff4bb",
              ranges=("#8d6bd1", "#5b40a0", "#2e215d", "#14102b"), seed=7, sun_xy=(0.6, 0.3))
    landscape(STUDIO / "Alpine lake.png", top="#0e5a8a", horizon="#a7efff", sun="#f2fbff",
              ranges=("#5c9ec4", "#3a6f98", "#234768", "#10243a"), seed=3)
    landscape(STUDIO / "Photos" / "City lights.png", top="#3a1c71", horizon="#ff9c7a", sun="#ffe8a8",
              ranges=("#c0608a", "#873f76", "#4f2858", "#20112b"), seed=11, sun_xy=(0.4, 0.3))
    landscape(STUDIO / "Photos" / "Coastline.png", top="#0b6e8a", horizon="#bdf3f2", sun="#fff6c9",
              ranges=("#4d9fa9", "#2d7987", "#1a5262", "#0b2b36"), seed=17, sun_xy=(0.75, 0.28))
    landscape(STUDIO / "Photos" / "Desert road.png", top="#1e4d8c", horizon="#ffd3a1", sun="#fff0c0",
              ranges=("#e08a5b", "#b96248", "#7d3d47", "#3a1e38"), seed=23, sun_xy=(0.52, 0.3))
    landscape(STUDIO / "Photos" / "Harbor dusk.png", top="#142f5e", horizon="#ffb08a", sun="#fff0c9",
              ranges=("#7c5d9c", "#533c7c", "#2e2453", "#151129"), seed=29, sun_xy=(0.3, 0.34))
    landscape(STUDIO / "Photos" / "Morning fog.png", top="#6ea9b8", horizon="#e4fbf5", sun="#ffffff",
              ranges=("#8bc2bd", "#629c9a", "#3c7476", "#21484e"), seed=31, sun_xy=(0.7, 0.24))

    write_text("README.md", """
# Studio · 轨道工作台示例

这是 **Awaf** 的演示工作区，用来展示文件浏览、预览窗格与 Quick Look。
所有内容都是为截图与演示生成的示例文件，不包含任何真实业务数据。

## 本周重点

- [x] 确定视觉方向：深海极光 + 玻璃面板 + 轨道意象
- [x] 完成首版文件浏览、标签页与预览
- [ ] 为大型目录加入虚拟滚动与文件系统监听
- [ ] 接入 Windows Shell 图标与右键菜单

## 设计原则

> 速度是一种视觉语言。列表先出现，其余在后台补齐。

| 模块 | 目标 |
| --- | --- |
| 浏览 | 列表先出现，其余在后台补齐 |
| 预览 | 图片、文本、Markdown 与元数据即时呈现 |
| 操作 | 复制、移动、重命名、回收站与撤销 |
| 隐私 | 本地优先，无账号、无遥测 |

按 `Space` 打开 Quick Look，在预览中浏览相邻项目。
""", 2.4)
    write_text("Meeting notes.txt", """
Studio weekly · 产品与体验

1. 浏览器的第一印象来自「打开文件夹有多快」，其次是信息密度。
2. 列表行高保持在 36–38 px，避免视觉噪音；路径栏使用面包屑，点击空白处编辑。
3. 预览窗格不要打断当前选择，空状态给出清晰提示。
4. 右键菜单第一屏放最常用的四个动作，其他动作按语义分组。
5. 版本节奏：v0.1 基础浏览 → v0.2 性能与索引 → v0.3 预览与分栏 → v0.4 平台集成。
""", 3.1)
    write_text("site.config.json", """
{
  "name": "Studio",
  "theme": "aurora",
  "accent": "#5ff2e0",
  "views": { "default": "details", "preview": true },
  "shortcuts": { "palette": "Ctrl+K", "search": "Ctrl+F", "quickLook": "Space" }
}
""", 5.2)
    write_text("Program.cs", """
using Awaf.Core;

namespace Studio.Sample;

public static class OrbitDemo
{
    public static string Describe(FileEntry entry) =>
        entry.IsDirectory
            ? $"文件夹 · {entry.Modified:yyyy-MM-dd}"
            : $"{entry.TypeName} · {Formatting.Size(entry.Size)}";
}
""", 7.5)
    write_text("theme.css", """
.orbit-card {
  border-radius: 18px;
  border: 1px solid rgba(140, 220, 226, 0.14);
  background: linear-gradient(135deg, rgba(12, 42, 49, 0.92), rgba(8, 24, 34, 0.88));
  box-shadow: 0 22px 64px rgba(0, 0, 0, 0.36);
}
.orbit-card::after {
  content: "";
  position: absolute;
  inset: -40% auto auto -20%;
  width: 320px;
  height: 320px;
  background: radial-gradient(circle, rgba(95, 242, 224, 0.24), transparent 68%);
}
""", 8.7)
    write_text("Brand/identity.txt", """
品牌关键词：轨道、玻璃、极光、精确、安静。
主色：#5FF2E0（极光青）
辅色：#68B8FF（星云蓝）
深色背景：#050E13
""", 12.0)
    write_text("Website/index.html", """
<!doctype html>
<html lang="zh-CN">
<head>
  <meta charset="utf-8">
  <title>Studio · Orbit</title>
</head>
<body>
  <main class="orbit-card">
    <h1>Orbit through your files.</h1>
    <p>Files, in orbit.</p>
  </main>
</body>
</html>
""", 14.3)
    write_text("Archive/old-notes.txt", """
2025 归档
- 初版文件索引原型（内存目录树）
- 键盘导航实验：上下左右与空格预览
- 玻璃面板材质对比：不透明度 0.78 / 0.82 / 0.88
""", 26.0)
    storyboard = "\n".join(f"- 镜头 {i:02d}：轨道文件夹从星环中穿过，镜头缓慢推进。" for i in range(1, 19))
    write_text("Storyboard outline.txt", "《Orbit》15 秒开场分镜\n\n" + storyboard, 4.6)

    # Media-ish placeholders (valid enough to classify, not intended for playback)
    write_bytes("Contract (signed).pdf", b"%PDF-1.4\n% Awaf demo placeholder document\n%%EOF\n", 9.9)
    demo_media = ROOT / "tools" / "demo_media"
    interview_seed = demo_media / "Interview.mp3"
    teaser_seed = demo_media / "Product teaser.mp4"
    if interview_seed.exists():
        write_bytes("Interview.mp3", interview_seed.read_bytes(), 11.2)
    else:
        write_bytes("Interview.mp3", b"ID3\x04\x00\x00\x00\x00\x00\x00" + b"\x00" * 256, 11.2)
    if teaser_seed.exists():
        write_bytes("Product teaser.mp4", teaser_seed.read_bytes(), 15.8)
    else:
        write_bytes("Product teaser.mp4", b"\x00\x00\x00\x18ftypmp42" + b"\x00" * 512, 15.8)

    # Real zip backup
    zip_path = STUDIO / "Website backup.zip"
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as archive:
        archive.writestr("Website/index.html", (STUDIO / "Website" / "index.html").read_text(encoding="utf-8"))
        archive.writestr("Website/theme.css", (STUDIO / "theme.css").read_text(encoding="utf-8"))
        archive.writestr("Website/site.config.json", (STUDIO / "site.config.json").read_text(encoding="utf-8"))
    touch(zip_path, 16.5)

    print(f"demo workspace ready: {STUDIO}")


if __name__ == "__main__":
    main()
