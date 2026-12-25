using System.Buffers.Binary;
using System.Text;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class NtfsUsnIndexTests
{
    static readonly long s_defaultFileTime = new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc).ToFileTimeUtc();

    static byte[] BuildRecord(
        ulong frn,
        ulong parent,
        string name,
        uint reason = 0,
        uint attrs = 0,
        long usn = 0,
        long? fileTime = null,
        ushort major = 2,
        ushort minor = 0)
    {
        byte[] nameBytes = Encoding.Unicode.GetBytes(name);
        int length = 60 + nameBytes.Length;
        if (length % 8 != 0) length += 8 - (length % 8);
        var buffer = new byte[length];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(0), (uint)length);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(4), major);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(6), minor);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(8), frn);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(16), parent);
        BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(24), usn);
        BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(32), fileTime ?? s_defaultFileTime);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(40), reason);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(44), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(48), 7);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(52), attrs);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(56), (ushort)nameBytes.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(58), 60);
        nameBytes.CopyTo(buffer, 60);
        return buffer;
    }

    static UsnRecord Rec(
        ulong frn,
        ulong parent,
        string name,
        uint attrs = 0,
        uint reason = 0,
        long? fileTime = null,
        long usn = 0,
        ushort major = 2) =>
        new(frn, parent, usn, fileTime ?? s_defaultFileTime, reason, 1, 7, attrs, major, 0, name);

    static long LocalTicks(long fileTime) => DateTime.FromFileTimeUtc(fileTime).ToLocalTime().Ticks;

    static ushort MajorOf(UsnRecord record) => record.MajorVersion;

    static List<UsnRecord> BaseTreeRecords() =>
    [
        Rec(5, 5, ".", attrs: (uint)FileAttributes.Directory),
        Rec(6, 5, "$MFT", attrs: (uint)FileAttributes.Hidden | (uint)FileAttributes.System),
        Rec(100, 5, "Docs", attrs: (uint)FileAttributes.Directory),
        Rec(101, 100, "a.txt", attrs: 0),
        Rec(102, 100, "sub", attrs: (uint)FileAttributes.Directory),
        Rec(103, 102, "b.md", attrs: 0),
        Rec(200, 5, "other.txt", attrs: 0),
        Rec(300, 5, ".hidden", attrs: (uint)FileAttributes.Directory | (uint)FileAttributes.Hidden),
    ];

    // ---- Pure USN_RECORD_V2 parsing --------------------------------------------------------------------

    [Fact]
    public void Usn_ParseRecord_Utf16NameAndFields()
    {
        ulong frn = 0x0005000000012345UL;
        ulong parent = 0x0005000000000100UL;
        long fileTime = new DateTime(2024, 6, 7, 8, 9, 10, DateTimeKind.Utc).ToFileTimeUtc();
        byte[] buffer = BuildRecord(frn, parent, "报告-数据.txt",
            reason: UsnReason.FileCreate | UsnReason.DataExtend,
            attrs: (uint)FileAttributes.Directory | (uint)FileAttributes.Hidden,
            usn: 424242, fileTime: fileTime);

        Assert.True(NtfsUsnIndex.TryParseRecord(buffer, out UsnRecord record));
        Assert.Equal(frn, record.FileReferenceNumber);
        Assert.Equal(parent, record.ParentFileReferenceNumber);
        Assert.Equal(424242, record.Usn);
        Assert.Equal(fileTime, record.TimeStamp);
        Assert.Equal(UsnReason.FileCreate | UsnReason.DataExtend, record.Reason);
        Assert.Equal(1u, record.SourceInfo);
        Assert.Equal(7u, record.SecurityId);
        Assert.Equal((uint)FileAttributes.Directory | (uint)FileAttributes.Hidden, record.FileAttributes);
        Assert.Equal((ushort)2, record.MajorVersion);
        Assert.Equal((ushort)0, record.MinorVersion);
        Assert.Equal("报告-数据.txt", record.FileName);
        Assert.Equal((ushort)2, MajorOf(record));

        // Validation failures.
        Assert.False(NtfsUsnIndex.TryParseRecord(buffer.AsSpan(0, 59), out _));
        Assert.False(NtfsUsnIndex.TryParseRecord(BuildRecord(frn, parent, "x.txt", major: 3), out _));
        byte[] badLength = BuildRecord(frn, parent, "x.txt");
        BinaryPrimitives.WriteUInt32LittleEndian(badLength.AsSpan(0), (uint)badLength.Length + 8);
        Assert.False(NtfsUsnIndex.TryParseRecord(badLength, out _));
        byte[] oddName = BuildRecord(frn, parent, "x.txt");
        BinaryPrimitives.WriteUInt16LittleEndian(oddName.AsSpan(56), 5);
        Assert.False(NtfsUsnIndex.TryParseRecord(oddName, out _));
        byte[] badOffset = BuildRecord(frn, parent, "x.txt");
        BinaryPrimitives.WriteUInt16LittleEndian(badOffset.AsSpan(58), 999);
        Assert.False(NtfsUsnIndex.TryParseRecord(badOffset, out _));
    }

    [Fact]
    public void Usn_ParseReadJournalResponse_MultipleRecordsAndCorruption()
    {
        byte[] rec1 = BuildRecord(101, 100, "alpha.txt", UsnReason.FileCreate, usn: 10);
        byte[] rec2 = BuildRecord(102, 100, "βeta.md", UsnReason.DataOverwrite, usn: 11);
        var buffer = new byte[8 + rec1.Length + rec2.Length];
        BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(0, 8), 500);
        rec1.CopyTo(buffer, 8);
        rec2.CopyTo(buffer, 8 + rec1.Length);

        var records = new List<UsnRecord>();
        Assert.True(NtfsUsnIndex.TryParseReadJournalResponse(buffer, buffer.Length, out long nextUsn, records, out string error), error);
        Assert.Equal(500, nextUsn);
        Assert.Equal(2, records.Count);
        Assert.Equal("alpha.txt", records[0].FileName);
        Assert.Equal("βeta.md", records[1].FileName);
        Assert.Equal(11, records[1].Usn);

        // Only nextUsn, no records.
        records.Clear();
        Assert.True(NtfsUsnIndex.TryParseReadJournalResponse(buffer, 8, out nextUsn, records, out error), error);
        Assert.Equal(500, nextUsn);
        Assert.Empty(records);

        // Header too short / truncated / invalid record length.
        Assert.False(NtfsUsnIndex.TryParseReadJournalResponse(buffer, 4, out _, [], out error));
        Assert.NotEqual("", error);
        Assert.False(NtfsUsnIndex.TryParseReadJournalResponse(buffer, 8 + rec1.Length - 4, out _, [], out error));
        byte[] badLength = (byte[])buffer.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(badLength.AsSpan(8, 4), 9999);
        Assert.False(NtfsUsnIndex.TryParseReadJournalResponse(badLength, badLength.Length, out _, [], out error));
        Assert.NotEqual("", error);
    }

    // ---- Path reconstruction / classification ----------------------------------------------------------

    [Fact]
    public void Usn_BuildFromRecords_ResolvesPathsAttributesAndSkipsMetadata()
    {
        var records = new List<UsnRecord>
        {
            Rec(5, 5, ".", attrs: (uint)FileAttributes.Directory),
            Rec(6, 5, "$MFT", attrs: (uint)FileAttributes.Hidden | (uint)FileAttributes.System),
            Rec(100, 5, "Docs", attrs: (uint)FileAttributes.Directory),
            Rec(101, 100, "报告.txt", attrs: 0),
            Rec(102, 5, ".cache", attrs: (uint)FileAttributes.Directory | (uint)FileAttributes.Hidden),
            Rec(103, 102, "secret.txt", attrs: 0),
            Rec(104, 5, "sys.dll", attrs: (uint)FileAttributes.System),
            Rec(105, 5, "link", attrs: (uint)FileAttributes.ReparsePoint | (uint)FileAttributes.Directory),
            Rec(106, 999, "orphan.txt", attrs: 0),
            Rec(107, 106, "inside.txt", attrs: 0),
            Rec(108, 102, "nested", attrs: (uint)FileAttributes.Directory),
            Rec(109, 108, "deep.md", attrs: 0),
        };
        long fileTime = new DateTime(2025, 3, 4, 5, 6, 7, DateTimeKind.Utc).ToFileTimeUtc();
        records[3] = records[3] with { TimeStamp = fileTime };

        var built = NtfsUsnIndex.BuildFromRecords(@"C:\", records, maxEntries: 1000, maxDepth: 64);
        var index = built.Index;
        Assert.False(built.Truncated);
        Assert.Equal(8, index.EntryCount);
        Assert.Equal(8, built.Entries.Count);
        Assert.DoesNotContain(index.Entries, e => e.Name == "$MFT");
        Assert.DoesNotContain(index.Entries, e => e.Name == "orphan.txt");
        Assert.DoesNotContain(index.Entries, e => e.Name == "inside.txt");

        IndexEntry report = index.Entries.Single(e => e.Name == "报告.txt");
        Assert.Equal("Docs", report.RelativeFolder);
        Assert.Equal(".txt", report.Extension);
        Assert.Equal(FileKind.Text, report.Kind);
        Assert.False(report.IsDirectory);
        Assert.Equal(0, report.Size); // USN/MFT carries no reliable file size
        Assert.Equal(LocalTicks(fileTime), report.ModifiedTicks);
        Assert.Equal(LocalTicks(fileTime), report.CreatedTicks);

        IndexEntry cache = index.Entries.Single(e => e.Name == ".cache");
        Assert.True(cache.IsDirectory);
        Assert.True(cache.IsHidden);
        Assert.False(cache.InHiddenFolder);

        IndexEntry secret = index.Entries.Single(e => e.Name == "secret.txt");
        Assert.Equal(".cache", secret.RelativeFolder);
        Assert.True(secret.InHiddenFolder);
        Assert.True(secret.IsEffectivelyHidden);

        IndexEntry system = index.Entries.Single(e => e.Name == "sys.dll");
        Assert.True(system.IsSystem);
        Assert.True(system.IsEffectivelyHidden);

        IndexEntry link = index.Entries.Single(e => e.Name == "link");
        Assert.True(link.IsDirectory);
        Assert.True(link.IsReparsePoint);
        Assert.Null(link.Extension);

        string sep = Path.DirectorySeparatorChar.ToString();
        IndexEntry deep = index.Entries.Single(e => e.Name == "deep.md");
        Assert.Equal($".cache{sep}nested", deep.RelativeFolder);
        Assert.Equal(FileKind.Markdown, deep.Kind);
        Assert.True(deep.InHiddenFolder);

        // Entry cap marks the snapshot truncated.
        var capped = NtfsUsnIndex.BuildFromRecords(@"C:\", records, maxEntries: 2, maxDepth: 64);
        Assert.Equal(2, capped.Index.EntryCount);
        Assert.True(capped.Index.Truncated);
    }

    // ---- Incremental delta application ----------------------------------------------------------------

    [Fact]
    public void Usn_DeltaApplier_CreateModifyDeleteAndFileRename()
    {
        string root = @"C:\";
        var built = NtfsUsnIndex.BuildFromRecords(root, BaseTreeRecords(), 1000, 64);
        FilenameIndex index = built.Index;
        var map = built.Entries;
        long t1 = s_defaultFileTime;
        long t2 = new DateTime(2025, 2, 3, 4, 5, 6, DateTimeKind.Utc).ToFileTimeUtc();

        FilenameIndex ApplyRecord(UsnRecord record)
        {
            var applier = new NtfsUsnIndex.UsnDeltaApplier(map);
            Assert.True(applier.Apply(record));
            Assert.False(applier.NeedsFullRebuild);
            index = index.ApplyDelta(applier.Delta);
            return index;
        }

        // Create.
        ApplyRecord(Rec(110, 100, "new.txt", reason: UsnReason.FileCreate, fileTime: t1, usn: 1));
        IndexEntry created = index.Entries.Single(e => e.Name == "new.txt");
        Assert.Equal("Docs", created.RelativeFolder);
        Assert.Equal(".txt", created.Extension);
        Assert.Equal(LocalTicks(t1), created.ModifiedTicks);

        // Modify (attribute change, data write): created ticks preserved, timestamp updated.
        ApplyRecord(Rec(110, 100, "new.txt", attrs: (uint)FileAttributes.Hidden, reason: UsnReason.BasicInfoChange | UsnReason.DataOverwrite, fileTime: t2, usn: 2));
        IndexEntry modified = index.Entries.Single(e => e.Name == "new.txt");
        Assert.True(modified.IsHidden);
        Assert.Equal(LocalTicks(t2), modified.ModifiedTicks);
        Assert.Equal(LocalTicks(t1), modified.CreatedTicks);

        // Rename: the old-name record keeps the entry until the paired new-name record, which removes the old key
        // and upserts the new name with preserved creation time.
        ApplyRecord(Rec(110, 100, "new.txt", attrs: (uint)FileAttributes.Hidden, reason: UsnReason.RenameOldName, fileTime: t2, usn: 3));
        Assert.Contains(index.Entries, e => e.Name == "new.txt");
        ApplyRecord(Rec(110, 100, "renamed.txt", attrs: (uint)FileAttributes.Hidden, reason: UsnReason.RenameNewName, fileTime: t2, usn: 4));
        Assert.DoesNotContain(index.Entries, e => e.Name == "new.txt");
        IndexEntry renamed = index.Entries.Single(e => e.Name == "renamed.txt");
        Assert.Equal("Docs", renamed.RelativeFolder);
        Assert.Equal(LocalTicks(t1), renamed.CreatedTicks);
        Assert.True(renamed.IsHidden);

        // Delete.
        ApplyRecord(Rec(110, 100, "renamed.txt", reason: UsnReason.FileDelete, fileTime: t2, usn: 5));
        Assert.DoesNotContain(index.Entries, e => e.Name == "renamed.txt");
        Assert.DoesNotContain(map.Values, e => e.Name == "renamed.txt");

        // Rename to a new parent folder.
        ApplyRecord(Rec(110, 100, "moved.txt", reason: UsnReason.FileCreate, fileTime: t1, usn: 6));
        ApplyRecord(Rec(110, 100, "moved.txt", reason: UsnReason.RenameOldName, fileTime: t1, usn: 7));
        ApplyRecord(Rec(110, 5, "moved.txt", reason: UsnReason.RenameNewName, fileTime: t1, usn: 8));
        Assert.Equal("", index.Entries.Single(e => e.Name == "moved.txt").RelativeFolder);

        // Deleting an unknown FileId is a harmless no-op.
        ApplyRecord(Rec(9999, 100, "ghost.txt", reason: UsnReason.FileDelete, usn: 9));
        Assert.DoesNotContain(index.Entries, e => e.Name == "ghost.txt");
    }

    [Fact]
    public void Usn_DeltaApplier_DirectoryRenameMovesDescendantsAndDeleteRemovesSubtree()
    {
        string root = @"C:\";
        string sep = Path.DirectorySeparatorChar.ToString();
        var built = NtfsUsnIndex.BuildFromRecords(root, BaseTreeRecords(), 1000, 64);
        FilenameIndex index = built.Index;
        var map = built.Entries;

        FilenameIndex ApplyRecord(UsnRecord record)
        {
            var applier = new NtfsUsnIndex.UsnDeltaApplier(map);
            Assert.True(applier.Apply(record));
            Assert.False(applier.NeedsFullRebuild, applier.RebuildReason);
            index = index.ApplyDelta(applier.Delta);
            return index;
        }

        // Directory rename within the same parent updates every descendant's relative folder.
        ApplyRecord(Rec(100, 5, "Docs", attrs: (uint)FileAttributes.Directory, reason: UsnReason.RenameOldName, usn: 10));
        ApplyRecord(Rec(100, 5, "Documents", attrs: (uint)FileAttributes.Directory, reason: UsnReason.RenameNewName, usn: 11));
        Assert.DoesNotContain(index.Entries, e => e.Name == "Docs");
        Assert.Contains(index.Entries, e => e.Name == "Documents" && e.RelativeFolder == "");
        Assert.Equal("Documents", index.Entries.Single(e => e.Name == "a.txt").RelativeFolder);
        Assert.Equal("Documents", index.Entries.Single(e => e.Name == "sub").RelativeFolder);
        Assert.Equal($"Documents{sep}sub", index.Entries.Single(e => e.Name == "b.md").RelativeFolder);
        Assert.Equal("", index.Entries.Single(e => e.Name == "other.txt").RelativeFolder);

        // Moving the directory under a hidden directory updates paths and inherited hidden flags.
        ApplyRecord(Rec(100, 5, "Documents", attrs: (uint)FileAttributes.Directory, reason: UsnReason.RenameOldName, usn: 12));
        ApplyRecord(Rec(100, 300, "Documents", attrs: (uint)FileAttributes.Directory, reason: UsnReason.RenameNewName, usn: 13));
        IndexEntry movedDir = index.Entries.Single(e => e.Name == "Documents");
        Assert.Equal(".hidden", movedDir.RelativeFolder);
        Assert.True(movedDir.InHiddenFolder);
        IndexEntry movedChild = index.Entries.Single(e => e.Name == "a.txt");
        Assert.Equal($".hidden{sep}Documents", movedChild.RelativeFolder);
        Assert.True(movedChild.InHiddenFolder);
        IndexEntry movedGrandChild = index.Entries.Single(e => e.Name == "b.md");
        Assert.Equal($".hidden{sep}Documents{sep}sub", movedGrandChild.RelativeFolder);
        Assert.True(movedGrandChild.InHiddenFolder);

        // Deleting the directory removes it and the whole subtree.
        ApplyRecord(Rec(100, 300, "Documents", reason: UsnReason.FileDelete, usn: 14));
        Assert.DoesNotContain(index.Entries, e => e.Name == "Documents");
        Assert.DoesNotContain(index.Entries, e => e.Name == "a.txt");
        Assert.DoesNotContain(index.Entries, e => e.Name == "sub");
        Assert.DoesNotContain(index.Entries, e => e.Name == "b.md");
        Assert.Contains(index.Entries, e => e.Name == ".hidden");
        Assert.Contains(index.Entries, e => e.Name == "other.txt");
        Assert.DoesNotContain(map.Values, e => e.Name == "b.md");
    }

    [Fact]
    public void Usn_DeltaApplier_InvalidReasonsUnsupportedVersionAndUnresolvableParentRequireRebuild()
    {
        var built = NtfsUsnIndex.BuildFromRecords(@"C:\", BaseTreeRecords(), 1000, 64);

        var unknownReason = new NtfsUsnIndex.UsnDeltaApplier(built.Entries);
        Assert.False(unknownReason.Apply(Rec(110, 100, "x.txt", reason: 0x40000000)));
        Assert.True(unknownReason.NeedsFullRebuild);
        Assert.False(string.IsNullOrWhiteSpace(unknownReason.RebuildReason));

        var unsupportedVersion = new NtfsUsnIndex.UsnDeltaApplier(new Dictionary<ulong, IndexEntry>(built.Entries));
        Assert.False(unsupportedVersion.Apply(Rec(110, 100, "x.txt", reason: UsnReason.FileCreate, major: 3)));
        Assert.True(unsupportedVersion.NeedsFullRebuild);

        var orphan = new NtfsUsnIndex.UsnDeltaApplier(new Dictionary<ulong, IndexEntry>(built.Entries));
        Assert.False(orphan.Apply(Rec(110, 999, "orphan.txt", reason: UsnReason.FileCreate)));
        Assert.True(orphan.NeedsFullRebuild);

        // Root/metadata records are ignored without triggering a rebuild.
        var metadata = new NtfsUsnIndex.UsnDeltaApplier(new Dictionary<ulong, IndexEntry>(built.Entries));
        Assert.True(metadata.Apply(Rec(6, 5, "$MFT", reason: UsnReason.DataOverwrite)));
        Assert.False(metadata.NeedsFullRebuild);
        Assert.Empty(metadata.Delta.Upserts);
        Assert.Empty(metadata.Delta.Removals);
    }

    [Fact]
    public void Usn_EvaluateCheckpoint_JournalIdChangeWrapAndOverflow()
    {
        var journal = new UsnJournalInfo(JournalId: 7, FirstUsn: 100, NextUsn: 500, LowestValidUsn: 0, MaxUsn: 10000);
        Assert.True(NtfsUsnIndex.EvaluateCheckpoint(300, 7, journal, out string? reason));
        Assert.Null(reason);

        Assert.False(NtfsUsnIndex.EvaluateCheckpoint(50, 7, journal, out reason));
        Assert.NotNull(reason);

        Assert.False(NtfsUsnIndex.EvaluateCheckpoint(600, 7, journal, out reason));
        Assert.NotNull(reason);

        Assert.False(NtfsUsnIndex.EvaluateCheckpoint(300, 8, journal, out reason));
        Assert.NotNull(reason);
    }

    // ---- Sidecar persistence ---------------------------------------------------------------------------

    [Fact]
    public void Usn_State_SaveLoadRoundtripAndCorruptSidecarReturnsNull()
    {
        using var ws = new TempWorkspace("usn-state");
        string root = ws.Dir("root");
        string indexDir = ws.Dir("index");
        var state = new UsnState(root)
        {
            JournalId = 0x123456789ABCDEF0UL,
            NextUsn = 987654321,
            SyncedAtUtcTicks = new DateTime(2025, 4, 5, 6, 7, 8, DateTimeKind.Utc).Ticks,
        };
        state.Entries[100] = new IndexEntry("Docs", "", null, true, false, false, false, false, 0, 111, 222, FileKind.Folder);
        state.Entries[101] = new IndexEntry("a.txt", "Docs", ".txt", false, true, false, false, true, 0, 333, 444, FileKind.Text);
        state.Save(indexDir);
        string sidecar = UsnState.SidecarPathForRoot(root, indexDir);
        Assert.True(File.Exists(sidecar));
        Assert.Empty(Directory.EnumerateFiles(indexDir, "*.tmp"));

        var loaded = UsnState.TryLoad(root, indexDir, out string error);
        Assert.NotNull(loaded);
        Assert.Equal("", error);
        Assert.Equal(root, loaded!.Root);
        Assert.Equal(state.JournalId, loaded.JournalId);
        Assert.Equal(state.NextUsn, loaded.NextUsn);
        Assert.Equal(state.SyncedAtUtcTicks, loaded.SyncedAtUtcTicks);
        Assert.Equal(2, loaded.Entries.Count);
        Assert.Equal(state.Entries[100], loaded.Entries[100]);
        Assert.Equal(state.Entries[101], loaded.Entries[101]);

        // Other roots do not load a mismatched sidecar.
        Assert.Null(UsnState.TryLoad(ws.Dir("other"), indexDir, out _));

        // Corrupt sidecar fails safely.
        File.WriteAllBytes(sidecar, [1, 2, 3, 4, 5, 6, 7, 8, 9]);
        Assert.Null(UsnState.TryLoad(root, indexDir, out error));
        Assert.NotEqual("", error);

        UsnState.DeleteSidecar(root, indexDir);
        Assert.False(File.Exists(sidecar));
    }

    // ---- Options / protocol / engine fallback -----------------------------------------------------------

    [Fact]
    public void IndexWorkerOptions_NoUsnParsingRoundtripAndDefaults()
    {
        Assert.True(new IndexWorkerOptions().EnableUsn);
        Assert.True(IndexWorkerOptions.TryParseCommandLine([], out IndexWorkerOptions defaults, out _, out string error), error);
        Assert.True(defaults.EnableUsn);

        Assert.True(IndexWorkerOptions.TryParseCommandLine(["--no-usn"], out IndexWorkerOptions disabled, out _, out error), error);
        Assert.False(disabled.EnableUsn);

        var options = new IndexWorkerOptions
        {
            IndexDirectory = @"C:\temp\usn-index",
            EnableWatchers = false,
            EnableUsn = false,
            IdleTrim = TimeSpan.Zero,
        };
        Assert.False(options.Clone().EnableUsn);
        string[] args = options.ToCommandLineArguments();
        Assert.Contains("--index-worker", args);
        Assert.Contains("--no-watch", args);
        Assert.Contains("--no-usn", args);
        Assert.True(IndexWorkerOptions.TryParseCommandLine(args[1..], out IndexWorkerOptions parsed, out bool help, out error), error);
        Assert.False(help);
        Assert.False(parsed.EnableWatchers);
        Assert.False(parsed.EnableUsn);
        Assert.Contains("--no-usn", IndexWorkerOptions.UsageText);

        // Default options do not emit --no-usn.
        Assert.DoesNotContain("--no-usn", new IndexWorkerOptions().ToCommandLineArguments());
        // Unknown arguments still fail validation.
        Assert.False(IndexWorkerOptions.TryParseCommandLine(["--usn"], out _, out _, out _));
    }

    [Fact]
    public void IndexWorkerProtocol_StatusDiagnosticsRoundtripAndLegacyCompatibility()
    {
        long syncTicks = new DateTime(2025, 5, 6, 7, 8, 9, DateTimeKind.Utc).Ticks;
        var rootState = new IndexRootState(
            Root: @"C:\",
            State: "fresh",
            Fresh: true,
            Refreshing: false,
            Loaded: true,
            BuiltAtUtcTicks: 123456,
            EntryCount: 42,
            DirectoriesScanned: 5,
            Truncated: false,
            Persisted: true,
            WatcherActive: true,
            DirtyFolderCount: 0,
            LastError: null,
            EngineMode: "usn",
            UsnAvailable: true,
            UsnUnavailableReason: null,
            LastUsn: 987654,
            JournalId: ulong.MaxValue - 5,
            LastSyncUtcTicks: syncTicks);
        var status = new IndexWorkerStatus(
            Pid: 4321,
            IndexDirectory: @"C:\temp\idx",
            TtlSeconds: 600,
            MaxEntries: 200000,
            MaxDirectories: 50000,
            MaxDepth: 64,
            MaxCachedRoots: 4,
            MaxCachedBytes: 67108864,
            CachedRoots: 1,
            CachedBytes: 2048,
            WorkingSetBytes: 4096,
            Roots: [rootState],
            UsnEnabled: true,
            LastUsnSyncUtcTicks: syncTicks);

        string json = IndexWorkerProtocol.SerializeStatusResponse(7, status);
        Assert.Contains("\"engineMode\":\"usn\"", json);
        Assert.Contains("\"usnEnabled\":true", json);
        Assert.True(IndexWorkerProtocol.TryParseIncoming(json, out IndexWorkerIncoming? incoming, out string parseError), parseError);
        Assert.NotNull(incoming);
        Assert.True(incoming!.Ok);
        Assert.Equal("status", incoming.Op);
        IndexWorkerStatus parsed = incoming.Status!;
        Assert.True(parsed.UsnEnabled);
        Assert.Equal(syncTicks, parsed.LastUsnSyncUtcTicks);
        IndexRootState parsedRoot = Assert.Single(parsed.Roots);
        Assert.Equal("usn", parsedRoot.EngineMode);
        Assert.True(parsedRoot.UsnAvailable);
        Assert.Null(parsedRoot.UsnUnavailableReason);
        Assert.Equal(987654, parsedRoot.LastUsn);
        Assert.Equal(ulong.MaxValue - 5, parsedRoot.JournalId);
        Assert.Equal(syncTicks, parsedRoot.LastSyncUtcTicks);
        Assert.Equal(syncTicks, parsedRoot.LastSyncUtc!.Value.Ticks);

        // A legacy status payload without the new optional fields still parses with safe defaults.
        string legacy = "{\"id\":1,\"ok\":true,\"op\":\"status\",\"status\":{\"pid\":2,\"indexDirectory\":\"d\",\"roots\":[{\"root\":\"c:\\\\\"}]}}";
        Assert.True(IndexWorkerProtocol.TryParseIncoming(legacy, out IndexWorkerIncoming? legacyIncoming, out parseError), parseError);
        IndexWorkerStatus legacyStatus = legacyIncoming!.Status!;
        Assert.Equal(2, legacyStatus.Pid);
        Assert.False(legacyStatus.UsnEnabled);
        Assert.Equal(0, legacyStatus.LastUsnSyncUtcTicks);
        IndexRootState legacyRoot = Assert.Single(legacyStatus.Roots);
        Assert.Equal("scan", legacyRoot.EngineMode);
        Assert.False(legacyRoot.UsnAvailable);
        Assert.Null(legacyRoot.UsnUnavailableReason);
        Assert.Equal(0, legacyRoot.LastUsn);
        Assert.Equal(0UL, legacyRoot.JournalId);
        Assert.Equal(0, legacyRoot.LastSyncUtcTicks);
        Assert.Null(legacyRoot.LastSyncUtc);
    }

    [Fact]
    public async Task Engine_NonDriveRoot_FallsBackToScanAndReportsDiagnostics()
    {
        using var ws = new TempWorkspace("usn-engine-fallback");
        ws.Write("data/keep.txt", "keep");
        ws.Write("data/sub/photo.png", "png");
        string root = ws.Dir("data");
        string indexDir = ws.Dir("index");

        using (var engine = new IndexWorkerEngine(new IndexWorkerOptions
        {
            IndexDirectory = indexDir,
            EnableWatchers = false,
            EnableUsn = true,
            IdleTrim = TimeSpan.Zero,
        }))
        {
            var search = await engine.SearchAsync(root, "type:text");
            Assert.True(search.Outcome.FromIndex);
            Assert.Contains(search.Outcome.Hits, h => h.Entry.Name == "keep.txt");
            Assert.False(search.Index.UsnAvailable);
            Assert.False(string.IsNullOrWhiteSpace(search.Index.UsnUnavailableReason));
            Assert.Equal("scan", search.Index.EngineMode);
            Assert.Equal(0, search.Index.LastUsn);
            Assert.Equal(0UL, search.Index.JournalId);
            Assert.Equal(0, search.Index.LastSyncUtcTicks);
            Assert.False(File.Exists(UsnState.SidecarPathForRoot(root, indexDir)));

            IndexWorkerStatus status = engine.GetStatus();
            Assert.True(status.UsnEnabled);
            Assert.Single(status.Roots);
            Assert.False(status.Roots[0].UsnAvailable);

            var refreshed = await engine.RefreshAsync(root, full: true);
            Assert.True(refreshed.Index.Loaded);
            Assert.False(refreshed.Index.UsnAvailable);
            Assert.Equal("scan", refreshed.Index.EngineMode);

            var trim = await engine.TrimMemoryAsync();
            Assert.True(trim.ClearedRoots >= 1);
        }

        // Disabling USN explicitly yields the same safe fallback with a clear diagnostic.
        using (var disabled = new IndexWorkerEngine(new IndexWorkerOptions
        {
            IndexDirectory = ws.Dir("index2"),
            EnableWatchers = false,
            EnableUsn = false,
            IdleTrim = TimeSpan.Zero,
        }))
        {
            var search = await disabled.SearchAsync(root, "keep");
            Assert.True(search.Outcome.FromIndex);
            Assert.False(search.Index.UsnAvailable);
            Assert.Equal("scan", search.Index.EngineMode);
            Assert.False(disabled.GetStatus().UsnEnabled);
            Assert.Contains("no-usn", search.Index.UsnUnavailableReason ?? "");
        }
    }

    [Fact]
    public void Usn_SidecarPayloadLimitCoversFullDriveFileIdMaps()
    {
        // Measured full C:\ USN state map payload is ~240 MB (F:\ ~300 MB); the sidecar cap must allow saving it.
        Assert.True(NtfsUsnIndex.SidecarMaxPayloadBytes >= 512 * 1024 * 1024);
        Assert.True(FilenameIndex.DefaultMaxEntries >= 2_000_000);
        Assert.True(FilenameIndex.DefaultMaxDirectories >= 400_000);
    }

    [Fact]
    public void Usn_NonDriveRoot_IsNeverACandidate()
    {
        using var ws = new TempWorkspace("usn-candidate");
        string root = ws.Dir("data");
        Assert.False(NtfsUsnIndex.IsCandidateRoot(root, out string reason));
        Assert.False(string.IsNullOrWhiteSpace(reason));

        var full = NtfsUsnIndex.TryBuildFromMft(root, maxEntries: 10, maxDepth: 4);
        Assert.False(full.Available);
        Assert.False(string.IsNullOrWhiteSpace(full.UnavailableReason));
        Assert.Null(full.Index);
    }

    [Fact]
    public void Usn_DriveRoot_SmokeOrGracefulUnavailable()
    {
        if (!OperatingSystem.IsWindows()) return;
        string? root = Path.GetPathRoot(Environment.SystemDirectory);
        if (string.IsNullOrEmpty(root)) return;
        if (!NtfsUsnIndex.IsCandidateRoot(root, out string reason))
        {
            Assert.False(string.IsNullOrWhiteSpace(reason));
            return;
        }

        // Real USN/MFT access may require elevation or a running journal. Either outcome must be reported safely
        // without throwing; in restricted environments the engine falls back to the BFS scan transparently.
        UsnFullResult result = NtfsUsnIndex.TryBuildFromMft(root, maxEntries: 128, maxDirectories: 256, maxDepth: 16);
        if (!result.Available)
        {
            Assert.False(string.IsNullOrWhiteSpace(result.UnavailableReason));
            Assert.Null(result.Index);
            Assert.Null(result.State);
            return;
        }

        Assert.NotNull(result.Index);
        Assert.NotNull(result.State);
        Assert.True(result.Index!.EntryCount > 0);
        Assert.True(result.Index.EntryCount <= 128);
        Assert.Equal(result.Index.EntryCount, result.State!.Entries.Count);
        Assert.NotEqual(0UL, result.State.JournalId);
        Assert.True(result.State.NextUsn >= 0);
        Assert.True(result.State.SyncedAtUtcTicks > 0);
        foreach (var entry in result.Index.Entries)
        {
            Assert.False(string.IsNullOrEmpty(entry.Name));
            Assert.False(entry.RelativeFolder.StartsWith(Path.DirectorySeparatorChar));
            if (entry.IsDirectory) Assert.Null(entry.Extension);
        }

        // Incremental catch-up right after a full build is a cheap no-op (or safely requests a rebuild).
        UsnSyncResult sync = NtfsUsnIndex.TrySyncIncremental(root, result.Index, result.State, maxEntries: 128);
        if (sync.Status == UsnOpenStatus.Ok)
        {
            Assert.NotNull(sync.Index);
            Assert.NotNull(sync.State);
            Assert.True(sync.Index!.EntryCount > 0);
        }
        else
        {
            Assert.False(string.IsNullOrWhiteSpace(sync.Reason));
        }
    }
}
