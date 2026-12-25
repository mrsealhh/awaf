using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Awaf.App;
using Awaf.Core;
using AwAUI;
using AwAUI.Headless;
using AwAUI.Imaging;
using AwAUI.Platform;
using AwAUI.Render;
using AwAUI.Text;
using AwAUI.Themes.Fluent;
using AwAUI.UI;

namespace Awaf.Preview;

/// <summary>Deterministic headless renderer for Awaf screens, overlays and README screenshots.</summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;

        string output = Option("--out") ?? @"artifacts\awaf.png";
        bool outputExplicit = Option("--out") is not null;
        string scene = (Option("--scene") ?? "files").ToLowerInvariant();
        string requestedScene = scene;
        string theme = (Option("--theme") ?? "dark").ToLowerInvariant();
        string accent = ThemeRuntime.NormalizeAccent(Option("--accent") ?? "aurora");
        int width = Dimension("--width", 1440);
        int height = Dimension("--height", 900);
        int largeCount = Integer("--large-count", 10000, 2, 200000);
        string? metricsPath = Option("--metrics");
        bool metricsMode = metricsPath is not null;
        string? query = Option("--query");
        string repoRoot = FindRepoRoot();
        string folder = Option("--folder") is { } custom ? Path.GetFullPath(Path.Combine(repoRoot, custom)) : Path.Combine(repoRoot, "demo", "Studio");
        string? selectName = Option("--select");
        using var tempScope = new TempDirectoryScope();
        if (scene is "perf-large" or "large")
        {
            scene = "perf-large";
            tempScope.Create("awaf-preview-perf-");
            folder = Path.Combine(tempScope.DirectoryPath!, "files");
            CreateLargeFolder(folder, largeCount);
        }

        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        AgentIntegrationService? previewAgentIntegration = scene == "settings-agent"
            ? new AgentIntegrationService(@"C:\Users\Awaf", @"C:\Program Files\Awaf\Awaf.exe",
                Path.Combine(Path.GetTempPath(), "awaf-preview-agent-backups"))
            : null;
        var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false,
            agentIntegration: previewAgentIntegration);
        store.IsLight.Value = theme == "light";
        store.Accent.Value = accent;

        var application = new AwafDesktopApplication(store);
        var platform = new HeadlessPlatform { DefaultScale = 1.0 };
        var window = (HeadlessWindow)platform.CreateWindow(new WindowOptions
        {
            Title = "Awaf — Orbit through your files",
            Size = new Size(width, height),
        });
        using var renderer = new SoftwareRenderBackend();
        var clock = new ManualUIClock();
        int errorCount = 0;
        int warningCount = 0;
        UIHost? hostRef = null;
        var metrics = new PreviewMetrics
        {
            Scene = requestedScene,
            Width = width,
            Height = height,
            LargeCount = largeCount,
        };
        var totalSw = Stopwatch.StartNew();
        int measuredFrames = 0;

        double RunFrameMeasured()
        {
            clock.Advance(platform.FrameInterval);
            var frameSw = Stopwatch.StartNew();
            platform.RunFrame();
            frameSw.Stop();
            measuredFrames++;
            return frameSw.Elapsed.TotalMilliseconds;
        }

        var lifetime = new SingleViewApplicationLifetime(window, platform, renderer, CreateTextEngine())
        {
            HostConfiguring = host =>
            {
                host.Root.Clock = clock;
                host.Root.Diagnostic += d =>
                {
                    Console.Error.WriteLine(d.ToString());
                    if (d.Severity == DiagnosticSeverity.Error) errorCount++;
                    else if (d.Severity == DiagnosticSeverity.Warning) warningCount++;
                };
                host.UseFluentTheme();
                hostRef = host;
                store.RegisterHost(host.Root);
            },
        };

        var attachSw = Stopwatch.StartNew();
        using var session = lifetime.Attach(application, args);
        double? firstRenderAtMs = null;
        int attachFrames = 0;
        while (attachFrames < 6 && (attachFrames < 2 || window.Framebuffer is null ||
            (metricsMode && attachFrames < 4 && hostRef?.Root.NeedsFrame == true)))
        {
            _ = RunFrameMeasured();
            attachFrames++;
            if (firstRenderAtMs is null && window.Framebuffer is not null)
                firstRenderAtMs = attachSw.Elapsed.TotalMilliseconds;
        }
        attachSw.Stop();
        double attachFirstFrameMs = attachSw.Elapsed.TotalMilliseconds;
        metrics.FirstRenderMs = RoundMs(firstRenderAtMs ?? attachFirstFrameMs);
        metrics.AttachFrameMs = RoundMs(attachFirstFrameMs);
        metrics.AttachFrames = attachFrames;
        if (scene == "home")
        {
            metrics.FirstFrameMs = metrics.AttachFrameMs;
            metrics.NodeCount = CountNodes();
        }

        if (scene is not ("home" or "home-solid"))
        {
            if (!Directory.Exists(folder))
            {
                Console.Error.WriteLine($"Demo folder not found: {folder}. Run `python tools/make_demo.py` first.");
                return 2;
            }
            string? selectPath = string.IsNullOrEmpty(selectName) ? null : Path.Combine(folder, selectName);
            double navigationMs = 0;
            double navigationFirstFrameMs = 0;
            double navigationFrameMs = 0;
            var navSw = Stopwatch.StartNew();
            _ = store.NavigateAsync(folder, addToHistory: true, forceReload: true, selectPath: selectPath);
            bool metricsListingOnly = metricsMode && scene is "files" or "perf-large";
            Func<bool> listingReady = () =>
            {
                var listing = store.Listing.Peek();
                return !listing.Loading && listing.LoadedAt != DateTime.MinValue && !string.Equals(listing.Path, Locations.Home, StringComparison.OrdinalIgnoreCase);
            };
            if (metricsListingOnly)
            {
                if (!WaitUntilResponsive(platform, clock, listingReady, 15000))
                    throw new InvalidOperationException($"Listing did not load within 15s: {folder}");
            }
            else WaitUntil(platform, clock, listingReady, 6000);
            navigationMs = navSw.Elapsed.TotalMilliseconds;
            if (metricsListingOnly)
            {
                navigationFrameMs = RunFrameMeasured();
                navigationFirstFrameMs = navSw.Elapsed.TotalMilliseconds;
                metrics.NavigationMs = RoundMs(navigationMs);
                metrics.NavigationFrameMs = RoundMs(navigationFrameMs);
                metrics.NavigationFirstFrameMs = RoundMs(navigationFirstFrameMs);
                metrics.FirstFrameMs = metrics.NavigationFirstFrameMs;
                metrics.NodeCount = CountNodes();
                if (scene == "perf-large") MeasureLargeScroll();
            }
            else
            {
                WaitPreview(platform, clock, store, 6000);
                if (!metricsMode && string.IsNullOrEmpty(selectName))
                {
                    var cover = store.CurrentRows.FirstOrDefault(e => e.Name == "Cover art.png");
                    if (cover is not null)
                    {
                        store.SelectSingle(cover.Path, 0);
                        WaitPreview(platform, clock, store, 6000);
                    }
                }
            }
        }

        string? previewLedger = null;
        byte[]? previewLedgerBackup = null;
        switch (scene)
        {
            case "home":
                break;
            case "perf-large":
                break;
            case "home-solid":
                store.SetSolidMode(true);
                break;
            case "icons":
                store.SetViewMode(ViewMode.Icons);
                break;
            case "list":
                store.SetViewMode(ViewMode.List);
                break;
            case "photos":
                store.SetViewMode(ViewMode.Photos);
                break;
            case "columns":
            {
                store.SetViewMode(ViewMode.Columns);
                var rows = store.CurrentRows;
                var folderEntry = rows.FirstOrDefault(e => e.IsDirectory && string.Equals(e.Name, "Photos", StringComparison.OrdinalIgnoreCase))
                    ?? rows.FirstOrDefault(e => e.IsDirectory);
                if (folderEntry is not null)
                {
                    int index = 0;
                    for (int i = 0; i < rows.Count; i++) if (rows[i].Path == folderEntry.Path) { index = i; break; }
                    store.SelectSingle(folderEntry.Path, index);
                    WaitUntil(platform, clock, () =>
                    {
                        var state = store.Columns.Peek();
                        return state.Panes.Count > 0 &&
                            string.Equals(state.Panes[0].Path, folderEntry.Path, StringComparison.OrdinalIgnoreCase) &&
                            !state.Panes[0].Loading;
                    }, 6000);
                }
                break;
            }
            case "search":
            {
                string q = query ?? "art";
                store.SetFilter(q);
                store.CommitSearch();
                WaitUntil(platform, clock, () => store.Search.Peek() is { Running: false, Outcome: not null }, 9000);
                Pump(platform, clock, 2);
                var rows = store.CurrentRows;
                if (rows.Count > 0)
                {
                    store.SelectSingle(rows[0].Path, 0);
                    WaitPreview(platform, clock, store, 6000);
                }
                break;
            }
            case "archive":
            {
                string zip = Path.Combine(folder, "Website backup.zip");
                if (File.Exists(zip))
                {
                    store.SelectPath(zip);
                    WaitPreview(platform, clock, store, 6000);
                }
                break;
            }
            case "quicklook":
            {
                if (!string.IsNullOrEmpty(selectName))
                {
                    string target = Path.IsPathRooted(selectName) ? selectName : Path.Combine(folder, selectName);
                    store.SelectPath(target);
                    WaitPreview(platform, clock, store, 6000);
                }
                store.OpenQuickLook();
                WaitUntil(platform, clock, () => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data is not null, 6000);
                break;
            }
            case "markdown":
            {
                string md = Path.Combine(folder, "README.md");
                if (File.Exists(md))
                {
                    store.SelectPath(md);
                    WaitPreview(platform, clock, store, 6000);
                }
                break;
            }
            case "media":
            {
                string media = Path.Combine(folder, "Product teaser.mp4");
                if (File.Exists(media))
                {
                    store.SelectPath(media);
                    WaitPreview(platform, clock, store, 6000);
                }
                break;
            }
            case "tabs":
            {
                store.OpenTabMenu(0, 186, 470);
                break;
            }
            case "code":
            {
                string src = Path.Combine(folder, "Program.cs");
                if (File.Exists(src))
                {
                    store.SelectPath(src);
                    WaitPreview(platform, clock, store, 6000);
                }
                break;
            }
            case "settings":
                store.OpenSettings();
                break;
            case "settings-agent":
                store.OpenSettings();
                Pump(platform, clock, 4);
                ScrollSettingsTo("settings-agent-section", 16);
                break;
            case "agent-activity":
            {
                string ledgerDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Awaf", "agent");
                Directory.CreateDirectory(ledgerDir);
                previewLedger = Path.Combine(ledgerDir, "ledger.jsonl");
                if (File.Exists(previewLedger)) previewLedgerBackup = File.ReadAllBytes(previewLedger);
                File.WriteAllBytes(previewLedger, []);
                DateTime now = DateTime.UtcNow;
                void AddRecord(string client, string tool, string category, string operation, string? query, string? path,
                    int count, long bytes, double durationMs, bool success, bool blocked, bool dryRun, int minutesAgo)
                {
                    AgentLedger.Append(previewLedger, new AgentAuditRecord
                    {
                        TimestampUtc = now.AddMinutes(-minutesAgo),
                        SessionId = "preview-session-" + client.Replace(" ", "-"),
                        Client = client,
                        ClientVersion = "1.0.0",
                        ParentProcess = client,
                        ProcessId = 1000 + Math.Abs(client.GetHashCode() % 500),
                        Tool = tool,
                        Category = category,
                        Operation = operation,
                        Query = query,
                        Paths = path is null ? [] : [path],
                        Count = count,
                        Bytes = bytes,
                        DurationMs = durationMs,
                        Success = success,
                        Blocked = blocked,
                        DryRun = dryRun,
                        Error = success ? null : "路径不在允许写入的根目录内",
                    });
                }
                AddRecord("Claude Code", "awaf_search_content", "search", "search", "needle ext:cs", @"D:\Work", 12, 0, 24.6, true, false, false, 8);
                AddRecord("Claude Code", "awaf_read_text", "read", "read", null, @"D:\Work\src\Program.cs", 1, 2048, 3.2, true, false, false, 7);
                AddRecord("Claude Code", "awaf_write_text", "write", "write", null, @"D:\Work\src\Program.cs", 1, 4096, 12.8, true, false, false, 6);
                AddRecord("Claude Code", "awaf_delete", "write", "delete", null, @"D:\Work\tmp\old.log", 1, 0, 2.1, false, true, false, 5);
                AddRecord("Codex CLI", "awaf_global_search", "search", "search", "report ext:pdf", @"C:\", 5, 0, 48.3, true, false, false, 22);
                AddRecord("Codex CLI", "awaf_copy", "write", "copy", null, @"D:\Work\docs\report.pdf", 3, 12582912, 132.4, true, false, true, 20);
                AddRecord("Cursor", "awaf_search_files", "search", "search", "theme", @"D:\Work", 7, 0, 15.9, true, false, false, 55);
                AddRecord("Gemini CLI", "awaf_list_directory", "list", "list", null, @"D:\Work", 24, 0, 6.4, true, false, false, 90);
                store.AgentLedgerPathOverride = previewLedger;
                store.OpenAgentActivity();
                WaitUntil(platform, clock, () => !store.AgentActivityLoading.Peek() && store.AgentActivitySnapshot is not null, 6000);
                Pump(platform, clock, 3);
                break;
            }
            case "content":
                store.SetQuickSearchRoots(folder);
                store.OpenQuickSearch();
                store.SetQuickSearchMode(QuickSearchMode.Content);
                store.SetQuickSearchQuery("文件夹");
                _ = store.RunQuickSearchNowAsync();
                WaitUntil(platform, clock, () => !store.QuickSearchLoading.Peek() &&
                    store.QuickSearchContentResults.Peek().Count > 0, 12000);
                break;
            case "archivebrowse":
            {
                string archive = Path.Combine(folder, "Website backup.zip");
                _ = store.OpenArchiveAsync(archive);
                WaitUntil(platform, clock, () => store.IsArchiveView &&
                    store.ArchiveListing.Peek() is { Loading: false, Succeeded: true }, 12000);
                break;
            }
            case "backdrop":
                store.SetBackdropImage(Path.Combine(folder, "Alpine lake.png"));
                store.SetBackdropOpacity(0.35);
                break;
            case "minimal":
                store.SetThemePreset("minimal");
                store.OpenSettings();
                break;
            case "quicksearch":
                store.SetQuickSearchRoots(folder);
                store.OpenQuickSearch();
                store.SetQuickSearchQuery("notes");
                _ = store.RunQuickSearchNowAsync();
                WaitUntil(platform, clock, () => !store.QuickSearchLoading.Peek() &&
                    store.QuickSearchResults.Peek().Count > 0, 12000);
                break;
            case "library":
            {
                var docs = store.GetLibrary("documents");
                if (docs is not null)
                {
                    foreach (string existing in docs.Directories.ToArray())
                        store.RemoveLibraryDirectory("documents", existing);
                    store.AddLibraryDirectory("documents", folder);
                    store.Notice.Value = null;
                }
                _ = store.OpenLibrary("documents");
                WaitUntil(platform, clock, () => store.ActiveLibraryId == "documents" &&
                    store.LibraryListing.Peek() is { Loading: false, Entries.Count: > 0 }, 12000);
                store.Notice.Value = null;
                break;
            }
            case "theme":
                store.SetThemePreset("midnight");
                store.SetAccentCustom("#ff9b6e");
                store.SetGlassOpacity(0.75);
                store.SetDensity("compact");
                store.OpenSettings();
                break;
            case "history":
            {
                var now = DateTime.Now;
                store.PushUndo(new UndoEntry("新建文件夹 “Notes”", () => Task.CompletedTask)
                {
                    Kind = OperationKind.NewFolder, Detail = "Studio/Notes", Timestamp = now.AddMinutes(-18), Redo = () => Task.CompletedTask,
                });
                store.PushUndo(new UndoEntry("重命名 “Cover art.png”", () => Task.CompletedTask)
                {
                    Kind = OperationKind.Rename, Detail = "Cover art.png → Hero cover.png", Timestamp = now.AddMinutes(-11), Redo = () => Task.CompletedTask,
                });
                store.PushUndo(new UndoEntry("压缩 “Website backup.zip”", () => Task.CompletedTask)
                {
                    Kind = OperationKind.Compress, Detail = "Studio/Website backup.zip", Timestamp = now.AddMinutes(-5), Redo = () => Task.CompletedTask,
                });
                store.PushUndo(new UndoEntry("解压 “Website backup.zip”", () => Task.CompletedTask)
                {
                    Kind = OperationKind.Extract, Detail = "Website backup.zip → Website backup", Timestamp = now.AddMinutes(-1), Redo = () => Task.CompletedTask,
                });
                _ = store.UndoAsync();
                WaitUntil(platform, clock, () => store.CanRedo, 4000);
                store.Notice.Value = null;
                Pump(platform, clock, 2);
                store.OpenHistory();
                break;
            }
            case "command":
                store.OpenCommandPalette();
                if (!string.IsNullOrEmpty(query)) store.SetCommandQuery(query);
                break;
            case "context":
            {
                var rows = store.CurrentRows;
                if (rows.Count > 0)
                {
                    var target = rows.FirstOrDefault(e => e.Name.Contains("Cover", StringComparison.OrdinalIgnoreCase)) ?? rows[Math.Min(rows.Count - 1, 4)];
                    int index = 0;
                    for (int i = 0; i < rows.Count; i++) if (rows[i].Path == target.Path) { index = i; break; }
                    store.SelectSingle(target.Path, index);
                    WaitPreview(platform, clock, store, 6000);
                    store.OpenRowContextMenu(target, 520, 240);
                }
                break;
            }
            case "prompt":
                store.PromptNewFolder();
                break;
            case "batch":
                store.SelectAll();
                store.PromptRename();
                break;
            case "properties":
            {
                var rows = store.CurrentRows;
                var target = rows.FirstOrDefault(e => e.Name == "Cover art.png") ?? rows.FirstOrDefault(e => !e.IsDirectory);
                if (target is not null)
                {
                    store.ShowProperties(target);
                    WaitUntil(platform, clock, () => store.HashState.Peek() is { Computing: false }, 6000);
                }
                break;
            }
            case "update":
            {
                UpdateService.TryParseVersion("v0.9.1", out var latestVersion);
                var release = new Awaf.Core.ReleaseInfo(
                    "v0.9.1", latestVersion, "Awaf v0.9.1 · Flux+",
                    "## Added\n- Drag files onto folders and drag tabs to reorder; PDF/Office previews, nested archives and 7z/RAR browsing.\n- Shell icons, Recycle Bin virtual folder, system tray, single-instance activation and remappable shortcuts.\n\n## Improved\n- Window placement persistence, recent cleanup and accessibility metadata with focus-visible styling.\n\n## Verification\n- Automated tests, headless visual scenes and SHA-256 checksums published on GitHub Releases.",
                    "https://github.com/mrsealhh/awaf/releases/tag/v0.9.1", "2026-12-22T12:00:00Z",
                    [new Awaf.Core.UpdateAsset("Awaf.exe", 19_300_000, "https://github.com/mrsealhh/awaf/releases/download/v0.9.1/Awaf.exe", new string('A', 64)),
                     new Awaf.Core.UpdateAsset("SHA256SUMS.txt", 2_300, "https://github.com/mrsealhh/awaf/releases/download/v0.9.1/SHA256SUMS.txt", null)]);
                store.PreviewUpdateDialog(release);
                break;
            }
            case "about":
                store.OpenAboutDialog();
                break;
            case "shortcuts":
                store.OpenShortcutsDialog();
                break;
            case "toast":
                store.Notify("已复制 1 项，按 Ctrl+V 粘贴到目标文件夹", NoticeKind.Info);
                break;
            default:
                store.Notify("未知场景：" + scene + "，已回退到文件列表。", NoticeKind.Warning);
                break;
        }

        bool writeScreenshot = !metricsMode || outputExplicit;
        if (metricsMode && metrics.NodeCount == 0)
        {
            _ = RunFrameMeasured();
            _ = RunFrameMeasured();
            metrics.NodeCount = CountNodes();
            if (metrics.FirstFrameMs <= 0) metrics.FirstFrameMs = metrics.AttachFrameMs;
        }
        if (metricsMode)
        {
            metrics.ElapsedMs = RoundMs(totalSw.Elapsed.TotalMilliseconds);
            metrics.FrameCount = (int)Math.Min(int.MaxValue, hostRef?.Root.FrameNumber ?? measuredFrames);
            metrics.MeasuredFrames = measuredFrames;
            metrics.Warnings = warningCount;
            metrics.Errors = errorCount;
            metrics.MeasurementScope = "Headless AwAUI SoftwareRenderBackend + ManualUIClock (1440x900 default). " +
                "firstFrameMs is wall-clock from before host attach through the initial stable frame for home, or from NavigateAsync through listing-loaded + one rendered frame for files/perf-large; " +
                "excludes process startup and PNG encoding. Large-scene scroll samples are single RunFrame calls after store.ScrollFileTo (reactive rebuild + software render). " +
                "The perf-large temp folder is generated before navigation and excluded from firstFrameMs.";
        }

        // Let decoders, thumbnails and reactive rebuilds settle, then capture the real framebuffer.
        if (writeScreenshot) Pump(platform, clock, 18, 35);

        var framebuffer = window.Framebuffer ?? throw new InvalidOperationException("No frame was rendered.");
        if (writeScreenshot)
        {
            string fullOutput = Path.GetFullPath(output);
            string? dir = Path.GetDirectoryName(fullOutput);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            PngCodec.Save(framebuffer, fullOutput);
            Console.WriteLine($"Wrote {fullOutput} ({framebuffer.Width}x{framebuffer.Height}, scene={scene}, theme={theme}, accent={accent}, warnings={warningCount}, errors={errorCount})");
        }
        if (metricsMode)
        {
            metrics.Warnings = warningCount;
            metrics.Errors = errorCount;
            metrics.FrameCount = (int)Math.Min(int.MaxValue, hostRef?.Root.FrameNumber ?? measuredFrames);
            string fullMetrics = Path.GetFullPath(metricsPath!);
            string? metricsDir = Path.GetDirectoryName(fullMetrics);
            if (!string.IsNullOrEmpty(metricsDir)) Directory.CreateDirectory(metricsDir);
            string json = JsonSerializer.Serialize(metrics, MetricsJson) + "\n";
            File.WriteAllText(fullMetrics, json.Replace("\r\n", "\n"), new UTF8Encoding(false));
            Console.WriteLine($"Wrote metrics {fullMetrics} (scene={scene}, firstFrame={metrics.FirstFrameMs.ToString("0.###", CultureInfo.InvariantCulture)}ms, nodes={metrics.NodeCount}, warnings={warningCount}, errors={errorCount})");
        }
        if (previewLedger is not null)
        {
            try
            {
                if (previewLedgerBackup is not null) File.WriteAllBytes(previewLedger, previewLedgerBackup);
                else File.Delete(previewLedger);
            }
            catch { }
        }
        return errorCount == 0 && warningCount == 0 ? 0 : 1;

        IEnumerable<Element> Elements()
        {
            if (hostRef is null) yield break;
            var stack = new Stack<Element>();
            stack.Push(hostRef.Root.RootElement);
            while (stack.Count > 0)
            {
                Element element = stack.Pop();
                yield return element;
                for (int i = element.Children.Count - 1; i >= 0; i--) stack.Push(element.Children[i]);
            }
        }

        void ScrollSettingsTo(string targetId, double topPadding)
        {
            Element? target = Elements().FirstOrDefault(e => e.Id == targetId);
            Element? scroll = Elements().FirstOrDefault(e => e.Classes.Contains("settings-scroll"));
            var controller = scroll?.ScrollController ?? scroll?.GetScrollContainer();
            if (target is null || scroll is null || controller is null) return;
            double desired = target.BoundingRect.Y + controller.OffsetY - scroll.BoundingRect.Y - topPadding;
            desired = Math.Clamp(desired, 0, Math.Max(0, controller.MaxOffset.Y));
            _ = controller.ScrollTo(controller.OffsetX, desired, AwAUI.UI.ScrollAnimation.Instant);
            Pump(platform, clock, 3);
        }

        int CountNodes()
        {
            int count = 0;
            foreach (Element _ in Elements()) count++;
            return count;
        }

        void MeasureLargeScroll()
        {
            var state = store.FileWindow.Peek();
            metrics.TotalRows = store.CurrentRows.Count;
            metrics.VisibleRows = state.Count;
            metrics.WindowStart = state.Start;
            metrics.WindowColumns = state.Columns;
            metrics.Virtualized = state.Virtualized;
            metrics.RowStride = RoundMs(state.RowStride);
            metrics.ViewportHeight = RoundMs(state.ViewportHeight);
            metrics.NodeCount = CountNodes();

            double viewport = store.FileScrollViewportHeight > 0.5 ? store.FileScrollViewportHeight : state.ViewportHeight;
            double stride = state.RowStride > 0.5 ? state.RowStride : 38;
            double maxOffset = Math.Max(0, store.FileScrollController.MaxOffset.Y);
            if (maxOffset <= 0.5 && metrics.TotalRows > 0)
                maxOffset = Math.Max(0, metrics.TotalRows * stride - viewport);
            const int steps = 24;
            var samples = new List<double>(steps);
            int previousStart = store.FileWindow.Peek().Start;
            int windowChanges = 0;
            int maxNodes = metrics.NodeCount;
            int minStart = previousStart;
            int maxStart = previousStart;
            for (int i = 1; i <= steps; i++)
            {
                double target = maxOffset * i / steps;
                store.ScrollFileTo(target);
                samples.Add(RunFrameMeasured());
                var current = store.FileWindow.Peek();
                if (current.Start != previousStart) windowChanges++;
                previousStart = current.Start;
                minStart = Math.Min(minStart, current.Start);
                maxStart = Math.Max(maxStart, current.Start);
                int nodes = CountNodes();
                if (nodes > maxNodes) maxNodes = nodes;
            }
            metrics.ScrollSteps = steps;
            metrics.ScrollWindowChanges = windowChanges;
            metrics.ScrollP50Ms = RoundMs(Percentile(samples, 50));
            metrics.ScrollP95Ms = RoundMs(Percentile(samples, 95));
            metrics.ScrollMaxNodes = maxNodes;
            metrics.ScrollMinWindowStart = minStart;
            metrics.ScrollMaxWindowStart = maxStart;
        }

        string? Option(string flag)
        {
            int i = Array.IndexOf(args, flag);
            return i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[i + 1] : null;
        }
        int Dimension(string flag, int fallback) =>
            Option(flag) is { } text && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int v) && v is >= 1 and <= 4096 ? v : fallback;
        int Integer(string flag, int fallback, int min, int max) =>
            Option(flag) is { } text && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int v) && v >= min && v <= max ? v : fallback;
    }

    static readonly JsonSerializerOptions MetricsJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    static bool WaitUntilResponsive(HeadlessPlatform platform, ManualUIClock clock, Func<bool> condition, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        long nextFrameAt = 0;
        while (!condition())
        {
            if (sw.ElapsedMilliseconds >= timeoutMs) return false;
            if (sw.ElapsedMilliseconds >= nextFrameAt)
            {
                clock.Advance(platform.FrameInterval);
                platform.RunFrame();
                nextFrameAt = sw.ElapsedMilliseconds + 16;
            }
            Thread.Sleep(1);
        }
        return true;
    }

    static void CreateLargeFolder(string root, int count)
    {
        Directory.CreateDirectory(root);
        string seedRoot = Path.Combine(Path.GetDirectoryName(root)!, "seeds");
        Directory.CreateDirectory(seedRoot);
        string[] extensions = [".txt", ".md", ".cs", ".json", ".log", ".png", ".csv", ".pdf", ".docx", ".dat"];
        string? seedPath = null;
        int seedIndex = -1;
        int linksOnSeed = 0;
        bool useHardLinks = OperatingSystem.IsWindows();
        for (int i = 0; i < count; i++)
        {
            string name = "item-" + i.ToString("00000", CultureInfo.InvariantCulture) + extensions[i % extensions.Length];
            string path = Path.Combine(root, name);
            bool created = false;
            if (useHardLinks)
            {
                if (seedPath is null || linksOnSeed >= 1000)
                {
                    seedIndex++;
                    seedPath = Path.Combine(seedRoot, $"seed-{seedIndex:000}.bin");
                    File.WriteAllBytes(seedPath, []);
                    linksOnSeed = 0;
                }
                created = CreateHardLinkW(path, seedPath, IntPtr.Zero);
                if (created) linksOnSeed++;
                else useHardLinks = false;
            }
            if (!created) File.WriteAllBytes(path, []);
        }
    }

    static double Percentile(List<double> samples, double percentile)
    {
        if (samples.Count == 0) return 0;
        var sorted = new List<double>(samples);
        sorted.Sort();
        int index = (int)Math.Ceiling(percentile / 100.0 * sorted.Count) - 1;
        index = Math.Clamp(index, 0, sorted.Count - 1);
        return sorted[index];
    }

    static double RoundMs(double value) => Math.Round(value, 3, MidpointRounding.AwayFromZero);

    sealed class TempDirectoryScope : IDisposable
    {
        public string? DirectoryPath { get; private set; }

        public void Create(string prefix)
        {
            DirectoryPath = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(DirectoryPath);
        }

        public void Dispose()
        {
            string? dir = DirectoryPath;
            if (dir is null) return;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(100 * (attempt + 1));
                }
                catch
                {
                    return;
                }
            }
        }
    }

    sealed class PreviewMetrics
    {
        public string Scene { get; set; } = "";
        public int Width { get; set; }
        public int Height { get; set; }
        public int LargeCount { get; set; }
        public string MeasurementScope { get; set; } = "";
        public double ElapsedMs { get; set; }
        public double FirstRenderMs { get; set; }
        public double AttachFrameMs { get; set; }
        public int AttachFrames { get; set; }
        public double FirstFrameMs { get; set; }
        public double NavigationMs { get; set; }
        public double NavigationFrameMs { get; set; }
        public double NavigationFirstFrameMs { get; set; }
        public int FrameCount { get; set; }
        public int MeasuredFrames { get; set; }
        public int NodeCount { get; set; }
        public int Warnings { get; set; }
        public int Errors { get; set; }
        public int TotalRows { get; set; }
        public int VisibleRows { get; set; }
        public int WindowStart { get; set; }
        public int WindowColumns { get; set; }
        public bool Virtualized { get; set; }
        public double RowStride { get; set; }
        public double ViewportHeight { get; set; }
        public int ScrollSteps { get; set; }
        public int ScrollWindowChanges { get; set; }
        public double ScrollP50Ms { get; set; }
        public double ScrollP95Ms { get; set; }
        public int ScrollMaxNodes { get; set; }
        public int ScrollMinWindowStart { get; set; }
        public int ScrollMaxWindowStart { get; set; }
    }

    static void Pump(HeadlessPlatform platform, ManualUIClock clock, int frames, int delayMs = 0)
    {
        for (int i = 0; i < frames; i++)
        {
            clock.Advance(platform.FrameInterval);
            platform.RunFrame();
            if (delayMs > 0) Thread.Sleep(delayMs);
        }
    }

    static bool WaitUntil(HeadlessPlatform platform, ManualUIClock clock, Func<bool> condition, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs)
        {
            Pump(platform, clock, 1);
            Thread.Sleep(18);
        }
        return condition();
    }

    static void WaitPreview(HeadlessPlatform platform, ManualUIClock clock, AwafStore store, int timeoutMs)
    {
        Thread.Sleep(20);
        WaitUntil(platform, clock, () => !store.Preview.Peek().Loading, timeoutMs);
    }

    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Awaf.slnx")) && Directory.Exists(Path.Combine(dir.FullName, "demo", "Studio")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return Directory.GetCurrentDirectory();
    }

    static TextEngine CreateTextEngine()
    {
        var fonts = new FontCollection { SystemFonts = SystemFonts.Default };
        string fontsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");
        foreach (string file in new[] { "msyh.ttc", "segoeui.ttf", "seguisb.ttf", "consola.ttf" })
        {
            string fontFile = Path.Combine(fontsDir, file);
            if (!File.Exists(fontFile)) continue;
            try { fonts.RegisterFile(fontFile); } catch { }
        }
        foreach (string generic in new[] { "sans-serif", "system-ui", "ui-sans-serif", "serif" })
            fonts.SetGenericFamily(generic, "Microsoft YaHei UI");
        foreach (string generic in new[] { "monospace", "ui-monospace" })
            fonts.SetGenericFamily(generic, "Consolas");
        return new DefaultTextEngine(fonts);
    }
}
