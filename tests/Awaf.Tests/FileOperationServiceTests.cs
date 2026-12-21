using Awaf.Core;

namespace Awaf.Tests;

public sealed class FileOperationServiceTests
{
    [Fact]
    public async Task CreateFolderAndFile_ValidateNamesAndConflicts()
    {
        using var ws = new TempWorkspace("create");
        var ops = new FileOperationService();

        var folder = await ops.CreateFolderAsync(ws.Root, "New Folder");
        Assert.True(folder.Succeeded);
        string dir = folder.Items[0].Destination;
        Assert.True(Directory.Exists(dir));

        var duplicate = await ops.CreateFolderAsync(ws.Root, "New Folder");
        Assert.False(duplicate.Succeeded);
        Assert.Contains("同名", duplicate.Errors[0]);

        var invalid = await ops.CreateFolderAsync(ws.Root, "bad/name");
        Assert.False(invalid.Succeeded);

        var file = await ops.CreateFileAsync(ws.Root, "notes.md");
        Assert.True(file.Succeeded);
        Assert.True(File.Exists(file.Items[0].Destination));
        Assert.Equal(0, new FileInfo(file.Items[0].Destination).Length);

        var reserved = await ops.CreateFileAsync(ws.Root, "CON.txt");
        Assert.False(reserved.Succeeded);

        var missingParent = await ops.CreateFileAsync(ws.PathOf("nope"), "a.txt");
        Assert.False(missingParent.Succeeded);
    }

    [Fact]
    public async Task Rename_SupportsCaseOnlyRenameAndRejectsDuplicates()
    {
        using var ws = new TempWorkspace("rename");
        ws.Write("alpha.txt", "a");
        ws.Write("beta.txt", "b");
        var ops = new FileOperationService();

        var ok = await ops.RenameAsync(ws.PathOf("alpha.txt"), "gamma.txt");
        Assert.True(ok.Succeeded);
        Assert.False(File.Exists(ws.PathOf("alpha.txt")));
        Assert.True(File.Exists(ws.PathOf("gamma.txt")));

        var duplicate = await ops.RenameAsync(ws.PathOf("gamma.txt"), "beta.txt");
        Assert.False(duplicate.Succeeded);
        Assert.True(File.Exists(ws.PathOf("gamma.txt")));

        if (OperatingSystem.IsWindows())
        {
            var caseOnly = await ops.RenameAsync(ws.PathOf("gamma.txt"), "GAMMA.txt");
            Assert.True(caseOnly.Succeeded);
            Assert.Equal("GAMMA.txt", new FileInfo(ws.PathOf("GAMMA.txt")).Name);
        }

        var same = await ops.RenameAsync(ws.PathOf("beta.txt"), "beta.txt");
        Assert.True(same.Succeeded);
    }

