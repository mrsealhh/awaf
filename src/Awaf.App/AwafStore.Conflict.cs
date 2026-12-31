using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Interactive overwrite/conflict resolution for copy, move and drag-drop operations. The operation queue waits on
/// a task completion source while the modal conflict dialog asks the user to replace, skip or keep both. When no UI
/// host is attached (headless store APIs / tests) conflicts keep the legacy auto-rename behaviour.
/// </summary>
public sealed partial class AwafStore
{
    sealed class ConflictSession
    {
        public FileConflictDecision? Forced { get; set; }
    }

    sealed class ConflictPrompt
    {
        public required ConflictSession Session { get; init; }
        public required FileConflictInfo Info { get; init; }
        public TaskCompletionSource<FileConflictDecision> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    ConflictPrompt? _conflictPrompt;

    FileConflictResolver CreateConflictResolver(ConflictSession session) =>
        (info, ct) => ResolveConflictAsync(session, info, ct);

    async Task<FileConflictDecision> ResolveConflictAsync(ConflictSession session, FileConflictInfo info, CancellationToken ct)
    {
        if (session.Forced is { } forced) return forced;
        if (_disposed) return FileConflictDecision.Skip;
        if (_uiRoot is null) return FileConflictDecision.Rename;

        ct.ThrowIfCancellationRequested();
        await SwitchToUiThread();
        if (_disposed) return FileConflictDecision.Skip;
        if (session.Forced is { } forcedAfterSwitch) return forcedAfterSwitch;

        var prompt = new ConflictPrompt { Session = session, Info = info };
        _conflictPrompt = prompt;
        ConflictApplyAll.Value = false;
        CloseContextMenu();
        CloseTabMenu();
        CommandOpen.Value = false;
        QuickLookOpen.Value = false;
        SettingsOpen.Value = false;
        DialogInput.Value = "";
        Dialog.Value = new DialogState(
            DialogKind.Conflict,
            Awaf.Core.Loc.T("目标已包含同名项目"),
            ConflictMessage(info),
            Awaf.Core.Loc.T("替换"),
            Danger: true,
            Conflict: info);

        using var registration = ct.Register(() => prompt.Completion.TrySetCanceled(ct));
        try
        {
            return await prompt.Completion.Task.ConfigureAwait(false);
        }
        finally
        {
            await SwitchToUiThread();
            if (ReferenceEquals(_conflictPrompt, prompt))
            {
                _conflictPrompt = null;
                if (Dialog.Peek()?.Kind == DialogKind.Conflict) Dialog.Value = null;
            }
        }
    }

    static string ConflictMessage(FileConflictInfo info)
    {
        string kind = info.IsDirectory ? Awaf.Core.Loc.T("文件夹") : Awaf.Core.Loc.T("文件");
        string verb = info.IsMove ? Awaf.Core.Loc.T("移动") : Awaf.Core.Loc.T("复制");
        return Awaf.Core.Loc.T($"目标位置已存在名为“{info.Name}”的{kind}。要{verb}时如何处理？");
    }

    public void ToggleConflictApplyAll()
    {
        if (_conflictPrompt is null) return;
        ConflictApplyAll.Value = !ConflictApplyAll.Peek();
    }

    /// <summary>Answers the active overwrite prompt. Checked "apply to all" pins the choice for the rest of this operation.</summary>
    public void ResolveConflictDialog(FileConflictDecision decision)
    {
        var prompt = _conflictPrompt;
        if (prompt is null) return;
        if (ConflictApplyAll.Peek()) prompt.Session.Forced = decision;
        _conflictPrompt = null;
        Dialog.Value = null;
        prompt.Completion.TrySetResult(decision);
        FocusListSoon();
    }

    /// <summary>Dismisses the overwrite prompt by cancelling the waiting file operation (Esc / backdrop / close).</summary>
    public void CancelConflictDialog()
    {
        var prompt = _conflictPrompt;
        if (prompt is null)
        {
            if (Dialog.Peek()?.Kind == DialogKind.Conflict) Dialog.Value = null;
            return;
        }
        _conflictPrompt = null;
        Dialog.Value = null;
        prompt.Completion.TrySetCanceled();
        FocusListSoon();
    }
}
