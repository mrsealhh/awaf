using System.Diagnostics;

namespace Awaf.Core;

/// <summary>
/// Self-update application helper. The downloaded new executable is started with
/// <c>--apply-update &lt;oldPid&gt; &lt;targetPath&gt;</c>; it waits for the old process to exit, backs up
/// and replaces the target, launches it, and rolls back if the new process exits immediately.
/// </summary>
public static class UpdateInstaller
{
    public const string ApplyArgument = "--apply-update";

    public static string UpdateDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Awaf", "updates");

    public static string LogFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Awaf", "update.log");

    public static string? ResolveSelfUpdateTarget()
    {
        if (!OperatingSystem.IsWindows()) return null;
        string? path = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        if (path.Contains(@"\bin\Debug\", StringComparison.OrdinalIgnoreCase) ||
            path.Contains(@"\bin\Release\", StringComparison.OrdinalIgnoreCase))
            return null; // development / dotnet-run builds must never replace themselves
        string ext = Path.GetExtension(path);
        if (!ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        if (!Path.GetFileNameWithoutExtension(path).Equals("Awaf", StringComparison.OrdinalIgnoreCase)) return null;
        return Path.GetFullPath(path);
    }

    static void Log(string message)
    {
        try
        {
            string? dir = Path.GetDirectoryName(LogFile);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.AppendAllText(LogFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch { }
    }

    /// <summary>Entry point for <c>Awaf.exe --apply-update &lt;pid&gt; &lt;target&gt;</c>.</summary>
    public static int RunApplyUpdate(string pidText, string targetPath)
    {
        if (!int.TryParse(pidText, out int oldPid) || oldPid <= 0) { Log("apply: invalid pid " + pidText); return 2; }
        string helperPath;
        try { helperPath = Path.GetFullPath(Environment.ProcessPath ?? throw new InvalidOperationException("No process path.")); }
        catch (Exception ex) { Log("apply: no helper path: " + ex.Message); return 2; }
        targetPath = Path.GetFullPath(targetPath);
        string backupPath = targetPath + ".awaf-backup";
        Log($"apply: start helper={helperPath} target={targetPath} oldPid={oldPid}");

        // 1. Wait for the old instance to release the executable.
        try
        {
            using var oldProcess = Process.GetProcessById(oldPid);
            if (!oldProcess.WaitForExit(20000))
            {
                Log("apply: old process did not exit within 20s; aborting");
                Relaunch(targetPath);
                return 1;
            }
        }
        catch (ArgumentException)
        {
            // Already exited.
        }
        catch (Exception ex)
        {
            Log("apply: waiting for old process failed: " + ex.Message);
        }

        // 2. Backup + replace + hash verification.
        try
        {
            ReplaceExecutable(helperPath, targetPath, backupPath);
        }
        catch (Exception ex)
        {
            Log("apply: replace failed: " + ex.Message);
            TryRestoreBackup(backupPath, targetPath);
            Relaunch(targetPath);
            return 1;
        }

        // 3. Launch the new version and make sure it stays alive for a short grace period.
        try
        {
            var started = Process.Start(new ProcessStartInfo(targetPath)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(targetPath) ?? "",
            });
            if (started is null) throw new InvalidOperationException("Unable to start updated executable.");
            bool exitedEarly = started.WaitForExit(2500);
            if (exitedEarly && started.ExitCode != 0)
            {
                Log($"apply: new process exited early with code {started.ExitCode}; rolling back");
                TryRestoreBackup(backupPath, targetPath);
                Relaunch(targetPath);
                return 1;
            }
            try { if (File.Exists(backupPath)) File.Delete(backupPath); } catch { }
            Log("apply: success");
            return 0;
        }
        catch (Exception ex)
        {
            Log("apply: launching new version failed: " + ex.Message);
            TryRestoreBackup(backupPath, targetPath);
            Relaunch(targetPath);
            return 1;
        }
    }

    /// <summary>
    /// Copies the current target to <paramref name="backupPath"/>, stages the helper next to the target and swaps it
    /// into place with retries (antivirus / indexer handles may hold the old file briefly). Verifies SHA-256.
    /// </summary>
    public static bool ReplaceExecutable(string helperPath, string targetPath, string backupPath)
    {
        helperPath = Path.GetFullPath(helperPath);
        targetPath = Path.GetFullPath(targetPath);
        backupPath = Path.GetFullPath(backupPath);
        if (string.Equals(helperPath, targetPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Helper and target are the same file.");
        if (!File.Exists(helperPath)) throw new FileNotFoundException("Update helper not found.", helperPath);
        if (!File.Exists(targetPath)) throw new FileNotFoundException("Installed executable not found.", targetPath);

        string staged = targetPath + ".awaf-new";
        File.Copy(targetPath, backupPath, overwrite: true);
        try
        {
            File.Copy(helperPath, staged, overwrite: true);
            try { File.SetAttributes(targetPath, FileAttributes.Normal); } catch { }
            Exception? last = null;
            for (int attempt = 0; attempt < 16; attempt++)
            {
                try
                {
                    File.Move(staged, targetPath, overwrite: true);
                    last = null;
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    last = ex;
                    Thread.Sleep(250);
                }
            }
            if (last is not null) throw last;
            string expected = UpdateService.ComputeFileSha256(helperPath);
            string actual = UpdateService.ComputeFileSha256(targetPath);
            if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Updated executable fingerprint mismatch.");
            return true;
        }
        catch
        {
            try { if (File.Exists(staged)) File.Delete(staged); } catch { }
            TryRestoreBackup(backupPath, targetPath);
            throw;
        }
    }

    public static void TryRestoreBackup(string backupPath, string targetPath)
    {
        try
        {
            if (!File.Exists(backupPath)) return;
            try { if (File.Exists(targetPath)) File.SetAttributes(targetPath, FileAttributes.Normal); } catch { }
            File.Copy(backupPath, targetPath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log("restore: " + ex.Message);
        }
    }

    static void Relaunch(string targetPath)
    {
        try
        {
            if (File.Exists(targetPath))
                Process.Start(new ProcessStartInfo(targetPath)
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(targetPath) ?? "",
                });
        }
        catch (Exception ex)
        {
            Log("relaunch: " + ex.Message);
        }
    }
}
