using Awaf.Core;

namespace Awaf.App;

/// <summary>
/// Explorer-style "Paste shortcut": creates real Windows .lnk files in a destination folder for the paths
/// currently held on <see cref="Clipboard"/> (copy or cut both keep the clipboard intact, matching Explorer).
/// </summary>
public sealed partial class AwafStore
{
    /// <summary>True when the clipboard contains at least one path that could become a shortcut.</summary>
    public bool CanPasteShortcut => _clipboard is { Paths.Count: > 0 };

    /// <summary>Creates shortcuts for the clipboard items in the current real folder (background menu / palette).</summary>
    public Task<bool> PasteShortcutsHereAsync() => PasteShortcutsIntoFolderAsync(CurrentFolder);

    /// <summary>
    /// Creates .lnk shortcuts for the clipboard items inside <paramref name="destinationFolder"/>.
    /// Virtual/missing targets and drive roots are skipped; collisions get a " (2)" suffix and never overwrite.
    /// </summary>
    public async Task<bool> PasteShortcutsIntoFolderAsync(string destinationFolder)
    {
        if (_disposed) return false;
        if (!OperatingSystem.IsWindows())
        {
            Notify(Awaf.Core.Loc.T("当前系统不支持创建 Windows 快捷方式。"), NoticeKind.Info);
            return false;
        }
        var clip = _clipboard;
        if (clip is null || clip.Paths.Count == 0)
        {
            Notify(Awaf.Core.Loc.T("剪贴板为空，请先复制或剪切文件。"), NoticeKind.Info);
            return false;
        }
        if (string.IsNullOrWhiteSpace(destinationFolder) || IsVirtualLocation(destinationFolder) || !Directory.Exists(destinationFolder))
        {
            Notify(Awaf.Core.Loc.T("目标文件夹不存在或不可用，无法创建快捷方式。"), NoticeKind.Info);
            return false;
        }
        string dest;
        try { dest = PathUtil.NormalizeOrThrow(destinationFolder); }
        catch
        {
            Notify(Awaf.Core.Loc.T("目标文件夹无效，无法创建快捷方式。"), NoticeKind.Info);
            return false;
        }
        if (!ProbeFolderWritable(dest))
        {
            Notify(Awaf.Core.Loc.T("目标文件夹不可写，无法创建快捷方式。"), NoticeKind.Error);
            return false;
        }

        int skipped = 0;
        int createdCount = 0;
        string? firstCreated = null;
        var created = new List<string>();
        string? firstError = null;
        var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string raw in clip.Paths)
        {
            if (string.IsNullOrWhiteSpace(raw) || IsVirtualLocation(raw) || PathUtil.IsDriveRoot(raw))
            {
                skipped++;
                continue;
            }
            if (!PathUtil.TryNormalize(raw, null, out string target, out _))
            {
                skipped++;
                continue;
            }
            bool isDirectory = Directory.Exists(target);
            if (!isDirectory && !File.Exists(target))
            {
                skipped++;
                continue;
            }
            if (!seenTargets.Add(target))
            {
                skipped++;
                continue;
            }
            try
            {
                string shortcutPath = ReserveShortcutPath(dest, target, isDirectory);
                if (ShortcutService.TryCreateShortcut(target, shortcutPath, out string? error))
                {
                    created.Add(shortcutPath);
                    createdCount++;
                    if (firstCreated is null) firstCreated = shortcutPath;
                }
                else
                {
                    firstError ??= error ?? Awaf.Core.Loc.T("未知错误");
                }
            }
            catch (Exception ex)
            {
                firstError ??= ex.Message;
            }
        }

        if (createdCount == 0)
        {
            if (firstError is not null) Notify(Awaf.Core.Loc.T("创建快捷方式失败：") + firstError, NoticeKind.Error);
            else Notify(Awaf.Core.Loc.T("没有可在当前系统创建快捷方式的真实项目。"), NoticeKind.Info);
            return false;
        }

        InvalidateListingCacheForFolder(dest);
        await AfterDropRefreshAsync(firstCreated, dest, TabIndexForFolder(dest), copy: true, Array.Empty<string>()).ConfigureAwait(true);

        string extra = skipped > 0 ? Awaf.Core.Loc.T($"，已跳过 {skipped} 项") : "";
        if (firstError is not null)
            Notify(Awaf.Core.Loc.T($"已创建 {createdCount} 个快捷方式{extra}，部分失败：{firstError}"), NoticeKind.Warning);
        else
            Notify(Awaf.Core.Loc.T($"已创建 {createdCount} 个快捷方式{extra}"), NoticeKind.Success);
        return true;
    }

    /// <summary>
    /// Reserves a unique, non-overwriting shortcut path inside <paramref name="destinationFolder"/> using
    /// Explorer's "name - 快捷方式.lnk" pattern and a " (2)" suffix on conflicts. Shared by Paste shortcut and
    /// Alt+drag shortcut drops.
    /// </summary>
    internal static string ReserveShortcutPath(string destinationFolder, string targetPath, bool isDirectory)
    {
        string name = isDirectory
            ? Path.GetFileName(Path.TrimEndingDirectorySeparator(targetPath))
            : Path.GetFileName(targetPath);
        if (string.IsNullOrWhiteSpace(name)) name = Awaf.Core.Loc.T("快捷方式");
        string stem = name + Awaf.Core.Loc.T(" - 快捷方式");
        string candidate = Path.Combine(destinationFolder, stem + ".lnk");
        int suffix = 2;
        while (File.Exists(candidate) || Directory.Exists(candidate))
        {
            candidate = Path.Combine(destinationFolder, $"{stem} ({suffix}).lnk");
            suffix++;
        }
        return candidate;
    }
}
