using System.Globalization;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>Modal host for prompts, confirmations, properties, shortcuts and about panels.</summary>
public sealed class DialogOverlay : Component
{
    readonly State<bool> _busy = new(false);

    protected override void OnMount()
    {
        base.OnMount();
        if (TryUse<AwafStore>(out var store) && store.Dialog.Peek()?.Kind == DialogKind.Prompt)
            store.FocusLater(store.DialogInputRef);
    }

    async Task RunConfirmAsync(AwafStore store, DialogState dialog)
    {
        if (_busy.Peek()) return;
        _busy.Value = true;
        try
        {
            string value = dialog.Kind == DialogKind.Prompt ? store.DialogInput.Peek() : "";
            await store.SubmitDialogAsync(dialog.Kind == DialogKind.Prompt ? value : "").ConfigureAwait(true);
        }
        finally
        {
            _busy.Value = false;
        }
    }

    void Dismiss(AwafStore store)
    {
        if (_busy.Peek()) return;
        store.CloseDialog();
        store.FocusListSoon();
    }

    protected override Node Build()
    {
        var store = Use<AwafStore>();
        var dialog = store.Dialog.Value;
        if (dialog is null) return new Div();

        string widthClass = dialog.Kind switch
        {
            DialogKind.Properties => " modal-wide",
            DialogKind.Shortcuts => " modal-wide",
            DialogKind.About => " modal-wide",
            _ => "",
        };
        var panelChildren = new NodeList();
        Action? primaryAction = null;
        string primaryLabel = dialog.ConfirmLabel;
        bool primaryDanger = dialog.Danger;

        switch (dialog.Kind)
        {
            case DialogKind.Prompt:
            {
                panelChildren.Add(new Div
                {
                    Class = (ClassValue)"modal-head",
                    Children =
                    [
                        new Div { Class = (ClassValue)"modal-icon tone-teal", Children = [Ui.Glyph(UiIcons.Pencil, "18px")] },
                        new Div
                        {
                            Class = (ClassValue)"modal-head-text",
                            Children =
                            [
                                new Text(dialog.Title) { Class = (ClassValue)"modal-title" },
                                new Text(dialog.Message) { Class = (ClassValue)"modal-message" },
                            ],
                        },
                    ],
                });
                var input = new Input
                {
                    Id = "dialog-input",
                    Ref = store.DialogInputRef,
                    Class = (ClassValue)"modal-input",
                    Value = store.DialogInput.Value,
                    Placeholder = dialog.Placeholder,
                    OnInput = e => store.DialogInput.Value = e.Value,
                    OnSubmit = __ => _ = RunConfirmAsync(store, dialog),
                    OnKeyDown = e =>
                    {
                        if (e.Key.Equals("Escape", StringComparison.OrdinalIgnoreCase))
                        {
                            e.PreventDefault();
                            e.StopPropagation();
                            Dismiss(store);
                        }
                    },
                };
                panelChildren.Add(input);
                primaryAction = () => _ = RunConfirmAsync(store, dialog);
                break;
            }
            case DialogKind.Confirm:
            {
                panelChildren.Add(new Div
                {
                    Class = (ClassValue)"modal-head",
                    Children =
                    [
                        new Div { Class = (ClassValue)("modal-icon " + (dialog.Danger ? "tone-coral" : "tone-teal")), Children = [Ui.Glyph(dialog.Danger ? UiIcons.Alert : UiIcons.InfoCircle, "20px")] },
                        new Div
                        {
                            Class = (ClassValue)"modal-head-text",
                            Children =
                            [
                                new Text(dialog.Title) { Class = (ClassValue)"modal-title" },
                                new Text(dialog.Message) { Class = (ClassValue)"modal-message" },
                            ],
                        },
                    ],
                });
                primaryAction = () => _ = RunConfirmAsync(store, dialog);
                break;
            }
            case DialogKind.Properties:
                panelChildren.Add(BuildProperties(store, dialog));
                break;
            case DialogKind.Shortcuts:
                panelChildren.Add(BuildShortcuts(store, dialog));
                break;
            case DialogKind.About:
                panelChildren.Add(BuildAbout(store, dialog));
                break;
        }

        if (dialog.Kind is DialogKind.Prompt or DialogKind.Confirm)
        {
            bool busy = _busy.Value;
            var actions = new Div { Class = (ClassValue)"modal-actions" };
            actions.Children.Add(Ui.Button("dialog-cancel", "取消", _ => Dismiss(store), "btn", disabled: busy));
            string cls = "btn " + (primaryDanger ? "danger-solid" : "primary");
            if (dialog.Kind == DialogKind.Prompt)
                actions.Children.Add(Ui.Button("dialog-confirm", busy ? "处理中…" : primaryLabel, _ => primaryAction?.Invoke(), cls, disabled: busy));
            else
                actions.Children.Add(Ui.Button("dialog-confirm", busy ? "处理中…" : primaryLabel, _ => primaryAction?.Invoke(), cls, disabled: busy));
            panelChildren.Add(actions);
        }

        var panel = new Div
        {
            Class = (ClassValue)("modal" + widthClass),
            OnPointerDown = e => e.StopPropagation(),
            OnClick = e => e.StopPropagation(),
            OnKeyDown = e =>
            {
                if (!e.Key.Equals("Escape", StringComparison.OrdinalIgnoreCase)) return;
                e.PreventDefault();
                e.StopPropagation();
                Dismiss(store);
            },
            Children = panelChildren,
        };

        return new Div
        {
            Class = (ClassValue)(ThemeRuntime.ScopeClass(store) + " overlay-layer modal-backdrop"),
            OnPointerDown = e =>
            {
                if (ReferenceEquals(e.Target, e.CurrentTarget)) Dismiss(store);
            },
            Children = [panel],
        };
    }

