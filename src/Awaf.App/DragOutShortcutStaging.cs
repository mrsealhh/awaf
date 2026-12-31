using Awaf.Core;

namespace Awaf.App;

/// <summary>
/// Temporary shortcut files created for external Alt+drag (shortcut) drags.
/// Windows Explorer only accepts CF_HDROP moves/copies from an external source; it rejects
/// DROPEFFECT_LINK for raw external CF_HDROP data. Dragging real temporary .lnk files instead
/// makes Explorer/Desktop copy those shortcut files into the target folder naturally, producing
/// a real Windows shortcut to the original item without touching the source file or folder.
/// </summary>
internal sealed record StagedShortcutSet(string Directory, string[] Paths, string[] Sources);

internal static class DragOutShortcutStaging
{
    internal const int DefaultCleanupDelayMs = 45_000;
    static readonly TimeSpan s_staleAge = TimeSpan.FromMinutes(10);

    internal static string ResolveBaseDirectory() => Path.Combine(Path.GetTempPath(), "Awaf", "drag-out");

    /// <summary>
    /// Creates real .lnk files in a fresh staging directory for each usable source path.
    /// Returns false with a user-facing error when no shortcut could be created.
    /// </summary>
    internal static bool TryStage(
        IReadOnlyList<string> sourcePaths,
        out StagedShortcutSet staged,
        out string? error,
        string? baseDirectory = null)
    {
        staged = null!;
        error = null;
        if (sourcePaths is null || sourcePaths.Count == 0)
        {
            error = Awaf.Core.Loc.T("没有可创建快捷方式的真实项目");
            return false;
        }
        string baseDir = string.IsNullOrWhiteSpace(baseDirectory) ? ResolveBaseDirectory() : baseDirectory!;
        try
        {
            SweepStale(baseDir);
            string stageDir = Path.Combine(baseDir, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stageDir);
            var createdPaths = new List<string>();
            var createdSources = new List<string>();
            string? firstError = null;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string source in sourcePaths)
            {
                if (string.IsNullOrWhiteSpace(source) || !seen.Add(source)) continue;
                bool isDirectory = Directory.Exists(source);
                if (!isDirectory && !File.Exists(source))
                {
                    firstError ??= Awaf.Core.Loc.T($"找不到“{Path.GetFileName(source)}”");
                    continue;
                }
                string shortcutPath = AwafStore.ReserveShortcutPath(stageDir, source, isDirectory);
                if (ShortcutService.TryCreateShortcut(source, shortcutPath, out string? createError))
                {
                    createdPaths.Add(shortcutPath);
                    createdSources.Add(source);
                }
                else
                {
                    firstError ??= createError ?? Awaf.Core.Loc.T($"无法创建“{Path.GetFileName(source)}”的快捷方式");
                }
            }
            if (createdPaths.Count == 0)
            {
                TryDeleteDirectory(stageDir);
                error = firstError ?? Awaf.Core.Loc.T("没有可创建快捷方式的真实项目");
                return false;
            }
            staged = new StagedShortcutSet(stageDir, createdPaths.ToArray(), createdSources.ToArray());
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>Schedules staged shortcut cleanup; callers may pass 0 to clean synchronously (tests).</summary>
    internal static void ScheduleCleanup(StagedShortcutSet staged, int delayMs = DefaultCleanupDelayMs)
    {
        if (staged is null || staged.Paths.Length == 0) return;
        if (delayMs <= 0)
        {
            Cleanup(staged);
            return;
        }
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(delayMs).ConfigureAwait(false); } catch { }
            Cleanup(staged);
        });
    }

    /// <summary>Deletes staged shortcuts and their unique directory; best-effort and never throws.</summary>
    internal static void Cleanup(StagedShortcutSet staged)
    {
        if (staged is null) return;
        foreach (string path in staged.Paths)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // A drop copy may still be reading the shortcut; the stale sweep catches leftovers later.
            }
        }
        TryDeleteDirectory(staged.Directory);
    }

    /// <summary>Removes abandoned staging directories older than a bounded age; safe to call often.</summary>
    internal static void SweepStale(string? baseDirectory = null, TimeSpan? maxAge = null)
    {
        string baseDir = string.IsNullOrWhiteSpace(baseDirectory) ? ResolveBaseDirectory() : baseDirectory!;
        try
        {
            if (!Directory.Exists(baseDir)) return;
            DateTime cutoff = DateTime.UtcNow - (maxAge ?? s_staleAge);
            foreach (string dir in Directory.EnumerateDirectories(baseDir))
            {
                try
                {
                    if (Directory.GetLastWriteTimeUtc(dir) < cutoff) TryDeleteDirectory(dir);
                }
                catch { }
            }
        }
        catch { }
    }

    static void TryDeleteDirectory(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch { }
    }
}
