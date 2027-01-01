using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ToolArgumentException = Awaf.Core.LocalMcpServer.ToolArgumentException;

namespace Awaf.Core;

/// <summary>
/// Write-capable MCP tools. Every mutation is gated by <see cref="McpPolicy"/> (AllowWrite, allowed roots,
/// protected locations, permanent-delete flag and confirm requirements). When
/// <see cref="McpServerOptions.RequireApproval"/> is enabled, high-risk mutations (non-dry-run deletes and
/// copy/move with <c>conflict=overwrite</c> and <c>confirm=true</c>) do not execute; they return a structured
/// pending-approval result with MCP <c>isError=true</c> (nothing ran yet), plus <c>approvalRequired</c>,
/// <c>executed=false</c>, <c>approvalId</c>, planned <c>items</c>, <c>message</c> and an errors entry mentioning
/// the pending approval. Mutating tools return a consistent JSON object in MCP content: succeeded, dry_run,
/// operation, blocked, items, errors, skipped, bytes.
/// </summary>
internal static class LocalAgentFileTools
{
    public const int MaxContentBytes = 8 * 1024 * 1024;
    public const int MaxBatchItems = 64;

    static readonly UTF8Encoding s_utf8 = new(false);
    static readonly JsonWriterOptions s_writerOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    sealed record WriteItem(string Path, string? Destination, bool IsDirectory, string Action, long Bytes, bool Overwritten);

    sealed class WriteResult
    {
        public bool Succeeded { get; set; }
        public bool Blocked { get; set; }
        public bool DryRun { get; set; }
        public string Operation { get; set; } = "";
        public List<WriteItem> Items { get; } = [];
        public List<string> Errors { get; } = [];
        public int Skipped { get; set; }
        public long Bytes { get; set; }
        public bool ApprovalRequired { get; set; }
        public string? ApprovalId { get; set; }
        public string? ApprovalMessage { get; set; }
    }

    public static (string Text, bool IsError) Handle(string name, JsonElement args, McpToolContext context, McpToolAuditInfo audit, bool approvalGranted = false)
    {
        string operation = OperationFor(name);
        audit.Category = "write";
        audit.Operation = operation;
        PopulateAuditMetadata(name, args, audit);
        try
        {
            if (!context.Policy.AllowWrite)
            {
                WriteResult blocked = Failure(operation, Awaf.Core.Loc.T("写操作未启用：请在设置中开启 MCP 写入（McpAllowWrite，或高级用法 --allow-write）。"), blocked: true, dryRun: audit.DryRun);
                return Complete(blocked, audit);
            }
            return name switch
            {
                "awaf_create_folder" => CreateFolder(args, context, audit),
                "awaf_create_file" => CreateFile(args, context, audit),
                "awaf_write_text" => WriteText(args, context, audit),
                "awaf_copy" => Transfer(move: false, args, context, audit, approvalGranted),
                "awaf_move" => Transfer(move: true, args, context, audit, approvalGranted),
                "awaf_rename" => Rename(args, context, audit),
                "awaf_delete" => Delete(args, context, audit, approvalGranted),
                _ => Complete(Failure(operation, Awaf.Core.Loc.T($"未知工具：{name}"), blocked: false, dryRun: false), audit),
            };
        }
        catch (ToolArgumentException ex)
        {
            return Complete(Failure(operation, ex.Message, blocked: false, dryRun: audit.DryRun), audit);
        }
        catch (Exception ex)
        {
            return Complete(Failure(operation, DirectoryLister.FriendlyError(ex), blocked: false, dryRun: audit.DryRun), audit);
        }
    }

    static string OperationFor(string name) => name switch
    {
        "awaf_create_folder" or "awaf_create_file" => "create",
        "awaf_write_text" => "write",
        "awaf_copy" => "copy",
        "awaf_move" => "move",
        "awaf_rename" => "rename",
        "awaf_delete" => "delete",
        _ => "unknown",
    };

