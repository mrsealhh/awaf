using Awaf.Core;

namespace Awaf.Tests;

public sealed class IndexPruneIntegrationTests
{
    static UsnRecord Usn(
        ulong frn,
        ulong parent,
        string name,
        uint attrs = 0,
        uint reason = 0)
    {
        long fileTime = new DateTime(2025, 2, 3, 4, 5, 6, DateTimeKind.Utc).ToFileTimeUtc();
        return new UsnRecord(frn, parent, 0, fileTime, reason, 0, 0, attrs, 2, 0, name);
    }

    [Fact]
    public void Build_PrunesConfiguredDirectoryContents_ButKeepsDirectoryEntries()
    {
        using var ws = new TempWorkspace("prune-build");
        string root = ws.Dir("root");
        ws.Write("root/node_modules/x.js", "x");
        ws.Write("root/node_modules/nested/y.js", "y");
        ws.Write("root/.git/config", "cfg");
        ws.Write("root/src/app.csproj", "<Project />");
        ws.Write("root/src/program.cs", "code");
        ws.Write("root/src/bin/Debug/app.dll", "dll");
        ws.Write("root/src/obj/temp.tmp", "tmp");
        ws.Write("root/user/bin/tool.txt", "tool");
        ws.Write("root/normal/keep.txt", "keep");

        using var index = FilenameIndex.Build(root);
        string sep = Path.DirectorySeparatorChar.ToString();

        Assert.Contains(index.Entries, e => e.IsDirectory && e.Name == "node_modules" && e.RelativeFolder == "");
        Assert.Contains(index.Entries, e => e.IsDirectory && e.Name == ".git" && e.RelativeFolder == "");
        Assert.Contains(index.Entries, e => e.IsDirectory && e.Name == "bin" && e.RelativeFolder == "src");
        Assert.Contains(index.Entries, e => e.IsDirectory && e.Name == "obj" && e.RelativeFolder == "src");
        Assert.Contains(index.Entries, e => e.IsDirectory && e.Name == "bin" && e.RelativeFolder == "user");

        Assert.DoesNotContain(index.Entries, e => e.Name == "x.js");
        Assert.DoesNotContain(index.Entries, e => e.Name == "y.js");
        Assert.DoesNotContain(index.Entries, e => e.Name == "config");
        Assert.DoesNotContain(index.Entries, e => e.Name == "app.dll");
        Assert.DoesNotContain(index.Entries, e => e.Name == "temp.tmp");

        Assert.Contains(index.Entries, e => e.Name == "program.cs" && e.RelativeFolder == "src");
        Assert.Contains(index.Entries, e => e.Name == "tool.txt" && e.RelativeFolder == $"user{sep}bin");
        Assert.Contains(index.Entries, e => e.Name == "keep.txt" && e.RelativeFolder == "normal");
    }

    [Fact]
    public void RescanDirectories_DoesNotReindexPrunedContents()
    {
        using var ws = new TempWorkspace("prune-rescan");
        string root = ws.Dir("root");
        ws.Write("root/node_modules/old.js", "old");
        ws.Write("root/normal/a.txt", "a");
        ws.Write("root/src/app.csproj", "<Project />");
        ws.Write("root/src/bin/old.dll", "old");

        using var original = FilenameIndex.Build(root);
        Assert.DoesNotContain(original.Entries, e => e.Name == "old.js");
        Assert.DoesNotContain(original.Entries, e => e.Name == "old.dll");

        ws.Write("root/node_modules/new.js", "new");
        ws.Write("root/src/bin/new.dll", "new");
        ws.Write("root/normal/b.txt", "b");
        string sep = Path.DirectorySeparatorChar.ToString();

        using var updated = original.RescanDirectories(
        [
            "node_modules",
            $"node_modules{sep}new.js",
            "src",
            $"src{sep}bin",
            "normal",
        ]);
        Assert.DoesNotContain(updated.Entries, e => e.Name == "new.js");
        Assert.DoesNotContain(updated.Entries, e => e.Name == "new.dll");
        Assert.Contains(updated.Entries, e => e.IsDirectory && e.Name == "node_modules" && e.RelativeFolder == "");
        Assert.Contains(updated.Entries, e => e.IsDirectory && e.Name == "bin" && e.RelativeFolder == "src");
        Assert.Contains(updated.Entries, e => e.Name == "a.txt" && e.RelativeFolder == "normal");
        Assert.Contains(updated.Entries, e => e.Name == "b.txt" && e.RelativeFolder == "normal");

        ws.Write("root/node_modules/third.js", "third");
        using var again = updated.RescanDirectories([$"node_modules{sep}third.js"]);
        Assert.DoesNotContain(again.Entries, e => e.Name == "third.js");
        Assert.Contains(again.Entries, e => e.IsDirectory && e.Name == "node_modules");
    }

