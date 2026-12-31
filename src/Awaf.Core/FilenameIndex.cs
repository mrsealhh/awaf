using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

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
/// Persistent filename index for one root folder. The index is an immutable snapshot built off the UI thread,
/// stored under <c>%LOCALAPPDATA%\Awaf\index</c> (or an injected directory) in a versioned, checksummed binary
/// format. Reparse points are recorded but never followed. Refresh policy lives in <see cref="FileIndexService"/>:
/// a fresh index (within TTL) answers queries without touching the file system; a stale index is rebuilt by a
/// full rescan and atomically replaced.
/// </summary>
public sealed class FilenameIndex
{
    public const int FormatVersion = 2;
    // Sized to cover whole normal local NTFS drives without truncation (measured: C:\ ~1.44M entries /
    // ~368k dirs, F:\ ~1.83M entries) while still bounding worst-case memory and on-disk payloads.
    public const int DefaultMaxEntries = 2_500_000;
    public const int DefaultMaxDirectories = 500_000;
    public const int DefaultMaxDepth = 64;
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(10);

    const int MaxPayloadBytes = 512 * 1024 * 1024;
    const int HeaderOverhead = 16 + 8; // magic + version + payload length + checksum
    const int MaxTableCount = 1_000_000;
    const int MaxEntryCount = 5_000_000;
    static readonly byte[] s_magic = "AWAFIDX\u0000"u8.ToArray();
    static readonly ConcurrentDictionary<string, object> s_fileLocks = new(StringComparer.OrdinalIgnoreCase);
    static readonly EnumerationOptions s_enumeration = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    readonly char[] _nameChars;
    readonly char[] _normalizedNames;
    readonly int[] _nameOffsets;
    readonly string[] _folders;
    readonly int[] _folderIds;
    readonly int _entryCount;
    readonly byte[] _flags;
    readonly byte[] _kinds;
    readonly long[] _sizes;
    readonly long[] _modifiedTicks;
    readonly long[] _createdTicks;
    readonly long _estimatedMemoryBytes;
    readonly EntryListView _entriesView;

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

    FilenameIndex(
        string root, DateTime builtAtUtc, bool truncated, int directoriesScanned,
        char[] nameChars, char[] normalizedNames, int[] nameOffsets, string[] folders,
        int[] folderIds, byte[] flags, byte[] kinds, long[] sizes, long[] modifiedTicks, long[] createdTicks, int? entryCount = null)
    {
        Root = root;
        BuiltAtUtc = builtAtUtc;
        Truncated = truncated;
        DirectoriesScanned = directoriesScanned;
        _nameChars = nameChars;
        _normalizedNames = normalizedNames;
        _nameOffsets = nameOffsets;
        _folders = folders;
        _folderIds = folderIds;
        _entryCount = entryCount ?? folderIds.Length;
        _flags = flags;
        _kinds = kinds;
        _sizes = sizes;
        _modifiedTicks = modifiedTicks;
        _createdTicks = createdTicks;
        _entriesView = new EntryListView(this);
        long folderBytes = 0;
        for (int i = 0; i < folders.Length; i++) folderBytes += 24 + (long)folders[i].Length * 2;
        int count = folderIds.Length;
        _estimatedMemoryBytes = (long)_nameChars.Length * sizeof(char) + (long)_normalizedNames.Length * sizeof(char) +
            (long)_nameOffsets.Length * sizeof(int) + folderBytes +
            (long)count * (sizeof(int) + sizeof(byte) + sizeof(byte) + sizeof(long) * 3);
    }

    FilenameIndex(string root, DateTime builtAtUtc, bool truncated, int directoriesScanned, IndexEntry[] entries)
        : this(root, builtAtUtc, truncated, directoriesScanned, BuildCompact(entries))
    {
    }

