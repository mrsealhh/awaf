using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class IndexV3MappedLoadTests
{
    static IndexEntry Entry(string name, string folder = "", long size = 1) => new(
        name, folder, Path.GetExtension(name).ToLowerInvariant(), false,
        false, false, false, false, size, 0, 0, FileKind.Text);

    [Fact]
    public void V3_MappedLoad_RepeatedReplacementKeepsAllOldSnapshotsReadableAndReleasesHandles()
    {
        using var ws = new TempWorkspace("v3-mapped-replace");
        string indexDir = ws.Dir("index");
        string root = @"C:\v3-mapped-replace";

        using (var first = FilenameIndex.FromEntries(root, [Entry("a1.txt"), Entry("a2.txt", "sub")],
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)))
        {
            first.Save(indexDir);
        }

        var snapshots = new List<(FilenameIndex Index, string[] ExpectedNames)>();
        string[] expected = ["a1.txt", "a2.txt"];
        string path = FilenameIndex.FilePathForRoot(root, indexDir);

        for (int cycle = 0; cycle < 12; cycle++)
        {
            // Keep the previous snapshot mapped while overwriting the same directory entry.
            var previous = FilenameIndex.TryLoad(root, indexDir, out string error);
            Assert.NotNull(previous);
            Assert.Equal("", error);
            Assert.Equal(expected, previous!.Entries.Select(e => e.Name).ToArray());
            snapshots.Add((previous, expected));

            string[] nextNames = Enumerable.Range(0, cycle + 3).Select(i => $"cycle-{cycle}-{i}.txt").ToArray();
            using (var built = FilenameIndex.FromEntries(root, nextNames.Select(n => Entry(n)).ToArray(),
                new DateTime(2025, 1, 1, 0, cycle, 0, DateTimeKind.Utc)))
            {
                built.Save(indexDir);
            }
            Assert.True(File.Exists(path));
            Assert.Empty(Directory.EnumerateFiles(indexDir, "*.tmp"));
            expected = nextNames;
        }

        using (var latest = FilenameIndex.TryLoad(root, indexDir, out string latestError))
        {
            Assert.NotNull(latest);
            Assert.Equal("", latestError);
            Assert.Equal(expected, latest!.Entries.Select(e => e.Name).ToArray());
        }

        // Every earlier snapshot still reads its unlinked backing section correctly.
        foreach (var (index, names) in snapshots)
        {
            Assert.False(index.ImageReleasedForTests);
            Assert.Equal(names, index.Entries.Select(e => e.Name).ToArray());
            index.Dispose();
            Assert.True(index.ImageReleasedForTests);
        }

        // Handles are closed once snapshots are disposed, so the directory can be removed.
        Directory.Delete(indexDir, recursive: true);
        Assert.False(Directory.Exists(indexDir));
    }

    [Fact]
    public void V3_MappedLoad_DeleteAfterDisposeAndFinalizerReleasesFileHandle()
    {
        using var ws = new TempWorkspace("v3-mapped-delete");
        string indexDir = ws.Dir("index");
        string root = @"C:\v3-mapped-delete";
        using (var built = FilenameIndex.FromEntries(root, [Entry("note.txt")]))
            built.Save(indexDir);
        string path = FilenameIndex.FilePathForRoot(root, indexDir);

        var mapped = FilenameIndex.TryLoad(root, indexDir, out string error);
        Assert.NotNull(mapped);
        Assert.Equal("", error);
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Windows refuses plain DeleteFile while a section maps the file; mapping must stay usable.
        }
        try
        {
            Directory.Delete(indexDir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Windows keeps the mapped file's directory entry until the snapshot is disposed.
        }
        Assert.Equal("note.txt", mapped!.Entries[0].Name);
        mapped.Dispose();
        Assert.True(mapped.ImageReleasedForTests);
        if (File.Exists(path)) File.Delete(path);
        Assert.False(File.Exists(path));
        if (Directory.Exists(indexDir)) Directory.Delete(indexDir, recursive: true);
        Assert.False(Directory.Exists(indexDir));

        // An undisposed mapped snapshot is still cleaned up by the finalizer, releasing the file handle.
        string finalizerDir = ws.Dir("index-finalizer");
        using (var built = FilenameIndex.FromEntries(root, [Entry("finalizer.txt")]))
            built.Save(finalizerDir);
        WeakReference weak = OpenMappedWithoutDispose(root, finalizerDir);
        for (int i = 0; i < 15 && weak.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(weak.IsAlive);
        Directory.Delete(finalizerDir, recursive: true);
        Assert.False(Directory.Exists(finalizerDir));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference OpenMappedWithoutDispose(string root, string indexDir)
    {
        var mapped = FilenameIndex.TryLoad(root, indexDir, out string error);
        Assert.NotNull(mapped);
        Assert.Equal("", error);
        Assert.Equal("finalizer.txt", mapped!.Entries[0].Name);
        return new WeakReference(mapped);
    }

    [Fact]
    public void V3_MappedLoad_DetectsEverySingleBytePayloadFlip()
    {
        using var ws = new TempWorkspace("v3-flip");
        string indexDir = ws.Dir("index");
        string root = @"C:\v3-flip";
        using (var built = FilenameIndex.FromEntries(root,
        [
            Entry("alpha.txt"),
            Entry("报告.docx", "财务"),
            Entry("large.bin", "", 5L * 1024 * 1024 * 1024),
        ]))
        {
            built.Save(indexDir);
        }
        string path = FilenameIndex.FilePathForRoot(root, indexDir);
        byte[] valid = File.ReadAllBytes(path);
        Assert.True(valid.Length > IndexV3Format.HeaderSize + 16);

        for (int i = IndexV3Format.HeaderSize; i < valid.Length; i++)
        {
            byte[] tampered = (byte[])valid.Clone();
            tampered[i] ^= (byte)(1 << (i & 7));
            File.WriteAllBytes(path, tampered);
            Assert.Null(FilenameIndex.TryLoad(root, indexDir, out string error));
            Assert.NotEmpty(error);
        }

        File.WriteAllBytes(path, valid);
        using var reloaded = FilenameIndex.TryLoad(root, indexDir, out string validError);
        Assert.NotNull(reloaded);
        Assert.Equal("", validError);
        Assert.Equal(3, reloaded!.EntryCount);
    }

    [Fact]
    public void V3_MappedLoad_RejectsCraftedBadStructureEvenWithValidChecksum()
    {
        using var ws = new TempWorkspace("v3-crafted");
        string indexDir = ws.Dir("index");
        string root = @"C:\v3-crafted";
        using (var built = FilenameIndex.FromEntries(root,
        [
            Entry("alpha.txt", "f1"),
            Entry("报告.docx", "财务"),
            Entry("large.bin", "f3", 5L * 1024 * 1024 * 1024),
        ]))
        {
            built.Save(indexDir);
        }
        string path = FilenameIndex.FilePathForRoot(root, indexDir);
        byte[] valid = File.ReadAllBytes(path);

        static uint HeaderU32(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));
        static void SetHeaderU32(byte[] bytes, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset, 4), value);
        static void FixChecksum(byte[] bytes)
        {
            ulong checksum = IndexV3Format.ComputeChecksum(bytes.AsSpan(IndexV3Format.HeaderSize));
            BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(IndexV3Format.HChecksum, 8), checksum);
        }
        void AssertRejected(Action<byte[]> mutate)
        {
            byte[] tampered = (byte[])valid.Clone();
            mutate(tampered);
            FixChecksum(tampered);
            IndexFileTestHelper.ReplaceFile(path, tampered);
            Assert.Null(FilenameIndex.TryLoad(root, indexDir, out string error));
            Assert.NotEmpty(error);
        }

        int nameDataOff = (int)HeaderU32(valid, IndexV3Format.HNameDataOffset);
        int nameDataLen = (int)HeaderU32(valid, IndexV3Format.HNameDataLength);
        int nameOffsetsOff = (int)HeaderU32(valid, IndexV3Format.HNameOffsetsOffset);
        int folderDataLen = (int)HeaderU32(valid, IndexV3Format.HFolderDataLength);
        int folderOffsetsOff = (int)HeaderU32(valid, IndexV3Format.HFolderOffsetsOffset);
        int folderCount = (int)HeaderU32(valid, IndexV3Format.HFolderCount);
        int nameCount = (int)HeaderU32(valid, IndexV3Format.HNameCount);
        int entryCount = (int)HeaderU32(valid, IndexV3Format.HEntryCount);
        Assert.True(nameCount >= 3);
        Assert.True(folderCount >= 2);

        // Name offsets: non-monotonic, out of bounds, and truncated record (< 9 bytes).
        AssertRejected(b => SetHeaderU32(b, nameOffsetsOff + 2 * 4, HeaderU32(b, nameOffsetsOff + 1 * 4)));
        AssertRejected(b => SetHeaderU32(b, nameOffsetsOff + 3 * 4, (uint)nameDataLen + 1));
        AssertRejected(b => SetHeaderU32(b, nameOffsetsOff + 1 * 4, HeaderU32(b, nameOffsetsOff) + 5));

        // Name record: varint length no longer matches remaining record length.
        AssertRejected(b => b[nameDataOff] = (byte)(b[nameDataOff] + 1));

        // Folder offsets: out of bounds and decreasing.
        AssertRejected(b => SetHeaderU32(b, folderOffsetsOff + folderCount * 4, (uint)folderDataLen + 1));
        AssertRejected(b =>
        {
            uint last = HeaderU32(b, folderOffsetsOff + folderCount * 4);
            Assert.True(last > 0);
            SetHeaderU32(b, folderOffsetsOff + 1 * 4, last);
        });

        // Entry columns: name ref range, reserved meta bits, folder id range, size sentinel without overflow.
        int nameRefsOff = (int)HeaderU32(valid, IndexV3Format.HNameRefsOffset);
        int metaOff = (int)HeaderU32(valid, IndexV3Format.HMetaOffset);
        int sizesOff = (int)HeaderU32(valid, IndexV3Format.HSizesOffset);
        int modSecOff = (int)HeaderU32(valid, IndexV3Format.HModSecOffset);
        int modFracOff = (int)HeaderU32(valid, IndexV3Format.HModFracOffset);
        AssertRejected(b => SetHeaderU32(b, nameRefsOff, (uint)nameCount));
        AssertRejected(b => SetHeaderU32(b, metaOff, HeaderU32(b, metaOff) | 0x80000000u));
        AssertRejected(b => SetHeaderU32(b, metaOff, (uint)folderCount));
        AssertRejected(b => SetHeaderU32(b, sizesOff, uint.MaxValue));
        AssertRejected(b =>
        {
            uint frac = 10_000_000u;
            b[modFracOff] = (byte)frac;
            b[modFracOff + 1] = (byte)(frac >> 8);
            b[modFracOff + 2] = (byte)(frac >> 16);
        });

        // Overflow table entry index out of range.
        int sizeOvCount = (int)HeaderU32(valid, IndexV3Format.HSizeOverflowCount);
        int sizeOvOff = (int)HeaderU32(valid, IndexV3Format.HSizeOverflowOffset);
        Assert.True(sizeOvCount >= 1);
        AssertRejected(b => SetHeaderU32(b, sizeOvOff, (uint)entryCount));

        // Restoring the original valid bytes still loads.
        IndexFileTestHelper.ReplaceFile(path, valid);
        using var reloaded = FilenameIndex.TryLoad(root, indexDir, out string validError);
        Assert.NotNull(reloaded);
        Assert.Equal("", validError);
        Assert.Equal(3, reloaded!.EntryCount);
    }

    [Fact]
    public void V3_Checksum_MatchesScalarCrc32CReferenceAndIsDeterministic()
    {
        int[] lengths = [0, 1, 2, 3, 7, 8, 9, 15, 16, 17, 31, 32, 33, 63, 64, 65, 257, 4099, 100_003];
        foreach (int length in lengths)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < data.Length; i++) data[i] = (byte)(i * 31 + 7);
            ulong expected = ReferenceChecksum(data);
            ulong first = IndexV3Format.ComputeChecksum(data);
            ulong second = IndexV3Format.ComputeChecksum(data);
            Assert.Equal(expected, first);
            Assert.Equal(first, second);
        }

        // Known CRC32C check vector ("123456789" -> 0xE3069283), verified through the split-half checksum layout.
        byte[] vector = "123456789"u8.ToArray();
        Assert.Equal(0xE3069283u, ReferenceCrc32C(vector));
        Assert.Equal(ReferenceChecksum(vector), IndexV3Format.ComputeChecksum(vector));
    }

    static ulong ReferenceChecksum(ReadOnlySpan<byte> data)
    {
        int split = data.Length >> 1;
        uint high = ReferenceCrc32C(data[..split]);
        uint low = ReferenceCrc32C(data[split..]);
        return ((ulong)high << 32) | low;
    }

    static uint ReferenceCrc32C(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0x82F63B78u : crc >> 1;
        }
        return ~crc;
    }
}
