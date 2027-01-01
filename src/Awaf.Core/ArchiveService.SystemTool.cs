using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Awaf.Core;

/// <summary>
/// Best-effort read-only support for 7z / RAR through the system bsdtar
/// (%SystemRoot%\System32\tar.exe on Windows). No shell is used, arguments are passed via
/// ArgumentList, stdout/stderr are capped, every process has a bounded timeout and stdin is closed
/// immediately so password prompts fail fast instead of hanging. Whole-archive extraction/list on
/// these formats remains out of scope; single entries are streamed to stdout and written via a
/// ".part" temp file with the same path validation and size caps as ZIP/TAR extraction.
/// </summary>
public static partial class ArchiveService
{
    public static string SystemArchiveUnsupportedMessage => Awaf.Core.Loc.T("系统不支持读取 7z/RAR 或归档损坏");
    public const int SystemToolTimeoutMs = 20000;
    public const int SystemToolMaxStdoutBytes = 32 * 1024 * 1024;
    public const int SystemToolMaxStderrBytes = 256 * 1024;

    /// <summary>True for 7z / RAR filenames handled through the system bsdtar tool.</summary>
    public static bool IsSystemArchiveName(string? pathOrName)
    {
        if (string.IsNullOrWhiteSpace(pathOrName)) return false;
        string name = pathOrName.Trim();
        try { name = Path.GetFileName(name); } catch { }
        return name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".rar", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool TryGetSystemTarPath(out string path)
    {
        path = "";
        if (!OperatingSystem.IsWindows()) return false;
        string systemDirectory;
        try { systemDirectory = Environment.SystemDirectory; }
        catch { systemDirectory = ""; }
        if (string.IsNullOrWhiteSpace(systemDirectory)) return false;
        string candidate = Path.Combine(systemDirectory, "tar.exe");
        if (!Path.IsPathFullyQualified(candidate) || !File.Exists(candidate)) return false;
        path = candidate;
        return true;
    }

    internal static ArchiveFormat? DetectSystemArchiveFormatByExtension(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string name = path.Trim();
        try { name = Path.GetFileName(name); } catch { }
        if (name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)) return ArchiveFormat.SevenZip;
        if (name.EndsWith(".rar", StringComparison.OrdinalIgnoreCase)) return ArchiveFormat.Rar;
        return null;
    }

