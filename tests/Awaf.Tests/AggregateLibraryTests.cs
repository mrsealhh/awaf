using System.Diagnostics;
using Awaf.App;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class AggregateLibraryTests
{
    static AwafStore NewStore(bool persist = false, string? settingsPath = null, bool restoreSession = false, bool autoLoad = false, string? indexDirectory = null)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: persist, settingsPath: settingsPath, restoreSession: restoreSession, autoLoad: autoLoad, indexDirectory: indexDirectory);
    }

    static string SettingsPath(TempWorkspace ws) => ws.PathOf("profile/settings.json");

    /// <summary>Removes the real known-folder defaults so tests never scan the user's actual Documents/Downloads.</summary>
    static void ClearSources(AwafStore store, string id)
    {
        while (store.GetLibrary(id) is { } lib && lib.Directories.Count > 0)
            Assert.True(store.RemoveLibraryDirectoryAt(id, 0));
    }

    static void SetSources(AwafStore store, string id, params string[] directories)
    {
        ClearSources(store, id);
        foreach (string dir in directories)
            Assert.True(store.AddLibraryDirectory(id, dir, out string error), error);
    }

    static void ScrollTo(HeadlessApp app, string id)
    {
        var target = app.RequireById(id);
        var scroll = app.Descendants().FirstOrDefault(e => e.Classes.Contains("settings-scroll"));
        var controller = scroll?.ScrollController ?? scroll?.GetScrollContainer();
        if (scroll is null || controller is null) return;
        double desired = target.BoundingRect.Y + controller.OffsetY - scroll.BoundingRect.Y - 180;
        desired = Math.Clamp(desired, 0, Math.Max(0, controller.MaxOffset.Y));
        _ = controller.ScrollTo(controller.OffsetX, desired, AwAUI.UI.ScrollAnimation.Instant);
        app.Pump(3);
    }

    static void ClickSetting(HeadlessApp app, string id)
    {
        ScrollTo(app, id);
        app.Click(app.RequireById(id));
        app.Pump(3);
    }

    static async Task WaitLibraryAsync(AwafStore store, string id, Func<bool>? extra = null)
    {
        await TempWorkspace.WaitAsync(() =>
        {
            var listing = store.LibraryListing.Peek();
            return store.ActiveLibraryId == id && listing is { Loading: false } &&
                   listing.CollectionId == id && listing.LoadedAt != DateTime.MinValue && (extra?.Invoke() ?? true);
        });
    }

    static async Task OpenTempLibraryAsync(AwafStore store, string id, params string[] sources)
    {
        SetSources(store, id, sources);
        Assert.True(await store.OpenLibrary(id));
        await WaitLibraryAsync(store, id);
    }

    static bool TryCreateJunction(string link, string target)
    {
        try
        {
            var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var process = Process.Start(psi);
            if (process is null) return false;
            process.WaitForExit(5000);
            return process.ExitCode == 0 && Directory.Exists(link);
        }
        catch
        {
            return false;
        }
    }

    // ---- Settings model ---------------------------------------------------------------------------------

    [Fact]
    public void Settings_Libraries_Defaults_FiveEnabledCategoriesWithKnownFolders()
    {
        var settings = new AwafSettings();
        settings.Normalize();
        Assert.Equal(["downloads", "documents", "pictures", "music", "videos"], settings.Libraries.Select(l => l.Id));
        Assert.Equal(["下载", "文档", "图片", "音乐", "视频"], settings.Libraries.Select(l => l.Name));
        Assert.All(settings.Libraries, lib => Assert.True(lib.Enabled));
        Assert.All(settings.Libraries, lib => Assert.True(lib.Directories.Count <= 1));
        Assert.All(settings.Libraries, lib => Assert.All(lib.Directories, dir => Assert.True(Path.IsPathFullyQualified(dir))));
        Assert.All(LibraryCatalog.Ids, id => Assert.True(LibraryCatalog.IsKnown(id)));
        Assert.False(LibraryCatalog.IsKnown("desktop"));
        Assert.Equal("聚合 · 文档", PathUtil.GetDisplayName(Locations.LibraryLocation("documents")));
    }

    [Fact]
    public void Settings_Libraries_LegacyJsonWithoutLibraries_GetsDefaults()
    {
        using var ws = new TempWorkspace("lib-legacy");
        string path = ws.Write("settings.json", """
            {
              "IsLight": true,
              "ShowHidden": true,
              "DefaultView": "icons"
            }
            """);
        var loaded = SettingsStore.Load(path);
        Assert.True(loaded.IsLight);
        Assert.True(loaded.ShowHidden);
        Assert.Equal(5, loaded.Libraries.Count);
        Assert.All(loaded.Libraries, lib => Assert.True(lib.Enabled));
        Assert.Equal(["downloads", "documents", "pictures", "music", "videos"], loaded.Libraries.Select(l => l.Id));
    }

    [Fact]
    public void Settings_Libraries_CorruptJson_StillGetsDefaults()
    {
        using var ws = new TempWorkspace("lib-bad-json");
        string path = ws.Write("settings.json", "{ broken");
        var loaded = SettingsStore.Load(path);
        Assert.Equal(5, loaded.Libraries.Count);
        Assert.All(loaded.Libraries, lib => Assert.True(lib.Enabled));
    }

    [Fact]
    public void Settings_Libraries_Normalize_DedupesDropsInvalidAndPreservesCustomOrder()
    {
        using var ws = new TempWorkspace("lib-normalize");
        string a = ws.Dir("DocsA");
        string b = ws.Dir("DocsB");
        var settings = new AwafSettings
        {
            Libraries =
            [
                new LibraryCollection
                {
                    Id = "MUSIC",
                    Name = "  我的音乐  ",
                    Enabled = false,
                    Directories = [a, a + "\\", a.ToUpperInvariant(), b, "", "   ", "bad\0path", "C:\\bad\0x"],
                },
                new LibraryCollection { Id = "unknown", Name = "未知", Directories = [a] },
                new LibraryCollection { Id = "music", Name = "重复音乐", Enabled = true, Directories = [b] },
                new LibraryCollection { Id = "documents", Directories = [a, b] },
            ],
        };
        settings.Normalize();
        Assert.Equal(5, settings.Libraries.Count);
        Assert.Equal("music", settings.Libraries[0].Id);
        Assert.Equal("我的音乐", settings.Libraries[0].Name);
        Assert.False(settings.Libraries[0].Enabled);
        Assert.Equal([a, b], settings.Libraries[0].Directories);
        Assert.Equal("documents", settings.Libraries[1].Id);
        Assert.Equal("文档", settings.Libraries[1].Name);
        Assert.Equal([a, b], settings.Libraries[1].Directories);
        Assert.Equal(["downloads", "pictures", "videos"], settings.Libraries.Skip(2).Select(l => l.Id));
        Assert.All(settings.Libraries.Skip(2), lib => Assert.True(lib.Enabled));
        Assert.DoesNotContain(settings.Libraries, lib => lib.Id == "unknown");
    }

    [Fact]
    public void Settings_Libraries_Normalize_CapsSourcesAt16()
    {
        using var ws = new TempWorkspace("lib-cap");
        var dirs = Enumerable.Range(0, 20).Select(i => ws.Dir("d" + i)).ToList();
        var settings = new AwafSettings
        {
            Libraries = [new LibraryCollection { Id = "downloads", Directories = dirs }],
        };
        settings.Normalize();
        var downloads = settings.Libraries.Single(l => l.Id == "downloads");
        Assert.Equal(LibraryCatalog.MaxSourcesPerLibrary, downloads.Directories.Count);
        Assert.Equal(dirs.Take(16), downloads.Directories);
        Assert.Equal(5, settings.Libraries.Count);
    }

    [Fact]
    public void Settings_Libraries_Normalize_NullAndEmptyInputs_RestoreAllDefaults()
    {
        var normalized = LibraryCatalog.NormalizeCollections(null);
        Assert.Equal(5, normalized.Count);
        Assert.All(normalized, lib => Assert.True(lib.Enabled));
        Assert.Empty(LibraryCatalog.NormalizeDirectories(null));
        Assert.Empty(LibraryCatalog.NormalizeDirectories(["", " ", "bad\0path"]));
        Assert.Equal(5, LibraryCatalog.NormalizeCollections([]).Count);
    }

    [Fact]
    public void Settings_Libraries_Clone_IsDeepForCategoriesAndDirectories()
    {
        using var ws = new TempWorkspace("lib-clone");
        string dir = ws.Dir("One");
        string dir2 = ws.Dir("Two");
        var settings = new AwafSettings
        {
            Libraries = [new LibraryCollection { Id = "documents", Name = "文档", Enabled = true, Directories = [dir] }],
        };
        settings.Normalize();
        var clone = settings.Clone();
        clone.Libraries[0].Enabled = false;
        clone.Libraries[0].Name = "Changed";
        clone.Libraries[0].Directories.Add(dir2);
        clone.Libraries.Clear();
        Assert.Equal(5, settings.Libraries.Count);
        var original = settings.Libraries.Single(l => l.Id == "documents");
        Assert.True(original.Enabled);
        Assert.Equal("文档", original.Name);
        Assert.Equal([dir], original.Directories);
    }

    [Fact]
    public void Settings_Libraries_SaveLoad_RoundTripsEnabledCustomNameOrderAndSources()
    {
        using var ws = new TempWorkspace("lib-save");
        string a = ws.Dir("A");
        string b = ws.Dir("B");
        string path = SettingsPath(ws);
        var settings = new AwafSettings
        {
            Libraries =
            [
                new LibraryCollection { Id = "videos", Name = " 视频合集 ", Enabled = false, Directories = [a, b] },
                new LibraryCollection { Id = "downloads", Enabled = true, Directories = [] },
            ],
        };
        Assert.True(SettingsStore.Save(settings, path));
        var loaded = SettingsStore.Load(path);
        Assert.Equal(5, loaded.Libraries.Count);
        Assert.Equal("videos", loaded.Libraries[0].Id);
        Assert.Equal("视频合集", loaded.Libraries[0].Name);
        Assert.False(loaded.Libraries[0].Enabled);
        Assert.Equal([a, b], loaded.Libraries[0].Directories);
        Assert.Equal("downloads", loaded.Libraries[1].Id);
        Assert.Empty(loaded.Libraries[1].Directories);
        Assert.Equal(["documents", "pictures", "music"], loaded.Libraries.Skip(2).Select(l => l.Id));
    }

    [Fact]
    public void Locations_LibraryVirtualPath_ParsesDisplaysAndHasNoParent()
    {
        Assert.Equal("awaf://library/downloads", Locations.LibraryLocation(" Downloads "));
        Assert.True(Locations.TryGetLibraryId("AWAF://LIBRARY/DOCUMENTS", out string id));
        Assert.Equal("documents", id);
        Assert.True(Locations.IsLibrary("awaf://library/music"));
        Assert.False(Locations.IsLibrary(Locations.Home));
        Assert.False(Locations.TryGetLibraryId("awaf://library/unknown", out _));
        Assert.False(Locations.TryGetLibraryId("awaf://library/downloads/extra", out _));
        Assert.Equal("聚合 · 图片", PathUtil.GetDisplayName("awaf://library/pictures"));
        Assert.Equal("", PathUtil.GetParent("awaf://library/videos"));
        Assert.Equal("video", ShellPlaces.IconKeyForPath("awaf://library/videos"));
        var crumbs = PathUtil.SplitSegments("awaf://library/documents");
        Assert.Equal(["聚合", "文档"], crumbs.Select(c => c.Label));
        Assert.Equal("awaf://library/documents", crumbs[1].Path);
    }

    [Fact]
    public void LibraryCatalog_MatchesCategory_KindRules()
    {
        Assert.All(Enum.GetValues<FileKind>().Where(k => k != FileKind.Folder), kind => Assert.True(LibraryCatalog.MatchesCategory("downloads", kind)));
        Assert.False(LibraryCatalog.MatchesCategory("downloads", FileKind.Folder));

        FileKind[] docKinds = [FileKind.Document, FileKind.Markdown, FileKind.Text, FileKind.Pdf, FileKind.Spreadsheet, FileKind.Presentation, FileKind.Ebook, FileKind.Config, FileKind.Code];
        foreach (var kind in docKinds)
        {
            Assert.True(LibraryCatalog.MatchesCategory("documents", kind), kind.ToString());
            Assert.False(LibraryCatalog.MatchesCategory("pictures", kind), kind.ToString());
            Assert.False(LibraryCatalog.MatchesCategory("music", kind), kind.ToString());
            Assert.False(LibraryCatalog.MatchesCategory("videos", kind), kind.ToString());
        }
        foreach (var kind in new[] { FileKind.Image, FileKind.Vector, FileKind.Audio, FileKind.Video, FileKind.Archive, FileKind.Executable, FileKind.Shortcut, FileKind.Font, FileKind.Database, FileKind.Design, FileKind.Other, FileKind.Folder })
            Assert.False(LibraryCatalog.MatchesCategory("documents", kind), kind.ToString());

        Assert.True(LibraryCatalog.MatchesCategory("pictures", FileKind.Image));
        Assert.False(LibraryCatalog.MatchesCategory("pictures", FileKind.Vector));
        Assert.False(LibraryCatalog.MatchesCategory("pictures", FileKind.Design));
        Assert.True(LibraryCatalog.MatchesCategory("music", FileKind.Audio));
        Assert.False(LibraryCatalog.MatchesCategory("music", FileKind.Video));
        Assert.True(LibraryCatalog.MatchesCategory("videos", FileKind.Video));
        Assert.False(LibraryCatalog.MatchesCategory("videos", FileKind.Audio));
        Assert.False(LibraryCatalog.MatchesCategory("unknown", FileKind.Text));
    }

    [Fact]
    public void LibraryCatalog_RelativeFolder_ResolvesLongestSourceAndNestedFolder()
    {
        using var ws = new TempWorkspace("lib-relative");
        string root = ws.Dir("Downloads");
        string nested = ws.Dir("Downloads/Reports");
        string deeper = ws.Dir("Downloads/Reports/2026");
        Assert.Equal("Downloads", LibraryCatalog.RelativeFolder(Path.Combine(root, "a.pdf"), [root]));
        Assert.Equal("Downloads / Reports", LibraryCatalog.RelativeFolder(Path.Combine(nested, "q1.pdf"), [root]));
        Assert.Equal("Reports / 2026", LibraryCatalog.RelativeFolder(Path.Combine(deeper, "q1.pdf"), [root, nested]));
        Assert.Equal("", LibraryCatalog.RelativeFolder(Path.Combine(root, "a.pdf"), []));
        Assert.Equal("", LibraryCatalog.RelativeFolder("C:\\Other\\a.pdf", [root]));
    }

    // ---- Aggregator -------------------------------------------------------------------------------------

    [Fact]
    public void Aggregator_RecursiveMultiSource_DedupesOverlapAndFiltersKind()
    {
        using var ws = new TempWorkspace("lib-agg");
        string a = ws.Dir("A");
        string b = ws.Dir("B");
        ws.Write("A/top.md", "top");
        ws.Write("A/sub/deep.txt", "deep");
        ws.Write("A/sub/photo.png", "not an image");
        ws.Write("A/sub/archive.zip", "zip");
        ws.Write("B/report.pdf", "pdf");
        ws.Write("B/sub/notes.md", "notes");
        // B/sub is also A/sub (same folder passed by two sources) -> deduped by full path.
        string same = ws.Dir("A/sub");
        var result = LibraryAggregator.Aggregate("documents", [a, same, b]);
        Assert.Equal("documents", result.CollectionId);
        Assert.Equal(["deep.txt", "notes.md", "report.pdf", "top.md"], result.Entries.Select(e => e.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
        Assert.Equal(4, result.Entries.Count);
        Assert.DoesNotContain(result.Entries, e => e.Name is "photo.png" or "archive.zip" or "sub");
        Assert.All(result.Entries, e => Assert.False(e.IsDirectory));
        Assert.Equal(3, result.Sources.Count);
        Assert.Contains(result.Sources, s => s.Path == same && s.MatchedFiles == 0);
        Assert.Equal(4, result.Sources.Sum(s => s.MatchedFiles));
        Assert.True(result.Sources.All(s => s.Exists && s.Error is null));
        Assert.False(result.Truncated);
        Assert.Empty(result.Errors);
        Assert.True(result.IgnoredFiles >= 2);
    }

    [Fact]
    public void Aggregator_CategoryFilters_SelectExpectedKinds()
    {
        using var ws = new TempWorkspace("lib-kinds");
        string root = ws.Dir("Mixed");
        ws.Write("Mixed/a.txt", "t");
        ws.Write("Mixed/b.md", "m");
        ws.Write("Mixed/c.pdf", "p");
        ws.Write("Mixed/d.docx", "d");
        ws.Write("Mixed/e.csv", "s");
        ws.Write("Mixed/f.json", "c");
        ws.Write("Mixed/g.cs", "code");
        ws.Write("Mixed/h.epub", "book");
        ws.Write("Mixed/i.png", "img");
        ws.Write("Mixed/j.svg", "svg");
        ws.Write("Mixed/k.mp3", "audio");
        ws.Write("Mixed/l.mp4", "video");
        ws.Write("Mixed/m.zip", "archive");
        ws.Write("Mixed/n.exe", "exe");
        ws.Write("Mixed/o.unknown", "other");

        static string[] Names(LibraryAggregateResult result) => result.Entries.Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        Assert.Equal(["a.txt", "b.md", "c.pdf", "d.docx", "e.csv", "f.json", "g.cs", "h.epub"], Names(LibraryAggregator.Aggregate("documents", [root])));
        Assert.Equal(["i.png"], Names(LibraryAggregator.Aggregate("pictures", [root])));
        Assert.Equal(["k.mp3"], Names(LibraryAggregator.Aggregate("music", [root])));
        Assert.Equal(["l.mp4"], Names(LibraryAggregator.Aggregate("videos", [root])));
        Assert.Equal(15, LibraryAggregator.Aggregate("downloads", [root]).Count);
    }

    [Fact]
    public void Aggregator_HiddenFilesAndFolders_HonourIncludeHidden()
    {
        using var ws = new TempWorkspace("lib-hidden");
        string root = ws.Dir("Hidden");
        string visible = ws.Write("Hidden/visible.txt", "v");
        string hiddenFile = ws.Write("Hidden/secret.txt", "s");
        File.SetAttributes(hiddenFile, File.GetAttributes(hiddenFile) | FileAttributes.Hidden);
        string hiddenDir = ws.Dir("Hidden/private");
        ws.Write("Hidden/private/inside.txt", "i");
        File.SetAttributes(hiddenDir, File.GetAttributes(hiddenDir) | FileAttributes.Hidden);

        var without = LibraryAggregator.Aggregate("documents", [root]);
        Assert.Equal(["visible.txt"], without.Entries.Select(e => e.Name));
        Assert.True(without.HiddenSkipped >= 2);
        Assert.Equal(2, without.Sources[0].HiddenSkipped);

        var with = LibraryAggregator.Aggregate("documents", [root], includeHidden: true);
        Assert.Equal(["inside.txt", "secret.txt", "visible.txt"], with.Entries.Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Equal(0, with.HiddenSkipped);
    }

    [Fact]
    public void Aggregator_MissingAndFileSources_ReportPerSourceErrors()
    {
        using var ws = new TempWorkspace("lib-errors");
        string good = ws.Dir("Good");
        ws.Write("Good/ok.md", "ok");
        string missing = ws.PathOf("Missing");
        string fileSource = ws.Write("not-a-folder.txt", "x");
        var result = LibraryAggregator.Aggregate("documents", [missing, fileSource, good, "", " "]);

        Assert.Equal(3, result.Sources.Count);
        Assert.False(result.Sources[0].Exists);
        Assert.Equal("文件夹不存在", result.Sources[0].Error);
        Assert.False(result.Sources[1].Exists);
        Assert.Equal("来源不是文件夹", result.Sources[1].Error);
        Assert.True(result.Sources[2].Exists);
        Assert.Null(result.Sources[2].Error);
        Assert.Equal(2, result.Errors.Count);
        Assert.Contains(result.Errors, e => e.Contains("文件夹不存在"));
        Assert.Contains(result.Errors, e => e.Contains("来源不是文件夹"));
        Assert.Equal(["ok.md"], result.Entries.Select(e => e.Name));
    }

    [Fact]
    public void Aggregator_SkipsReparsePoints_AndNeverLoops()
    {
        using var ws = new TempWorkspace("lib-links");
        string root = ws.Dir("Root");
        ws.Dir("Root/sub");
        ws.Write("Root/sub/inside.md", "inside");
        string outside = ws.Dir("Outside");
        ws.Write("Outside/secret.md", "secret");
        string loop = root + "\\loop";
        string linked = root + "\\linked";
        bool madeLoop = TryCreateJunction(loop, root);
        bool madeLinked = TryCreateJunction(linked, outside);
        if (!madeLoop && !madeLinked) return; // environment cannot create junctions

        var result = LibraryAggregator.Aggregate("documents", [root]);
        Assert.Equal(["inside.md"], result.Entries.Select(e => e.Name));
        Assert.True(result.LinksSkipped >= 1);
        Assert.False(result.Truncated);
    }

    [Fact]
    public void Aggregator_MaxFilesCap_RecordsTruncatedPerSource()
    {
        using var ws = new TempWorkspace("lib-max");
        string a = ws.Dir("A");
        string b = ws.Dir("B");
        for (int i = 0; i < 4; i++) ws.Write($"A/a{i}.txt", "a");
        for (int i = 0; i < 4; i++) ws.Write($"B/b{i}.txt", "b");
        var result = LibraryAggregator.Aggregate("documents", [a, b], maxFiles: 5);
        Assert.Equal(5, result.Count);
        Assert.True(result.Truncated);
        Assert.Contains(result.Sources, s => s.Truncated);
        Assert.Equal(5, result.Sources.Sum(s => s.MatchedFiles));
        // Unlimited default returns all 8.
        Assert.Equal(8, LibraryAggregator.Aggregate("documents", [a, b]).Count);
    }

    [Fact]
    public void Aggregator_MaxDepthCap_LimitsRecursionButNotOtherSources()
    {
        using var ws = new TempWorkspace("lib-depth");
        string a = ws.Dir("A");
        ws.Write("A/d0.txt", "0");
        ws.Dir("A/l1/l2/l3/l4");
        ws.Write("A/l1/d1.txt", "1");
        ws.Write("A/l1/l2/d2.txt", "2");
        ws.Write("A/l1/l2/l3/d3.txt", "3");
        ws.Write("A/l1/l2/l3/l4/d4.txt", "4");
        string b = ws.Dir("B");
        ws.Write("B/other.txt", "b");

        var shallow = LibraryAggregator.Aggregate("documents", [a, b], maxDepth: 1);
        Assert.Equal(["d0.txt", "d1.txt", "other.txt"], shallow.Entries.Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal));
        Assert.True(shallow.Truncated);
        Assert.True(shallow.Sources[0].Truncated);
        Assert.False(shallow.Sources[1].Truncated);

        var deep = LibraryAggregator.Aggregate("documents", [a, b], maxDepth: 16);
        Assert.Equal(6, deep.Count);
        Assert.False(deep.Truncated);
    }

    [Fact]
    public async Task Aggregator_Cancellation_ThrowsAndEmptySourcesReturnEmpty()
    {
        using var ws = new TempWorkspace("lib-cancel");
        string root = ws.Dir("Root");
        for (int i = 0; i < 20; i++) ws.Write($"Root/f{i}.txt", "x");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Run(() => LibraryAggregator.Aggregate("documents", [root], ct: cts.Token)));

        var empty = LibraryAggregator.Aggregate("documents", []);
        Assert.Empty(empty.Entries);
        Assert.Empty(empty.Sources);
        Assert.Empty(empty.Errors);
        Assert.False(empty.Truncated);
    }

    // ---- Store: settings API, persistence, navigation ------------------------------------------------

    [Fact]
    public async Task Store_LibrarySettings_MutationsPersistAndReload()
    {
        using var ws = new TempWorkspace("lib-store");
        string added = ws.Dir("ExtraDocs");
        string second = ws.Dir("MoreDocs");
        string settingsFile = ws.PathOf("profile/settings.json");

        using (var store = NewStore(persist: true, settingsPath: settingsFile))
        {
            Assert.Equal(5, store.LibraryCollections.Count);
            Assert.All(store.LibraryCollections, lib => Assert.True(lib.Enabled));

            // Removing defaults then adding valid folders persists.
            ClearSources(store, "documents");
            Assert.True(store.AddLibraryDirectory("documents", added, out string error), error);
            Assert.Equal("", error);
            // Trailing separator normalizes to the same folder and is rejected as duplicate.
            Assert.False(store.AddLibraryDirectory("documents", added + "\\", out error));
            Assert.Contains("已在来源列表", error);
            Assert.Equal(added, store.GetLibrary("documents")!.Directories.Single());

            // Duplicate path is rejected with a friendly notice.
            Assert.False(store.AddLibraryDirectory("documents", added, out error));
            Assert.Contains("已在来源列表", error);
            Assert.Equal(NoticeKind.Warning, store.Notice.Peek()!.Kind);

            // Missing folder and blank path are rejected.
            Assert.False(store.AddLibraryDirectory("documents", ws.PathOf("Nope"), out error));
            Assert.Contains("文件夹不存在", error);
            Assert.False(store.AddLibraryDirectory("documents", "   ", out error));
            Assert.False(store.AddLibraryDirectory("documents", "bad\0path", out error));
            Assert.False(store.AddLibraryDirectory("unknown", added, out error));
            Assert.Contains("未知", error);

            Assert.True(store.AddLibraryDirectory("documents", second));
            Assert.Equal([added, second], store.GetLibrary("documents")!.Directories);

            // Remove by path (case-insensitive) and by index.
            Assert.True(store.RemoveLibraryDirectory("documents", second.ToUpperInvariant()));
            Assert.Equal([added], store.GetLibrary("documents")!.Directories);
            Assert.False(store.RemoveLibraryDirectory("documents", second));

            // Toggle disabled state.
            Assert.True(store.SetLibraryEnabled("music", false));
            Assert.False(store.SetLibraryEnabled("music", false));
            Assert.False(store.GetLibrary("music")!.Enabled);

            // Reset one category restores defaults + enabled.
            Assert.True(store.ResetLibrary("music"));
            Assert.True(store.GetLibrary("music")!.Enabled);
            Assert.False(store.ResetLibrary("bogus"));

            // Persist happens on every mutation; force one final save and dispose.
            store.Persist();
        }

        // Round-trip through a fresh store.
        using (var reloaded = NewStore(persist: true, settingsPath: settingsFile))
        {
            Assert.True(reloaded.GetLibrary("music")!.Enabled);
            var docs = reloaded.GetLibrary("documents")!;
            Assert.Equal([added], docs.Directories);
            Assert.True(docs.Enabled);

            reloaded.SetLibraryEnabled("pictures", false);
            reloaded.ResetAllLibraries();
            Assert.All(reloaded.LibraryCollections, lib => Assert.True(lib.Enabled));
            Assert.NotEmpty(reloaded.GetLibrary("documents")!.Directories);
            Assert.NotEqual(added, reloaded.GetLibrary("documents")!.Directories.SingleOrDefault());
        }
    }

    [Fact]
    public void Store_AddLibraryDirectory_EnforcesSourceCap()
    {
        using var ws = new TempWorkspace("lib-store-cap");
        using var store = NewStore();
        ClearSources(store, "pictures");
        for (int i = 0; i < LibraryCatalog.MaxSourcesPerLibrary; i++)
        {
            string dir = ws.Dir("Pic" + i);
            Assert.True(store.AddLibraryDirectory("pictures", dir, out string error), error);
        }
        string extra = ws.Dir("PicExtra");
        Assert.False(store.AddLibraryDirectory("pictures", extra, out string capError));
        Assert.Contains("最多添加", capError);
        Assert.Equal(LibraryCatalog.MaxSourcesPerLibrary, store.GetLibrary("pictures")!.Directories.Count);
        Assert.NotNull(store.Notice.Peek());
    }

    [Fact]
    public async Task Store_OpenLibrary_AggregatesSortsFiltersAndShowsVirtualTitle()
    {
        using var ws = new TempWorkspace("lib-open");
        string a = ws.Dir("DocsA");
        string b = ws.Dir("DocsB");
        ws.Write("DocsA/alpha.md", "alpha");
        ws.Write("DocsA/sub/gamma.txt", new string('g', 30));
        ws.Write("DocsB/beta.pdf", "beta");
        ws.Write("DocsB/image.png", "png");
        using var store = NewStore();

        SetSources(store, "documents", a, b);
        // Columns view is unsupported in aggregated views: opening degrades safely to Details.
        store.SetViewMode(ViewMode.Columns);
        Assert.True(await store.OpenLibrary("documents"));
        await WaitLibraryAsync(store, "documents");

        Assert.Equal("documents", store.ActiveLibraryId);
        Assert.True(store.IsLibraryView);
        Assert.Equal(ViewMode.Details, store.ViewMode.Peek());
        Assert.Empty(store.Columns.Peek().Panes);
        Assert.Equal("awaf://library/documents", store.ActiveTabModel.Location);
        Assert.Equal("聚合 · 文档", store.ActiveTabModel.Title);
        Assert.Equal("document", store.ActiveTabModel.IconKey);
        Assert.Contains("文档", store.ActiveTabModel.Title);
        Assert.Equal(Locations.LibraryLocation("documents"), store.Listing.Peek().Path);
        Assert.True(store.Listing.Peek().Success);

        var listing = store.LibraryListing.Peek();
        Assert.NotNull(listing);
        Assert.False(listing!.Loading);
        Assert.True(listing.Success);
        Assert.Equal("documents", listing.CollectionId);
        Assert.Equal("文档", listing.Label);
        Assert.Equal([a, b], listing.Sources);
        Assert.Equal(2, listing.SourceCount);
        Assert.Equal(3, listing.TotalCount);
        Assert.Equal(2, listing.SourceStatuses.Count);
        Assert.Empty(listing.Errors);
        Assert.False(listing.Truncated);
        Assert.Equal(["alpha.md", "beta.pdf", "gamma.txt"], store.Listing.Peek().Entries.Select(e => e.Name));

        // All entries expose their real full path and a source/folder hint.
        Assert.All(store.Listing.Peek().Entries, e => Assert.True(Path.IsPathFullyQualified(e.Path)));
        Assert.Equal("DocsA", store.LibraryOriginHint(ws.PathOf("DocsA/alpha.md")));
        Assert.Equal("DocsA / sub", store.LibraryOriginHint(ws.PathOf("DocsA/sub/gamma.txt")));
        Assert.Equal("DocsB", store.LibraryOriginHint(ws.PathOf("DocsB/beta.pdf")));

        // Sorting works on the aggregated listing without reloading.
        store.SetSort(SortColumn.Size, false);
        Assert.Equal(["beta.pdf", "alpha.md", "gamma.txt"], store.Listing.Peek().Entries.Select(e => e.Name));
        store.SetSort(SortColumn.Size, true);
        Assert.Equal(["gamma.txt", "alpha.md", "beta.pdf"], store.Listing.Peek().Entries.Select(e => e.Name));
        store.SetSort(SortColumn.Name, false);

        // Live filter works; clearing restores all.
        store.SetFilter("gamma");
        Assert.Equal(["gamma.txt"], store.Listing.Peek().Entries.Select(e => e.Name));
        Assert.Equal(3, store.LibraryListing.Peek()!.TotalCount);
        store.SetFilter("nothing-matches");
        Assert.Empty(store.Listing.Peek().Entries);
        Assert.True(store.SelectionCount <= 1);
        store.ClearFilter();
        Assert.Equal(3, store.Listing.Peek().Entries.Count);

        // Recursive search is not available from the virtual view: friendly notice, filter preserved.
        store.SetFilter("alpha");
        store.CommitSearch();
        Assert.Null(store.Search.Peek());
        Assert.Equal("alpha", store.Filter.Peek());
        Assert.Contains("聚合视图", store.Notice.Peek()!.Text);
        store.ClearFilter();
    }

    [Fact]
    public async Task Store_OpenLibrary_UnknownOrDisabled_RefusedWithNotice()
    {
        using var store = NewStore();
        Assert.False(await store.OpenLibrary("nope"));
        Assert.Equal(NoticeKind.Warning, store.Notice.Peek()?.Kind);
        Assert.Null(store.ActiveLibraryId);

        Assert.True(store.SetLibraryEnabled("videos", false));
        store.DismissNotice();
        Assert.False(await store.OpenLibrary("videos"));
        Assert.Contains("已关闭", store.Notice.Peek()!.Text);
        Assert.Null(store.ActiveLibraryId);
        Assert.True(store.SetLibraryEnabled("videos", true));
    }

    [Fact]
    public async Task Store_LibraryNavigation_BackForwardUpAndSwitchTab()
    {
        using var ws = new TempWorkspace("lib-nav");
        string docs = ws.Dir("Docs");
        string real = ws.Dir("Real");
        ws.Write("Real/note.txt", "real");
        ws.Write("Docs/readme.md", "doc");
        ws.Write("Docs/other.txt", "other");
        using var store = NewStore();
        await store.NavigateAsync(real);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().LoadedAt != DateTime.MinValue);

        SetSources(store, "documents", docs);
        Assert.True(await store.OpenLibrary("documents"));
        await WaitLibraryAsync(store, "documents");
        Assert.Contains("聚合", store.ActiveTabModel.Title);
        Assert.Contains("awaf://library/documents", store.ActiveTabModel.PathHint);

        // Back returns to the real folder, forward returns to the aggregate.
        await store.GoBackAsync();
        await TempWorkspace.WaitAsync(() => !store.IsLibraryView && !store.Listing.Peek().Loading && store.Listing.Peek().Path == real);
        Assert.Null(store.ActiveLibraryId);
        Assert.Null(store.LibraryListing.Peek());
        Assert.Equal(real, store.Listing.Peek().Path);

        await store.GoForwardAsync();
        await WaitLibraryAsync(store, "documents");
        Assert.Equal("documents", store.ActiveLibraryId);
        Assert.True(store.CanGoUp);

        // Up from the virtual view returns Home.
        await store.NavigateUpAsync();
        await TempWorkspace.WaitAsync(() => store.IsHome);
        Assert.True(store.IsHome);
        Assert.Null(store.LibraryListing.Peek());
        Assert.True(store.Listing.Peek().LoadedAt == DateTime.MinValue);

        // Opening a library in a new tab works and tab switching restores each view.
        Assert.True(await store.OpenLibrary("documents"));
        await WaitLibraryAsync(store, "documents");
        await store.NewTabAsync(real);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().Path == real);
        Assert.Null(store.ActiveLibraryId);
        await store.SwitchTabAsync(0);
        await WaitLibraryAsync(store, "documents");
        Assert.Equal("documents", store.ActiveLibraryId);
        Assert.Equal(2, store.Tabs.Count);
    }

    [Fact]
    public async Task Store_LibrarySessionRestore_KeepsVirtualTabAndDropsDisabled()
    {
        using var ws = new TempWorkspace("lib-session");
        string docs = ws.Dir("Docs");
        ws.Write("Docs/one.md", "one");
        string settingsFile = ws.PathOf("profile/settings.json");
        using (var store = NewStore(persist: true, settingsPath: settingsFile))
        {
            SetSources(store, "documents", docs);
            Assert.True(await store.OpenLibrary("documents"));
            await WaitLibraryAsync(store, "documents");
            store.Persist();
        }

        using (var restored = NewStore(persist: true, settingsPath: settingsFile, restoreSession: true, autoLoad: true))
        {
            Assert.Single(restored.Tabs);
            Assert.Equal("awaf://library/documents", restored.ActiveTabModel.Location);
            restored.Start();
            await WaitLibraryAsync(restored, "documents", () => restored.Listing.Peek().Entries.Any(e => e.Name == "one.md"));
            Assert.True(restored.IsLibraryView);
            Assert.Equal("聚合 · 文档", restored.ActiveTabModel.Title);
            Assert.Single(restored.Listing.Peek().Entries);
        }

        // Disabled/unknown virtual tabs are not restored but valid ones still are.
        using var ws2 = new TempWorkspace("lib-session-disabled");
        string settings2 = ws2.PathOf("profile/settings.json");
        var settings = new AwafSettings
        {
            Tabs = [new SavedTab("awaf://library/documents"), new SavedTab("awaf://library/unknown"), new SavedTab("awaf://library/downloads")],
        };
        settings.Normalize();
        settings.Libraries.Single(l => l.Id == "documents").Enabled = false;
        Assert.True(SettingsStore.Save(settings, settings2));
        using var check = NewStore(persist: true, settingsPath: settings2, restoreSession: true);
        Assert.Single(check.Tabs);
        Assert.Equal("awaf://library/downloads", check.ActiveTabModel.Location);
    }

    // ---- Store: refresh, live settings updates, watcher ------------------------------------------------

    [Fact]
    public async Task Store_Library_RefreshReloadsDiskAndSettingsChangesLiveRefresh()
    {
        using var ws = new TempWorkspace("lib-refresh");
        string a = ws.Dir("A");
        string b = ws.Dir("B");
        ws.Write("A/one.txt", "1");
        ws.Write("B/two.txt", "2");
        using var store = NewStore();
        await OpenTempLibraryAsync(store, "documents", a);
        Assert.Equal(["one.txt"], store.Listing.Peek().Entries.Select(e => e.Name));

        // F5 / RefreshAsync re-scans the sources.
        ws.Write("A/added.txt", "added");
        await store.RefreshAsync();
        await WaitLibraryAsync(store, "documents", () => store.Listing.Peek().Entries.Any(e => e.Name == "added.txt"));
        Assert.Equal(2, store.Listing.Peek().Entries.Count);
        Assert.Equal("documents", store.ActiveLibraryId);

        // Adding a source from settings live-refreshes the open library and keeps the filter.
        store.SetFilter("two");
        Assert.Empty(store.Listing.Peek().Entries);
        Assert.True(store.AddLibraryDirectory("documents", b, out string error), error);
        await WaitLibraryAsync(store, "documents", () => store.Listing.Peek().AllEntries.Count == 3 && store.Listing.Peek().Entries.Count == 1);
        Assert.Equal("two", store.Filter.Peek());
        Assert.Equal(["two.txt"], store.Listing.Peek().Entries.Select(e => e.Name));

        // Removing a source refreshes live too.
        store.ClearFilter();
        int libraryVersion = store.LibraryVersion.Peek();
        Assert.True(store.RemoveLibraryDirectory("documents", a));
        await WaitLibraryAsync(store, "documents", () => store.Listing.Peek().AllEntries.Count == 1);
        Assert.Equal(["two.txt"], store.Listing.Peek().Entries.Select(e => e.Name));
        Assert.True(store.LibraryVersion.Peek() > libraryVersion);

        // Hidden toggle re-aggregates with ShowHidden.
        string hidden = ws.Write("B/hidden.txt", "h");
        File.SetAttributes(hidden, File.GetAttributes(hidden) | FileAttributes.Hidden);
        await store.RefreshAsync();
        await WaitLibraryAsync(store, "documents", () => store.Listing.Peek().Entries.Count == 1);
        store.ToggleHidden();
        await WaitLibraryAsync(store, "documents", () => store.Listing.Peek().Entries.Count == 2);
        Assert.Contains(store.Listing.Peek().Entries, e => e.Name == "hidden.txt");
    }

    [Fact]
    public async Task Store_Library_DisablingActiveCategory_ReturnsHome()
    {
        using var ws = new TempWorkspace("lib-disable");
        string a = ws.Dir("A");
        ws.Write("A/one.txt", "1");
        using var store = NewStore();
        await OpenTempLibraryAsync(store, "documents", a);
        Assert.True(store.SetLibraryEnabled("documents", false));
        await TempWorkspace.WaitAsync(() => store.IsHome);
        Assert.True(store.IsHome);
        Assert.Null(store.ActiveLibraryId);
        Assert.Null(store.LibraryListing.Peek());
        Assert.False(await store.OpenLibrary("documents"));
    }

    [Fact]
    public async Task Store_Library_Watcher_RefreshesOnExternalFileChanges()
    {
        using var ws = new TempWorkspace("lib-watch");
        string a = ws.Dir("Watch");
        ws.Write("Watch/one.txt", "1");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        SetSources(store, "documents", a);
        _ = store.OpenLibrary("documents");
        Assert.True(app.WaitUntil(() => store.LibraryListing.Peek() is { Loading: false } && store.LibraryListing.Peek()!.LoadedAt != DateTime.MinValue && store.ActiveLibraryId == "documents"));
        app.Pump(2);
        Assert.Single(store.Listing.Peek().Entries);

        ws.Write("Watch/external.txt", "from outside");
        Assert.True(app.WaitUntil(() => store.Listing.Peek().Entries.Any(e => e.Name == "external.txt"), 5000), "library watcher did not refresh");
        app.Pump(2);
        Assert.Equal(2, store.Listing.Peek().Entries.Count);
        Assert.Equal(0, app.ErrorCount);
    }

    // ---- Store: preview, selection, context actions & virtual-operation guards --------------------------

    [Fact]
    public async Task Store_Library_SelectionPreviewAndQuickLook_UseRealFilePaths()
    {
        using var ws = new TempWorkspace("lib-preview");
        string a = ws.Dir("Docs");
        ws.Write("Docs/note.txt", "hello aggregated preview");
        using var store = NewStore();
        await OpenTempLibraryAsync(store, "documents", a);
        var entry = store.Listing.Peek().Entries.Single();
        Assert.True(store.SelectPath(entry.Path));
        Assert.Equal(entry.Path, store.SelectedEntries().Single().Path);
        await TempWorkspace.WaitAsync(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data?.Path == entry.Path);
        Assert.Equal(entry.Path, store.Preview.Peek().Data!.Path);
        Assert.Contains("hello aggregated preview", store.Preview.Peek().Data!.Text);

        store.OpenQuickLook();
        Assert.True(store.QuickLookOpen.Peek());
        await TempWorkspace.WaitAsync(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data?.Path == entry.Path);
        Assert.Contains("hello aggregated preview", store.QuickLook.Peek().Data!.Text);
        store.CloseQuickLook();

        // Keyboard-style arrow selection moves across aggregated rows.
        ws.Write("Docs/zzz.txt", "z");
        await store.RefreshAsync();
        await WaitLibraryAsync(store, "documents", () => store.Listing.Peek().Entries.Count == 2);
        store.SelectPath(entry.Path);
        // Context menu targets the real entry path.
        store.OpenRowContextMenu(entry, 200, 200);
        var menu = store.ContextMenu.Peek();
        Assert.NotNull(menu);
        Assert.Equal(entry.Path, menu!.Entry!.Path);
        Assert.Equal(entry.Path, menu.Targets.Single().Path);
        store.CloseContextMenu();
    }

    [Fact]
    public async Task Store_Library_RenameAndProperties_OperateOnRealEntryPath()
    {
        using var ws = new TempWorkspace("lib-actions");
        string a = ws.Dir("Docs");
        string original = ws.Write("Docs/old.txt", "rename me");
        using var store = NewStore();
        await OpenTempLibraryAsync(store, "documents", a);
        Assert.Equal(original, store.SelectedEntries().Single().Path);

        // Properties dialog reads the real path and computes the hash of the real file.
        store.ShowSelectedProperties();
        Assert.Equal(DialogKind.Properties, store.Dialog.Peek()?.Kind);
        Assert.Equal(original, store.Dialog.Peek()?.PropertyPath);
        await TempWorkspace.WaitAsync(() => store.HashState.Peek() is { Computing: false, Value: not null });
        Assert.Equal(64, store.HashState.Peek()!.Value!.Length);
        store.CloseDialog();

        // Rename operates on the real file, then reloads the aggregated listing with the new path selected.
        store.PromptRename();
        Assert.Equal(DialogKind.Prompt, store.Dialog.Peek()?.Kind);
        await store.SubmitDialogAsync("new-name.txt");
        string renamed = ws.PathOf("Docs/new-name.txt");
        await WaitLibraryAsync(store, "documents", () => store.Listing.Peek().Entries.Any(e => e.Path == renamed));
        Assert.False(File.Exists(original));
        Assert.True(File.Exists(renamed));
        await TempWorkspace.WaitAsync(() => store.SelectedEntries().Any(e => e.Path == renamed));
        Assert.Equal("new-name.txt", store.SelectedEntries().Single().Name);
    }

    [Fact]
    public async Task Store_Library_MutatingVirtualOperations_AreBlockedWithNotice()
    {
        using var ws = new TempWorkspace("lib-readonly");
        string a = ws.Dir("Docs");
        string file = ws.Write("Docs/note.txt", "hello");
        string zip = ws.Write("Docs/pack.zip", "not really a zip");
        using var store = NewStore();
        await OpenTempLibraryAsync(store, "downloads", a);
        Assert.Equal("", store.CurrentFolder);
        Assert.False(store.CanCompressSelection());
        Assert.False(store.CanCompressSelection(store.Listing.Peek().Entries));

        // New folder / new file prompts are blocked before opening a dialog.
        store.PromptNewFolder();
        Assert.Null(store.Dialog.Peek());
        Assert.Contains("只读", store.Notice.Peek()!.Text);
        store.PromptNewFile();
        Assert.Null(store.Dialog.Peek());
        Assert.Contains("只读", store.Notice.Peek()!.Text);

        // Paste is blocked even with a clipboard payload and never writes to the virtual path.
        store.CopySelection(false);
        Assert.NotNull(store.Clipboard);
        await store.PasteAsync();
        Assert.Contains("只读", store.Notice.Peek()!.Text);
        Assert.False(Directory.Exists("awaf:"));
        Assert.Empty(Directory.GetDirectories(a));
        Assert.Empty(store.ActiveTasks);

        // Address editing is locked for the virtual location.
        store.BeginEditAddress();
        Assert.False(store.AddressEditing.Peek());
        Assert.Contains("虚拟路径", store.Notice.Peek()!.Text);

        // Pinning and terminal are virtual-safe.
        store.TogglePinCurrentFolder();
        Assert.Empty(store.PinnedFavorites);
        Assert.Contains("虚拟位置", store.Notice.Peek()!.Text);
        store.OpenInTerminal();
        Assert.Contains("终端", store.Notice.Peek()!.Text);

        // Compress / extract are refused with a notice; nothing is written next to the source file.
        store.SelectPath(file);
        var compressed = await store.CompressSelectedAsAsync(ArchiveFormat.Zip);
        Assert.False(compressed.Succeeded);
        Assert.Contains("只读", compressed.Errors[0]);
        store.SelectPath(zip);
        var extractedHere = await store.ExtractArchiveHereAsync(store.Listing.Peek().Entries.Single(e => e.Path == zip));
        Assert.False(extractedHere.Succeeded);
        Assert.Contains("只读", extractedHere.Errors[0]);
        var extractedSub = await store.ExtractArchiveToSubfolderAsync(store.Listing.Peek().Entries.Single(e => e.Path == zip));
        Assert.False(extractedSub.Succeeded);
        Assert.Equal(["note.txt", "pack.zip"], Directory.GetFiles(a).Select(f => Path.GetFileName(f) ?? "").OrderBy(n => n).ToArray());
    }

    [Fact]
    public async Task Store_Library_DeleteSelectionOnRealPath_RemovesFileAndRefreshesAggregate()
    {
        using var ws = new TempWorkspace("lib-delete");
        string a = ws.Dir("Docs");
        string first = ws.Write("Docs/first.txt", "1");
        string second = ws.Write("Docs/second.txt", "2");
        using var store = NewStore();
        await OpenTempLibraryAsync(store, "documents", a);
        store.SelectPath(first);
        Assert.Equal(first, store.SelectedEntries().Single().Path);
        store.DeleteSelection(permanent: true);
        Assert.Equal(DialogKind.Confirm, store.Dialog.Peek()?.Kind);
        await store.SubmitDialogAsync(""); // confirm dialog ignores input and runs OnConfirm
        await WaitLibraryAsync(store, "documents", () => store.Listing.Peek().Entries.Count == 1 && !File.Exists(first));
        Assert.False(File.Exists(first));
        Assert.True(File.Exists(second));
        Assert.Equal(second, store.Listing.Peek().Entries.Single().Path);
        Assert.Equal("documents", store.ActiveLibraryId);
    }

    // ---- Headless UI: sidebar, views, settings, diagnostics ---------------------------------------------

    [Fact]
    public void Ui_LibrarySidebarAndViews_RenderWithoutDiagnosticsAndDegradeViewsSafely()
    {
        using var ws = new TempWorkspace("lib-ui");
        string a = ws.Dir("DocsA");
        string b = ws.Dir("DocsB/Sub");
        ws.Write("DocsA/alpha.md", "# alpha");
        ws.Write("DocsB/Sub/beta.txt", "beta body");
        ws.Write("DocsB/Sub/pic.png", "not image");
        using var store = NewStore();
        SetSources(store, "documents", a, ws.PathOf("DocsB"));
        using var app = HeadlessApp.Start(store);
        app.Pump(3);

        // Sidebar lists enabled libraries with stable ids; disabled ones disappear.
        Assert.NotNull(app.FindById("library-nav-downloads"));
        Assert.NotNull(app.FindById("library-nav-documents"));
        Assert.NotNull(app.FindById("library-nav-pictures"));
        Assert.NotNull(app.FindById("library-nav-music"));
        Assert.NotNull(app.FindById("library-nav-videos"));
        store.SetLibraryEnabled("videos", false);
        app.Pump(3);
        Assert.Null(app.FindById("library-nav-videos"));
        store.SetLibraryEnabled("videos", true);
        app.Pump(3);
        Assert.NotNull(app.FindById("library-nav-videos"));

        // Clicking the sidebar entry opens the aggregated view.
        app.Click(app.RequireById("library-nav-documents"));
        Assert.True(app.WaitUntil(() => store.LibraryListing.Peek() is { Loading: false } && store.LibraryListing.Peek()!.LoadedAt != DateTime.MinValue && store.ActiveLibraryId == "documents"));
        app.Pump(4);
        Assert.NotNull(app.FindById("library-banner"));
        Assert.NotNull(app.FindById("library-banner-title"));
        Assert.Equal("文档", store.LibraryListing.Peek()!.Label);
        Assert.Equal("documents", store.LibraryListing.Peek()!.CollectionId);
        Assert.Equal(2, store.Listing.Peek().Entries.Count);
        Assert.NotNull(app.FindById("row-0"));
        Assert.NotNull(app.FindById("row-1"));
        Assert.NotNull(app.FindById("library-crumbs"));
        Assert.NotNull(app.FindById("library-refresh-btn"));
        Assert.NotNull(app.FindById("library-manage-btn"));
        // New folder / paste / columns view are disabled in the read-only virtual view.
        Assert.Contains("disabled", app.RequireById("tb-new-folder").Classes);
        Assert.Contains("disabled", app.RequireById("tb-paste").Classes);
        Assert.Contains("disabled", app.RequireById("view-columns").Classes);
        // 来源位置 column shows relative hints (duplicate names remain distinguishable).
        Assert.Equal("DocsA", store.LibraryOriginHint(ws.PathOf("DocsA/alpha.md")));
        Assert.Equal("DocsB / Sub", store.LibraryOriginHint(ws.PathOf("DocsB/Sub/beta.txt")));

        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        // Light theme + alternate views render cleanly.
        store.SetLight(true);
        app.Pump(4);
        foreach (var mode in new[] { ViewMode.Icons, ViewMode.List, ViewMode.Photos, ViewMode.Details })
        {
            store.SetViewMode(mode);
            app.Pump(4);
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
        }
        store.SetLight(false);
        app.Pump(3);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        // Selecting a row and pressing Space opens Quick Look with the real file.
        app.Click(app.RequireById("row-0"));
        app.Pump(3);
        app.PressKey(PhysicalKey.Space);
        Assert.True(store.QuickLookOpen.Peek());
        Assert.True(app.WaitUntil(() => !store.QuickLook.Peek().Loading && store.QuickLook.Peek().Data is not null));
        app.Pump(2);
        Assert.NotNull(app.FindById("ql-close"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        app.PressKey(PhysicalKey.Escape);
        app.Pump(2);
        Assert.False(store.QuickLookOpen.Peek());

        // Columns shortcut in aggregate degrades to Details with a notice instead of crashing.
        app.PressKey(PhysicalKey.Digit5, KeyModifiers.Control);
        app.Pump(3);
        Assert.Equal(ViewMode.Details, store.ViewMode.Peek());
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void Ui_LibraryEmptyStateAndFilterEmptyState_ShowLibrarySpecificActions()
    {
        using var ws = new TempWorkspace("lib-ui-empty");
        string empty = ws.Dir("Empty");
        using var store = NewStore();
        SetSources(store, "pictures", empty);
        using var app = HeadlessApp.Start(store);
        app.Click(app.RequireById("library-nav-pictures"));
        Assert.True(app.WaitUntil(() => store.LibraryListing.Peek() is { Loading: false } && store.LibraryListing.Peek()!.LoadedAt != DateTime.MinValue && store.ActiveLibraryId == "pictures"));
        app.Pump(4);
        // Empty library explains itself with manage-source actions, never "new folder".
        Assert.Null(app.FindById("empty-new-folder"));
        Assert.NotNull(app.FindById("library-empty-manage"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        // With a file but no filter match, filter-empty state offers clear filter (not recursive search).
        ws.Write("Empty/pic.png", "png");
        _ = store.RefreshAsync();
        Assert.True(app.WaitUntil(() => store.Listing.Peek().Entries.Count == 1 && !store.Listing.Peek().Loading));
        store.SetFilter("does-not-match");
        app.Pump(4);
        Assert.NotNull(app.FindById("filter-clear"));
        Assert.Null(app.FindById("filter-deep-search"));
        Assert.Equal(0, app.ErrorCount);
    }

    [Fact]
    public void Ui_LibraryBannerAndContextMenus_ExposeReadOnlyGuardsAndManageSources()
    {
        using var ws = new TempWorkspace("lib-ui-menu");
        string docs = ws.Dir("Docs");
        ws.Write("Docs/pack.zip", "zip");
        using var store = NewStore();
        SetSources(store, "downloads", docs);
        using var app = HeadlessApp.Start(store);
        app.Click(app.RequireById("library-nav-downloads"));
        Assert.True(app.WaitUntil(() => store.LibraryListing.Peek() is { Loading: false } && store.LibraryListing.Peek()!.LoadedAt != DateTime.MinValue && store.ActiveLibraryId == "downloads"));
        app.Pump(4);
        Assert.Single(store.Listing.Peek().Entries);
        Assert.Equal("pack.zip", store.Listing.Peek().Entries[0].Name);

        // Background context menu in a library view: mutating new folder / paste disabled, manage present.
        store.OpenBackgroundContextMenu(300, 240);
        app.Pump(3);
        Assert.NotNull(app.FindById("bg-library-manage"));
        Assert.Contains("disabled", app.RequireById("bg-new-folder").Classes);
        Assert.Contains("disabled", app.RequireById("bg-paste").Classes);
        Assert.NotNull(app.FindById("bg-select-all"));
        // Clicking manage opens Settings with the aggregated library section.
        app.Click(app.RequireById("bg-library-manage"));
        app.Pump(4);
        Assert.True(store.SettingsOpen.Peek());
        Assert.NotNull(app.FindById("settings-library-section"));
        Assert.NotNull(app.FindById("library-banner"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        store.CloseSettings();
        app.Pump(3);

        // Entry context menu keeps real-path actions and disables compress/extract in the virtual view.
        app.RightClick(app.RequireById("row-0"));
        app.Pump(3);
        Assert.NotNull(app.FindById("ctx-open"));
        Assert.NotNull(app.FindById("ctx-properties"));
        Assert.NotNull(app.FindById("ctx-explorer"));
        Assert.NotNull(app.FindById("ctx-copy-path"));
        Assert.NotNull(app.FindById("ctx-open-location"));
        Assert.NotNull(app.FindById("ctx-q-rename"));
        Assert.NotNull(app.FindById("ctx-compress-zip"));
        Assert.Contains("disabled", app.RequireById("ctx-compress-zip").Classes);
        Assert.NotNull(app.FindById("ctx-extract-here"));
        Assert.Contains("disabled", app.RequireById("ctx-extract-here").Classes);
        store.CloseContextMenu();
        app.Pump(2);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public void Ui_SettingsLibrarySection_AddRemoveToggleResetAndMissingWarning()
    {
        using var ws = new TempWorkspace("lib-ui-settings");
        string docs = ws.Dir("DocsA");
        string extra = ws.Dir("ExtraDocs");
        string missing = ws.Dir("WillVanish");
        ws.Write("DocsA/one.txt", "1");
        ws.Write("ExtraDocs/two.txt", "2");
        using var store = NewStore();
        ClearSources(store, "documents");
        Assert.True(store.AddLibraryDirectory("documents", docs, out _));
        using var app = HeadlessApp.Start(store);
        store.OpenSettings("window");
        app.Pump(4);

        Assert.NotNull(app.FindById("settings-library-section"));
        foreach (string id in LibraryCatalog.Ids)
        {
            Assert.NotNull(app.FindById("lib-card-" + id));
            Assert.NotNull(app.FindById("lib-enabled-" + id));
            Assert.NotNull(app.FindById("lib-input-" + id));
            Assert.NotNull(app.FindById("lib-add-" + id));
            Assert.NotNull(app.FindById("lib-reset-" + id));
        }
        Assert.NotNull(app.FindById("lib-reset-all"));
        Assert.NotNull(app.FindById("lib-source-row-documents-0"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        // Invalid path: rejected with warning notice and draft preserved.
        store.SetLibraryDraft("documents", ws.PathOf("DoesNotExist"));
        app.Pump(2);
        ClickSetting(app, "lib-add-documents");
        app.Pump(3);
        Assert.Contains("文件夹不存在", store.Notice.Peek()!.Text);
        Assert.Equal(ws.PathOf("DoesNotExist"), store.LibraryInput("documents"));
        Assert.Single(store.GetLibrary("documents")!.Directories);

        // Duplicate existing source: rejected.
        store.SetLibraryDraft("documents", docs);
        app.Pump(2);
        ClickSetting(app, "lib-add-documents");
        app.Pump(3);
        Assert.Contains("已在来源列表", store.Notice.Peek()!.Text);
        Assert.Single(store.GetLibrary("documents")!.Directories);

        // Blank input: rejected.
        store.SetLibraryDraft("documents", "   ");
        app.Pump(2);
        ClickSetting(app, "lib-add-documents");
        app.Pump(3);
        Assert.Single(store.GetLibrary("documents")!.Directories);

        // Valid folder: added, draft cleared, UI shows the new row.
        store.SetLibraryDraft("documents", extra);
        app.Pump(2);
        ClickSetting(app, "lib-add-documents");
        app.Pump(4);
        Assert.Equal([docs, extra], store.GetLibrary("documents")!.Directories);
        Assert.Equal("", store.LibraryInput("documents"));
        Assert.NotNull(app.FindById("lib-source-row-documents-1"));
        Assert.Contains(store.Notice.Peek()!.Kind, new[] { NoticeKind.Success, NoticeKind.Info });
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        // Missing folder warning after an existing source disappears.
        store.SetLibraryDraft("documents", missing);
        app.Pump(2);
        ClickSetting(app, "lib-add-documents");
        app.Pump(4);
        Assert.Equal(3, store.GetLibrary("documents")!.Directories.Count);
        Directory.Delete(missing);
        store.LibraryVersion.Value++; // force UI refresh to re-check existence
        app.Pump(4);
        Assert.Contains("is-missing", app.RequireById("lib-source-row-documents-2").Classes);
        Assert.Equal(0, app.ErrorCount);

        // Remove the second (valid) source via its button.
        ClickSetting(app, "lib-remove-documents-1");
        app.Pump(4);
        Assert.Equal([docs, missing], store.GetLibrary("documents")!.Directories);

        // Toggle enabled state updates both store and sidebar.
        ClickSetting(app, "lib-enabled-pictures");
        app.Pump(4);
        Assert.False(store.GetLibrary("pictures")!.Enabled);
        Assert.Null(app.FindById("library-nav-pictures"));
        ClickSetting(app, "lib-enabled-pictures");
        app.Pump(4);
        Assert.True(store.GetLibrary("pictures")!.Enabled);
        Assert.NotNull(app.FindById("library-nav-pictures"));

        // Reset one category restores defaults and enabled state.
        store.SetLibraryEnabled("music", false);
        app.Pump(3);
        ClickSetting(app, "lib-reset-music");
        app.Pump(4);
        Assert.True(store.GetLibrary("music")!.Enabled);
        Assert.Equal(LibraryCatalog.DefaultDirectoriesFor("music").ToArray(), store.GetLibrary("music")!.Directories.ToArray());

        // Reset all restores every category's defaults.
        store.SetLibraryEnabled("downloads", false);
        app.Pump(3);
        ClickSetting(app, "lib-reset-all");
        app.Pump(4);
        Assert.All(store.LibraryCollections, lib => Assert.True(lib.Enabled));
        Assert.Equal(LibraryCatalog.DefaultDirectoriesFor("documents").ToArray(), store.GetLibrary("documents")!.Directories.ToArray());
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }

    [Fact]
    public async Task Ui_SettingsLibrarySection_LiveRefreshOfOpenLibraryAndTypingInput()
    {
        using var ws = new TempWorkspace("lib-ui-live");
        string a = ws.Dir("A");
        string b = ws.Dir("B");
        ws.Write("A/one.txt", "1");
        ws.Write("B/two.txt", "2");
        using var store = NewStore();
        using var app = HeadlessApp.Start(store);
        SetSources(store, "documents", a);
        app.Pump(2);
        app.Click(app.RequireById("library-nav-documents"));
        Assert.True(app.WaitUntil(() => store.LibraryListing.Peek() is { Loading: false } && store.LibraryListing.Peek()!.LoadedAt != DateTime.MinValue && store.ActiveLibraryId == "documents"));
        app.Pump(3);
        Assert.Single(store.Listing.Peek().Entries);

        // Open settings from the library banner button.
        app.Click(app.RequireById("library-manage-btn"));
        app.Pump(3);
        Assert.True(store.SettingsOpen.Peek());

        // Type a real folder path into the documents source input, then add it via the UI button.
        ScrollTo(app, "lib-input-documents");
        var input = app.RequireById("lib-input-documents");
        app.Click(input);
        app.Pump(1);
        app.SendText(b);
        app.Pump(2);
        Assert.Equal(b, store.LibraryInput("documents"));
        ClickSetting(app, "lib-add-documents");
        app.Pump(3);
        Assert.Equal([a, b], store.GetLibrary("documents")!.Directories);
        Assert.Equal("", store.LibraryInput("documents"));
        Assert.True(app.WaitUntil(() => store.Listing.Peek().Entries.Count == 2));
        app.Pump(3);
        Assert.Equal("documents", store.ActiveLibraryId);
        Assert.NotNull(app.FindById("row-1"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