    FilenameIndex(string root, DateTime builtAtUtc, bool truncated, int directoriesScanned, CompactColumns columns)
        : this(root, builtAtUtc, truncated, directoriesScanned,
            columns.NameChars, columns.NormalizedNames, columns.NameOffsets, columns.Folders,
            columns.FolderIds, columns.Flags, columns.Kinds, columns.Sizes, columns.ModifiedTicks, columns.CreatedTicks)
    {
    }

    sealed class CompactColumns
    {
        public required char[] NameChars;
        public required char[] NormalizedNames;
        public required int[] NameOffsets;
        public required string[] Folders;
        public required int[] FolderIds;
        public required byte[] Flags;
        public required byte[] Kinds;
        public required long[] Sizes;
        public required long[] ModifiedTicks;
        public required long[] CreatedTicks;
    }

    static CompactColumns BuildCompact(IReadOnlyList<IndexEntry> entries)
    {
        int count = entries.Count;
        var offsets = new int[count + 1];
        long totalChars = 0;
        for (int i = 0; i < count; i++)
        {
            string name = entries[i].Name ?? throw new ArgumentException("Index entry names cannot be null.", nameof(entries));
            totalChars += name.Length;
            if (totalChars > int.MaxValue) throw new InvalidOperationException(Awaf.Core.Loc.T("索引文件名数据过大，无法建立内存检索缓存。"));
        }
        var nameChars = GC.AllocateUninitializedArray<char>((int)totalChars);
        var normalized = Array.Empty<char>();
        var folderList = new List<string>();
        var folderMap = new Dictionary<string, int>(StringComparer.Ordinal);
        var folderIds = new int[count];
        var flags = new byte[count];
        var kinds = new byte[count];
        var sizes = new long[count];
        var modified = new long[count];
        var created = new long[count];
        int pos = 0;
        for (int i = 0; i < count; i++)
        {
            IndexEntry e = entries[i];
            offsets[i] = pos;
            string name = e.Name;
            for (int c = 0; c < name.Length; c++)
            {
                nameChars[pos++] = name[c];
            }
            string folder = e.RelativeFolder ?? "";
            if (!folderMap.TryGetValue(folder, out int fid))
            {
                fid = folderList.Count;
                folderMap[folder] = fid;
                folderList.Add(folder);
            }
            folderIds[i] = fid;
            byte fl = 0;
            if (e.IsDirectory) fl |= 1 << 0;
            if (e.IsHidden) fl |= 1 << 1;
            if (e.IsSystem) fl |= 1 << 2;
            if (e.IsReparsePoint) fl |= 1 << 3;
            if (e.InHiddenFolder) fl |= 1 << 4;
            flags[i] = fl;
            kinds[i] = (byte)e.Kind;
            sizes[i] = e.Size;
            modified[i] = e.ModifiedTicks;
            created[i] = e.CreatedTicks;
        }
        offsets[count] = pos;
        return new CompactColumns
        {
            NameChars = nameChars,
            NormalizedNames = normalized,
            NameOffsets = offsets,
            Folders = [.. folderList],
            FolderIds = folderIds,
            Flags = flags,
            Kinds = kinds,
            Sizes = sizes,
            ModifiedTicks = modified,
            CreatedTicks = created,
        };
    }

    // O(1) freshness bump: shares all immutable column buffers.
    FilenameIndex(FilenameIndex source, DateTime builtAtUtc)
    {
        Root = source.Root;
        BuiltAtUtc = builtAtUtc;
        Truncated = source.Truncated;
        DirectoriesScanned = source.DirectoriesScanned;
        _nameChars = source._nameChars;
        _normalizedNames = source._normalizedNames;
        _nameOffsets = source._nameOffsets;
        _folders = source._folders;
        _folderIds = source._folderIds;
        _entryCount = source._entryCount;
        _flags = source._flags;
        _kinds = source._kinds;
        _sizes = source._sizes;
        _modifiedTicks = source._modifiedTicks;
        _createdTicks = source._createdTicks;
        _estimatedMemoryBytes = source._estimatedMemoryBytes;
        _entriesView = new EntryListView(this);
    }