    static Node BuildProperties(AwafStore store, DialogState dialog)
    {
        var children = new NodeList();
        string path = dialog.PropertyPath ?? "";
        FileEntry? entry = null;
        string? missing = null;
        try
        {
            if (path.Length > 0 && PathUtil.Exists(path)) entry = DirectoryLister.FromPath(path);
            else missing = "项目不存在或已被移动。";
        }
        catch (Exception ex) { missing = ex.Message; }

        if (entry is null)
        {
            children.Add(new Div
            {
                Class = (ClassValue)"modal-head",
                Children =
                [
                    new Div { Class = (ClassValue)"modal-icon tone-coral", Children = [Ui.Glyph(UiIcons.AlertCircle, "20px")] },
                    new Div
                    {
                        Class = (ClassValue)"modal-head-text",
                        Children =
                        [
                            new Text("属性") { Class = (ClassValue)"modal-title" },
                            new Text(missing ?? "无法读取此项目。") { Class = (ClassValue)"modal-message" },
                        ],
                    },
                ],
            });
            children.Add(new Div { Class = (ClassValue)"modal-actions", Children = [Ui.Button("dialog-close", "关闭", _ => { store.CloseDialog(); store.FocusListSoon(); }, "btn primary")] });
            return new Div { Class = (ClassValue)"modal-inner", Children = children };
        }

        string displayName = entry.DisplayName(true);
        string attributesText = BuildAttributes(path, entry.IsDirectory);
        var meta = new Div { Class = (ClassValue)"prop-grid" };
        meta.Children.Add(PropRow("类型", entry.TypeName));
        meta.Children.Add(PropRow("大小", entry.IsDirectory ? "—（文件夹）" : $"{Formatting.Size(entry.Size)}（{entry.Size.ToString("N0", CultureInfo.InvariantCulture)} 字节）"));
        meta.Children.Add(PropRow("修改时间", Formatting.FullDate(entry.Modified)));
        meta.Children.Add(PropRow("创建时间", Formatting.FullDate(entry.Created)));
        meta.Children.Add(PropRow("属性", attributesText));
        meta.Children.Add(PropRow("位置", entry.Path, "wrap mono"));
        if (!string.IsNullOrEmpty(entry.LinkTarget)) meta.Children.Add(PropRow("链接目标", entry.LinkTarget!, "wrap mono"));

        children.Add(new Div
        {
            Class = (ClassValue)"modal-head",
            Children =
            [
                new Div { Class = (ClassValue)("modal-icon big tone-" + FileVisuals.Tone(entry.Kind)), Children = [Ui.Glyph(UiIcons.ForKind(entry.Kind), "24px")] },
                new Div
                {
                    Class = (ClassValue)"modal-head-text",
                    Children =
                    [
                        new Text(displayName) { Class = (ClassValue)"modal-title prop-name" },
                        new Text(entry.TypeName) { Class = (ClassValue)"modal-message" },
                    ],
                },
                new Div { Class = (ClassValue)"flex-spacer" },
                Ui.IconButton("prop-copy-path", UiIcons.Copy, "复制完整路径", _ => store.CopyPathToClipboard(entry.Path), "icon-btn", size: "15px"),
            ],
        });
        children.Add(meta);

        if (!entry.IsDirectory)
        {
            var hash = store.HashState.Value;
            var hashCard = new Div { Class = (ClassValue)"prop-hash" };
            hashCard.Children.Add(new Text("SHA-256") { Class = (ClassValue)"prop-hash-label" });
            if (hash is null || hash.Computing)
                hashCard.Children.Add(new Text("正在计算文件哈希…") { Class = (ClassValue)"prop-hash-value muted" });
            else if (!string.IsNullOrEmpty(hash.Error))
                hashCard.Children.Add(new Text(hash.Error) { Class = (ClassValue)"prop-hash-value muted" });
            else
                hashCard.Children.Add(new Text(hash.Value ?? "—") { Class = (ClassValue)"prop-hash-value" });
            children.Add(hashCard);
        }

        children.Add(new Div
        {
            Class = (ClassValue)"modal-actions",
            Children =
            [
                Ui.Button("prop-reveal", "在文件资源管理器中显示", _ => { store.RevealInExplorer(entry.Path); store.CloseDialog(); }, "btn"),
                Ui.Button("dialog-close", "关闭", _ => { store.CloseDialog(); store.FocusListSoon(); }, "btn primary"),
            ],
        });
        return new Div { Class = (ClassValue)"modal-inner", Children = children };
    }