    internal static ArchiveListResult ListSystemArchive(string archivePath, int limit, int maxEntries, CancellationToken ct)
    {
        string rawPath = archivePath ?? "";
        if (string.IsNullOrWhiteSpace(rawPath)) return ListFailure(rawPath, Awaf.Core.Loc.T("未指定要查看的压缩包。"));
        string archiveFull;
        try { archiveFull = PathUtil.NormalizeOrThrow(rawPath); }
        catch (Exception ex) { return ListFailure(rawPath, Awaf.Core.Loc.T("压缩包路径无效：") + ex.Message); }
        ArchiveFormat format = DetectSystemArchiveFormatByExtension(archiveFull) ?? ArchiveFormat.SevenZip;
        if (Directory.Exists(archiveFull))
            return ListFailure(archiveFull, Awaf.Core.Loc.T($"路径“{Path.GetFileName(archiveFull)}”是文件夹，不是压缩包。"), format);
        long archiveLength;
        try
        {
            var info = new FileInfo(archiveFull);
            if (!info.Exists) return ListFailure(archiveFull, Awaf.Core.Loc.T($"找不到压缩包“{Path.GetFileName(archiveFull)}”。"), format);
            archiveLength = info.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return ListFailure(archiveFull, Awaf.Core.Loc.T("无法读取压缩包：") + FriendlyError(ex), format);
        }
        if (archiveLength > MaxListArchiveBytes)
            return ListFailure(archiveFull, Awaf.Core.Loc.T($"压缩包文件过大（{Formatting.Size(archiveLength)}），超过列出上限（{Formatting.Size(MaxListArchiveBytes)}）。"), format);
        if (!TryGetSystemTarPath(out string tarPath))
            return ListFailure(archiveFull, SystemArchiveUnsupportedMessage + Awaf.Core.Loc.T("：未找到系统 tar.exe。"), format);

        ct.ThrowIfCancellationRequested();
        ProcessRunResult namesRun;
        try
        {
            namesRun = RunSystemTar(tarPath, ["-tf", archiveFull], SystemToolMaxStdoutBytes, null, SystemToolTimeoutMs, ct);
        }
        catch (OperationCanceledException) { throw; }
        if (!namesRun.Succeeded)
        {
            string detail = namesRun.Timeout
                ? Awaf.Core.Loc.T("读取超时。")
                : namesRun.TooLarge
                    ? Awaf.Core.Loc.T($"列表输出超过 {Formatting.Size(SystemToolMaxStdoutBytes)} 上限。")
                    : namesRun.StartError is not null
                        ? Awaf.Core.Loc.T("无法启动系统 tar.exe：") + namesRun.StartError
                        : FirstLine(namesRun.Stderr);
            string failureMessage = SystemArchiveUnsupportedMessage + "。" + (detail.Length > 0 ? "（" + detail + "）" : "");
            return ListFailure(archiveFull, failureMessage, format);
        }

        string text = DecodeConsoleText(namesRun.Stdout ?? []);
        string[] rawLines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var names = new List<string>(rawLines.Length);
        foreach (string line in rawLines) if (line.Length > 0) names.Add(line);
        if (names.Count == 0)
            return new ArchiveListResult(true, archiveFull, format, Awaf.Core.Loc.T("共 0 个条目（0 个文件，0 个文件夹）。"), [], 0, 0, 0, 0, archiveLength, false, null);
        if (names.Count > maxEntries)
            return ListFailure(archiveFull, Awaf.Core.Loc.T($"压缩包包含 {names.Count} 个条目，超过列出上限 {maxEntries}。"), format);

        string[] verboseLines = [];
        try
        {
            var verboseRun = RunSystemTar(tarPath, ["-tvf", archiveFull], SystemToolMaxStdoutBytes, null, SystemToolTimeoutMs, ct);
            if (verboseRun.Succeeded)
            {
                string verboseText = DecodeConsoleText(verboseRun.Stdout ?? []);
                verboseLines = verboseText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Where(l => l.Length > 0).ToArray();
            }
        }
        catch (OperationCanceledException) { throw; }

        bool verboseAligned = verboseLines.Length == names.Count;
        var entries = new List<ArchiveEntryInfo>(Math.Min(limit, names.Count));
        int total = 0, files = 0, dirs = 0;
        long uncompressed = 0;
        bool truncated = false;
        for (int index = 0; index < names.Count; index++)
        {
            ct.ThrowIfCancellationRequested();
            string raw = names[index];
            string[] verboseTokens = [];
            if (verboseAligned) verboseTokens = verboseLines[index].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            string mode = verboseTokens.Length > 0 ? verboseTokens[0] : "";
            bool nameIsDir = raw.EndsWith('/') || raw.EndsWith('\\');
            bool isDir = nameIsDir || mode.StartsWith('d');
            bool special = mode.Length > 0 && mode[0] is 'l' or 'h' or 'c' or 'b' or 'p' or 's';
            long size = 0;
            if (!isDir && verboseTokens.Length > 4)
            {
                if (long.TryParse(verboseTokens[4], NumberStyles.None, CultureInfo.InvariantCulture, out long parsed) && parsed > 0)
                    size = parsed;
            }
            bool safe = IsSafeListEntryName(raw);
            total++;
            if (isDir) dirs++; else files++;
            uncompressed = SaturatingAdd(uncompressed, size);
            if (entries.Count < limit)
                entries.Add(new ArchiveEntryInfo(raw, isDir, size, 0, Unsafe: !safe, Special: special));
            else
                truncated = true;
        }
        string message = Awaf.Core.Loc.T($"共 {total} 个条目（{files} 个文件，{dirs} 个文件夹）。");
        return new ArchiveListResult(true, archiveFull, format, message, entries, total, files, dirs,
            uncompressed, archiveLength, truncated, null);
    }

