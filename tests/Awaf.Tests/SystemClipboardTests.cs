using System.Text;
using Awaf.App;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class SystemClipboardTests
{
    static async Task<AwafStore> OpenStoreAsync(TempWorkspace ws, string folder, MemoryClipboardBackend clipboard)
    {
        var store = new AwafStore(
            persist: true,
            settingsPath: ws.PathOf("profile/settings.json"),
            restoreSession: false,
            autoLoad: false,
            indexDirectory: ws.Dir("profile/index"),
            clipboardBackend: clipboard);
        await store.NavigateAsync(folder);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading &&
            store.Listing.Peek().LoadedAt != DateTime.MinValue &&
            string.Equals(store.Listing.Peek().Path, Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase));
        return store;
    }

    static AwafStore NewStore(TempWorkspace ws, MemoryClipboardBackend clipboard) =>
        new(
            persist: true,
            settingsPath: ws.PathOf("profile/settings.json"),
            restoreSession: false,
            autoLoad: false,
            indexDirectory: ws.Dir("profile/index"),
            clipboardBackend: clipboard);

    [Fact]
    public void PayloadHelpers_DropFilesHeaderPreferredDropEffectAndTextBytes()
    {
        string[] paths = [@"C:\alpha\one.txt", @"C:\beta two\"];

        byte[] drop = SystemClipboardData.BuildDropFilesBytes(paths);
        Assert.Equal((long)SystemClipboardData.DropFilesHeaderBytes, (long)BitConverter.ToUInt32(drop, 0));
        Assert.Equal(1, BitConverter.ToInt32(drop, 16));
        for (int i = 4; i < 16; i++) Assert.Equal(0, (int)drop[i]);
        string decoded = Encoding.Unicode.GetString(drop, SystemClipboardData.DropFilesHeaderBytes, drop.Length - SystemClipboardData.DropFilesHeaderBytes);
        Assert.Equal("C:\\alpha\\one.txt\0C:\\beta two\\\0\0", decoded);

        byte[] copyEffect = SystemClipboardData.BuildPreferredDropEffectBytes(false);
        byte[] cutEffect = SystemClipboardData.BuildPreferredDropEffectBytes(true);
        Assert.Equal([1, 0, 0, 0], copyEffect);
        Assert.Equal([2, 0, 0, 0], cutEffect);
        Assert.True(SystemClipboardData.TryParsePreferredDropEffect(copyEffect, out bool copyCut));
        Assert.False(copyCut);
        Assert.True(SystemClipboardData.TryParsePreferredDropEffect(cutEffect, out bool moveCut));
        Assert.True(moveCut);
        Assert.False(SystemClipboardData.TryParsePreferredDropEffect(new byte[2], out bool shortCut));
        Assert.False(shortCut);
        Assert.False(SystemClipboardData.IsCutEffect(null));
        Assert.True(SystemClipboardData.IsCutEffect(cutEffect));

        byte[] text = SystemClipboardData.BuildTextBytes(paths);
        Assert.Equal(0, text[^1]);
        Assert.Equal(0, text[^2]);
        string textDecoded = Encoding.Unicode.GetString(text, 0, text.Length - 2);
        Assert.Equal("C:\\alpha\\one.txt\r\nC:\\beta two\\", textDecoded);
    }

    [Fact]
    public void PathNormalization_TextFallback_FiltersVirtualMissingDuplicatesAndCaps()
    {
        using var ws = new TempWorkspace("clipboard-parse");
        string first = ws.Write("folder/first.txt", "1");
        string spaced = ws.Write("folder/second file.txt", "2");
        string third = ws.Write("folder/third.txt", "3");
        string missing = ws.PathOf("folder/missing.txt");

        string text = $"  \"{first}\"  \r\n{spaced}\n{missing}\r\nrelative\\nope.txt\r\nawaf://home\r\n" + "::{BAD-GUID}\r\n" + $"{first}\r\n'{spaced}'";
        Assert.Equal([first, spaced], SystemClipboardData.ParseTextPaths(text));
        Assert.Equal([first, spaced], SystemClipboardData.ParseTextPaths(string.Join("\n", first, spaced, third), maxPaths: 2));

        string[] normalized = SystemClipboardData.NormalizePaths(
            [first, first.ToUpperInvariant(), missing, @"\\?\" + spaced, spaced],
            exists: path => path.Equals(first, StringComparison.OrdinalIgnoreCase) || path.Equals(spaced, StringComparison.OrdinalIgnoreCase));
        Assert.Equal([first, spaced], normalized);

        // CF_HDROP-style lists keep real fully-qualified paths even when they are already missing (paste reports it).
        Assert.Equal([missing, first],
            SystemClipboardData.NormalizeClipboardListPaths([missing, first, @"relative\x", "awaf://home", first]));

        var many = Enumerable.Range(0, 300).Select(i => $@"C:\cap\file{i}.txt");
        string[] capped = SystemClipboardData.NormalizePaths(many, exists: _ => true);
        Assert.Equal(ExternalDropPaths.MaxPaths, capped.Length);
        Assert.Equal(256, SystemClipboardData.MaxPaths);
        Assert.True(DragOutData.IsVirtualPath("::" + "{20D04FE0-3AEA-1069-A2D8-08002B30309D}"));
    }

    [Fact]
    public async Task Store_CopyPrimaryAndSecondary_WritesSystemClipboardWithCopyAndMoveEffects()
    {
        using var ws = new TempWorkspace("clipboard-copy");
        string left = ws.Dir("left");
        string right = ws.Dir("right");
        string a = ws.Write("left/a.txt", "a");
        string b = ws.Write("right/b.txt", "b");
        var clipboard = new MemoryClipboardBackend();
        using var store = await OpenStoreAsync(ws, left, clipboard);

        Assert.True(store.SelectPath(a));
        store.CopySelection(false);
        Assert.NotNull(clipboard.Snapshot);
        Assert.Equal([a], clipboard.Snapshot!.Paths);
        Assert.False(clipboard.Snapshot.Cut);
        Assert.Equal([a], store.Clipboard!.Paths);
        Assert.False(store.IsCut(a));

        int version = store.ClipboardVersion.Value;
        store.CopySelection(true);
        Assert.NotNull(clipboard.Snapshot);
        Assert.True(clipboard.Snapshot!.Cut);
        Assert.True(store.Clipboard!.Cut);
        Assert.True(store.IsCut(a));
        Assert.True(store.ClipboardVersion.Value > version);

        store.ToggleDualPane();
        Assert.True(await store.NavigateSecondaryAsync(right));
        Assert.True(store.SelectSecondaryPath(b));
        store.CopySecondarySelection(false);
        Assert.NotNull(clipboard.Snapshot);
        Assert.Equal([b], clipboard.Snapshot!.Paths);
        Assert.False(clipboard.Snapshot.Cut);
        Assert.Equal([b], store.Clipboard!.Paths);
        Assert.False(store.IsCut(a));

        store.CopySecondarySelection(true);
        Assert.NotNull(clipboard.Snapshot);
        Assert.True(clipboard.Snapshot!.Cut);
        Assert.True(store.IsCut(b));
    }

    [Fact]
    public async Task Store_Paste_ResolvesExternalFileClipboard_CopyAndCut_AndClearsCutClipboard()
    {
        using var ws = new TempWorkspace("clipboard-paste");
        string dest = ws.Dir("dest");
        string src1 = ws.Write("src/one.txt", "one");
        string src2 = ws.Write("src/two.txt", "two");
        var clipboard = new MemoryClipboardBackend();
        using var store = await OpenStoreAsync(ws, dest, clipboard);
        Assert.Null(store.Clipboard);

        // External copy: pastes without any prior internal clipboard state and keeps the clipboard.
        clipboard.SetFiles([src1], cut: false);
        await store.PasteAsync();
        string copied = Path.Combine(dest, "one.txt");
        await TempWorkspace.WaitAsync(() => File.Exists(copied));
        Assert.True(File.Exists(copied));
        Assert.True(File.Exists(src1));
        Assert.Equal("one", File.ReadAllText(copied));
        Assert.NotNull(clipboard.Snapshot);
        Assert.False(clipboard.Snapshot!.Cut);
        Assert.Equal([src1], clipboard.Snapshot.Paths);
        Assert.Equal([src1], store.Clipboard!.Paths);

        // External cut: moves the file and clears both the system clipboard and internal state.
        clipboard.SetFiles([src2], cut: true);
        await store.PasteAsync();
        string moved = Path.Combine(dest, "two.txt");
        await TempWorkspace.WaitAsync(() => File.Exists(moved) && !File.Exists(src2) && store.Clipboard is null && clipboard.Snapshot is null);
        Assert.True(File.Exists(moved));
        Assert.False(File.Exists(src2));
        Assert.Equal("two", File.ReadAllText(moved));
        Assert.Null(clipboard.Snapshot);
        Assert.Null(store.Clipboard);
    }

    [Fact]
    public void Store_SyncClipboardFromSystem_MirrorsExternalFilesCutFallbackAndNonFile()
    {
        using var ws = new TempWorkspace("clipboard-sync");
        string file = ws.Write("folder/note.txt", "hello");
        string other = ws.Write("folder/other.txt", "world");
        var clipboard = new MemoryClipboardBackend();
        using var store = NewStore(ws, clipboard);
        int version = store.ClipboardVersion.Value;

        clipboard.SetFiles([file], cut: false);
        store.SyncClipboardFromSystem();
        Assert.NotNull(store.Clipboard);
        Assert.Equal([file], store.Clipboard!.Paths);
        Assert.False(store.Clipboard.Cut);
        Assert.False(store.IsCut(file));
        Assert.True(store.ClipboardVersion.Value > version);

        version = store.ClipboardVersion.Value;
        clipboard.SetFiles([file], cut: true);
        store.SyncClipboardFromSystem();
        Assert.True(store.Clipboard!.Cut);
        Assert.True(store.IsCut(file));
        Assert.True(store.ClipboardVersion.Value > version);

        version = store.ClipboardVersion.Value;
        clipboard.SetText("\"" + file + "\"\r\n" + other);
        store.SyncClipboardFromSystem();
        Assert.Equal([file, other], store.Clipboard!.Paths);
        Assert.False(store.Clipboard.Cut);
        Assert.True(store.ClipboardVersion.Value > version);

        version = store.ClipboardVersion.Value;
        clipboard.SetText("plain text with no file paths");
        store.SyncClipboardFromSystem();
        Assert.Null(store.Clipboard);
        Assert.True(store.ClipboardVersion.Value > version);
    }

    [Fact]
    public async Task Store_Paste_NonFileSystemClipboard_BlocksStaleInternalPaths()
    {
        using var ws = new TempWorkspace("clipboard-nonfile");
        string data = ws.Dir("data");
        string dest = ws.Dir("dest");
        string src = ws.Write("data/src.txt", "payload");
        var clipboard = new MemoryClipboardBackend();
        using var store = await OpenStoreAsync(ws, data, clipboard);

        Assert.True(store.SelectPath(src));
        store.CopySelection(false);
        Assert.NotNull(store.Clipboard);
        await store.NavigateAsync(dest);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().Path == dest);

        clipboard.SetText("hello, this is not a file path");
        await store.PasteAsync();
        Assert.Contains("剪贴板", store.Notice.Peek()!.Text);
        Assert.Empty(Directory.GetFiles(dest));
        Assert.Null(store.Clipboard);
        Assert.Empty(store.TaskHistory);
    }

    [Fact]
    public async Task Store_Copy_WhenSystemWriteFails_KeepsInternalFallbackForPaste()
    {
        using var ws = new TempWorkspace("clipboard-fallback");
        string data = ws.Dir("data");
        string dest = ws.Dir("dest");
        string src = ws.Write("data/src.txt", "fallback");
        var clipboard = new MemoryClipboardBackend { FailWrites = true };
        using var store = await OpenStoreAsync(ws, data, clipboard);

        Assert.True(store.SelectPath(src));
        store.CopySelection(false);
        Assert.NotNull(store.Clipboard);
        Assert.Equal([src], store.Clipboard!.Paths);
        Assert.Null(clipboard.Snapshot);
        Assert.Equal(NoticeKind.Warning, store.Notice.Peek()!.Kind);
        Assert.Contains("写入系统剪贴板失败", store.Notice.Peek()!.Text);

        await store.NavigateAsync(dest);
        await TempWorkspace.WaitAsync(() => !store.Listing.Peek().Loading && store.Listing.Peek().Path == dest);
        await store.PasteAsync();
        string copied = Path.Combine(dest, "src.txt");
        await TempWorkspace.WaitAsync(() => File.Exists(copied));
        Assert.True(File.Exists(copied));
        Assert.Equal("fallback", File.ReadAllText(copied));
    }

    [Fact]
    public async Task Store_ClearClipboard_OnlyClearsSystemWhenStillMatchingSnapshot()
    {
        using var ws = new TempWorkspace("clipboard-clear");
        string folder = ws.Dir("folder");
        string a = ws.Write("folder/a.txt", "a");
        string b = ws.Write("folder/b.txt", "b");
        var clipboard = new MemoryClipboardBackend();
        using var store = await OpenStoreAsync(ws, folder, clipboard);

        Assert.True(store.SelectPath(a));
        store.CopySelection(false);
        Assert.Equal([a], clipboard.Snapshot!.Paths);
        store.ClearClipboard();
        Assert.Null(store.Clipboard);
        Assert.Null(clipboard.Snapshot);

        Assert.True(store.SelectPath(a));
        store.CopySelection(false);
        clipboard.SetFiles([b], cut: false);
        int version = store.ClipboardVersion.Value;
        store.ClearClipboard();
        Assert.Null(store.Clipboard);
        Assert.True(store.ClipboardVersion.Value > version);
        Assert.Equal([b], clipboard.Snapshot!.Paths);
        Assert.False(clipboard.Snapshot.Cut);
    }

    [Fact]
    public void SystemClipboard_ClearIfMatches_UsesSequenceOrContentSnapshot()
    {
        using var ws = new TempWorkspace("clipboard-service");
        string a = ws.Write("a.txt", "a");
        string b = ws.Write("b.txt", "b");
        var backend = new MemoryClipboardBackend();
        var service = new SystemClipboard(backend);

        backend.SetFiles([a], cut: true);
        long oldSequence = backend.Sequence;
        backend.SetFiles([b], cut: false);
        Assert.False(service.TryClearIfMatches(oldSequence, [a], true, out _, out _));
        Assert.Equal([b], backend.Snapshot!.Paths);

        Assert.True(service.TryClearIfMatches(0, [b], false, out long sequenceAfter, out string error));
        Assert.Equal("", error);
        Assert.Null(backend.Snapshot);
        Assert.Equal(backend.Sequence, sequenceAfter);

        backend.SetFiles([a], cut: true);
        long sequence = backend.Sequence;
        Assert.True(service.TryClearIfMatches(sequence, [a], true, out long after, out _));
        Assert.Null(backend.Snapshot);
        Assert.Equal(backend.Sequence, after);
    }

    [Fact]
    public void SystemClipboardMonitor_Headless_IsSafeNoOp()
    {
        using var monitor = new SystemClipboardMonitor(IntPtr.Zero, () => { });
        Assert.False(monitor.Attach());
        Assert.False(monitor.IsAttached);
        monitor.Dispose();

        using var ws = new TempWorkspace("clipboard-monitor");
        using var store = NewStore(ws, new MemoryClipboardBackend());
        Assert.False(store.EnsureClipboardMonitor());
        Assert.False(store.IsClipboardMonitorAttached);
        store.DisposeClipboardMonitor();
    }

    [Fact]
    public void WindowsClipboardBackend_RoundTripsDropFilesAndPreferredDropEffect()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var ws = new TempWorkspace("clipboard-win");
        string file = ws.Write("roundtrip/alpha.txt", "clip");
        string dir = ws.Dir("roundtrip/sub");
        var backend = new WindowsClipboardBackend();
        try
        {
            // The OS clipboard can be briefly held by another process; retry the write and poll the read
            // instead of reading back in the same instant as SetClipboardData.
            bool wrote = false;
            long sequence = 0;
            string error = "";
            for (int attempt = 0; attempt < 30; attempt++)
            {
                wrote = backend.TryWrite([file, dir], cut: true, out sequence, out error);
                if (wrote) break;
                Thread.Sleep(20);
            }
            Assert.True(wrote, error);
            Assert.True(sequence > 0);
            ClipboardReadResult read = ClipboardReadResult.Failed();
            for (int attempt = 0; attempt < 30; attempt++)
            {
                read = backend.Read();
                if (read.Success && read.Cut && SystemClipboard.SamePaths(read.Paths, [file, dir])) break;
                Thread.Sleep(20);
            }
            Assert.True(read.Success);
            Assert.Equal([file, dir], read.Paths);
            Assert.True(read.Cut);
            Assert.True(read.HasContent);
            Assert.True(backend.TryClearIf(
                current => current.Cut && SystemClipboard.SamePaths(current.Paths, [file, dir]),
                out long after,
                out string clearError), clearError);
            Assert.True(after >= sequence);
            ClipboardReadResult cleared = backend.Read();
            Assert.True(cleared.Success);
            Assert.False(cleared.HasFiles);
        }
        finally
        {
            backend.TryClearIf(_ => true, out _, out _);
        }
    }
}