    static string BuildAttributes(string path, bool isDirectory)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            var parts = new List<string>();
            if (isDirectory) parts.Add("文件夹");
            if ((attrs & FileAttributes.ReadOnly) != 0) parts.Add("只读");
            if ((attrs & FileAttributes.Hidden) != 0) parts.Add("隐藏");
            if ((attrs & FileAttributes.System) != 0) parts.Add("系统");
            if ((attrs & FileAttributes.ReparsePoint) != 0) parts.Add("重解析点");
            if ((attrs & FileAttributes.Archive) != 0 && !isDirectory) parts.Add("存档");
            return parts.Count == 0 ? "普通" : string.Join("、", parts);
        }
        catch { return "未知"; }
    }

    static Node PropRow(string key, string value, string valueClass = "")
    {
        return new Div
        {
            Class = (ClassValue)"prop-row",
            Children =
            [
                new Text(key) { Class = (ClassValue)"prop-key" },
                new Text(value) { Class = (ClassValue)("prop-val" + (valueClass.Length > 0 ? " " + valueClass : "")) },
            ],
        };
    }

    static Node BuildShortcuts(AwafStore store, DialogState dialog)
    {
        var list = new Div { Class = (ClassValue)"shortcut-list" };
        foreach (var item in AwafStore.ShortcutList)
        {
            list.Children.Add(new Div
            {
                Class = (ClassValue)"shortcut-row",
                Children =
                [
                    new Div { Class = (ClassValue)"shortcut-keys", Children = [new Text(item.Keys)] },
                    new Text(item.Description) { Class = (ClassValue)"shortcut-desc" },
                ],
            });
        }
        return new Div
        {
            Class = (ClassValue)"modal-inner",
            Children = new NodeList
            {
                new Div
                {
                    Class = (ClassValue)"modal-head",
                    Children =
                    [
                        new Div { Class = (ClassValue)"modal-icon tone-violet", Children = [Ui.Glyph(UiIcons.Keyboard, "20px")] },
                        new Div
                        {
                            Class = (ClassValue)"modal-head-text",
                            Children =
                            [
                                new Text(dialog.Title) { Class = (ClassValue)"modal-title" },
                                new Text(dialog.Message) { Class = (ClassValue)"modal-message" },
                            ],
                        },
                        new Div { Class = (ClassValue)"flex-spacer" },
                        Ui.IconButton("dialog-x", UiIcons.Close, "关闭", _ => { store.CloseDialog(); store.FocusListSoon(); }, "icon-btn", size: "15px"),
                    ],
                },
                list,
                new Div
                {
                    Class = (ClassValue)"modal-actions",
                    Children = [Ui.Button("dialog-close", "知道了", _ => { store.CloseDialog(); store.FocusListSoon(); }, "btn primary")],
                },
            },
        };
    }

    static Node BuildAbout(AwafStore store, DialogState dialog)
    {
        var chips = new Div { Class = (ClassValue)"about-chips" };
        foreach (string chip in new[] { "C# 15", ".NET 10", "AwAUI 0.2.26", "Windows", "xUnit", "NativeAOT ready" })
            chips.Children.Add(new Div { Class = (ClassValue)"about-chip", Children = [new Text(chip)] });

        var features = new Div { Class = (ClassValue)"about-features" };
        foreach (var (icon, title, text) in new (AwAUI.Svg.SvgDocument, string, string)[]
        {
            (UiIcons.Zap, "实时同步与异步浏览", "目录枚举、搜索与预览均离开 UI 线程；外部变更去抖后静默刷新，不打断筛选与预览。"),
            (UiIcons.Eye, "预览、ZIP 摘要与 Quick Look", "图片、文本、Markdown 源码、ZIP 压缩包条目、目录与 SHA-256 信息即时呈现。"),
            (UiIcons.Layers, "标签页与批量重命名", "可固定、可恢复的垂直标签页；多选后按 {name}_{n} 模板批量改名，并可一键撤销。"),
            (UiIcons.Shield, "本地优先", "没有账号、遥测或广告；设置与最近记录只保存在本机。"),
        })
        {
            features.Children.Add(new Div
            {
                Class = (ClassValue)"about-feature",
                Children =
                [
                    new Div { Class = (ClassValue)"about-feature-icon", Children = [Ui.Glyph(icon, "16px")] },
                    new Div
                    {
                        Class = (ClassValue)"about-feature-text",
                        Children =
                        [
                            new Text(title) { Class = (ClassValue)"about-feature-title" },
                            new Text(text) { Class = (ClassValue)"about-feature-sub" },
                        ],
                    },
                ],
            });
        }

        return new Div
        {
            Class = (ClassValue)"modal-inner",
            Children = new NodeList
            {
                new Div
                {
                    Class = (ClassValue)"about-hero",
                    Children =
                    [
                        new Image { Source = AppIcon.Source, Width = 76, Height = 76, Alt = "Awaf 图标", Class = (ClassValue)"about-logo" },
                        new Div
                        {
                            Class = (ClassValue)"about-hero-text",
                            Children =
                            [
                                new Div
                                {
                                    Class = (ClassValue)"about-title-row",
                                    Children =
                                    [
                                        new Text("Awaf") { Class = (ClassValue)"about-title" },
                                        new Text("v0.2.1 · Pulse") { Class = (ClassValue)"about-version" },
                                    ],
                                },
                                new Text("Orbit through your files.") { Class = (ClassValue)"about-tagline" },
                                new Text("用 C# 与 AwAUI 打造的原生 Windows 文件资源管理器。") { Class = (ClassValue)"about-sub" },
                            ],
                        },
                        new Div { Class = (ClassValue)"flex-spacer" },
                        Ui.IconButton("dialog-x", UiIcons.Close, "关闭", _ => { store.CloseDialog(); store.FocusListSoon(); }, "icon-btn", size: "15px"),
                    ],
                },
                chips,
                features,
                new Text("Awaf 是独立项目：参考 Arke 的公开产品形态与 Awam 的 AwAUI 工程实践实现，不包含二者的源码、图标或媒体资源。图标来自项目自定义的“未来玻璃感轨道文件夹”素材。") { Class = (ClassValue)"about-note" },
                new Div
                {
                    Class = (ClassValue)"modal-actions",
                    Children =
                    [
                        Ui.IconTextButton("about-shortcuts", UiIcons.Keyboard, "键盘快捷键", _ => { store.Dialog.Value = new DialogState(DialogKind.Shortcuts, "键盘快捷键", "所有常用操作都可以脱离鼠标完成。"); }, "btn", iconSize: "14px"),
                        Ui.Button("dialog-close", "关闭", _ => { store.CloseDialog(); store.FocusListSoon(); }, "btn primary"),
                    ],
                },
            },
        };
    }
}

