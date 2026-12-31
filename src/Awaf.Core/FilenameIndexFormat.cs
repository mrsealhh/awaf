using System.Buffers;
using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Threading.Tasks;

namespace Awaf.Core;

/// <summary>Constants and helpers shared by the v3 memory-mapped columnar filename index format.</summary>
internal static unsafe class IndexV3Format
{
    public const int Version = 3;
    public const int HeaderSize = 192;
    public const int Alignment = 8;
    public const int MaxFileBytes = 1024 * 1024 * 1024;
    public const int MaxEntryCount = 5_000_000;
    public const int MaxFolderCount = 1_000_000;
    public const int MaxNameCount = 5_000_000;

    // Header offsets (all little-endian).
    public const int HMagic = 0;
    public const int HVersion = 8;
    public const int HHeaderSize = 12;
    public const int HFileLength = 16;
    public const int HChecksum = 24;
    public const int HBuiltAt = 32;
    public const int HFlags = 40;
    public const int HDirs = 44;
    public const int HEntryCount = 48;
    public const int HFolderCount = 52;
    public const int HNameCount = 56;
    public const int HRootOffset = 60;
    public const int HRootLength = 64;
    public const int HReserved = 68;
    public const int HTotalNameChars = 72;
    public const int HNameRefsOffset = 80;
    public const int HNameRefsLength = 84;
    public const int HMetaOffset = 88;
    public const int HMetaLength = 92;
    public const int HSizesOffset = 96;
    public const int HSizesLength = 100;
    public const int HModSecOffset = 104;
    public const int HModSecLength = 108;
    public const int HModFracOffset = 112;
    public const int HModFracLength = 116;
    public const int HCreSecOffset = 120;
    public const int HCreSecLength = 124;
    public const int HCreFracOffset = 128;
    public const int HCreFracLength = 132;
    public const int HNameDataOffset = 136;
    public const int HNameDataLength = 140;
    public const int HNameOffsetsOffset = 144;
    public const int HNameOffsetsLength = 148;
    public const int HFolderDataOffset = 152;
    public const int HFolderDataLength = 156;
    public const int HFolderOffsetsOffset = 160;
    public const int HFolderOffsetsLength = 164;
    public const int HSizeOverflowCount = 168;
    public const int HSizeOverflowOffset = 172;
    public const int HModOverflowCount = 176;
    public const int HModOverflowOffset = 180;
    public const int HCreOverflowCount = 184;
    public const int HCreOverflowOffset = 188;

    public const uint MetaFolderMask = (1u << 20) - 1;
    public const int MetaFlagsShift = 20;
    public const uint MetaFlagsMask = 0x1F;
    public const int MetaKindShift = 25;
    public const uint MetaKindMask = 0x1F;
    public const uint MetaReservedMask = 0xC0000000u;

    public const int NameRefStride = 4;
    public const int MetaStride = 4;
    public const int SizeStride = 4;
    public const int TimestampSecStride = 4;
    public const int TimestampFracStride = 3;
    public const int OverflowStride = 12;
    public const int EntryBytes = NameRefStride + MetaStride + SizeStride +
        TimestampSecStride + TimestampFracStride + TimestampSecStride + TimestampFracStride;

    public const long UnixEpochTicks = 621355968000000000L;
    public const long TicksPerSecond = 10_000_000L;
    public const long MaxInlineTimestampTicks =
        UnixEpochTicks + (long)(uint.MaxValue - 1) * TicksPerSecond + (TicksPerSecond - 1);

    public static ReadOnlySpan<byte> Magic => "AWAFIDX\0"u8;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint U32(byte* p) => BinaryPrimitives.ReadUInt32LittleEndian(new ReadOnlySpan<byte>(p, 4));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong U64(byte* p) => BinaryPrimitives.ReadUInt64LittleEndian(new ReadOnlySpan<byte>(p, 8));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long I64(byte* p) => BinaryPrimitives.ReadInt64LittleEndian(new ReadOnlySpan<byte>(p, 8));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint U24(byte* p) => (uint)p[0] | ((uint)p[1] << 8) | ((uint)p[2] << 16);

    public static void WriteU32(byte* p, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(new Span<byte>(p, 4), v);
    public static void WriteU64(byte* p, ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(new Span<byte>(p, 8), v);
    public static void WriteI64(byte* p, long v) => BinaryPrimitives.WriteInt64LittleEndian(new Span<byte>(p, 8), v);
    public static void WriteU24(byte* p, uint v)
    {
        p[0] = (byte)v;
        p[1] = (byte)(v >> 8);
        p[2] = (byte)(v >> 16);
    }

    static readonly uint[] s_crc32cTable = CreateCrc32cTable();

    static uint[] CreateCrc32cTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint c = i;
            for (int bit = 0; bit < 8; bit++)
                c = (c & 1) != 0 ? (c >> 1) ^ 0x82F63B78u : c >> 1;
            table[i] = c;
        }
        return table;
    }

    /// <summary>
    /// Deterministic 64-bit payload integrity checksum: two independent CRC32C lanes over the split halves
    /// (hardware accelerated on SSE4.2/Arm with an identical scalar fallback). Detects any single-byte flip.
    /// </summary>
    public static ulong ComputeChecksum(ReadOnlySpan<byte> data)
    {
        int split = data.Length >> 1;
        uint crcA = uint.MaxValue;
        uint crcB = uint.MaxValue;
        fixed (byte* p0 = data)
        {
            byte* a = p0;
            byte* endA = p0 + split;
            byte* b = endA;
            byte* endB = p0 + data.Length;
            if (Sse42.X64.IsSupported)
            {
                // Interleave both halves so the two CRC dependency chains hide each other's latency.
                ulong ca = crcA;
                ulong cb = crcB;
                int pairs = split >> 3;
                for (int i = 0; i < pairs; i++)
                {
                    ca = Sse42.X64.Crc32(ca, Unsafe.ReadUnaligned<ulong>(a));
                    a += 8;
                    cb = Sse42.X64.Crc32(cb, Unsafe.ReadUnaligned<ulong>(b));
                    b += 8;
                }
                crcA = (uint)ca;
                crcB = (uint)cb;
                while (a < endA) crcA = Sse42.Crc32(crcA, *a++);
                while (b < endB) crcB = Sse42.Crc32(crcB, *b++);
            }
            else if (Crc32.IsSupported)
            {
                int pairs = split >> 2;
                for (int i = 0; i < pairs; i++)
                {
                    crcA = Crc32.ComputeCrc32C(crcA, Unsafe.ReadUnaligned<uint>(a));
                    a += 4;
                    crcB = Crc32.ComputeCrc32C(crcB, Unsafe.ReadUnaligned<uint>(b));
                    b += 4;
                }
                while (a < endA) crcA = Crc32.ComputeCrc32C(crcA, *a++);
                while (b < endB) crcB = Crc32.ComputeCrc32C(crcB, *b++);
            }
            else
            {
                uint[] table = s_crc32cTable;
                while (a < endA) crcA = (crcA >> 8) ^ table[(crcA ^ *a++) & 0xFF];
                while (b < endB) crcB = (crcB >> 8) ^ table[(crcB ^ *b++) & 0xFF];
            }
        }
        return ((ulong)~crcA << 32) | ~crcB;
    }

    /// <summary>Single-lane CRC32C (hardware accelerated with an identical scalar fallback).</summary>
    internal static uint ComputeCrc32C(ReadOnlySpan<byte> data)
    {
        uint crc = uint.MaxValue;
        fixed (byte* p0 = data)
        {
            byte* p = p0;
            byte* end = p0 + data.Length;
            if (Sse42.X64.IsSupported)
            {
                ulong c = crc;
                while (p + 8 <= end)
                {
                    c = Sse42.X64.Crc32(c, Unsafe.ReadUnaligned<ulong>(p));
                    p += 8;
                }
                crc = (uint)c;
                while (p < end) crc = Sse42.Crc32(crc, *p++);
            }
            else if (Crc32.IsSupported)
            {
                while (p + 4 <= end)
                {
                    crc = Crc32.ComputeCrc32C(crc, Unsafe.ReadUnaligned<uint>(p));
                    p += 4;
                }
                while (p < end) crc = Crc32.ComputeCrc32C(crc, *p++);
            }
            else
            {
                uint[] table = s_crc32cTable;
                while (p < end) crc = (crc >> 8) ^ table[(crc ^ *p++) & 0xFF];
            }
        }
        return ~crc;
    }

