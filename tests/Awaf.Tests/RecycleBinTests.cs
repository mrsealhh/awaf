using System.Buffers.Binary;
using System.Text;
using Awaf.App;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class RecycleBinTests
{
    sealed record Seeded(string InfoPath, string PayloadPath, string OriginalPath);

    static Seeded SeedEntry(
        TempWorkspace ws,
        string sidDir,
        string suffix,
        string originalPath,
        DateTime deletedUtc,
        string? content = null,
        bool directory = false,
        bool createPayload = true,
        long? sizeOverride = null)
    {
        string payloadPath = Path.Combine(sidDir, "$R" + suffix);
        if (createPayload)
        {
            if (directory)
            {
                Directory.CreateDirectory(payloadPath);
                if (content is not null) File.WriteAllText(Path.Combine(payloadPath, "inner.txt"), content);
            }
            else
            {
                string? parent = Path.GetDirectoryName(payloadPath);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                File.WriteAllText(payloadPath, content ?? "");
            }
        }
        long size = sizeOverride ?? (directory ? 0 : Encoding.UTF8.GetByteCount(content ?? ""));
        byte[] pathBytes = Encoding.Unicode.GetBytes(originalPath);
        byte[] info = new byte[28 + pathBytes.Length];
        BinaryPrimitives.WriteInt64LittleEndian(info.AsSpan(0, 8), 2);
        BinaryPrimitives.WriteInt64LittleEndian(info.AsSpan(8, 8), size);
        BinaryPrimitives.WriteInt64LittleEndian(info.AsSpan(16, 8), deletedUtc.ToFileTimeUtc());
        BinaryPrimitives.WriteInt32LittleEndian(info.AsSpan(24, 4), originalPath.Length);
        pathBytes.CopyTo(info.AsSpan(28));
        string infoPath = Path.Combine(sidDir, "$I" + suffix);
        File.WriteAllBytes(infoPath, info);
        return new Seeded(infoPath, payloadPath, originalPath);
    }

    static async Task<AwafStore> OpenRecycleStoreAsync(TempWorkspace ws, string root)
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        var store = new AwafStore(
            persist: false,
            restoreSession: false,
            autoLoad: false,
            indexDirectory: ws.Dir("profile/index"),
            recycleBinRootOverride: root);
        Assert.True(await store.NavigateAsync(Locations.Recycle));
        await TempWorkspace.WaitAsync(() =>
            store.IsRecycleView &&
            !store.Listing.Peek().Loading &&
            store.RecycleListing.Peek() is { Loading: false } &&
            store.Listing.Peek().LoadedAt != DateTime.MinValue);
        return store;
    }

    static IEnumerable<Element> Subtree(Element root)
    {
        var stack = new Stack<Element>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var element = stack.Pop();
            yield return element;
            foreach (var child in element.Children) stack.Push(child);
        }
    }

    [Fact]
    public void Scan_ParsesSyntheticInfoPayloadPairs_HandlesMissingCorruptAndOrphanRecords()
    {
        using var ws = new TempWorkspace("rb-scan");
        string root = ws.Dir("profile/recyclebin");
        string sid = ws.Dir("profile/recyclebin/S-1-5-21-1000-500");
        DateTime oldUtc = new(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        DateTime newUtc = new(2026, 3, 5, 8, 9, 10, DateTimeKind.Utc);

        string origAlpha = ws.PathOf("work/project/alpha.txt");
        string origBeta = ws.PathOf("work/project/beta (1).txt");
        string origMissing = ws.PathOf("work/missing.doc");
        var alpha = SeedEntry(ws, sid, "ALPHA.txt", origAlpha, oldUtc, "alpha content");
        var beta = SeedEntry(ws, sid, "BETA.txt", origBeta, newUtc, "beta content");
        var missing = SeedEntry(ws, sid, "MISSING.doc", origMissing, newUtc.AddHours(-1), createPayload: false, sizeOverride: 777);

        File.WriteAllBytes(Path.Combine(sid, "$Icorrupt"), [1, 2, 3, 4]);
        File.WriteAllText(Path.Combine(sid, "$RORPHAN.bin"), "orphan payload");

        var scan = RecycleBinService.Scan(root);
        Assert.Equal(3, scan.Entries.Count);
        Assert.Equal(3, RecycleBinService.List(root).Count);
        Assert.Contains(scan.Warnings, w => w.Contains("损坏", StringComparison.Ordinal));
        Assert.Contains(scan.Warnings, w => w.Contains("缺少元数据", StringComparison.Ordinal));

        var a = Assert.Single(scan.Entries, e => e.Name == "alpha.txt");
        Assert.Equal(origAlpha, a.OriginalPath);
        Assert.Equal(alpha.InfoPath, a.InfoPath);
        Assert.Equal(alpha.PayloadPath, a.PayloadPath);
        Assert.Equal(13, a.Size);
        Assert.Equal(oldUtc, a.DeletedAt.ToUniversalTime());
        Assert.False(a.IsDirectory);
        Assert.Equal(Path.GetPathRoot(sid), a.Drive);
        Assert.Equal(RecycleEntryStatus.Ready, a.Status);

        var b = Assert.Single(scan.Entries, e => e.Name == "beta (1).txt");
        Assert.Equal(origBeta, b.OriginalPath);
        Assert.Equal(beta.PayloadPath, b.PayloadPath);
        Assert.Equal(12, b.Size);
        Assert.Equal(newUtc, b.DeletedAt.ToUniversalTime());

        var m = Assert.Single(scan.Entries, e => e.Name == "missing.doc");
        Assert.Equal(origMissing, m.OriginalPath);
        Assert.Equal(missing.PayloadPath, m.PayloadPath);
        Assert.Equal(777, m.Size);
        Assert.Equal(RecycleEntryStatus.MissingPayload, m.Status);

        // Service default ordering is newest deletion first.
        Assert.Equal(["beta (1).txt", "missing.doc", "alpha.txt"], scan.Entries.Select(e => e.Name).ToArray());
    }

    [Fact]
    public void Scan_ParsesDirectoryPayloadsAndLegacyVersion1Info()
    {
        using var ws = new TempWorkspace("rb-dir");
        string root = ws.Dir("profile/recyclebin");
        string sid = ws.Dir("profile/recyclebin/SID");
        DateTime deletedUtc = new(2026, 2, 1, 12, 0, 0, DateTimeKind.Utc);
        string origDir = ws.PathOf("work/folder");
        SeedEntry(ws, sid, "DIR", origDir, deletedUtc, "inside", directory: true);

        // Version 1: fixed 520-byte UTF-16 path buffer starting at offset 24.
        string origV1 = ws.PathOf("work/legacy.txt");
        byte[] v1 = new byte[24 + 520];
        BinaryPrimitives.WriteInt64LittleEndian(v1.AsSpan(0, 8), 1);
        BinaryPrimitives.WriteInt64LittleEndian(v1.AsSpan(8, 8), 42);
        BinaryPrimitives.WriteInt64LittleEndian(v1.AsSpan(16, 8), deletedUtc.AddHours(-2).ToFileTimeUtc());
        byte[] v1Path = Encoding.Unicode.GetBytes(origV1);
        v1Path.CopyTo(v1.AsSpan(24));
        File.WriteAllBytes(Path.Combine(sid, "$Ilegacy.txt"), v1);
        File.WriteAllText(Path.Combine(sid, "$Rlegacy.txt"), "legacy");

        var scan = RecycleBinService.Scan(root);
        var dir = Assert.Single(scan.Entries, e => e.Name == "folder");
        Assert.True(dir.IsDirectory);
        Assert.Equal(RecycleEntryStatus.Ready, dir.Status);
        Assert.Equal(0, dir.Size);
        Assert.True(Directory.Exists(dir.PayloadPath));

        var legacy = Assert.Single(scan.Entries, e => e.Name == "legacy.txt");
        Assert.Equal(origV1, legacy.OriginalPath);
        Assert.Equal(42, legacy.Size);
        Assert.Equal(deletedUtc.AddHours(-2), legacy.DeletedAt.ToUniversalTime());
    }

    [Fact]
    public void FilterAndSort_MatchesNameAndOriginalPath_AndOrdersByAllColumns()
    {
        DateTime t1 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var entries = new[]
        {
            new RecycleEntry(@"C:\work\zeta.txt", "zeta.txt", @"C:\$Recycle.Bin\S\R1", 30, t1.AddMinutes(5), false, @"C:\", RecycleEntryStatus.Ready, @"C:\$Recycle.Bin\S\I1"),
            new RecycleEntry(@"D:\notes\Alpha.txt", "Alpha.txt", @"D:\$Recycle.Bin\S\R2", 10, t1.AddMinutes(1), false, @"D:\", RecycleEntryStatus.Ready, @"D:\$Recycle.Bin\S\I2"),
            new RecycleEntry(@"C:\work\alpha.md", "alpha.md", @"C:\$Recycle.Bin\S\R3", 20, t1.AddMinutes(9), false, @"C:\", RecycleEntryStatus.MissingPayload, @"C:\$Recycle.Bin\S\I3"),
        };

        var byName = RecycleBinService.FilterAndSort(entries, null, RecycleSortColumn.Name, descending: false);
        Assert.Equal(["alpha.md", "Alpha.txt", "zeta.txt"], byName.Select(e => e.Name).ToArray());
        var byDeleted = RecycleBinService.FilterAndSort(entries, null, RecycleSortColumn.DeletedAt, descending: true);
        Assert.Equal(["alpha.md", "zeta.txt", "Alpha.txt"], byDeleted.Select(e => e.Name).ToArray());
        var bySize = RecycleBinService.FilterAndSort(entries, null, RecycleSortColumn.Size, descending: true);
        Assert.Equal([30L, 20L, 10L], bySize.Select(e => e.Size).ToArray());
        var byOriginal = RecycleBinService.FilterAndSort(entries, null, RecycleSortColumn.OriginalPath, descending: false);
        Assert.Equal("alpha.md", byOriginal[0].Name);
        Assert.Equal(@"D:\notes\Alpha.txt", byOriginal[^1].OriginalPath);

        // Filter matches original path tokens as well as names.
        var notes = RecycleBinService.FilterAndSort(entries, "notes");
        Assert.Equal(["Alpha.txt"], notes.Select(e => e.Name).ToArray());
        var work = RecycleBinService.FilterAndSort(entries, "work alpha");
        Assert.Equal(["alpha.md"], work.Select(e => e.Name).ToArray());
        var none = RecycleBinService.FilterAndSort(entries, "missing-token");
        Assert.Empty(none);
    }

    [Fact]
    public async Task Restore_MovesPayloadBackAndReportsConflictsWithoutLosingData()
    {
        using var ws = new TempWorkspace("rb-restore");
        string root = ws.Dir("profile/recyclebin");
        string sid = ws.Dir("profile/recyclebin/SID");
        DateTime deletedUtc = new(2026, 4, 1, 10, 0, 0, DateTimeKind.Utc);
        string origFile = ws.PathOf("restored/sub/ok.txt");
        string origDir = ws.PathOf("restored/dir");
        string origConflict = ws.PathOf("conflict/keep.txt");
        ws.Write("conflict/keep.txt", "existing original");

        SeedEntry(ws, sid, "OK.txt", origFile, deletedUtc, "restored file body");
        SeedEntry(ws, sid, "DIR", origDir, deletedUtc, "inside restored folder", directory: true);
        SeedEntry(ws, sid, "CONFLICT.txt", origConflict, deletedUtc, "conflicting payload");

        var scan = RecycleBinService.Scan(root);
        var ok = scan.Entries.Single(e => e.Name == "ok.txt");
        var dir = scan.Entries.Single(e => e.Name == "dir");
        var conflict = scan.Entries.Single(e => e.Name == "keep.txt");

        var result = await RecycleBinService.RestoreAsync([ok, dir, conflict]);
        Assert.Equal(2, result.Items.Count);
        Assert.Single(result.Errors);
        Assert.Contains("原位置已存在同名项目", result.Errors[0]);
        Assert.True(File.Exists(origFile));
        Assert.Equal("restored file body", File.ReadAllText(origFile));
        Assert.False(File.Exists(ok.InfoPath));
        Assert.False(File.Exists(ok.PayloadPath));
        Assert.True(Directory.Exists(origDir));
        Assert.Equal("inside restored folder", File.ReadAllText(Path.Combine(origDir, "inner.txt")));
        Assert.False(File.Exists(dir.InfoPath));

        // The conflicting record stays in the Recycle Bin untouched.
        Assert.True(File.Exists(conflict.PayloadPath));
        Assert.True(File.Exists(conflict.InfoPath));
        Assert.Equal("existing original", File.ReadAllText(origConflict));

        // Removing the conflict lets the same entry restore cleanly.
        File.Delete(origConflict);
        var retry = await RecycleBinService.RestoreAsync([conflict]);
        Assert.True(retry.Succeeded, string.Join("; ", retry.Errors));
        Assert.Equal("conflicting payload", File.ReadAllText(origConflict));
        Assert.False(File.Exists(conflict.InfoPath));
        Assert.Empty(RecycleBinService.Scan(root).Entries);
    }

    [Fact]
    public async Task DeletePermanently_AndEmpty_RemovePairsWithoutTouchingOtherData()
    {
        using var ws = new TempWorkspace("rb-delete");
        string root = ws.Dir("profile/recyclebin");
        string sid = ws.Dir("profile/recyclebin/SID");
        DateTime deletedUtc = new(2026, 4, 2, 10, 0, 0, DateTimeKind.Utc);
        string keepFile = ws.Write("work/keep.txt", "keep me");
        var file = SeedEntry(ws, sid, "FILE.txt", ws.PathOf("work/deleted.txt"), deletedUtc, "delete me");
        var dir = SeedEntry(ws, sid, "DIR", ws.PathOf("work/folder"), deletedUtc, "nested", directory: true);
        var missing = SeedEntry(ws, sid, "MISSING.txt", ws.PathOf("work/missing.txt"), deletedUtc, createPayload: false);
        var leftover = SeedEntry(ws, sid, "LEFTOVER.txt", ws.PathOf("work/leftover.txt"), deletedUtc, "leftover");

        var scan = RecycleBinService.Scan(root);
        var fileEntry = scan.Entries.Single(e => e.Name == "deleted.txt");
        var dirEntry = scan.Entries.Single(e => e.Name == "folder");
        var missingEntry = scan.Entries.Single(e => e.Name == "missing.txt");
        var result = await RecycleBinService.DeletePermanentlyAsync([fileEntry, dirEntry, missingEntry]);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Equal(3, result.Items.Count);
        Assert.False(File.Exists(file.PayloadPath));
        Assert.False(File.Exists(file.InfoPath));
        Assert.False(Directory.Exists(dir.PayloadPath));
        Assert.False(File.Exists(dir.InfoPath));
        Assert.False(File.Exists(missing.InfoPath));
        Assert.True(File.Exists(leftover.PayloadPath));
        Assert.True(File.Exists(leftover.InfoPath));
        Assert.Equal("keep me", File.ReadAllText(keepFile));

        var empty = await RecycleBinService.EmptyAsync(RecycleBinService.Scan(root).Entries);
        Assert.True(empty.Succeeded, string.Join("; ", empty.Errors));
        Assert.Single(empty.Items);
        Assert.False(File.Exists(leftover.PayloadPath));
        Assert.False(File.Exists(leftover.InfoPath));
        Assert.Empty(RecycleBinService.Scan(root).Entries);
        Assert.Equal("keep me", File.ReadAllText(keepFile));
    }

    [Fact]
    public async Task RealWindows_DeleteToRecycleBin_IsListedAndRestorable_WithCleanup()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var ws = new TempWorkspace("rb-real");
        string file = ws.Write("real/recycled.txt", "real recycle content");
        string normalized = PathUtil.NormalizeOrThrow(file);
        var ops = new FileOperationService();
        var deleted = await ops.DeleteToRecycleBinAsync([file]);
        Assert.True(deleted.Succeeded, string.Join("; ", deleted.Errors));
        Assert.False(File.Exists(file));

        RecycleEntry? entry = null;
        for (int attempt = 0; attempt < 40 && entry is null; attempt++)
        {
            entry = RecycleBinService.List().FirstOrDefault(e =>
                PathUtil.TryNormalize(e.OriginalPath, null, out string original, out _) &&
                string.Equals(original, normalized, StringComparison.OrdinalIgnoreCase));
            if (entry is null) await Task.Delay(100);
        }
        Assert.NotNull(entry);
        try
        {
            Assert.Equal("recycled.txt", entry!.Name);
            Assert.Equal(RecycleEntryStatus.Ready, entry.Status);
            Assert.True(entry.Size > 0);
            var restored = await RecycleBinService.RestoreAsync([entry]);
            Assert.True(restored.Succeeded, string.Join("; ", restored.Errors));
            Assert.True(File.Exists(file));
            Assert.Equal("real recycle content", File.ReadAllText(file));
            Assert.False(File.Exists(entry.InfoPath));
        }
        finally
        {
            // If an assertion failed before restore, remove our isolated record from the real Recycle Bin.
            if (File.Exists(entry!.InfoPath) || File.Exists(entry.PayloadPath) || Directory.Exists(entry.PayloadPath))
                await RecycleBinService.DeletePermanentlyAsync([entry!]);
            if (File.Exists(file)) File.Delete(file);
        }
    }

    [Fact]
    public async Task Store_RecycleView_ListsFiltersSortsGuardsNavigatesAndShowsPropertiesAndPreview()
    {
        using var ws = new TempWorkspace("rb-store");
        string root = ws.Dir("profile/recyclebin");
        string sid = ws.Dir("profile/recyclebin/SID");
        DateTime oldUtc = new(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc);
        DateTime newUtc = new(2026, 5, 2, 9, 0, 0, DateTimeKind.Utc);
        string origAlpha = ws.PathOf("work/alpha.txt");
        string origBeta = ws.PathOf("notes/sub/beta.md");
        SeedEntry(ws, sid, "ALPHA.txt", origAlpha, oldUtc, "preview recycled body");
        SeedEntry(ws, sid, "BETA.md", origBeta, newUtc, "# beta recycled");

        using var store = await OpenRecycleStoreAsync(ws, root);
        Assert.True(store.IsRecycleView);
        Assert.Equal("", store.CurrentFolder);
        Assert.Equal(2, store.RecycleCount);
        Assert.Equal("回收站", store.ActiveTabModel.Title);
        Assert.Equal("trash", store.ActiveTabModel.IconKey);
        Assert.Contains("回收站", store.ActiveTabModel.PathHint);
        Assert.True(store.CanGoUp);

        var rows = store.Listing.Peek().Entries;
        Assert.Equal(["alpha.txt", "beta.md"], rows.Select(r => r.Name).ToArray());
        Assert.All(rows, r => Assert.StartsWith("awaf://recycle/", r.Path));
        Assert.Equal("alpha.txt", store.SelectedEntries().Single().Name);
        Assert.Equal(origAlpha, store.RecycleEntryForPath(rows[0].Path)!.OriginalPath);
        Assert.Same(rows[0], store.Listing.Peek().AllEntries.Single(e => e.Path == rows[0].Path));

        await TempWorkspace.WaitAsync(() => !store.Preview.Peek().Loading && store.Preview.Peek().Data?.Name == "alpha.txt");
        Assert.Contains("preview recycled body", store.Preview.Peek().Data!.Text);

        // Filter matches name or original path.
        store.SetFilter("notes");
        Assert.Equal(["beta.md"], store.Listing.Peek().Entries.Select(e => e.Name).ToArray());
        store.ClearFilter();
        Assert.Equal(2, store.Listing.Peek().Entries.Count);

        // Sorting maps Modified -> deletion time, Type -> original path.
        store.SetSort(SortColumn.Modified, descending: true);
        Assert.Equal(["beta.md", "alpha.txt"], store.Listing.Peek().Entries.Select(e => e.Name).ToArray());
        store.SetSort(SortColumn.Type, descending: false);
        Assert.Equal(["beta.md", "alpha.txt"], store.Listing.Peek().Entries.Select(e => e.Name).ToArray());
        store.SetSort(SortColumn.Type, descending: true);
        Assert.Equal(["alpha.txt", "beta.md"], store.Listing.Peek().Entries.Select(e => e.Name).ToArray());
        store.SetSort(SortColumn.Size, descending: true);
        Assert.Equal(["alpha.txt", "beta.md"], store.Listing.Peek().Entries.Select(e => e.Name).ToArray());

        // All list modes render; Columns degrades to Details with a notice.
        foreach (var mode in new[] { ViewMode.Icons, ViewMode.List, ViewMode.Photos, ViewMode.Details })
        {
            store.SetViewMode(mode);
            Assert.Equal(mode, store.ViewMode.Peek());
        }
        store.SetViewMode(ViewMode.Columns);
        Assert.Equal(ViewMode.Details, store.ViewMode.Peek());
        Assert.Contains("回收站视图", store.Notice.Peek()!.Text);

        // Mutating actions are guarded like virtual views.
        string[] before = store.RecycleListing.Peek()!.Entries.Select(e => e.PayloadPath).ToArray();
        store.PromptNewFolder();
        Assert.Null(store.Dialog.Peek());
        Assert.Contains("回收站", store.Notice.Peek()!.Text);
        store.PromptNewFile();
        Assert.Null(store.Dialog.Peek());
        store.PromptRename();
        Assert.Null(store.Dialog.Peek());
        store.CopySelection(false);
        Assert.Null(store.Clipboard);
        _ = store.PasteAsync();
        Assert.Null(store.Clipboard);
        store.TogglePinCurrentFolder();
        store.BeginEditAddress();
        Assert.False(store.AddressEditing.Peek());
        store.OpenInTerminal();
        Assert.Contains("虚拟位置", store.Notice.Peek()!.Text);
        Assert.False(store.CanUndo);
        Assert.Equal(before, store.RecycleListing.Peek()!.Entries.Select(e => e.PayloadPath).ToArray());

        // Properties dialog uses the Recycle Bin record.
        var betaRow = store.Listing.Peek().Entries.Single(e => e.Name == "beta.md");
        Assert.True(store.SelectPath(betaRow.Path));
        store.ShowProperties(store.SelectedEntries().Single());
        var dialog = store.Dialog.Peek();
        Assert.Equal(DialogKind.Properties, dialog?.Kind);
        Assert.NotNull(dialog?.PropertyRecycleEntry);
        Assert.Equal(origBeta, dialog!.PropertyRecycleEntry!.OriginalPath);
        Assert.Null(store.HashState.Peek());
        store.CloseDialog();

        // Up returns Home; Back restores the Recycle Bin virtual tab.
        await store.NavigateUpAsync();
        await TempWorkspace.WaitAsync(() => store.IsHome);
        Assert.True(store.IsHome);
        await store.GoBackAsync();
        await TempWorkspace.WaitAsync(() => store.IsRecycleView && store.RecycleListing.Peek() is { Loading: false } && store.Listing.Peek().Entries.Count == 2);
        Assert.True(store.IsRecycleView);
        Assert.Equal(2, store.Listing.Peek().Entries.Count);

        // Restore moves the selected project back to its original location.
        Assert.True(store.SelectPath(store.Listing.Peek().Entries.Single(e => e.Name == "alpha.txt").Path));
        Assert.True(await store.RestoreSelectedRecycleAsync());
        Assert.True(File.Exists(origAlpha));
        Assert.Equal("preview recycled body", File.ReadAllText(origAlpha));
        Assert.Single(store.RecycleListing.Peek()!.Entries);
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()?.Kind);
        Assert.Contains("还原", store.Notice.Peek()!.Text);
        Assert.False(store.CanUndo);
    }

    [Fact]
    public async Task Store_RecycleRestoreConflict_ReportsFriendlyErrorAndKeepsEntry()
    {
        using var ws = new TempWorkspace("rb-conflict");
        string root = ws.Dir("profile/recyclebin");
        string sid = ws.Dir("profile/recyclebin/SID");
        string original = ws.Write("work/existing.txt", "existing content");
        var seed = SeedEntry(ws, sid, "CONFLICT.txt", original, DateTime.UtcNow, "recycled conflicting content");
        using var store = await OpenRecycleStoreAsync(ws, root);
        Assert.Single(store.Listing.Peek().Entries);

        bool ok = await store.RestoreSelectedRecycleAsync();
        Assert.False(ok);
        Assert.Equal(NoticeKind.Warning, store.Notice.Peek()?.Kind);
        Assert.Contains("原位置已存在同名项目", store.Notice.Peek()!.Text);
        Assert.Equal("existing content", File.ReadAllText(original));
        Assert.True(File.Exists(seed.PayloadPath));
        Assert.True(File.Exists(seed.InfoPath));
        Assert.Single(store.RecycleListing.Peek()!.Entries);
    }

    [Fact]
    public async Task Store_DeleteConfirmAndEmptyConfirm_DeletePairsWithoutUndo()
    {
        using var ws = new TempWorkspace("rb-actions");
        string root = ws.Dir("profile/recyclebin");
        string sid = ws.Dir("profile/recyclebin/SID");
        DateTime deletedUtc = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var first = SeedEntry(ws, sid, "FIRST.txt", ws.PathOf("work/first.txt"), deletedUtc, "first");
        var second = SeedEntry(ws, sid, "SECOND.txt", ws.PathOf("work/second.txt"), deletedUtc.AddMinutes(1), "second");
        using var store = await OpenRecycleStoreAsync(ws, root);
        Assert.Equal(2, store.RecycleListing.Peek()!.Entries.Count);

        // Default name sort selects first.txt.
        store.DeleteSelectedRecyclePermanently();
        var dialog = store.Dialog.Peek();
        Assert.Equal(DialogKind.Confirm, dialog?.Kind);
        Assert.Equal("永久删除", dialog?.Title);
        Assert.True(dialog?.Danger);
        Assert.DoesNotContain("second.txt", dialog!.Message);
        await store.SubmitDialogAsync("");
        await TempWorkspace.WaitAsync(() => store.RecycleListing.Peek() is { Loading: false, Entries.Count: 1 });
        Assert.Null(store.Dialog.Peek());
        Assert.False(File.Exists(first.PayloadPath));
        Assert.False(File.Exists(first.InfoPath));
        Assert.True(File.Exists(second.PayloadPath));
        Assert.True(File.Exists(second.InfoPath));
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()?.Kind);
        Assert.Contains("永久删除", store.Notice.Peek()!.Text);
        Assert.False(store.CanUndo);

        store.EmptyRecycleBin();
        dialog = store.Dialog.Peek();
        Assert.Equal(DialogKind.Confirm, dialog?.Kind);
        Assert.Equal("清空回收站", dialog?.Title);
        Assert.Equal("清空回收站", dialog?.ConfirmLabel);
        Assert.True(dialog?.Danger);
        await store.SubmitDialogAsync("");
        await TempWorkspace.WaitAsync(() => store.RecycleListing.Peek() is { Loading: false, Entries.Count: 0 } && store.Listing.Peek().Entries.Count == 0);
        Assert.False(File.Exists(second.PayloadPath));
        Assert.False(File.Exists(second.InfoPath));
        Assert.Equal(NoticeKind.Success, store.Notice.Peek()?.Kind);
        Assert.Contains("清空回收站", store.Notice.Peek()!.Text);
        Assert.False(store.CanUndo);
        Assert.Empty(RecycleBinService.Scan(root).Entries);

        // Emptying again is a friendly no-op.
        store.EmptyRecycleBin();
        Assert.Null(store.Dialog.Peek());
        Assert.Contains("空的", store.Notice.Peek()!.Text);
    }

    [Fact]
    public async Task Store_RecycleTab_SurvivesPersistAndSessionRestore()
    {
        using var ws = new TempWorkspace("rb-session");
        string root = ws.Dir("profile/recyclebin");
        string sid = ws.Dir("profile/recyclebin/SID");
        string settingsPath = ws.PathOf("profile/settings.json");
        SeedEntry(ws, sid, "SESSION.txt", ws.PathOf("work/session.txt"), DateTime.UtcNow, "session payload");

        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        using (var store = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false, recycleBinRootOverride: root))
        {
            Assert.True(await store.NavigateAsync(Locations.Recycle));
            await TempWorkspace.WaitAsync(() => store.IsRecycleView && store.RecycleListing.Peek() is { Loading: false } && store.RecycleListing.Peek()!.Entries.Count == 1);
            Assert.Equal(Locations.Recycle, store.ActiveTabModel.Location);
        }
        var saved = SettingsStore.Load(settingsPath);
        Assert.Equal(Locations.Recycle, saved.Tabs.Single().Path);

        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        using var reopened = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: true, autoLoad: false, recycleBinRootOverride: root);
        Assert.True(reopened.IsRecycleView);
        Assert.Equal("回收站", reopened.ActiveTabModel.Title);
        Assert.Equal("trash", reopened.ActiveTabModel.IconKey);
    }

    [Fact]
    public void Palette_ExposesRecycleBinCommands()
    {
        using var ws = new TempWorkspace("rb-palette");
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        var all = store.BuildPaletteItems("");
        Assert.Contains(all, i => i.Id == "cmd-open-recycle" && i.Title.Contains("回收站"));
        Assert.Contains(all, i => i.Id == "cmd-recycle-restore" && i.Title.Contains("还原"));
        Assert.Contains(all, i => i.Id == "cmd-recycle-empty" && i.Title.Contains("清空回收站"));
        Assert.Contains(all, i => i.Id == "cmd-recycle-delete" && i.Title.Contains("永久删除"));
        Assert.Contains(store.BuildPaletteItems("回收站"), i => i.Id == "cmd-open-recycle");
        _ = ws;
    }

    [Fact]
    public async Task HeadlessUi_RecycleView_RendersBannerColumnsActionsAndConfirms()
    {
        using var ws = new TempWorkspace("rb-ui");
        string root = ws.Dir("profile/recyclebin");
        string sid = ws.Dir("profile/recyclebin/SID");
        DateTime deletedUtc = new(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);
        string origAlpha = ws.PathOf("work/alpha.txt");
        var alpha = SeedEntry(ws, sid, "ALPHA.txt", origAlpha, deletedUtc, "alpha body");
        var beta = SeedEntry(ws, sid, "BETA.txt", ws.PathOf("work/beta.txt"), deletedUtc.AddMinutes(1), "beta body");
        var gamma = SeedEntry(ws, sid, "GAMMA.txt", ws.PathOf("work/gamma.txt"), deletedUtc.AddMinutes(2), "gamma body");

        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        using var store = new AwafStore(
            persist: false,
            restoreSession: false,
            autoLoad: false,
            recycleBinRootOverride: root);
        using var app = HeadlessApp.Start(store);
        Assert.True(app.Navigate(Locations.Recycle));
        app.Pump(4);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);

        Assert.NotNull(app.FindById("nav-recycle-bin"));
        Assert.Contains("is-active", app.RequireById("nav-recycle-bin").Classes);
        Assert.Equal("回收站", store.ActiveTabModel.Title);
        foreach (string id in new[] { "recycle-banner", "recycle-banner-title", "recycle-banner-sub", "recycle-crumbs", "recycle-restore-btn", "recycle-delete-btn", "recycle-empty-btn", "recycle-refresh-btn", "row-0", "row-1", "row-2" })
            Assert.NotNull(app.FindById(id));
        Assert.Contains(app.Descendants(), e => e.Classes.Contains("file-head") && e.Classes.Contains("is-recycle"));
        Assert.Contains(app.Descendants(), e => e.Classes.Contains("recycle-origin"));
        Assert.Contains("is-recycle", app.RequireById("row-0").Classes);
        Assert.DoesNotContain("disabled", app.RequireById("recycle-restore-btn").Classes);
        Assert.DoesNotContain("disabled", app.RequireById("recycle-delete-btn").Classes);
        Assert.DoesNotContain("disabled", app.RequireById("recycle-empty-btn").Classes);
        foreach (string id in new[] { "tb-new-folder", "tb-cut", "tb-copy", "tb-paste", "tb-rename", "view-columns" })
            Assert.Contains("disabled", app.RequireById(id).Classes);

        // Address editing is locked with a friendly notice.
        app.Click(app.RequireById("address-edit"));
        app.Pump(3);
        Assert.False(store.AddressEditing.Peek());
        Assert.Contains("虚拟位置", store.Notice.Peek()!.Text);

        // Every supported view and both themes render without diagnostics.
        foreach (var mode in new[] { ViewMode.Icons, ViewMode.List, ViewMode.Photos, ViewMode.Details })
        {
            store.SetViewMode(mode);
            app.Pump(4);
            Assert.Equal(0, app.ErrorCount);
            Assert.Equal(0, app.WarningCount);
            if (mode == ViewMode.Icons) Assert.NotNull(app.FindById("icon-0"));
            if (mode == ViewMode.List) Assert.NotNull(app.FindById("list-item-0"));
            if (mode == ViewMode.Photos) Assert.NotNull(app.FindById("photo-0"));
            if (mode == ViewMode.Details) Assert.NotNull(app.FindById("row-0"));
        }
        store.SetLight(true);
        app.Pump(4);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        store.SetLight(false);
        app.Pump(3);

        // Context menu exposes restore/permanent-delete/properties for Recycle Bin entries.
        app.RightClick(app.RequireById("row-0"));
        app.Pump(3);
        Assert.NotNull(app.FindById("ctx-recycle-restore"));
        Assert.NotNull(app.FindById("ctx-recycle-delete-perm"));
        Assert.NotNull(app.FindById("ctx-properties"));
        app.Click(app.RequireById("ctx-properties"));
        app.Pump(3);
        Assert.Equal(DialogKind.Properties, store.Dialog.Peek()?.Kind);
        Assert.NotNull(store.Dialog.Peek()?.PropertyRecycleEntry);
        Assert.NotNull(app.FindById("prop-recycle-restore"));
        Assert.NotNull(app.FindById("prop-recycle-copy-path"));
        app.Click(app.RequireById("dialog-close"));
        app.Pump(3);
        Assert.Null(store.Dialog.Peek());

        // Restore selected (alpha) from the banner action.
        Assert.True(store.SelectPath(store.Listing.Peek().Entries.Single(e => e.Name == "alpha.txt").Path));
        app.Pump(2);
        app.Click(app.RequireById("recycle-restore-btn"));
        Assert.True(app.WaitUntil(() => store.RecycleListing.Peek() is { Loading: false, Entries.Count: 2 } && File.Exists(origAlpha), 8000));
        Assert.Equal("alpha body", File.ReadAllText(origAlpha));
        Assert.False(File.Exists(alpha.InfoPath));
        app.Pump(4);
        Assert.Equal(0, app.ErrorCount);

        // Permanent delete selected via confirm dialog (beta is now first row).
        var betaRow = app.RequireById("row-0");
        Assert.True(store.SelectPath(store.Listing.Peek().Entries.Single(e => e.Name == "beta.txt").Path));
        app.Pump(2);
        app.Click(app.RequireById("recycle-delete-btn"));
        app.Pump(3);
        Assert.Equal(DialogKind.Confirm, store.Dialog.Peek()?.Kind);
        Assert.NotNull(app.FindById("dialog-confirm"));
        app.Click(app.RequireById("dialog-confirm"));
        Assert.True(app.WaitUntil(() => store.RecycleListing.Peek() is { Loading: false, Entries.Count: 1 } && !File.Exists(beta.PayloadPath), 8000));
        app.Pump(4);
        Assert.False(store.CanUndo);
        Assert.Equal(0, app.ErrorCount);

        // Empty Recycle Bin via confirm dialog removes the remaining record.
        app.Click(app.RequireById("recycle-empty-btn"));
        app.Pump(3);
        var confirm = store.Dialog.Peek();
        Assert.Equal(DialogKind.Confirm, confirm?.Kind);
        Assert.Equal("清空回收站", confirm?.Title);
        app.Click(app.RequireById("dialog-confirm"));
        Assert.True(app.WaitUntil(() => store.RecycleListing.Peek() is { Loading: false, Entries.Count: 0 } && !File.Exists(gamma.PayloadPath) && !File.Exists(gamma.InfoPath), 8000));
        app.Pump(4);
        Assert.Empty(RecycleBinService.Scan(root).Entries);
        Assert.Contains("disabled", app.RequireById("recycle-empty-btn").Classes);
        Assert.Contains("disabled", app.RequireById("recycle-restore-btn").Classes);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        Assert.False(store.CanUndo);

        // Home exposes the Recycle Bin tile and navigates back into the virtual folder.
        Assert.True(app.Navigate(Locations.Home));
        app.Pump(4);
        Assert.NotNull(app.FindById("home-recycle-bin"));
        Assert.NotNull(app.FindById("nav-recycle-bin"));
        app.Click(app.RequireById("home-recycle-bin"));
        Assert.True(app.WaitUntil(() => store.IsRecycleView && store.RecycleListing.Peek() is { Loading: false }, 8000));
        app.Pump(4);
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
        _ = betaRow;
    }
}
