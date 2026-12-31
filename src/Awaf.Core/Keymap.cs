using System.Globalization;

namespace Awaf.Core;

/// <summary>Modifiers supported by the remappable keymap (ordered Ctrl, Alt, Shift when formatted).</summary>
[Flags]
public enum ShortcutModifiers
{
    None = 0,
    Control = 1,
    Alt = 2,
    Shift = 4,
}

/// <summary>
/// Logical, platform-independent key gesture used by the remappable shortcut catalog.
/// The canonical string form is "Ctrl+Shift+S"; the display form is "Ctrl + Shift + S".
/// </summary>
public readonly record struct KeyGesture(ShortcutModifiers Modifiers, string Key)
{
    public bool IsEmpty => string.IsNullOrEmpty(Key);

    public string Normalized
    {
        get
        {
            if (IsEmpty) return "";
            var parts = new List<string>(4);
            if ((Modifiers & ShortcutModifiers.Control) != 0) parts.Add("Ctrl");
            if ((Modifiers & ShortcutModifiers.Alt) != 0) parts.Add("Alt");
            if ((Modifiers & ShortcutModifiers.Shift) != 0) parts.Add("Shift");
            parts.Add(Key);
            return string.Join("+", parts);
        }
    }

    public string Display => FormatDisplay(Normalized);

    public static string FormatDisplay(string? normalized)
    {
        if (string.IsNullOrWhiteSpace(normalized)) return "";
        string value = normalized.Trim();
        return value.Replace("+", " + ", StringComparison.Ordinal);
    }

    public static string Format(KeyGesture gesture) => gesture.Display;
    public static string Format(string? normalized) => FormatDisplay(normalized);

    public static bool TryParse(string? raw, out KeyGesture gesture, out string error)
    {
        gesture = default;
        if (!TryNormalize(raw, out string normalized, out error))
            return false;
        int lastPlus = normalized.LastIndexOf('+');
        string key = lastPlus >= 0 ? normalized[(lastPlus + 1)..] : normalized;
        var mods = ShortcutModifiers.None;
        if (lastPlus >= 0)
        {
            string prefix = normalized[..lastPlus];
            if (prefix.Contains("Ctrl", StringComparison.Ordinal)) mods |= ShortcutModifiers.Control;
            if (prefix.Contains("Alt", StringComparison.Ordinal)) mods |= ShortcutModifiers.Alt;
            if (prefix.Contains("Shift", StringComparison.Ordinal)) mods |= ShortcutModifiers.Shift;
        }
        gesture = new KeyGesture(mods, key);
        return true;
    }

    public static bool TryNormalize(string? raw, out string normalized, out string error)
    {
        normalized = "";
        error = "";
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = Awaf.Core.Loc.T("快捷键不能为空。");
            return false;
        }
        string text = raw.Trim();
        if (text.Length > 64)
        {
            error = Awaf.Core.Loc.T("快捷键文本过长。");
            return false;
        }
        string[] parts = text.Split('+');
        if (parts.Length == 0)
        {
            error = Awaf.Core.Loc.T("快捷键不能为空。");
            return false;
        }
        var modifiers = ShortcutModifiers.None;
        string? keyToken = null;
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i].Trim();
            if (part.Length == 0)
            {
                error = Awaf.Core.Loc.T("快捷键格式无效。");
                return false;
            }
            bool isLast = i == parts.Length - 1;
            if (TryParseModifier(part, out ShortcutModifiers modifier))
            {
                if (isLast)
                {
                    error = Awaf.Core.Loc.T("组合键需要包含一个非修饰键。");
                    return false;
                }
                modifiers |= modifier;
                continue;
            }
            if (!isLast)
            {
                error = Awaf.Core.Loc.T($"未知修饰键：{part}。");
                return false;
            }
            keyToken = part;
        }
        if (string.IsNullOrWhiteSpace(keyToken))
        {
            error = Awaf.Core.Loc.T("组合键需要包含一个非修饰键。");
            return false;
        }
        if (!TryCreate(modifiers, keyToken, out KeyGesture gesture, out error))
            return false;
        normalized = gesture.Normalized;
        return true;
    }

    public static bool TryCreate(ShortcutModifiers modifiers, string? keyToken, out KeyGesture gesture, out string error)
    {
        gesture = default;
        error = "";
        string token = (keyToken ?? "").Trim();
        if (token.Length == 0)
        {
            error = Awaf.Core.Loc.T("组合键需要包含一个非修饰键。");
            return false;
        }
        if (TryParseModifier(token, out _))
        {
            error = Awaf.Core.Loc.T("组合键需要包含一个非修饰键。");
            return false;
        }
        if (!TryNormalizeKeyToken(token, out string key, out error))
            return false;
        bool hasModifier = modifiers != ShortcutModifiers.None;
        if (!hasModifier && !IsAllowedUnmodifiedKey(key))
        {
            error = Awaf.Core.Loc.T($"键 {key} 为保留键，请搭配 Ctrl / Alt / Shift 使用。");
            return false;
        }
        gesture = new KeyGesture(modifiers, key);
        return true;
    }

    static bool TryParseModifier(string token, out ShortcutModifiers modifier)
    {
        modifier = ShortcutModifiers.None;
        switch (token.ToLowerInvariant())
        {
            case "ctrl":
            case "control":
                modifier = ShortcutModifiers.Control;
                return true;
            case "alt":
            case "option":
            case "opt":
                modifier = ShortcutModifiers.Alt;
                return true;
            case "shift":
                modifier = ShortcutModifiers.Shift;
                return true;
            default:
                return false;
        }
    }

    static bool TryNormalizeKeyToken(string token, out string key, out string error)
    {
        key = "";
        error = "";
        if (token == " ")
        {
            key = "Space";
            return true;
        }
        if (token.Length == 1)
        {
            char c = token[0];
            if (c is >= 'a' and <= 'z')
            {
                key = char.ToUpperInvariant(c).ToString();
                return true;
            }
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                key = c.ToString();
                return true;
            }
            if (IsBasePunctuation(c))
            {
                key = c.ToString();
                return true;
            }
            if (TryMapShiftedPunctuation(c, out char mapped))
            {
                key = mapped.ToString();
                return true;
            }
            error = Awaf.Core.Loc.T($"无法识别的按键：{token}。");
            return false;
        }
        if (TryParseFunctionKey(token, out key))
            return true;
        if (NamedKeys.TryGetValue(token, out string? named))
        {
            key = named;
            return true;
        }
        error = Awaf.Core.Loc.T($"无法识别的按键：{token}。");
        return false;
    }

    static bool TryParseFunctionKey(string token, out string key)
    {
        key = "";
        if (token.Length is < 2 or > 3 || token[0] is not ('F' or 'f'))
            return false;
        if (!int.TryParse(token.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int number))
            return false;
        if (number is < 1 or > 12) return false;
        key = "F" + number.ToString(CultureInfo.InvariantCulture);
        return true;
    }

    static bool IsBasePunctuation(char c) => c is ',' or '.' or '/' or ';' or '\'' or '[' or ']' or '\\' or '-' or '=' or '`';

    static bool TryMapShiftedPunctuation(char c, out char mapped)
    {
        mapped = c switch
        {
            '<' => ',',
            '>' => '.',
            '?' => '/',
            ':' => ';',
            '"' => '\'',
            '{' => '[',
            '}' => ']',
            '|' => '\\',
            '_' => '-',
            '~' => '`',
            _ => '\0',
        };
        return mapped != '\0';
    }

    static bool IsAllowedUnmodifiedKey(string key)
    {
        if (key is "Delete" or "Space") return true;
        return key.Length is 2 or 3 && key[0] == 'F' && int.TryParse(key.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n is >= 1 and <= 12;
    }

    static readonly Dictionary<string, string> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Tab"] = "Tab",
        ["Enter"] = "Enter",
        ["Return"] = "Enter",
        ["Escape"] = "Escape",
        ["Esc"] = "Escape",
        ["Space"] = "Space",
        ["Spacebar"] = "Space",
        ["Backspace"] = "Backspace",
        ["Delete"] = "Delete",
        ["Del"] = "Delete",
        ["Home"] = "Home",
        ["End"] = "End",
        ["PageUp"] = "PageUp",
        ["PgUp"] = "PageUp",
        ["PageDown"] = "PageDown",
        ["PgDown"] = "PageDown",
        ["PgDn"] = "PageDown",
        ["Left"] = "Left",
        ["ArrowLeft"] = "Left",
        ["Right"] = "Right",
        ["ArrowRight"] = "Right",
        ["Up"] = "Up",
        ["ArrowUp"] = "Up",
        ["Down"] = "Down",
        ["ArrowDown"] = "Down",
    };
}

