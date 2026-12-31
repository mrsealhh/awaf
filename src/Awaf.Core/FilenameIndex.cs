using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Awaf.Core;

/// <summary>
/// One indexed file-system entry. Relative folders and extensions are interned by <see cref="FilenameIndex"/>
/// to keep the on-disk index compact.
/// </summary>
public readonly record struct IndexEntry(
    string Name,
    string RelativeFolder,
    string? Extension,
    bool IsDirectory,
    bool IsHidden,
    bool IsSystem,
    bool IsReparsePoint,
    bool InHiddenFolder,
    long Size,
    long ModifiedTicks,
    long CreatedTicks,
    FileKind Kind)
{
    /// <summary>True when the entry itself is hidden/system or lives under a hidden/system folder.</summary>
    public bool IsEffectivelyHidden => IsHidden || IsSystem || InHiddenFolder;

    public DateTime Modified => new(ModifiedTicks);

    public DateTime Created => new(CreatedTicks);

    public FileEntry ToFileEntry(string root)
    {
        string folder = RelativeFolder.Length == 0 ? root : Path.Combine(root, RelativeFolder);
        string path = Path.Combine(folder, Name);
        string? extension = IsDirectory ? null : Path.GetExtension(Name);
        return new FileEntry(path, Name, extension, IsDirectory, IsHidden, IsSystem, IsReparsePoint, Size, Modified, Created, Kind, null);
    }
}

/// <summary>Progress snapshot reported while a filename index is being built.</summary>
public sealed record IndexBuildProgress(int DirectoriesScanned, int EntriesFound, string CurrentFolder);

/// <summary>Identity of an entry inside a <see cref="FilenameIndex"/>: its relative folder and file name.</summary>
public readonly record struct IndexEntryKey(string RelativeFolder, string Name);

/// <summary>
/// Incremental change set applied to an immutable <see cref="FilenameIndex"/> snapshot.
/// Renames are expressed as a removal of the old key plus an upsert of the new entry.
/// </summary>
public sealed class FilenameIndexDelta
{
    public List<IndexEntry> Upserts { get; } = [];
    public List<IndexEntryKey> Removals { get; } = [];

    public FilenameIndexDelta AddOrUpdate(IndexEntry entry)
    {
        Upserts.Add(entry);
        return this;
    }

    public FilenameIndexDelta Remove(string relativeFolder, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        Removals.Add(new IndexEntryKey(relativeFolder ?? "", name));
        return this;
    }

    public FilenameIndexDelta Remove(IndexEntryKey key)
    {
        if (key.Name is null) throw new ArgumentNullException(nameof(key));
        Removals.Add(key);
        return this;
    }

    public FilenameIndexDelta Rename(IndexEntryKey oldKey, IndexEntry newEntry)
    {
        Removals.Add(oldKey);
        Upserts.Add(newEntry);
        return this;
    }
}

/// <summary>
/// Persistent filename index for one root folder. The index is an immutable memory-mapped columnar snapshot built
/// off the UI thread, stored under <c>%LOCALAPPDATA%\Awaf\index</c> (or an injected directory) in a versioned,
/// checksummed binary format (v3: 8-byte aligned mapped columns, distinct UTF-8 name pool with character masks,
/// compact folder pool, 20-byte entry columns plus exact timestamp fraction bytes). Reparse points are recorded
/// but never followed. Refresh policy lives in <see cref="FileIndexService"/>: a fresh index (within TTL) answers
/// queries without touching the file system; a stale index is rebuilt by a full rescan and atomically replaced.
/// </summary>
public sealed class FilenameIndex : IDisposable
{
    public const int FormatVersion = IndexV3Format.Version;
    // Sized to cover whole normal local NTFS drives without truncation (measured: C:\ ~1.44M entries /
    // ~368k dirs, F:\ ~1.83M entries) while still bounding worst-case memory and on-disk payloads.
    public const int DefaultMaxEntries = 2_500_000;
    public const int DefaultMaxDirectories = 500_000;
    public const int DefaultMaxDepth = 64;
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(10);

    const int MaxTableCount = 1_000_000;
    const int MaxEntryCount = IndexV3Format.MaxEntryCount;
    static readonly ConcurrentDictionary<string, object> s_fileLocks = new(StringComparer.OrdinalIgnoreCase);
    static readonly EnumerationOptions s_enumeration = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    readonly IndexImage _image;
    readonly IndexEntryView _view;
    readonly ulong _totalEntryNameChars;
    readonly long _estimatedMemoryBytes;
    readonly EntryListView _entriesView;
    int _disposed;

