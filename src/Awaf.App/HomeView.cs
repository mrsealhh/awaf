using System.Globalization;
using System.Numerics;
using Awaf.Core;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Home dashboard: orbit hero, quick access tiles, recents, storage overview.</summary>
public sealed class HomeView : Component
{
    protected override Node Build()
    {
        StartupTrace.MarkOnce("home-build-start");
        var store = Use<AwafStore>();
        _ = store.SidebarVersion.Value;
        _ = store.ActiveTab.Value;
        _ = store.TabsVersion.Value;
        _ = store.IsLight.Value;
        _ = store.Accent.Value;
        _ = store.RecycleListing.Value;
        _ = store.KeymapVersion.Value;
        _ = store.ShellIconVersion.Value;
        _ = store.DragVersion.Value;
        bool solidMode = store.SolidMode.Value;

        var quick = ShellPlaces.GetQuickPlaces();
        var drives = ShellPlaces.GetDrives();
        int recycleCount = store.RecycleListing.Peek()?.Entries.Count ?? 0;
        var recent = store.RecentLocations.Where(Directory.Exists).Take(5).ToArray();
        var recentFiles = store.RecentFiles.Where(File.Exists).Take(5).ToArray();
        string home = PathUtil.HomeDirectory;
        string downloads = DownloadsPath();

        var root = new Div { Class = (ClassValue)"home" };

        // Hero: solid mode hides the decorative orbit visual, so skip building its drawing surface and nodes.
        var heroChildren = new NodeList();
        if (!solidMode) heroChildren.Add(HeroVisual());
        heroChildren.Add(new Div
        {
            Class = (ClassValue)"hero-copy",
            Children =
            [
                new Div
                {
                    Class = (ClassValue)"hero-eyebrow",
                    Children =
                    [
                        new Div { Class = (ClassValue)"hero-dot" },
                        new Text("AWAF ORBIT · v" + AwafStore.CurrentVersionText) { Class = (ClassValue)"hero-eyebrow-text" },
                    ],
                },
                new Text(Awaf.Core.Loc.T("让文件，沿着轨道运转。")) { Class = (ClassValue)"hero-title" },
                new Text(Awaf.Core.Loc.T("一个用 C# 与 AwAUI 打造的原生文件工作台。快速浏览、即时预览、专注整理，不打扰你的思路。")) { Class = (ClassValue)"hero-sub" },
                new Div
                {
                    Class = (ClassValue)"hero-actions",
                    Children =
                    [
                        Ui.IconTextButton("hero-open-home", UiIcons.FolderOpen, Awaf.Core.Loc.T("打开个人文件夹"), __ => _ = store.NavigateAsync(home), "btn primary hero-btn", tooltip: home, iconSize: "16px"),
                        Ui.IconTextButton("hero-open-downloads", UiIcons.Download, Awaf.Core.Loc.T("浏览下载"), __ => _ = store.NavigateAsync(downloads), "btn hero-btn", tooltip: downloads, iconSize: "16px"),
                        new Div { Class = (ClassValue)"hero-kbd-hint", Children = [new Text(store.EffectiveShortcutCompact("palette")), new Text(Awaf.Core.Loc.T("命令面板"))] },
                    ],
                },
            ],
        });
        root.Children.Add(new Div { Class = (ClassValue)"home-hero", Children = heroChildren });

        // Stats
        var stats = new Div { Class = (ClassValue)"home-stats" };
        stats.Children.Add(StatCard(UiIcons.StarFilled, "teal", quick.Count.ToString(CultureInfo.InvariantCulture), Awaf.Core.Loc.T("快速访问位置"), Awaf.Core.Loc.T("桌面、下载、文档与媒体库")));
        stats.Children.Add(StatCard(UiIcons.PinFilled, "violet", store.PinnedFavorites.Count.ToString(CultureInfo.InvariantCulture), Awaf.Core.Loc.T("已固定文件夹"), store.PinnedFavorites.Count == 0 ? Awaf.Core.Loc.T("右键文件夹或按 ") + store.EffectiveShortcut("pin-folder") + Awaf.Core.Loc.T(" 固定") : PathUtil.GetDisplayName(store.PinnedFavorites[0])));
        stats.Children.Add(StatCard(UiIcons.HardDrive, "azure", drives.Count.ToString(CultureInfo.InvariantCulture), Awaf.Core.Loc.T("就绪驱动器"), drives.Count > 0 ? drives[0].DisplayName : Awaf.Core.Loc.T("未检测到驱动器")));
        stats.Children.Add(StatCard(UiIcons.Clock, "amber", (recent.Length + recentFiles.Length).ToString(CultureInfo.InvariantCulture), Awaf.Core.Loc.T("最近记录"), Awaf.Core.Loc.T("只保存在本机设置中")));
        root.Children.Add(stats);

        // Aligned 2x2 dashboard grid: cards share equal columns and each row stretches to the same height.
        var columns = new Div { Class = (ClassValue)"home-columns" };

        // Quick access card
        var quickGrid = new Div { Class = (ClassValue)"home-quick-grid" };
        quickGrid.Attributes["role"] = "list";
        quickGrid.Attributes["aria-label"] = Awaf.Core.Loc.T("快速访问");
        foreach (var place in quick.Take(8))
        {
            var card = new AwAUI.UI.Button
            {
                Id = "home-place-" + place.Id,
                Class = (ClassValue)("quick-card" + store.DropZoneClass(place.Path)),
                OnClick = __ =>
                {
                    if (store.ConsumeDragClickSuppression()) return;
                    _ = store.NavigateAsync(place.Path);
                },
                OnPointerDown = e =>
                {
                    if (e.Button != PointerButtons.Right) return;
                    e.PreventDefault();
                    e.StopPropagation();
                    store.OpenPlaceContextMenu(place.Path, e.Position.X, e.Position.Y);
                },
                Children =
                [
                    new Div
                    {
                        Class = (ClassValue)("quick-card-icon tone-" + place.AccentKey),
                        Children = [ShellIconUi.ForPath(store, place.Path, 19, UiIcons.ForKey(place.IconKey), alt: place.Label)],
                    },
                    new Div
                    {
                        Class = (ClassValue)"quick-card-text",
                        Children =
                        [
                            new Text(place.Label) { Class = (ClassValue)"quick-card-name" },
                            new Text(place.Path) { Class = (ClassValue)"quick-card-path" },
                        ],
                    },
                    Ui.Glyph(UiIcons.ChevronRight, "14px", "quick-card-arrow"),
                ],
            };
            card.Attributes["title"] = place.Path + Awaf.Core.Loc.T("\n右键：打开 / 粘贴 / 属性 · 拖入文件可移动或复制");
            card.Attributes["aria-label"] = place.Label;
            card.Attributes["data-drop-path"] = place.Path;
            quickGrid.Children.Add(card);
        }
        var recycleCard = new AwAUI.UI.Button
        {
            Id = "home-recycle-bin",
            Class = (ClassValue)"quick-card recycle-quick-card",
            OnClick = __ => _ = store.NavigateAsync(Locations.Recycle),
            Children =
            [
                new Div { Class = (ClassValue)"quick-card-icon tone-amber", Children = [Ui.Glyph(UiIcons.Trash, "19px")] },
                new Div
                {
                    Class = (ClassValue)"quick-card-text",
                    Children =
                    [
                        new Text(Awaf.Core.Loc.T("回收站")) { Class = (ClassValue)"quick-card-name" },
                        new Text(recycleCount > 0 ? Awaf.Core.Loc.T($"{recycleCount} 个项目可还原") : Awaf.Core.Loc.T("还原已删除的项目")) { Class = (ClassValue)"quick-card-path" },
                    ],
                },
                Ui.Glyph(UiIcons.ChevronRight, "14px", "quick-card-arrow"),
            ],
        };
        recycleCard.Attributes["title"] = Awaf.Core.Loc.T("回收站：查看、还原或永久删除已删除的项目");
        recycleCard.Attributes["aria-label"] = Awaf.Core.Loc.T("回收站");
        quickGrid.Children.Add(recycleCard);
        var quickContent = new Div { Class = (ClassValue)"home-quick-wrap", Children = [quickGrid] };
        if (quick.Count > 8)
            quickContent.Children.Add(new Text(Awaf.Core.Loc.T($"另有 {quick.Count - 8} 个位置可在左侧“收藏”或 {store.EffectiveShortcutCompact("palette")} 命令面板中访问")) { Class = (ClassValue)"home-quick-more" });
        columns.Children.Add(Card(Awaf.Core.Loc.T("快速访问"), "Quick access", null, quickContent));

        // Recent locations + recent files
        var recentChildren = new NodeList();
        if (recent.Length == 0 && recentFiles.Length == 0)
        {
            recentChildren.Add(new Div
            {
                Class = (ClassValue)"home-empty",
                Children =
                [
                    new Div { Class = (ClassValue)"home-empty-icon", Children = [Ui.Glyph(UiIcons.Orbit, "22px")] },
                    new Div
                    {
                        Class = (ClassValue)"home-empty-text",
                        Children =
                        [
                            new Text(Awaf.Core.Loc.T("还没有最近记录")) { Class = (ClassValue)"home-empty-title" },
                            new Text(Awaf.Core.Loc.T("打开任意文件夹或文件后，它们会出现在这里，方便下次继续。")) { Class = (ClassValue)"home-empty-sub" },
                        ],
                    },
                ],
            });
        }
        else
        {
            var list = new Div { Class = (ClassValue)"home-list" };
            foreach (string path in recent)
            {
                string captured = path;
                string label = PathUtil.GetDisplayName(captured);
                string parent = Path.GetDirectoryName(captured) ?? captured;
                var row = new Div
                {
                    Class = (ClassValue)("recent-row" + store.DropZoneClass(captured)),
                    OnClick = __ =>
                    {
                        if (store.ConsumeDragClickSuppression()) return;
                        _ = store.NavigateAsync(captured);
                    },
                    OnPointerDown = e =>
                    {
                        if (e.Button != PointerButtons.Right) return;
                        e.PreventDefault();
                        e.StopPropagation();
                        store.OpenPlaceContextMenu(captured, e.Position.X, e.Position.Y);
                    },
                    Children =
                    [
                        new Div { Class = (ClassValue)"recent-icon tone-teal", Children = [ShellIconUi.ForPath(store, captured, 16, UiIcons.ForKey(ShellPlaces.IconKeyForPath(captured)), alt: label)] },
                        new Div
                        {
                            Class = (ClassValue)"recent-text",
                            Children =
                            [
                                new Text(label) { Class = (ClassValue)"recent-name" },
                                new Text(parent) { Class = (ClassValue)"recent-path" },
                            ],
                        },
                        Ui.Glyph(UiIcons.ChevronRight, "14px", "recent-arrow"),
                    ],
                };
                row.Attributes["title"] = captured;
                row.Attributes["data-drop-path"] = captured;
                list.Children.Add(row);
            }
            foreach (string file in recentFiles)
            {
                string captured = file;
                string name = Path.GetFileName(captured);
                string folder = Path.GetDirectoryName(captured) ?? "";
                var kind = FileClassifier.Classify(name, false);
                var row = new Div
                {
                    Class = (ClassValue)"recent-row",
                    OnClick = __ => _ = store.OpenFileWithShellAsync(captured),
                    Children =
                    [
                        new Div { Class = (ClassValue)("recent-icon tone-" + FileVisuals.Tone(kind)), Children = [ShellIconUi.ForPath(store, captured, 16, UiIcons.ForKind(kind), alt: name)] },
                        new Div
                        {
                            Class = (ClassValue)"recent-text",
                            Children =
                            [
                                new Text(name) { Class = (ClassValue)"recent-name" },
                                new Text(folder) { Class = (ClassValue)"recent-path" },
                            ],
                        },
                        Ui.Glyph(UiIcons.ExternalLink, "13px", "recent-arrow"),
                    ],
                };
                row.Attributes["title"] = captured;
                list.Children.Add(row);
            }
            recentChildren.Add(list);
        }
        var recentCard = Card(Awaf.Core.Loc.T("最近访问"), "Pick up where you left off", null, new Div { Children = recentChildren });

        // Storage card
        var driveChildren = new NodeList();
        if (drives.Count == 0)
        {
            driveChildren.Add(new Text(Awaf.Core.Loc.T("未检测到就绪的驱动器。")) { Class = (ClassValue)"home-empty-sub" });
        }
        foreach (var drive in drives)
        {
            int pct = (int)Math.Round(drive.UsedFraction * 100);
            var driveCard = new Div
            {
                Class = (ClassValue)("home-drive" + store.DropZoneClass(drive.RootPath)),
                OnClick = __ =>
                {
                    if (store.ConsumeDragClickSuppression()) return;
                    _ = store.NavigateAsync(drive.RootPath);
                },
                OnPointerDown = e =>
                {
                    if (e.Button != PointerButtons.Right) return;
                    e.PreventDefault();
                    e.StopPropagation();
                    store.OpenPlaceContextMenu(drive.RootPath, e.Position.X, e.Position.Y);
                },
                Children =
                [
                    new Div
                    {
                        Class = (ClassValue)"home-drive-top",
                        Children =
                        [
                            new Div { Class = (ClassValue)"home-drive-icon", Children = [ShellIconUi.ForPath(store, drive.RootPath, 17, UiIcons.HardDrive, alt: drive.DisplayName)] },
                            new Div
                            {
                                Class = (ClassValue)"home-drive-text",
                                Children =
                                [
                                    new Text(drive.DisplayName) { Class = (ClassValue)"home-drive-name" },
                                    new Text(drive.CapacityText) { Class = (ClassValue)"home-drive-cap" },
                                ],
                            },
                            new Text($"{pct}%") { Class = (ClassValue)"home-drive-pct" },
                        ],
                    },
                    new Div
                    {
                        Class = (ClassValue)"drive-meter big",
                        Children = [new Div { Class = (ClassValue)("drive-fill" + (pct >= 88 ? " is-full" : "")), Style = $"width:{Math.Clamp(pct, 2, 100)}%;" }],
                    },
                ],
            };
            driveCard.Attributes["title"] = drive.RootPath + Awaf.Core.Loc.T("\n右键：打开 / 粘贴 / 属性 · 拖入文件可移动或复制");
            driveCard.Attributes["data-drop-path"] = drive.RootPath;
            driveChildren.Add(driveCard);
        }
        columns.Children.Add(Card(Awaf.Core.Loc.T("驱动器"), "Storage at a glance", Ui.IconButton("home-refresh", UiIcons.Refresh, Awaf.Core.Loc.T("刷新主页"), _ => { store.SidebarVersion.Value++; store.TabsVersion.Value++; }, "icon-btn card-action"), new Div { Children = driveChildren }));

        // Tips card (placed in the bottom-right cell, aligned with Recent)
        columns.Children.Add(recentCard);
        columns.Children.Add(Card(Awaf.Core.Loc.T("快捷开始"), "Keyboard first", null, new Div
        {
            Class = (ClassValue)"home-tips",
            Children = new NodeList
            {
                TipRow("Ctrl K", Awaf.Core.Loc.T("打开命令面板，跳转到任意位置或执行命令")),
                TipRow("Ctrl F", Awaf.Core.Loc.T("搜索当前文件夹；按 Enter 递归查找子文件夹")),
                TipRow("Space", Awaf.Core.Loc.T("Quick Look 快速预览图片、文本与元数据")),
                TipRow("F1", Awaf.Core.Loc.T("查看完整快捷键列表")),
            },
        }));

        root.Children.Add(columns);

        // GitHub / releases / feedback guidance strip (every button opens the verified HTTPS page)
        var communityActions = new Div
        {
            Class = (ClassValue)"home-github-actions",
            Children =
            [
                Ui.IconTextButton("home-github-pages", UiIcons.Globe, Awaf.Core.Loc.T("项目主页"), _ => store.OpenGitHubPage(), "btn sm", iconSize: "13px"),
                Ui.IconTextButton("home-github-releases", UiIcons.Download, "Releases", _ => store.OpenGitHubReleases(), "btn sm", iconSize: "13px"),
                Ui.IconTextButton("home-github-repo", UiIcons.Github, Awaf.Core.Loc.T("GitHub 仓库"), _ => store.OpenGitHubRepository(), "btn sm", iconSize: "13px"),
            ],
        };
        root.Children.Add(new Div
        {
            Class = (ClassValue)"home-github",
            Children =
            [
                new Div { Class = (ClassValue)"home-github-icon", Children = [Ui.Glyph(UiIcons.Github, "18px")] },
                new Div
                {
                    Class = (ClassValue)"home-github-text",
                    Children =
                    [
                        new Text(Awaf.Core.Loc.T("开源协作 · GitHub 发布与引导")) { Class = (ClassValue)"home-github-title" },
                        new Text(Awaf.Core.Loc.T($"当前 v{AwafStore.CurrentVersionText} · 仅从 GitHub Releases 检查更新，下载经 SHA-256 校验；项目主页、校验清单与问题反馈都在 GitHub。")) { Class = (ClassValue)"home-github-sub" },
                    ],
                },
                communityActions,
            ],
        });

        // Pinned favorites (if any) appear as a dedicated strip
        if (store.PinnedFavorites.Count > 0)
        {
            var pinnedRow = new Div { Class = (ClassValue)"home-pinned-row" };
            foreach (string path in store.PinnedFavorites.Take(8))
            {
                string captured = path;
                var chip = new AwAUI.UI.Button
                {
                    Class = (ClassValue)("home-pin-chip" + store.DropZoneClass(captured)),
                    OnClick = __ =>
                    {
                        if (store.ConsumeDragClickSuppression()) return;
                        _ = store.NavigateAsync(captured);
                    },
                    OnPointerDown = e =>
                    {
                        if (e.Button != PointerButtons.Right) return;
                        e.PreventDefault();
                        e.StopPropagation();
                        store.OpenPlaceContextMenu(captured, e.Position.X, e.Position.Y);
                    },
                    Children =
                    [
                        Ui.Glyph(UiIcons.StarFilled, "13px", "home-pin-icon"),
                        new Text(PathUtil.GetDisplayName(captured)) { Class = (ClassValue)"home-pin-name" },
                    ],
                };
                chip.Attributes["title"] = captured;
                chip.Attributes["data-drop-path"] = captured;
                pinnedRow.Children.Add(chip);
            }
            root.Children.Add(Card(Awaf.Core.Loc.T("已固定的文件夹"), "Pinned favorites", null, pinnedRow));
        }

        StartupTrace.MarkOnce("home-build-end");
        return new Div { Class = (ClassValue)"home-scroll", Children = [root] };
    }

