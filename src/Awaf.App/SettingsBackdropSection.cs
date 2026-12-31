using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class SettingsOverlay
{
    static Node BuildBackdropBlock(AwafStore store)
    {
        _ = store.BackdropImagePath.Value;
        _ = store.BackdropOpacity.Value;
        _ = store.BackdropVersion.Value;
        _ = store.BackdropError.Value;
        _ = store.ThemeBackdropDraft.Value;

        string path = store.BackdropImagePath.Value;
        string error = store.BackdropError.Value;
        double opacity = ThemeRuntime.NormalizeBackdropOpacity(store.BackdropOpacity.Value);

        var block = new Div
        {
            Id = "theme-backdrop-section",
            Class = (ClassValue)"theme-backdrop-block",
        };
        block.Attributes["title"] = Awaf.Core.Loc.T("背景图：PNG / JPG / JPEG / WebP / BMP，最大 16 MB");

        var row = new Div { Class = (ClassValue)"theme-backdrop-row" };
        row.Children.Add(new Text(Awaf.Core.Loc.T("背景图")) { Class = (ClassValue)"theme-backdrop-label" });
        row.Children.Add(new Input
        {
            Id = "theme-backdrop-input",
            Class = (ClassValue)"theme-backdrop-input",
            Value = store.ThemeBackdropDraft.Value,
            Placeholder = @"C:\Pictures\backdrop.jpg",
            OnInput = e => store.ThemeBackdropDraft.Value = e.Value,
            OnSubmit = _ => ApplyBackdropFromInput(store),
        });
        row.Children.Add(Ui.Button("theme-backdrop-apply", Awaf.Core.Loc.T("应用"), _ => ApplyBackdropFromInput(store), "btn sm primary"));
        row.Children.Add(Ui.Button("theme-backdrop-clear", Awaf.Core.Loc.T("清除"), _ => store.ClearBackdropImage(), "btn sm"));

        string statusText = error.Length > 0
            ? error
            : path.Length > 0
                ? Awaf.Core.Loc.T("当前：") + Path.GetFileName(path)
                : Awaf.Core.Loc.T("未设置");
        var status = new Text(statusText)
        {
            Id = "theme-backdrop-status",
            Class = (ClassValue)("theme-backdrop-status" + (error.Length > 0 ? " is-error" : "")),
        };
        status.Attributes["title"] = error.Length > 0 ? error : path.Length > 0 ? path : Awaf.Core.Loc.T("未设置背景图");
        row.Children.Add(status);

        var opacitySeg = new Div { Class = (ClassValue)"theme-seg theme-backdrop-opacity" };
        foreach (int percent in new[] { 15, 30, 45, 60 })
        {
            int captured = percent;
            bool active = Math.Abs(opacity - captured / 100.0) < 0.005;
            opacitySeg.Children.Add(SegLabelButton(
                "theme-backdrop-opacity-" + captured,
                captured + "%",
                active,
                () => store.SetBackdropOpacity(captured / 100.0),
                Awaf.Core.Loc.T($"背景图不透明度 {captured}%")));
        }
        row.Children.Add(opacitySeg);
        block.Children.Add(row);
        return block;
    }

    static void ApplyBackdropFromInput(AwafStore store)
    {
        if (!store.SetBackdropImage(store.ThemeBackdropDraft.Value, out string error))
            store.Notify(Awaf.Core.Loc.T("背景图设置失败：") + error, NoticeKind.Warning);
    }
}
