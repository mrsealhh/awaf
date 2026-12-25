using System.Text;
using Awaf.App;
using Awaf.Core;
using AwAUI;
using AwAUI.Platform;

namespace Awaf.Tests;

public sealed class DragOutTests
{
    static AwafStore NewStore()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        return new AwafStore(persist: false, autoLoad: false);
    }

    static Point P(double x, double y) => new((float)x, (float)y);

    static FileEntry Entry(string path) =>
        new(path, Path.GetFileName(path), null, false, false, false, false, 0, DateTime.MinValue, DateTime.MinValue, FileKind.Other);

    // ---- Pure data helpers ----------------------------------------------------------------------------

    [Fact]
    public void BuildDropFilesBytes_WritesDropFilesHeaderAndWideDoubleNullTerminatedList()
    {
        string[] paths = [@"C:\测试 目录\文件 一.txt", @"C:\emoji 😀\x.txt"];

        byte[] bytes = DragOutData.BuildDropFilesBytes(paths);

        Assert.True(bytes.Length >= DragOutData.DropFilesHeaderBytes + 2);
        Assert.Equal((uint)DragOutData.DropFilesHeaderBytes, BitConverter.ToUInt32(bytes, 0)); // pFiles
        Assert.Equal(0u, BitConverter.ToUInt32(bytes, 4));  // pt.x
        Assert.Equal(0u, BitConverter.ToUInt32(bytes, 8));  // pt.y
        Assert.Equal(0, BitConverter.ToInt32(bytes, 12));   // fNC
        Assert.Equal(1, BitConverter.ToInt32(bytes, 16));   // fWide
        Assert.Equal(0, bytes.Length % 2);
        Assert.Equal(0, bytes[^1]);
        Assert.Equal(0, bytes[^2]);

        string payload = Encoding.Unicode.GetString(bytes, DragOutData.DropFilesHeaderBytes, bytes.Length - DragOutData.DropFilesHeaderBytes);
        string expected = string.Concat(paths.Select(p => p + "\0")) + "\0";
        Assert.Equal(expected, payload);
        Assert.Equal(DragOutData.DropFilesHeaderBytes + Encoding.Unicode.GetByteCount(expected), bytes.Length);

        Assert.Empty(DragOutData.BuildDropFilesBytes([]));
        Assert.Empty(DragOutData.BuildDropFilesBytes(null));
        Assert.Empty(DragOutData.BuildDropFilesBytes(["", "bad\0path"]));
    }

    [Fact]
    public void PreferredDropEffect_FollowsCopyFlagAndEncodesLittleEndianDword()
    {
        Assert.Equal(DragOutData.DropEffectCopy, DragOutData.PreferredEffectFor(copy: true));
        Assert.Equal(DragOutData.DropEffectMove, DragOutData.PreferredEffectFor(copy: false));
        Assert.Equal(DragOutData.DropEffectCopy | DragOutData.DropEffectMove, DragOutData.AllowedDropEffects);
        Assert.Equal(DragOutData.DropEffectCopy | DragOutData.DropEffectMove | DragOutData.DropEffectLink, DragOutData.AllowedDropEffectsWithLink);
        Assert.Equal(DragOutData.DropEffectLink, DragOutData.PreferredEffectFor(copy: false, shortcut: true));
        Assert.Equal(DragOutData.DropEffectLink, DragOutData.PreferredEffectFor(copy: true, shortcut: true));
        Assert.Equal(DragOutData.DropEffectCopy, DragOutData.PreferredEffectFor(copy: true, shortcut: false));
        Assert.Equal(DragOutData.DropEffectMove, DragOutData.PreferredEffectFor(copy: false, shortcut: false));
        Assert.Equal(DragOutData.AllowedDropEffects, DragOutData.AllowedEffectsFor(DragOutData.DropEffectCopy));
        Assert.Equal(DragOutData.AllowedDropEffects, DragOutData.AllowedEffectsFor(DragOutData.DropEffectMove));
        Assert.Equal(DragOutData.AllowedDropEffectsWithLink, DragOutData.AllowedEffectsFor(DragOutData.DropEffectLink));
        Assert.Equal(DragOutData.DropEffectCopy | DragOutData.DropEffectMove | DragOutData.DropEffectLink, 7u);

        byte[] copy = DragOutData.BuildPreferredDropEffectBytes(DragOutData.DropEffectCopy);
        byte[] move = DragOutData.BuildPreferredDropEffectBytes(DragOutData.DropEffectMove);
        byte[] link = DragOutData.BuildPreferredDropEffectBytes(DragOutData.DropEffectLink);
        byte[] literal = DragOutData.BuildPreferredDropEffectBytes(0x12345678);
        Assert.Equal(new byte[] { 1, 0, 0, 0 }, copy);
        Assert.Equal(new byte[] { 2, 0, 0, 0 }, move);
        Assert.Equal(new byte[] { 4, 0, 0, 0 }, link);
        Assert.Equal(new byte[] { 0x78, 0x56, 0x34, 0x12 }, literal);
    }

    [Fact]
    public void SelectPaths_KeepsOnlyExistingRealPaths_DedupesAndCaps()
    {
        using var ws = new TempWorkspace("drag-out-select");
        string data = ws.Dir("data");
        string file = ws.Write("data/Alpha 测试.txt", "alpha");
        string folder = ws.Dir("data/Projects");
        string missing = ws.PathOf("data/missing.txt");
        string normalizedFile = PathUtil.NormalizeOrThrow(file);
        string normalizedFolder = PathUtil.NormalizeOrThrow(folder);
        string driveRoot = Path.GetPathRoot(file) ?? "";

        Assert.True(DragOutData.IsVirtualPath(Locations.Home));
        Assert.True(DragOutData.IsVirtualPath(Locations.Recycle));
        Assert.True(DragOutData.IsVirtualPath(Locations.RecycleItemLocation(file)));
        Assert.True(DragOutData.IsVirtualPath(Locations.LibraryLocation("documents")));
        Assert.True(DragOutData.IsVirtualPath(Locations.ArchiveLocation(ws.PathOf("bundle.zip"))));
        Assert.True(DragOutData.IsVirtualPath("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}"));
        Assert.False(DragOutData.IsVirtualPath(file));

        string[] raw =
        [
            file,
            file.ToUpperInvariant(),
            folder,
            missing,
            Locations.Home,
            Locations.Recycle,
            Locations.RecycleItemLocation(file),
            Locations.LibraryLocation("documents"),
            Locations.ArchiveLocation(ws.PathOf("bundle.zip")),
            "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}",
            "relative.txt",
            @"\\?\" + file,
            driveRoot,
        ];

        Assert.Equal([normalizedFile, normalizedFolder], DragOutData.SelectPaths(raw));
        Assert.Equal([normalizedFile], DragOutData.SelectPaths(raw, maxPaths: 1));
        Assert.Empty(DragOutData.SelectPaths(raw, maxPaths: 0));
        Assert.Empty(DragOutData.SelectPaths([missing]));

        FileEntry entry = new(file, "Alpha 测试.txt", ".txt", false, false, false, false, 5, DateTime.MinValue, DateTime.MinValue, FileKind.Text);
        Assert.Equal([normalizedFile], DragOutData.SelectPaths([entry, Entry(missing)]));
    }

    [Fact]
    public void SelectPaths_CanUseInjectedExistenceProbe_AndSkipsDriveRootAndMissing()
    {
        string[] selected = DragOutData.SelectPaths(
            [@"C:\real\a.txt", @"C:\real\a.TXT", @"C:\real\b.txt", @"C:\"],
            exists: path => path.EndsWith("a.txt", StringComparison.OrdinalIgnoreCase));
        Assert.Equal([@"C:\real\a.txt"], selected);
        Assert.Empty(DragOutData.SelectPaths([@"C:\real\b.txt"], exists: _ => false));
    }

    // ---- Windows-only native smoke (never enters the modal DoDragDrop loop) ------------------------------

    [Fact]
    public void AllocDropFiles_ProducesRealHdropReadableByWindowDropTarget()
    {
        if (!OperatingSystem.IsWindows()) return;
        string[] names = [@"C:\测试 目录\文件 一.txt", @"C:\a b\c.txt", @"C:\emoji 😀\x.txt"];

        IntPtr hDrop = DragOutData.AllocDropFiles(names);
        Assert.NotEqual(IntPtr.Zero, hDrop);
        Assert.Equal(names, WindowDropTarget.ReadDropFiles(hDrop)); // DragFinish frees the HDROP

        Assert.Equal(IntPtr.Zero, DragOutData.AllocDropFiles([]));
        Assert.Equal(IntPtr.Zero, DragOutData.AllocDropFiles(null));
    }

    [Fact]
    public void NativeDataObject_VtablesExposeHdropAndPreferredDropEffect()
    {
        if (!OperatingSystem.IsWindows()) return;
        string[] paths = [@"C:\测试 目录\文件 一.txt", @"C:\a b\c.txt"];
        ushort preferredFormat = DragOutNative.PreferredDropEffectFormatForTest;
        Assert.NotEqual((ushort)0, preferredFormat);

        IntPtr dataObject = DragOutNative.CreateDataObjectForTest(paths, DragOutData.DropEffectCopy);
        Assert.NotEqual(IntPtr.Zero, dataObject);
        try
        {
            ushort[] formats = DragOutNative.EnumFormatsForTest(dataObject);
            Assert.Equal([(ushort)15, preferredFormat], formats);

            byte[] hdrop = DragOutNative.GetDataBytesForTest(dataObject, 15, out int hr);
            Assert.Equal(0, hr);
            Assert.Equal(DragOutData.BuildDropFilesBytes(paths), hdrop);

            byte[] effect = DragOutNative.GetDataBytesForTest(dataObject, preferredFormat, out hr);
            Assert.Equal(0, hr);
            Assert.Equal(DragOutData.BuildPreferredDropEffectBytes(DragOutData.DropEffectCopy), effect);

            byte[] unsupported = DragOutNative.GetDataBytesForTest(dataObject, 1, out hr);
            Assert.Empty(unsupported);
            Assert.NotEqual(0, hr);
        }
        finally
        {
            DragOutNative.ReleaseComForTest(dataObject);
        }

        // LINK (Alt shortcut) drags expose the same CF_HDROP plus DROPEFFECT_LINK in Preferred DropEffect.
        IntPtr linkObject = DragOutNative.CreateDataObjectForTest(paths, DragOutData.DropEffectLink);
        Assert.NotEqual(IntPtr.Zero, linkObject);
        try
        {
            byte[] linkEffect = DragOutNative.GetDataBytesForTest(linkObject, preferredFormat, out int linkHr);
            Assert.Equal(0, linkHr);
            Assert.Equal(DragOutData.BuildPreferredDropEffectBytes(DragOutData.DropEffectLink), linkEffect);
        }
        finally
        {
            DragOutNative.ReleaseComForTest(linkObject);
        }

        // Validation failure returns immediately without entering OLE/DoDragDrop.
        Assert.False(DragOutNative.TryDoDragDrop([], DragOutData.DropEffectCopy, out _, out string? error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void NativeDataObject_SetDataAcceptsPerformedDropEffectsAndRejectsOtherFormats()
    {
        if (!OperatingSystem.IsWindows()) return;
        ushort performedFormat = DragOutNative.PerformedDropEffectFormatForTest;
        ushort logicalFormat = DragOutNative.LogicalPerformedDropEffectFormatForTest;
        Assert.NotEqual((ushort)0, performedFormat);
        Assert.NotEqual((ushort)0, logicalFormat);
        Assert.NotEqual(performedFormat, logicalFormat);

        IntPtr dataObject = DragOutNative.CreateDataObjectForTest([@"C:\a b\c.txt"], DragOutData.DropEffectCopy);
        Assert.NotEqual(IntPtr.Zero, dataObject);
        try
        {
            Assert.Equal(0, DragOutNative.SetPerformedEffectForTest(dataObject, performedFormat, DragOutData.DropEffectMove));
            Assert.Equal(DragOutData.DropEffectMove, DragOutNative.PerformedEffectForTest(dataObject));
            Assert.Equal(0, DragOutNative.SetPerformedEffectForTest(dataObject, logicalFormat, DragOutData.DropEffectLink));
            Assert.Equal(DragOutData.DropEffectLink, DragOutNative.PerformedEffectForTest(dataObject, logical: true));
            // Unrelated formats are rejected and leave the recorded outcome untouched.
            Assert.NotEqual(0, DragOutNative.SetPerformedEffectForTest(dataObject, 1, DragOutData.DropEffectCopy));
            Assert.Equal(DragOutData.DropEffectMove, DragOutNative.PerformedEffectForTest(dataObject));
        }
        finally
        {
            DragOutNative.ReleaseComForTest(dataObject);
        }
    }

    // ---- Store integration (seamed: no native OLE modal loop in headless tests) -------------------------

    [Fact]
    public async Task EntryDrag_ReleaseOutsideWindow_StartsExternalDragOutWithRealPathsAndEffect()
    {
        using var ws = new TempWorkspace("drag-out-store");
        string data = ws.Dir("data");
        string file = ws.Write("data/Alpha 测试.txt", "alpha");
        ws.Dir("data/Projects");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        var alpha = store.CurrentRows.First(e => e.Name == "Alpha 测试.txt");
        store.SelectPath(alpha.Path);
        ExternalDragOutRequest? captured = null;
        int starterCalls = 0;
        store.ExternalDragOutOutsideCheck = _ => true;
        store.ExternalDragOutWindowHandleProvider = () => new IntPtr(0x1234);
        store.ExternalDragOutStarter = request =>
        {
            starterCalls++;
            captured = request;
            return true;
        };
        store.DismissNotice();

        Assert.True(store.BeginEntryDrag(alpha, P(-20, -20)));
        Assert.False(await store.HandlePointerUpAsync(1, P(-20, -20)));

        Assert.Equal(1, starterCalls);
        Assert.NotNull(captured);
        Assert.Equal([PathUtil.NormalizeOrThrow(file)], captured!.Paths);
        Assert.False(captured.Copy);
        Assert.Equal(DragOutData.DropEffectMove, captured.PreferredEffect);
        Assert.Equal(new IntPtr(0x1234), captured.WindowHandle);
        Assert.Equal(P(-20, -20), captured.ReleasePoint);
        Assert.Equal(1, store.ExternalDragOutCount);
        Assert.Same(captured, store.LastExternalDragOutRequest);
        Assert.Equal(DragOutData.DropEffectMove, store.LastExternalDragOutResultEffect);
        Assert.Null(store.Notice.Peek());
        Assert.False(store.IsDraggingEntries);
        Assert.True(File.Exists(file));

        // Ctrl = copy follows the internal drag modifier and is reflected in Preferred DropEffect.
        captured = null;
        Assert.True(store.BeginEntryDrag(alpha, P(-20, -20), KeyModifiers.Control));
        Assert.False(await store.HandlePointerUpAsync(1, P(-20, -20), KeyModifiers.Control));
        Assert.NotNull(captured);
        Assert.True(captured!.Copy);
        Assert.Equal(DragOutData.DropEffectCopy, captured.PreferredEffect);
        Assert.Equal(2, store.ExternalDragOutCount);
        Assert.Equal(DragOutData.DropEffectCopy, store.LastExternalDragOutResultEffect);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task EntryDrag_ReleaseInsideOrWithoutHwnd_DoesNotStartExternalDragOut()
    {
        using var ws = new TempWorkspace("drag-out-guards");
        string data = ws.Dir("data");
        string file = ws.Write("data/Alpha.txt", "alpha");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        var alpha = store.CurrentRows.First(e => e.Name == "Alpha.txt");
        store.SelectPath(alpha.Path);
        int calls = 0;
        store.ExternalDragOutStarter = _ => { calls++; return true; };
        store.ExternalDragOutOutsideCheck = _ => false;
        store.ExternalDragOutWindowHandleProvider = () => new IntPtr(0x1234);

        store.DismissNotice();
        Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));
        Assert.False(await store.CompleteDropAsync());
        Assert.Equal(0, calls);
        Assert.Equal(0, store.ExternalDragOutCount);
        Assert.Null(store.LastExternalDragOutRequest);
        Assert.Null(store.Notice.Peek());
        Assert.True(File.Exists(file));

        // Outside check passes, but there is no native window handle (headless/no-HWND): do nothing.
        store.ExternalDragOutOutsideCheck = _ => true;
        store.ExternalDragOutWindowHandleProvider = () => IntPtr.Zero;
        Assert.True(store.BeginEntryDrag(alpha, P(-20, -20)));
        Assert.False(await store.CompleteDropAsync());
        Assert.Equal(0, calls);
        Assert.Equal(0, store.ExternalDragOutCount);
        Assert.Null(store.LastExternalDragOutRequest);
        Assert.Null(store.Notice.Peek());
        Assert.True(File.Exists(file));

        // Default headless store (no window, no seams): outside release is a silent no-op.
        using var plain = NewStore();
        Assert.True(await plain.NavigateAsync(data));
        var plainAlpha = plain.CurrentRows.First(e => e.Name == "Alpha.txt");
        plain.SelectPath(plainAlpha.Path);
        plain.DismissNotice();
        Assert.True(plain.BeginEntryDrag(plainAlpha, P(-20, -20)));
        Assert.False(await plain.HandlePointerUpAsync(1, P(-20, -20)));
        Assert.Equal(0, plain.ExternalDragOutCount);
        Assert.Null(plain.Notice.Peek());
    }

    [Fact]
    public async Task EntryDrag_VirtualOrMissingPaths_AreNeverOfferedToExternalDragOut()
    {
        using var ws = new TempWorkspace("drag-out-virtual");
        string data = ws.Dir("data");
        ws.Write("data/Alpha.txt", "alpha");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        int calls = 0;
        store.ExternalDragOutOutsideCheck = _ => true;
        store.ExternalDragOutWindowHandleProvider = () => new IntPtr(0x1234);
        store.ExternalDragOutStarter = _ => { calls++; return true; };

        FileEntry[] fakeEntries =
        [
            Entry(Locations.ArchiveLocation(ws.PathOf("bundle.zip"))),
            Entry(Locations.RecycleItemLocation(ws.PathOf("data/Alpha.txt"))),
            Entry(Locations.LibraryLocation("documents")),
            Entry(Locations.Home),
            Entry(ws.PathOf("data/missing.txt")),
        ];
        Assert.False(store.TryStartExternalDragOut(fakeEntries, copy: false, P(-20, -20)));
        Assert.Equal(0, calls);
        Assert.Equal(0, store.ExternalDragOutCount);
        Assert.Null(store.LastExternalDragOutRequest);

        // A mix containing a real entry still works, offering only the real path.
        FileEntry real = Entry(ws.PathOf("data/Alpha.txt"));
        Assert.True(store.TryStartExternalDragOut([fakeEntries[0], real, fakeEntries[4]], copy: true, P(-20, -20)));
        Assert.Equal(1, calls);
        Assert.NotNull(store.LastExternalDragOutRequest);
        Assert.Equal([PathUtil.NormalizeOrThrow(real.Path)], store.LastExternalDragOutRequest!.Paths);
        Assert.Equal(DragOutData.DropEffectCopy, store.LastExternalDragOutRequest.PreferredEffect);
    }

    [Fact]
    public async Task EntryDrag_ExternalDragOutFailure_LogsNotifiesAndNeverThrows()
    {
        using var ws = new TempWorkspace("drag-out-fail");
        string data = ws.Dir("data");
        string file = ws.Write("data/Alpha.txt", "alpha");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        var alpha = store.CurrentRows.First(e => e.Name == "Alpha.txt");
        store.SelectPath(alpha.Path);
        store.ExternalDragOutOutsideCheck = _ => true;
        store.ExternalDragOutWindowHandleProvider = () => new IntPtr(0x1234);

        // Starter returning false: silent, no result recorded, no exception.
        store.ExternalDragOutStarter = _ => false;
        store.DismissNotice();
        Assert.True(store.BeginEntryDrag(alpha, P(-20, -20)));
        Assert.False(await store.CompleteDropAsync());
        Assert.Equal(0, store.ExternalDragOutCount);
        Assert.Null(store.Notice.Peek());
        Assert.True(File.Exists(file));

        // Starter throwing: caught, logged and surfaced as an error notice.
        store.ExternalDragOutStarter = _ => throw new InvalidOperationException("native boom");
        store.DismissNotice();
        Assert.True(store.BeginEntryDrag(alpha, P(-20, -20)));
        Assert.False(await store.CompleteDropAsync());
        Assert.False(store.IsDraggingEntries);
        Assert.Equal(0, store.ExternalDragOutCount);
        var notice = store.Notice.Peek();
        Assert.NotNull(notice);
        Assert.Equal(NoticeKind.Error, notice!.Kind);
        Assert.Contains("无法拖出到资源管理器", notice.Text);
        Assert.Contains("native boom", notice.Text);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task EntryDrag_MoveOutsideWhileButtonHeld_StartsExternalDragOutBeforeRelease()
    {
        using var ws = new TempWorkspace("drag-out-move");
        string data = ws.Dir("data");
        string file = ws.Write("data/Alpha.txt", "alpha");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        var alpha = store.CurrentRows.First(e => e.Name == "Alpha.txt");
        store.SelectPath(alpha.Path);
        ExternalDragOutRequest? captured = null;
        int calls = 0;
        store.ExternalDragOutOutsideCheck = _ => true;
        store.ExternalDragOutWindowHandleProvider = () => new IntPtr(0x1234);
        store.ExternalDragOutStarter = request => { calls++; captured = request; return true; };
        store.DismissNotice();

        Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));
        Assert.True(store.IsDraggingEntries);
        store.HandlePointerMove(P(-20, -20), PointerButtons.Left);

        Assert.Equal(1, calls);
        Assert.NotNull(captured);
        Assert.Equal([PathUtil.NormalizeOrThrow(file)], captured!.Paths);
        Assert.False(captured.Copy);
        Assert.False(captured.Shortcut);
        Assert.Equal(DragOutData.DropEffectMove, captured.PreferredEffect);
        Assert.Equal(1, store.ExternalDragOutCount);
        Assert.Equal(DragOutData.DropEffectMove, store.LastExternalDragOutResultEffect);
        Assert.False(store.IsDraggingEntries);
        Assert.Null(store.Notice.Peek());
        Assert.True(File.Exists(file));

        // The drag session already ended; releasing afterwards must not start a second drag or report an error.
        Assert.False(await store.HandlePointerUpAsync(1, P(-20, -20)));
        Assert.Equal(1, calls);
        Assert.Equal(1, store.ExternalDragOutCount);
        Assert.Null(store.Notice.Peek());
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task EntryDrag_MoveInsideWhileButtonHeld_DoesNotStartExternalDragOut()
    {
        using var ws = new TempWorkspace("drag-out-inside-move");
        string data = ws.Dir("data");
        ws.Write("data/Alpha.txt", "alpha");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        var alpha = store.CurrentRows.First(e => e.Name == "Alpha.txt");
        store.SelectPath(alpha.Path);
        int calls = 0;
        store.ExternalDragOutOutsideCheck = _ => false;
        store.ExternalDragOutWindowHandleProvider = () => new IntPtr(0x1234);
        store.ExternalDragOutStarter = _ => { calls++; return true; };

        Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));
        store.HandlePointerMove(P(40, 40), PointerButtons.Left);
        Assert.True(store.IsDraggingEntries);
        Assert.Equal(0, calls);
        Assert.Equal(0, store.ExternalDragOutCount);
    }

    [Fact]
    public async Task EntryDrag_MoveOutsideWithAlt_StartsLinkDragOut()
    {
        using var ws = new TempWorkspace("drag-out-alt");
        string data = ws.Dir("data");
        string file = ws.Write("data/Alpha.txt", "alpha");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        var alpha = store.CurrentRows.First(e => e.Name == "Alpha.txt");
        store.SelectPath(alpha.Path);
        ExternalDragOutRequest? captured = null;
        store.ExternalDragOutOutsideCheck = _ => true;
        store.ExternalDragOutWindowHandleProvider = () => new IntPtr(0x1234);
        store.ExternalDragOutStarter = request => { captured = request; return true; };

        Assert.True(store.BeginEntryDrag(alpha, P(10, 10), KeyModifiers.Alt));
        Assert.True(store.DragShortcut);
        Assert.False(store.DragCopy);
        store.HandlePointerMove(P(-20, -20), PointerButtons.Left, KeyModifiers.Alt);

        Assert.NotNull(captured);
        Assert.True(captured!.Shortcut);
        Assert.False(captured.Copy);
        Assert.Equal(DragOutData.DropEffectLink, captured.PreferredEffect);
        Assert.Equal(DragOutData.DropEffectLink, store.LastExternalDragOutResultEffect);
        Assert.Equal(1, store.ExternalDragOutCount);
        Assert.False(store.IsDraggingEntries);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void DragOutShortcutStaging_CreatesRealLnkFilesForFilesAndFolders_AndCleansUp()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var ws = new TempWorkspace("drag-out-stage");
        string file = ws.Write("data/Alpha 测试.txt", "alpha");
        string folder = ws.Dir("data/Projects");
        string baseDir = ws.Dir("stage-base");
        string missing = ws.PathOf("data/missing.txt");

        Assert.True(DragOutShortcutStaging.TryStage([file, folder, missing], out StagedShortcutSet staged, out string? error, baseDir));
        Assert.Null(error);
        Assert.Equal(2, staged.Paths.Length);
        Assert.All(staged.Paths, path =>
        {
            Assert.True(File.Exists(path));
            Assert.EndsWith(".lnk", path, StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith(Path.GetFullPath(baseDir), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
        });
        Assert.Equal(PathUtil.NormalizeOrThrow(file), ShortcutService.TryReadShortcutTarget(staged.Paths[0]));
        Assert.Equal(PathUtil.NormalizeOrThrow(folder), ShortcutService.TryReadShortcutTarget(staged.Paths[1]));
        Assert.True(Directory.Exists(staged.Directory));

        DragOutShortcutStaging.Cleanup(staged);
        Assert.All(staged.Paths, path => Assert.False(File.Exists(path)));
        Assert.False(Directory.Exists(staged.Directory));

        // Only missing sources fail cleanly and leave no staging directory behind.
        Assert.False(DragOutShortcutStaging.TryStage([missing], out _, out string? stageError, baseDir));
        Assert.False(string.IsNullOrWhiteSpace(stageError));
        Assert.Empty(Directory.EnumerateDirectories(baseDir));

        // Stale staging directories are swept; fresh ones are kept.
        string stale = ws.Dir("stage-base/stale");
        Directory.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddHours(-1));
        DragOutShortcutStaging.SweepStale(baseDir);
        Assert.False(Directory.Exists(stale));
    }

    [Fact]
    public async Task EntryDrag_AltExternalNativeDrag_UsesStagedShortcutFilesAndCleansUp()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var ws = new TempWorkspace("drag-out-alt-native");
        string data = ws.Dir("data");
        string file = ws.Write("data/Alpha.txt", "alpha");
        string folder = ws.Dir("data/Projects");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        var entries = store.CurrentRows.Where(e => e.Name is "Alpha.txt" or "Projects").ToList();
        Assert.Equal(2, entries.Count);

        store.ExternalDragOutOutsideCheck = _ => true;
        store.ExternalDragOutWindowHandleProvider = () => new IntPtr(0x1234);
        store.ExternalDragOutCleanupDelayMs = 0;
        string[]? handedPaths = null;
        string?[] targets = [];
        bool existedDuringNativeCall = false;
        uint handedEffect = 0;
        store.ExternalDragOutNativeOverride = (string[] paths, uint effect, out uint result, out string? error) =>
        {
            handedPaths = paths;
            handedEffect = effect;
            result = DragOutData.DropEffectCopy;
            error = null;
            existedDuringNativeCall = paths.Length == 2 && paths.All(File.Exists);
            targets = paths.Select(path => ShortcutService.TryReadShortcutTarget(path)).ToArray();
            return true;
        };

        Assert.True(store.TryStartExternalDragOut(entries, copy: false, P(-20, -20), shortcut: true));
        Assert.NotNull(handedPaths);
        Assert.Equal(2, handedPaths!.Length);
        Assert.True(existedDuringNativeCall);
        Assert.All(handedPaths, path =>
        {
            Assert.EndsWith(".lnk", path, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(PathUtil.NormalizeOrThrow(file), path, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(path)); // cleanup delay is 0 in this test
        });
        Assert.Contains(PathUtil.NormalizeOrThrow(file), targets);
        Assert.Contains(PathUtil.NormalizeOrThrow(folder), targets);
        Assert.Equal(DragOutData.DropEffectCopy, handedEffect);
        Assert.True(File.Exists(file));
        Assert.True(Directory.Exists(folder));
        Assert.NotNull(store.LastExternalDragOutRequest);
        Assert.True(store.LastExternalDragOutRequest!.Shortcut);
        Assert.Equal(DragOutData.DropEffectLink, store.LastExternalDragOutRequest.PreferredEffect);
        Assert.Equal(DragOutData.DropEffectCopy, store.LastExternalDragOutResultEffect);
        Assert.Equal(1, store.ExternalDragOutCount);
        Assert.Null(store.Notice.Peek());

        // Regular external drags still hand the original real paths to OLE with the requested effect.
        handedPaths = null;
        handedEffect = 0;
        store.ExternalDragOutNativeOverride = (string[] paths, uint effect, out uint result, out string? error) =>
        {
            handedPaths = paths;
            handedEffect = effect;
            result = effect;
            error = null;
            return true;
        };
        Assert.True(store.TryStartExternalDragOut(entries, copy: true, P(-20, -20), shortcut: false));
        Assert.NotNull(handedPaths);
        Assert.Equal(2, handedPaths!.Length);
        Assert.All(handedPaths, path => Assert.True(File.Exists(path) || Directory.Exists(path)));
        Assert.Contains(PathUtil.NormalizeOrThrow(file), handedPaths);
        Assert.Contains(PathUtil.NormalizeOrThrow(folder), handedPaths);
        Assert.Equal(DragOutData.DropEffectCopy, handedEffect);
        Assert.False(store.LastExternalDragOutRequest!.Shortcut);
    }

    [Fact]
    public async Task EntryDrag_ReleaseOutsideWithoutStarter_DoesNotStartOleAfterButtonRelease()
    {
        using var ws = new TempWorkspace("drag-out-release-only");
        string data = ws.Dir("data");
        string file = ws.Write("data/Alpha.txt", "alpha");
        using var store = NewStore();
        Assert.True(await store.NavigateAsync(data));
        var alpha = store.CurrentRows.First(e => e.Name == "Alpha.txt");
        store.SelectPath(alpha.Path);
        store.ExternalDragOutOutsideCheck = _ => true;
        store.ExternalDragOutWindowHandleProvider = () => new IntPtr(0x1234);
        store.DismissNotice();

        Assert.True(store.BeginEntryDrag(alpha, P(10, 10)));
        Assert.False(await store.HandlePointerUpAsync(1, P(-20, -20), KeyModifiers.None));

        // Production drags start from pointer-move while the button is held; a bare release never calls OLE.
        Assert.Equal(0, store.ExternalDragOutCount);
        Assert.Null(store.LastExternalDragOutRequest);
        Assert.Null(store.Notice.Peek());
        Assert.False(store.IsDraggingEntries);
        Assert.True(File.Exists(file));
    }
}