    static string DownloadsPath() => ShellPlaces.DownloadsPath;

    /// <summary>Hero artwork: the real app icon in a floating glass stage with fine orbital arcs and two feature chips.</summary>
    static Node HeroVisual()
    {
        return new Div
        {
            Class = (ClassValue)"hero-visual",
            Children =
            [
                new Div { Class = (ClassValue)"hero-glow" },
                new OrbitArt(),
                new Image
                {
                    Source = AppIcon.Source,
                    Width = 148,
                    Height = 148,
                    Alt = Awaf.Core.Loc.T("Awaf 轨道文件夹图标"),
                    Class = (ClassValue)"hero-icon",
                },
                new Div
                {
                    Class = (ClassValue)"hero-chip hero-chip-a",
                    Children =
                    [
                        new Div { Class = (ClassValue)"hero-chip-dot" },
                        new Text(Awaf.Core.Loc.T("实时同步 · 静默刷新")) { Class = (ClassValue)"hero-chip-text" },
                    ],
                },
                new Div
                {
                    Class = (ClassValue)"hero-chip hero-chip-b",
                    Children =
                    [
                        new Div { Class = (ClassValue)"hero-chip-glyph", Children = [Ui.Glyph(UiIcons.Sparkles, "11px")] },
                        new Text(Awaf.Core.Loc.T("Markdown · 语法高亮")) { Class = (ClassValue)"hero-chip-text" },
                    ],
                },
            ],
        };
    }