    internal static ArchiveEntryExtractResult ExtractSystemArchiveEntry(
        string archiveFull,
        string entryPath,
        string destination,
        long maxBytes,
        CancellationToken ct)
    {
        if (!TryGetSystemTarPath(out string tarPath))
            return EntryFailure(archiveFull, entryPath, destination, SystemArchiveUnsupportedMessage + Awaf.Core.Loc.T("：未找到系统 tar.exe。"));
        if (entryPath.IndexOfAny(['*', '?', '[', ']']) >= 0)
            return EntryFailure(archiveFull, entryPath, destination, SystemArchiveUnsupportedMessage + Awaf.Core.Loc.T("：条目名称包含不支持的字符。"));
        string? parent = Path.GetDirectoryName(destination);
        if (string.IsNullOrEmpty(parent))
            return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T("提取目标路径无效。"));
        string tempPath = Path.Combine(parent, ".awaf-entry-" + Guid.NewGuid().ToString("N") + ".part");
        long written = 0;
        try
        {
            ct.ThrowIfCancellationRequested();
            if (!Directory.Exists(parent)) Directory.CreateDirectory(parent);
            ProcessRunResult run;
            using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.SequentialScan))
            {
                run = RunSystemTar(tarPath, ["-xOf", archiveFull, entryPath], maxBytes, output, SystemToolTimeoutMs, ct);
                written = run.StdoutBytes;
            }
            if (run.Timeout)
                return EntryFailure(archiveFull, entryPath, destination, SystemArchiveUnsupportedMessage + Awaf.Core.Loc.T("（读取超时）。"));
            if (run.TooLarge)
                return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T($"条目“{entryPath}”超过大小上限（{Formatting.Size(maxBytes)}）。"));
            if (run.StartError is not null)
                return EntryFailure(archiveFull, entryPath, destination, SystemArchiveUnsupportedMessage + Awaf.Core.Loc.T("：无法启动系统 tar.exe。"));
            if (run.ExitCode != 0)
            {
                bool notFound = run.Stderr.Contains("not found", StringComparison.OrdinalIgnoreCase);
                if (notFound) return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T($"归档中找不到条目“{entryPath}”。"), notFound: true);
                string detail = FirstLine(run.Stderr);
                string message = SystemArchiveUnsupportedMessage + Awaf.Core.Loc.T("，或归档已加密。") + (detail.Length > 0 ? "（" + detail + "）" : "");
                return EntryFailure(archiveFull, entryPath, destination, message);
            }
            ct.ThrowIfCancellationRequested();
            if (File.Exists(destination))
            {
                try { File.SetAttributes(destination, FileAttributes.Normal); } catch { }
            }
            File.Move(tempPath, destination, overwrite: true);
            tempPath = "";
            return new ArchiveEntryExtractResult(true, archiveFull, entryPath, destination, written, Awaf.Core.Loc.T($"已提取“{entryPath}”。"));
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T("提取条目失败：") + FriendlyError(ex));
        }
        finally
        {
            if (tempPath.Length > 0) TryDeleteFile(tempPath);
        }
    }

    static ProcessRunResult RunSystemTar(string tarPath, string[] arguments, long maxStdoutBytes, Stream? stdoutSink, int timeoutMs, CancellationToken ct)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = tarPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
                return new ProcessRunResult(-1, false, false, 0, null, "", Awaf.Core.Loc.T("无法启动系统 tar.exe"));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new ProcessRunResult(-1, false, false, 0, null, "", ex.Message);
        }

        try { process.StandardInput.Close(); } catch { /* stdin closed so passphrase prompts fail instead of hanging */ }
        var outState = new StreamReadState();
        var errState = new StreamReadState();
        Task outTask = Task.Run(() => ReadBounded(process.StandardOutput.BaseStream, maxStdoutBytes, stdoutSink, outState, ct), CancellationToken.None);
        Task errTask = Task.Run(() => ReadBounded(process.StandardError.BaseStream, SystemToolMaxStderrBytes, null, errState, ct), CancellationToken.None);
        var clock = Stopwatch.StartNew();
        bool timeout = false;
        bool tooLarge = false;
        bool canceled = false;
        try
        {
            while (true)
            {
                if (ct.IsCancellationRequested) { canceled = true; KillProcess(process); break; }
                if (outState.Overflow || errState.Overflow)
                {
                    tooLarge = outState.Overflow;
                    if (!tooLarge) errState.Overflow = false;
                    KillProcess(process);
                    break;
                }
                if (process.WaitForExit(25)) break;
                if (clock.ElapsedMilliseconds >= timeoutMs)
                {
                    timeout = true;
                    KillProcess(process);
                    break;
                }
            }
            try { if (!process.HasExited) process.WaitForExit(2000); } catch { }
            try { Task.WaitAll([outTask, errTask], 2000, CancellationToken.None); } catch { }
        }
        finally
        {
            KillProcess(process);
        }
        if (canceled || ct.IsCancellationRequested) throw new OperationCanceledException(ct);
        int exitCode = -1;
        try { exitCode = process.HasExited ? process.ExitCode : -1; } catch { }
        string stderr = errState.Overflow ? "" : DecodeConsoleText(errState.Data ?? []);
        bool overflow = outState.Overflow || errState.Overflow;
        return new ProcessRunResult(exitCode, timeout, tooLarge || overflow, outState.Count, outState.Overflow ? null : outState.Data, stderr, null);
    }

    static void ReadBounded(Stream input, long maxBytes, Stream? sink, StreamReadState state, CancellationToken ct)
    {
        byte[] buffer = new byte[64 * 1024];
        MemoryStream? memory = sink is null ? new MemoryStream() : null;
        long total = 0;
        try
        {
            while (true)
            {
                if (ct.IsCancellationRequested) break;
                int read = input.Read(buffer, 0, buffer.Length);
                if (read <= 0) break;
                total += read;
                if (total > maxBytes)
                {
                    state.Overflow = true;
                    break;
                }
                if (sink is not null) sink.Write(buffer, 0, read);
                else memory!.Write(buffer, 0, read);
            }
        }
        catch
        {
            // Closed pipes after kill/timeout are expected and handled by the caller.
        }
        finally
        {
            state.Count = total;
            if (memory is not null && !state.Overflow) state.Data = memory.ToArray();
        }
    }

    sealed class StreamReadState
    {
        public volatile bool Overflow;
        public long Count;
        public byte[]? Data;
    }

    sealed record ProcessRunResult(
        int ExitCode,
        bool Timeout,
        bool TooLarge,
        long StdoutBytes,
        byte[]? Stdout,
        string Stderr,
        string? StartError)
    {
        public bool Succeeded => StartError is null && !Timeout && !TooLarge && ExitCode == 0;
    }

    static void KillProcess(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Best-effort process cleanup.
        }
    }

    static string FirstLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        string trimmed = text.Trim();
        int newline = trimmed.IndexOf('\n');
        if (newline >= 0) trimmed = trimmed[..newline].Trim();
        return trimmed.Length > 160 ? trimmed[..160] : trimmed;
    }

    static string DecodeConsoleText(byte[] bytes)
    {
        if (bytes.Length == 0) return "";
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    int length = MultiByteToWideChar(0, 0, bytes, bytes.Length, null, 0);
                    if (length > 0)
                    {
                        char[] chars = new char[length];
                        int written = MultiByteToWideChar(0, 0, bytes, bytes.Length, chars, chars.Length);
                        if (written > 0) return new string(chars, 0, written);
                    }
                }
                catch
                {
                    // Fall through to Latin-1 below.
                }
            }
            return Encoding.Latin1.GetString(bytes);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern int MultiByteToWideChar(uint codePage, uint flags, byte[] multiByteStr, int cbMultiByte, [Out] char[]? wideCharStr, int cchWideChar);
}