/// <summary>An action id paired with a canonical key gesture.</summary>
public sealed record KeyBinding(string ActionId, KeyGesture Gesture)
{
    public KeyBinding(string actionId, string gesture)
        : this(actionId, KeyGesture.TryParse(gesture, out var parsed, out string error) ? parsed : throw new FormatException(error))
    {
    }

    public string Normalized => Gesture.Normalized;
    public string Display => Gesture.Display;

    public static bool TryParse(string? actionId, string? gesture, out KeyBinding? binding, out string error)
    {
        binding = null;
        if (string.IsNullOrWhiteSpace(actionId))
        {
            error = Awaf.Core.Loc.T("未知的快捷键动作。");
            return false;
        }
        if (!KeyGesture.TryParse(gesture, out KeyGesture parsed, out error)) return false;
        binding = new KeyBinding(actionId.Trim(), parsed);
        return true;
    }
}

public enum ShortcutGroup
{
    Navigation,
    File,
    View,
    Search,
    Tabs,
    Panels,
    Help,
}

/// <summary>A remappable application action and its default gesture (plus fixed legacy aliases).</summary>
public sealed record ShortcutAction(
    string Id,
    string Label,
    ShortcutGroup Group,
    string DefaultGesture,
    IReadOnlyList<string>? Aliases = null)
{
    public string ActionId => Id;
    public string DefaultKey => DefaultGesture;
    public IReadOnlyList<string> FixedAliases => Aliases ?? Array.Empty<string>();
}