    sealed class EntryListView(FilenameIndex owner) : IReadOnlyList<IndexEntry>
    {
        public int Count => owner.EntryCount;
        public IndexEntry this[int index] => owner.GetEntry(index);
        public IEnumerator<IndexEntry> GetEnumerator()
        {
            for (int i = 0; i < owner.EntryCount; i++) yield return owner.GetEntry(i);
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    unsafe FilenameIndex(IndexImage image)
    {
        _image = image;
        try
        {
            _view = new IndexEntryView(image);
            byte* p = image.Pointer;
            int rootOff = (int)IndexV3Format.U32(p + IndexV3Format.HRootOffset);
            int rootLen = (int)IndexV3Format.U32(p + IndexV3Format.HRootLength);
            Root = Encoding.UTF8.GetString(new ReadOnlySpan<byte>(p + rootOff, rootLen));
            long builtTicks = IndexV3Format.I64(p + IndexV3Format.HBuiltAt);
            BuiltAtUtc = new DateTime(builtTicks, DateTimeKind.Utc);
            Truncated = (IndexV3Format.U32(p + IndexV3Format.HFlags) & 1) != 0;
            DirectoriesScanned = (int)IndexV3Format.U32(p + IndexV3Format.HDirs);
            _totalEntryNameChars = IndexV3Format.U64(p + IndexV3Format.HTotalNameChars);
            _estimatedMemoryBytes = image.Length;
            _entriesView = new EntryListView(this);
        }
        catch
        {
            Interlocked.Exchange(ref _disposed, 1);
            image.Release();
            throw;
        }
    }

    // O(1) freshness bump: shares all immutable mapped/native column buffers.
    FilenameIndex(FilenameIndex source, DateTime builtAtUtc)
    {
        _image = source._image;
        _view = source._view;
        Root = source.Root;
        BuiltAtUtc = builtAtUtc;
        Truncated = source.Truncated;
        DirectoriesScanned = source.DirectoriesScanned;
        _totalEntryNameChars = source._totalEntryNameChars;
        _estimatedMemoryBytes = source._estimatedMemoryBytes;
        _entriesView = new EntryListView(this);
    }

    ~FilenameIndex()
    {
        ReleaseImage();
    }

    void ReleaseImage()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
            _image.Release();
    }

    public void Dispose()
    {
        ReleaseImage();
        GC.SuppressFinalize(this);
    }

    internal IndexEntry GetEntry(int index)
    {
        if ((uint)index >= (uint)EntryCount) throw new ArgumentOutOfRangeException(nameof(index));
        uint nameRef = _view.NameRef(index);
        string name = _view.GetNameString(nameRef);
        string folder = _view.GetFolderString(_view.FolderId(index));
        byte flags = _view.Flags(index);
        bool isDir = (flags & 1) != 0;
        return new IndexEntry(
            name, folder, isDir ? null : Path.GetExtension(name).ToLowerInvariant(),
            isDir, (flags & 2) != 0, (flags & 4) != 0, (flags & 8) != 0, (flags & 16) != 0,
            _view.Size(index), _view.ModifiedTicks(index), _view.CreatedTicks(index), _view.Kind(index));
    }

    IndexEntry[] MaterializeEntries()
    {
        var result = new IndexEntry[EntryCount];
        for (int i = 0; i < result.Length; i++) result[i] = GetEntry(i);
        return result;
    }