    internal IndexEntry GetEntry(int index)
    {
        if ((uint)index >= (uint)EntryCount) throw new ArgumentOutOfRangeException(nameof(index));
        int start = _nameOffsets[index];
        int length = _nameOffsets[index + 1] - start;
        string name = new string(_nameChars, start, length);
        string folder = _folders[_folderIds[index]];
        byte flags = _flags[index];
        bool isDir = (flags & 1) != 0;
        return new IndexEntry(
            name, folder, isDir ? null : Path.GetExtension(name).ToLowerInvariant(),
            isDir, (flags & 2) != 0, (flags & 4) != 0, (flags & 8) != 0, (flags & 16) != 0,
            _sizes[index], _modifiedTicks[index], _createdTicks[index], (FileKind)_kinds[index]);
    }

    IndexEntry[] MaterializeEntries()
    {
        var result = new IndexEntry[EntryCount];
        for (int i = 0; i < result.Length; i++) result[i] = GetEntry(i);
        return result;
    }

    public FilenameIndex Touch(DateTime builtAtUtc) => new(this, builtAtUtc);

    /// <summary>
    /// Creates an immutable in-memory index snapshot directly from entries (for tests, tools and synthetic benchmarks).
    /// The input list is copied; <paramref name="root"/> is stored as given.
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
        var copy = new IndexEntry[entries.Count];
        for (int i = 0; i < copy.Length; i++)
        {
            copy[i] = entries[i];
            if (copy[i].Name is null) throw new ArgumentException("Index entry names cannot be null.", nameof(entries));
        }
        return new FilenameIndex(root, builtAtUtc ?? DateTime.UtcNow, truncated, directoriesScanned, copy);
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
        h ^= 0xFFFF;
        h *= 16777619;
        for (int i = 0; i < name.Length; i++)
        {
            h ^= char.ToUpperInvariant(name[i]);
            h *= 16777619;
        }
        return (int)h;
    }

    static void ValidateEntry(in IndexEntry entry)
    {
        if (entry.Name is null) throw new ArgumentException("Index entry names cannot be null.", nameof(entry));
        if (entry.RelativeFolder is null) throw new ArgumentException("Index entry folders cannot be null.", nameof(entry));
    }

    /// <summary>
    /// Applies an incremental change set (add, update, remove, rename via remove + upsert) without touching the file
    /// system. Existing entries keep their relative order; replacements stay in place and new entries are appended.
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

        int capacity = Math.Min(maxEntries, EntryCount + upsertOrder.Count);
        int baseChars = _nameOffsets[_entryCount];
        long extraChars = 0;
        foreach (var slot in upsertOrder) extraChars += slot.Entry.Name.Length;
        if (baseChars + extraChars > int.MaxValue) throw new InvalidOperationException(Awaf.Core.Loc.T("索引文件名数据过大。"));
        int nameCapacity = (int)(baseChars + extraChars);
        var outChars = GC.AllocateUninitializedArray<char>(nameCapacity);
        var outOffsets = new int[capacity + 1];
        var outFolderIds = new int[capacity];
        var outFlags = new byte[capacity];
        var outKinds = new byte[capacity];
        var outSizes = new long[capacity];
        var outModified = new long[capacity];
        var outCreated = new long[capacity];
        var folders = new List<string>(_folders);
        var folderMap = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < folders.Count; i++) folderMap[folders[i]] = i;
        int outCount = 0;
        int namePos = 0;
        bool wasTruncated = truncated ?? Truncated;

        int Append(in IndexEntry e)
        {
            int fid;
            string folder = e.RelativeFolder ?? "";
            if (!folderMap.TryGetValue(folder, out fid))
            {
                fid = folders.Count;
                folders.Add(folder);
                folderMap[folder] = fid;
            }
            outOffsets[outCount] = namePos;
            string name = e.Name;
            name.AsSpan().CopyTo(outChars.AsSpan(namePos));
            namePos += name.Length;
            outFolderIds[outCount] = fid;
            byte fl = 0;
            if (e.IsDirectory) fl |= 1;
            if (e.IsHidden) fl |= 2;
            if (e.IsSystem) fl |= 4;
            if (e.IsReparsePoint) fl |= 8;
            if (e.InHiddenFolder) fl |= 16;
            outFlags[outCount] = fl;
            outKinds[outCount] = (byte)e.Kind;
            outSizes[outCount] = e.Size;
            outModified[outCount] = e.ModifiedTicks;
            outCreated[outCount] = e.CreatedTicks;
            outCount++;
            return outCount - 1;
        }

        for (int i = 0; i < _entryCount; i++)
        {
            string folder = _folders[_folderIds[i]];
            ReadOnlySpan<char> name = new(_nameChars, _nameOffsets[i], _nameOffsets[i + 1] - _nameOffsets[i]);
            int h = KeyHash(folder, name);
            bool isRemoved = false;
            if (removedBuckets.TryGetValue(h, out var rlist))
            {
                foreach (var key in rlist)
                {
                    if (string.Equals(folder, key.RelativeFolder, StringComparison.OrdinalIgnoreCase) &&
                        name.Equals(key.Name.AsSpan(), StringComparison.OrdinalIgnoreCase))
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
                    if (string.Equals(folder, f, StringComparison.OrdinalIgnoreCase) &&
                        name.Equals(slot.Entry.Name.AsSpan(), StringComparison.OrdinalIgnoreCase))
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
                Append(match.Entry);
                continue;
            }
            outOffsets[outCount] = namePos;
            name.CopyTo(outChars.AsSpan(namePos));
            namePos += name.Length;
            outFolderIds[outCount] = _folderIds[i];
            outFlags[outCount] = _flags[i];
            outKinds[outCount] = _kinds[i];
            outSizes[outCount] = _sizes[i];
            outModified[outCount] = _modifiedTicks[i];
            outCreated[outCount] = _createdTicks[i];
            outCount++;
        }
        foreach (var slot in upsertOrder)
        {
            if (slot.Applied) continue;
            if (outCount >= maxEntries) { wasTruncated = true; break; }
            Append(slot.Entry);
        }
        outOffsets[outCount] = namePos;
        return new FilenameIndex(
            Root,
            builtAtUtc ?? DateTime.UtcNow,
            wasTruncated,
            directoriesScanned ?? DirectoriesScanned,
            outChars, Array.Empty<char>(), outOffsets, [.. folders],
            outFolderIds, outFlags, outKinds, outSizes, outModified, outCreated, outCount);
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
        if (!Directory.Exists(Root)) throw new DirectoryNotFoundException(Awaf.Core.Loc.T("搜索位置不存在或已被移动。"));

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

        void EnumerateDirect(string relativeFolder)
        {
            ct.ThrowIfCancellationRequested();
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
                        if (entry.IsDirectory && !entry.IsReparsePoint && depth < maxDepth)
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
        var updated = new FilenameIndex(Root, DateTime.UtcNow, wasTruncated, Math.Max(1, directoriesScanned), result);
        ReportProgress(progress, new IndexBuildProgress(updated.DirectoriesScanned, updated.EntryCount, Root));
        return updated;
    }

    internal char[] NameChars => _nameChars;
    /// <summary>Ordinal-uppercase names concatenated into one flat buffer; entry <c>i</c> occupies <c>[offsets[i], offsets[i+1])</c>.</summary>
    internal char[] NormalizedNames => _normalizedNames;

    internal int[] NameOffsets => _nameOffsets;
    internal string[] Folders => _folders;
    internal int[] FolderIds => _folderIds;
    internal byte[] Flags => _flags;
    internal byte[] Kinds => _kinds;
    internal long[] Sizes => _sizes;
    internal long[] ModifiedTicks => _modifiedTicks;
    internal long[] CreatedTicks => _createdTicks;

    /// <summary>Bytes retained for the precomputed flat name buffer and offsets used by in-memory matching.</summary>
    public long SearchCacheBytes => (long)Math.Max(0, _nameOffsets[EntryCount]) * sizeof(char) + (long)_nameOffsets.Length * sizeof(int);

    /// <summary>Conservative estimate of all managed memory retained by this snapshot (used to bound the service cache).</summary>
    public long EstimatedMemoryBytes => _estimatedMemoryBytes;

    static void BuildNormalizedNames(IndexEntry[] entries, out char[] chars, out int[] offsets)
    {
        offsets = new int[entries.Length + 1];
        long total = 0;
        for (int i = 0; i < entries.Length; i++)
        {
            string name = entries[i].Name;
            if (name is null) throw new ArgumentException("Index entry names cannot be null.", nameof(entries));
            total += name.Length;
            if (total > int.MaxValue) throw new InvalidOperationException(Awaf.Core.Loc.T("索引文件名数据过大，无法建立内存检索缓存。"));
        }
        chars = GC.AllocateUninitializedArray<char>((int)total);
        int position = 0;
        for (int i = 0; i < entries.Length; i++)
        {
            offsets[i] = position;
            string name = entries[i].Name;
            for (int c = 0; c < name.Length; c++)
                chars[position++] = char.IsAscii(name[c])
                    ? (name[c] >= 'a' && name[c] <= 'z' ? (char)(name[c] - 32) : name[c])
                    : char.ToUpperInvariant(name[c]);
        }
        offsets[entries.Length] = position;
    }

    public string Root { get; }
    public DateTime BuiltAtUtc { get; }
    public bool Truncated { get; }
    public int DirectoriesScanned { get; }
    public IReadOnlyList<IndexEntry> Entries => _entriesView;
    public int EntryCount => _entryCount;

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

        string fullRoot = PathUtil.NormalizeOrThrow(root);
        if (!Directory.Exists(fullRoot)) throw new DirectoryNotFoundException(Awaf.Core.Loc.T("搜索位置不存在或已被移动。"));

        var entries = new List<IndexEntry>();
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
                    if (entries.Count >= maxEntries)
                    {
                        truncated = true;
                        break;
                    }

                    bool isDir = entry.IsDirectory;
                    entries.Add(new IndexEntry(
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

                    if (isDir && !entry.IsReparsePoint && depth < maxDepth)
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
            if (progress is not null && (dirs == 1 || dirs - lastReportDirs >= 32 || entries.Count - lastReportEntries >= 4096))
            {
                lastReportDirs = dirs;
                lastReportEntries = entries.Count;
                ReportProgress(progress, new IndexBuildProgress(dirs, entries.Count, dir));
            }
        }

        ct.ThrowIfCancellationRequested();
        ReportProgress(progress, new IndexBuildProgress(dirs, entries.Count, fullRoot));
        return new FilenameIndex(fullRoot, DateTime.UtcNow, truncated, dirs, [.. entries]);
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
    /// the temporary file is removed.
    /// </summary>
    public void Save(string? directory = null)
    {
        string dir = string.IsNullOrWhiteSpace(directory) ? DefaultDirectory : directory!;
        Directory.CreateDirectory(dir);
        string path = FilePathForRoot(Root, dir);
        byte[] payload = SerializePayload();
        if (payload.Length > MaxPayloadBytes) throw new InvalidOperationException(Awaf.Core.Loc.T("索引数据过大，无法保存。"));
        ulong checksum = Fnv1a64(payload);

        lock (LockFor(path))
        {
            string tmp = path + "." + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ".tmp";
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024))
                using (var writer = new BinaryWriter(fs, Encoding.UTF8, leaveOpen: true))
                {
                    writer.Write(s_magic);
                    writer.Write(FormatVersion);
                    writer.Write(payload.Length);
                    writer.Write(payload);
                    writer.Write(checksum);
                    writer.Flush();
                    fs.Flush(flushToDisk: false);
                }
                File.Move(tmp, path, overwrite: true);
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
    /// Loads and validates the index for <paramref name="root"/> from <paramref name="directory"/>.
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
        try
        {
            if (!File.Exists(path))
            {
                error = Awaf.Core.Loc.T("索引文件不存在。");
                return null;
            }
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long length = fs.Length;
            if (length < HeaderOverhead || length > HeaderOverhead + (long)MaxPayloadBytes)
            {
                error = Awaf.Core.Loc.T("索引文件已损坏或截断。");
                return null;
            }

            Span<byte> header = stackalloc byte[16];
            fs.ReadExactly(header);
            if (!header[..s_magic.Length].SequenceEqual(s_magic))
            {
                error = Awaf.Core.Loc.T("索引文件格式无效。");
                return null;
            }
            int version = BinaryPrimitives.ReadInt32LittleEndian(header[8..12]);
            if (version != 1 && version != FormatVersion)
            {
                error = Awaf.Core.Loc.T("索引版本不兼容，已忽略。");
                return null;
            }
            int payloadLength = BinaryPrimitives.ReadInt32LittleEndian(header[12..16]);
            if (payloadLength <= 0 || payloadLength > MaxPayloadBytes || HeaderOverhead + (long)payloadLength != length)
            {
                error = Awaf.Core.Loc.T("索引文件已损坏或截断。");
                return null;
            }

            byte[] payload = new byte[payloadLength];
            fs.ReadExactly(payload);
            Span<byte> trailer = stackalloc byte[8];
            fs.ReadExactly(trailer);
            ulong stored = BinaryPrimitives.ReadUInt64LittleEndian(trailer);
            if (stored != Fnv1a64(payload))
            {
                error = Awaf.Core.Loc.T("索引校验失败，文件可能已损坏。");
                return null;
            }
            return version == 1 ? ParsePayloadLegacyV1(payload, fullRoot) : ParseCompactPayload(payload, fullRoot);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            error = Awaf.Core.Loc.T("索引文件无法读取：") + ex.Message;
            return null;
        }
    }

    byte[] SerializePayload()
    {
        int count = EntryCount;
        using var ms = new MemoryStream(Math.Max(256, count * 48));
        using (var writer = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Root);
            writer.Write(BuiltAtUtc.Ticks);
            writer.Write((byte)(Truncated ? 1 : 0));
            writer.Write(DirectoriesScanned);
            writer.Write(_folders.Length);
            foreach (string folder in _folders) writer.Write(folder);
            writer.Write(count);
            int usedChars = _nameOffsets[count];
            writer.Write(usedChars);
            writer.Write(_nameChars, 0, usedChars);
            for (int i = 0; i <= count; i++) writer.Write(_nameOffsets[i]);
            for (int i = 0; i < count; i++) writer.Write(_folderIds[i]);
            writer.Write(_flags, 0, count);
            writer.Write(_kinds, 0, count);
            for (int i = 0; i < count; i++) writer.Write(_sizes[i]);
            for (int i = 0; i < count; i++) writer.Write(_modifiedTicks[i]);
            for (int i = 0; i < count; i++) writer.Write(_createdTicks[i]);
            writer.Flush();
        }
        return ms.ToArray();
    }

    static FilenameIndex ParseCompactPayload(byte[] payload, string expectedRoot)
    {
        using var ms = new MemoryStream(payload, writable: false);
        using var reader = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true);
        string root = reader.ReadString();
        if (!string.Equals(root, expectedRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Awaf.Core.Loc.T("索引与当前文件夹不匹配。"));
        long builtTicks = reader.ReadInt64();
        if (builtTicks < 0 || builtTicks > DateTime.MaxValue.Ticks) throw new InvalidDataException(Awaf.Core.Loc.T("索引时间无效。"));
        DateTime builtAtUtc = new(builtTicks, DateTimeKind.Utc);
        byte flagsByte = reader.ReadByte();
        if ((flagsByte & ~1) != 0) throw new InvalidDataException(Awaf.Core.Loc.T("索引标志无效。"));
        bool truncated = (flagsByte & 1) != 0;
        int dirsScanned = reader.ReadInt32();
        if (dirsScanned < 0) throw new InvalidDataException(Awaf.Core.Loc.T("索引目录计数无效。"));
        int folderCount = reader.ReadInt32();
        if (folderCount < 0 || folderCount > MaxTableCount) throw new InvalidDataException(Awaf.Core.Loc.T("索引文件夹表无效。"));
        var folders = new string[folderCount];
        for (int i = 0; i < folderCount; i++) folders[i] = reader.ReadString();
        int count = reader.ReadInt32();
        if (count < 0 || count > MaxEntryCount) throw new InvalidDataException(Awaf.Core.Loc.T("索引条目计数无效。"));
        int charCount = reader.ReadInt32();
        if (charCount < 0 || charCount > int.MaxValue / 2) throw new InvalidDataException(Awaf.Core.Loc.T("索引文件名字符表无效。"));
        char[] nameChars = reader.ReadChars(charCount);
        if (nameChars.Length != charCount) throw new InvalidDataException(Awaf.Core.Loc.T("索引文件名字符表长度无效。"));
        int[] offsets = new int[count + 1];
        for (int i = 0; i <= count; i++)
        {
            offsets[i] = reader.ReadInt32();
            if (offsets[i] < 0 || offsets[i] > charCount || (i > 0 && offsets[i] < offsets[i - 1]))
                throw new InvalidDataException(Awaf.Core.Loc.T("索引名字偏移无效。"));
        }
        var folderIds = new int[count];
        for (int i = 0; i < count; i++)
        {
            folderIds[i] = reader.ReadInt32();
            if (folderIds[i] < 0 || folderIds[i] >= folderCount) throw new InvalidDataException(Awaf.Core.Loc.T("索引条目文件夹无效。"));
        }
        var flags = new byte[count];
        reader.Read(flags, 0, count);
        var kinds = new byte[count];
        reader.Read(kinds, 0, count);
        for (int i = 0; i < count; i++)
        {
            if ((flags[i] & ~0x1F) != 0) throw new InvalidDataException(Awaf.Core.Loc.T("索引条目标志无效。"));
            if (kinds[i] > (byte)FileKind.Ebook) throw new InvalidDataException(Awaf.Core.Loc.T("索引条目类型无效。"));
        }
        var sizes = new long[count];
        var modified = new long[count];
        var created = new long[count];
        for (int i = 0; i < count; i++)
        {
            sizes[i] = reader.ReadInt64();
            if (sizes[i] < 0) throw new InvalidDataException(Awaf.Core.Loc.T("索引条目大小无效。"));
        }
        for (int i = 0; i < count; i++)
        {
            modified[i] = reader.ReadInt64();
            if (modified[i] < 0 || modified[i] > DateTime.MaxValue.Ticks) throw new InvalidDataException(Awaf.Core.Loc.T("索引条目修改时间无效。"));
        }
        for (int i = 0; i < count; i++)
        {
            created[i] = reader.ReadInt64();
            if (created[i] < 0 || created[i] > DateTime.MaxValue.Ticks) throw new InvalidDataException(Awaf.Core.Loc.T("索引条目创建时间无效。"));
        }
        if (ms.Position != payload.Length) throw new InvalidDataException(Awaf.Core.Loc.T("索引包含多余数据。"));
        return new FilenameIndex(root, builtAtUtc, truncated, dirsScanned,
            nameChars, Array.Empty<char>(), offsets, folders, folderIds, flags, kinds, sizes, modified, created);
    }

    static FilenameIndex ParsePayloadLegacyV1(byte[] payload, string expectedRoot)
    {
        using var ms = new MemoryStream(payload, writable: false);
        using var reader = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true);

        string root = reader.ReadString();
        if (!string.Equals(root, expectedRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Awaf.Core.Loc.T("索引与当前文件夹不匹配。"));

        long builtTicks = reader.ReadInt64();
        if (builtTicks < 0 || builtTicks > DateTime.MaxValue.Ticks)
            throw new InvalidDataException(Awaf.Core.Loc.T("索引时间无效。"));
        DateTime builtAtUtc = new(builtTicks, DateTimeKind.Utc);

        byte flags = reader.ReadByte();
        if ((flags & ~1) != 0) throw new InvalidDataException(Awaf.Core.Loc.T("索引标志无效。"));
        bool truncated = (flags & 1) != 0;

        int dirsScanned = reader.ReadInt32();
        if (dirsScanned < 0) throw new InvalidDataException(Awaf.Core.Loc.T("索引目录计数无效。"));

        int folderCount = reader.ReadInt32();
        if (folderCount < 0 || folderCount > MaxTableCount) throw new InvalidDataException(Awaf.Core.Loc.T("索引文件夹表无效。"));
        var folders = new string[folderCount];
        for (int i = 0; i < folderCount; i++) folders[i] = reader.ReadString();

        int extCount = reader.ReadInt32();
        if (extCount < 0 || extCount > MaxTableCount) throw new InvalidDataException(Awaf.Core.Loc.T("索引扩展名表无效。"));
        var exts = new string[extCount];
        for (int i = 0; i < extCount; i++) exts[i] = reader.ReadString();

        int count = reader.ReadInt32();
        if (count < 0 || count > MaxEntryCount) throw new InvalidDataException(Awaf.Core.Loc.T("索引条目计数无效。"));
        var entries = new IndexEntry[count];
        for (int i = 0; i < count; i++)
        {
            int folderId = reader.ReadInt32();
            if (folderId < 0 || folderId >= folderCount) throw new InvalidDataException(Awaf.Core.Loc.T("索引条目文件夹无效。"));
            string name = reader.ReadString();
            int extId = reader.ReadInt32();
            if (extId < -1 || extId >= extCount) throw new InvalidDataException(Awaf.Core.Loc.T("索引条目扩展名无效。"));
            byte entryFlags = reader.ReadByte();
            if ((entryFlags & ~0x1F) != 0) throw new InvalidDataException(Awaf.Core.Loc.T("索引条目标志无效。"));
            byte kindValue = reader.ReadByte();
            if (kindValue > (byte)FileKind.Ebook) throw new InvalidDataException(Awaf.Core.Loc.T("索引条目类型无效。"));
            long size = reader.ReadInt64();
            long modifiedTicks = reader.ReadInt64();
            long createdTicks = reader.ReadInt64();
            if (size < 0 || modifiedTicks < 0 || modifiedTicks > DateTime.MaxValue.Ticks ||
                createdTicks < 0 || createdTicks > DateTime.MaxValue.Ticks)
                throw new InvalidDataException(Awaf.Core.Loc.T("索引条目数值无效。"));

            entries[i] = new IndexEntry(
                name, folders[folderId], extId >= 0 ? exts[extId] : null,
                (entryFlags & 1) != 0, (entryFlags & 2) != 0, (entryFlags & 4) != 0,
                (entryFlags & 8) != 0, (entryFlags & 16) != 0,
                size, modifiedTicks, createdTicks, (FileKind)kindValue);
        }

        if (ms.Position != payload.Length) throw new InvalidDataException(Awaf.Core.Loc.T("索引包含多余数据。"));
        return new FilenameIndex(root, builtAtUtc, truncated, dirsScanned, entries);
    }

    static void ReportProgress(IProgress<IndexBuildProgress>? progress, IndexBuildProgress value)
    {
        if (progress is null) return;
        try { progress.Report(value); }
        catch { /* progress observers must never break indexing */ }
    }

    static object LockFor(string path) => s_fileLocks.GetOrAdd(Path.GetFullPath(path), static _ => new object());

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

    static ulong Fnv1a64(ReadOnlySpan<byte> data)
    {
        ulong hash = 14695981039346656037UL;
        foreach (byte b in data)
        {
            hash ^= b;
            hash *= 1099511628211UL;
        }
        return hash;
    }
}