/// <summary>Stable catalog of core remappable actions. Overlay/internal keys stay outside the catalog.</summary>
public static class ShortcutCatalog
{
    public const int ConfigVersion = 1;

    public static IReadOnlyList<ShortcutAction> Actions =>
    [
        // Navigation
        new("back", Awaf.Core.Loc.T("后退"), ShortcutGroup.Navigation, "Alt+Left"),
        new("forward", Awaf.Core.Loc.T("前进"), ShortcutGroup.Navigation, "Alt+Right"),
        new("up", Awaf.Core.Loc.T("返回上一级"), ShortcutGroup.Navigation, "Alt+Up", ["Backspace"]),
        new("refresh", Awaf.Core.Loc.T("刷新当前文件夹"), ShortcutGroup.Navigation, "F5"),
        new("address", Awaf.Core.Loc.T("编辑地址栏"), ShortcutGroup.Navigation, "Ctrl+L"),
        new("pin-folder", Awaf.Core.Loc.T("固定 / 取消固定当前文件夹"), ShortcutGroup.Navigation, "Ctrl+D"),

        // Search
        new("palette", Awaf.Core.Loc.T("打开命令面板"), ShortcutGroup.Search, "Ctrl+K", ["Ctrl+Shift+P"]),
        new("quick-search", Awaf.Core.Loc.T("快速搜索（全局跨磁盘，支持智能筛选）"), ShortcutGroup.Search, "Ctrl+Shift+S"),
        new("focus-search", Awaf.Core.Loc.T("搜索当前文件夹"), ShortcutGroup.Search, "Ctrl+F"),
        new("recursive-search", Awaf.Core.Loc.T("递归搜索子文件夹"), ShortcutGroup.Search, "Ctrl+Shift+F"),

        // File
        new("new-folder", Awaf.Core.Loc.T("新建文件夹"), ShortcutGroup.File, "Ctrl+Shift+N"),
        new("rename", Awaf.Core.Loc.T("重命名所选项目 / 批量重命名"), ShortcutGroup.File, "F2"),
        new("copy", Awaf.Core.Loc.T("复制所选项目"), ShortcutGroup.File, "Ctrl+C"),
        new("cut", Awaf.Core.Loc.T("剪切所选项目"), ShortcutGroup.File, "Ctrl+X"),
        new("paste", Awaf.Core.Loc.T("粘贴"), ShortcutGroup.File, "Ctrl+V"),
        new("undo", Awaf.Core.Loc.T("撤销上一步文件操作"), ShortcutGroup.File, "Ctrl+Z"),
        new("redo", Awaf.Core.Loc.T("重做已撤销的文件操作"), ShortcutGroup.File, "Ctrl+Y", ["Ctrl+Shift+Z"]),
        new("properties", Awaf.Core.Loc.T("查看属性与 SHA-256"), ShortcutGroup.File, "Alt+Enter"),
        new("delete", Awaf.Core.Loc.T("移到回收站"), ShortcutGroup.File, "Delete"),
        new("delete-permanent", Awaf.Core.Loc.T("永久删除（会先确认）"), ShortcutGroup.File, "Shift+Delete"),
        new("select-all", Awaf.Core.Loc.T("全选当前列表"), ShortcutGroup.File, "Ctrl+A"),
        new("invert-selection", Awaf.Core.Loc.T("反向选择"), ShortcutGroup.File, "Ctrl+Shift+I"),

        // View
        new("toggle-hidden", Awaf.Core.Loc.T("显示或隐藏隐藏文件"), ShortcutGroup.View, "Ctrl+Shift+H"),
        new("quick-look", Awaf.Core.Loc.T("Quick Look 快速预览"), ShortcutGroup.View, "Space"),
        new("view-details", Awaf.Core.Loc.T("详细信息视图"), ShortcutGroup.View, "Ctrl+1"),
        new("view-icons", Awaf.Core.Loc.T("图标视图"), ShortcutGroup.View, "Ctrl+2"),
        new("view-list", Awaf.Core.Loc.T("列表视图"), ShortcutGroup.View, "Ctrl+3"),
        new("view-photos", Awaf.Core.Loc.T("照片视图"), ShortcutGroup.View, "Ctrl+4"),
        new("view-columns", Awaf.Core.Loc.T("分栏视图"), ShortcutGroup.View, "Ctrl+5"),
        new("dual-pane", Awaf.Core.Loc.T("切换双窗格（左右分栏）"), ShortcutGroup.View, "Ctrl+\\"),

        // Tabs
        new("new-tab", Awaf.Core.Loc.T("新建标签页"), ShortcutGroup.Tabs, "Ctrl+T"),
        new("close-tab", Awaf.Core.Loc.T("关闭当前标签页"), ShortcutGroup.Tabs, "Ctrl+W"),
        new("next-tab", Awaf.Core.Loc.T("切换到下一个标签页"), ShortcutGroup.Tabs, "Ctrl+Tab"),
        new("prev-tab", Awaf.Core.Loc.T("切换到上一个标签页"), ShortcutGroup.Tabs, "Ctrl+Shift+Tab"),

        // Panels
        new("history", Awaf.Core.Loc.T("打开 / 关闭操作历史"), ShortcutGroup.Panels, "Ctrl+Shift+O"),
        new("task-center", Awaf.Core.Loc.T("打开 / 关闭任务中心"), ShortcutGroup.Panels, "Ctrl+Shift+J"),

        // Help
        new("help", Awaf.Core.Loc.T("打开快捷键列表"), ShortcutGroup.Help, "F1"),
        new("settings", Awaf.Core.Loc.T("打开设置"), ShortcutGroup.Help, "Ctrl+,"),
    ];

