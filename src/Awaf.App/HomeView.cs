using System.Globalization;
using System.Numerics;
using Awaf.Core;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Home dashboard: orbit hero, quick access tiles, recents, storage overview.</summary>
public sealed class HomeView : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        _ = store.SidebarVersion.Value;
        _ = store.ActiveTab.Value;
        _ = store.TabsVersion.Value;
        _ = store.IsLight.Value;
        _ = store.Accent.Value;

        var quick = ShellPlaces.GetQuickPlaces();
        var drives = ShellPlaces.GetDrives();
        var recent = store.RecentLocations.Where(Directory.Exists).Take(5).ToArray();
        var recentFiles = store.RecentFiles.Where(File.Exists).Take(5).ToArray();
        string home = PathUtil.HomeDirectory;
        string downloads = DownloadsPath();

        var root = new Div { Class = (ClassValue)"home" };

        // Hero
        var heroChildren = new NodeList
        {
            new OrbitArt(),
            new Div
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
                            new Text("AWAF ORBIT · v0.3.0") { Class = (ClassValue)"hero-eyebrow-text" },
                        ],
                    },
                    new Text("让文件，沿着轨道运转。") { Class = (ClassValue)"hero-title" },
                    new Text("一个用 C# 与 AwAUI 打造的原生文件工作台。快速浏览、即时预览、专注整理，不打扰你的思路。") { Class = (ClassValue)"hero-sub" },
                    new Div
                    {
                        Class = (ClassValue)"hero-actions",
                        Children =
                        [
                            Ui.IconTextButton("hero-open-home", UiIcons.FolderOpen, "打开个人文件夹", __ => _ = store.NavigateAsync(home), "btn primary hero-btn", tooltip: home, iconSize: "16px"),
                            Ui.IconTextButton("hero-open-downloads", UiIcons.Download, "浏览下载", __ => _ = store.NavigateAsync(downloads), "btn hero-btn", tooltip: downloads, iconSize: "16px"),
                            new Div { Class = (ClassValue)"hero-kbd-hint", Children = [new Text("Ctrl K"), new Text("命令面板")] },
                        ],
                    },
                ],
            },
        };
        root.Children.Add(new Div { Class = (ClassValue)"home-hero", Children = heroChildren });

        // Stats
        var stats = new Div { Class = (ClassValue)"home-stats" };
        stats.Children.Add(StatCard(UiIcons.StarFilled, "teal", quick.Count.ToString(CultureInfo.InvariantCulture), "快速访问位置", "桌面、下载、文档与媒体库"));
        stats.Children.Add(StatCard(UiIcons.PinFilled, "violet", store.PinnedFavorites.Count.ToString(CultureInfo.InvariantCulture), "已固定文件夹", store.PinnedFavorites.Count == 0 ? "右键文件夹或按 Ctrl+D 固定" : PathUtil.GetDisplayName(store.PinnedFavorites[0])));
        stats.Children.Add(StatCard(UiIcons.HardDrive, "azure", drives.Count.ToString(CultureInfo.InvariantCulture), "就绪驱动器", drives.Count > 0 ? drives[0].DisplayName : "未检测到驱动器"));
        stats.Children.Add(StatCard(UiIcons.Clock, "amber", (recent.Length + recentFiles.Length).ToString(CultureInfo.InvariantCulture), "最近记录", "只保存在本机设置中"));
        root.Children.Add(stats);

        // Two-column area
        var columns = new Div { Class = (ClassValue)"home-columns" };
        var left = new Div { Class = (ClassValue)"home-col" };
        var right = new Div { Class = (ClassValue)"home-col" };

        // Quick access card
        var quickGrid = new Div { Class = (ClassValue)"home-quick-grid" };
        foreach (var place in quick)
        {
            var card = new AwAUI.UI.Button
            {
                Id = "home-place-" + place.Id,
                Class = (ClassValue)"quick-card",
                OnClick = __ => _ = store.NavigateAsync(place.Path),
                Children =
                [
                    new Div { Class = (ClassValue)("quick-card-icon tone-" + place.AccentKey), Children = [Ui.Glyph(UiIcons.ForKey(place.IconKey), "19px")] },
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
            card.Attributes["title"] = place.Path;
            quickGrid.Children.Add(card);
        }
        left.Children.Add(Card("快速访问", "Quick access", null, quickGrid));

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
                            new Text("还没有最近记录") { Class = (ClassValue)"home-empty-title" },
                            new Text("打开任意文件夹或文件后，它们会出现在这里，方便下次继续。") { Class = (ClassValue)"home-empty-sub" },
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
                    Class = (ClassValue)"recent-row",
                    OnClick = __ => _ = store.NavigateAsync(captured),
                    Children =
                    [
                        new Div { Class = (ClassValue)"recent-icon tone-teal", Children = [Ui.Glyph(UiIcons.ForKey(ShellPlaces.IconKeyForPath(captured)), "16px")] },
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
                        new Div { Class = (ClassValue)("recent-icon tone-" + FileVisuals.Tone(kind)), Children = [Ui.Glyph(UiIcons.ForKind(kind), "16px")] },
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
        left.Children.Add(Card("最近访问", "Pick up where you left off", null, new Div { Children = recentChildren }));

        // Storage card
        var driveChildren = new NodeList();
        if (drives.Count == 0)
        {
            driveChildren.Add(new Text("未检测到就绪的驱动器。") { Class = (ClassValue)"home-empty-sub" });
        }
        foreach (var drive in drives)
        {
            int pct = (int)Math.Round(drive.UsedFraction * 100);
            var driveCard = new Div
            {
                Class = (ClassValue)"home-drive",
                OnClick = __ => _ = store.NavigateAsync(drive.RootPath),
                Children =
                [
                    new Div
                    {
                        Class = (ClassValue)"home-drive-top",
                        Children =
                        [
                            new Div { Class = (ClassValue)"home-drive-icon", Children = [Ui.Glyph(UiIcons.HardDrive, "17px")] },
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
            driveCard.Attributes["title"] = drive.RootPath;
            driveChildren.Add(driveCard);
        }
        right.Children.Add(Card("驱动器", "Storage at a glance", Ui.IconButton("home-refresh", UiIcons.Refresh, "刷新主页", _ => { store.SidebarVersion.Value++; store.TabsVersion.Value++; }, "icon-btn card-action"), new Div { Children = driveChildren }));

        // Tips card
        right.Children.Add(Card("快捷开始", "Keyboard first", null, new Div
        {
            Class = (ClassValue)"home-tips",
            Children = new NodeList
            {
                TipRow("Ctrl K", "打开命令面板，跳转到任意位置或执行命令"),
                TipRow("Ctrl F", "搜索当前文件夹；按 Enter 递归查找子文件夹"),
                TipRow("Space", "Quick Look 快速预览图片、文本与元数据"),
                TipRow("F1", "查看完整快捷键列表"),
            },
        }));

        columns.Children.Add(left);
        columns.Children.Add(right);
        root.Children.Add(columns);

        // GitHub / releases / feedback guidance strip (every button opens the verified HTTPS page)
        var communityActions = new Div
        {
            Class = (ClassValue)"home-github-actions",
            Children =
            [
                Ui.IconTextButton("home-github-pages", UiIcons.Globe, "项目主页", _ => store.OpenGitHubPage(), "btn sm", iconSize: "13px"),
                Ui.IconTextButton("home-github-releases", UiIcons.Download, "Releases", _ => store.OpenGitHubReleases(), "btn sm", iconSize: "13px"),
                Ui.IconTextButton("home-github-repo", UiIcons.Github, "GitHub 仓库", _ => store.OpenGitHubRepository(), "btn sm", iconSize: "13px"),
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
                        new Text("开源协作 · GitHub 发布与引导") { Class = (ClassValue)"home-github-title" },
                        new Text($"当前 v{AwafStore.CurrentVersionText} · 仅从 GitHub Releases 检查更新，下载经 SHA-256 校验；项目主页、校验清单与问题反馈都在 GitHub。") { Class = (ClassValue)"home-github-sub" },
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
                    Class = (ClassValue)"home-pin-chip",
                    OnClick = __ => _ = store.NavigateAsync(captured),
                    Children =
                    [
                        Ui.Glyph(UiIcons.StarFilled, "13px", "home-pin-icon"),
                        new Text(PathUtil.GetDisplayName(captured)) { Class = (ClassValue)"home-pin-name" },
                    ],
                };
                chip.Attributes["title"] = captured;
                pinnedRow.Children.Add(chip);
            }
            root.Children.Add(Card("已固定的文件夹", "Pinned favorites", null, pinnedRow));
        }

        return new Div { Class = (ClassValue)"home-scroll", Children = [root] };
    }

    static string DownloadsPath() => ShellPlaces.DownloadsPath;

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

/// <summary>Hand-drawn orbit illustration rendered with AwAUI's DrawingSurface (no bitmap assets).</summary>
public sealed class OrbitArt : Component
{
    protected override Node Build()
    {
        return new DrawingSurface
        {
            Class = (ClassValue)"orbit-canvas",
            Width = 360,
            Height = 200,
            Draw = ctx => Paint(ctx.DrawingContext, ctx.ContentBox),
        };
    }

    static void Paint(DrawingContext dc, Rect box)
    {
        float w = box.Width, h = box.Height;
        if (w < 10 || h < 10) return;
        var c = new Point(w * 0.63f, h * 0.5f);

        // Halo
        var halo = new RadialGradientBrush(c, Math.Min(w, h) * 0.62f,
        [
            new GradientStop(0f, Color.Parse("#665FF2E0")),
            new GradientStop(0.42f, Color.Parse("#225FF2E0")),
            new GradientStop(0.72f, Color.Parse("#0F6CB6FF")),
            new GradientStop(1f, Color.Parse("#005FF2E0")),
        ]);
        dc.FillCircle(c, Math.Min(w, h) * 0.62f, new Paint(halo));

        // Orbits
        DrawOrbit(dc, c, 156, 52, -24, "#8A5FF2E0", 1.5f);
        DrawOrbit(dc, c, 142, 44, 32, "#7779B8FF", 1.2f);
        DrawOrbit(dc, c, 118, 34, 82, "#55FFFFFF", 1f);

        // Planet dots riding the orbits
        DrawDot(dc, c, 160, 54, -24, 16, 5.2f, "#B8FFF7", "#55E8DD");
        DrawDot(dc, c, 146, 46, 32, 205, 4.0f, "#C9E2FF", "#6CB6FF");
        DrawDot(dc, c, 122, 36, 82, 128, 2.8f, "#FFFFFF", "#B69CFF");

        // Folder tile with glass shine
        float fw = 118, fh = 86;
        float fx = c.X - fw / 2f, fy = c.Y - fh / 2f + 2;
        var backTab = new RoundRect(new Rect(fx + 8, fy - 8, fw * 0.45f, 24), 10);
        dc.FillRoundRect(backTab, Color.Parse("#B822D7CF"));
        var body = new RoundRect(new Rect(fx, fy, fw, fh), 22);
        var bodyPaint = new LinearGradientBrush(new Point(fx, fy), new Point(fx + fw, fy + fh),
        [
            new GradientStop(0f, Color.Parse("#F02BC8C6")),
            new GradientStop(0.5f, Color.Parse("#E8158FA1")),
            new GradientStop(1f, Color.Parse("#D80B5C75")),
        ]);
        dc.DrawBoxShadow(body, new BoxShadow(0, 16, 34, 0, Color.Parse("#77000000")));
        dc.FillRoundRect(body, new Paint(bodyPaint));
        dc.StrokeRoundRect(body, Color.Parse("#66FFFFFF"), new Stroke(1.2f));

        // Glass highlight arc (simple diagonal shine band)
        dc.Save();
        dc.ClipRect(new Rect(fx + 2, fy + 2, fw - 4, fh - 4), false);
        var shine = new LinearGradientBrush(new Point(fx, fy), new Point(fx + fw * 0.9f, fy + fh),
        [
            new GradientStop(0f, Color.Parse("#40FFFFFF")),
            new GradientStop(0.45f, Color.Parse("#10FFFFFF")),
            new GradientStop(1f, Color.Parse("#00FFFFFF")),
        ]);
        dc.FillRoundRect(new RoundRect(new Rect(fx - 10, fy - 26, fw * 1.15f, 48), 20), new Paint(shine));
        dc.Restore();

        // Orbit arrow / "A" chevron
        var arrow = new PathBuilder()
            .MoveTo(new Point(c.X - 23, c.Y + 20))
            .LineTo(new Point(c.X, c.Y - 20))
            .LineTo(new Point(c.X + 23, c.Y + 20))
            .ToPath();
        dc.StrokePath(arrow, Color.Parse("#F4FFFFFF"), new Stroke(6.5f));

        // Swoosh crossing in front
        dc.Save();
        dc.Transform(Matrix3x2.CreateRotation(-24f * MathF.PI / 180f, new Vector2(c.X, c.Y)));
        var swoosh = VectorPath.FromEllipse(new Rect(c.X - 150, c.Y - 36, 300, 72));
        dc.StrokePath(swoosh, Color.Parse("#CC7CFFEF"), new Stroke(2.2f));
        dc.Restore();
        dc.FillCircle(new Point(c.X + 136, c.Y - 48), 4.2f, Color.Parse("#F4FFFFFF"));

        // Sparkle
        DrawSparkle(dc, new Point(c.X + 70, c.Y - 66), 7, Color.Parse("#CCFFFFFF"));
        DrawSparkle(dc, new Point(c.X - 84, c.Y + 52), 4.5f, Color.Parse("#99A9FFF6"));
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