    public static bool TryParseNameRecord(ReadOnlySpan<byte> record, out int prefixLength, out ulong mask, out int utf8Length)
    {
        prefixLength = 0;
        mask = 0;
        utf8Length = 0;
        int value = 0;
        int shift = 0;
        int i = 0;
        while (true)
        {
            if (i >= record.Length || shift > 28) return false;
            byte b = record[i++];
            value |= (int)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) break;
            shift += 7;
        }
        if (value < 0 || record.Length - i < 8) return false;
        mask = BinaryPrimitives.ReadUInt64LittleEndian(record.Slice(i, 8));
        i += 8;
        if (value != record.Length - i) return false;
        prefixLength = i;
        utf8Length = value;
        return true;
    }

    public static bool TryParseNameRecord(byte* record, int recordLength, out int prefixLength, out ulong mask)
    {
        prefixLength = 0;
        mask = 0;
        int value = 0;
        int shift = 0;
        int i = 0;
        while (true)
        {
            if (i >= recordLength || shift > 28) return false;
            byte b = record[i++];
            value |= (int)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) break;
            shift += 7;
        }
        if (value < 0 || recordLength - i < 8) return false;
        mask = U64(record + i);
        i += 8;
        if (value != recordLength - i) return false;
        prefixLength = i;
        return true;
    }

    public static int VarIntSize(int value)
    {
        int size = 1;
        uint v = (uint)value;
        while (v >= 0x80)
        {
            size++;
            v >>= 7;
        }
        return size;
    }

    public static int Utf16LengthFromUtf8(ReadOnlySpan<byte> utf8)
    {
        int count = 0;
        int i = 0;
        while (i < utf8.Length)
        {
            byte b = utf8[i];
            if (b < 0x80) { i += 1; count += 1; }
            else if ((b & 0xE0) == 0xC0) { i += 2; count += 1; }
            else if ((b & 0xF0) == 0xE0) { i += 3; count += 1; }
            else if ((b & 0xF8) == 0xF0) { i += 4; count += 2; }
            else { i += 1; count += 1; }
        }
        return count;
    }

    public static int Align(int value)
    {
        long aligned = ((long)value + (Alignment - 1)) & ~(Alignment - 1L);
        if (aligned > int.MaxValue) throw new InvalidOperationException("索引数据过大，无法保存。");
        return (int)aligned;
    }
}

/// <summary>Owns the native buffer or memory-mapped view backing one immutable index snapshot.</summary>
internal sealed unsafe class IndexImage
{
    byte* _ptr;
    readonly int _length;
    readonly bool _native;
    MemoryMappedViewAccessor? _view;
    MemoryMappedFile? _mmf;
    FileStream? _fs;
    int _refs = 1;
    int _disposed;

    IndexImage(byte* ptr, int length, bool native, MemoryMappedViewAccessor? view, MemoryMappedFile? mmf, FileStream? fs)
    {
        _ptr = ptr;
        _length = length;
        _native = native;
        _view = view;
        _mmf = mmf;
        _fs = fs;
    }

    public static IndexImage CreateNative(byte* ptr, int length)
    {
        GC.AddMemoryPressure(length);
        return new IndexImage(ptr, length, native: true, null, null, null);
    }

    public static IndexImage CreateMapped(byte* ptr, int length, MemoryMappedViewAccessor view, MemoryMappedFile mmf, FileStream? fs)
    {
        GC.AddMemoryPressure(length);
        return new IndexImage(ptr, length, native: false, view, mmf, fs);
    }

    ~IndexImage()
    {
        DisposeCore();
    }

    public byte* Pointer => _ptr;
    public int Length => _length;
    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public bool TryAddRef()
    {
        while (true)
        {
            if (Volatile.Read(ref _disposed) != 0) return false;
            int refs = Volatile.Read(ref _refs);
            if (refs <= 0) return false;
            if (Interlocked.CompareExchange(ref _refs, refs + 1, refs) == refs) return true;
        }
    }

    public void Release()
    {
        if (Interlocked.Decrement(ref _refs) == 0) DisposeCore();
    }

    void DisposeCore()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        if (_view is not null)
        {
            try { _view.SafeMemoryMappedViewHandle.ReleasePointer(); } catch { }
            _view.Dispose();
            _view = null;
        }
        _mmf?.Dispose();
        _mmf = null;
        _fs?.Dispose();
        _fs = null;
        if (_native && _ptr is not null)
        {
            NativeMemory.Free(_ptr);
            _ptr = null;
        }
        _ptr = null;
        GC.RemoveMemoryPressure(_length);
    }
}