    [Fact]
    public void Build_RootNamedLikePrunedDirectory_IsStillIndexed()
    {
        using var ws = new TempWorkspace("prune-root-name");
        string root = ws.Dir("node_modules");
        ws.Write("node_modules/keep.txt", "keep");
        ws.Write("node_modules/inner/file.txt", "file");
        ws.Write("node_modules/inner/node_modules/deep.txt", "deep");
        ws.Write("node_modules/inner/obj/deep2.txt", "deep2");

        using var index = FilenameIndex.Build(root);
        string sep = Path.DirectorySeparatorChar.ToString();
        Assert.Contains(index.Entries, e => e.Name == "keep.txt" && e.RelativeFolder == "");
        Assert.Contains(index.Entries, e => e.Name == "file.txt" && e.RelativeFolder == "inner");
        Assert.Contains(index.Entries, e => e.IsDirectory && e.Name == "node_modules" && e.RelativeFolder == "inner");
        Assert.DoesNotContain(index.Entries, e => e.Name == "deep.txt");
        // A nested "obj" directory without a sibling project file is not pruned.
        Assert.Contains(index.Entries, e => e.Name == "deep2.txt" && e.RelativeFolder == $"inner{sep}obj");
    }

    [Fact]
    public void Build_ReadsCustomPruneRulesFromEnvironment_AndRestoresVariable()
    {
        string? previous = Environment.GetEnvironmentVariable(IndexPruneRules.EnvironmentVariable);
        using var ws = new TempWorkspace("prune-env");
        string root = ws.Dir("root");
        ws.Write("root/custom/secret.txt", "s");
        ws.Write("root/keep.txt", "k");
        ws.Write("root/node_modules/skip.js", "j");
        try
        {
            Environment.SetEnvironmentVariable(IndexPruneRules.EnvironmentVariable, "+custom");
            using var index = FilenameIndex.Build(root);
            Assert.Contains(index.Entries, e => e.IsDirectory && e.Name == "custom" && e.RelativeFolder == "");
            Assert.DoesNotContain(index.Entries, e => e.Name == "secret.txt");
            Assert.DoesNotContain(index.Entries, e => e.Name == "skip.js");
            Assert.Contains(index.Entries, e => e.Name == "keep.txt");
        }
        finally
        {
            Environment.SetEnvironmentVariable(IndexPruneRules.EnvironmentVariable, previous);
        }
    }

    [Fact]
    public void MftBuild_PrunesDescendants_ButKeepsPrunedDirectoryAndNormalEntries()
    {
        using var ws = new TempWorkspace("prune-mft");
        string root = ws.Dir("root");
        ws.Write("root/src/app.csproj", "<Project />");

        var records = new List<UsnRecord>
        {
            Usn(5, 5, ".", attrs: (uint)(FileAttributes.Directory)),
            Usn(100, 5, "node_modules", attrs: (uint)FileAttributes.Directory),
            Usn(101, 100, "x.js"),
            Usn(102, 5, "src", attrs: (uint)FileAttributes.Directory),
            Usn(103, 102, "app.csproj"),
            Usn(104, 102, "bin", attrs: (uint)FileAttributes.Directory),
            Usn(105, 104, "out.dll"),
            Usn(106, 102, "keep.txt"),
            Usn(107, 5, ".git", attrs: (uint)FileAttributes.Directory),
            Usn(108, 107, "config"),
        };

        var built = NtfsUsnIndex.BuildFromRecords(root, records, maxEntries: 1000, maxDepth: 64);
        using var index = built.Index;
        Assert.Equal(6, index.EntryCount);
        Assert.Equal(6, built.Entries.Count);
        Assert.Contains(index.Entries, e => e.IsDirectory && e.Name == "node_modules" && e.RelativeFolder == "");
        Assert.Contains(index.Entries, e => e.IsDirectory && e.Name == ".git" && e.RelativeFolder == "");
        Assert.Contains(index.Entries, e => e.IsDirectory && e.Name == "bin" && e.RelativeFolder == "src");
        Assert.Contains(index.Entries, e => e.Name == "keep.txt" && e.RelativeFolder == "src");
        Assert.Contains(index.Entries, e => e.Name == "app.csproj" && e.RelativeFolder == "src");
        Assert.DoesNotContain(index.Entries, e => e.Name is "x.js" or "out.dll" or "config");
        Assert.DoesNotContain(built.Entries.Values, e => e.Name is "x.js" or "out.dll" or "config");
    }