    static void PopulateAuditMetadata(string name, JsonElement args, McpToolAuditInfo audit)
    {
        if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("dry_run", out JsonElement dry) && dry.ValueKind is JsonValueKind.True or JsonValueKind.False)
            audit.DryRun = dry.GetBoolean();
        if (args.ValueKind != JsonValueKind.Object) return;
        switch (name)
        {
            case "awaf_create_folder":
            case "awaf_create_file":
            case "awaf_write_text":
                AddAuditPath(audit, TryGetString(args, "path"));
                break;
            case "awaf_rename":
                AddAuditPath(audit, TryGetString(args, "path"));
                break;
            case "awaf_copy":
            case "awaf_move":
                AddAuditPathList(audit, TryGetStringArray(args, "sources"));
                AddAuditPath(audit, TryGetString(args, "destination"));
                break;
            case "awaf_delete":
                AddAuditPathList(audit, TryGetStringArray(args, "paths"));
                break;
        }
    }

    static void AddAuditPath(McpToolAuditInfo audit, string? path)
    {
        if (!string.IsNullOrWhiteSpace(path)) audit.Paths.Add(path.Trim());
    }

    static void AddAuditPathList(McpToolAuditInfo audit, IEnumerable<string>? paths)
    {
        if (paths is null) return;
        foreach (string path in paths)
            AddAuditPath(audit, path);
    }

    // ---- create_folder -------------------------------------------------------------------------------

    static (string Text, bool IsError) CreateFolder(JsonElement args, McpToolContext context, McpToolAuditInfo audit)
    {
        const string op = "create";
        bool dryRun = OptionalBool(args, "dry_run") ?? false;
        audit.DryRun = dryRun;
        string rawPath = RequireString(args, "path");
        if (!context.Policy.TryAuthorizeWrite(rawPath, out string full, out string error, out bool blocked))
            return Complete(Failure(op, error, blocked, dryRun), audit);
        audit.Paths.Clear();
        AddAuditPath(audit, full);
        if (PathUtil.IsDriveRoot(full))
            return Complete(Failure(op, Awaf.Core.Loc.T("不能把驱动器根目录作为创建目标。"), blocked: false, dryRun), audit);
        string? parent = Path.GetDirectoryName(full);
        string name = Path.GetFileName(full);
        if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(name))
            return Complete(Failure(op, Awaf.Core.Loc.T("无效的文件夹路径。"), blocked: false, dryRun), audit);
        if (!FileNameValidator.TryValidateFolderName(name, out string nameError))
            return Complete(Failure(op, nameError, blocked: false, dryRun), audit);
        if (!Directory.Exists(parent))
            return Complete(Failure(op, Awaf.Core.Loc.T("父文件夹不存在：") + parent, blocked: false, dryRun), audit);
        if (PathUtil.Exists(full))
            return Complete(Failure(op, Awaf.Core.Loc.T("目标路径已存在：") + full, blocked: false, dryRun), audit);
        if (dryRun)
        {
            var plan = new WriteResult { Succeeded = true, DryRun = true, Operation = op };
            plan.Items.Add(new WriteItem(full, null, IsDirectory: true, "create", 0, false));
            return Complete(plan, audit);
        }
        var service = new FileOperationService();
        FileOperationResult result = service.CreateFolderAsync(parent, name).ConfigureAwait(false).GetAwaiter().GetResult();
        var outcome = new WriteResult { Succeeded = result.Succeeded, Operation = op };
        foreach (FileOperationItem item in result.Items)
            outcome.Items.Add(new WriteItem(string.IsNullOrEmpty(item.Source) ? full : item.Source, null, item.IsDirectory, "create", 0, false));
        outcome.Errors.AddRange(result.Errors);
        return Complete(outcome, audit);
    }

    // ---- create_file ---------------------------------------------------------------------------------

    static (string Text, bool IsError) CreateFile(JsonElement args, McpToolContext context, McpToolAuditInfo audit)
    {
        const string op = "create";
        bool dryRun = OptionalBool(args, "dry_run") ?? false;
        audit.DryRun = dryRun;
        string rawPath = RequireString(args, "path");
        string content = OptionalString(args, "content") ?? "";
        if (!context.Policy.TryAuthorizeWrite(rawPath, out string full, out string error, out bool blocked))
            return Complete(Failure(op, error, blocked, dryRun), audit);
        audit.Paths.Clear();
        AddAuditPath(audit, full);
        if (PathUtil.IsDriveRoot(full))
            return Complete(Failure(op, Awaf.Core.Loc.T("不能把驱动器根目录作为创建目标。"), blocked: false, dryRun), audit);
        string? parent = Path.GetDirectoryName(full);
        string name = Path.GetFileName(full);
        if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(name))
            return Complete(Failure(op, Awaf.Core.Loc.T("无效的文件路径。"), blocked: false, dryRun), audit);
        if (!FileNameValidator.TryValidate(name, out string nameError))
            return Complete(Failure(op, nameError, blocked: false, dryRun), audit);
        if (!Directory.Exists(parent))
            return Complete(Failure(op, Awaf.Core.Loc.T("父文件夹不存在：") + parent, blocked: false, dryRun), audit);
        if (PathUtil.Exists(full))
            return Complete(Failure(op, Awaf.Core.Loc.T("目标已存在，awaf_create_file 不会覆盖现有文件：") + full, blocked: false, dryRun), audit);
        byte[] bytes = s_utf8.GetBytes(content);
        if (bytes.Length > MaxContentBytes)
            return Complete(Failure(op, Awaf.Core.Loc.T($"内容超过最大限制（{MaxContentBytes} 字节）。"), blocked: false, dryRun), audit);
        if (dryRun)
        {
            var plan = new WriteResult { Succeeded = true, DryRun = true, Operation = op, Bytes = bytes.Length };
            plan.Items.Add(new WriteItem(full, null, IsDirectory: false, "create", bytes.Length, false));
            return Complete(plan, audit);
        }
        var service = new FileOperationService();
        FileOperationResult result = service.CreateFileAsync(parent, name).ConfigureAwait(false).GetAwaiter().GetResult();
        if (!result.Succeeded)
        {
            var failed = new WriteResult { Succeeded = false, Operation = op };
            failed.Errors.AddRange(result.Errors);
            return Complete(failed, audit);
        }
        try
        {
            if (bytes.Length > 0) File.WriteAllBytes(full, bytes);
        }
        catch (Exception ex)
        {
            try { if (File.Exists(full)) File.Delete(full); } catch { }
            return Complete(Failure(op, DirectoryLister.FriendlyError(ex), blocked: false, dryRun), audit);
        }
        var outcome = new WriteResult { Succeeded = true, Operation = op, Bytes = bytes.Length };
        outcome.Items.Add(new WriteItem(full, null, IsDirectory: false, "create", bytes.Length, false));
        return Complete(outcome, audit);
    }

    // ---- write_text ----------------------------------------------------------------------------------

    static (string Text, bool IsError) WriteText(JsonElement args, McpToolContext context, McpToolAuditInfo audit)
    {
        const string op = "write";
        bool dryRun = OptionalBool(args, "dry_run") ?? false;
        audit.DryRun = dryRun;
        string rawPath = RequireString(args, "path");
        string content = RequireString(args, "content");
        bool append = OptionalBool(args, "append") ?? false;
        if (!context.Policy.TryAuthorizeWrite(rawPath, out string full, out string error, out bool blocked))
            return Complete(Failure(op, error, blocked, dryRun), audit);
        audit.Paths.Clear();
        AddAuditPath(audit, full);
        if (PathUtil.IsDriveRoot(full))
            return Complete(Failure(op, Awaf.Core.Loc.T("不能把驱动器根目录作为写入目标。"), blocked: false, dryRun), audit);
        string? parent = Path.GetDirectoryName(full);
        string name = Path.GetFileName(full);
        if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(name))
            return Complete(Failure(op, Awaf.Core.Loc.T("无效的文件路径。"), blocked: false, dryRun), audit);
        if (!FileNameValidator.TryValidate(name, out string nameError))
            return Complete(Failure(op, nameError, blocked: false, dryRun), audit);
        if (Directory.Exists(full))
            return Complete(Failure(op, Awaf.Core.Loc.T("目标路径是文件夹：") + full, blocked: false, dryRun), audit);
        if (!Directory.Exists(parent))
            return Complete(Failure(op, Awaf.Core.Loc.T("父文件夹不存在：") + parent, blocked: false, dryRun), audit);
        byte[] contentBytes = s_utf8.GetBytes(content);
        if (contentBytes.Length > MaxContentBytes)
            return Complete(Failure(op, Awaf.Core.Loc.T($"内容超过最大限制（{MaxContentBytes} 字节）。"), blocked: false, dryRun), audit);
        bool exists = File.Exists(full);
        if (append && exists)
        {
            long existingLength;
            try { existingLength = new FileInfo(full).Length; }
            catch (Exception ex) { return Complete(Failure(op, DirectoryLister.FriendlyError(ex), blocked: false, dryRun), audit); }
            if (existingLength + contentBytes.Length > MaxContentBytes)
                return Complete(Failure(op, Awaf.Core.Loc.T($"追加后的文件超过最大限制（{MaxContentBytes} 字节）。"), blocked: false, dryRun), audit);
        }
        string action = append && exists ? "append" : exists ? "overwrite" : "create";
        if (dryRun)
        {
            var plan = new WriteResult { Succeeded = true, DryRun = true, Operation = op, Bytes = contentBytes.Length };
            plan.Items.Add(new WriteItem(full, null, IsDirectory: false, action, contentBytes.Length, Overwritten: exists && !append));
            return Complete(plan, audit);
        }
        string temp = Path.Combine(parent, ".awaf-write-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            byte[] finalBytes = contentBytes;
            if (append && exists)
            {
                byte[] existing = File.ReadAllBytes(full);
                if (existing.Length + contentBytes.Length > MaxContentBytes)
                    return Complete(Failure(op, Awaf.Core.Loc.T($"追加后的文件超过最大限制（{MaxContentBytes} 字节）。"), blocked: false, dryRun), audit);
                finalBytes = new byte[existing.Length + contentBytes.Length];
                Buffer.BlockCopy(existing, 0, finalBytes, 0, existing.Length);
                Buffer.BlockCopy(contentBytes, 0, finalBytes, existing.Length, contentBytes.Length);
            }
            File.WriteAllBytes(temp, finalBytes);
            File.Move(temp, full, overwrite: true);
        }
        catch (Exception ex)
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            return Complete(Failure(op, DirectoryLister.FriendlyError(ex), blocked: false, dryRun), audit);
        }
        var outcome = new WriteResult { Succeeded = true, Operation = op, Bytes = contentBytes.Length };
        outcome.Items.Add(new WriteItem(full, null, IsDirectory: false, action, contentBytes.Length, Overwritten: exists && !append));
        return Complete(outcome, audit);
    }

    // ---- copy / move ---------------------------------------------------------------------------------

    static (string Text, bool IsError) Transfer(bool move, JsonElement args, McpToolContext context, McpToolAuditInfo audit, bool approvalGranted)
    {
        string op = move ? "move" : "copy";
        bool dryRun = OptionalBool(args, "dry_run") ?? false;
        audit.DryRun = dryRun;
        string conflict = (OptionalString(args, "conflict") ?? "fail").Trim().ToLowerInvariant();
        if (conflict is not ("fail" or "rename" or "overwrite" or "skip"))
            throw new ToolArgumentException(Awaf.Core.Loc.T("参数 conflict 必须是 fail、rename、overwrite 或 skip。"));
        bool confirm = OptionalBool(args, "confirm") ?? false;
        List<string> rawSources = RequireStringArray(args, "sources", MaxBatchItems);
        string rawDestination = RequireString(args, "destination");

        var sources = new List<string>();
        var auditPaths = new List<string>();
        foreach (string raw in rawSources)
        {
            if (move)
            {
                if (!context.Policy.TryAuthorizeWrite(raw, out string sourceFull, out string sourceError, out bool sourceBlocked))
                    return Complete(Failure(op, sourceError, sourceBlocked, dryRun), audit);
                sources.Add(sourceFull);
                auditPaths.Add(sourceFull);
            }
            else
            {
                if (!context.Policy.TryNormalizePath(raw, out string sourceFull, out string sourceError))
                    return Complete(Failure(op, sourceError, blocked: false, dryRun), audit);
                sources.Add(sourceFull);
                auditPaths.Add(sourceFull);
            }
        }
        if (!context.Policy.TryAuthorizeWrite(rawDestination, out string destDir, out string destError, out bool destBlocked))
            return Complete(Failure(op, destError, destBlocked, dryRun), audit);
        auditPaths.Add(destDir);
        audit.Paths.Clear();
        AddAuditPathList(audit, auditPaths);
        if (!Directory.Exists(destDir))
            return Complete(Failure(op, Awaf.Core.Loc.T("目标文件夹不存在：") + destDir, blocked: false, dryRun), audit);
        if (conflict == "overwrite" && !confirm)
            return Complete(Failure(op, Awaf.Core.Loc.T("conflict=overwrite 需要显式 confirm=true 确认。"), blocked: true, dryRun), audit);

        foreach (string src in sources)
        {
            bool isDir = Directory.Exists(src);
            if (!isDir && !File.Exists(src))
                return Complete(Failure(op, Awaf.Core.Loc.T($"找不到源项目：{src}"), blocked: false, dryRun), audit);
            if (move && PathUtil.IsDriveRoot(src))
                return Complete(Failure(op, Awaf.Core.Loc.T("不能移动驱动器根目录。"), blocked: false, dryRun), audit);
            string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(src));
            if (string.IsNullOrEmpty(name))
                return Complete(Failure(op, Awaf.Core.Loc.T($"无效的源路径：{src}"), blocked: false, dryRun), audit);
            if (isDir && PathUtil.IsSameOrDescendant(destDir, src))
                return Complete(Failure(op, Awaf.Core.Loc.T($"不能将“{name}”{(move ? Awaf.Core.Loc.T("移动") : Awaf.Core.Loc.T("复制"))}到它自身或子文件夹中。"), blocked: false, dryRun), audit);
        }

        var planned = new List<(string Source, string Destination, bool IsDirectory, long Bytes, bool Skip, bool NoOp, bool Overwritten)>();
        int preSkipped = 0;
        foreach (string src in sources)
        {
            bool isDir = Directory.Exists(src);
            string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(src));
            string dest = Path.Combine(destDir, name);
            long size = isDir ? 0 : SafeFileSize(src);
            string? sourceParent = Path.GetDirectoryName(src);
            bool sameParent = !string.IsNullOrEmpty(sourceParent) &&
                string.Equals(Path.TrimEndingDirectorySeparator(sourceParent), destDir, StringComparison.OrdinalIgnoreCase);
            if (move && sameParent)
            {
                // FileOperationService treats move into the same folder as a no-op.
                planned.Add((src, dest, isDir, size, Skip: false, NoOp: true, Overwritten: false));
                continue;
            }
            bool samePath = string.Equals(Path.TrimEndingDirectorySeparator(src), Path.TrimEndingDirectorySeparator(dest), StringComparison.OrdinalIgnoreCase);
            bool exists = PathUtil.Exists(dest);
            if (!exists)
            {
                planned.Add((src, dest, isDir, size, Skip: false, NoOp: false, Overwritten: false));
                continue;
            }
            switch (conflict)
            {
                case "fail":
                    return Complete(Failure(op, Awaf.Core.Loc.T($"目标已存在：{dest}（conflict=fail）"), blocked: false, dryRun), audit);
                case "skip":
                    preSkipped++;
                    planned.Add((src, dest, isDir, size, Skip: true, NoOp: false, Overwritten: false));
                    break;
                case "rename":
                    string unique = PathUtil.GetUniqueDestination(destDir, name, isDir, copyStyle: true);
                    planned.Add((src, unique, isDir, size, Skip: false, NoOp: false, Overwritten: false));
                    break;
                case "overwrite":
                    if (samePath)
                        return Complete(Failure(op, Awaf.Core.Loc.T("不能覆盖源项目自身：") + src, blocked: false, dryRun), audit);
                    planned.Add((src, dest, isDir, size, Skip: false, NoOp: false, Overwritten: true));
                    break;
            }
        }

        if (dryRun)
        {
            var plan = new WriteResult { Succeeded = true, DryRun = true, Operation = op, Skipped = preSkipped };
            long totalBytes = 0;
            foreach (var p in planned)
            {
                if (p.Skip || p.NoOp) continue;
                plan.Items.Add(new WriteItem(p.Source, p.Destination, p.IsDirectory, op, p.Bytes, p.Overwritten));
                totalBytes += p.Bytes;
            }
            plan.Bytes = totalBytes;
            return Complete(plan, audit);
        }

        if (!approvalGranted && context.Options.RequireApproval && conflict == "overwrite")
        {
            var plan = new WriteResult { Succeeded = false, DryRun = false, Operation = op, Skipped = preSkipped };
            long totalBytes = 0;
            foreach (var p in planned)
            {
                if (p.Skip || p.NoOp) continue;
                plan.Items.Add(new WriteItem(p.Source, p.Destination, p.IsDirectory, op, p.Bytes, p.Overwritten));
                totalBytes += p.Bytes;
            }
            plan.Bytes = totalBytes;
            var approvalPaths = new List<string>(sources) { destDir };
            return Complete(QueueApproval(plan, move ? "awaf_move" : "awaf_copy", op, context, audit,
                approvalPaths, sources, destDir, permanent: false, confirm: true, conflict: conflict), audit);
        }

        var toRun = planned.Where(p => !p.Skip && !p.NoOp).Select(p => p.Source).ToList();
        var plannedBySource = planned.Where(p => !p.Skip).GroupBy(p => p.Source, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        FileOperationResult? result = null;
        if (toRun.Count > 0)
        {
            var service = new FileOperationService();
            FileConflictResolver resolver = (info, _) =>
            {
                FileConflictDecision decision = conflict switch
                {
                    "rename" => FileConflictDecision.Rename,
                    "skip" => FileConflictDecision.Skip,
                    "overwrite" => FileConflictDecision.Replace,
                    _ => throw new IOException(Awaf.Core.Loc.T("目标已存在：") + info.DestinationPath),
                };
                return Task.FromResult(decision);
            };
            result = move
                ? service.MoveAsync(toRun, destDir, conflictResolver: resolver).ConfigureAwait(false).GetAwaiter().GetResult()
                : service.CopyAsync(toRun, destDir, conflictResolver: resolver).ConfigureAwait(false).GetAwaiter().GetResult();
        }
        var outcome = new WriteResult
        {
            Operation = op,
            Succeeded = result?.Succeeded ?? true,
            Skipped = preSkipped + (result?.Skipped ?? 0),
        };
        if (result is not null)
        {
            foreach (FileOperationItem item in result.Items)
            {
                long bytes = plannedBySource.TryGetValue(item.Source, out var plan) ? plan.Bytes : 0;
                outcome.Items.Add(new WriteItem(item.Source, item.Destination, item.IsDirectory, op, bytes, item.Overwritten));
                outcome.Bytes += bytes;
            }
            outcome.Errors.AddRange(result.Errors);
        }
        return Complete(outcome, audit);
    }

    // ---- rename --------------------------------------------------------------------------------------

    static (string Text, bool IsError) Rename(JsonElement args, McpToolContext context, McpToolAuditInfo audit)
    {
        const string op = "rename";
        bool dryRun = OptionalBool(args, "dry_run") ?? false;
        audit.DryRun = dryRun;
        string rawPath = RequireString(args, "path");
        string newName = RequireString(args, "new_name");
        if (!context.Policy.TryAuthorizeWrite(rawPath, out string source, out string error, out bool blocked))
            return Complete(Failure(op, error, blocked, dryRun), audit);
        if (newName.Length == 0)
            throw new ToolArgumentException(Awaf.Core.Loc.T("参数 new_name 不能为空。"));
        if (newName.IndexOfAny(['/', '\\', '\0']) >= 0)
            throw new ToolArgumentException(Awaf.Core.Loc.T("参数 new_name 不能包含路径分隔符。"));
        if (!FileNameValidator.TryValidate(newName, out string nameError))
            return Complete(Failure(op, nameError, blocked: false, dryRun), audit);
        bool isDir = Directory.Exists(source);
        if (!isDir && !File.Exists(source))
            return Complete(Failure(op, Awaf.Core.Loc.T("项目不存在或已被移动：") + source, blocked: false, dryRun), audit);
        if (PathUtil.IsDriveRoot(source))
            return Complete(Failure(op, Awaf.Core.Loc.T("无法重命名驱动器根目录。"), blocked: false, dryRun), audit);
        string? parent = Path.GetDirectoryName(source);
        if (string.IsNullOrEmpty(parent))
            return Complete(Failure(op, Awaf.Core.Loc.T("无法重命名根目录。"), blocked: false, dryRun), audit);
        string dest = Path.Combine(parent, newName);
        if (!context.Policy.TryAuthorizeWrite(dest, out string destFull, out string destError, out bool destBlocked))
            return Complete(Failure(op, destError, destBlocked, dryRun), audit);
        dest = destFull;
        audit.Paths.Clear();
        AddAuditPath(audit, source);
        AddAuditPath(audit, dest);
        if (string.Equals(source, dest, StringComparison.Ordinal))
        {
            var noop = new WriteResult { Succeeded = true, DryRun = dryRun, Operation = op };
            return Complete(noop, audit);
        }
        bool sameIgnoringCase = string.Equals(source, dest, StringComparison.OrdinalIgnoreCase);
        if (!sameIgnoringCase && PathUtil.Exists(dest))
            return Complete(Failure(op, Awaf.Core.Loc.T($"已存在名为“{newName}”的项目。"), blocked: false, dryRun), audit);
        if (dryRun)
        {
            var plan = new WriteResult { Succeeded = true, DryRun = true, Operation = op };
            plan.Items.Add(new WriteItem(source, dest, isDir, "rename", isDir ? 0 : SafeFileSize(source), false));
            return Complete(plan, audit);
        }
        var service = new FileOperationService();
        FileOperationResult result = service.RenameAsync(source, newName).ConfigureAwait(false).GetAwaiter().GetResult();
        var outcome = new WriteResult { Succeeded = result.Succeeded, Operation = op };
        foreach (FileOperationItem item in result.Items)
            outcome.Items.Add(new WriteItem(item.Source, item.Destination, item.IsDirectory, "rename", isDir ? 0 : SafeFileSize(item.Destination), false));
        outcome.Errors.AddRange(result.Errors);
        return Complete(outcome, audit);
    }

    // ---- delete --------------------------------------------------------------------------------------

    static (string Text, bool IsError) Delete(JsonElement args, McpToolContext context, McpToolAuditInfo audit, bool approvalGranted)
    {
        const string op = "delete";
        bool dryRun = OptionalBool(args, "dry_run") ?? false;
        audit.DryRun = dryRun;
        bool permanent = OptionalBool(args, "permanent") ?? false;
        bool confirm = OptionalBool(args, "confirm") ?? false;
        List<string> rawPaths = RequireStringArray(args, "paths", MaxBatchItems);
        var paths = new List<string>();
        foreach (string raw in rawPaths)
        {
            if (!context.Policy.TryAuthorizeWrite(raw, out string full, out string error, out bool blocked))
                return Complete(Failure(op, error, blocked, dryRun), audit);
            if (PathUtil.IsDriveRoot(full))
                return Complete(Failure(op, Awaf.Core.Loc.T("不能删除驱动器根目录。"), blocked: false, dryRun), audit);
            paths.Add(full);
        }
        audit.Paths.Clear();
        AddAuditPathList(audit, paths);
        if (permanent && !context.Policy.AllowPermanentDelete)
            return Complete(Failure(op, Awaf.Core.Loc.T("永久删除未启用：请开启 McpAllowPermanentDelete（永久删除不可恢复）。"), blocked: true, dryRun), audit);
        if (!confirm && !dryRun)
            return Complete(Failure(op, Awaf.Core.Loc.T("删除操作需要 confirm=true 确认（dry_run 预览除外）。"), blocked: true, dryRun), audit);
        long totalBytes = 0;
        foreach (string path in paths)
        {
            bool isDir = Directory.Exists(path);
            if (!isDir && !File.Exists(path))
                return Complete(Failure(op, Awaf.Core.Loc.T("找不到要删除的项目：") + path, blocked: false, dryRun), audit);
            if (!isDir) totalBytes += SafeFileSize(path);
        }
        var plan = new WriteResult { Succeeded = dryRun, DryRun = dryRun, Operation = op, Bytes = totalBytes };
        foreach (string path in paths)
        {
            bool isDir = Directory.Exists(path);
            plan.Items.Add(new WriteItem(path, null, isDir, permanent ? "permanent" : "recycle", isDir ? 0 : SafeFileSize(path), false));
        }
        if (dryRun) return Complete(plan, audit);
        if (!approvalGranted && context.Options.RequireApproval)
        {
            return Complete(QueueApproval(plan, "awaf_delete", op, context, audit,
                paths, sources: null, destination: null, permanent, confirm, conflict: null), audit);
        }
        var service = new FileOperationService();
        FileOperationResult result = permanent
            ? service.DeletePermanentAsync(paths).ConfigureAwait(false).GetAwaiter().GetResult()
            : service.DeleteToRecycleBinAsync(paths).ConfigureAwait(false).GetAwaiter().GetResult();
        var outcome = new WriteResult { Succeeded = result.Succeeded, Operation = op };
        foreach (FileOperationItem item in result.Items)
        {
            long bytes = item.IsDirectory ? 0 : totalBytes;
            outcome.Items.Add(new WriteItem(item.Source, null, item.IsDirectory, permanent ? "permanent" : "recycle", bytes, false));
            outcome.Bytes += bytes;
        }
        outcome.Errors.AddRange(result.Errors);
        return Complete(outcome, audit);
    }

    // ---- approval queue ---------------------------------------------------------------------------------

    static WriteResult QueueApproval(
        WriteResult plan,
        string tool,
        string operation,
        McpToolContext context,
        McpToolAuditInfo audit,
        List<string> paths,
        List<string>? sources,
        string? destination,
        bool permanent,
        bool confirm,
        string? conflict)
    {
        DateTime now = DateTime.UtcNow;
        var service = new AgentApprovalService(context.Options.ApprovalPath);
        AgentApprovalEnqueueResult queued = service.Add(new AgentApprovalRequest
        {
            Tool = tool,
            Operation = operation,
            Client = context.Session.EffectiveClient,
            ClientVersion = context.Session.ClientVersion,
            ParentProcess = context.Session.ParentProcessName,
            SessionId = context.Session.SessionId,
            ProcessId = context.Session.ProcessId,
            CreatedUtc = now,
            ExpiresUtc = now + AgentApprovalService.Lifetime,
            Paths = [.. paths],
            Sources = sources is null ? [] : [.. sources],
            Destination = destination,
            Permanent = permanent,
            Confirm = confirm,
            Conflict = conflict,
            Message = Awaf.Core.Loc.T("高风险操作需要本机人工审批。"),
        }, now);

        plan.Succeeded = false;
        plan.DryRun = false;
        plan.Blocked = true;
        plan.ApprovalRequired = true;
        plan.Bytes = 0;
        plan.Errors.Clear();
        if (!queued.Queued || queued.Approval is null)
        {
            string error = string.IsNullOrWhiteSpace(queued.Error) ? Awaf.Core.Loc.T("无法创建人工审批请求。") : queued.Error;
            plan.ApprovalId = null;
            plan.ApprovalMessage = error;
            plan.Errors.Add(Awaf.Core.Loc.T("无法创建人工审批请求：") + error);
            audit.Count = plan.Items.Count;
            return plan;
        }

        plan.ApprovalId = queued.Approval.Id;
        plan.ApprovalMessage = Awaf.Core.Loc.T("此操作需要本机人工审批，尚未执行。请在 Awaf 设置 → AI 集成与 MCP → 待审批的高风险操作中批准或拒绝。");
        plan.Errors.Add(Awaf.Core.Loc.T($"已进入人工审批队列（approvalId: {queued.Approval.Id}），等待本机用户批准后执行。"));
        audit.Count = plan.Items.Count;
        return plan;
    }

    // ---- helpers -------------------------------------------------------------------------------------

    static long SafeFileSize(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch
        {
            return 0;
        }
    }

    static WriteResult Failure(string operation, string error, bool blocked, bool dryRun)
    {
        var result = new WriteResult { Succeeded = false, Blocked = blocked, DryRun = dryRun, Operation = operation };
        result.Errors.Add(error);
        return result;
    }

    static (string Text, bool IsError) Complete(WriteResult result, McpToolAuditInfo audit)
    {
        audit.DryRun = result.DryRun;
        audit.Blocked = result.Blocked;
        audit.Count = result.Items.Count;
        audit.Bytes = result.Bytes;
        audit.Error = result.Errors.Count > 0 ? AgentLedger.ShortError(result.Errors[0]) : null;
        return (Serialize(result), !result.Succeeded);
    }

    static string Serialize(WriteResult result)
    {
        using var stream = new MemoryStream(512);
        using (var w = new Utf8JsonWriter(stream, s_writerOptions))
        {
            w.WriteStartObject();
            w.WriteBoolean("succeeded", result.Succeeded);
            w.WriteBoolean("dry_run", result.DryRun);
            w.WriteString("operation", result.Operation);
            w.WriteBoolean("blocked", result.Blocked);
            w.WriteStartArray("items");
            foreach (WriteItem item in result.Items)
            {
                w.WriteStartObject();
                w.WriteString("path", item.Path);
                if (item.Destination is null) w.WriteNull("destination");
                else w.WriteString("destination", item.Destination);
                w.WriteBoolean("isDirectory", item.IsDirectory);
                w.WriteString("action", item.Action);
                w.WriteNumber("bytes", item.Bytes);
                w.WriteBoolean("overwritten", item.Overwritten);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("errors");
            foreach (string error in result.Errors) w.WriteStringValue(error);
            w.WriteEndArray();
            w.WriteNumber("skipped", result.Skipped);
            w.WriteNumber("bytes", result.Bytes);
            w.WriteNumber("overwritten", result.Items.Count(i => i.Overwritten));
            if (result.ApprovalRequired)
            {
                w.WriteBoolean("approvalRequired", true);
                w.WriteBoolean("executed", false);
                if (result.ApprovalId is null) w.WriteNull("approvalId");
                else w.WriteString("approvalId", result.ApprovalId);
                w.WriteString("message", result.ApprovalMessage ?? "");
            }
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    static string RequireString(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            throw new ToolArgumentException(Awaf.Core.Loc.T($"缺少参数 {name}。"));
        if (value.ValueKind != JsonValueKind.String)
            throw new ToolArgumentException(Awaf.Core.Loc.T($"参数 {name} 必须是字符串。"));
        return value.GetString() ?? "";
    }

    static string? OptionalString(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.String)
            throw new ToolArgumentException(Awaf.Core.Loc.T($"参数 {name} 必须是字符串。"));
        return value.GetString();
    }

    static bool? OptionalBool(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new ToolArgumentException(Awaf.Core.Loc.T($"参数 {name} 必须是布尔值。"));
        return value.GetBoolean();
    }

    static List<string> RequireStringArray(JsonElement args, string name, int maxItems)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            throw new ToolArgumentException(Awaf.Core.Loc.T($"缺少参数 {name}。"));
        if (value.ValueKind != JsonValueKind.Array)
            throw new ToolArgumentException(Awaf.Core.Loc.T($"参数 {name} 必须是字符串数组。"));
        var list = new List<string>();
        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
                throw new ToolArgumentException(Awaf.Core.Loc.T($"参数 {name} 必须是字符串数组。"));
            string text = item.GetString() ?? "";
            if (string.IsNullOrWhiteSpace(text))
                throw new ToolArgumentException(Awaf.Core.Loc.T($"参数 {name} 不能包含空路径。"));
            list.Add(text);
            if (list.Count > maxItems)
                throw new ToolArgumentException(Awaf.Core.Loc.T($"参数 {name} 最多支持 {maxItems} 项。"));
        }
        if (list.Count == 0)
            throw new ToolArgumentException(Awaf.Core.Loc.T($"参数 {name} 不能为空。"));
        return list;
    }

    static string? TryGetString(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    static IEnumerable<string>? TryGetStringArray(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Array)
            return null;
        var list = new List<string>();
        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                string? text = item.GetString();
                if (!string.IsNullOrWhiteSpace(text)) list.Add(text);
            }
        }
        return list;
    }
}