    public FilenameIndex Touch(DateTime builtAtUtc)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0 || !_image.TryAddRef(), nameof(FilenameIndex));
        return new FilenameIndex(this, builtAtUtc);
    }

    /// <summary>
    /// Takes a cheap reference-counted lease on the same immutable image without changing snapshot metadata.
    /// The caller must dispose the returned wrapper; the underlying native/mapped image stays alive until every
    /// owner and lease has been released. Throws <see cref="ObjectDisposedException"/> if this snapshot was released.
    /// </summary>
    internal FilenameIndex Acquire()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0 || !_image.TryAddRef(), nameof(FilenameIndex));
        return new FilenameIndex(this, BuiltAtUtc);
    }

    /// <summary>True when both wrappers share the same underlying immutable image (reference-counted lease).</summary>
    internal bool SharesImageWith(FilenameIndex other) => ReferenceEquals(_image, other._image);

    /// <summary>
    /// Creates an immutable in-memory index snapshot directly from entries (for tests, tools and synthetic benchmarks).
    /// The input list is copied into compact native columns; <paramref name="root"/> is stored as given.
    /// </summary>
    public static FilenameIndex FromEntries(
        string root,
        IReadOnlyList<IndexEntry> entries,
        DateTime? builtAtUtc = null,
        bool truncated = false,
        int directoriesScanned = 0)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(entries);
        if (directoriesScanned < 0) throw new ArgumentOutOfRangeException(nameof(directoriesScanned));
        if (entries.Count > MaxEntryCount) throw new ArgumentOutOfRangeException(nameof(entries));
        using var builder = new FilenameIndexBuilder();
        for (int i = 0; i < entries.Count; i++)
        {
            IndexEntry entry = entries[i];
            if (entry.Name is null) throw new ArgumentException("Index entry names cannot be null.", nameof(entries));
            builder.AppendEntry(entry);
        }
        IndexImage image = builder.Freeze(root, builtAtUtc ?? DateTime.UtcNow, truncated, directoriesScanned);
        return new FilenameIndex(image);
    }

    sealed class IndexEntryKeyComparer : IEqualityComparer<IndexEntryKey>
    {
        public static readonly IndexEntryKeyComparer Instance = new();

        public bool Equals(IndexEntryKey x, IndexEntryKey y) =>
            string.Equals(x.RelativeFolder, y.RelativeFolder, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(IndexEntryKey obj) => HashCode.Combine(
            StringComparer.OrdinalIgnoreCase.GetHashCode(obj.RelativeFolder ?? ""),
            StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Name ?? ""));
    }

    static IndexEntryKey KeyOf(in IndexEntry entry) => new(entry.RelativeFolder, entry.Name);

    sealed class UpsertSlot
    {
        public required IndexEntry Entry;
        public bool Applied;
    }

    static int KeyHash(string folder, ReadOnlySpan<char> name)
    {
        uint h = 2166136261;
        for (int i = 0; i < folder.Length; i++)
        {
            h ^= char.ToUpperInvariant(folder[i]);
            h *= 16777619;
        }
        return (int)ContinueKeyHash(h, name);
    }

    static uint ContinueKeyHash(uint h, ReadOnlySpan<char> name)
    {
        h ^= 0xFFFF;
        h *= 16777619;
        for (int i = 0; i < name.Length; i++)
        {
            h ^= char.ToUpperInvariant(name[i]);
            h *= 16777619;
        }
        return h;
    }

    static uint FolderPrefixHash(ReadOnlySpan<char> folder)
    {
        uint h = 2166136261;
        for (int i = 0; i < folder.Length; i++)
        {
            h ^= char.ToUpperInvariant(folder[i]);
            h *= 16777619;
        }
        return h;
    }

    static int FolderHash(in IndexEntryView view, uint folderId)
    {
        ReadOnlySpan<byte> utf8 = view.FolderUtf8(folderId);
        if (utf8.Length <= 1024)
        {
            Span<char> buffer = stackalloc char[1024];
            int n = Encoding.UTF8.GetChars(utf8, buffer);
            return (int)FolderPrefixHash(buffer[..n]);
        }
        return (int)FolderPrefixHash(view.GetFolderString(folderId));
    }

    static bool FolderEquals(in IndexEntryView view, uint folderId, string folder)
    {
        ReadOnlySpan<byte> utf8 = view.FolderUtf8(folderId);
        if (utf8.Length <= 1024)
        {
            Span<char> buffer = stackalloc char[1024];
            int n = Encoding.UTF8.GetChars(utf8, buffer);
            return buffer[..n].Equals(folder.AsSpan(), StringComparison.OrdinalIgnoreCase);
        }
        return string.Equals(view.GetFolderString(folderId), folder, StringComparison.OrdinalIgnoreCase);
    }

    static ReadOnlySpan<char> DecodeNameChars(in IndexEntryView view, uint nameRef, Span<char> buffer, out string? longName)
    {
        longName = null;
        ReadOnlySpan<byte> utf8 = view.NameUtf8(nameRef);
        if (utf8.Length <= buffer.Length)
        {
            int length = Encoding.UTF8.GetChars(utf8, buffer);
            return buffer[..length];
        }
        longName = view.GetNameString(nameRef);
        return longName.AsSpan();
    }

    static void ValidateEntry(in IndexEntry entry)
    {
        if (entry.Name is null) throw new ArgumentException("Index entry names cannot be null.", nameof(entry));
        if (entry.RelativeFolder is null) throw new ArgumentException("Index entry folders cannot be null.", nameof(entry));
    }

    /// <summary>
    /// Applies an incremental change set (add, update, remove, rename via remove + upsert) without touching the file
    /// system. Existing entries keep their relative order; replacements stay in place and new entries are appended.
    /// Columns are merged directly without materializing strings for unchanged entries.
    /// The result is a new immutable snapshot bounded by <paramref name="maxEntries"/>.
    /// </summary>
    public FilenameIndex ApplyDelta(
        FilenameIndexDelta delta,
        DateTime? builtAtUtc = null,
        int maxEntries = DefaultMaxEntries,
        bool? truncated = null,
        int? directoriesScanned = null)
    {
        ArgumentNullException.ThrowIfNull(delta);
        if (maxEntries < 1) throw new ArgumentOutOfRangeException(nameof(maxEntries));
        if (directoriesScanned is < 0) throw new ArgumentOutOfRangeException(nameof(directoriesScanned));
        if (delta.Removals.Count == 0 && delta.Upserts.Count == 0 && truncated is null && directoriesScanned is null &&
            maxEntries >= EntryCount)
        {
            return Touch(builtAtUtc ?? DateTime.UtcNow);
        }

        var removedBuckets = new Dictionary<int, List<IndexEntryKey>>();
        foreach (var key in delta.Removals)
        {
            if (key.Name is null) throw new ArgumentException("Index entry names cannot be null.", nameof(delta));
            string folder = key.RelativeFolder ?? "";
            int h = KeyHash(folder, key.Name.AsSpan());
            if (!removedBuckets.TryGetValue(h, out var bucket)) { bucket = []; removedBuckets[h] = bucket; }
            bucket.Add(new IndexEntryKey(folder, key.Name));
        }
        var upserts = new Dictionary<IndexEntryKey, IndexEntry>(IndexEntryKeyComparer.Instance);
        foreach (var entry in delta.Upserts)
        {
            ValidateEntry(entry);
            upserts[KeyOf(entry)] = entry;
        }
        var upsertBuckets = new Dictionary<int, List<UpsertSlot>>();
        var upsertOrder = new List<UpsertSlot>(upserts.Count);
        foreach (var pair in upserts)
        {
            string folder = pair.Key.RelativeFolder ?? "";
            int h = KeyHash(folder, pair.Key.Name.AsSpan());
            if (!upsertBuckets.TryGetValue(h, out var bucket)) { bucket = []; upsertBuckets[h] = bucket; }
            var slot = new UpsertSlot { Entry = pair.Value };
            bucket.Add(slot);
            upsertOrder.Add(slot);
        }

        IndexEntryView oldView = _view;
        using var builder = new FilenameIndexBuilder();
        builder.ImportPools(oldView);

        int[] folderHashes = new int[oldView.FolderCount];
        for (int fid = 0; fid < folderHashes.Length; fid++)
            folderHashes[fid] = FolderHash(oldView, (uint)fid);

        int outCount = 0;
        bool wasTruncated = truncated ?? Truncated;
        Span<char> nameScratch = stackalloc char[1024];

        for (int i = 0; i < oldView.EntryCount; i++)
        {
            uint nameRef = oldView.NameRef(i);
            uint folderId = oldView.FolderId(i);
            ReadOnlySpan<char> name = DecodeNameChars(oldView, nameRef, nameScratch, out _);
            int h = (int)ContinueKeyHash((uint)folderHashes[folderId], name);
            bool isRemoved = false;
            if (removedBuckets.TryGetValue(h, out var rlist))
            {
                foreach (var key in rlist)
                {
                    if (name.Equals(key.Name.AsSpan(), StringComparison.OrdinalIgnoreCase) &&
                        FolderEquals(oldView, folderId, key.RelativeFolder))
                    {
                        isRemoved = true;
                        break;
                    }
                }
            }
            if (isRemoved) continue;
            UpsertSlot? match = null;
            if (upsertBuckets.TryGetValue(h, out var ulist))
            {
                foreach (var slot in ulist)
                {
                    if (slot.Applied) continue;
                    string f = slot.Entry.RelativeFolder ?? "";
                    if (name.Equals(slot.Entry.Name.AsSpan(), StringComparison.OrdinalIgnoreCase) &&
                        FolderEquals(oldView, folderId, f))
                    {
                        match = slot;
                        break;
                    }
                }
            }
            if (outCount >= maxEntries) { wasTruncated = true; break; }
            if (match is not null)
            {
                match.Applied = true;
                builder.AppendEntry(match.Entry);
                outCount++;
                continue;
            }
            builder.AppendCopied(i, oldView);
            outCount++;
        }
        foreach (var slot in upsertOrder)
        {
            if (slot.Applied) continue;
            if (outCount >= maxEntries) { wasTruncated = true; break; }
            builder.AppendEntry(slot.Entry);
            outCount++;
        }
        IndexImage image = builder.Freeze(
            Root,
            builtAtUtc ?? DateTime.UtcNow,
            wasTruncated,
            directoriesScanned ?? DirectoriesScanned);
        return new FilenameIndex(image);
    }
    /// <summary>Convenience wrapper over <see cref="ApplyDelta"/> for explicit add/update/remove lists.</summary>
    public FilenameIndex ApplyChanges(
        IEnumerable<IndexEntry>? addOrUpdate = null,
        IEnumerable<IndexEntryKey>? remove = null,
        DateTime? builtAtUtc = null,
        int maxEntries = DefaultMaxEntries,
        bool? truncated = null,
        int? directoriesScanned = null)
    {
        var delta = new FilenameIndexDelta();
        if (remove is not null) delta.Removals.AddRange(remove);
        if (addOrUpdate is not null) delta.Upserts.AddRange(addOrUpdate);
        return ApplyDelta(delta, builtAtUtc, maxEntries, truncated, directoriesScanned);
    }

    /// <summary>Applies a single rename (remove the old key, insert the renamed entry) without touching the file system.</summary>
    public FilenameIndex ApplyRename(
        IndexEntryKey oldKey,
        IndexEntry renamedEntry,
        DateTime? builtAtUtc = null,
        int maxEntries = DefaultMaxEntries,
        bool? truncated = null,
        int? directoriesScanned = null)
    {
        var delta = new FilenameIndexDelta();
        delta.Rename(oldKey, renamedEntry);
        return ApplyDelta(delta, builtAtUtc, maxEntries, truncated, directoriesScanned);
    }

    static string NormalizeRelativeFolder(string? value)
    {
        string rel = (value ?? "").Trim().Replace('/', Path.DirectorySeparatorChar).Trim(Path.DirectorySeparatorChar);
        if (rel == ".") return "";
        if (Path.IsPathRooted(rel)) throw new ArgumentException("Relative folder cannot be rooted.", nameof(value));
        foreach (string part in rel.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "..") throw new ArgumentException("Relative folder cannot escape the root.", nameof(value));
        }
        return rel;
    }

    static string ParentRelativeFolder(string relativeFolder)
    {
        int slash = relativeFolder.LastIndexOf(Path.DirectorySeparatorChar);
        return slash < 0 ? "" : relativeFolder[..slash];
    }

    static int FolderDepth(string relativeFolder)
    {
        if (relativeFolder.Length == 0) return 0;
        int depth = 1;
        for (int i = 0; i < relativeFolder.Length; i++)
            if (relativeFolder[i] == Path.DirectorySeparatorChar) depth++;
        return depth;
    }

    static IndexEntry CreateEntry(FileEntry entry, string relativeFolder, bool inheritedHidden)
    {
        bool isDir = entry.IsDirectory;
        return new IndexEntry(
            entry.Name,
            relativeFolder,
            isDir ? null : entry.Extension?.ToLowerInvariant(),
            isDir,
            entry.IsHidden,
            entry.IsSystem,
            entry.IsReparsePoint,
            inheritedHidden,
            isDir ? 0 : entry.Size,
            entry.Modified.Ticks,
            entry.Created.Ticks,
            entry.Kind);
    }

    /// <summary>
    /// Incrementally refreshes only the supplied relative folders (the paths reported by a file-system watcher)
    /// instead of walking the whole tree. Each path whose directory still exists has its subtree re-enumerated;
    /// the entry representing that path in its parent folder is refreshed by re-enumerating the parent's direct
    /// children. Entries under vanished paths are removed. An empty or root path falls back to a full
    /// <see cref="Build"/>. A new immutable snapshot is returned; this instance and any persisted file are never
    /// modified, so cancellation or an inaccessible directory cannot corrupt existing data.
    /// </summary>
    public FilenameIndex RescanDirectories(
        IEnumerable<string> relativeFolders,
        int maxEntries = DefaultMaxEntries,
        int maxDirectories = DefaultMaxDirectories,
        int maxDepth = DefaultMaxDepth,
        IProgress<IndexBuildProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(relativeFolders);
        if (maxEntries < 1) throw new ArgumentOutOfRangeException(nameof(maxEntries));
        if (maxDirectories < 1) throw new ArgumentOutOfRangeException(nameof(maxDirectories));
        if (maxDepth < 0) throw new ArgumentOutOfRangeException(nameof(maxDepth));
        ct.ThrowIfCancellationRequested();
        if (!Directory.Exists(Root)) throw new DirectoryNotFoundException("搜索位置不存在或已被移动。");
        IndexPruneRules rules = IndexPruneRules.FromEnvironment();

        var requested = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in relativeFolders)
            requested.Add(NormalizeRelativeFolder(folder));
        if (requested.Count == 0) return this;
        if (requested.Contains("")) return Build(Root, maxEntries, maxDirectories, maxDepth, progress, ct);

        // Keep only top-most dirty paths: a recursive scan of a dirty folder already covers its descendants.
        var dirtyDirectories = new List<string>();
        foreach (string folder in requested.Where(f => f.Length > 0).OrderBy(f => f.Length).ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            bool covered = false;
            foreach (string parent in dirtyDirectories)
            {
                if (folder.Length > parent.Length &&
                    folder.StartsWith(parent, StringComparison.OrdinalIgnoreCase) &&
                    folder[parent.Length] == Path.DirectorySeparatorChar)
                {
                    covered = true;
                    break;
                }
            }
            if (!covered) dirtyDirectories.Add(folder);
        }

        var directFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in dirtyDirectories)
        {
            string parent = ParentRelativeFolder(folder);
            if (parent.Length == 0 || requested.Contains(parent) || !dirtyDirectories.Any(d =>
                    parent.Length > d.Length && parent.StartsWith(d, StringComparison.OrdinalIgnoreCase) && parent[d.Length] == Path.DirectorySeparatorChar))
                directFolders.Add(parent);
        }

        var sourceEntries = MaterializeEntries();
        var directoryEntries = new Dictionary<IndexEntryKey, IndexEntry>(IndexEntryKeyComparer.Instance);
        foreach (var entry in sourceEntries)
            if (entry.IsDirectory) directoryEntries[KeyOf(entry)] = entry;

        bool IsRemoved(string relativeFolder)
        {
            if (directFolders.Contains(relativeFolder)) return true;
            foreach (string dirty in dirtyDirectories)
            {
                if (relativeFolder.Equals(dirty, StringComparison.OrdinalIgnoreCase)) return true;
                if (relativeFolder.Length > dirty.Length &&
                    relativeFolder.StartsWith(dirty, StringComparison.OrdinalIgnoreCase) &&
                    relativeFolder[dirty.Length] == Path.DirectorySeparatorChar)
                    return true;
            }
            return false;
        }

        bool ComputeInheritedHidden(string relativeFolder)
        {
            if (relativeFolder.Length == 0) return false;
            bool inherited = false;
            string current = "";
            foreach (string segment in relativeFolder.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                var key = new IndexEntryKey(current, segment);
                if (directoryEntries.TryGetValue(key, out var known))
                {
                    inherited = inherited || known.InHiddenFolder || known.IsHidden || known.IsSystem;
                }
                else
                {
                    string full = current.Length == 0 ? Path.Combine(Root, segment) : Path.Combine(Root, current, segment);
                    try
                    {
                        FileAttributes attributes = File.GetAttributes(full);
                        inherited = inherited || (attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0;
                    }
                    catch
                    {
                        // Missing/unreadable ancestors contribute nothing.
                    }
                }
                current = current.Length == 0 ? segment : current + Path.DirectorySeparatorChar + segment;
            }
            return inherited;
        }

        bool wasTruncated = Truncated;
        var retained = new List<IndexEntry>(sourceEntries.Length);
        foreach (var entry in sourceEntries)
        {
            if (IsRemoved(entry.RelativeFolder)) continue;
            if (retained.Count >= maxEntries)
            {
                wasTruncated = true;
                break;
            }
            retained.Add(entry);
        }

        var added = new List<IndexEntry>();
        int scannedDirectories = 0;

        bool HasCapacity() => retained.Count + added.Count < maxEntries;

        bool IsUnderPrunedFolder(string relativeFolder)
        {
            if (relativeFolder.Length == 0) return false;
            string current = "";
            foreach (string segment in relativeFolder.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = current.Length == 0 ? segment : current + Path.DirectorySeparatorChar + segment;
                string full = Path.Combine(Root, current);
                if (rules.ShouldSkipDirectoryContents(segment, full, isRoot: false)) return true;
            }
            return false;
        }

        void EnumerateDirect(string relativeFolder)
        {
            ct.ThrowIfCancellationRequested();
            if (IsUnderPrunedFolder(relativeFolder)) return;
            int depth = FolderDepth(relativeFolder);
            if (depth > maxDepth) return;
            string full = relativeFolder.Length == 0 ? Root : Path.Combine(Root, relativeFolder);
            if (!Directory.Exists(full)) return;
            if (scannedDirectories >= maxDirectories)
            {
                wasTruncated = true;
                return;
            }
            scannedDirectories++;
            bool inheritedHidden = ComputeInheritedHidden(relativeFolder);
            try
            {
                foreach (var entry in DirectoryLister.EnumerateChildren(full, ct))
                {
                    ct.ThrowIfCancellationRequested();
                    if (!HasCapacity())
                    {
                        wasTruncated = true;
                        break;
                    }
                    added.Add(CreateEntry(entry, relativeFolder, inheritedHidden));
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                // Ignore folders that vanished or became inaccessible.
            }
        }

        void EnumerateSubtree(string relativeFolder)
        {
            ct.ThrowIfCancellationRequested();
            if (IsUnderPrunedFolder(relativeFolder)) return;
            int startDepth = FolderDepth(relativeFolder);
            if (startDepth > maxDepth) return;
            string full = relativeFolder.Length == 0 ? Root : Path.Combine(Root, relativeFolder);
            if (!Directory.Exists(full)) return;
            var queue = new Queue<(string Path, string Relative, int Depth, bool InheritedHidden)>();
            queue.Enqueue((full, relativeFolder, startDepth, ComputeInheritedHidden(relativeFolder)));
            while (queue.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                if (scannedDirectories >= maxDirectories)
                {
                    wasTruncated = true;
                    break;
                }
                var (path, currentRelative, depth, inheritedHidden) = queue.Dequeue();
                scannedDirectories++;
                try
                {
                    foreach (var entry in DirectoryLister.EnumerateChildren(path, ct))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (!HasCapacity())
                        {
                            wasTruncated = true;
                            break;
                        }
                        added.Add(CreateEntry(entry, currentRelative, inheritedHidden));
                        if (entry.IsDirectory && !entry.IsReparsePoint && depth < maxDepth &&
                            !rules.ShouldSkipDirectoryContents(entry.Name, entry.Path, isRoot: false))
                        {
                            string childRelative = currentRelative.Length == 0 ? entry.Name : currentRelative + Path.DirectorySeparatorChar + entry.Name;
                            queue.Enqueue((entry.Path, childRelative, depth + 1, inheritedHidden || entry.IsHidden || entry.IsSystem));
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
                {
                    // Ignore folders that vanished or became inaccessible.
                }
                if (wasTruncated) break;
            }
        }

        foreach (string folder in directFolders) EnumerateDirect(folder);
        foreach (string folder in dirtyDirectories) EnumerateSubtree(folder);
        ct.ThrowIfCancellationRequested();

        var result = new IndexEntry[retained.Count + added.Count];
        retained.CopyTo(result, 0);
        added.CopyTo(result, retained.Count);
        int directoriesScanned = Math.Min(maxDirectories, 1 + result.Count(e => e.IsDirectory && !e.IsReparsePoint));
        var updated = FromEntries(Root, result, DateTime.UtcNow, wasTruncated, Math.Max(1, directoriesScanned));
        ReportProgress(progress, new IndexBuildProgress(updated.DirectoriesScanned, updated.EntryCount, Root));
        return updated;
    }

    internal IndexEntryView View => _view;
    internal bool ImageReleasedForTests => _image.IsDisposed;
    internal int DistinctNameCount => _view.DistinctNameCount;
    internal int DistinctFolderCount => _view.FolderCount;
    internal uint NameRefForEntry(int entryIndex) => _view.NameRef(entryIndex);
    internal uint FolderIdForEntry(int entryIndex) => _view.FolderId(entryIndex);
    internal string NameForNameRef(uint nameRef) => _view.GetNameString(nameRef);
    internal ulong CharMaskForNameRef(uint nameRef) => _view.NameMask(nameRef);

    /// <summary>Bytes retained for the precomputed flat name buffer and offsets used by in-memory matching.</summary>
    public long SearchCacheBytes => (long)_totalEntryNameChars * sizeof(char) + (long)(EntryCount + 1) * sizeof(int);

    /// <summary>Bytes retained by this snapshot (native image size or mapped file size).</summary>
    public long EstimatedMemoryBytes => _estimatedMemoryBytes;

    public string Root { get; }
    public DateTime BuiltAtUtc { get; }
    public bool Truncated { get; }
    public int DirectoriesScanned { get; }
    public IReadOnlyList<IndexEntry> Entries => _entriesView;
    public int EntryCount => _view.EntryCount;

    /// <summary>Default index directory: <c>%LOCALAPPDATA%\Awaf\index</c>.</summary>
    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Awaf", "index");

    /// <summary>Deterministic index file name for a root: readable leaf prefix plus a hash of the normalized path.</summary>
    public static string FileNameForRoot(string root)
    {
        string full = PathUtil.NormalizeOrThrow(root);
        string key = full.Replace('/', Path.DirectorySeparatorChar).ToUpperInvariant();
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        string hashHex = Convert.ToHexString(hash, 0, 8).ToLowerInvariant();

        string leaf = Path.GetFileName(Path.TrimEndingDirectorySeparator(full));
        if (string.IsNullOrEmpty(leaf))
        {
            string? pathRoot = Path.GetPathRoot(full);
            leaf = string.IsNullOrEmpty(pathRoot) ? "root" : pathRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, ':');
        }
        var sb = new StringBuilder(16);
        foreach (char c in leaf)
        {
            if (sb.Length >= 16) break;
            sb.Append(char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_');
        }
        string prefix = sb.Length > 0 ? sb.ToString().ToLowerInvariant() : "root";
        return $"idx-{prefix}-{hashHex}.awafidx";
    }

    public static string FilePathForRoot(string root, string? directory = null)
    {
        string dir = string.IsNullOrWhiteSpace(directory) ? DefaultDirectory : directory!;
        return Path.Combine(dir, FileNameForRoot(root));
    }

    /// <summary>
    /// True when the snapshot was taken within <paramref name="ttl"/> (default 10 minutes) of <paramref name="utcNow"/>
    /// and covered the whole tree. Truncated snapshots are never treated as fresh so the caller rebuilds instead of
    /// returning incomplete search results.
    /// </summary>
    public bool IsFresh(DateTime utcNow, TimeSpan? ttl = null)
    {
        if (Truncated) return false;
        TimeSpan window = ttl ?? DefaultTtl;
        if (window < TimeSpan.Zero) window = TimeSpan.Zero;
        TimeSpan age = utcNow - BuiltAtUtc;
        return age >= TimeSpan.Zero && age <= window;
    }

    /// <summary>
    /// Walks <paramref name="root"/> breadth-first (same order as <see cref="FileSearchService"/>), collecting
    /// metadata for files and folders. Hidden entries are indexed and flagged for query-time filtering; reparse
    /// directories are recorded but never descended. Bounded by <paramref name="maxEntries"/>,
    /// <paramref name="maxDirectories"/> and <paramref name="maxDepth"/>; hitting a bound sets <see cref="Truncated"/>.
    /// </summary>
    public static FilenameIndex Build(
        string root,
        int maxEntries = DefaultMaxEntries,
        int maxDirectories = DefaultMaxDirectories,
        int maxDepth = DefaultMaxDepth,
        IProgress<IndexBuildProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (maxEntries < 1) throw new ArgumentOutOfRangeException(nameof(maxEntries));
        if (maxDirectories < 1) throw new ArgumentOutOfRangeException(nameof(maxDirectories));
        if (maxDepth < 0) throw new ArgumentOutOfRangeException(nameof(maxDepth));
        IndexPruneRules rules = IndexPruneRules.FromEnvironment();

        string fullRoot = PathUtil.NormalizeOrThrow(root);
        if (!Directory.Exists(fullRoot)) throw new DirectoryNotFoundException("搜索位置不存在或已被移动。");

        using var builder = new FilenameIndexBuilder();
        var queue = new Queue<(string Path, int Depth, bool InHiddenFolder)>();
        queue.Enqueue((fullRoot, 0, false));
        int dirs = 0;
        bool truncated = false;
        int lastReportDirs = -1;
        int lastReportEntries = -1;

        while (queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            if (dirs >= maxDirectories)
            {
                truncated = true;
                break;
            }

            var (dir, depth, inheritedHidden) = queue.Dequeue();
            dirs++;

            string relative = Path.GetRelativePath(fullRoot, dir);
            if (relative == ".") relative = "";

            try
            {
                foreach (var entry in DirectoryLister.EnumerateChildren(dir, ct))
                {
                    ct.ThrowIfCancellationRequested();
                    if (builder.EntryCount >= maxEntries)
                    {
                        truncated = true;
                        break;
                    }

                    bool isDir = entry.IsDirectory;
                    builder.AppendEntry(new IndexEntry(
                        entry.Name,
                        relative,
                        isDir ? null : entry.Extension?.ToLowerInvariant(),
                        isDir,
                        entry.IsHidden,
                        entry.IsSystem,
                        entry.IsReparsePoint,
                        inheritedHidden,
                        isDir ? 0 : entry.Size,
                        entry.Modified.Ticks,
                        entry.Created.Ticks,
                        entry.Kind));

                    if (isDir && !entry.IsReparsePoint && depth < maxDepth &&
                        !rules.ShouldSkipDirectoryContents(entry.Name, entry.Path, isRoot: false))
                        queue.Enqueue((entry.Path, depth + 1, inheritedHidden || entry.IsHidden || entry.IsSystem));
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                // Ignore folders that vanished or became inaccessible while walking the tree.
            }

            if (truncated) break;
            if (progress is not null && (dirs == 1 || dirs - lastReportDirs >= 32 || builder.EntryCount - lastReportEntries >= 4096))
            {
                lastReportDirs = dirs;
                lastReportEntries = builder.EntryCount;
                ReportProgress(progress, new IndexBuildProgress(dirs, builder.EntryCount, dir));
            }
        }

        ct.ThrowIfCancellationRequested();
        ReportProgress(progress, new IndexBuildProgress(dirs, builder.EntryCount, fullRoot));
        IndexImage image = builder.Freeze(fullRoot, DateTime.UtcNow, truncated, dirs);
        return new FilenameIndex(image);
    }

    /// <summary>Builds an index on a background thread.</summary>
    public static Task<FilenameIndex> BuildAsync(
        string root,
        int maxEntries = DefaultMaxEntries,
        int maxDirectories = DefaultMaxDirectories,
        int maxDepth = DefaultMaxDepth,
        IProgress<IndexBuildProgress>? progress = null,
        CancellationToken ct = default)
    {
        return Task.Run(() => Build(root, maxEntries, maxDirectories, maxDepth, progress, ct), ct);
    }

    /// <summary>
    /// Atomically writes the snapshot into <paramref name="directory"/> (default <see cref="DefaultDirectory"/>).
    /// Writes a temporary <c>.tmp</c> file first and replaces the final file under a per-file lock; on failure
    /// the temporary file is removed. Existing memory-mapped snapshots stay valid because the file is opened with
    /// delete sharing and replaced by rename.
    /// </summary>
    public unsafe void Save(string? directory = null)
    {
        string dir = string.IsNullOrWhiteSpace(directory) ? DefaultDirectory : directory!;
        Directory.CreateDirectory(dir);
        string path = FilePathForRoot(Root, dir);
        int length = _image.Length;
        if (length < IndexV3Format.HeaderSize || length > IndexV3Format.MaxFileBytes)
            throw new InvalidOperationException("索引数据过大，无法保存。");

        lock (LockFor(path))
        {
            string tmp = path + "." + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ".tmp";
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024))
                {
                    Span<byte> header = stackalloc byte[IndexV3Format.HeaderSize];
                    new ReadOnlySpan<byte>(_image.Pointer, IndexV3Format.HeaderSize).CopyTo(header);
                    BinaryPrimitives.WriteInt64LittleEndian(header.Slice(IndexV3Format.HBuiltAt, 8), BuiltAtUtc.Ticks);
                    BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(IndexV3Format.HFlags, 4), (uint)(Truncated ? 1 : 0));
                    BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(IndexV3Format.HDirs, 4), (uint)DirectoriesScanned);
                    fs.Write(header);
                    fs.Write(new ReadOnlySpan<byte>(_image.Pointer + IndexV3Format.HeaderSize, length - IndexV3Format.HeaderSize));
                    fs.Flush(flushToDisk: false);
                }
                try
                {
                    File.Move(tmp, path, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Windows refuses MoveFileEx replacement and DeleteFile while another snapshot maps the target.
                    // Unlink it with POSIX delete semantics (open handles/mappings keep reading the unlinked file
                    // until released), then move the new index into the freed directory entry.
                    if (!File.Exists(path)) throw;
                    if (!TryPosixUnlink(path)) File.Delete(path);
                    File.Move(tmp, path);
                }
            }
            catch
            {
                TryDeleteFile(tmp);
                throw;
            }
        }
    }

    /// <summary>Loads the index for <paramref name="root"/> from the default index directory.</summary>
    public static FilenameIndex? TryLoad(string root, out string error) => TryLoad(root, null, out error);

    /// <summary>
    /// Memory-maps and validates the index for <paramref name="root"/> from <paramref name="directory"/>.
    /// Returns null for missing, corrupt, truncated, mismatched or incompatible-version files; never throws.
    /// </summary>
    public static FilenameIndex? TryLoad(string root, string? directory, out string error)
    {
        error = "";
        string fullRoot;
        try { fullRoot = PathUtil.NormalizeOrThrow(root); }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }

        string path = FilePathForRoot(fullRoot, directory);
        IndexImage? image = IndexV3Loader.TryOpenMapped(path, fullRoot, out error);
        if (image is null) return null;
        try
        {
            return new FilenameIndex(image);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            error = "索引文件无法读取：" + ex.Message;
            return null;
        }
    }

    static void ReportProgress(IProgress<IndexBuildProgress>? progress, IndexBuildProgress value)
    {
        if (progress is null) return;
        try { progress.Report(value); }
        catch { /* progress observers must never break indexing */ }
    }

    static object LockFor(string path) => s_fileLocks.GetOrAdd(Path.GetFullPath(path), static _ => new object());

    [StructLayout(LayoutKind.Sequential)]
    struct FileDispositionInfoEx
    {
        public uint Flags;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetFileInformationByHandle(
        SafeFileHandle hFile,
        int fileInformationClass,
        ref FileDispositionInfoEx lpFileInformation,
        uint dwBufferSize);

    /// <summary>
    /// Removes a directory entry even while it is memory-mapped by opening it with DELETE access and using
    /// FILE_DISPOSITION_POSIX_SEMANTICS (Windows 10 1709+). Falls back to false on older systems.
    /// </summary>
    static bool TryPosixUnlink(string path)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using SafeFileHandle handle = CreateFileW(
                path,
                dwDesiredAccess: 0x00010000u, // DELETE
                dwShareMode: 0x7u, // READ | WRITE | DELETE
                IntPtr.Zero,
                dwCreationDisposition: 3u, // OPEN_EXISTING
                dwFlagsAndAttributes: 0x80u, // FILE_ATTRIBUTE_NORMAL
                IntPtr.Zero);
            if (handle.IsInvalid) return false;
            var info = new FileDispositionInfoEx { Flags = 0x3u }; // DELETE | POSIX_SEMANTICS
            return SetFileInformationByHandle(handle, 21 /* FileDispositionInfoEx */, ref info, (uint)Marshal.SizeOf<FileDispositionInfoEx>());
        }
        catch
        {
            return false;
        }
    }

    static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup of temporary index files.
        }
    }
}