/// <summary>Read-only typed view over the mapped/native columnar layout; allocates nothing per entry.</summary>
internal readonly unsafe struct IndexEntryView
{
    readonly byte* _base;

    public readonly int EntryCount;
    public readonly int FolderCount;
    public readonly int DistinctNameCount;

    readonly int _nameRefsOff;
    readonly int _metaOff;
    readonly int _sizesOff;
    readonly int _modSecOff;
    readonly int _modFracOff;
    readonly int _creSecOff;
    readonly int _creFracOff;
    readonly int _nameDataOff;
    readonly int _nameDataLen;
    readonly int _nameOffsetsOff;
    readonly int _folderDataOff;
    readonly int _folderDataLen;
    readonly int _folderOffsetsOff;
    readonly int _sizeOvOff;
    readonly int _sizeOvCount;
    readonly int _modOvOff;
    readonly int _modOvCount;
    readonly int _creOvOff;
    readonly int _creOvCount;

    public IndexEntryView(IndexImage image)
    {
        byte* p = image.Pointer;
        _base = p;
        EntryCount = (int)IndexV3Format.U32(p + IndexV3Format.HEntryCount);
        FolderCount = (int)IndexV3Format.U32(p + IndexV3Format.HFolderCount);
        DistinctNameCount = (int)IndexV3Format.U32(p + IndexV3Format.HNameCount);
        _nameRefsOff = (int)IndexV3Format.U32(p + IndexV3Format.HNameRefsOffset);
        _metaOff = (int)IndexV3Format.U32(p + IndexV3Format.HMetaOffset);
        _sizesOff = (int)IndexV3Format.U32(p + IndexV3Format.HSizesOffset);
        _modSecOff = (int)IndexV3Format.U32(p + IndexV3Format.HModSecOffset);
        _modFracOff = (int)IndexV3Format.U32(p + IndexV3Format.HModFracOffset);
        _creSecOff = (int)IndexV3Format.U32(p + IndexV3Format.HCreSecOffset);
        _creFracOff = (int)IndexV3Format.U32(p + IndexV3Format.HCreFracOffset);
        _nameDataOff = (int)IndexV3Format.U32(p + IndexV3Format.HNameDataOffset);
        _nameDataLen = (int)IndexV3Format.U32(p + IndexV3Format.HNameDataLength);
        _nameOffsetsOff = (int)IndexV3Format.U32(p + IndexV3Format.HNameOffsetsOffset);
        _folderDataOff = (int)IndexV3Format.U32(p + IndexV3Format.HFolderDataOffset);
        _folderDataLen = (int)IndexV3Format.U32(p + IndexV3Format.HFolderDataLength);
        _folderOffsetsOff = (int)IndexV3Format.U32(p + IndexV3Format.HFolderOffsetsOffset);
        _sizeOvOff = (int)IndexV3Format.U32(p + IndexV3Format.HSizeOverflowOffset);
        _sizeOvCount = (int)IndexV3Format.U32(p + IndexV3Format.HSizeOverflowCount);
        _modOvOff = (int)IndexV3Format.U32(p + IndexV3Format.HModOverflowOffset);
        _modOvCount = (int)IndexV3Format.U32(p + IndexV3Format.HModOverflowCount);
        _creOvOff = (int)IndexV3Format.U32(p + IndexV3Format.HCreOverflowOffset);
        _creOvCount = (int)IndexV3Format.U32(p + IndexV3Format.HCreOverflowCount);
    }

    internal byte* NameDataPointer => _base + _nameDataOff;
    internal int NameDataLength => _nameDataLen;
    internal byte* NameOffsetsPointer => _base + _nameOffsetsOff;
    internal byte* FolderDataPointer => _base + _folderDataOff;
    internal int FolderDataLength => _folderDataLen;
    internal byte* FolderOffsetsPointer => _base + _folderOffsetsOff;

    public uint NameRef(int i) => IndexV3Format.U32(_base + _nameRefsOff + (long)i * 4);
    public uint Meta(int i) => IndexV3Format.U32(_base + _metaOff + (long)i * 4);
    public uint FolderId(int i) => Meta(i) & IndexV3Format.MetaFolderMask;
    public byte Flags(int i) => (byte)((Meta(i) >> IndexV3Format.MetaFlagsShift) & IndexV3Format.MetaFlagsMask);
    public FileKind Kind(int i) => (FileKind)((Meta(i) >> IndexV3Format.MetaKindShift) & IndexV3Format.MetaKindMask);

    public uint SizeRaw(int i) => IndexV3Format.U32(_base + _sizesOff + (long)i * 4);
    public uint ModifiedSecondsRaw(int i) => IndexV3Format.U32(_base + _modSecOff + (long)i * 4);
    public uint ModifiedFractionRaw(int i) => IndexV3Format.U24(_base + _modFracOff + (long)i * 3);
    public uint CreatedSecondsRaw(int i) => IndexV3Format.U32(_base + _creSecOff + (long)i * 4);
    public uint CreatedFractionRaw(int i) => IndexV3Format.U24(_base + _creFracOff + (long)i * 3);

    public long Size(int i)
    {
        uint raw = SizeRaw(i);
        if (raw != uint.MaxValue) return raw;
        return LookupOverflow(_sizeOvOff, _sizeOvCount, i);
    }

    public long ModifiedTicks(int i) => DecodeTimestamp(_modSecOff, _modFracOff, _modOvOff, _modOvCount, i);
    public long CreatedTicks(int i) => DecodeTimestamp(_creSecOff, _creFracOff, _creOvOff, _creOvCount, i);

    long DecodeTimestamp(int secOff, int fracOff, int ovOff, int ovCount, int i)
    {
        uint sec = IndexV3Format.U32(_base + secOff + (long)i * 4);
        if (sec == uint.MaxValue) return LookupOverflow(ovOff, ovCount, i);
        uint frac = IndexV3Format.U24(_base + fracOff + (long)i * 3);
        return IndexV3Format.UnixEpochTicks + (long)sec * IndexV3Format.TicksPerSecond + frac;
    }

    long LookupOverflow(int ovOff, int ovCount, int entryIndex)
    {
        int lo = 0, hi = ovCount - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            byte* p = _base + ovOff + (long)mid * IndexV3Format.OverflowStride;
            int idx = (int)IndexV3Format.U32(p);
            if (idx == entryIndex) return IndexV3Format.I64(p + 4);
            if (idx < entryIndex) lo = mid + 1;
            else hi = mid - 1;
        }
        throw new InvalidDataException("索引溢出表无效。");
    }

    ReadOnlySpan<byte> NameRecord(uint nameRef)
    {
        if (nameRef >= (uint)DistinctNameCount) throw new InvalidDataException("索引文件名引用无效。");
        byte* offs = _base + _nameOffsetsOff;
        uint start = IndexV3Format.U32(offs + (long)nameRef * 4);
        uint end = IndexV3Format.U32(offs + (long)(nameRef + 1) * 4);
        if (end < start || end > (uint)_nameDataLen) throw new InvalidDataException("索引文件名偏移无效。");
        return new ReadOnlySpan<byte>(_base + _nameDataOff + start, (int)(end - start));
    }

    public ReadOnlySpan<byte> NameUtf8(uint nameRef)
    {
        ReadOnlySpan<byte> record = NameRecord(nameRef);
        if (!IndexV3Format.TryParseNameRecord(record, out int prefix, out _, out int length))
            throw new InvalidDataException("索引文件名记录无效。");
        return record.Slice(prefix, length);
    }

    public ulong NameMask(uint nameRef)
    {
        ReadOnlySpan<byte> record = NameRecord(nameRef);
        if (!IndexV3Format.TryParseNameRecord(record, out _, out ulong mask, out _))
            throw new InvalidDataException("索引文件名记录无效。");
        return mask;
    }

    public string GetNameString(uint nameRef) => Encoding.UTF8.GetString(NameUtf8(nameRef));

    public ReadOnlySpan<byte> FolderUtf8(uint folderId)
    {
        if (folderId >= (uint)FolderCount) throw new InvalidDataException("索引文件夹引用无效。");
        byte* offs = _base + _folderOffsetsOff;
        uint start = IndexV3Format.U32(offs + (long)folderId * 4);
        uint end = IndexV3Format.U32(offs + (long)(folderId + 1) * 4);
        if (end < start || end > (uint)_folderDataLen) throw new InvalidDataException("索引文件夹偏移无效。");
        return new ReadOnlySpan<byte>(_base + _folderDataOff + start, (int)(end - start));
    }

    public string GetFolderString(uint folderId) => Encoding.UTF8.GetString(FolderUtf8(folderId));

    public int DecodeName(uint nameRef, Span<char> destination)
    {
        ReadOnlySpan<byte> utf8 = NameUtf8(nameRef);
        if (utf8.Length > destination.Length) return -1;
        return Encoding.UTF8.GetChars(utf8, destination);
    }

    public int DecodeFolder(uint folderId, Span<char> destination)
    {
        ReadOnlySpan<byte> utf8 = FolderUtf8(folderId);
        if (utf8.Length > destination.Length) return -1;
        return Encoding.UTF8.GetChars(utf8, destination);
    }
}

internal sealed unsafe class NativeByteBuffer : IDisposable
{
    byte* _ptr;
    long _length;
    long _capacity;

    public NativeByteBuffer(long initialCapacity = 256)
    {
        _capacity = Math.Max(0, initialCapacity);
        if (_capacity > 0)
        {
            _ptr = (byte*)NativeMemory.AllocZeroed((nuint)_capacity);
            if (_ptr is null) throw new OutOfMemoryException();
        }
    }

    public byte* Pointer => _ptr;
    public long Length => _length;

    public uint ReadU32(long offset) => IndexV3Format.U32(_ptr + offset);

    void Ensure(long extra)
    {
        long need = _length + extra;
        if (need <= _capacity) return;
        long cap = _capacity == 0 ? 256 : _capacity;
        while (cap < need)
        {
            if (cap > int.MaxValue / 2) { cap = need; break; }
            cap *= 2;
        }
        if (cap > int.MaxValue) throw new InvalidOperationException("索引数据过大。");
        byte* np = (byte*)NativeMemory.Realloc(_ptr, (nuint)cap);
        if (np is null) throw new OutOfMemoryException();
        _ptr = np;
        _capacity = cap;
    }

    public void Clear() => _length = 0;

    public void AppendU32(uint value)
    {
        Ensure(4);
        IndexV3Format.WriteU32(_ptr + _length, value);
        _length += 4;
    }

    public void AppendU24(uint value)
    {
        Ensure(3);
        IndexV3Format.WriteU24(_ptr + _length, value);
        _length += 3;
    }

    public void AppendBytes(ReadOnlySpan<byte> value)
    {
        if (value.Length == 0) return;
        Ensure(value.Length);
        value.CopyTo(new Span<byte>(_ptr + _length, value.Length));
        _length += value.Length;
    }

    public void AppendPointer(byte* source, int length)
    {
        if (length <= 0) return;
        Ensure(length);
        Buffer.MemoryCopy(source, _ptr + _length, length, length);
        _length += length;
    }

    public void Dispose()
    {
        if (_ptr is not null)
        {
            NativeMemory.Free(_ptr);
            _ptr = null;
        }
        _length = 0;
        _capacity = 0;
    }
}

/// <summary>Growable UTF-8 pool with exact dedup via a native open-addressed hash table.</summary>
internal sealed unsafe class Utf8Pool : IDisposable
{
    readonly bool _names;
    readonly NativeByteBuffer _data = new(1024);
    readonly NativeByteBuffer _offsets = new(256);
    readonly NativeByteBuffer? _charLengths;
    byte* _table;
    uint _cap;
    uint _count;

    public Utf8Pool(bool names)
    {
        _names = names;
        _offsets.AppendU32(0);
        if (names) _charLengths = new NativeByteBuffer(256);
    }

    public int Count => (int)_count;
    public byte* DataPointer => _data.Pointer;
    public int DataLength => (int)_data.Length;
    public byte* OffsetsPointer => _offsets.Pointer;
    public int OffsetsLength => (int)_offsets.Length;

    static uint Fnv32(ReadOnlySpan<byte> data)
    {
        uint h = 2166136261;
        foreach (byte b in data)
        {
            h ^= b;
            h *= 16777619;
        }
        return h;
    }

