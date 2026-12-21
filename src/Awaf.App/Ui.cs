using AwAUI.Svg;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Small helpers for composing code-first AwAUI trees without noisy casts.</summary>
public static class Ui
{
    public static AwAUI.UI.Button Button(string id, string label, Action<PointerEvent> onClick, string cls = "btn", bool disabled = false, string? tooltip = null)
    {
        var button = new AwAUI.UI.Button
        {
            Id = id,
            Class = (ClassValue)(disabled ? cls + " disabled" : cls),
            Disabled = disabled,
            OnClick = disabled ? null : onClick,
            Children = [new Text(label)],
        };
        button.Attributes["aria-label"] = tooltip ?? label;
        if (tooltip is not null) button.Attributes["title"] = tooltip;
        if (disabled) button.Attributes["aria-disabled"] = "true";
        return button;
    }

    public static AwAUI.UI.Button IconButton(string id, SvgDocument icon, string tooltip, Action<PointerEvent> onClick, string cls = "icon-btn", bool disabled = false, string size = "16px")
    {
        var button = new AwAUI.UI.Button
        {
            Id = id,
            Class = (ClassValue)(disabled ? cls + " disabled" : cls),
            Disabled = disabled,
            OnClick = disabled ? null : onClick,
            Children = [new Icon(icon) { Size = size }],
        };
        button.Attributes["aria-label"] = tooltip;
        button.Attributes["title"] = tooltip;
        if (disabled) button.Attributes["aria-disabled"] = "true";
        return button;
    }

    public static AwAUI.UI.Button IconTextButton(string id, SvgDocument icon, string label, Action<PointerEvent> onClick, string cls = "btn", bool disabled = false, string? tooltip = null, string iconSize = "15px")
    {
        var button = new AwAUI.UI.Button
        {
            Id = id,
            Class = (ClassValue)(disabled ? cls + " disabled" : cls),
            Disabled = disabled,
            OnClick = disabled ? null : onClick,
            Children = [new Icon(icon) { Size = iconSize }, new Text(label)],
        };
        button.Attributes["aria-label"] = tooltip ?? label;
        if (tooltip is not null) button.Attributes["title"] = tooltip;
        if (disabled) button.Attributes["aria-disabled"] = "true";
        return button;
    }

    public static Text T(string? text, string cls = "") => new(text) { Class = (ClassValue)cls };

    public static Icon Glyph(SvgDocument icon, string size = "16px", string cls = "") =>
        new(icon) { Size = size, Class = (ClassValue)cls };

    public static Div Box(string cls, params Node?[] children)
    {
        var div = new Div { Class = (ClassValue)cls };
        foreach (var child in children)
            if (child is not null) div.Children.Add(child);
        return div;
    }

    public static Div KV(string key, string value, string valueClass = "")
    {
        return new Div
        {
            Class = (ClassValue)"kv",
            Children =
            [
                new Text(key) { Class = (ClassValue)"kv-key" },
                new Text(value) { Class = (ClassValue)(valueClass.Length > 0 ? "kv-val " + valueClass : "kv-val") },
            ],
        };
    }

    public static string Cx(params (string Name, bool On)[] parts)
    {
        var list = new List<string>(parts.Length);
        foreach (var (name, on) in parts)
            if (on && !string.IsNullOrEmpty(name)) list.Add(name);
        return string.Join(' ', list);
    }
}
