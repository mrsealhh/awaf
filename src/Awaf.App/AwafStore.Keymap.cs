using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;
using CoreKeyGesture = Awaf.Core.KeyGesture;

namespace Awaf.App;

public sealed partial class AwafStore
{
    readonly Dictionary<string, string> _shortcutOverrides = new(StringComparer.OrdinalIgnoreCase);

    public State<string?> KeymapCapturingAction { get; } = new((string?)null);
    public State<string> KeymapStatus { get; } = new("");
    public State<bool> KeymapStatusIsError { get; } = new(false);
    public State<int> KeymapVersion { get; } = new(0);

    public int ShortcutConfigVersion => AwafSettings.CurrentShortcutConfigVersion;

    /// <summary>Currently persisted overrides (action id → normalized gesture).</summary>
    public IReadOnlyDictionary<string, string> ShortcutOverrides => _shortcutOverrides;

    /// <summary>All remappable core actions in catalog order.</summary>
    public IReadOnlyList<ShortcutAction> ShortcutActions => ShortcutCatalog.Actions;

    public bool HasShortcutOverrides => _shortcutOverrides.Count > 0;

    void ApplyShortcutSettings(AwafSettings settings)
    {
        _shortcutOverrides.Clear();
        if (settings.ShortcutOverrides is not null)
        {
            foreach (var pair in settings.ShortcutOverrides)
            {
                if (!ShortcutCatalog.TryGet(pair.Key, out var action)) continue;
                if (!CoreKeyGesture.TryNormalize(pair.Value, out string normalized, out _)) continue;
                if (string.Equals(normalized, action.DefaultGesture, StringComparison.OrdinalIgnoreCase)) continue;
                _shortcutOverrides[action.Id] = normalized;
            }
        }
        KeymapVersion.Value++;
    }

