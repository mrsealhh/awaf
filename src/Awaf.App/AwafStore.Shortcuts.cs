using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class AwafStore
{
    public static ShortcutInfo[] ShortcutList =>
    [
        new("Ctrl + K / Ctrl + Shift + P", Awaf.Core.Loc.T("打开命令面板")),
        new("Ctrl + Shift + J", Awaf.Core.Loc.T("打开 / 关闭任务中心")),
        new("Ctrl + F", Awaf.Core.Loc.T("搜索当前文件夹")),
        new("Ctrl + Shift + S", Awaf.Core.Loc.T("快速搜索（全局跨磁盘，支持智能筛选）")),
        new(Awaf.Core.Loc.T("Enter（搜索框）"), Awaf.Core.Loc.T("递归搜索子文件夹")),
        new("Esc", Awaf.Core.Loc.T("关闭浮层 / 清除筛选 / 退出编辑")),
        new("Ctrl + L", Awaf.Core.Loc.T("编辑地址栏")),
        new("Alt + ← / →", Awaf.Core.Loc.T("后退 / 前进")),
        new(Awaf.Core.Loc.T("Alt + ↑ 或 Backspace"), Awaf.Core.Loc.T("返回上一级")),
        new("F5", Awaf.Core.Loc.T("刷新当前文件夹")),
        new("↑ / ↓ / Home / End", Awaf.Core.Loc.T("移动选择；按住 Shift 连续多选")),
        new(Awaf.Core.Loc.T("Ctrl / Shift + 单击"), Awaf.Core.Loc.T("切换多选 / 范围选择")),
        new("Ctrl + A", Awaf.Core.Loc.T("全选当前列表")),
        new(Awaf.Core.Loc.T("Enter / 双击"), Awaf.Core.Loc.T("打开文件夹或文件")),
        new("Space", Awaf.Core.Loc.T("Quick Look 快速预览；← → 切换；图片 + / - 缩放，0 重置；文本 Ctrl+C 复制")),
        new("Ctrl + F（Quick Look）", Awaf.Core.Loc.T("在预览内容中查找；Enter / F3 下一个，Shift + Enter / Shift + F3 上一个")),
        new(Awaf.Core.Loc.T("Esc（Quick Look 查找栏）"), Awaf.Core.Loc.T("先关闭查找栏，再按一次关闭 Quick Look")),
        new("PageUp / PageDown / Home / End（Quick Look）", Awaf.Core.Loc.T("滚动 Quick Look 内容")),
        new("F2", Awaf.Core.Loc.T("重命名所选项目；多选时按模板批量重命名")),
        new("Ctrl + C / X / V", Awaf.Core.Loc.T("复制 / 剪切 / 粘贴")),
        new("Delete", Awaf.Core.Loc.T("移到回收站")),
        new("Shift + Delete", Awaf.Core.Loc.T("永久删除（会先确认）")),
        new("Ctrl + Z", Awaf.Core.Loc.T("撤销上一步文件操作")),
        new("Ctrl + Y / Ctrl + Shift + Z", Awaf.Core.Loc.T("重做已撤销的文件操作")),
        new("Ctrl + Shift + O", Awaf.Core.Loc.T("打开 / 关闭操作历史")),
        new("Alt + Enter", Awaf.Core.Loc.T("查看属性与 SHA-256")),
        new("Ctrl + T / W", Awaf.Core.Loc.T("新建标签页 / 关闭当前标签页")),
        new("Ctrl + Tab / Ctrl + Shift + Tab", Awaf.Core.Loc.T("切换到下一个 / 上一个标签页")),
        new("Ctrl + 1 – 5", Awaf.Core.Loc.T("详细信息 / 图标 / 列表 / 照片 / 分栏视图")),
        new("Ctrl + \\", Awaf.Core.Loc.T("切换双窗格（左右分栏）")),
        new("Ctrl + D", Awaf.Core.Loc.T("固定 / 取消固定当前文件夹")),
        new("Ctrl + Shift + H", Awaf.Core.Loc.T("显示或隐藏隐藏文件")),
        new("F1", Awaf.Core.Loc.T("打开本快捷键列表")),
    ];

    static bool IsEditingTarget(KeyEvent e)
    {
        string? tag = e.Target?.Tag;
        return string.Equals(tag, "input", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(tag, "textarea", StringComparison.OrdinalIgnoreCase);
    }

    static bool IsButtonTarget(KeyEvent e) =>
        string.Equals(e.Target?.Tag, "button", StringComparison.OrdinalIgnoreCase);

    public bool HandleShortcut(KeyEvent e)
    {
        string key = e.Key;
        // Keymap recording intercepts every key before overlays/shortcuts; Esc cancels.
        if (KeymapCapturingAction.Peek() is not null)
        {
            _ = HandleKeymapCapture(e);
            return true;
        }
        if (string.IsNullOrEmpty(key)) return false;
        bool ctrl = (e.Modifiers & KeyModifiers.Control) != 0;
        bool shift = (e.Modifiers & KeyModifiers.Shift) != 0;
        bool alt = (e.Modifiers & KeyModifiers.Alt) != 0;
        string lower = key.ToLowerInvariant();

        // Overlays get first refusal so their keys never leak into the file list.
        if (AgentActivityOpen.Peek())
        {
            if (key.Equals("Escape", StringComparison.OrdinalIgnoreCase))
            {
                CloseAgentActivity();
                return true;
            }
            // The modal AI activity view keeps focused buttons working and swallows other shortcuts.
            if (IsButtonTarget(e) && (key == " " || key.Equals("Enter", StringComparison.OrdinalIgnoreCase))) return false;
            return true;
        }
        if (HistoryOpen.Peek())
        {
            if (key.Equals("Escape", StringComparison.OrdinalIgnoreCase))
            {
                CloseHistory();
                return true;
            }
            if (ctrl && lower == "z")
            {
                if (shift) _ = RedoAsync();
                else _ = UndoAsync();
                return true;
            }
            if (ctrl && !shift && lower == "y") { _ = RedoAsync(); return true; }
            if (MatchesShortcutAction("history", e)) { ToggleHistory(); return true; }
            // Let focused overlay buttons activate with Enter/Space; swallow every other shortcut.
            if (IsButtonTarget(e) && (key == " " || key.Equals("Enter", StringComparison.OrdinalIgnoreCase))) return false;
            return true;
        }
        if (TaskCenterOpen.Peek())
        {
            if (key.Equals("Escape", StringComparison.OrdinalIgnoreCase))
            {
                CloseTaskCenter();
                return true;
            }
            // The modal Task Center swallows shortcuts except its own (remappable) toggle.
            if (MatchesShortcutAction("task-center", e)) { ToggleTaskCenter(); return true; }
            return true;
        }
        if (CommandOpen.Peek()) return HandleCommandKeyDown(e);
        if (QuickLookOpen.Peek()) return HandleQuickLookKey(e);
        if (QuickSearchOpen.Peek())
        {
            // The overlay modal swallows every shortcut so keys never leak into the background file list.
            bool handled = HandleQuickSearchKeyDown(e);
            if (IsEditingTarget(e)) return handled;
            return true;
        }

        if (Dialog.Peek() is not null)
        {
            if (key.Equals("Escape", StringComparison.OrdinalIgnoreCase))
            {
                CloseDialog();
                FocusListSoon();
                return true;
            }
            return false;
        }
        if (SettingsOpen.Peek())
        {
            if (key.Equals("Escape", StringComparison.OrdinalIgnoreCase))
            {
                CloseSettings();
                FocusListSoon();
                return true;
            }
            return false;
        }
        if (ContextMenu.Peek() is not null)
        {
            if (key.Equals("Escape", StringComparison.OrdinalIgnoreCase))
            {
                CloseContextMenu();
                return true;
            }
            CloseContextMenu();
        }
        if (TabMenu.Peek() is not null)
        {
            if (key.Equals("Escape", StringComparison.OrdinalIgnoreCase))
            {
                CloseTabMenu();
                return true;
            }
            CloseTabMenu();
        }

        // Global quick search works even while editing the address bar or current-folder filter.
        if (MatchesShortcutAction("quick-search", e)) { ToggleQuickSearch(); return true; }

        bool editing = IsEditingTarget(e);
        if (key.Equals("Escape", StringComparison.OrdinalIgnoreCase))
        {
            if (AddressEditing.Peek()) { CancelEditAddress(); FocusListSoon(); return true; }
            if (Search.Peek() is not null) { ClearSearch(); return true; }
            if (Filter.Peek().Length > 0) { ClearFilter(); return true; }
            if (!editing && ActivePaneSelectionCount > 1) { ClearActivePaneSelection(); return true; }
            return false;
        }
        if (editing) return false;

        // All remappable core actions resolve through the effective keymap (override or catalog default).
        foreach (var action in ShortcutCatalog.Actions)
        {
            if (action.Id == "quick-search") continue; // global: handled before the editing guard
            if (!MatchesShortcutAction(action.Id, e)) continue;
            if (action.Id == "quick-look" && IsButtonTarget(e) && (key == " " || key.Equals("Enter", StringComparison.OrdinalIgnoreCase)))
                return false;
            if (InvokeShortcutAction(action.Id)) return true;
        }

        // Legacy fixed alias: Backspace always navigates up (even if the primary up gesture is remapped).
        if (!ctrl && !alt && key.Equals("Backspace", StringComparison.OrdinalIgnoreCase)) { _ = NavigateUpAsync(); return true; }

        if (key.Equals("Enter", StringComparison.OrdinalIgnoreCase))
        {
            if (IsButtonTarget(e)) return false;
            var selected = ActivePaneSelectedEntries();
            if (selected.Count == 1) { _ = OpenActivePaneEntryAsync(selected[0]); return true; }
            if (selected.Count > 1)
            {
                Notify(Awaf.Core.Loc.T("一次只能打开一个项目。请先缩小选择范围。"), NoticeKind.Info);
                return true;
            }
            return false;
        }

        if (key.Equals("ArrowDown", StringComparison.OrdinalIgnoreCase)) { MoveSelectionBy(1, shift); return true; }
        if (key.Equals("ArrowUp", StringComparison.OrdinalIgnoreCase)) { MoveSelectionBy(-1, shift); return true; }
        if (key.Equals("PageDown", StringComparison.OrdinalIgnoreCase)) { MoveSelectionBy(9, shift); return true; }
        if (key.Equals("PageUp", StringComparison.OrdinalIgnoreCase)) { MoveSelectionBy(-9, shift); return true; }
        if (key.Equals("Home", StringComparison.OrdinalIgnoreCase)) { MoveSelectionTo(0, shift); return true; }
        if (key.Equals("End", StringComparison.OrdinalIgnoreCase)) { MoveSelectionTo(int.MaxValue, shift); return true; }
        if (ViewMode.Peek() != Awaf.App.ViewMode.Details && key.Equals("ArrowRight", StringComparison.OrdinalIgnoreCase)) { MoveSelectionBy(1, shift); return true; }
        if (ViewMode.Peek() != Awaf.App.ViewMode.Details && key.Equals("ArrowLeft", StringComparison.OrdinalIgnoreCase)) { MoveSelectionBy(-1, shift); return true; }
        return false;
    }

    bool InvokeShortcutAction(string actionId)
    {
        switch (actionId)
        {
            case "back": _ = GoBackAsync(); return true;
            case "forward": _ = GoForwardAsync(); return true;
            case "up": _ = NavigateUpAsync(); return true;
            case "refresh": _ = RefreshAsync(); return true;
            case "address": BeginEditAddress(); return true;
            case "pin-folder": TogglePinCurrentFolder(); return true;
            case "palette": OpenCommandPalette(); return true;
            case "quick-search": ToggleQuickSearch(); return true;
            case "focus-search": FocusSearch(); return true;
            case "recursive-search": CommitSearch(); return true;
            case "new-folder": PromptNewFolder(); return true;
            case "rename": PromptRename(); return true;
            case "copy": CopySelection(false); return true;
            case "cut": CopySelection(true); return true;
            case "paste": _ = PasteAsync(); return true;
            case "undo": _ = UndoAsync(); return true;
            case "redo": _ = RedoAsync(); return true;
            case "properties": ShowSelectedProperties(); return true;
            case "delete": DeleteSelection(false); return true;
            case "delete-permanent": DeleteSelection(true); return true;
            case "select-all": if (IsSecondaryActive) SelectSecondaryAll(); else SelectAll(); return true;
            case "invert-selection": InvertSelection(); return true;
            case "toggle-hidden": ToggleHidden(); return true;
            case "quick-look": OpenQuickLook(); return true;
            case "view-details": SetViewMode(Awaf.App.ViewMode.Details); return true;
            case "view-icons": SetViewMode(Awaf.App.ViewMode.Icons); return true;
            case "view-list": SetViewMode(Awaf.App.ViewMode.List); return true;
            case "view-photos": SetViewMode(Awaf.App.ViewMode.Photos); return true;
            case "view-columns": SetViewMode(Awaf.App.ViewMode.Columns); return true;
            case "dual-pane": ToggleDualPane(); return true;
            case "new-tab": _ = NewTabAsync(); return true;
            case "close-tab": _ = CloseTabAsync(ActiveTab.Peek()); return true;
            case "next-tab": _ = CycleTabAsync(1); return true;
            case "prev-tab": _ = CycleTabAsync(-1); return true;
            case "history": ToggleHistory(); return true;
            case "task-center": ToggleTaskCenter(); return true;
            case "help": OpenShortcutsDialog(); return true;
            case "settings": OpenSettings(); return true;
            default: return false;
        }
    }

    bool HandleQuickLookKey(KeyEvent e)
    {
        string key = e.Key;
        bool ctrl = (e.Modifiers & KeyModifiers.Control) != 0;
        bool shift = (e.Modifiers & KeyModifiers.Shift) != 0;
        bool buttonTarget = IsButtonTarget(e);
        bool editing = IsEditingTarget(e);
        bool findOpen = QuickLookFindOpen.Peek();

        if (ctrl && key.Equals("F", StringComparison.OrdinalIgnoreCase)) { OpenQuickLookFind(); return true; }

        // While the find input is focused, printable keys, arrows and editing chords belong to the input.
        if (editing)
        {
            if (HandleQuickLookFindInputKey(e)) return true;
            if (key.Equals("Escape", StringComparison.OrdinalIgnoreCase) && findOpen) { CloseQuickLookFind(); return true; }
            return false;
        }

        if (findOpen && key.Equals("F3", StringComparison.OrdinalIgnoreCase))
        {
            if (shift) QuickLookFindPrevious();
            else QuickLookFindNext();
            return true;
        }
        if (findOpen && key.Equals("Escape", StringComparison.OrdinalIgnoreCase)) { CloseQuickLookFind(); return true; }

        // Let focused Quick Look buttons activate with Enter/Space instead of hijacking them for open/close.
        if (buttonTarget && (key == " " || key.Equals("Enter", StringComparison.OrdinalIgnoreCase))) return false;

        if (key.Equals("Escape", StringComparison.OrdinalIgnoreCase) || key == " ") { CloseQuickLook(); FocusListSoon(); return true; }
        if (key.Equals("ArrowLeft", StringComparison.OrdinalIgnoreCase) || key.Equals("ArrowUp", StringComparison.OrdinalIgnoreCase)) { QuickLookStep(-1); return true; }
        if (key.Equals("ArrowRight", StringComparison.OrdinalIgnoreCase) || key.Equals("ArrowDown", StringComparison.OrdinalIgnoreCase)) { QuickLookStep(1); return true; }

        if (key.Equals("PageDown", StringComparison.OrdinalIgnoreCase)) { ScrollQuickLookPage(1); return true; }
        if (key.Equals("PageUp", StringComparison.OrdinalIgnoreCase)) { ScrollQuickLookPage(-1); return true; }
        if (key.Equals("Home", StringComparison.OrdinalIgnoreCase)) { ScrollQuickLookToEdge(false); return true; }
        if (key.Equals("End", StringComparison.OrdinalIgnoreCase)) { ScrollQuickLookToEdge(true); return true; }

        if (ctrl && key.Equals("C", StringComparison.OrdinalIgnoreCase))
        {
            if (TryGetQuickLookText() is { } textData) CopyPreviewText(textData);
            return true;
        }

        if (TryGetQuickLookImage() is not null)
        {
            if (key is "+" or "=" || key.Equals("Add", StringComparison.OrdinalIgnoreCase)) { ZoomQuickLookIn(); return true; }
            if (key is "-" or "_" || key.Equals("Subtract", StringComparison.OrdinalIgnoreCase)) { ZoomQuickLookOut(); return true; }
            if (key is "0" or "1") { ZoomQuickLookReset(); return true; }
        }

        if (key.Equals("Enter", StringComparison.OrdinalIgnoreCase)) { _ = ActivateQuickLookAsync(); return true; }
        return true;
    }

    public void FocusSearch()
    {
        _uiRoot?.RequestAfterLayout(() => SearchInputRef.Current?.Focus());
    }

    void MoveSelectionBy(int delta, bool extendRange)
    {
        if (IsSecondaryActive) { MoveSecondarySelectionBy(delta, extendRange); return; }
        var rows = CurrentRows;
        if (rows.Count == 0) return;
        int current = _selectionCursorIndex >= 0 && _selectionCursorIndex < rows.Count
            ? _selectionCursorIndex
            : _selectionAnchorIndex;
        if (current < 0 || current >= rows.Count || _selected.Count == 0)
            current = delta >= 0 ? 0 : rows.Count - 1;
        else
            current = Math.Clamp(current + delta, 0, rows.Count - 1);
        ApplySelectionAt(rows, current, extendRange);
    }

    void MoveSelectionTo(int index, bool extendRange)
    {
        if (IsSecondaryActive) { MoveSecondarySelectionTo(index, extendRange); return; }
        var rows = CurrentRows;
        if (rows.Count == 0) return;
        int target = Math.Clamp(index, 0, rows.Count - 1);
        ApplySelectionAt(rows, target, extendRange);
    }

    void ApplySelectionAt(IReadOnlyList<FileEntry> rows, int index, bool extendRange)
    {
        if (!extendRange)
        {
            SelectSingle(rows[index].Path, index);
            return;
        }
        if (_selectionAnchorIndex < 0 || _selectionAnchorIndex >= rows.Count)
        {
            _selectionAnchorIndex = index;
            _selectionAnchor = rows[index].Path;
        }
        int anchor = _selectionAnchorIndex;
        _selected.Clear();
        int from = Math.Min(anchor, index), to = Math.Max(anchor, index);
        for (int i = from; i <= to; i++) _selected.Add(rows[i].Path);
        _selectionCursorIndex = index;
        OnSelectionChanged();
        EnsureFileRowVisible(index, rows.Count);
    }
}