    static void WriteVarInt(NativeByteBuffer buffer, int value)
    {
        uint v = (uint)value;
        while (v >= 0x80)
        {
            buffer.AppendBytes([(byte)(v | 0x80)]);
            v >>= 7;
        }
        buffer.AppendBytes([(byte)v]);
    }

    void AllocTable(uint newCap)
    {
        byte* nt = (byte*)NativeMemory.AllocZeroed((nuint)newCap * 4);
        if (nt is null) throw new OutOfMemoryException();
        if (_table is not null)
        {
            for (uint i = 0; i < _cap; i++)
            {
                uint idxp = IndexV3Format.U32(_table + (long)i * 4);
                if (idxp == 0) continue;
                uint r = idxp - 1;
                uint hash = HashRecord(r);
                InsertInto(nt, newCap, hash, r);
            }
            NativeMemory.Free(_table);
        }
        _table = nt;
        _cap = newCap;
    }

    void EnsureTableFor(uint needed)
    {
        while (_cap == 0 || (long)needed * 10 >= (long)_cap * 7)
        {
            uint newCap = _cap == 0 ? 1024u : _cap * 2u;
            if (newCap <= _cap) throw new InvalidOperationException("索引名称表过大。");
            AllocTable(newCap);
        }
    }

    static void InsertInto(byte* table, uint cap, uint hash, uint refIndex)
    {
        uint mask = cap - 1;
        uint slot = hash & mask;
        while (true)
        {
            byte* p = table + (long)slot * 4;
            if (IndexV3Format.U32(p) == 0)
            {
                IndexV3Format.WriteU32(p, refIndex + 1);
                return;
            }
            slot = (slot + 1) & mask;
        }
    }

    (uint Start, uint End) OffsetsOf(uint refIndex)
    {
        byte* offs = _offsets.Pointer;
        return (IndexV3Format.U32(offs + (long)refIndex * 4), IndexV3Format.U32(offs + (long)(refIndex + 1) * 4));
    }

    uint HashRecord(uint refIndex)
    {
        var (start, end) = OffsetsOf(refIndex);
        int len = (int)(end - start);
        byte* rec = _data.Pointer + start;
        if (_names)
        {
            if (!IndexV3Format.TryParseNameRecord(rec, len, out int prefix, out _)) return 0;
            return Fnv32(new ReadOnlySpan<byte>(rec + prefix, len - prefix));
        }
        return Fnv32(new ReadOnlySpan<byte>(rec, len));
    }

    bool RecordEquals(uint refIndex, ReadOnlySpan<byte> utf8)
    {
        var (start, end) = OffsetsOf(refIndex);
        int len = (int)(end - start);
        byte* rec = _data.Pointer + start;
        if (_names)
        {
            if (!IndexV3Format.TryParseNameRecord(rec, len, out int prefix, out _)) return false;
            if (len - prefix != utf8.Length) return false;
            return utf8.SequenceEqual(new ReadOnlySpan<byte>(rec + prefix, utf8.Length));
        }
        if (len != utf8.Length) return false;
        return utf8.SequenceEqual(new ReadOnlySpan<byte>(rec, len));
    }

    public uint Intern(ReadOnlySpan<byte> utf8, ulong mask, int utf16Length)
    {
        uint hash = Fnv32(utf8);
        EnsureTableFor(_count + 1);
        uint maskCap = _cap - 1;
        uint slot = hash & maskCap;
        uint emptySlot = slot;
        bool foundEmpty = false;
        while (true)
        {
            byte* p = _table + (long)slot * 4;
            uint idxp = IndexV3Format.U32(p);
            if (idxp == 0)
            {
                emptySlot = slot;
                foundEmpty = true;
                break;
            }
            uint r = idxp - 1;
            if (HashRecord(r) == hash && RecordEquals(r, utf8)) return r;
            slot = (slot + 1) & maskCap;
        }
        if (!foundEmpty) throw new InvalidOperationException("索引名称表无效。");
        uint newRef = _count;
        if (_names)
        {
            WriteVarInt(_data, utf8.Length);
            Span<byte> maskBytes = stackalloc byte[8];
            BinaryPrimitives.WriteUInt64LittleEndian(maskBytes, mask);
            _data.AppendBytes(maskBytes);
        }
        _data.AppendBytes(utf8);
        uint end = (uint)_data.Length;
        _offsets.AppendU32(end);
        _charLengths?.AppendU32((uint)utf16Length);
        _count++;
        IndexV3Format.WriteU32(_table + (long)emptySlot * 4, newRef + 1);
        return newRef;
    }

    public void ImportExisting(byte* data, int dataLength, byte* offsets, uint count)
    {
        if (_count != 0 || _data.Length != 0) throw new InvalidOperationException("名称池已初始化。");
        _data.AppendPointer(data, dataLength);
        _charLengths?.Clear();
        _offsets.Clear();
        _offsets.AppendPointer(offsets, checked((int)((count + 1) * 4)));
        if (count > 0)
        {
            EnsureTableFor(count);
            for (uint i = 0; i < count; i++)
            {
                uint start = IndexV3Format.U32(offsets + (long)i * 4);
                uint end = IndexV3Format.U32(offsets + (long)(i + 1) * 4);
                int len = (int)(end - start);
                byte* rec = data + start;
                if (_names)
                {
                    if (!IndexV3Format.TryParseNameRecord(rec, len, out int prefix, out _))
                        throw new InvalidDataException("索引文件名记录无效。");
                    ReadOnlySpan<byte> utf8 = new(rec + prefix, len - prefix);
                    _charLengths!.AppendU32((uint)IndexV3Format.Utf16LengthFromUtf8(utf8));
                    uint hash = Fnv32(utf8);
                    InsertInto(_table, _cap, hash, i);
                }
                else
                {
                    uint hash = Fnv32(new ReadOnlySpan<byte>(rec, len));
                    InsertInto(_table, _cap, hash, i);
                }
            }
        }
        _count = count;
    }

    public uint GetCharLength(uint refIndex)
    {
        if (_charLengths is null) return 0;
        return _charLengths.ReadU32((long)refIndex * 4);
    }

    public void Dispose()
    {
        _data.Dispose();
        _offsets.Dispose();
        _charLengths?.Dispose();
        if (_table is not null)
        {
            NativeMemory.Free(_table);
            _table = null;
        }
        _cap = 0;
        _count = 0;
    }
}

internal readonly struct OverflowPair
{
    public readonly uint EntryIndex;
    public readonly long Value;
    public OverflowPair(uint entryIndex, long value) { EntryIndex = entryIndex; Value = value; }
}

/// <summary>Builds compact native columns and freezes them into the contiguous v3 file image.</summary>
internal sealed unsafe class FilenameIndexBuilder : IDisposable
{
    readonly Utf8Pool _names = new(true);
    readonly Utf8Pool _folders = new(false);
    readonly NativeByteBuffer _nameRefs = new();
    readonly NativeByteBuffer _metas = new();
    readonly NativeByteBuffer _sizes = new();
    readonly NativeByteBuffer _modSecs = new();
    readonly NativeByteBuffer _modFracs = new();
    readonly NativeByteBuffer _creSecs = new();
    readonly NativeByteBuffer _creFracs = new();
    readonly List<OverflowPair> _sizeOverflow = [];
    readonly List<OverflowPair> _modOverflow = [];
    readonly List<OverflowPair> _creOverflow = [];
    int _entryCount;
    ulong _totalNameChars;
    bool _frozen;

    public int EntryCount => _entryCount;
    public int NameCount => _names.Count;
    public int FolderCount => _folders.Count;