    static readonly Dictionary<string, ShortcutAction> ById =
        Actions.ToDictionary(action => action.Id, StringComparer.OrdinalIgnoreCase);

    static readonly Dictionary<string, string> DefaultMap =
        Actions.ToDictionary(action => action.Id, action => action.DefaultGesture, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<ShortcutAction> All => Actions;
    public static IReadOnlyDictionary<string, string> DefaultBindings => DefaultMap;
    public static IReadOnlyList<string> ActionIds { get; } = Actions.Select(action => action.Id).ToArray();

    public static bool TryGet(string? actionId, out ShortcutAction action)
    {
        if (!string.IsNullOrWhiteSpace(actionId) && ById.TryGetValue(actionId.Trim(), out var found))
        {
            action = found;
            return true;
        }
        action = null!;
        return false;
    }

    public static ShortcutAction? Find(string? actionId) =>
        TryGet(actionId, out var action) ? action : null;

    public static IEnumerable<ShortcutGroup> Groups => Enum.GetValues<ShortcutGroup>();

    public static string GroupLabel(ShortcutGroup group) => group switch
    {
        ShortcutGroup.Navigation => Awaf.Core.Loc.T("导航"),
        ShortcutGroup.File => Awaf.Core.Loc.T("文件"),
        ShortcutGroup.View => Awaf.Core.Loc.T("视图"),
        ShortcutGroup.Search => Awaf.Core.Loc.T("搜索"),
        ShortcutGroup.Tabs => Awaf.Core.Loc.T("标签页"),
        ShortcutGroup.Panels => Awaf.Core.Loc.T("面板"),
        ShortcutGroup.Help => Awaf.Core.Loc.T("帮助"),
        _ => group.ToString(),
    };

    public static string GroupTag(ShortcutGroup group) => group switch
    {
        ShortcutGroup.Navigation => "NAVIGATION",
        ShortcutGroup.File => "FILE",
        ShortcutGroup.View => "VIEW",
        ShortcutGroup.Search => "SEARCH",
        ShortcutGroup.Tabs => "TABS",
        ShortcutGroup.Panels => "PANELS",
        ShortcutGroup.Help => "HELP",
        _ => group.ToString().ToUpperInvariant(),
    };

    /// <summary>
    /// Normalizes persisted shortcut overrides: known action ids only, valid canonical gestures only,
    /// drops overrides equal to the action default, drops any gesture colliding with another action's
    /// default/fixed alias or an earlier override (catalog order wins), and bounds the dictionary.
    /// </summary>
    public static Dictionary<string, string> NormalizeOverrides(IEnumerable<KeyValuePair<string, string>>? raw)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (raw is null) return result;

        var rawById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in raw)
        {
            if (string.IsNullOrWhiteSpace(pair.Key)) continue;
            if (!TryGet(pair.Key, out var action)) continue;
            rawById[action.Id] = pair.Value ?? "";
        }
        if (rawById.Count == 0) return result;

        var reservedAliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var action in Actions)
            foreach (string alias in action.FixedAliases)
                if (KeyGesture.TryNormalize(alias, out string normalizedAlias, out _))
                    reservedAliases.Add(normalizedAlias);

        var defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var action in Actions)
            defaults[action.Id] = action.DefaultGesture;

        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var action in Actions)
        {
            if (!rawById.TryGetValue(action.Id, out string? rawGesture)) continue;
            if (!KeyGesture.TryNormalize(rawGesture, out string normalized, out _)) continue;
            if (string.Equals(normalized, action.DefaultGesture, StringComparison.OrdinalIgnoreCase)) continue;
            if (reservedAliases.Contains(normalized)) continue;
            bool conflictsDefault = false;
            foreach (var other in Actions)
            {
                if (string.Equals(other.Id, action.Id, StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(defaults[other.Id], normalized, StringComparison.OrdinalIgnoreCase))
                {
                    conflictsDefault = true;
                    break;
                }
            }
            if (conflictsDefault) continue;
            if (!claimed.Add(normalized)) continue;
            result[action.Id] = normalized;
            if (result.Count >= Actions.Count) break;
        }
        return result;
    }
}