    void WriteShortcutSettings(AwafSettings settings)
    {
        settings.ShortcutConfigVersion = ShortcutConfigVersion;
        settings.ShortcutOverrides = _shortcutOverrides.Count == 0
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(_shortcutOverrides, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Effective canonical gesture for an action (override or catalog default).</summary>
    public string EffectiveShortcut(string actionId)
    {
        if (!ShortcutCatalog.TryGet(actionId, out var action)) return "";
        return _shortcutOverrides.TryGetValue(action.Id, out string? gesture) ? gesture : action.DefaultGesture;
    }

    /// <summary>Effective display label such as "Ctrl + Shift + S".</summary>
    public string EffectiveShortcutDisplay(string actionId) =>
        CoreKeyGesture.FormatDisplay(EffectiveShortcut(actionId));

    public string ShortcutDisplay(string actionId) => EffectiveShortcutDisplay(actionId);

    public string DefaultShortcut(string actionId) =>
        ShortcutCatalog.TryGet(actionId, out var action) ? action.DefaultGesture : "";

    public string DefaultShortcutDisplay(string actionId) =>
        CoreKeyGesture.FormatDisplay(DefaultShortcut(actionId));

    /// <summary>Compact label for tight chrome hints such as "Ctrl F".</summary>
    public string EffectiveShortcutCompact(string actionId) =>
        EffectiveShortcutDisplay(actionId).Replace(" + ", " ", StringComparison.Ordinal);

    public bool IsShortcutOverridden(string actionId)
    {
        if (!ShortcutCatalog.TryGet(actionId, out var action)) return false;
        return _shortcutOverrides.TryGetValue(action.Id, out string? gesture) &&
               !string.Equals(gesture, action.DefaultGesture, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Checks whether assigning <paramref name="gesture"/> to <paramref name="actionId"/> is invalid or conflicts
    /// with another action's effective binding or a fixed legacy alias.
    /// </summary>
    public bool ShortcutConflict(string actionId, string? gesture, out string error)
    {
        error = "";
        if (!ShortcutCatalog.TryGet(actionId, out var action))
        {
            error = Awaf.Core.Loc.T("未知的快捷键动作。");
            return true;
        }
        if (!CoreKeyGesture.TryNormalize(gesture, out string normalized, out error))
            return true;
        string display = CoreKeyGesture.FormatDisplay(normalized);
        foreach (var other in ShortcutCatalog.Actions)
        {
            foreach (string alias in other.FixedAliases)
            {
                if (!CoreKeyGesture.TryNormalize(alias, out string aliasNormalized, out _)) continue;
                if (!string.Equals(aliasNormalized, normalized, StringComparison.OrdinalIgnoreCase)) continue;
                error = other.Id.Equals(action.Id, StringComparison.OrdinalIgnoreCase)
                    ? Awaf.Core.Loc.T($"快捷键 {display} 已是「{other.Label}」的固定别名。")
                    : Awaf.Core.Loc.T($"快捷键 {display} 已作为「{other.Label}」的固定别名保留。");
                return true;
            }
        }
        foreach (var other in ShortcutCatalog.Actions)
        {
            if (other.Id.Equals(action.Id, StringComparison.OrdinalIgnoreCase)) continue;
            string current = EffectiveShortcut(other.Id);
            if (!string.Equals(current, normalized, StringComparison.OrdinalIgnoreCase)) continue;
            error = Awaf.Core.Loc.T($"快捷键 {display} 已被「{other.Label}」占用。");
            return true;
        }
        return false;
    }

    public bool ShortcutConflict(string actionId, string? gesture) => ShortcutConflict(actionId, gesture, out _);

    public bool SetShortcut(string actionId, string? gesture, out string error)
    {
        error = "";
        if (!ShortcutCatalog.TryGet(actionId, out var action))
        {
            error = Awaf.Core.Loc.T("未知的快捷键动作。");
            KeymapStatus.Value = error;
            KeymapStatusIsError.Value = true;
            KeymapVersion.Value++;
            return false;
        }
        if (!CoreKeyGesture.TryNormalize(gesture, out string normalized, out error))
        {
            KeymapStatus.Value = error;
            KeymapStatusIsError.Value = true;
            KeymapVersion.Value++;
            return false;
        }
        if (ShortcutConflict(action.Id, normalized, out error))
        {
            KeymapStatus.Value = error;
            KeymapStatusIsError.Value = true;
            KeymapVersion.Value++;
            return false;
        }
        if (string.Equals(normalized, action.DefaultGesture, StringComparison.OrdinalIgnoreCase))
            _shortcutOverrides.Remove(action.Id);
        else
            _shortcutOverrides[action.Id] = normalized;
        KeymapStatus.Value = Awaf.Core.Loc.T($"已将「{action.Label}」设置为 {CoreKeyGesture.FormatDisplay(normalized)}。");
        KeymapStatusIsError.Value = false;
        KeymapVersion.Value++;
        Persist();
        return true;
    }

    public bool ResetShortcut(string actionId)
    {
        if (!ShortcutCatalog.TryGet(actionId, out var action)) return false;
        _shortcutOverrides.Remove(action.Id);
        if (string.Equals(KeymapCapturingAction.Peek(), action.Id, StringComparison.OrdinalIgnoreCase))
            KeymapCapturingAction.Value = null;
        KeymapStatus.Value = Awaf.Core.Loc.T($"已恢复「{action.Label}」默认快捷键 {CoreKeyGesture.FormatDisplay(action.DefaultGesture)}。");
        KeymapStatusIsError.Value = false;
        KeymapVersion.Value++;
        Persist();
        return true;
    }

    public void ResetAllShortcuts()
    {
        _shortcutOverrides.Clear();
        KeymapCapturingAction.Value = null;
        KeymapStatus.Value = Awaf.Core.Loc.T("已恢复全部默认快捷键。");
        KeymapStatusIsError.Value = false;
        KeymapVersion.Value++;
        Persist();
    }

    public void BeginShortcutCapture(string actionId)
    {
        if (!ShortcutCatalog.TryGet(actionId, out var action)) return;
        KeymapCapturingAction.Value = action.Id;
        KeymapStatus.Value = "";
        KeymapStatusIsError.Value = false;
        KeymapVersion.Value++;
    }

    public void CancelShortcutCapture()
    {
        if (KeymapCapturingAction.Peek() is null) return;
        KeymapCapturingAction.Value = null;
        KeymapStatus.Value = Awaf.Core.Loc.T("已取消录制。");
        KeymapStatusIsError.Value = false;
        KeymapVersion.Value++;
    }

    /// <summary>Handles the next key event while recording a new binding. Returns true while capture is active.</summary>
    public bool HandleKeymapCapture(KeyEvent e)
    {
        if (KeymapCapturingAction.Peek() is not { } actionId) return false;
        if (!ShortcutCatalog.TryGet(actionId, out var action))
        {
            CancelShortcutCapture();
            return true;
        }
        if (KeymapService.IsEscapeKey(e))
        {
            CancelShortcutCapture();
            return true;
        }
        if (KeymapService.IsModifierOnly(e)) return true;
        if (!KeymapService.TryGestureFromKeyEvent(e, out string normalized, out string error))
        {
            KeymapStatus.Value = error;
            KeymapStatusIsError.Value = true;
            KeymapVersion.Value++;
            return true;
        }
        if (SetShortcut(action.Id, normalized, out error))
        {
            KeymapCapturingAction.Value = null;
            KeymapVersion.Value++;
            return true;
        }
        // Conflict/invalid: keep recording so the user can try another combination; Esc cancels.
        KeymapStatus.Value = error;
        KeymapStatusIsError.Value = true;
        KeymapVersion.Value++;
        return true;
    }

    public bool MatchesShortcutAction(string actionId, KeyEvent e)
    {
        if (!ShortcutCatalog.TryGet(actionId, out var action)) return false;
        string effective = EffectiveShortcut(action.Id);
        if (KeymapService.MatchesGesture(e, effective)) return true;
        foreach (string alias in action.FixedAliases)
        {
            if (!CoreKeyGesture.TryNormalize(alias, out string aliasNormalized, out _)) continue;
            if (KeymapService.MatchesGesture(e, aliasNormalized)) return true;
        }
        return false;
    }

    static ShortcutInfo[] FixedShortcutExtras =>
    [
        new(Awaf.Core.Loc.T("Enter（搜索框）"), Awaf.Core.Loc.T("递归搜索子文件夹")),
        new("Esc", Awaf.Core.Loc.T("关闭浮层 / 清除筛选 / 退出编辑")),
        new("↑ / ↓ / Home / End", Awaf.Core.Loc.T("移动选择；按住 Shift 连续多选")),
        new(Awaf.Core.Loc.T("Ctrl / Shift + 单击"), Awaf.Core.Loc.T("切换多选 / 范围选择")),
        new(Awaf.Core.Loc.T("Enter / 双击"), Awaf.Core.Loc.T("打开文件夹或文件")),
        new("Ctrl + F（Quick Look）", Awaf.Core.Loc.T("在预览内容中查找；Enter / F3 下一个，Shift + Enter / Shift + F3 上一个")),
        new(Awaf.Core.Loc.T("Esc（Quick Look 查找栏）"), Awaf.Core.Loc.T("先关闭查找栏，再按一次关闭 Quick Look")),
        new("PageUp / PageDown / Home / End（Quick Look）", Awaf.Core.Loc.T("滚动 Quick Look 内容")),
    ];

    /// <summary>Dynamic F1 / help rows built from the effective keymap bindings.</summary>
    public IReadOnlyList<ShortcutInfo> GetShortcutList()
    {
        var rows = new List<ShortcutInfo>(ShortcutCatalog.Actions.Count + FixedShortcutExtras.Length);
        foreach (var action in ShortcutCatalog.Actions)
        {
            string keys = EffectiveShortcutDisplay(action.Id);
            foreach (string alias in action.FixedAliases)
            {
                if (CoreKeyGesture.TryNormalize(alias, out string aliasNormalized, out _))
                    keys += " / " + CoreKeyGesture.FormatDisplay(aliasNormalized);
                else
                    keys += " / " + alias;
            }
            rows.Add(new ShortcutInfo(keys, action.Label));
        }
        rows.AddRange(FixedShortcutExtras);
        return rows;
    }

    public IReadOnlyList<ShortcutInfo> BuildShortcutList() => GetShortcutList();
    public IReadOnlyList<ShortcutInfo> EffectiveShortcutList => GetShortcutList();
    public IReadOnlyList<ShortcutInfo> ShortcutRows => GetShortcutList();
}