    static Node StatCard(AwAUI.Svg.SvgDocument icon, string tone, string value, string label, string hint)
    {
        return new Div
        {
            Class = (ClassValue)"stat",
            Children =
            [
                new Div { Class = (ClassValue)("stat-icon tone-" + tone), Children = [Ui.Glyph(icon, "18px")] },
                new Div
                {
                    Class = (ClassValue)"stat-body",
                    Children =
                    [
                        new Div
                        {
                            Class = (ClassValue)"stat-line",
                            Children =
                            [
                                new Text(value) { Class = (ClassValue)"stat-value" },
                                new Text(label) { Class = (ClassValue)"stat-label" },
                            ],
                        },
                        new Text(hint) { Class = (ClassValue)"stat-hint" },
                    ],
                },
            ],
        };
    }

    static Node Card(string title, string subtitle, Node? action, Node content)
    {
        var headerChildren = new NodeList
        {
            new Div
            {
                Class = (ClassValue)"home-card-title-wrap",
                Children =
                [
                    new Text(title) { Class = (ClassValue)"home-card-title" },
                    new Text(subtitle) { Class = (ClassValue)"home-card-sub" },
                ],
            },
            new Div { Class = (ClassValue)"flex-spacer" },
        };
        if (action is not null) headerChildren.Add(action);
        return new Div
        {
            Class = (ClassValue)"home-card",
            Children =
            [
                new Div { Class = (ClassValue)"home-card-head", Children = headerChildren },
                content,
            ],
        };
    }