    uint InternName(string name)
    {
        int byteCount = Encoding.UTF8.GetByteCount(name);
        if (byteCount <= 1024)
        {
            Span<byte> utf8 = stackalloc byte[byteCount];
            Encoding.UTF8.GetBytes(name, utf8);
            return _names.Intern(utf8, NameMask.Compute(utf8), name.Length);
        }
        byte[] rented = ArrayPool<byte>.Shared.Rent(byteCount);
        try
        {
            Span<byte> utf8 = rented.AsSpan(0, byteCount);
            Encoding.UTF8.GetBytes(name, utf8);
            return _names.Intern(utf8, NameMask.Compute(utf8), name.Length);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    uint InternFolder(string folder)
    {
        int byteCount = Encoding.UTF8.GetByteCount(folder);
        if (byteCount <= 1024)
        {
            Span<byte> utf8 = stackalloc byte[byteCount];
            Encoding.UTF8.GetBytes(folder, utf8);
            return _folders.Intern(utf8, 0, 0);
        }
        byte[] rented = ArrayPool<byte>.Shared.Rent(byteCount);
        try
        {
            Span<byte> utf8 = rented.AsSpan(0, byteCount);
            Encoding.UTF8.GetBytes(folder, utf8);
            return _folders.Intern(utf8, 0, 0);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    void AppendSize(long size)
    {
        if (size >= 0 && (ulong)size < uint.MaxValue)
        {
            _sizes.AppendU32((uint)size);
        }
        else
        {
            _sizes.AppendU32(uint.MaxValue);
            _sizeOverflow.Add(new OverflowPair((uint)_entryCount, size));
        }
    }

    void AppendTimestamp(long ticks, NativeByteBuffer secs, NativeByteBuffer fracs, List<OverflowPair> overflow)
    {
        if (ticks >= IndexV3Format.UnixEpochTicks && ticks <= IndexV3Format.MaxInlineTimestampTicks)
        {
            long delta = ticks - IndexV3Format.UnixEpochTicks;
            uint sec = (uint)(delta / IndexV3Format.TicksPerSecond);
            uint frac = (uint)(delta % IndexV3Format.TicksPerSecond);
            secs.AppendU32(sec);
            fracs.AppendU24(frac);
        }
        else
        {
            secs.AppendU32(uint.MaxValue);
            fracs.AppendU24(0);
            overflow.Add(new OverflowPair((uint)_entryCount, ticks));
        }
    }

    public void AppendEntry(in IndexEntry entry)
    {
        if (entry.Name is null) throw new ArgumentException("Index entry names cannot be null.", nameof(entry));
        if (_entryCount >= IndexV3Format.MaxEntryCount) throw new ArgumentOutOfRangeException(nameof(entry));
        int kind = (int)entry.Kind;
        if (kind < 0 || kind > 31) throw new ArgumentException("Index entry kind is invalid.", nameof(entry));
        uint nameRef = InternName(entry.Name);
        uint folderId = InternFolder(entry.RelativeFolder ?? "");
        if (folderId >= (1u << 20) || folderId >= IndexV3Format.MaxFolderCount)
            throw new InvalidOperationException("索引文件夹数量超出限制。");
        byte fl = 0;
        if (entry.IsDirectory) fl |= 1;
        if (entry.IsHidden) fl |= 2;
        if (entry.IsSystem) fl |= 4;
        if (entry.IsReparsePoint) fl |= 8;
        if (entry.InHiddenFolder) fl |= 16;
        uint meta = (folderId & IndexV3Format.MetaFolderMask) |
            ((uint)fl << IndexV3Format.MetaFlagsShift) |
            ((uint)kind << IndexV3Format.MetaKindShift);
        _nameRefs.AppendU32(nameRef);
        _metas.AppendU32(meta);
        AppendSize(entry.Size);
        AppendTimestamp(entry.ModifiedTicks, _modSecs, _modFracs, _modOverflow);
        AppendTimestamp(entry.CreatedTicks, _creSecs, _creFracs, _creOverflow);
        _entryCount++;
        _totalNameChars += (ulong)entry.Name.Length;
    }

    public void ImportPools(in IndexEntryView oldView)
    {
        _names.ImportExisting(oldView.NameDataPointer, oldView.NameDataLength, oldView.NameOffsetsPointer, (uint)oldView.DistinctNameCount);
        _folders.ImportExisting(oldView.FolderDataPointer, oldView.FolderDataLength, oldView.FolderOffsetsPointer, (uint)oldView.FolderCount);
    }

    public void AppendCopied(int oldIndex, in IndexEntryView oldView)
    {
        if (_entryCount >= IndexV3Format.MaxEntryCount) throw new ArgumentOutOfRangeException(nameof(oldIndex));
        uint nameRef = oldView.NameRef(oldIndex);
        _nameRefs.AppendU32(nameRef);
        _metas.AppendU32(oldView.Meta(oldIndex));
        uint sizeRaw = oldView.SizeRaw(oldIndex);
        _sizes.AppendU32(sizeRaw);
        if (sizeRaw == uint.MaxValue)
            _sizeOverflow.Add(new OverflowPair((uint)_entryCount, oldView.Size(oldIndex)));
        uint modSec = oldView.ModifiedSecondsRaw(oldIndex);
        _modSecs.AppendU32(modSec);
        if (modSec == uint.MaxValue)
        {
            _modFracs.AppendU24(0);
            _modOverflow.Add(new OverflowPair((uint)_entryCount, oldView.ModifiedTicks(oldIndex)));
        }
        else
        {
            _modFracs.AppendU24(oldView.ModifiedFractionRaw(oldIndex));
        }
        uint creSec = oldView.CreatedSecondsRaw(oldIndex);
        _creSecs.AppendU32(creSec);
        if (creSec == uint.MaxValue)
        {
            _creFracs.AppendU24(0);
            _creOverflow.Add(new OverflowPair((uint)_entryCount, oldView.CreatedTicks(oldIndex)));
        }
        else
        {
            _creFracs.AppendU24(oldView.CreatedFractionRaw(oldIndex));
        }
        _entryCount++;
        _totalNameChars += _names.GetCharLength(nameRef);
    }

    public IndexImage Freeze(string root, DateTime builtAtUtc, bool truncated, int directoriesScanned)
    {
        if (_frozen) throw new InvalidOperationException("Builder already frozen.");
        if (directoriesScanned < 0) throw new ArgumentOutOfRangeException(nameof(directoriesScanned));
        int entryCount = _entryCount;
        int folderCount = _folders.Count;
        int nameCount = _names.Count;
        if (entryCount > IndexV3Format.MaxEntryCount || folderCount > IndexV3Format.MaxFolderCount ||
            nameCount > IndexV3Format.MaxNameCount)
            throw new InvalidOperationException("索引数据过大。");

        byte[] rootBytes = Encoding.UTF8.GetBytes(root ?? "");
        int rootLen = rootBytes.Length;
        int nameDataLen = _names.DataLength;
        int nameOffsetsLen = checked((nameCount + 1) * 4);
        int folderDataLen = _folders.DataLength;
        int folderOffsetsLen = checked((folderCount + 1) * 4);
        int nameRefsLen = entryCount * IndexV3Format.NameRefStride;
        int metaLen = entryCount * IndexV3Format.MetaStride;
        int sizesLen = entryCount * IndexV3Format.SizeStride;
        int modSecLen = entryCount * IndexV3Format.TimestampSecStride;
        int modFracLen = entryCount * IndexV3Format.TimestampFracStride;
        int creSecLen = entryCount * IndexV3Format.TimestampSecStride;
        int creFracLen = entryCount * IndexV3Format.TimestampFracStride;
        if (_nameRefs.Length != nameRefsLen || _metas.Length != metaLen || _sizes.Length != sizesLen ||
            _modSecs.Length != modSecLen || _modFracs.Length != modFracLen ||
            _creSecs.Length != creSecLen || _creFracs.Length != creFracLen)
            throw new InvalidOperationException("索引列长度不一致。");
        if (_names.OffsetsLength != nameOffsetsLen || _folders.OffsetsLength != folderOffsetsLen)
            throw new InvalidOperationException("索引池偏移长度不一致。");

        int cursor = IndexV3Format.HeaderSize;
        int rootOff = cursor; cursor = IndexV3Format.Align(cursor + rootLen);
        int nameDataOff = cursor; cursor = IndexV3Format.Align(cursor + nameDataLen);
        int nameOffsetsOff = cursor; cursor = IndexV3Format.Align(cursor + nameOffsetsLen);
        int folderDataOff = cursor; cursor = IndexV3Format.Align(cursor + folderDataLen);
        int folderOffsetsOff = cursor; cursor = IndexV3Format.Align(cursor + folderOffsetsLen);
        int nameRefsOff = cursor; cursor = IndexV3Format.Align(cursor + nameRefsLen);
        int metaOff = cursor; cursor = IndexV3Format.Align(cursor + metaLen);
        int sizesOff = cursor; cursor = IndexV3Format.Align(cursor + sizesLen);
        int modSecOff = cursor; cursor = IndexV3Format.Align(cursor + modSecLen);
        int modFracOff = cursor; cursor = IndexV3Format.Align(cursor + modFracLen);
        int creSecOff = cursor; cursor = IndexV3Format.Align(cursor + creSecLen);
        int creFracOff = cursor; cursor = IndexV3Format.Align(cursor + creFracLen);
        int sizeOvCount = _sizeOverflow.Count;
        int sizeOvOff = cursor; cursor = IndexV3Format.Align(cursor + sizeOvCount * IndexV3Format.OverflowStride);
        int modOvCount = _modOverflow.Count;
        int modOvOff = cursor; cursor = IndexV3Format.Align(cursor + modOvCount * IndexV3Format.OverflowStride);
        int creOvCount = _creOverflow.Count;
        int creOvOff = cursor; cursor = IndexV3Format.Align(cursor + creOvCount * IndexV3Format.OverflowStride);
        int totalLen = IndexV3Format.Align(cursor);
        if (totalLen <= 0 || totalLen > IndexV3Format.MaxFileBytes)
            throw new InvalidOperationException("索引数据过大，无法保存。");

        byte* ptr = (byte*)NativeMemory.AllocZeroed((nuint)totalLen);
        if (ptr is null) throw new OutOfMemoryException();
        try
        {
            IndexV3Format.Magic.CopyTo(new Span<byte>(ptr + IndexV3Format.HMagic, 8));
            IndexV3Format.WriteU32(ptr + IndexV3Format.HVersion, IndexV3Format.Version);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HHeaderSize, IndexV3Format.HeaderSize);
            IndexV3Format.WriteU64(ptr + IndexV3Format.HFileLength, (ulong)totalLen);
            IndexV3Format.WriteI64(ptr + IndexV3Format.HBuiltAt, builtAtUtc.Ticks);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HFlags, truncated ? 1u : 0u);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HDirs, (uint)directoriesScanned);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HEntryCount, (uint)entryCount);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HFolderCount, (uint)folderCount);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HNameCount, (uint)nameCount);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HRootOffset, (uint)rootOff);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HRootLength, (uint)rootLen);
            IndexV3Format.WriteU64(ptr + IndexV3Format.HTotalNameChars, _totalNameChars);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HNameRefsOffset, (uint)nameRefsOff);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HNameRefsLength, (uint)nameRefsLen);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HMetaOffset, (uint)metaOff);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HMetaLength, (uint)metaLen);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HSizesOffset, (uint)sizesOff);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HSizesLength, (uint)sizesLen);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HModSecOffset, (uint)modSecOff);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HModSecLength, (uint)modSecLen);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HModFracOffset, (uint)modFracOff);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HModFracLength, (uint)modFracLen);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HCreSecOffset, (uint)creSecOff);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HCreSecLength, (uint)creSecLen);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HCreFracOffset, (uint)creFracOff);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HCreFracLength, (uint)creFracLen);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HNameDataOffset, (uint)nameDataOff);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HNameDataLength, (uint)nameDataLen);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HNameOffsetsOffset, (uint)nameOffsetsOff);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HNameOffsetsLength, (uint)nameOffsetsLen);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HFolderDataOffset, (uint)folderDataOff);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HFolderDataLength, (uint)folderDataLen);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HFolderOffsetsOffset, (uint)folderOffsetsOff);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HFolderOffsetsLength, (uint)folderOffsetsLen);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HSizeOverflowCount, (uint)sizeOvCount);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HSizeOverflowOffset, (uint)sizeOvOff);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HModOverflowCount, (uint)modOvCount);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HModOverflowOffset, (uint)modOvOff);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HCreOverflowCount, (uint)creOvCount);
            IndexV3Format.WriteU32(ptr + IndexV3Format.HCreOverflowOffset, (uint)creOvOff);

            if (rootLen > 0) rootBytes.AsSpan().CopyTo(new Span<byte>(ptr + rootOff, rootLen));
            CopyInto(ptr + nameDataOff, _names.DataPointer, nameDataLen);
            CopyInto(ptr + nameOffsetsOff, _names.OffsetsPointer, nameOffsetsLen);
            CopyInto(ptr + folderDataOff, _folders.DataPointer, folderDataLen);
            CopyInto(ptr + folderOffsetsOff, _folders.OffsetsPointer, folderOffsetsLen);
            CopyInto(ptr + nameRefsOff, _nameRefs.Pointer, nameRefsLen);
            CopyInto(ptr + metaOff, _metas.Pointer, metaLen);
            CopyInto(ptr + sizesOff, _sizes.Pointer, sizesLen);
            CopyInto(ptr + modSecOff, _modSecs.Pointer, modSecLen);
            CopyInto(ptr + modFracOff, _modFracs.Pointer, modFracLen);
            CopyInto(ptr + creSecOff, _creSecs.Pointer, creSecLen);
            CopyInto(ptr + creFracOff, _creFracs.Pointer, creFracLen);
            WriteOverflow(ptr + sizeOvOff, _sizeOverflow);
            WriteOverflow(ptr + modOvOff, _modOverflow);
            WriteOverflow(ptr + creOvOff, _creOverflow);

            ulong checksum = IndexV3Format.ComputeChecksum(new ReadOnlySpan<byte>(ptr + IndexV3Format.HeaderSize, totalLen - IndexV3Format.HeaderSize));
            IndexV3Format.WriteU64(ptr + IndexV3Format.HChecksum, checksum);
            _frozen = true;
            var image = IndexImage.CreateNative(ptr, totalLen);
            ptr = null;
            return image;
        }
        finally
        {
            if (ptr is not null) NativeMemory.Free(ptr);
        }
    }

    static void CopyInto(byte* destination, byte* source, int length)
    {
        if (length > 0) Buffer.MemoryCopy(source, destination, length, length);
    }

    static void WriteOverflow(byte* destination, List<OverflowPair> pairs)
    {
        for (int i = 0; i < pairs.Count; i++)
        {
            byte* p = destination + (long)i * IndexV3Format.OverflowStride;
            IndexV3Format.WriteU32(p, pairs[i].EntryIndex);
            IndexV3Format.WriteI64(p + 4, pairs[i].Value);
        }
    }

    public void Dispose()
    {
        _names.Dispose();
        _folders.Dispose();
        _nameRefs.Dispose();
        _metas.Dispose();
        _sizes.Dispose();
        _modSecs.Dispose();
        _modFracs.Dispose();
        _creSecs.Dispose();
        _creFracs.Dispose();
    }
}