    [Fact]
    public void UsnDelta_SkipsPrunedContent_AndRequestsRebuildOnDirectoryRenameIntoOrOutOfPrune()
    {
        using var ws = new TempWorkspace("prune-usn-delta");
        string root = ws.Dir("root");
        var records = new List<UsnRecord>
        {
            Usn(5, 5, ".", attrs: (uint)FileAttributes.Directory),
            Usn(100, 5, "work", attrs: (uint)FileAttributes.Directory),
            Usn(101, 100, "sub", attrs: (uint)FileAttributes.Directory),
            Usn(102, 101, "a.txt"),
            Usn(103, 5, "node_modules", attrs: (uint)FileAttributes.Directory),
            Usn(104, 103, "old.js"),
        };
        var built = NtfsUsnIndex.BuildFromRecords(root, records, 1000, 64);
        using var index = built.Index;
        Assert.DoesNotContain(index.Entries, e => e.Name == "old.js");
        Assert.Contains(index.Entries, e => e.Name == "node_modules" && e.IsDirectory);

        var map = new Dictionary<ulong, IndexEntry>(built.Entries);
        var applier = new NtfsUsnIndex.UsnDeltaApplier(map, root);

        // New content under a pruned directory is skipped without rebuilding.
        Assert.True(applier.Apply(Usn(200, 103, "new.js", reason: UsnReason.FileCreate)));
        Assert.True(applier.Apply(Usn(201, 103, "pkg", attrs: (uint)FileAttributes.Directory, reason: UsnReason.FileCreate)));
        Assert.False(map.ContainsKey(200));
        Assert.False(map.ContainsKey(201));
        Assert.DoesNotContain(applier.Delta.Upserts, e => e.Name is "new.js" or "pkg");
        Assert.False(applier.NeedsFullRebuild);

        // Normal content is still indexed.
        Assert.True(applier.Apply(Usn(202, 100, "ok.txt", reason: UsnReason.FileCreate)));
        Assert.True(map.ContainsKey(202));
        Assert.Contains(applier.Delta.Upserts, e => e.Name == "ok.txt");
        Assert.Equal("work", map[202].RelativeFolder);

        // A newly created pruned directory is kept as an entry, but its children are skipped.
        Assert.True(applier.Apply(Usn(300, 5, ".git", attrs: (uint)FileAttributes.Directory, reason: UsnReason.FileCreate)));
        Assert.True(applier.Apply(Usn(301, 300, "config", reason: UsnReason.FileCreate)));
        Assert.True(map.ContainsKey(300));
        Assert.DoesNotContain(map.Values, e => e.Name == "config");
        Assert.False(applier.NeedsFullRebuild);

        // Renaming a normal directory to a pruned name requires a full rebuild.
        var renameInto = new NtfsUsnIndex.UsnDeltaApplier(new Dictionary<ulong, IndexEntry>(built.Entries), root);
        Assert.False(renameInto.Apply(Usn(100, 5, "node_modules", attrs: (uint)FileAttributes.Directory, reason: UsnReason.RenameNewName)));
        Assert.True(renameInto.NeedsFullRebuild);
        Assert.False(string.IsNullOrWhiteSpace(renameInto.RebuildReason));

        // Renaming a pruned directory back to a normal name also requires a full rebuild.
        var renameOutOf = new NtfsUsnIndex.UsnDeltaApplier(new Dictionary<ulong, IndexEntry>(built.Entries), root);
        Assert.False(renameOutOf.Apply(Usn(103, 5, "deps", attrs: (uint)FileAttributes.Directory, reason: UsnReason.RenameNewName)));
        Assert.True(renameOutOf.NeedsFullRebuild);
        Assert.False(string.IsNullOrWhiteSpace(renameOutOf.RebuildReason));
    }

    [Fact]
    public void UsnDelta_ProjectFileChangesThatChangeBinObjPruneContext_RequestRebuild()
    {
        using var ws = new TempWorkspace("prune-usn-context");
        string root = ws.Dir("root");
        Directory.CreateDirectory(Path.Combine(root, "src"));

        var withoutProject = NtfsUsnIndex.BuildFromRecords(root,
        [
            Usn(5, 5, ".", attrs: (uint)FileAttributes.Directory),
            Usn(102, 5, "src", attrs: (uint)FileAttributes.Directory),
            Usn(104, 102, "bin", attrs: (uint)FileAttributes.Directory),
            Usn(105, 104, "out.dll"),
        ], 1000, 64);
        using (withoutProject.Index)
        {
            Assert.Contains(withoutProject.Index.Entries, e => e.Name == "out.dll");
        }
        // Creating the sibling project file makes the already-indexed bin contents pruned.
        ws.Write("root/src/app.csproj", "<Project />");
        var createProject = new NtfsUsnIndex.UsnDeltaApplier(new Dictionary<ulong, IndexEntry>(withoutProject.Entries), root);
        Assert.False(createProject.Apply(Usn(103, 102, "app.csproj", reason: UsnReason.FileCreate)));
        Assert.True(createProject.NeedsFullRebuild);

        var withProject = NtfsUsnIndex.BuildFromRecords(root,
        [
            Usn(5, 5, ".", attrs: (uint)FileAttributes.Directory),
            Usn(102, 5, "src", attrs: (uint)FileAttributes.Directory),
            Usn(103, 102, "app.csproj"),
            Usn(104, 102, "bin", attrs: (uint)FileAttributes.Directory),
            Usn(105, 104, "out.dll"),
        ], 1000, 64);
        using (withProject.Index)
        {
            Assert.DoesNotContain(withProject.Index.Entries, e => e.Name == "out.dll");
            Assert.Contains(withProject.Index.Entries, e => e.Name == "bin" && e.IsDirectory);
        }
        var deleteProject = new NtfsUsnIndex.UsnDeltaApplier(new Dictionary<ulong, IndexEntry>(withProject.Entries), root);
        Assert.False(deleteProject.Apply(Usn(103, 102, "app.csproj", reason: UsnReason.FileDelete)));
        Assert.True(deleteProject.NeedsFullRebuild);
    }
}