    static Node TipRow(string keys, string text)
    {
        return new Div
        {
            Class = (ClassValue)"tip-row",
            Children =
            [
                new Div { Class = (ClassValue)"tip-keys", Children = [new Text(keys)] },
                new Text(text) { Class = (ClassValue)"tip-text" },
            ],
        };
    }
}

/// <summary>Fine orbital arcs and sparkles behind the hero app icon (drawn natively with DrawingSurface).</summary>
public sealed class OrbitArt : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        bool light = store.IsLight.Value;
        return new DrawingSurface
        {
            Class = (ClassValue)"orbit-canvas",
            Width = 340,
            Height = 224,
            Draw = ctx => Paint(ctx.DrawingContext, ctx.ContentBox, light),
        };
    }

    static void Paint(DrawingContext dc, Rect box, bool light)
    {
        float w = box.Width, h = box.Height;
        if (w < 10 || h < 10) return;
        var c = new Point(w * 0.5f, h * 0.5f);

        string lineA = light ? "#A60B8E90" : "#8A5FF2E0";
        string lineB = light ? "#7A2478C9" : "#6E68B8FF";
        string lineC = light ? "#4D6F8A90" : "#4AFFFFFF";
        string sparkA = light ? "#990B8E90" : "#D9FFFFFF";
        string sparkB = light ? "#732478C9" : "#99A9FFF6";

        // Delicate orbital arcs behind the floating icon.
        DrawOrbit(dc, c, 152, 55, -23, lineA, 1.5f);
        DrawOrbit(dc, c, 138, 46, 32, lineB, 1.2f);
        DrawOrbit(dc, c, 121, 38, 80, lineC, 1.0f);

        // Small satellites with soft glow.
        DrawDot(dc, c, 152, 55, -23, 24, 4.0f, light ? "#0B8E90" : "#E8FFFB", light ? "#7BCFD0" : "#5FF2E0");
        DrawDot(dc, c, 138, 46, 32, 202, 3.0f, light ? "#1A5FA8" : "#E6F2FF", light ? "#8CC3F0" : "#79B8FF");

        // Two tiny four-point sparkles for depth.
        DrawSparkle(dc, new Point(c.X - 88, c.Y - 66), 6.2f, Color.Parse(sparkA));
        DrawSparkle(dc, new Point(c.X + 96, c.Y + 72), 4.0f, Color.Parse(sparkB));
    }

    static void DrawOrbit(DrawingContext dc, Point c, float rx, float ry, float degrees, string color, float stroke)
    {
        dc.Save();
        dc.Transform(Matrix3x2.CreateRotation(degrees * MathF.PI / 180f, new Vector2(c.X, c.Y)));
        var path = VectorPath.FromEllipse(new Rect(c.X - rx, c.Y - ry, rx * 2, ry * 2));
        dc.StrokePath(path, Color.Parse(color), new Stroke(stroke));
        dc.Restore();
    }

    static void DrawDot(DrawingContext dc, Point c, float rx, float ry, float degrees, float orbitDegrees, float radius, string inner, string outer)
    {
        float rotation = degrees * MathF.PI / 180f;
        float t = orbitDegrees * MathF.PI / 180f;
        float x = rx * MathF.Cos(t), y = ry * MathF.Sin(t);
        float px = x * MathF.Cos(rotation) - y * MathF.Sin(rotation);
        float py = x * MathF.Sin(rotation) + y * MathF.Cos(rotation);
        var p = new Point(c.X + px, c.Y + py);
        dc.FillCircle(p, radius * 2.4f, Color.Parse(outer).WithAlpha(0.24f));
        dc.FillCircle(p, radius, Color.Parse(inner));
    }

    static void DrawSparkle(DrawingContext dc, Point c, float r, Color color)
    {
        var path = new PathBuilder()
            .MoveTo(new Point(c.X, c.Y - r))
            .QuadTo(new Point(c.X + r * 0.18f, c.Y - r * 0.18f), new Point(c.X + r, c.Y))
            .QuadTo(new Point(c.X + r * 0.18f, c.Y + r * 0.18f), new Point(c.X, c.Y + r))
            .QuadTo(new Point(c.X - r * 0.18f, c.Y + r * 0.18f), new Point(c.X - r, c.Y))
            .QuadTo(new Point(c.X - r * 0.18f, c.Y - r * 0.18f), new Point(c.X, c.Y - r))
            .Close()
            .ToPath();
        dc.FillPath(path, color);
    }
}
