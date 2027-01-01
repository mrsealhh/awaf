using System.Globalization;
using Awaf.Core;
using AwAUI.Platform;

namespace Awaf.App;

/// <summary>One created Windows shortcut (.lnk) tracked by undo/redo for an Alt+drag drop.</summary>
internal sealed record ShortcutDropItem(string Source, string Destination);

/// <summary>
/// Alt+drag shortcut drop execution (internal folder/tab/background/column targets): creates real Windows
/// .lnk files with <see cref="ShortcutService"/> through the operation queue, unique non-overwriting names
/// shared with Paste shortcut, refresh/selection and an undo entry that removes the created shortcuts and
/// recreates them on redo. Virtual/missing sources, drive roots and self/descendant folder targets are rejected
/// before anything is queued by <see cref="AwafStore.ValidateDropTarget"/>.
/// </summary>
public sealed partial class AwafStore
{
    async Task<OperationOutcome> RunShortcutDropAsync(
        string[] sources, string dest, int targetTabIndex, TaskState task, CancellationToken ct, IProgress<FileOperationProgress> progress)
    {
        if (_disposed) return OperationOutcome.Failure(Awaf.Core.Loc.T("应用正在关闭。"), [Awaf.Core.Loc.T("应用正在关闭。")]);
        if (ct.IsCancellationRequested) return OperationOutcome.Cancel();

        var created = new List<ShortcutDropItem>(sources.Length);
        var errors = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string source in sources)
        {
            if (ct.IsCancellationRequested) break;
            if (string.IsNullOrWhiteSpace(source) || !seen.Add(source)) continue;
            bool isDirectory = Directory.Exists(source);
            if (!isDirectory && !File.Exists(source))
            {
                errors.Add(Awaf.Core.Loc.T($"找不到“{Path.GetFileName(source)}”。"));
                continue;
            }
            string shortcutPath = ReserveShortcutPath(dest, source, isDirectory);
            if (ShortcutService.TryCreateShortcut(source, shortcutPath, out string? error))
                created.Add(new ShortcutDropItem(source, shortcutPath));
            else
                errors.Add(error ?? Awaf.Core.Loc.T($"无法创建“{Path.GetFileName(source)}”的快捷方式。"));
        }

        if (created.Count == 0)
        {
            string message = errors.Count > 0 ? Awaf.Core.Loc.T("创建快捷方式失败：") + errors[0] : Awaf.Core.Loc.T("没有可创建快捷方式的真实项目。");
            Notify(message, errors.Count > 0 ? NoticeKind.Error : NoticeKind.Info);
            return errors.Count > 0
                ? OperationOutcome.Failure(message, errors, 0, sources.Length)
                : OperationOutcome.Success(message, 0, sources.Length);
        }

        string? first = created[0].Destination;
        var items = created.ToArray();
        await AfterDropRefreshAsync(first, dest, targetTabIndex, copy: true, sources).ConfigureAwait(true);

        string detail = items.Length == 1
            ? items[0].Destination
            : Awaf.Core.Loc.T($"{items.Length.ToString(CultureInfo.InvariantCulture)} 项 → {dest}");
        PushUndo(new UndoEntry(Awaf.Core.Loc.T("创建快捷方式 ") + items.Length.ToString(CultureInfo.InvariantCulture) + Awaf.Core.Loc.T(" 项"), () => UndoDeleteCreatedAsync(items.Select(i => i.Destination).ToArray()))
        {
            Kind = OperationKind.Shortcut,
            Detail = detail,
            Redo = () => RedoShortcutItemsAsync(items),
        });

        if (errors.Count > 0)
        {
            Notify(Awaf.Core.Loc.T($"已创建 {items.Length.ToString(CultureInfo.InvariantCulture)} 个快捷方式，{errors.Count.ToString(CultureInfo.InvariantCulture)} 项失败：{errors[0]}"),
                NoticeKind.Warning, Awaf.Core.Loc.T("撤销"), () => _ = UndoAsync());
            return OperationOutcome.Failure(Awaf.Core.Loc.T($"已创建 {items.Length.ToString(CultureInfo.InvariantCulture)} 个快捷方式，{errors.Count.ToString(CultureInfo.InvariantCulture)} 项失败"), errors, items.Length, sources.Length);
        }
        Notify(Awaf.Core.Loc.T($"已创建 {items.Length.ToString(CultureInfo.InvariantCulture)} 个快捷方式"), NoticeKind.Success, Awaf.Core.Loc.T("撤销"), () => _ = UndoAsync());
        return OperationOutcome.Success(Awaf.Core.Loc.T($"已创建 {items.Length.ToString(CultureInfo.InvariantCulture)} 个快捷方式"), items.Length, sources.Length);
    }

    async Task RedoShortcutItemsAsync(IReadOnlyList<ShortcutDropItem> items)
    {
        if (items.Count == 0) return;
        foreach (var item in items)
        {
            if (!PathUtil.Exists(item.Source))
                throw new InvalidOperationException(Awaf.Core.Loc.T($"找不到原始项目“{Path.GetFileName(item.Source)}”。"));
            if (PathUtil.Exists(item.Destination))
                throw new InvalidOperationException(Awaf.Core.Loc.T($"目标已存在“{Path.GetFileName(item.Destination)}”。"));
            string? directory = Path.GetDirectoryName(item.Destination);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                throw new InvalidOperationException(Awaf.Core.Loc.T("目标文件夹不存在。"));
        }

        var created = new List<string>(items.Count);
        try
        {
            foreach (var item in items)
            {
                if (!ShortcutService.TryCreateShortcut(item.Source, item.Destination, out string? error))
                    throw new InvalidOperationException(error ?? Awaf.Core.Loc.T($"无法创建“{Path.GetFileName(item.Source)}”的快捷方式。"));
                created.Add(item.Destination);
            }
            InvalidateListingCacheForItems(created);
            if (!IsHome) await RefreshSelectingAsync(created[0]).ConfigureAwait(true);
        }
        catch
        {
            if (created.Count > 0)
            {
                try { await AwaitOnUiAsync(_ops.DeletePermanentAsync(created.ToArray())).ConfigureAwait(true); } catch { }
                InvalidateListingCacheForItems(created);
            }
            throw;
        }
    }
}