/// <summary>Right-side preferences sheet: appearance, browsing behavior, preview and about.</summary>
public sealed class SettingsOverlay : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        if (!store.SettingsOpen.Value) return new Div();
        _ = store.IsLight.Value;
        _ = store.Accent.Value;
        _ = store.ShowHidden.Value;
        _ = store.ShowExtensions.Value;
        _ = store.FoldersFirst.Value;
        _ = store.ShowPreview.Value;
        _ = store.ReduceMotion.Value;
        _ = store.SingleClickOpen.Value;
        _ = store.ViewMode.Value;

        var body = new Div { Class = (ClassValue)"settings-scroll" };

        // Appearance
        var themeSeg = new Div { Class = (ClassValue)"seg settings-seg" };
        themeSeg.Children.Add(SegButton("set-theme-dark", UiIcons.Moon, "深色", !store.IsLight.Value, () => store.SetLight(false)));
        themeSeg.Children.Add(SegButton("set-theme-light", UiIcons.Sun, "浅色", store.IsLight.Value, () => store.SetLight(true)));

        var accentRow = new Div { Class = (ClassValue)"accent-row" };
        foreach (var accent in ThemeRuntime.Accents)
        {
            string captured = accent.Id;
            bool active = string.Equals(ThemeRuntime.NormalizeAccent(store.Accent.Value), captured, StringComparison.OrdinalIgnoreCase);
            var swatch = new AwAUI.UI.Button
            {
                Id = "accent-" + captured,
                Class = (ClassValue)("accent-swatch" + (active ? " is-active" : "")),
                OnClick = _ => store.SetAccent(captured),
                Children =
                [
                    new Div { Class = (ClassValue)"accent-dot", Style = $"background-color:{accent.Color};" },
                    new Text(accent.Label) { Class = (ClassValue)"accent-name" },
                ],
            };
            swatch.Attributes["title"] = "强调色：" + accent.Label;
            swatch.Attributes["aria-label"] = "强调色：" + accent.Label;
            accentRow.Children.Add(swatch);
        }

        body.Children.Add(Section("外观", "Appearance",
            Row("主题", "深海极光为默认的深色外观，可切换为晨雾白。", themeSeg),
            new Div { Class = (ClassValue)"set-row vertical", Children = [new Div { Class = (ClassValue)"set-text", Children = [new Text("强调色") { Class = (ClassValue)"set-title" }, new Text("影响选中状态、进度条、图标与轨道插画。") { Class = (ClassValue)"set-desc" }] }, accentRow] },
            ToggleRow("set-reduce-motion", "减少动效", "关闭装饰性过渡与动画。", store.ReduceMotion.Value, store.ToggleReduceMotion)));

        // Browsing
        var viewSeg = new Div { Class = (ClassValue)"seg settings-seg" };
        viewSeg.Children.Add(SegButton("set-view-details", UiIcons.List, "详细信息", store.ViewMode.Value == ViewMode.Details, () => store.SetViewMode(ViewMode.Details)));
        viewSeg.Children.Add(SegButton("set-view-icons", UiIcons.Grid, "图标", store.ViewMode.Value == ViewMode.Icons, () => store.SetViewMode(ViewMode.Icons)));
        body.Children.Add(Section("浏览", "Browsing",
            ToggleRow("set-hidden", "显示隐藏文件", "显示具有“隐藏”或“系统”属性的项目。", store.ShowHidden.Value, store.ToggleHidden),
            ToggleRow("set-ext", "显示文件扩展名", "关闭后，常规文件的扩展名会被隐藏；快捷方式始终显示完整名称。", store.ShowExtensions.Value, store.ToggleShowExtensions),
            ToggleRow("set-folders", "文件夹优先", "排序时始终把文件夹放在文件之前。", store.FoldersFirst.Value, store.ToggleFoldersFirst),
            ToggleRow("set-single-click", "单击打开项目", "无需双击，单击即可打开文件夹与文件。", store.SingleClickOpen.Value, store.ToggleSingleClickOpen),
            Row("默认视图", "切换标签页时使用的浏览方式。", viewSeg)));

        // Preview
        body.Children.Add(Section("预览窗格", "Preview",
            ToggleRow("set-preview", "显示预览窗格", "在文件列表右侧显示图片、文本与元数据预览。", store.ShowPreview.Value, store.TogglePreview)));

        // About card
        body.Children.Add(new Div
        {
            Class = (ClassValue)"settings-about",
            Children =
            [
                new Image { Source = AppIcon.Source, Width = 46, Height = 46, Alt = "Awaf 图标", Class = (ClassValue)"settings-about-logo" },
                new Div
                {
                    Class = (ClassValue)"settings-about-text",
                    Children =
                    [
                        new Text("Awaf · Orbit") { Class = (ClassValue)"settings-about-title" },
                        new Text("版本 0.2.1 · C# 15 · .NET 10 · AwAUI 0.2.26") { Class = (ClassValue)"settings-about-sub" },
                    ],
                },
                new Div { Class = (ClassValue)"flex-spacer" },
                Ui.IconButton("settings-shortcuts", UiIcons.Keyboard, "键盘快捷键", _ => { store.CloseSettings(); store.OpenShortcutsDialog(); }, "icon-btn", size: "15px"),
                Ui.IconButton("settings-about", UiIcons.Info, "关于 Awaf", _ => { store.CloseSettings(); store.OpenAboutDialog(); }, "icon-btn", size: "15px"),
            ],
        });

        var drawer = new Div
        {
            Class = (ClassValue)"settings-drawer",
            OnPointerDown = e => e.StopPropagation(),
            OnClick = e => e.StopPropagation(),
            OnKeyDown = e =>
            {
                if (!e.Key.Equals("Escape", StringComparison.OrdinalIgnoreCase)) return;
                e.PreventDefault();
                e.StopPropagation();
                store.CloseSettings();
                store.FocusListSoon();
            },
            Children =
            [
                new Div
                {
                    Class = (ClassValue)"settings-head",
                    Children =
                    [
                        new Div { Class = (ClassValue)"settings-head-icon", Children = [Ui.Glyph(UiIcons.Settings, "18px")] },
                        new Div
                        {
                            Class = (ClassValue)"settings-head-text",
                            Children =
                            [
                                new Text("设置") { Class = (ClassValue)"settings-title" },
                                new Text("PREFERENCES") { Class = (ClassValue)"settings-tag" },
                            ],
                        },
                        new Div { Class = (ClassValue)"flex-spacer" },
                        Ui.IconButton("settings-close", UiIcons.Close, "关闭设置 (Esc)", _ => { store.CloseSettings(); store.FocusListSoon(); }, "icon-btn settings-close", size: "15px"),
                    ],
                },
                body,
                new Div
                {
                    Class = (ClassValue)"settings-foot",
                    Children =
                    [
                        Ui.Glyph(UiIcons.Shield, "13px"),
                        new Text("所有设置只保存在本机，不联网、不收集遥测。") { Class = (ClassValue)"settings-foot-text" },
                    ],
                },
            ],
        };

        return new Div
        {
            Class = (ClassValue)(ThemeRuntime.ScopeClass(store) + " overlay-layer settings-backdrop"),
            OnPointerDown = e =>
            {
                if (ReferenceEquals(e.Target, e.CurrentTarget)) { store.CloseSettings(); store.FocusListSoon(); }
            },
            Children = [drawer],
        };
    }

    static Node Section(string title, string tag, params Node[] rows)
    {
        var section = new Div { Class = (ClassValue)"set-section" };
        section.Children.Add(new Div
        {
            Class = (ClassValue)"set-section-head",
            Children =
            [
                new Text(title) { Class = (ClassValue)"set-section-title" },
                new Text(tag.ToUpperInvariant()) { Class = (ClassValue)"set-section-tag" },
            ],
        });
        foreach (var row in rows) section.Children.Add(row);
        return section;
    }

    static Node Row(string title, string desc, Node control)
    {
        return new Div
        {
            Class = (ClassValue)"set-row",
            Children =
            [
                new Div
                {
                    Class = (ClassValue)"set-text",
                    Children = [new Text(title) { Class = (ClassValue)"set-title" }, new Text(desc) { Class = (ClassValue)"set-desc" }],
                },
                new Div { Class = (ClassValue)"flex-spacer" },
                control,
            ],
        };
    }

    static Node ToggleRow(string id, string title, string desc, bool on, Action toggle)
    {
        var button = new AwAUI.UI.Button
        {
            Id = id,
            Class = (ClassValue)("switch" + (on ? " is-on" : "")),
            OnClick = _ => toggle(),
            Children = [new Div { Class = (ClassValue)"switch-knob" }],
        };
        button.Attributes["role"] = "switch";
        button.Attributes["aria-checked"] = on ? "true" : "false";
        button.Attributes["aria-label"] = title;
        button.Attributes["title"] = title;
        return Row(title, desc, button);
    }

    static Node SegButton(string id, AwAUI.Svg.SvgDocument icon, string label, bool active, Action onClick)
    {
        return Ui.IconTextButton(id, icon, label, _ => onClick(), active ? "seg-opt is-active" : "seg-opt", tooltip: label, iconSize: "14px");
    }
}
