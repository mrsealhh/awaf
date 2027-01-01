using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace Awaf.Core;

/// <summary>A parsed <c>USN_RECORD_V2</c> entry from an NTFS USN journal or MFT enumeration.</summary>
public readonly record struct UsnRecord(
    ulong FileReferenceNumber,
    ulong ParentFileReferenceNumber,
    long Usn,
    long TimeStamp,
    uint Reason,
    uint SourceInfo,
    uint SecurityId,
    uint FileAttributes,
    ushort MajorVersion,
    ushort MinorVersion,
    string FileName);

/// <summary>USN reason flags used when applying incremental change records.</summary>
public static class UsnReason
{
    public const uint DataOverwrite = 0x00000001;
    public const uint DataExtend = 0x00000002;
    public const uint DataTruncation = 0x00000004;
    public const uint NamedDataOverwrite = 0x00000010;
    public const uint NamedDataExtend = 0x00000020;
    public const uint NamedDataTruncation = 0x00000040;
    public const uint FileCreate = 0x00000100;
    public const uint FileDelete = 0x00000200;
    public const uint EaChange = 0x00000400;
    public const uint SecurityChange = 0x00000800;
    public const uint RenameOldName = 0x00001000;
    public const uint RenameNewName = 0x00002000;
    public const uint IndexableChange = 0x00004000;
    public const uint BasicInfoChange = 0x00008000;
    public const uint HardLinkChange = 0x00010000;
    public const uint CompressionChange = 0x00020000;
    public const uint EncryptionChange = 0x00040000;
    public const uint ObjectIdChange = 0x00080000;
    public const uint ReparsePointChange = 0x00100000;
    public const uint StreamChange = 0x00200000;
    public const uint TransactedChange = 0x00400000;
    public const uint IntegrityChange = 0x00800000;
    public const uint Close = 0x80000000;

    public const uint KnownMask =
        DataOverwrite | DataExtend | DataTruncation |
        NamedDataOverwrite | NamedDataExtend | NamedDataTruncation |
        FileCreate | FileDelete | EaChange | SecurityChange |
        RenameOldName | RenameNewName | IndexableChange | BasicInfoChange |
        HardLinkChange | CompressionChange | EncryptionChange | ObjectIdChange |
        ReparsePointChange | StreamChange | TransactedChange | IntegrityChange | Close;
}

/// <summary>Journal metadata returned by <c>FSCTL_QUERY_USN_JOURNAL</c>.</summary>
public readonly record struct UsnJournalInfo(ulong JournalId, long FirstUsn, long NextUsn, long LowestValidUsn, long MaxUsn);

public enum UsnOpenStatus
{
    Ok,
    NeedsFullRebuild,
    Unavailable,
}

/// <summary>Result of a full MFT enumeration attempt.</summary>
public sealed record UsnFullResult(
    bool Available,
    string? UnavailableReason,
    FilenameIndex? Index,
    UsnState? State);

/// <summary>Result of an incremental USN catch-up attempt.</summary>
public sealed record UsnSyncResult(
    UsnOpenStatus Status,
    string? Reason,
    FilenameIndex? Index,
    UsnState? State);

/// <summary>
/// Result of an in-place USN delta read: on <see cref="UsnOpenStatus.Ok"/> <paramref name="State"/> was advanced and
/// <paramref name="Delta"/> holds the changes to layer as an overlay. On any failure the caller must discard/reload
/// the state (it may have been partially mutated) and perform a full rebuild.
/// </summary>
public sealed record UsnDeltaReadResult(
    UsnOpenStatus Status,
    string? Reason,
    FilenameIndexDelta? Delta);

/// <summary>Result of the combined "try incremental, else full MFT, else unavailable" operation.</summary>
public sealed record UsnIndexUpdate(
    UsnOpenStatus Status,
    string? Reason,
    FilenameIndex? Index,
    UsnState? State)
{
    public bool Success => Status == UsnOpenStatus.Ok && Index is not null && State is not null;
}

/// <summary>
/// USN/MFT-backed filename index for NTFS drive roots. The pure parsing/path-resolution/apply helpers are public so
/// they can be exercised with synthetic buffers without touching a real volume; all real I/O lives in
/// <see cref="TryBuildFromMft"/>, <see cref="TrySyncIncremental"/> and <see cref="TryBuildOrSync"/> and never throws
/// for expected environmental failures — callers fall back to <see cref="FilenameIndex.Build"/>.
/// </summary>
public static class NtfsUsnIndex
{
    const uint GenericRead = 0x80000000;
    const uint FileShareRead = 0x00000001;
    const uint FileShareWrite = 0x00000002;
    const uint FileShareDelete = 0x00000004;
    const uint OpenExisting = 3;
    const uint FsctlQueryUsnJournal = 0x000900F4;
    const uint FsctlReadUsnJournal = 0x000900BB;
    const uint FsctlEnumUsnData = 0x000900B3;
    const int ErrorNoMoreFiles = 18;
    const int ErrorHandleEof = 38;
    const int UsnRecordV2FixedLength = 60;
    const int EnumBufferBytes = 1024 * 1024;
    const int MaxEnumRecords = 5_000_000;
    const int MaxSyncRecords = 2_000_000;
    const int MaxSyncIterations = 200_000;
    // Full C:\ / F:\ USN FileId maps are ~240-300 MB at the default entry cap.
    internal const int SidecarMaxPayloadBytes = 512 * 1024 * 1024;
    const int SidecarVersion = 1;
    static readonly byte[] s_sidecarMagic = "AWAFUSN\u0000"u8.ToArray();
    static readonly ConcurrentDictionary<string, object> s_fileLocks = new(StringComparer.OrdinalIgnoreCase);

    // ---- Root / volume probing --------------------------------------------------------------------------