internal static unsafe class IndexV3Loader
{
    static readonly UTF8Encoding s_strictUtf8 = new(false, true);

    public static IndexImage? TryOpenMapped(string path, string expectedRoot, out string error)
    {
        error = "";
        FileStream? fs = null;
        MemoryMappedFile? mmf = null;
        MemoryMappedViewAccessor? view = null;
        bool pointerAcquired = false;
        bool transferred = false;
        try
        {
            // Map the index file directly read-only (zero-copy). Delete/write sharing lets Save's temp+rename
            // replace the directory entry while this mapping stays alive; the old mapped section keeps reading
            // the unlinked backing file until IndexImage releases its handles.
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.None);
            long length = fs.Length;
            if (length < IndexV3Format.HeaderSize || length > IndexV3Format.MaxFileBytes)
            {
                error = "索引文件已损坏或截断。";
                return null;
            }
            int fileLength = (int)length;
            mmf = MemoryMappedFile.CreateFromFile(fs, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: true);
            view = mmf.CreateViewAccessor(0, fileLength, MemoryMappedFileAccess.Read);
            byte* ptr = null;
            view.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
            pointerAcquired = true;
            byte* basePtr = ptr + view.PointerOffset;
            if (!Validate(basePtr, fileLength, expectedRoot, out error)) return null;
            var image = IndexImage.CreateMapped(basePtr, fileLength, view, mmf, fs);
            transferred = true;
            view = null;
            mmf = null;
            fs = null;
            pointerAcquired = false;
            return image;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            error = ex is FileNotFoundException or DirectoryNotFoundException
                ? "索引文件不存在。"
                : "索引文件无法读取：" + ex.Message;
            return null;
        }
        finally
        {
            if (!transferred)
            {
                if (view is not null)
                {
                    if (pointerAcquired)
                    {
                        try { view.SafeMemoryMappedViewHandle.ReleasePointer(); } catch { }
                    }
                    view.Dispose();
                }
                mmf?.Dispose();
                fs?.Dispose();
            }
        }
    }

    static bool Fail(out string error, string message)
    {
        error = message;
        return false;
    }

    static bool Validate(byte* ptr, int length, string expectedRoot, out string error)
    {
        error = "";
        if (length < IndexV3Format.HeaderSize) return Fail(out error, "索引文件已损坏或截断。");
        if (!new ReadOnlySpan<byte>(ptr + IndexV3Format.HMagic, 8).SequenceEqual(IndexV3Format.Magic))
            return Fail(out error, "索引文件格式无效。");
        uint version = IndexV3Format.U32(ptr + IndexV3Format.HVersion);
        if (version != IndexV3Format.Version) return Fail(out error, "索引版本不兼容，已忽略。");
        if (IndexV3Format.U32(ptr + IndexV3Format.HHeaderSize) != IndexV3Format.HeaderSize)
            return Fail(out error, "索引文件已损坏或截断。");
        if (IndexV3Format.U64(ptr + IndexV3Format.HFileLength) != (ulong)length)
            return Fail(out error, "索引文件已损坏或截断。");
        long builtTicks = IndexV3Format.I64(ptr + IndexV3Format.HBuiltAt);
        if (builtTicks < 0 || builtTicks > DateTime.MaxValue.Ticks)
            return Fail(out error, "索引文件已损坏或截断。");
        uint flags = IndexV3Format.U32(ptr + IndexV3Format.HFlags);
        if ((flags & ~1u) != 0) return Fail(out error, "索引文件已损坏或截断。");
        uint dirs = IndexV3Format.U32(ptr + IndexV3Format.HDirs);
        if (dirs > int.MaxValue) return Fail(out error, "索引文件已损坏或截断。");

        long entryCountL = IndexV3Format.U32(ptr + IndexV3Format.HEntryCount);
        long folderCountL = IndexV3Format.U32(ptr + IndexV3Format.HFolderCount);
        long nameCountL = IndexV3Format.U32(ptr + IndexV3Format.HNameCount);
        if (entryCountL > IndexV3Format.MaxEntryCount || folderCountL > IndexV3Format.MaxFolderCount ||
            nameCountL > IndexV3Format.MaxNameCount)
            return Fail(out error, "索引文件已损坏或截断。");
        int entryCount = (int)entryCountL;
        int folderCount = (int)folderCountL;
        int nameCount = (int)nameCountL;
        if (entryCount == 0 && nameCount != 0) return Fail(out error, "索引文件已损坏或截断。");
        if (entryCount == 0 && folderCount != 0) return Fail(out error, "索引文件已损坏或截断。");

        int rootOff = (int)IndexV3Format.U32(ptr + IndexV3Format.HRootOffset);
        int rootLen = (int)IndexV3Format.U32(ptr + IndexV3Format.HRootLength);
        int nameDataOff = (int)IndexV3Format.U32(ptr + IndexV3Format.HNameDataOffset);
        int nameDataLen = (int)IndexV3Format.U32(ptr + IndexV3Format.HNameDataLength);
        int nameOffsetsOff = (int)IndexV3Format.U32(ptr + IndexV3Format.HNameOffsetsOffset);
        int nameOffsetsLen = (int)IndexV3Format.U32(ptr + IndexV3Format.HNameOffsetsLength);
        int folderDataOff = (int)IndexV3Format.U32(ptr + IndexV3Format.HFolderDataOffset);
        int folderDataLen = (int)IndexV3Format.U32(ptr + IndexV3Format.HFolderDataLength);
        int folderOffsetsOff = (int)IndexV3Format.U32(ptr + IndexV3Format.HFolderOffsetsOffset);
        int folderOffsetsLen = (int)IndexV3Format.U32(ptr + IndexV3Format.HFolderOffsetsLength);
        int nameRefsOff = (int)IndexV3Format.U32(ptr + IndexV3Format.HNameRefsOffset);
        int nameRefsLen = (int)IndexV3Format.U32(ptr + IndexV3Format.HNameRefsLength);
        int metaOff = (int)IndexV3Format.U32(ptr + IndexV3Format.HMetaOffset);
        int metaLen = (int)IndexV3Format.U32(ptr + IndexV3Format.HMetaLength);
        int sizesOff = (int)IndexV3Format.U32(ptr + IndexV3Format.HSizesOffset);
        int sizesLen = (int)IndexV3Format.U32(ptr + IndexV3Format.HSizesLength);
        int modSecOff = (int)IndexV3Format.U32(ptr + IndexV3Format.HModSecOffset);
        int modSecLen = (int)IndexV3Format.U32(ptr + IndexV3Format.HModSecLength);
        int modFracOff = (int)IndexV3Format.U32(ptr + IndexV3Format.HModFracOffset);
        int modFracLen = (int)IndexV3Format.U32(ptr + IndexV3Format.HModFracLength);
        int creSecOff = (int)IndexV3Format.U32(ptr + IndexV3Format.HCreSecOffset);
        int creSecLen = (int)IndexV3Format.U32(ptr + IndexV3Format.HCreSecLength);
        int creFracOff = (int)IndexV3Format.U32(ptr + IndexV3Format.HCreFracOffset);
        int creFracLen = (int)IndexV3Format.U32(ptr + IndexV3Format.HCreFracLength);
        int sizeOvCount = (int)IndexV3Format.U32(ptr + IndexV3Format.HSizeOverflowCount);
        int sizeOvOff = (int)IndexV3Format.U32(ptr + IndexV3Format.HSizeOverflowOffset);
        int modOvCount = (int)IndexV3Format.U32(ptr + IndexV3Format.HModOverflowCount);
        int modOvOff = (int)IndexV3Format.U32(ptr + IndexV3Format.HModOverflowOffset);
        int creOvCount = (int)IndexV3Format.U32(ptr + IndexV3Format.HCreOverflowCount);
        int creOvOff = (int)IndexV3Format.U32(ptr + IndexV3Format.HCreOverflowOffset);

        if ((rootOff & 7) != 0 || rootOff < IndexV3Format.HeaderSize || rootLen < 0 || rootOff + (long)rootLen > length)
            return Fail(out error, "索引文件已损坏或截断。");
        if (nameRefsLen != entryCount * IndexV3Format.NameRefStride ||
            metaLen != entryCount * IndexV3Format.MetaStride ||
            sizesLen != entryCount * IndexV3Format.SizeStride ||
            modSecLen != entryCount * IndexV3Format.TimestampSecStride ||
            modFracLen != entryCount * IndexV3Format.TimestampFracStride ||
            creSecLen != entryCount * IndexV3Format.TimestampSecStride ||
            creFracLen != entryCount * IndexV3Format.TimestampFracStride ||
            nameOffsetsLen != (nameCount + 1) * 4 ||
            folderOffsetsLen != (folderCount + 1) * 4)
            return Fail(out error, "索引文件已损坏或截断。");
        if (entryCount == 0 && (nameDataLen != 0 || folderDataLen != 0))
            return Fail(out error, "索引文件已损坏或截断。");
        if (sizeOvCount < 0 || sizeOvCount > entryCount || modOvCount < 0 || modOvCount > entryCount ||
            creOvCount < 0 || creOvCount > entryCount)
            return Fail(out error, "索引文件已损坏或截断。");

        if (!CheckSection(nameDataOff, nameDataLen, length) ||
            !CheckSection(nameOffsetsOff, nameOffsetsLen, length) ||
            !CheckSection(folderDataOff, folderDataLen, length) ||
            !CheckSection(folderOffsetsOff, folderOffsetsLen, length) ||
            !CheckSection(nameRefsOff, nameRefsLen, length) ||
            !CheckSection(metaOff, metaLen, length) ||
            !CheckSection(sizesOff, sizesLen, length) ||
            !CheckSection(modSecOff, modSecLen, length) ||
            !CheckSection(modFracOff, modFracLen, length) ||
            !CheckSection(creSecOff, creSecLen, length) ||
            !CheckSection(creFracOff, creFracLen, length) ||
            !CheckSection(sizeOvOff, sizeOvCount * IndexV3Format.OverflowStride, length) ||
            !CheckSection(modOvOff, modOvCount * IndexV3Format.OverflowStride, length) ||
            !CheckSection(creOvOff, creOvCount * IndexV3Format.OverflowStride, length))
            return Fail(out error, "索引文件已损坏或截断。");

        // Run the independent payload checksum halves and the structural loops concurrently: this overlaps
        // mapped-file soft page faults and cuts cold/warm validation wall time. Error precedence is fixed after
        // all tasks complete (checksum, then root, then pools/overflow, then entries) so results stay deterministic.
        ulong storedChecksum = IndexV3Format.U64(ptr + IndexV3Format.HChecksum);
        int payloadLen = length - IndexV3Format.HeaderSize;
        byte* payloadStart = ptr + IndexV3Format.HeaderSize;
        int split = payloadLen >> 1;
        uint crcFirst = 0;
        uint crcSecond = 0;
        bool namePoolOk = true;
        bool folderPoolOk = true;
        bool overflowOk = true;
        bool entriesOk = true;
        Task tCrcFirst = Task.Run(() =>
            crcFirst = IndexV3Format.ComputeCrc32C(new ReadOnlySpan<byte>(payloadStart, split)));
        Task tCrcSecond = Task.Run(() =>
            crcSecond = IndexV3Format.ComputeCrc32C(new ReadOnlySpan<byte>(payloadStart + split, payloadLen - split)));
        Task tPools = Task.Run(() =>
        {
            namePoolOk = ValidateNamePool(ptr, nameDataOff, nameDataLen, nameOffsetsOff, nameCount);
            folderPoolOk = ValidateFolderPool(ptr, folderDataOff, folderDataLen, folderOffsetsOff, folderCount);
            overflowOk = ValidateOverflow(ptr, sizeOvOff, sizeOvCount, entryCount, timestamps: false) &&
                ValidateOverflow(ptr, modOvOff, modOvCount, entryCount, timestamps: true) &&
                ValidateOverflow(ptr, creOvOff, creOvCount, entryCount, timestamps: true);
        });
        Task tEntries = Task.Run(() => entriesOk = ValidateEntries(
            ptr, entryCount, nameCount, folderCount,
            nameRefsOff, metaOff, sizesOff, modSecOff, modFracOff, creSecOff, creFracOff,
            sizeOvOff, sizeOvCount, modOvOff, modOvCount, creOvOff, creOvCount));
        Task.WaitAll(tCrcFirst, tCrcSecond, tPools, tEntries);

        ulong actualChecksum = ((ulong)crcFirst << 32) | crcSecond;
        if (storedChecksum != actualChecksum)
            return Fail(out error, "索引校验失败，文件可能已损坏。");

        string root;
        try { root = s_strictUtf8.GetString(ptr + rootOff, rootLen); }
        catch (DecoderFallbackException) { return Fail(out error, "索引文件已损坏或截断。"); }
        if (!string.Equals(root, expectedRoot, StringComparison.OrdinalIgnoreCase))
            return Fail(out error, "索引与当前文件夹不匹配。");

        if (!namePoolOk || !folderPoolOk || !overflowOk || !entriesOk)
            return Fail(out error, "索引文件已损坏或截断。");
        return true;
    }

    static bool ValidateEntries(
        byte* ptr,
        int entryCount,
        int nameCount,
        int folderCount,
        int nameRefsOff,
        int metaOff,
        int sizesOff,
        int modSecOff,
        int modFracOff,
        int creSecOff,
        int creFracOff,
        int sizeOvOff,
        int sizeOvCount,
        int modOvOff,
        int modOvCount,
        int creOvOff,
        int creOvCount)
    {
        byte* nameRefs = ptr + nameRefsOff;
        byte* metas = ptr + metaOff;
        byte* sizes = ptr + sizesOff;
        byte* modSecs = ptr + modSecOff;
        byte* modFracs = ptr + modFracOff;
        byte* creSecs = ptr + creSecOff;
        byte* creFracs = ptr + creFracOff;
        uint maxNameCount = (uint)nameCount;
        uint maxFolderCount = (uint)folderCount;
        uint maxKind = (uint)FileKind.Ebook;
        uint ticksPerSecond = (uint)IndexV3Format.TicksPerSecond;
        for (int i = 0; i < entryCount; i++)
        {
            uint nameRef = IndexV3Format.U32(nameRefs);
            if (nameRef >= maxNameCount) return false;
            uint meta = IndexV3Format.U32(metas);
            if ((meta & IndexV3Format.MetaReservedMask) != 0) return false;
            if ((meta & IndexV3Format.MetaFolderMask) >= maxFolderCount) return false;
            if (((meta >> IndexV3Format.MetaKindShift) & IndexV3Format.MetaKindMask) > maxKind) return false;

            uint sizeRaw = IndexV3Format.U32(sizes);
            if (sizeRaw == uint.MaxValue && !OverflowContains(ptr, sizeOvOff, sizeOvCount, i)) return false;

            uint modSec = IndexV3Format.U32(modSecs);
            uint modFrac = (uint)modFracs[0] | ((uint)modFracs[1] << 8) | ((uint)modFracs[2] << 16);
            if (modSec == uint.MaxValue)
            {
                if (modFrac != 0 || !OverflowContains(ptr, modOvOff, modOvCount, i)) return false;
            }
            else if (modFrac >= ticksPerSecond)
            {
                return false;
            }

            uint creSec = IndexV3Format.U32(creSecs);
            uint creFrac = (uint)creFracs[0] | ((uint)creFracs[1] << 8) | ((uint)creFracs[2] << 16);
            if (creSec == uint.MaxValue)
            {
                if (creFrac != 0 || !OverflowContains(ptr, creOvOff, creOvCount, i)) return false;
            }
            else if (creFrac >= ticksPerSecond)
            {
                return false;
            }

            nameRefs += 4;
            metas += 4;
            sizes += 4;
            modSecs += 4;
            modFracs += 3;
            creSecs += 4;
            creFracs += 3;
        }
        return true;
    }

    static bool CheckSection(int offset, int length, int fileLength)
    {
        if (offset < IndexV3Format.HeaderSize || length < 0 || (offset & 7) != 0) return false;
        return (long)offset + length <= fileLength;
    }

    static bool ValidateNamePool(byte* ptr, int dataOff, int dataLen, int offsetsOff, int count)
    {
        // Structural validation only: offsets strictly increasing/bounded, each record has a valid varint
        // length prefix + 8-byte char mask + exactly that many bytes. Full per-record UTF-8 decoding was
        // removed from the load path (millions of decoder calls); accessors validate records on demand and
        // decode malformed UTF-8 with replacement instead of crashing search.
        byte* offs = ptr + offsetsOff;
        if (IndexV3Format.U32(offs) != 0) return false;
        byte* data = ptr + dataOff;
        uint limit = (uint)dataLen;
        uint prev = 0;
        offs += 4;
        for (int i = 1; i <= count; i++)
        {
            uint cur = IndexV3Format.U32(offs);
            offs += 4;
            if (cur <= prev || cur > limit) return false;
            int recLen = (int)(cur - prev);
            byte* rec = data + prev;
            int value = 0;
            int shift = 0;
            int prefix = 0;
            while (true)
            {
                if (prefix >= recLen || shift > 28) return false;
                byte b = rec[prefix++];
                value |= (int)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) break;
                shift += 7;
            }
            if (value < 0 || recLen - prefix < 8) return false;
            if (value != recLen - prefix - 8) return false;
            prev = cur;
        }
        return prev == limit;
    }

    static bool ValidateFolderPool(byte* ptr, int dataOff, int dataLen, int offsetsOff, int count)
    {
        byte* offs = ptr + offsetsOff;
        if (IndexV3Format.U32(offs) != 0) return false;
        uint prev = 0;
        uint limit = (uint)dataLen;
        byte* data = ptr + dataOff;
        offs += 4;
        for (int i = 1; i <= count; i++)
        {
            uint cur = IndexV3Format.U32(offs);
            offs += 4;
            if (cur < prev || cur > limit) return false;
            if (cur > prev && !IsValidUtf8(new ReadOnlySpan<byte>(data + prev, (int)(cur - prev)))) return false;
            prev = cur;
        }
        return prev == limit;
    }

    static bool IsValidUtf8(ReadOnlySpan<byte> span)
    {
        try
        {
            s_strictUtf8.GetCharCount(span);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    static bool ValidateOverflow(byte* ptr, int off, int count, int entryCount, bool timestamps)
    {
        long prev = -1;
        byte* p = ptr + off;
        uint entryLimit = (uint)entryCount;
        for (int i = 0; i < count; i++, p += IndexV3Format.OverflowStride)
        {
            uint idx = IndexV3Format.U32(p);
            if (idx >= entryLimit || (long)idx <= prev) return false;
            long value = IndexV3Format.I64(p + 4);
            if (timestamps && (value < 0 || value > DateTime.MaxValue.Ticks)) return false;
            prev = idx;
        }
        return true;
    }

    static bool OverflowContains(byte* ptr, int off, int count, int entryIndex)
    {
        int lo = 0, hi = count - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            byte* p = ptr + off + (long)mid * IndexV3Format.OverflowStride;
            uint idx = IndexV3Format.U32(p);
            if (idx == (uint)entryIndex) return true;
            if (idx < (uint)entryIndex) lo = mid + 1;
            else hi = mid - 1;
        }
        return false;
    }

}
