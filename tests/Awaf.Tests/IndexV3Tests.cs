using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class IndexV3Tests
{
    static IndexEntry Entry(
        string name,
        string folder = "",
        long size = 1,
        long modifiedTicks = 0,
        long createdTicks = 0,
        FileKind kind = FileKind.Text,
        bool dir = false,
        bool hidden = false,
        bool system = false,
        bool reparse = false,
        bool inHiddenFolder = false) => new(
            name, folder, dir ? null : Path.GetExtension(name).ToLowerInvariant(), dir,
            hidden, system, reparse, inHiddenFolder, dir ? 0 : size,
            modifiedTicks, createdTicks, dir ? FileKind.Folder : kind);

    static long Ticks(int year, int month, int day, int hour, int minute, int second, int subSecondTicks = 0) =>
        new DateTime(year, month, day, hour, minute, second, DateTimeKind.Utc).Ticks + subSecondTicks;

    [Fact]
    public void V3_RoundTrip_PreservesAllEntryFieldsAndExactTimestamps()
    {
        long baseModified = Ticks(2025, 6, 1, 12, 34, 56, 7_654_321);
        long baseCreated = Ticks(2020, 1, 2, 3, 4, 5, 123);
        IndexEntry[] entries =
        [
            Entry("alpha.txt", "", 0, baseModified, baseCreated),
            Entry("beta.PNG", "sub", 2048, Ticks(2026, 12, 31, 23, 59, 59, 9_999_999), baseCreated, FileKind.Image),
            Entry("子目录", "财务\\2026", 0, baseModified, baseCreated, dir: true),
            Entry("报告.docx", "财务\\2026", 12345, baseModified, baseCreated, FileKind.Document, hidden: true, inHiddenFolder: true),
            Entry("system.sys", "a\\b\\c", 42, 0, DateTime.MaxValue.Ticks, FileKind.Config, system: true, reparse: true),
            Entry("large.bin", "", uint.MaxValue, baseModified, baseCreated, FileKind.Other),
            Entry("larger.bin", "", (long)uint.MaxValue + 1, baseModified, baseCreated, FileKind.Video),
            Entry("huge.bin", "", 5L * 1024 * 1024 * 1024 + 99, baseModified, baseCreated, FileKind.Archive),
            Entry("", "", 1, baseModified, baseCreated),
        ];
        var built = FilenameIndex.FromEntries(
            @"C:\v3-roundtrip",
            entries,
            new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            truncated: true,
            directoriesScanned: 17);
        try
        {
            Assert.Equal(IndexV3Format.Version, FilenameIndex.FormatVersion);
            Assert.Equal(3, FilenameIndex.FormatVersion);
            Assert.Equal(entries.Length, built.EntryCount);
            Assert.Equal(entries.Length, built.Entries.Count);

            using var ws = new TempWorkspace("v3-roundtrip");
            string indexDir = ws.Dir("index");
            string path = FilenameIndex.FilePathForRoot(built.Root, indexDir);
            built.Save(indexDir);
            Assert.True(File.Exists(path));
            Assert.Empty(Directory.EnumerateFiles(indexDir, "*.tmp"));

            byte[] bytes = File.ReadAllBytes(path);
            Assert.Equal(IndexV3Format.Version, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(IndexV3Format.HVersion, 4)));
            Assert.Equal(IndexV3Format.HeaderSize, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(IndexV3Format.HHeaderSize, 4)));
            Assert.Equal((ulong)bytes.Length, BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(IndexV3Format.HFileLength, 8)));
            for (int off = IndexV3Format.HNameRefsOffset; off <= IndexV3Format.HFolderOffsetsOffset; off += 8)
                Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(off, 4)) & 7u);

            var loaded = FilenameIndex.TryLoad(built.Root, indexDir, out string error);
            Assert.NotNull(loaded);
            Assert.Equal("", error);
            using var ownedLoaded = loaded!;
            Assert.Equal(built.Root, loaded!.Root);
            Assert.Equal(built.BuiltAtUtc, loaded.BuiltAtUtc);
            Assert.Equal(DateTimeKind.Utc, loaded.BuiltAtUtc.Kind);
            Assert.True(loaded.Truncated);
            Assert.Equal(17, loaded.DirectoriesScanned);
            Assert.Equal(built.EntryCount, loaded.EntryCount);
            Assert.Equal(built.SearchCacheBytes, loaded.SearchCacheBytes);
            Assert.Equal(built.Entries.ToArray(), loaded.Entries.ToArray());
            Assert.Equal(entries.Select((e, i) => (
                i, e.Name, e.RelativeFolder, e.IsDirectory, e.IsHidden, e.IsSystem, e.IsReparsePoint,
                e.InHiddenFolder, e.IsDirectory ? 0 : e.Size, e.ModifiedTicks, e.CreatedTicks,
                e.IsDirectory ? FileKind.Folder : e.Kind)),
                loaded.Entries.Select((e, i) => (
                    i, e.Name, e.RelativeFolder, e.IsDirectory, e.IsHidden, e.IsSystem, e.IsReparsePoint,
                    e.InHiddenFolder, e.Size, e.ModifiedTicks, e.CreatedTicks, e.Kind)).ToArray());
            Assert.Equal(12345, loaded.Entries.Single(e => e.Name == "报告.docx").Size);
            Assert.Equal(DateTime.MaxValue.Ticks, loaded.Entries.Single(e => e.Name == "system.sys").CreatedTicks);
            Assert.Equal(0, loaded.Entries.Single(e => e.Name == "system.sys").ModifiedTicks);
            Assert.Equal(5L * 1024 * 1024 * 1024 + 99, loaded.Entries.Single(e => e.Name == "huge.bin").Size);
            Assert.Equal((long)uint.MaxValue + 1, loaded.Entries.Single(e => e.Name == "larger.bin").Size);
            Assert.Equal(uint.MaxValue, loaded.Entries.Single(e => e.Name == "large.bin").Size);
            Assert.Equal(baseModified, loaded.Entries.Single(e => e.Name == "alpha.txt").ModifiedTicks);
            Assert.Equal(baseCreated, loaded.Entries.Single(e => e.Name == "alpha.txt").CreatedTicks);
        }
        finally
        {
            built.Dispose();
        }
    }

    [Fact]
    public void V3_DistinctNamePool_DedupCaseAndCharMasks()
    {
        IndexEntry[] entries =
        [
            Entry("report-2026.txt", ""),
            Entry("report-2026.txt", "a"),
            Entry("a.txt", "a"),
            Entry("a.txt", "b"),
            Entry("A.TXT", "a"),
            Entry("报告.docx", "财务"),
            Entry("报告.docx", "财务\\子目录"),
            Entry("A_z 9!.BIN", ""),
            Entry("", ""),
        ];
        var index = FilenameIndex.FromEntries("v3-pool", entries);
        using (index)
        {
            // Exact dedup: identical UTF-16 names share one distinct name ref; different casing stays distinct.
            Assert.Equal(6, index.DistinctNameCount);
            Assert.Equal(index.NameRefForEntry(0), index.NameRefForEntry(1));
            Assert.Equal(index.NameRefForEntry(2), index.NameRefForEntry(3));
            Assert.NotEqual(index.NameRefForEntry(2), index.NameRefForEntry(4));
            Assert.Equal(index.NameRefForEntry(5), index.NameRefForEntry(6));
            Assert.Equal("报告.docx", index.NameForNameRef(index.NameRefForEntry(5)));
            Assert.Equal(5, index.DistinctFolderCount);
            Assert.Equal(index.FolderIdForEntry(5), index.FolderIdForEntry(5));
            Assert.NotEqual(index.FolderIdForEntry(5), index.FolderIdForEntry(6));
            Assert.Equal("财务\\子目录", index.Entries[6].RelativeFolder);

            // Stored masks use the unified 42-bit NameMask layout.
            ulong reportMask = index.CharMaskForNameRef(index.NameRefForEntry(0));
            Assert.Equal(NameMask.Compute("report-2026.txt".AsSpan()), reportMask);
            Assert.NotEqual(0UL, reportMask & NameMask.LetterBit('r'));
            Assert.NotEqual(0UL, reportMask & NameMask.LetterBit('t'));
            Assert.Equal(0UL, reportMask & NameMask.LetterBit('a'));
            Assert.NotEqual(0UL, reportMask & NameMask.DigitBit('2'));
            Assert.NotEqual(0UL, reportMask & NameMask.DigitBit('6'));
            Assert.NotEqual(0UL, reportMask & NameMask.DotMask);
            Assert.NotEqual(0UL, reportMask & NameMask.DashMask);
            Assert.Equal(0UL, reportMask & NameMask.UnderscoreMask);
            Assert.Equal(0UL, reportMask & NameMask.NonAsciiMask);

            ulong chineseMask = index.CharMaskForNameRef(index.NameRefForEntry(5));
            Assert.Equal(NameMask.Compute("报告.docx".AsSpan()), chineseMask);
            Assert.NotEqual(0UL, chineseMask & NameMask.NonAsciiMask);
            Assert.NotEqual(0UL, chineseMask & NameMask.LetterBit('d'));
            Assert.NotEqual(0UL, chineseMask & NameMask.LetterBit('o'));
            Assert.NotEqual(0UL, chineseMask & NameMask.DotMask);
            Assert.Equal(0UL, chineseMask & NameMask.LetterBit('z'));

            ulong mixedMask = index.CharMaskForNameRef(index.NameRefForEntry(7));
            Assert.Equal(NameMask.Compute("A_z 9!.BIN".AsSpan()), mixedMask);
            Assert.NotEqual(0UL, mixedMask & NameMask.LetterBit('a'));
            Assert.NotEqual(0UL, mixedMask & NameMask.LetterBit('z'));
            Assert.NotEqual(0UL, mixedMask & NameMask.LetterBit('b'));
            Assert.NotEqual(0UL, mixedMask & NameMask.LetterBit('n'));
            Assert.NotEqual(0UL, mixedMask & NameMask.DigitBit('9'));
            Assert.NotEqual(0UL, mixedMask & NameMask.SpaceMask);
            Assert.NotEqual(0UL, mixedMask & NameMask.OtherAsciiMask);
            Assert.NotEqual(0UL, mixedMask & NameMask.UnderscoreMask);
            Assert.NotEqual(0UL, mixedMask & NameMask.DotMask);
            Assert.Equal(0UL, mixedMask & NameMask.DashMask);
            Assert.Equal(0UL, mixedMask & NameMask.NonAsciiMask);

            Assert.Equal(0UL, index.CharMaskForNameRef(index.NameRefForEntry(8)));

            // Every stored mask equals the unified NameMask of its name and never rejects any substring query
            // that actually matches (no false negatives, including Unicode case folding).
            for (int i = 0; i < entries.Length; i++)
            {
                IndexEntry entry = entries[i];
                uint nameRef = index.NameRefForEntry(i);
                ulong mask = index.CharMaskForNameRef(nameRef);
                Assert.Equal(0UL, mask & ~NameMask.AllDefinedBitsMask);
                Assert.Equal(NameMask.Compute(entry.Name.AsSpan()), mask);
                Assert.Equal(NameMask.Compute(System.Text.Encoding.UTF8.GetBytes(entry.Name)), mask);
                for (int start = 0; start < entry.Name.Length; start++)
                {
                    for (int length = 1; start + length <= entry.Name.Length && length <= 4; length++)
                    {
                        string query = entry.Name.Substring(start, length);
                        Assert.True(
                            NameMask.CouldMatch(NameMask.ComputeQuery(query.AsSpan()), mask),
                            $"mask false negative for name '{entry.Name}' query '{query}'");
                    }
                }
                foreach (char c in entry.Name)
                {
                    if (c >= 0x80) Assert.NotEqual(0UL, mask & NameMask.NonAsciiMask);
                    else if (char.IsAsciiLetter(c)) Assert.NotEqual(0UL, mask & NameMask.LetterBit(char.ToUpperInvariant(c)));
                    else if (char.IsAsciiDigit(c)) Assert.NotEqual(0UL, mask & NameMask.DigitBit(c));
                    else if (c == ' ') Assert.NotEqual(0UL, mask & NameMask.SpaceMask);
                    else if (c == '.') Assert.NotEqual(0UL, mask & NameMask.DotMask);
                    else if (c == '-') Assert.NotEqual(0UL, mask & NameMask.DashMask);
                    else if (c == '_') Assert.NotEqual(0UL, mask & NameMask.UnderscoreMask);
                    else Assert.NotEqual(0UL, mask & NameMask.OtherAsciiMask);
                }
            }
        }
    }

    [Fact]
    public void V3_ApplyDelta_DirectColumnMerge_ReusesPoolAndPreservesOverflowValues()
    {
        long ticks1 = Ticks(2024, 5, 6, 7, 8, 9, 111);
        long ticks2 = Ticks(2024, 5, 6, 7, 8, 9, 222);
        var original = FilenameIndex.FromEntries("v3-delta",
        [
            Entry("a.txt", "", 10, ticks1, ticks2),
            Entry("b.txt", "", 20, ticks1, ticks2),
            Entry("keep.bin", "sub", 5L * 1024 * 1024 * 1024 + 7, ticks1, ticks2),
            Entry("c.txt", "sub", 30, ticks1, ticks2),
            Entry("子目录", "sub", 0, ticks1, ticks2, dir: true),
        ]);
        using (original)
        {
            var delta = new FilenameIndexDelta();
            delta.AddOrUpdate(Entry("A.TXT", "", 99, ticks2, ticks1)); // case-insensitive update in place
            delta.Remove("", "b.txt");
            delta.Remove("", "missing.txt");
            delta.Rename(new IndexEntryKey("sub", "c.txt"), Entry("renamed.txt", "sub", 42, ticks1, ticks2));
            delta.AddOrUpdate(Entry("new.txt", "新目录", 7, ticks1, ticks2));
            delta.AddOrUpdate(Entry("report.txt", "", 1, ticks1, ticks2));
            delta.AddOrUpdate(Entry("report.txt", "", 2, ticks1, ticks2)); // last upsert wins
            var updated = original.ApplyDelta(delta, new DateTime(2030, 1, 2, 3, 4, 5, DateTimeKind.Utc));
            using (updated)
            {
                Assert.Equal(5, original.EntryCount);
                Assert.Equal("a.txt", original.Entries[0].Name);
                Assert.Equal(10, original.Entries[0].Size);
                Assert.Equal(6, updated.EntryCount);
                Assert.Equal(["A.TXT", "keep.bin", "子目录", "renamed.txt", "new.txt", "report.txt"],
                    updated.Entries.Select(e => e.Name));
                Assert.Equal(new DateTime(2030, 1, 2, 3, 4, 5, DateTimeKind.Utc), updated.BuiltAtUtc);
                Assert.Equal(99, updated.Entries[0].Size);
                Assert.Equal(ticks2, updated.Entries[0].ModifiedTicks);
                Assert.Equal(ticks1, updated.Entries[0].CreatedTicks);
                Assert.Equal(5L * 1024 * 1024 * 1024 + 7, updated.Entries.Single(e => e.Name == "keep.bin").Size);
                Assert.Equal(ticks1, updated.Entries.Single(e => e.Name == "keep.bin").ModifiedTicks);
                Assert.Equal(2, updated.Entries.Single(e => e.Name == "report.txt").Size);
                Assert.Equal(42, updated.Entries.Single(e => e.Name == "renamed.txt").Size);
                Assert.Equal("新目录", updated.Entries.Single(e => e.Name == "new.txt").RelativeFolder);
                Assert.DoesNotContain(updated.Entries, e => e.Name is "b.txt" or "c.txt");
                // Unchanged entries keep their imported distinct-name refs (no name re-encoding/duplication).
                Assert.Equal(original.NameRefForEntry(2), updated.NameRefForEntry(1));
            }

            using var capped = original.ApplyChanges(addOrUpdate: [Entry("x.txt"), Entry("y.txt")], maxEntries: 5);
            Assert.Equal(5, capped.EntryCount);
            Assert.True(capped.Truncated);

            using var removed = original.ApplyChanges(remove: [new IndexEntryKey("", "a.txt"), new IndexEntryKey("", "missing.txt")]);
            Assert.Equal(4, removed.EntryCount);
            Assert.DoesNotContain(removed.Entries, e => e.Name == "a.txt");

            var untouched = original.ApplyChanges(builtAtUtc: original.BuiltAtUtc);
            Assert.Equal(original.EntryCount, untouched.EntryCount);
            Assert.Equal(original.BuiltAtUtc, untouched.BuiltAtUtc);
            untouched.Dispose();
            Assert.True(original.ImageReleasedForTests == false);
        }
        Assert.True(original.ImageReleasedForTests);
    }

    [Fact]
    public void V3_TouchSavePersistsFreshBuiltAtWhileSharingImage()
    {
        const string root = @"C:\v3-touch";
        var original = FilenameIndex.FromEntries(root, [Entry("one.txt", size: 1)],
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var touchedAt = new DateTime(2025, 1, 1, 0, 5, 0, DateTimeKind.Utc);
        using var touched = original.Touch(touchedAt);
        try
        {
            Assert.Equal(touchedAt, touched.BuiltAtUtc);
            using var ws = new TempWorkspace("v3-touch-save");
            string indexDir = ws.Dir("index");
            touched.Save(indexDir);
            using var loaded = FilenameIndex.TryLoad(root, indexDir, out string error);
            Assert.NotNull(loaded);
            Assert.Equal("", error);
            Assert.Equal(touchedAt, loaded!.BuiltAtUtc);
            Assert.Equal("one.txt", loaded.Entries[0].Name);
        }
        finally
        {
            original.Dispose();
        }
        Assert.False(touched.ImageReleasedForTests);
        touched.Dispose();
        Assert.True(touched.ImageReleasedForTests);
    }

    [Fact]
    public void V3_SaveTryLoad_IsMemoryMapped_AndSupportsRepeatedSaveWhileMappedAndMultipleRoots()
    {
        using var ws = new TempWorkspace("v3-mapped");
        string indexDir = ws.Dir("index");
        string rootA = ws.Dir("a");
        string rootB = ws.Dir("b");

        var builtA = FilenameIndex.FromEntries(rootA, [Entry("a1.txt", "", 10), Entry("a2.txt", "sub", 20)]);
        builtA.Save(indexDir);
        var mappedA = FilenameIndex.TryLoad(rootA, indexDir, out string errorA);
        Assert.NotNull(mappedA);
        Assert.Equal("", errorA);
        Assert.Equal(2, mappedA!.EntryCount);

        var builtB = FilenameIndex.FromEntries(rootB, [Entry("报告.txt", "子目录", 30)]);
        builtB.Save(indexDir);
        var mappedB = FilenameIndex.TryLoad(rootB, indexDir, out string errorB);
        Assert.NotNull(mappedB);
        Assert.Equal("", errorB);
        Assert.Equal("报告.txt", mappedB!.Entries[0].Name);
        Assert.Equal("a1.txt", mappedA.Entries[0].Name);
        Assert.Equal("a2.txt", mappedA.Entries[1].Name);

        // Replace A's index while the old snapshot is still mapped; the old mapping must stay valid.
        using var updatedA = mappedA.ApplyChanges(addOrUpdate: [Entry("a3.txt")], builtAtUtc: DateTime.UtcNow);
        updatedA.Save(indexDir);
        Assert.Equal(2, mappedA.EntryCount);
        Assert.Equal(["a1.txt", "a2.txt"], mappedA.Entries.Select(e => e.Name));
        using var mappedA2 = FilenameIndex.TryLoad(rootA, indexDir, out string errorA2);
        Assert.NotNull(mappedA2);
        Assert.Equal("", errorA2);
        Assert.Equal(3, mappedA2!.EntryCount);
        Assert.Contains(mappedA2.Entries, e => e.Name == "a3.txt");

        // Saving again (including saving the old snapshot back over the replaced path) while multiple mappings are alive.
        builtA.Save(indexDir);
        using var mappedA3 = FilenameIndex.TryLoad(rootA, indexDir, out string errorA3);
        Assert.NotNull(mappedA3);
        Assert.Equal("", errorA3);
        Assert.Equal(2, mappedA3!.EntryCount);
        Assert.Equal(3, mappedA2.EntryCount);
        Assert.Empty(Directory.EnumerateFiles(indexDir, "*.tmp"));

        mappedA.Dispose();
        mappedA2.Dispose();
        mappedB.Dispose();
        builtA.Dispose();
        builtB.Dispose();
        mappedA3.Dispose();
        Assert.True(mappedA.ImageReleasedForTests);
        Assert.True(mappedA2.ImageReleasedForTests);
        Assert.True(mappedB.ImageReleasedForTests);
        Assert.True(mappedA3.ImageReleasedForTests);
    }

    [Fact]
    public void V3_TryLoad_RejectsCorruptTruncatedWrongVersionAndOldV2()
    {
        using var ws = new TempWorkspace("v3-corrupt");
        string indexDir = ws.Dir("index");
        string root = @"C:\v3-corrupt";
        using var index = FilenameIndex.FromEntries(root, [Entry("note.txt", "sub", 12)]);
        index.Save(indexDir);
        string path = FilenameIndex.FilePathForRoot(root, indexDir);
        byte[] valid = File.ReadAllBytes(path);

        Assert.Null(FilenameIndex.TryLoad(root, ws.Dir("missing"), out string missingError));
        Assert.NotEmpty(missingError);

        File.WriteAllBytes(path, [1, 2, 3, 4]);
        Assert.Null(FilenameIndex.TryLoad(root, indexDir, out string garbageError));
        Assert.NotEmpty(garbageError);

        File.WriteAllBytes(path, []);
        Assert.Null(FilenameIndex.TryLoad(root, indexDir, out string emptyError));
        Assert.NotEmpty(emptyError);

        File.WriteAllBytes(path, valid[..(valid.Length / 2)]);
        Assert.Null(FilenameIndex.TryLoad(root, indexDir, out string truncatedError));
        Assert.NotEmpty(truncatedError);

        byte[] flipped = (byte[])valid.Clone();
        flipped[^1] ^= 0xFF;
        File.WriteAllBytes(path, flipped);
        Assert.Null(FilenameIndex.TryLoad(root, indexDir, out string checksumError));
        Assert.NotEmpty(checksumError);

        byte[] wrongLen = (byte[])valid.Clone();
        BinaryPrimitives.WriteUInt64LittleEndian(wrongLen.AsSpan(IndexV3Format.HFileLength, 8), (ulong)valid.Length + 8);
        File.WriteAllBytes(path, wrongLen);
        Assert.Null(FilenameIndex.TryLoad(root, indexDir, out string lengthError));
        Assert.NotEmpty(lengthError);

        byte[] wrongVersion = (byte[])valid.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(wrongVersion.AsSpan(IndexV3Format.HVersion, 4), FilenameIndex.FormatVersion + 1);
        File.WriteAllBytes(path, wrongVersion);
        Assert.Null(FilenameIndex.TryLoad(root, indexDir, out string versionError));
        Assert.Contains("版本", versionError);

        byte[] oldV2 = (byte[])valid.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(oldV2.AsSpan(IndexV3Format.HVersion, 4), 2);
        File.WriteAllBytes(path, oldV2);
        Assert.Null(FilenameIndex.TryLoad(root, indexDir, out string oldVersionError));
        Assert.Contains("版本", oldVersionError);

        File.WriteAllBytes(path, valid);
        using var otherRoot = FilenameIndex.FromEntries(@"C:\other-root", [Entry("other.txt")]);
        otherRoot.Save(indexDir);
        File.Copy(FilenameIndex.FilePathForRoot(@"C:\other-root", indexDir), path, overwrite: true);
        Assert.Null(FilenameIndex.TryLoad(root, indexDir, out string mismatchError));
        Assert.NotEmpty(mismatchError);

        File.WriteAllBytes(path, valid);
        using var reloaded = FilenameIndex.TryLoad(root, indexDir, out string error);
        Assert.NotNull(reloaded);
        Assert.Equal("", error);
        Assert.Equal("note.txt", reloaded!.Entries[0].Name);
    }

    [Fact]
    public void V3_ChineseNames_Folders_RoundtripAndSearch()
    {
        using var ws = new TempWorkspace("v3-chinese");
        string root = ws.Dir("data");
        ws.Write("data/报告 2026.txt", "hello");
        ws.Write("data/财务/预算表.xlsx", "budget");
        ws.Write("data/财务/子目录/会议纪要.md", "# notes");
        string indexDir = ws.Dir("index");

        var built = FilenameIndex.Build(root);
        try
        {
            built.Save(indexDir);
            using var loaded = FilenameIndex.TryLoad(root, indexDir, out string error);
            Assert.NotNull(loaded);
            Assert.Equal("", error);
            string sep = Path.DirectorySeparatorChar.ToString();
            Assert.Contains(loaded!.Entries, e => e.Name == "报告 2026.txt" && e.RelativeFolder == "");
            Assert.Contains(loaded.Entries, e => e.Name == "预算表.xlsx" && e.RelativeFolder == "财务");
            Assert.Contains(loaded.Entries, e => e.Name == "会议纪要.md" && e.RelativeFolder == "财务" + sep + "子目录");
            Assert.True(loaded.DistinctNameCount > 0);
            for (int i = 0; i < loaded.EntryCount; i++)
            {
                if (loaded.Entries[i].Name.Any(c => c >= 0x80))
                    Assert.NotEqual(0UL, loaded.CharMaskForNameRef(loaded.NameRefForEntry(i)) & NameMask.NonAsciiMask);
            }
            Assert.NotEmpty(FileSearchService.SearchIndex(loaded, "报告").Hits);
            Assert.NotEmpty(FileSearchService.SearchIndex(loaded, "预算").Hits);
            Assert.NotEmpty(FileSearchService.SearchIndex(loaded, "会议").Hits);
        }
        finally
        {
            built.Dispose();
        }
    }

    [Fact]
    public void V3_NativeCleanup_RepeatedBuildApplyLoad_ReleasesImages()
    {
        using var ws = new TempWorkspace("v3-cleanup");
        string indexDir = ws.Dir("index");
        string root = ws.Dir("root");
        for (int i = 0; i < 20; i++) ws.Write($"root/file-{i}.txt", "x");

        for (int iteration = 0; iteration < 12; iteration++)
        {
            var entries = Enumerable.Range(0, 1500)
                .Select(i => Entry($"file-{i % 60}.txt", $"dir-{i % 15}", i, Ticks(2024, 1, 1, 0, 0, 0, i)))
                .ToArray();
            var built = FilenameIndex.FromEntries(root, entries);
            var updated = built.ApplyChanges(addOrUpdate: [Entry("new.txt", "dir-0", 1, Ticks(2024, 1, 1, 0, 0, 0, 1))]);
            updated.Save(indexDir);
            var loaded = FilenameIndex.TryLoad(root, indexDir, out string error);
            Assert.NotNull(loaded);
            Assert.Equal("", error);
            Assert.Equal(updated.EntryCount, loaded!.EntryCount);
            built.Dispose();
            updated.Dispose();
            loaded.Dispose();
            Assert.True(built.ImageReleasedForTests);
            Assert.True(updated.ImageReleasedForTests);
            Assert.True(loaded.ImageReleasedForTests);
        }

        // Un-disposed snapshots are still finalized and release their native/mapped backing.
        WeakReference weak = CreateFinalizableSnapshotWeakReference();
        for (int i = 0; i < 10 && weak.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(weak.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference CreateFinalizableSnapshotWeakReference()
    {
        var transient = FilenameIndex.FromEntries("v3-finalized", [Entry("x.txt")]);
        Assert.False(transient.ImageReleasedForTests);
        return new WeakReference(transient);
    }
}