    /// <summary>
    /// True when <paramref name="root"/> is a Windows drive root (for example <c>C:\</c>) on an NTFS volume.
    /// Non-drive-root folders, non-Windows hosts and other file systems return false with a human-readable reason.
    /// The journal itself may still be unavailable (for example access denied without elevation); that is reported
    /// by the actual open/enumeration calls.
    /// </summary>
    public static bool IsCandidateRoot(string root, out string reason)
    {
        reason = "";
        if (!OperatingSystem.IsWindows())
        {
            reason = Awaf.Core.Loc.T("非 Windows 系统，USN 索引不可用。");
            return false;
        }
        string full;
        try { full = PathUtil.NormalizeOrThrow(root); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            reason = Awaf.Core.Loc.T("路径无效，USN 索引不可用。");
            return false;
        }
        if (!TryGetDriveLetter(full, out char drive))
        {
            reason = Awaf.Core.Loc.T("仅 NTFS 盘符根目录支持 USN 索引。");
            return false;
        }
        try
        {
            var info = new DriveInfo(drive.ToString());
            if (!info.IsReady)
            {
                reason = Awaf.Core.Loc.T("驱动器未就绪，USN 索引不可用。");
                return false;
            }
            if (!string.Equals(info.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
            {
                reason = Awaf.Core.Loc.T($"文件系统 {info.DriveFormat} 不支持 USN 索引。");
                return false;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            reason = Awaf.Core.Loc.T("无法读取卷信息：") + ex.Message;
            return false;
        }
        return true;
    }

    static bool TryGetDriveLetter(string full, out char drive)
    {
        drive = '\0';
        if (full.Length == 3 && char.IsAsciiLetter(full[0]) && full[1] == ':' && full[2] == '\\')
        {
            drive = full[0];
            return true;
        }
        if (full.Length == 2 && char.IsAsciiLetter(full[0]) && full[1] == ':')
        {
            drive = full[0];
            return true;
        }
        return false;
    }

    static string VolumeDevicePath(string root)
    {
        TryGetDriveLetter(root, out char drive);
        return $@"\\.\{drive}:";
    }

    // ---- USN record parsing (pure, testable) ------------------------------------------------------------

    /// <summary>Validates a single USN_RECORD_V2 at the start of <paramref name="record"/> and decodes its name.</summary>
    public static bool TryParseRecord(ReadOnlySpan<byte> record, out UsnRecord parsed)
    {
        parsed = default;
        if (record.Length < UsnRecordV2FixedLength) return false;
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(record);
        if (length < UsnRecordV2FixedLength || length > (uint)record.Length) return false;
        ushort major = BinaryPrimitives.ReadUInt16LittleEndian(record[4..]);
        ushort minor = BinaryPrimitives.ReadUInt16LittleEndian(record[6..]);
        if (major != 2) return false;
        int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(record[56..]);
        int nameOffset = BinaryPrimitives.ReadUInt16LittleEndian(record[58..]);
        if ((nameLength & 1) != 0 || nameOffset < UsnRecordV2FixedLength || nameOffset > length) return false;
        if (nameLength < 0 || nameOffset + nameLength > length) return false;
        string fileName = Encoding.Unicode.GetString(record.Slice(nameOffset, nameLength));
        parsed = new UsnRecord(
            FileReferenceNumber: BinaryPrimitives.ReadUInt64LittleEndian(record[8..]),
            ParentFileReferenceNumber: BinaryPrimitives.ReadUInt64LittleEndian(record[16..]),
            Usn: BinaryPrimitives.ReadInt64LittleEndian(record[24..]),
            TimeStamp: BinaryPrimitives.ReadInt64LittleEndian(record[32..]),
            Reason: BinaryPrimitives.ReadUInt32LittleEndian(record[40..]),
            SourceInfo: BinaryPrimitives.ReadUInt32LittleEndian(record[44..]),
            SecurityId: BinaryPrimitives.ReadUInt32LittleEndian(record[48..]),
            FileAttributes: BinaryPrimitives.ReadUInt32LittleEndian(record[52..]),
            MajorVersion: major,
            MinorVersion: minor,
            FileName: fileName);
        return true;
    }

    /// <summary>
    /// Parses the output buffer of <c>FSCTL_READ_USN_JOURNAL</c>: the first 8 bytes hold the next USN to resume from,
    /// followed by a sequence of USN_RECORD_V2 records. Returns false on malformed/unsupported records.
    /// </summary>
    public static bool TryParseReadJournalResponse(
        ReadOnlySpan<byte> buffer,
        int bytesReturned,
        out long nextUsn,
        List<UsnRecord> records,
        out string error)
    {
        nextUsn = 0;
        error = "";
        ArgumentNullException.ThrowIfNull(records);
        if (bytesReturned < 0 || bytesReturned > buffer.Length)
        {
            error = Awaf.Core.Loc.T("USN 读取缓冲区长度无效。");
            return false;
        }
        if (bytesReturned < 8)
        {
            error = Awaf.Core.Loc.T("USN 读取缓冲区缺少 nextUsn。");
            return false;
        }
        nextUsn = BinaryPrimitives.ReadInt64LittleEndian(buffer);
        int offset = 8;
        while (offset < bytesReturned)
        {
            if (bytesReturned - offset < UsnRecordV2FixedLength)
            {
                error = Awaf.Core.Loc.T("USN 记录被截断。");
                return false;
            }
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(buffer[offset..]);
            if (length < UsnRecordV2FixedLength || length > (uint)(bytesReturned - offset))
            {
                error = Awaf.Core.Loc.T("USN 记录长度无效。");
                return false;
            }
            if (!TryParseRecord(buffer.Slice(offset, (int)length), out UsnRecord record))
            {
                error = Awaf.Core.Loc.T("USN 记录版本或字段无效。");
                return false;
            }
            records.Add(record);
            offset += (int)length;
        }
        return true;
    }

    // ---- Path reconstruction from MFT records (pure, testable) ------------------------------------------

    internal sealed record PathBuildResult(
        FilenameIndex Index,
        Dictionary<ulong, IndexEntry> Entries,
        bool Truncated,
        int DirectoriesScanned);

    static bool IsRootReference(ulong fileReferenceNumber) => (fileReferenceNumber & 0x0000FFFFFFFFFFFFUL) == 5;

    static bool IsReservedMetadata(ulong fileReferenceNumber)
    {
        ulong low = fileReferenceNumber & 0x0000FFFFFFFFFFFFUL;
        return low < 24;
    }

    static long FileTimeToLocalTicks(long fileTime)
    {
        if (fileTime <= 0) return 0;
        try { return DateTime.FromFileTimeUtc(fileTime).ToLocalTime().Ticks; }
        catch (ArgumentOutOfRangeException) { return 0; }
    }

    static IndexEntry CreateIndexEntry(string name, string relativeFolder, uint attributes, long modifiedTicks, long createdTicks, bool inheritedHidden, long size = 0)
    {
        bool isDirectory = (attributes & (uint)FileAttributes.Directory) != 0;
        bool isHidden = (attributes & (uint)FileAttributes.Hidden) != 0;
        bool isSystem = (attributes & (uint)FileAttributes.System) != 0;
        bool isReparse = (attributes & (uint)FileAttributes.ReparsePoint) != 0;
        return new IndexEntry(
            name,
            relativeFolder,
            isDirectory ? null : Path.GetExtension(name).ToLowerInvariant(),
            isDirectory,
            isHidden,
            isSystem,
            isReparse,
            inheritedHidden,
            isDirectory ? 0 : size,
            modifiedTicks,
            createdTicks,
            FileClassifier.Classify(name, isDirectory));
    }

    static string CombineFolder(string relativeFolder, string name) =>
        relativeFolder.Length == 0 ? name : relativeFolder + Path.DirectorySeparatorChar + name;

    /// <summary>
    /// Reconstructs a full <see cref="FilenameIndex"/> (plus a FileId map for later incremental updates) from a list
    /// of MFT/USN records. Orphans, deleted/unresolvable parents, volume metadata records and reparse-target entries
    /// are skipped; reparse entries themselves are retained but never descended.
    /// </summary>
    internal static PathBuildResult BuildFromRecords(
        string root,
        IReadOnlyList<UsnRecord> records,
        int maxEntries,
        int maxDepth)
    {
        if (maxEntries < 1) maxEntries = FilenameIndex.DefaultMaxEntries;
        if (maxDepth < 0) maxDepth = FilenameIndex.DefaultMaxDepth;

        var byFrn = new Dictionary<ulong, UsnRecord>(records.Count);
        var byLow = new Dictionary<ulong, ulong>(records.Count);
        var ambiguousLow = new HashSet<ulong>();
        foreach (var record in records)
        {
            if (record.FileReferenceNumber == 0) continue;
            byFrn.TryAdd(record.FileReferenceNumber, record);
            ulong low = record.FileReferenceNumber & 0x0000FFFFFFFFFFFFUL;
            if (byLow.TryGetValue(low, out ulong existing))
            {
                if (existing != record.FileReferenceNumber) ambiguousLow.Add(low);
            }
            else
            {
                byLow[low] = record.FileReferenceNumber;
            }
        }

        IndexPruneRules rules = IndexPruneRules.FromEnvironment();
        var resolved = new Dictionary<ulong, IndexEntry?>(records.Count);
        var prunedContents = new HashSet<ulong>();
        var visiting = new HashSet<ulong>();

        bool TryFindParent(ulong parentFrn, out UsnRecord parentRecord)
        {
            if (byFrn.TryGetValue(parentFrn, out parentRecord)) return true;
            ulong low = parentFrn & 0x0000FFFFFFFFFFFFUL;
            if (!ambiguousLow.Contains(low) && byLow.TryGetValue(low, out ulong mapped) && byFrn.TryGetValue(mapped, out parentRecord))
                return true;
            parentRecord = default;
            return false;
        }

        bool Resolve(ulong frn, int depth, out IndexEntry entry, out bool contentsPruned)
        {
            entry = default;
            contentsPruned = false;
            if (resolved.TryGetValue(frn, out IndexEntry? cached))
            {
                if (cached.HasValue)
                {
                    entry = cached.Value;
                    contentsPruned = prunedContents.Contains(frn);
                }
                return cached.HasValue;
            }
            if (depth > maxDepth || !visiting.Add(frn)) return false;
            try
            {
                if (!byFrn.TryGetValue(frn, out UsnRecord record))
                {
                    resolved[frn] = null;
                    return false;
                }
                if (record.FileName.Length == 0 || record.FileName == "." || IsReservedMetadata(frn) || IsRootReference(frn))
                {
                    resolved[frn] = null;
                    return false;
                }
                ulong parentFrn = record.ParentFileReferenceNumber;
                string parentFolder = "";
                bool inheritedHidden = false;
                if (!IsRootReference(parentFrn) && !IsRootReference(frn))
                {
                    if (!TryFindParent(parentFrn, out UsnRecord parentRecord))
                    {
                        resolved[frn] = null;
                        return false;
                    }
                    if ((parentRecord.FileAttributes & (uint)FileAttributes.Directory) == 0)
                    {
                        resolved[frn] = null;
                        return false;
                    }
                    if (!Resolve(parentRecord.FileReferenceNumber, depth + 1, out IndexEntry parentEntry, out bool parentPruned) ||
                        parentPruned)
                    {
                        resolved[frn] = null;
                        return false;
                    }
                    parentFolder = CombineFolder(parentEntry.RelativeFolder, parentEntry.Name);
                    inheritedHidden = parentEntry.InHiddenFolder || parentEntry.IsHidden || parentEntry.IsSystem;
                    if (depth + 1 > maxDepth)
                    {
                        resolved[frn] = null;
                        return false;
                    }
                }
                long ticks = FileTimeToLocalTicks(record.TimeStamp);
                entry = CreateIndexEntry(record.FileName, parentFolder, record.FileAttributes, ticks, ticks, inheritedHidden);
                resolved[frn] = entry;
                if (entry.IsDirectory)
                {
                    string fullPath = entry.RelativeFolder.Length == 0
                        ? Path.Combine(root, entry.Name)
                        : Path.Combine(root, entry.RelativeFolder, entry.Name);
                    if (rules.ShouldSkipDirectoryContents(entry.Name, fullPath, isRoot: false, (FileAttributes)record.FileAttributes))
                    {
                        prunedContents.Add(frn);
                        contentsPruned = true;
                    }
                }
                return true;
            }
            finally
            {
                visiting.Remove(frn);
            }
        }

        var entries = new List<IndexEntry>(Math.Min(records.Count, maxEntries));
        var map = new Dictionary<ulong, IndexEntry>();
        bool truncated = false;
        int directories = 0;
        foreach (var record in records)
        {
            ulong frn = record.FileReferenceNumber;
            if (frn == 0 || IsReservedMetadata(frn) || IsRootReference(frn)) continue;
            if (entries.Count >= maxEntries)
            {
                truncated = true;
                break;
            }
            if (!Resolve(frn, 0, out IndexEntry entry, out _)) continue;
            entries.Add(entry);
            map[frn] = entry;
            if (entry.IsDirectory) directories++;
        }

        var index = FilenameIndex.FromEntries(root, entries, truncated: truncated, directoriesScanned: Math.Min(maxEntries, directories + 1));
        entries.Clear();
        return new PathBuildResult(index, map, truncated, index.DirectoriesScanned);
    }

    // ---- Incremental record application (pure, testable) -------------------------------------------------

    /// <summary>
    /// Applies parsed USN change records to a FileId→entry map and accumulates a <see cref="FilenameIndexDelta"/>.
    /// Directory renames move all descendants; deletes drop the whole subtree; unknown reason bits, unsupported record
    /// versions or unresolvable parents set <see cref="NeedsFullRebuild"/> so the caller can fall back safely.
    /// </summary>
    public sealed class UsnDeltaApplier
    {
        static readonly HashSet<string> s_projectExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".csproj", ".sln", ".slnx", ".fsproj", ".vbproj", ".vcxproj", ".proj",
        };

        readonly Dictionary<ulong, IndexEntry> _entries;
        readonly char _sep = Path.DirectorySeparatorChar;
        readonly IndexPruneRules _rules = IndexPruneRules.FromEnvironment();
        readonly string? _root;
        readonly Dictionary<string, bool> _prunedFolders = new(StringComparer.OrdinalIgnoreCase);

        public UsnDeltaApplier(Dictionary<ulong, IndexEntry> entries) : this(entries, null)
        {
        }

        public UsnDeltaApplier(Dictionary<ulong, IndexEntry> entries, string? root)
        {
            _entries = entries ?? throw new ArgumentNullException(nameof(entries));
            _root = string.IsNullOrEmpty(root) ? null : root;
        }

        public FilenameIndexDelta Delta { get; } = new();

        public bool NeedsFullRebuild { get; private set; }

        public string? RebuildReason { get; private set; }

        public Dictionary<ulong, IndexEntry> EntriesView => _entries;

        bool Fail(string reason)
        {
            NeedsFullRebuild = true;
            RebuildReason = reason;
            return false;
        }

        bool IsPathSegmentPruned(string relative, string leaf)
        {
            string? full = _root is null ? null : Path.Combine(_root, relative);
            return _rules.ShouldSkipDirectoryContents(leaf, full, isRoot: false);
        }

        bool IsFolderUnderPruned(string relativeFolder)
        {
            if (relativeFolder.Length == 0) return false;
            if (_prunedFolders.TryGetValue(relativeFolder, out bool cached)) return cached;
            int slash = relativeFolder.LastIndexOf(_sep);
            string parent = slash < 0 ? "" : relativeFolder[..slash];
            string leaf = slash < 0 ? relativeFolder : relativeFolder[(slash + 1)..];
            bool result = IsFolderUnderPruned(parent) || IsPathSegmentPruned(relativeFolder, leaf);
            _prunedFolders[relativeFolder] = result;
            return result;
        }

        string? FullPathOf(string relativeFolder, string name) =>
            _root is null
                ? null
                : relativeFolder.Length == 0 ? Path.Combine(_root, name) : Path.Combine(_root, relativeFolder, name);

        bool IsSelfPruned(string name, bool isDirectory, FileAttributes attributes, string relativeFolder)
        {
            if (!isDirectory) return false;
            return _rules.ShouldSkipDirectoryContents(name, FullPathOf(relativeFolder, name), isRoot: false, attributes);
        }

        bool IsEntrySelfPruned(in IndexEntry entry)
        {
            if (!entry.IsDirectory) return false;
            FileAttributes attributes = FileAttributes.Directory;
            if (entry.IsHidden) attributes |= FileAttributes.Hidden;
            if (entry.IsSystem) attributes |= FileAttributes.System;
            return _rules.ShouldSkipDirectoryContents(entry.Name, FullPathOf(entry.RelativeFolder, entry.Name), isRoot: false, attributes);
        }

        static bool IsProjectFileName(string name) =>
            name.Length > 0 && s_projectExtensions.Contains(Path.GetExtension(name));

        bool FolderHasTrackedBinOrObj(string relativeFolder)
        {
            foreach (var pair in _entries)
            {
                IndexEntry entry = pair.Value;
                if (!entry.IsDirectory) continue;
                if (!string.Equals(entry.RelativeFolder, relativeFolder, StringComparison.OrdinalIgnoreCase)) continue;
                if (entry.Name.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                    entry.Name.Equals("obj", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public bool Apply(UsnRecord record)
        {
            if (NeedsFullRebuild) return false;
            if (record.MajorVersion != 2) return Fail(Awaf.Core.Loc.T("不支持 USN 记录版本。"));
            uint reason = record.Reason;
            if ((reason & ~UsnReason.KnownMask) != 0) return Fail(Awaf.Core.Loc.T("USN 记录包含未知原因标志。"));
            ulong frn = record.FileReferenceNumber;
            if (frn == 0 || IsReservedMetadata(frn) || IsRootReference(frn)) return true;
            if (string.IsNullOrEmpty(record.FileName) || record.FileName == ".") return true;

            bool isDelete = (reason & UsnReason.FileDelete) != 0;
            bool isRenameOld = (reason & UsnReason.RenameOldName) != 0;
            bool isRenameNew = (reason & UsnReason.RenameNewName) != 0;
            if (isDelete && !isRenameNew)
            {
                if (_entries.TryGetValue(frn, out IndexEntry doomed) && !doomed.IsDirectory &&
                    IsProjectFileName(doomed.Name) && FolderHasTrackedBinOrObj(doomed.RelativeFolder))
                    return Fail("项目文件变更影响 bin/obj 剪枝规则，需要重建索引。");
                RemoveEntry(frn);
                return true;
            }
            if (isRenameOld && !isRenameNew)
            {
                HandleRenameOld(frn);
                return true;
            }
            return Upsert(frn, record);
        }

        void HandleRenameOld(ulong frn)
        {
            // USN journals report renames as an old-name record immediately followed by a new-name record carrying
            // the same FileReferenceNumber. The entry stays tracked under its old key until the new-name record
            // arrives (possibly in the next incremental batch), which then removes the old key and moves descendants.
            _ = frn;
        }

        void RemoveEntry(ulong frn)
        {
            if (!_entries.Remove(frn, out IndexEntry existing)) return;
            Delta.Remove(existing.RelativeFolder, existing.Name);
            if (!existing.IsDirectory) return;
            string full = CombineFolder(existing.RelativeFolder, existing.Name);
            string prefix = full + _sep;
            List<ulong>? descendants = null;
            foreach (var pair in _entries)
            {
                string folder = pair.Value.RelativeFolder;
                if (string.Equals(folder, full, StringComparison.OrdinalIgnoreCase) ||
                    folder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    (descendants ??= []).Add(pair.Key);
                }
            }
            if (descendants is null) return;
            foreach (ulong id in descendants)
            {
                if (_entries.Remove(id, out IndexEntry child)) Delta.Remove(child.RelativeFolder, child.Name);
            }
        }

        bool ResolveParent(ulong parentFrn, out string folder, out bool inheritedHidden)
        {
            folder = "";
            inheritedHidden = false;
            if (IsRootReference(parentFrn)) return true;
            if (_entries.TryGetValue(parentFrn, out IndexEntry parent))
            {
                if (!parent.IsDirectory) return false;
                folder = CombineFolder(parent.RelativeFolder, parent.Name);
                inheritedHidden = parent.InHiddenFolder || parent.IsHidden || parent.IsSystem;
                return true;
            }
            // Parent references normally carry the current sequence number; fall back to the MFT index if a stale
            // sequence number slipped through during heavy churn.
            ulong low = parentFrn & 0x0000FFFFFFFFFFFFUL;
            foreach (var pair in _entries)
            {
                if ((pair.Key & 0x0000FFFFFFFFFFFFUL) == low && pair.Value.IsDirectory)
                {
                    folder = CombineFolder(pair.Value.RelativeFolder, pair.Value.Name);
                    inheritedHidden = pair.Value.InHiddenFolder || pair.Value.IsHidden || pair.Value.IsSystem;
                    return true;
                }
            }
            return false;
        }

        bool Upsert(ulong frn, UsnRecord record)
        {
            IndexEntry? old = null;
            if (_entries.TryGetValue(frn, out IndexEntry tracked)) old = tracked;

            if (!ResolveParent(record.ParentFileReferenceNumber, out string folder, out bool inheritedHidden))
                return Fail(Awaf.Core.Loc.T("USN 记录引用了无法解析的父目录。"));

            if (IsFolderUnderPruned(folder))
            {
                if (!old.HasValue) return true; // New content inside a pruned directory stays unindexed.
                IndexEntry previous = old.Value;
                if (previous.IsDirectory) return Fail("目录已移动到剪枝范围，需要重建索引。");
                _entries.Remove(frn);
                Delta.Remove(previous.RelativeFolder, previous.Name);
                return true;
            }

            long ticks = FileTimeToLocalTicks(record.TimeStamp);
            long created = old?.CreatedTicks ?? ticks;
            long size = old?.Size ?? 0;
            IndexEntry newEntry = CreateIndexEntry(record.FileName, folder, record.FileAttributes, ticks, created, inheritedHidden, size);
            bool newSelfPruned = IsSelfPruned(newEntry.Name, newEntry.IsDirectory, (FileAttributes)record.FileAttributes, folder);

            if (old.HasValue)
            {
                IndexEntry previous = old.Value;
                if (previous.IsDirectory)
                {
                    bool oldSelfPruned = IsEntrySelfPruned(previous);
                    if (oldSelfPruned != newSelfPruned)
                        return Fail("目录剪枝状态发生变化，需要重建索引。");
                }
                if ((!previous.IsDirectory && IsProjectFileName(previous.Name) &&
                        FolderHasTrackedBinOrObj(previous.RelativeFolder)) ||
                    (!newEntry.IsDirectory && IsProjectFileName(newEntry.Name) &&
                        FolderHasTrackedBinOrObj(newEntry.RelativeFolder)))
                    return Fail("项目文件变更影响 bin/obj 剪枝规则，需要重建索引。");
            }
            else if (!newEntry.IsDirectory && IsProjectFileName(newEntry.Name) &&
                     FolderHasTrackedBinOrObj(newEntry.RelativeFolder))
            {
                return Fail("项目文件变更影响 bin/obj 剪枝规则，需要重建索引。");
            }

            if (old.HasValue)
            {
                IndexEntry previous = old.Value;
                bool sameKey = string.Equals(previous.RelativeFolder, newEntry.RelativeFolder, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(previous.Name, newEntry.Name, StringComparison.OrdinalIgnoreCase);
                if (!sameKey) Delta.Remove(previous.RelativeFolder, previous.Name);
                if (previous.IsDirectory)
                    MoveDirectoryDescendants(frn, previous, newEntry);
                _entries.Remove(frn);
            }
            Delta.AddOrUpdate(newEntry);
            _entries[frn] = newEntry;
            return true;
        }

        void MoveDirectoryDescendants(ulong dirFrn, IndexEntry oldDir, IndexEntry newDir)
        {
            string oldFull = CombineFolder(oldDir.RelativeFolder, oldDir.Name);
            string newFull = CombineFolder(newDir.RelativeFolder, newDir.Name);
            if (string.Equals(oldFull, newFull, StringComparison.OrdinalIgnoreCase)) return;
            string oldPrefix = oldFull + _sep;
            var moved = new List<(ulong Id, IndexEntry Entry, string NewFolder)>();
            foreach (var pair in _entries)
            {
                if (pair.Key == dirFrn) continue;
                string folder = pair.Value.RelativeFolder;
                if (!string.Equals(folder, oldFull, StringComparison.OrdinalIgnoreCase) &&
                    !folder.StartsWith(oldPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                string suffix = folder.Length == oldFull.Length ? "" : folder[oldFull.Length..];
                moved.Add((pair.Key, pair.Value, suffix.Length == 0 ? newFull : newFull + suffix));
            }
            if (moved.Count == 0) return;

            bool inheritedChanged = oldDir.InHiddenFolder != newDir.InHiddenFolder;
            if (inheritedChanged)
            {
                bool dirHidden = newDir.InHiddenFolder || newDir.IsHidden || newDir.IsSystem;
                moved.Sort((a, b) => a.NewFolder.Length.CompareTo(b.NewFolder.Length));
                // Map newFull path -> updated entry for parent-chain hidden recomputation.
                var byNewPath = new Dictionary<string, IndexEntry>(StringComparer.OrdinalIgnoreCase)
                {
                    [newFull] = newDir,
                };
                for (int i = 0; i < moved.Count; i++)
                {
                    var item = moved[i];
                    IndexEntry entry = item.Entry;
                    bool parentHidden;
                    if (string.Equals(item.NewFolder, newFull, StringComparison.OrdinalIgnoreCase))
                    {
                        parentHidden = dirHidden;
                    }
                    else if (byNewPath.TryGetValue(item.NewFolder, out IndexEntry parentEntry))
                    {
                        parentHidden = parentEntry.InHiddenFolder || parentEntry.IsHidden || parentEntry.IsSystem;
                    }
                    else
                    {
                        parentHidden = entry.InHiddenFolder;
                    }
                    if (entry.InHiddenFolder != parentHidden)
                        entry = entry with { InHiddenFolder = parentHidden };
                    byNewPath[CombineFolder(item.NewFolder, entry.Name)] = entry;
                    moved[i] = (item.Id, entry, item.NewFolder);
                }
            }

            foreach (var item in moved)
            {
                IndexEntry entry = item.Entry;
                Delta.Remove(entry.RelativeFolder, entry.Name);
                IndexEntry updated = entry with { RelativeFolder = item.NewFolder };
                Delta.AddOrUpdate(updated);
                _entries[item.Id] = updated;
            }
        }
    }

    // ---- Journal checkpoint validation (pure, testable) --------------------------------------------------

    internal static bool EvaluateCheckpoint(long nextUsn, ulong journalId, UsnJournalInfo journal, out string? rebuildReason)
    {
        rebuildReason = null;
        if (journalId != journal.JournalId)
        {
            rebuildReason = Awaf.Core.Loc.T("USN 日志 ID 已变化，需要重建索引。");
            return false;
        }
        if (nextUsn < journal.FirstUsn)
        {
            rebuildReason = Awaf.Core.Loc.T("USN 日志已回绕或记录已溢出，需要重建索引。");
            return false;
        }
        if (nextUsn > journal.NextUsn)
        {
            rebuildReason = Awaf.Core.Loc.T("USN 检查点超前于当前日志，需要重建索引。");
            return false;
        }
        return true;
    }

    // ---- Real volume access ------------------------------------------------------------------------------

    /// <summary>Enumerates the whole MFT of a drive root and builds an index plus a USN checkpoint/FileId map.</summary>
    public static UsnFullResult TryBuildFromMft(
        string root,
        int maxEntries = FilenameIndex.DefaultMaxEntries,
        int maxDirectories = FilenameIndex.DefaultMaxDirectories,
        int maxDepth = FilenameIndex.DefaultMaxDepth,
        IProgress<IndexBuildProgress>? progress = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsCandidateRoot(root, out string reason)) return new UsnFullResult(false, reason, null, null);
        string fullRoot = PathUtil.NormalizeOrThrow(root);
        IntPtr handle = IntPtr.Zero;
        try
        {
            if (!TryOpenVolume(fullRoot, out handle, out reason)) return new UsnFullResult(false, reason, null, null);
            if (!TryQueryJournal(handle, out UsnJournalInfo journal, out reason)) return new UsnFullResult(false, reason, null, null);

            // Remember the journal cursor before enumeration: any change that happens while the MFT is being
            // enumerated is replayed by the next incremental catch-up, so the snapshot is never "ahead" of changes.
            long checkpointUsn = journal.NextUsn;
            var records = new List<UsnRecord>();
            byte[] input = new byte[24];
            BinaryPrimitives.WriteInt64LittleEndian(input.AsSpan(0, 8), 0);
            BinaryPrimitives.WriteInt64LittleEndian(input.AsSpan(8, 16), 0);
            BinaryPrimitives.WriteInt64LittleEndian(input.AsSpan(16, 8), long.MaxValue);
            byte[] buffer = ArrayPool<byte>.Shared.Rent(EnumBufferBytes);
            try
            {
                long startFrn = 0;
                long recordCap = Math.Min((long)maxEntries * 4L + 4096, 5_000_000);
                while (records.Count < recordCap && records.Count < MaxEnumRecords)
                {
                    ct.ThrowIfCancellationRequested();
                    BinaryPrimitives.WriteInt64LittleEndian(input.AsSpan(0, 8), startFrn);
                    bool ok = DeviceIoControl(handle, FsctlEnumUsnData, input, input.Length, buffer, buffer.Length, out int bytes, IntPtr.Zero);
                    if (!ok)
                    {
                        int error = Marshal.GetLastWin32Error();
                        if (error is ErrorHandleEof or ErrorNoMoreFiles) break;
                        reason = Awaf.Core.Loc.T($"枚举 MFT 失败（Win32 错误 {error}）。");
                        return new UsnFullResult(false, reason, null, null);
                    }
                    if (bytes < 8) break;
                    long nextStart = BinaryPrimitives.ReadInt64LittleEndian(buffer);
                    int offset = 8;
                    bool parseOk = true;
                    while (offset < bytes)
                    {
                        if (bytes - offset < UsnRecordV2FixedLength) { parseOk = false; break; }
                        uint length = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(offset));
                        if (length < UsnRecordV2FixedLength || length > (uint)(bytes - offset)) { parseOk = false; break; }
                        if (!TryParseRecord(buffer.AsSpan(offset, (int)length), out UsnRecord record)) { parseOk = false; break; }
                        records.Add(record);
                        offset += (int)length;
                        if (records.Count >= recordCap) break;
                    }
                    if (!parseOk)
                    {
                        reason = Awaf.Core.Loc.T("MFT 枚举返回了无效的 USN 记录。");
                        return new UsnFullResult(false, reason, null, null);
                    }
                    if (records.Count >= recordCap) break;
                    if (nextStart == startFrn || nextStart == 0) break;
                    startFrn = nextStart;
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            if (records.Count >= MaxEnumRecords) records.Clear();
            PathBuildResult built = BuildFromRecords(fullRoot, records, maxEntries, maxDepth);
            // Drop the potentially multi-million-element MFT record list before copying/saving so its LOH array
            // and strings can be reclaimed during this build instead of staying live through Save.
            records.Clear();
            records = null!;
            var state = new UsnState(fullRoot)
            {
                JournalId = journal.JournalId,
                NextUsn = checkpointUsn,
                SyncedAtUtcTicks = DateTime.UtcNow.Ticks,
            };
            foreach (var pair in built.Entries) state.Entries[pair.Key] = pair.Value;
            try
            {
                progress?.Report(new IndexBuildProgress(built.DirectoriesScanned, built.Index.EntryCount, fullRoot));
            }
            catch { /* progress observers must never break indexing */ }
            return new UsnFullResult(true, null, built.Index, state);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new UsnFullResult(false, Awaf.Core.Loc.T("USN 索引失败：") + ex.Message, null, null);
        }
        finally
        {
            if (handle != IntPtr.Zero && handle != new IntPtr(-1)) CloseHandle(handle);
        }
    }

    /// <summary>
    /// Replays USN records after <paramref name="state"/>'s checkpoint and applies them to <paramref name="snapshot"/>.
    /// Returns <see cref="UsnOpenStatus.NeedsFullRebuild"/> when the journal id changed, wrapped, is corrupt or holds
    /// unsupported records; returns <see cref="UsnOpenStatus.Unavailable"/> when the volume/journal cannot be opened.
    /// </summary>
    public static UsnSyncResult TrySyncIncremental(
        string root,
        FilenameIndex snapshot,
        UsnState state,
        int maxEntries = FilenameIndex.DefaultMaxEntries,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(state);
        ct.ThrowIfCancellationRequested();
        if (!IsCandidateRoot(root, out string reason))
            return new UsnSyncResult(UsnOpenStatus.Unavailable, reason, null, null);
        string fullRoot = PathUtil.NormalizeOrThrow(root);
        IntPtr handle = IntPtr.Zero;
        try
        {
            if (!TryOpenVolume(fullRoot, out handle, out reason))
                return new UsnSyncResult(UsnOpenStatus.Unavailable, reason, null, null);
            if (!TryQueryJournal(handle, out UsnJournalInfo journal, out reason))
                return new UsnSyncResult(UsnOpenStatus.NeedsFullRebuild, reason, null, null);
            if (!EvaluateCheckpoint(state.NextUsn, state.JournalId, journal, out string? rebuildReason))
                return new UsnSyncResult(UsnOpenStatus.NeedsFullRebuild, rebuildReason, null, null);
            if (journal.NextUsn <= state.NextUsn)
            {
                // No new USN records: O(1) freshness bump instead of copying/reindexing two million entries.
                long nowTicks = DateTime.UtcNow.Ticks;
                return new UsnSyncResult(
                    UsnOpenStatus.Ok,
                    null,
                    snapshot.Touch(DateTime.UtcNow),
                    state.WithCheckpoint(state.NextUsn, nowTicks));
            }

            var nextState = new UsnState(state);
            var applier = new UsnDeltaApplier(nextState.Entries, fullRoot);
            byte[] input = new byte[40];
            BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(8, 4), 0xFFFFFFFF);
            BinaryPrimitives.WriteUInt64LittleEndian(input.AsSpan(32, 8), state.JournalId);
            byte[] buffer = ArrayPool<byte>.Shared.Rent(EnumBufferBytes);
            long cursor = state.NextUsn;
            int parsedRecords = 0;
            try
            {
                for (int iteration = 0; iteration < MaxSyncIterations; iteration++)
                {
                    ct.ThrowIfCancellationRequested();
                    BinaryPrimitives.WriteInt64LittleEndian(input.AsSpan(0, 8), cursor);
                    BinaryPrimitives.WriteUInt64LittleEndian(input.AsSpan(32, 8), state.JournalId);
                    bool ok = DeviceIoControl(handle, FsctlReadUsnJournal, input, input.Length, buffer, buffer.Length, out int bytes, IntPtr.Zero);
                    if (!ok)
                    {
                        int error = Marshal.GetLastWin32Error();
                        if (error is ErrorHandleEof or ErrorNoMoreFiles) break;
                        return new UsnSyncResult(UsnOpenStatus.NeedsFullRebuild, Awaf.Core.Loc.T($"读取 USN 日志失败（Win32 错误 {error}），需要重建索引。"), null, null);
                    }
                    if (bytes <= 8) break;
                    var batch = new List<UsnRecord>();
                    if (!TryParseReadJournalResponse(buffer.AsSpan(0, bytes), bytes, out long nextUsn, batch, out string parseError))
                        return new UsnSyncResult(UsnOpenStatus.NeedsFullRebuild, parseError, null, null);
                    foreach (var record in batch)
                    {
                        parsedRecords++;
                        if (parsedRecords > MaxSyncRecords)
                            return new UsnSyncResult(UsnOpenStatus.NeedsFullRebuild, Awaf.Core.Loc.T("USN 变更记录过多，需要重建索引。"), null, null);
                        if (!applier.Apply(record))
                        {
                            if (applier.NeedsFullRebuild)
                                return new UsnSyncResult(UsnOpenStatus.NeedsFullRebuild, applier.RebuildReason, null, null);
                            return new UsnSyncResult(UsnOpenStatus.NeedsFullRebuild, Awaf.Core.Loc.T("应用 USN 记录失败，需要重建索引。"), null, null);
                        }
                    }
                    if (nextUsn <= cursor)
                    {
                        cursor = nextUsn;
                        break;
                    }
                    cursor = nextUsn;
                    if (batch.Count == 0) break;
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            ct.ThrowIfCancellationRequested();
            FilenameIndex updated = snapshot.ApplyDelta(
                applier.Delta,
                builtAtUtc: DateTime.UtcNow,
                maxEntries: maxEntries);
            if (nextState.Entries.Count > updated.EntryCount)
            {
                // Respect entry caps: drop tracking entries that were truncated out of the snapshot so the FileId
                // map stays bounded and consistent with the index.
                var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in updated.Entries)
                    present.Add(entry.RelativeFolder + "\u0000" + entry.Name);
                List<ulong>? stale = null;
                foreach (var pair in nextState.Entries)
                {
                    if (!present.Contains(pair.Value.RelativeFolder + "\u0000" + pair.Value.Name))
                        (stale ??= []).Add(pair.Key);
                }
                if (stale is not null)
                {
                    foreach (ulong id in stale) nextState.Entries.Remove(id);
                }
            }
            nextState.NextUsn = cursor;
            nextState.SyncedAtUtcTicks = DateTime.UtcNow.Ticks;
            return new UsnSyncResult(UsnOpenStatus.Ok, null, updated, nextState);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new UsnSyncResult(UsnOpenStatus.NeedsFullRebuild, Awaf.Core.Loc.T("USN 增量同步失败：") + ex.Message, null, null);
        }
        finally
        {
            if (handle != IntPtr.Zero && handle != new IntPtr(-1)) CloseHandle(handle);
        }
    }

    /// <summary>
    /// O(delta) incremental catch-up used by the resident real-time monitor: replays USN records after the state
    /// checkpoint directly into the existing FileId map (no 2M-entry dictionary copy, no full snapshot rebuild) and
    /// returns the accumulated <see cref="FilenameIndexDelta"/> to apply as an overlay. The caller serializes this
    /// with any background persistence of the state.
    /// </summary>
    public static UsnDeltaReadResult TryReadIncrementalDeltaInPlace(
        string root,
        UsnState state,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ct.ThrowIfCancellationRequested();
        if (!IsCandidateRoot(root, out string reason))
            return new UsnDeltaReadResult(UsnOpenStatus.Unavailable, reason, null);
        string fullRoot = PathUtil.NormalizeOrThrow(root);
        IntPtr handle = IntPtr.Zero;
        try
        {
            if (!TryOpenVolume(fullRoot, out handle, out reason))
                return new UsnDeltaReadResult(UsnOpenStatus.Unavailable, reason, null);
            if (!TryQueryJournal(handle, out UsnJournalInfo journal, out reason))
                return new UsnDeltaReadResult(UsnOpenStatus.NeedsFullRebuild, reason, null);
            if (!EvaluateCheckpoint(state.NextUsn, state.JournalId, journal, out string? rebuildReason))
                return new UsnDeltaReadResult(UsnOpenStatus.NeedsFullRebuild, rebuildReason, null);
            if (journal.NextUsn <= state.NextUsn)
            {
                state.SyncedAtUtcTicks = DateTime.UtcNow.Ticks;
                return new UsnDeltaReadResult(UsnOpenStatus.Ok, null, new FilenameIndexDelta());
            }

            var applier = new UsnDeltaApplier(state.Entries, fullRoot);
            byte[] input = new byte[40];
            BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(8, 4), 0xFFFFFFFF);
            BinaryPrimitives.WriteUInt64LittleEndian(input.AsSpan(32, 8), state.JournalId);
            byte[] buffer = ArrayPool<byte>.Shared.Rent(EnumBufferBytes);
            long cursor = state.NextUsn;
            int parsedRecords = 0;
            try
            {
                for (int iteration = 0; iteration < MaxSyncIterations; iteration++)
                {
                    ct.ThrowIfCancellationRequested();
                    BinaryPrimitives.WriteInt64LittleEndian(input.AsSpan(0, 8), cursor);
                    BinaryPrimitives.WriteUInt64LittleEndian(input.AsSpan(32, 8), state.JournalId);
                    bool ok = DeviceIoControl(handle, FsctlReadUsnJournal, input, input.Length, buffer, buffer.Length, out int bytes, IntPtr.Zero);
                    if (!ok)
                    {
                        int error = Marshal.GetLastWin32Error();
                        if (error is ErrorHandleEof or ErrorNoMoreFiles) break;
                        return new UsnDeltaReadResult(UsnOpenStatus.NeedsFullRebuild, Awaf.Core.Loc.T($"读取 USN 日志失败（Win32 错误 {error}），需要重建索引。"), null);
                    }
                    if (bytes <= 8) break;
                    var batch = new List<UsnRecord>();
                    if (!TryParseReadJournalResponse(buffer.AsSpan(0, bytes), bytes, out long nextUsn, batch, out string parseError))
                        return new UsnDeltaReadResult(UsnOpenStatus.NeedsFullRebuild, parseError, null);
                    foreach (var record in batch)
                    {
                        parsedRecords++;
                        if (parsedRecords > MaxSyncRecords)
                            return new UsnDeltaReadResult(UsnOpenStatus.NeedsFullRebuild, Awaf.Core.Loc.T("USN 变更记录过多，需要重建索引。"), null);
                        if (!applier.Apply(record))
                        {
                            return new UsnDeltaReadResult(
                                UsnOpenStatus.NeedsFullRebuild,
                                applier.NeedsFullRebuild ? applier.RebuildReason : Awaf.Core.Loc.T("应用 USN 记录失败，需要重建索引。"),
                                null);
                        }
                    }
                    if (nextUsn <= cursor)
                    {
                        cursor = nextUsn;
                        break;
                    }
                    cursor = nextUsn;
                    if (batch.Count == 0) break;
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            state.NextUsn = cursor;
            state.SyncedAtUtcTicks = DateTime.UtcNow.Ticks;
            return new UsnDeltaReadResult(UsnOpenStatus.Ok, null, applier.Delta);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new UsnDeltaReadResult(UsnOpenStatus.NeedsFullRebuild, Awaf.Core.Loc.T("USN 增量读取失败：") + ex.Message, null);
        }
        finally
        {
            if (handle != IntPtr.Zero && handle != new IntPtr(-1)) CloseHandle(handle);
        }
    }

    /// <summary>
    /// Tries incremental catch-up (when a snapshot+state are supplied and allowed), then a full MFT build. Returns
    /// <see cref="UsnOpenStatus.Unavailable"/> for non-candidates, non-NTFS volumes, missing journals or access errors.
    /// </summary>
    public static UsnIndexUpdate TryBuildOrSync(
        string root,
        FilenameIndex? snapshot,
        UsnState? state,
        int maxEntries = FilenameIndex.DefaultMaxEntries,
        int maxDirectories = FilenameIndex.DefaultMaxDirectories,
        int maxDepth = FilenameIndex.DefaultMaxDepth,
        IProgress<IndexBuildProgress>? progress = null,
        bool allowIncremental = true,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsCandidateRoot(root, out string reason))
            return new UsnIndexUpdate(UsnOpenStatus.Unavailable, reason, null, null);
        if (allowIncremental && snapshot is not null && state is not null)
        {
            UsnSyncResult sync = TrySyncIncremental(root, snapshot, state, maxEntries, ct);
            if (sync.Status == UsnOpenStatus.Ok)
                return new UsnIndexUpdate(UsnOpenStatus.Ok, null, sync.Index, sync.State);
            if (sync.Status == UsnOpenStatus.Unavailable)
                return new UsnIndexUpdate(UsnOpenStatus.Unavailable, sync.Reason, null, null);
            // NeedsFullRebuild falls through to the full MFT enumeration below.
        }
        UsnFullResult full = TryBuildFromMft(root, maxEntries, maxDirectories, maxDepth, progress, ct);
        if (full.Available)
            return new UsnIndexUpdate(UsnOpenStatus.Ok, null, full.Index, full.State);
        return new UsnIndexUpdate(UsnOpenStatus.NeedsFullRebuild, full.UnavailableReason, null, null);
    }

    static bool TryOpenVolume(string root, out IntPtr handle, out string reason)
    {
        handle = IntPtr.Zero;
        reason = "";
        string device = VolumeDevicePath(root);
        IntPtr result = CreateFileW(device, GenericRead, FileShareRead | FileShareWrite | FileShareDelete,
            IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (result == IntPtr.Zero || result == new IntPtr(-1))
        {
            int error = Marshal.GetLastWin32Error();
            reason = error == 5
                ? Awaf.Core.Loc.T("无法打开卷句柄：访问被拒绝（USN 索引通常需要管理员权限）。")
                : Awaf.Core.Loc.T($"无法打开卷句柄（Win32 错误 {error}）。");
            return false;
        }
        handle = result;
        return true;
    }

    static bool TryQueryJournal(IntPtr handle, out UsnJournalInfo info, out string reason)
    {
        info = default;
        reason = "";
        byte[] output = new byte[64];
        bool ok = DeviceIoControl(handle, FsctlQueryUsnJournal, null, 0, output, output.Length, out int bytes, IntPtr.Zero);
        if (!ok)
        {
            int error = Marshal.GetLastWin32Error();
            reason = error switch
            {
                5 => Awaf.Core.Loc.T("无法查询 USN 日志：访问被拒绝。"),
                1179 => Awaf.Core.Loc.T("卷未启用 USN 日志。"),
                1 => Awaf.Core.Loc.T("卷不支持 USN 日志。"),
                _ => Awaf.Core.Loc.T($"无法查询 USN 日志（Win32 错误 {error}）。"),
            };
            return false;
        }
        if (bytes < 56)
        {
            reason = Awaf.Core.Loc.T("USN 日志信息不完整。");
            return false;
        }
        info = new UsnJournalInfo(
            JournalId: BinaryPrimitives.ReadUInt64LittleEndian(output.AsSpan(0, 8)),
            FirstUsn: BinaryPrimitives.ReadInt64LittleEndian(output.AsSpan(8, 8)),
            NextUsn: BinaryPrimitives.ReadInt64LittleEndian(output.AsSpan(16, 8)),
            LowestValidUsn: BinaryPrimitives.ReadInt64LittleEndian(output.AsSpan(24, 8)),
            MaxUsn: BinaryPrimitives.ReadInt64LittleEndian(output.AsSpan(32, 8)));
        return true;
    }

    // ---- Persistent checkpoint / FileId map sidecar ------------------------------------------------------

    static object LockFor(string path) => s_fileLocks.GetOrAdd(Path.GetFullPath(path), static _ => new object());

    static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup.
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

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(
        IntPtr hDevice,
        uint dwIoControlCode,
        byte[]? lpInBuffer,
        int nInBufferSize,
        byte[] lpOutBuffer,
        int nOutBufferSize,
        out int lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr hObject);
}

/// <summary>
/// Persisted USN checkpoint (journal id, next USN, last sync time) and FileId → entry map. Stored as a binary
/// sidecar next to the filename index snapshot so a restarted worker can incrementally catch up or fall back to a
/// full MFT/BFS rebuild. Writes are atomic (temp file + replace) and checksummed.
/// </summary>
public sealed class UsnState
{
    const int HeaderOverhead = 16 + 8;
    const int MaxEntries = 5_000_000;
    const int MaxTableCount = 1_000_000;
    const int SidecarVersionLegacy = 1;
    // Version 2 stores interned folder/extension tables and a streaming GZip payload. Full-drive maps
    // measured ~230-250 MiB raw in v1 (~155 bytes/entry locally); v2 tables shrink the uncompressed payload
    // by ~30% and streaming GZip (Fastest) shrinks the persisted sidecar ~5x while keeping save time close
    // to v1 and avoiding duplicate folder strings on load (saving ~190 MiB managed for a 1.44M-entry map).
    // Legacy v1 sidecars remain readable; unknown/corrupt versions fall back to a full rebuild.
    const int SidecarVersion = 2;
    static readonly byte[] s_magic = "AWAFUSN\u0000"u8.ToArray();

    public UsnState(string root)
    {
        Root = root ?? throw new ArgumentNullException(nameof(root));
    }

    public UsnState(UsnState other)
    {
        ArgumentNullException.ThrowIfNull(other);
        Root = other.Root;
        JournalId = other.JournalId;
        NextUsn = other.NextUsn;
        SyncedAtUtcTicks = other.SyncedAtUtcTicks;
        Entries = new Dictionary<ulong, IndexEntry>(other.Entries);
    }

    UsnState(string root, ulong journalId, long nextUsn, long syncedAtUtcTicks, Dictionary<ulong, IndexEntry> sharedEntries)
    {
        Root = root;
        JournalId = journalId;
        NextUsn = nextUsn;
        SyncedAtUtcTicks = syncedAtUtcTicks;
        Entries = sharedEntries;
    }

    /// <summary>
    /// O(1) checkpoint advance sharing the immutable-in-practice FileId map. Callers never mutate a shared map:
    /// incremental updates always copy it into a fresh <see cref="UsnState"/> before applying deltas.
    /// </summary>
    public UsnState WithCheckpoint(long nextUsn, long syncedAtUtcTicks) =>
        new(Root, JournalId, nextUsn, syncedAtUtcTicks, Entries);

    public string Root { get; }
    public ulong JournalId { get; set; }
    public long NextUsn { get; set; }
    public long SyncedAtUtcTicks { get; set; }
    public Dictionary<ulong, IndexEntry> Entries { get; } = new();

    /// <summary>Sidecar path next to the snapshot: <c>&lt;index file&gt;.usn</c>.</summary>
    public static string SidecarPathForRoot(string root, string? directory = null) =>
        FilenameIndex.FilePathForRoot(root, directory) + ".usn";

    public static void DeleteSidecar(string root, string? directory = null)
    {
        try
        {
            string path = SidecarPathForRoot(root, directory);
            lock (LockFor(path))
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
        catch
        {
            // Best-effort; a missing/stale sidecar only forces a full rebuild later.
        }
    }

    static object LockFor(string path) => s_fileLocks.GetOrAdd(Path.GetFullPath(path), static _ => new object());
    static readonly ConcurrentDictionary<string, object> s_fileLocks = new(StringComparer.OrdinalIgnoreCase);

    static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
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

    /// <summary>
    /// Atomically persists the checkpoint and FileId map into <paramref name="directory"/> using the compact
    /// v2 sidecar (interned folder/extension tables, streaming GZip, FNV checksum and atomic temp replace).
    /// </summary>
    public void Save(string? directory = null)
    {
        string dir = string.IsNullOrWhiteSpace(directory) ? FilenameIndex.DefaultDirectory : directory!;
        Directory.CreateDirectory(dir);
        string path = SidecarPathForRoot(Root, dir);
        lock (LockFor(path))
        {
            string tmp = path + "." + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ".tmp";
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 64 * 1024))
                {
                    Span<byte> placeholder = stackalloc byte[16];
                    fs.Write(placeholder);
                    var tracking = new HashingWriteStream(fs, leaveOpen: true);
                    using (var gzip = new GZipStream(tracking, CompressionLevel.Fastest, leaveOpen: true))
                    {
                        using (var buffered = new BufferedStream(gzip, 64 * 1024))
                        {
                            SerializePayloadV2(buffered);
                        }
                    }
                    long compressedLength = tracking.BytesWritten;
                    ulong checksum = tracking.Hash;
                    if (compressedLength <= 0 || compressedLength > NtfsUsnIndex.SidecarMaxPayloadBytes)
                        throw new InvalidOperationException(Awaf.Core.Loc.T("USN 状态数据过大，无法保存。"));
                    Span<byte> trailer = stackalloc byte[8];
                    BinaryPrimitives.WriteUInt64LittleEndian(trailer, checksum);
                    fs.Write(trailer);
                    Span<byte> header = stackalloc byte[16];
                    s_magic.CopyTo(header);
                    BinaryPrimitives.WriteInt32LittleEndian(header[8..12], SidecarVersion);
                    BinaryPrimitives.WriteInt32LittleEndian(header[12..16], (int)compressedLength);
                    fs.Position = 0;
                    fs.Write(header);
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

    void SerializePayloadV2(Stream output)
    {
        var folderIds = new Dictionary<string, int>(StringComparer.Ordinal);
        var extIds = new Dictionary<string, int>(StringComparer.Ordinal);
        var folderList = new List<string>();
        var extList = new List<string>();
        foreach (var pair in Entries)
        {
            IndexEntry entry = pair.Value;
            if (!folderIds.ContainsKey(entry.RelativeFolder ?? ""))
            {
                folderIds[entry.RelativeFolder ?? ""] = folderList.Count;
                folderList.Add(entry.RelativeFolder ?? "");
            }
            if (entry.Extension is not null && !extIds.ContainsKey(entry.Extension))
            {
                extIds[entry.Extension] = extList.Count;
                extList.Add(entry.Extension);
            }
        }

        using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        writer.Write(Root);
        writer.Write(JournalId);
        writer.Write(NextUsn);
        writer.Write(SyncedAtUtcTicks);
        writer.Write(folderList.Count);
        foreach (string folder in folderList) writer.Write(folder);
        writer.Write(extList.Count);
        foreach (string ext in extList) writer.Write(ext);
        writer.Write(Entries.Count);
        foreach (var pair in Entries)
        {
            IndexEntry entry = pair.Value;
            writer.Write(pair.Key);
            writer.Write(folderIds[entry.RelativeFolder ?? ""]);
            writer.Write(entry.Name);
            writer.Write(entry.Extension is not null && extIds.TryGetValue(entry.Extension, out int extId) ? extId : -1);
            byte flags = 0;
            if (entry.IsDirectory) flags |= 1 << 0;
            if (entry.IsHidden) flags |= 1 << 1;
            if (entry.IsSystem) flags |= 1 << 2;
            if (entry.IsReparsePoint) flags |= 1 << 3;
            if (entry.InHiddenFolder) flags |= 1 << 4;
            writer.Write(flags);
            writer.Write((byte)entry.Kind);
            writer.Write(entry.Size);
            writer.Write(entry.ModifiedTicks);
            writer.Write(entry.CreatedTicks);
        }
        writer.Flush();
    }

    /// <summary>Loads and validates the sidecar for <paramref name="root"/>; returns null on any problem.</summary>
    public static UsnState? TryLoad(string root, string? directory, out string error)
    {
        error = "";
        string fullRoot;
        try { fullRoot = PathUtil.NormalizeOrThrow(root); }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
        string path = SidecarPathForRoot(fullRoot, directory);
        try
        {
            if (!File.Exists(path))
            {
                error = Awaf.Core.Loc.T("USN 状态文件不存在。");
                return null;
            }
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long length = fs.Length;
            if (length < HeaderOverhead + 8 || length > HeaderOverhead + (long)NtfsUsnIndex.SidecarMaxPayloadBytes)
            {
                error = Awaf.Core.Loc.T("USN 状态文件已损坏或截断。");
                return null;
            }
            Span<byte> header = stackalloc byte[16];
            fs.ReadExactly(header);
            if (!header[..s_magic.Length].SequenceEqual(s_magic))
            {
                error = Awaf.Core.Loc.T("USN 状态文件格式无效。");
                return null;
            }
            int version = BinaryPrimitives.ReadInt32LittleEndian(header[8..12]);
            if (version != SidecarVersionLegacy && version != SidecarVersion)
            {
                error = Awaf.Core.Loc.T("USN 状态版本不兼容。");
                return null;
            }
            int payloadLength = BinaryPrimitives.ReadInt32LittleEndian(header[12..16]);
            if (payloadLength <= 0 || payloadLength > NtfsUsnIndex.SidecarMaxPayloadBytes || HeaderOverhead + (long)payloadLength != length)
            {
                error = Awaf.Core.Loc.T("USN 状态文件已损坏或截断。");
                return null;
            }
            byte[] payload = new byte[payloadLength];
            fs.ReadExactly(payload);
            Span<byte> trailer = stackalloc byte[8];
            fs.ReadExactly(trailer);
            if (BinaryPrimitives.ReadUInt64LittleEndian(trailer) != Fnv1a64(payload))
            {
                error = Awaf.Core.Loc.T("USN 状态校验失败。");
                return null;
            }
            if (version == SidecarVersionLegacy)
                return ParsePayload(payload, fullRoot);

            using var compressed = new MemoryStream(payload, writable: false);
            using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
            using var buffered = new BufferedStream(gzip, 64 * 1024);
            using var bounded = new BoundedReadStream(buffered, NtfsUsnIndex.SidecarMaxPayloadBytes);
            UsnState state = ParsePayloadV2(bounded, fullRoot);
            if (bounded.ReadByte() != -1)
                throw new InvalidDataException(Awaf.Core.Loc.T("USN 状态包含多余数据。"));
            return state;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            error = Awaf.Core.Loc.T("USN 状态无法读取：") + ex.Message;
            return null;
        }
    }

    static UsnState ParsePayloadV2(Stream input, string expectedRoot)
    {
        using var reader = new BinaryReader(input, Encoding.UTF8, leaveOpen: true);
        string root = reader.ReadString();
        if (!string.Equals(root, expectedRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Awaf.Core.Loc.T("USN 状态与当前文件夹不匹配。"));
        var state = new UsnState(root)
        {
            JournalId = reader.ReadUInt64(),
            NextUsn = reader.ReadInt64(),
            SyncedAtUtcTicks = reader.ReadInt64(),
        };
        if (state.NextUsn < 0 || state.SyncedAtUtcTicks < 0 || state.SyncedAtUtcTicks > DateTime.MaxValue.Ticks)
            throw new InvalidDataException(Awaf.Core.Loc.T("USN 检查点无效。"));

        int folderCount = reader.ReadInt32();
        if (folderCount < 0 || folderCount > MaxTableCount) throw new InvalidDataException(Awaf.Core.Loc.T("USN 文件夹表无效。"));
        var folders = new string[folderCount];
        for (int i = 0; i < folderCount; i++) folders[i] = reader.ReadString();
        int extCount = reader.ReadInt32();
        if (extCount < 0 || extCount > MaxTableCount) throw new InvalidDataException(Awaf.Core.Loc.T("USN 扩展名表无效。"));
        var exts = new string[extCount];
        for (int i = 0; i < extCount; i++) exts[i] = reader.ReadString();

        int count = reader.ReadInt32();
        if (count < 0 || count > MaxEntries) throw new InvalidDataException(Awaf.Core.Loc.T("USN 条目计数无效。"));
        state.Entries.EnsureCapacity(count);
        for (int i = 0; i < count; i++)
        {
            ulong fileId = reader.ReadUInt64();
            int folderId = reader.ReadInt32();
            if (folderId < 0 || folderId >= folderCount) throw new InvalidDataException(Awaf.Core.Loc.T("USN 条目文件夹无效。"));
            string name = reader.ReadString();
            int extId = reader.ReadInt32();
            if (extId < -1 || extId >= extCount) throw new InvalidDataException(Awaf.Core.Loc.T("USN 条目扩展名无效。"));
            byte flags = reader.ReadByte();
            if ((flags & ~0x1F) != 0) throw new InvalidDataException(Awaf.Core.Loc.T("USN 条目标志无效。"));
            byte kindValue = reader.ReadByte();
            if (kindValue > (byte)FileKind.Ebook) throw new InvalidDataException(Awaf.Core.Loc.T("USN 条目类型无效。"));
            long size = reader.ReadInt64();
            long modifiedTicks = reader.ReadInt64();
            long createdTicks = reader.ReadInt64();
            if (size < 0 || modifiedTicks < 0 || modifiedTicks > DateTime.MaxValue.Ticks ||
                createdTicks < 0 || createdTicks > DateTime.MaxValue.Ticks)
                throw new InvalidDataException(Awaf.Core.Loc.T("USN 条目数值无效。"));
            state.Entries[fileId] = new IndexEntry(
                name, folders[folderId], extId >= 0 ? exts[extId] : null,
                (flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, (flags & 8) != 0, (flags & 16) != 0,
                size, modifiedTicks, createdTicks, (FileKind)kindValue);
        }
        return state;
    }

    static UsnState ParsePayload(byte[] payload, string expectedRoot)
    {
        using var ms = new MemoryStream(payload, writable: false);
        using var reader = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true);
        string root = reader.ReadString();
        if (!string.Equals(root, expectedRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Awaf.Core.Loc.T("USN 状态与当前文件夹不匹配。"));
        var state = new UsnState(root)
        {
            JournalId = reader.ReadUInt64(),
            NextUsn = reader.ReadInt64(),
            SyncedAtUtcTicks = reader.ReadInt64(),
        };
        if (state.NextUsn < 0 || state.SyncedAtUtcTicks < 0 || state.SyncedAtUtcTicks > DateTime.MaxValue.Ticks)
            throw new InvalidDataException(Awaf.Core.Loc.T("USN 检查点无效。"));
        int count = reader.ReadInt32();
        if (count < 0 || count > MaxEntries) throw new InvalidDataException(Awaf.Core.Loc.T("USN 条目计数无效。"));
        for (int i = 0; i < count; i++)
        {
            ulong fileId = reader.ReadUInt64();
            string folder = reader.ReadString();
            string name = reader.ReadString();
            byte extFlag = reader.ReadByte();
            if (extFlag > 1) throw new InvalidDataException(Awaf.Core.Loc.T("USN 扩展名标志无效。"));
            string? extension = extFlag == 1 ? reader.ReadString() : null;
            byte flags = reader.ReadByte();
            if ((flags & ~0x1F) != 0) throw new InvalidDataException(Awaf.Core.Loc.T("USN 条目标志无效。"));
            byte kindValue = reader.ReadByte();
            if (kindValue > (byte)FileKind.Ebook) throw new InvalidDataException(Awaf.Core.Loc.T("USN 条目类型无效。"));
            long size = reader.ReadInt64();
            long modifiedTicks = reader.ReadInt64();
            long createdTicks = reader.ReadInt64();
            if (size < 0 || modifiedTicks < 0 || modifiedTicks > DateTime.MaxValue.Ticks ||
                createdTicks < 0 || createdTicks > DateTime.MaxValue.Ticks)
                throw new InvalidDataException(Awaf.Core.Loc.T("USN 条目数值无效。"));
            state.Entries[fileId] = new IndexEntry(
                name, folder, extension,
                (flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, (flags & 8) != 0, (flags & 16) != 0,
                size, modifiedTicks, createdTicks, (FileKind)kindValue);
        }
        if (ms.Position != payload.Length) throw new InvalidDataException(Awaf.Core.Loc.T("USN 状态包含多余数据。"));
        return state;
    }

    /// <summary>Write-through stream that incrementally hashes and counts the compressed v2 payload.</summary>
    sealed class HashingWriteStream(Stream inner, bool leaveOpen) : Stream
    {
        ulong _hash = 14695981039346656037UL;

        public ulong Hash => _hash;
        public long BytesWritten { get; private set; }
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (buffer.Length == 0) return;
            foreach (byte b in buffer)
            {
                _hash ^= b;
                _hash *= 1099511628211UL;
            }
            BytesWritten += buffer.Length;
            inner.Write(buffer);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && !leaveOpen) inner.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>Caps decompressed bytes so a crafted compressed sidecar cannot expand without bound.</summary>
    sealed class BoundedReadStream(Stream inner, long maxBytes) : Stream
    {
        long _read;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _read; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            int n = inner.Read(buffer);
            if (n > 0)
            {
                _read += n;
                if (_read > maxBytes) throw new InvalidDataException(Awaf.Core.Loc.T("USN 状态解压后数据过大。"));
            }
            return n;
        }
        public override int ReadByte()
        {
            int value = inner.ReadByte();
            if (value >= 0 && ++_read > maxBytes) throw new InvalidDataException(Awaf.Core.Loc.T("USN 状态解压后数据过大。"));
            return value;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
