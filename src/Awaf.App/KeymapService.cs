using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;
using CoreKeyGesture = Awaf.Core.KeyGesture;

namespace Awaf.App;

/// <summary>Bridges AwAUI key events to the logical <see cref="Awaf.Core.KeyGesture"/> used by the keymap.</summary>
public static class KeymapService
{
    public static bool IsModifierOnly(KeyEvent e)
    {
        switch (e.PhysicalKey)
        {
            case PhysicalKey.ShiftLeft:
            case PhysicalKey.ShiftRight:
            case PhysicalKey.ControlLeft:
            case PhysicalKey.ControlRight:
            case PhysicalKey.AltLeft:
            case PhysicalKey.AltRight:
            case PhysicalKey.MetaLeft:
            case PhysicalKey.MetaRight:
                return true;
        }
        string key = e.Key ?? "";
        return key.Equals("Shift", StringComparison.OrdinalIgnoreCase) ||
               key.Equals("Control", StringComparison.OrdinalIgnoreCase) ||
               key.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
               key.Equals("Alt", StringComparison.OrdinalIgnoreCase) ||
               key.Equals("Meta", StringComparison.OrdinalIgnoreCase) ||
               key.Equals("Win", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsEscapeKey(KeyEvent e) =>
        e.PhysicalKey == PhysicalKey.Escape ||
        string.Equals(e.Key, "Escape", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(e.Key, "Esc", StringComparison.OrdinalIgnoreCase);

    public static bool TryGestureFromKeyEvent(KeyEvent e, out string normalized, out string error)
    {
        normalized = "";
        error = "";
        if ((e.Modifiers & KeyModifiers.Meta) != 0 || (e.Modifiers & KeyModifiers.AltGraph) != 0)
        {
            error = Awaf.Core.Loc.T("不支持 Win / AltGr 组合键，请使用 Ctrl / Alt / Shift。");
            return false;
        }
        if (IsModifierOnly(e))
        {
            error = Awaf.Core.Loc.T("组合键需要包含一个非修饰键。");
            return false;
        }
        var modifiers = ShortcutModifiers.None;
        if ((e.Modifiers & KeyModifiers.Control) != 0) modifiers |= ShortcutModifiers.Control;
        if ((e.Modifiers & KeyModifiers.Alt) != 0) modifiers |= ShortcutModifiers.Alt;
        if ((e.Modifiers & KeyModifiers.Shift) != 0) modifiers |= ShortcutModifiers.Shift;

        if (!TryKeyToken(e, out string token, out error))
            return false;
        if (!CoreKeyGesture.TryCreate(modifiers, token, out CoreKeyGesture gesture, out error))
            return false;
        normalized = gesture.Normalized;
        return true;
    }

    public static bool MatchesGesture(KeyEvent e, string? normalizedGesture)
    {
        if (string.IsNullOrWhiteSpace(normalizedGesture)) return false;
        if (!TryGestureFromKeyEvent(e, out string actual, out _)) return false;
        return string.Equals(actual, normalizedGesture, StringComparison.OrdinalIgnoreCase);
    }

    static bool TryKeyToken(KeyEvent e, out string token, out string error)
    {
        token = "";
        error = "";
        PhysicalKey pk = e.PhysicalKey;
        string logical = e.Key ?? "";

        // Letters honour the logical layout (e.g. QWERTZ) while staying uppercase.
        if (pk is >= PhysicalKey.KeyA and <= PhysicalKey.KeyZ)
        {
            if (logical.Length == 1 && char.IsLetter(logical[0]))
                token = char.ToUpperInvariant(logical[0]).ToString();
            else
                token = ((char)('A' + (pk - PhysicalKey.KeyA))).ToString();
            return true;
        }
        if (pk is >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9)
        {
            token = ((int)(pk - PhysicalKey.Digit0)).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return true;
        }
        if (pk is >= PhysicalKey.F1 and <= PhysicalKey.F12)
        {
            token = "F" + ((int)(pk - PhysicalKey.F1) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return true;
        }
        switch (pk)
        {
            case PhysicalKey.Space: token = "Space"; return true;
            case PhysicalKey.Enter:
            case PhysicalKey.NumpadEnter: token = "Enter"; return true;
            case PhysicalKey.Escape: token = "Escape"; return true;
            case PhysicalKey.Tab: token = "Tab"; return true;
            case PhysicalKey.Backspace: token = "Backspace"; return true;
            case PhysicalKey.Delete: token = "Delete"; return true;
            case PhysicalKey.Home: token = "Home"; return true;
            case PhysicalKey.End: token = "End"; return true;
            case PhysicalKey.PageUp: token = "PageUp"; return true;
            case PhysicalKey.PageDown: token = "PageDown"; return true;
            case PhysicalKey.ArrowLeft: token = "Left"; return true;
            case PhysicalKey.ArrowRight: token = "Right"; return true;
            case PhysicalKey.ArrowUp: token = "Up"; return true;
            case PhysicalKey.ArrowDown: token = "Down"; return true;
            case PhysicalKey.Minus: token = "-"; return true;
            case PhysicalKey.Equal: token = "="; return true;
            case PhysicalKey.BracketLeft: token = "["; return true;
            case PhysicalKey.BracketRight: token = "]"; return true;
            case PhysicalKey.Backslash: token = "\\"; return true;
            case PhysicalKey.Semicolon: token = ";"; return true;
            case PhysicalKey.Quote: token = "'"; return true;
            case PhysicalKey.Backquote: token = "`"; return true;
            case PhysicalKey.Comma: token = ","; return true;
            case PhysicalKey.Period: token = "."; return true;
            case PhysicalKey.Slash: token = "/"; return true;
        }

        // Fall back to the logical key for layouts/tools that only populate Key.
        if (logical == " ") { token = "Space"; return true; }
        if (logical.Length > 0 && !logical.Equals("Unidentified", StringComparison.OrdinalIgnoreCase))
        {
            token = logical;
            return true;
        }
        error = Awaf.Core.Loc.T("无法识别的按键。");
        return false;
    }
}
