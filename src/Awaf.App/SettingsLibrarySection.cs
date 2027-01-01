using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class SettingsOverlay
{
    static Node BuildLibrarySection(AwafStore store)
    {
        _ = store.LibraryVersion.Value;
        _ = store.LibraryDraftVersion.Value;
        var section = new Div
        {
            Id = "settings-library-section",
            Class = (ClassValue)"set-section lib-section",
        };

        var head = new Div
        {
            Class = (ClassValue)"set-section-head lib-section-head",
            Children =
            [
                new Text(Awaf.Core.Loc.T("聚合目录")) { Class = (ClassValue)"set-section-title" },
                new Text("LIBRARIES") { Class = (ClassValue)"set-section-tag" },
                new Div { Class = (ClassValue)"flex-spacer" },
                Ui.Button("lib-reset-all", Awaf.Core.Loc.T("全部恢复默认"), _ => store.ResetAllLibraries(), "btn sm lib-reset-all", tooltip: Awaf.Core.Loc.T("恢复下载、文档、图片、音乐、视频的默认来源与启用状态")),
            ],
        };
        section.Children.Add(head);
        section.Children.Add(new Text(Awaf.Core.Loc.T("把多个来源文件夹聚合成 下载 / 文档 / 图片 / 音乐 / 视频 虚拟视图。来源改动会立即刷新已打开的聚合视图；聚合视图只读，不会在虚拟位置写入文件。"))
        {
            Class = (ClassValue)"set-desc lib-section-desc",
        });

        foreach (var library in store.LibraryCollections)
            section.Children.Add(BuildLibraryCard(store, library));

        return section;
    }

    static Node BuildLibraryCard(AwafStore store, LibraryCollection library)
    {
        string id = library.Id;
        var card = new Div
        {
            Id = "lib-card-" + id,
            Class = (ClassValue)("lib-card" + (library.Enabled ? "" : " is-disabled")),
        };

        var head = new Div { Class = (ClassValue)"lib-card-head" };
        head.Children.Add(new Div
        {
            Class = (ClassValue)("lib-card-icon tone-" + LibraryCatalog.Tone(id)),
            Children = [Ui.Glyph(UiIcons.ForKey(LibraryCatalog.IconKey(id)), "16px")],
        });
        head.Children.Add(new Div
        {
            Class = (ClassValue)"lib-card-title-wrap",
            Children =
            [
                new Text(LibraryCatalog.DisplayName(library)) { Id = "lib-name-" + id, Class = (ClassValue)"lib-card-title" },
                new Text(Awaf.Core.Loc.T($"{CategoryHint(id)} · {library.Directories.Count}/{LibraryCatalog.MaxSourcesPerLibrary} 个来源"))
                {
                    Id = "lib-sub-" + id,
                    Class = (ClassValue)"lib-card-sub",
                },
            ],
        });
        head.Children.Add(new Div { Class = (ClassValue)"flex-spacer" });

        var toggle = new AwAUI.UI.Button
        {
            Id = "lib-enabled-" + id,
            Class = (ClassValue)("switch" + (library.Enabled ? " is-on" : "")),
            OnClick = _ => store.SetLibraryEnabled(id, !library.Enabled),
            Children = [new Div { Class = (ClassValue)"switch-knob" }],
        };
        toggle.Attributes["role"] = "switch";
        toggle.Attributes["aria-checked"] = library.Enabled ? "true" : "false";
        string displayName = LibraryCatalog.DisplayName(library);
        toggle.Attributes["aria-label"] = Awaf.Core.Loc.T("启用") + displayName + Awaf.Core.Loc.T("聚合分类");
        toggle.Attributes["title"] = library.Enabled ? Awaf.Core.Loc.T($"关闭「{displayName}」聚合显示") : Awaf.Core.Loc.T($"启用「{displayName}」聚合显示");
        head.Children.Add(toggle);
        card.Children.Add(head);

        var sources = new Div { Class = (ClassValue)"lib-sources" };
        for (int i = 0; i < library.Directories.Count; i++)
        {
            int index = i;
            string directory = library.Directories[i];
            bool exists = false;
            try { exists = Directory.Exists(directory); } catch { }
            var row = new Div
            {
                Id = "lib-source-row-" + id + "-" + index,
                Class = (ClassValue)("lib-source-row" + (exists ? "" : " is-missing")),
            };
            row.Children.Add(new Div
            {
                Class = (ClassValue)"lib-source-icon",
                Children = [Ui.Glyph(exists ? UiIcons.Folder : UiIcons.Alert, "13px")],
            });
            var pathText = new Text(directory)
            {
                Id = "lib-source-" + id + "-" + index,
                Class = (ClassValue)"lib-source-path",
            };
            row.Children.Add(pathText);
            if (!exists) row.Children.Add(new Text(Awaf.Core.Loc.T("不存在")) { Class = (ClassValue)"lib-source-missing" });
            row.Children.Add(Ui.IconButton($"lib-remove-{id}-{index}", UiIcons.Close, Awaf.Core.Loc.T("移除该来源文件夹"), _ => store.RemoveLibraryDirectoryAt(id, index), "icon-btn lib-source-remove", size: "12px"));
            row.Attributes["title"] = directory + (exists ? "" : Awaf.Core.Loc.T("（文件夹不存在，请检查磁盘或移除）"));
            sources.Children.Add(row);
        }
        if (library.Directories.Count == 0)
        {
            sources.Children.Add(new Text(Awaf.Core.Loc.T("尚未添加来源文件夹，可在下方输入路径添加。"))
            {
                Id = "lib-empty-" + id,
                Class = (ClassValue)"lib-empty",
            });
        }
        card.Children.Add(sources);

        var addRow = new Div { Class = (ClassValue)"lib-add-row" };
        addRow.Children.Add(new Input
        {
            Id = "lib-input-" + id,
            Class = (ClassValue)"lib-input",
            Value = store.LibraryInput(id),
            Placeholder = Awaf.Core.Loc.T(@"输入来源文件夹完整路径，例如 D:\资料 或 ~\Documents"),
            OnInput = e => store.SetLibraryDraft(id, e.Value),
            OnSubmit = _ => AddLibraryFromInput(store, id),
        });
        addRow.Children.Add(Ui.Button("lib-add-" + id, Awaf.Core.Loc.T("添加"), _ => AddLibraryFromInput(store, id), "btn sm lib-add-btn", tooltip: Awaf.Core.Loc.T("添加来源文件夹（必须已存在）")));
        addRow.Children.Add(Ui.Button("lib-reset-" + id, Awaf.Core.Loc.T("恢复默认"), _ => store.ResetLibrary(id), "btn sm lib-reset-btn", tooltip: Awaf.Core.Loc.T("恢复该分类的默认来源与启用状态")));
        card.Children.Add(addRow);

        return card;
    }

    static void AddLibraryFromInput(AwafStore store, string id)
    {
        store.AddLibraryDirectory(id, store.LibraryInput(id));
    }

    static string CategoryHint(string id) => LibraryCatalog.NormalizeId(id) switch
    {
        LibraryCatalog.DownloadsId => Awaf.Core.Loc.T("下载目录的全部文件"),
        LibraryCatalog.DocumentsId => Awaf.Core.Loc.T("文档 / 表格 / 演示 / PDF / 文本 / 代码"),
        LibraryCatalog.PicturesId => Awaf.Core.Loc.T("图片文件"),
        LibraryCatalog.MusicId => Awaf.Core.Loc.T("音频文件"),
        LibraryCatalog.VideosId => Awaf.Core.Loc.T("视频文件"),
        _ => Awaf.Core.Loc.T("聚合文件"),
    };
}