    [Fact]
    public async Task CopyFolder_IsRecursive_AndAutoRenamesConflicts()
    {
        using var ws = new TempWorkspace("copy");
        ws.Write("Source/a.txt", "alpha");
        ws.Write("Source/Sub/b.txt", "beta");
        string dest = ws.Dir("Dest");
        var ops = new FileOperationService();
        var progress = new List<FileOperationProgress>();

        var first = await ops.CopyAsync([ws.PathOf("Source")], dest, new InlineProgress(progress.Add));
        Assert.True(first.Succeeded, string.Join("; ", first.Errors));
        Assert.Single(first.Items);
        Assert.Equal(Path.Combine(dest, "Source"), first.Items[0].Destination);
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(dest, "Source", "a.txt")));
        Assert.Equal("beta", File.ReadAllText(Path.Combine(dest, "Source", "Sub", "b.txt")));
        Assert.NotEmpty(progress);
        Assert.Equal(progress[^1].Total, progress[^1].Completed);
        Assert.Equal(progress[^1].BytesTotal, progress[^1].BytesDone);
        Assert.True(progress[^1].BytesTotal > 0);

        var second = await ops.CopyAsync([ws.PathOf("Source")], dest);
        Assert.True(second.Succeeded);
        Assert.Equal(Path.Combine(dest, "Source - Copy"), second.Items[0].Destination);
        Assert.True(File.Exists(Path.Combine(dest, "Source - Copy", "Sub", "b.txt")));
    }

    [Fact]
    public async Task Copy_RejectsDestinationInsideSource()
    {
        using var ws = new TempWorkspace("copy-self");
        string source = ws.Dir("Tree/Inner");
        ws.Write("Tree/file.txt");
        var ops = new FileOperationService();
        var result = await ops.CopyAsync([ws.PathOf("Tree")], source);
        Assert.False(result.Succeeded);
        Assert.Contains("自身", result.Errors[0]);
    }

    [Fact]
    public async Task Copy_WithCanceledToken_IsCanceled()
    {
        using var ws = new TempWorkspace("copy-cancel");
        ws.Write("a.txt", "a");
        string dest = ws.Dir("dest");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var ops = new FileOperationService();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ops.CopyAsync([ws.PathOf("a.txt")], dest, ct: cts.Token));
    }

    [Fact]
    public async Task Move_ResolvesConflictsAndSkipsSameFolder()
    {
        using var ws = new TempWorkspace("move");
        ws.Write("a.txt", "new");
        ws.Write("Dest/a.txt", "old");
        var ops = new FileOperationService();

        var sameDir = await ops.MoveAsync([ws.PathOf("a.txt")], ws.Root);
        Assert.True(sameDir.Succeeded);
        Assert.Empty(sameDir.Items);
        Assert.True(File.Exists(ws.PathOf("a.txt")));

        var moved = await ops.MoveAsync([ws.PathOf("a.txt")], ws.PathOf("Dest"));
        Assert.True(moved.Succeeded);
        Assert.False(File.Exists(ws.PathOf("a.txt")));
        Assert.Equal(Path.Combine(ws.PathOf("Dest"), "a (2).txt"), moved.Items[0].Destination);
        Assert.Equal("old", File.ReadAllText(ws.PathOf("Dest/a.txt")));
        Assert.Equal("new", File.ReadAllText(ws.PathOf("Dest/a (2).txt")));

        var intoSelf = await ops.MoveAsync([ws.PathOf("Dest")], ws.PathOf("Dest"));
        Assert.False(intoSelf.Succeeded);
    }

    [Fact]
    public async Task DeletePermanent_ClearsReadOnlyAndRemovesNestedFolder()
    {
        using var ws = new TempWorkspace("delete");
        string root = ws.Dir("Trash");
        ws.Write("Trash/nested/file.txt", "bye");
        string locked = ws.Write("Trash/locked.txt", "locked");
        File.SetAttributes(locked, FileAttributes.ReadOnly | FileAttributes.Hidden);
        var ops = new FileOperationService();

        var result = await ops.DeletePermanentAsync([root]);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.False(Directory.Exists(root));
        Assert.Single(result.Items);
    }

    [Fact]
    public void FileNameValidator_RejectsReservedAndInvalidNames()
    {
        Assert.True(FileNameValidator.TryValidate("report 2026.md", out _));
        Assert.True(FileNameValidator.TryValidate("新建文件夹", out _));
        Assert.False(FileNameValidator.TryValidate("", out _));
        Assert.False(FileNameValidator.TryValidate("..", out _));
        Assert.False(FileNameValidator.TryValidate("bad:name", out _));
        Assert.False(FileNameValidator.TryValidate("trailing.", out _));
        Assert.False(FileNameValidator.TryValidate("trailing ", out _));
        Assert.False(FileNameValidator.TryValidate("NUL", out _));
        Assert.False(FileNameValidator.TryValidate("com1.txt", out _));
    }

    [Fact]
    public async Task RenameBatch_AppliesTemplateTokensAndKeepsOriginalExtensions()
    {
        using var ws = new TempWorkspace("batch-rename");
        ws.Write("alpha.txt", "alpha");
        ws.Write("beta.txt", "beta");
        ws.Write("Folder/keep.txt", "kept");
        var ops = new FileOperationService();

        var result = await ops.RenameBatchAsync([ws.PathOf("alpha.txt"), ws.PathOf("beta.txt"), ws.PathOf("Folder")], "Item_{nn}");
        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.Equal(3, result.Items.Count);
        Assert.True(File.Exists(ws.PathOf("Item_01.txt")));
        Assert.True(File.Exists(ws.PathOf("Item_02.txt")));
        Assert.True(Directory.Exists(ws.PathOf("Item_03")));
        Assert.True(File.Exists(ws.PathOf("Item_03/keep.txt")));
        Assert.Equal("alpha", File.ReadAllText(ws.PathOf("Item_01.txt")));
        Assert.Equal("kept", File.ReadAllText(ws.PathOf("Item_03/keep.txt")));
        Assert.False(File.Exists(ws.PathOf("alpha.txt")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(ws.Root, ".awaf-batch-*"));
    }

    [Fact]
    public async Task RenameBatch_SupportsExplicitExtensionTokenAndReordering()
    {
        using var ws = new TempWorkspace("batch-ext");
        ws.Write("alpha.txt", "a");
        ws.Write("beta.md", "b");
        var ops = new FileOperationService();
        var result = await ops.RenameBatchAsync([ws.PathOf("alpha.txt"), ws.PathOf("beta.md")], "{nn}_{name}.{ext}");
        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        Assert.True(File.Exists(ws.PathOf("01_alpha.txt")));
        Assert.True(File.Exists(ws.PathOf("02_beta.md")));

        // Swap-style template: names and extensions both change without temporary-name collisions.
        var reorder = await ops.RenameBatchAsync([ws.PathOf("01_alpha.txt"), ws.PathOf("02_beta.md")], "{ext}-{name}.{ext}");
        Assert.True(reorder.Succeeded, string.Join("; ", reorder.Errors));
        Assert.True(File.Exists(ws.PathOf("txt-01_alpha.txt")));
        Assert.True(File.Exists(ws.PathOf("md-02_beta.md")));
    }

    [Fact]
    public async Task RenameBatch_RejectsInvalidTemplatesAndCollisions_WithoutMovingAnything()
    {
        using var ws = new TempWorkspace("batch-conflict");
        ws.Write("a.txt", "a");
        ws.Write("b.txt", "b");
        ws.Write("New_2.txt", "existing");
        var ops = new FileOperationService();
        string[] paths = [ws.PathOf("a.txt"), ws.PathOf("b.txt")];

        var noToken = await ops.RenameBatchAsync(paths, "static");
        Assert.False(noToken.Succeeded);
        Assert.Contains("模板", noToken.Errors[0]);

        var badToken = await ops.RenameBatchAsync(paths, "{name}_{x}");
        Assert.False(badToken.Succeeded);
        Assert.Contains("{x}", badToken.Errors[0]);

        var unclosed = await ops.RenameBatchAsync(paths, "{name_{n}");
        Assert.False(unclosed.Succeeded);

        var invalidName = await ops.RenameBatchAsync(paths, "{name}_:");
        Assert.False(invalidName.Succeeded);
        Assert.Contains("无效名称", invalidName.Errors[0]);

        var collision = await ops.RenameBatchAsync(paths, "New_{n}");
        Assert.False(collision.Succeeded);
        Assert.Contains("已存在", collision.Errors[0]);
        Assert.True(File.Exists(ws.PathOf("a.txt")));
        Assert.True(File.Exists(ws.PathOf("b.txt")));
        Assert.Equal("existing", File.ReadAllText(ws.PathOf("New_2.txt")));
        Assert.False(File.Exists(ws.PathOf("New_1.txt")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(ws.Root, ".awaf-batch-*"));
    }

    sealed class InlineProgress(Action<FileOperationProgress> report) : IProgress<FileOperationProgress>
    {
        public void Report(FileOperationProgress value) => report(value);
    }
}
