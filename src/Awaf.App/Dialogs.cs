using System.Globalization;
using Awaf.Core;
using AwAUI.Platform;
using AwAUI.Svg;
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
        if (store.Dialog.Peek()?.Kind == DialogKind.Conflict)
        {
            store.CancelConflictDialog();
            return;
        }
        store.CloseDialog();
        store.FocusListSoon();
    }

    protected override Node Build()
    {
        var store = Use<AwafStore>();
        _ = store.FolderSizeVersion.Value;
        var dialog = store.Dialog.Value;
        if (dialog is null) return new Div();

        string widthClass = dialog.Kind switch
        {
            DialogKind.Properties => " modal-wide",
            DialogKind.Shortcuts => " modal-wide",
            DialogKind.About => " modal-wide",
            DialogKind.Update => " modal-wide modal-update",
            _ => "",
        };
        var panelChildren = new NodeList();
        Action? primaryAction = null;
        string primaryLabel = string.IsNullOrEmpty(dialog.ConfirmLabel) ? Awaf.Core.Loc.T("确定") : dialog.ConfirmLabel;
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
            case DialogKind.Update:
                panelChildren.Add(BuildUpdate(store, dialog));
                break;
            case DialogKind.Conflict:
                panelChildren.Add(BuildConflict(store, dialog));
                break;
        }

        if (dialog.Kind is DialogKind.Prompt or DialogKind.Confirm)
        {
            bool busy = _busy.Value;
            var actions = new Div { Class = (ClassValue)"modal-actions" };
            actions.Children.Add(Ui.Button("dialog-cancel", Awaf.Core.Loc.T("取消"), _ => Dismiss(store), "btn", disabled: busy));
            string cls = "btn " + (primaryDanger ? "danger-solid" : "primary");
            if (dialog.Kind == DialogKind.Prompt)
                actions.Children.Add(Ui.Button("dialog-confirm", busy ? Awaf.Core.Loc.T("处理中…") : primaryLabel, _ => primaryAction?.Invoke(), cls, disabled: busy));
            else
                actions.Children.Add(Ui.Button("dialog-confirm", busy ? Awaf.Core.Loc.T("处理中…") : primaryLabel, _ => primaryAction?.Invoke(), cls, disabled: busy));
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
        panel.Attributes["role"] = "dialog";
        panel.Attributes["aria-modal"] = "true";
        panel.Attributes["aria-label"] = dialog.Title;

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

    static Node BuildConflict(AwafStore store, DialogState dialog)
    {
        var conflict = dialog.Conflict;
        bool applyAll = store.ConflictApplyAll.Value;
        var children = new NodeList
        {
            new Div
            {
                Class = (ClassValue)"modal-head",
                Children =
                [
                    new Div { Class = (ClassValue)"modal-icon tone-amber", Children = [Ui.Glyph(UiIcons.Alert, "20px")] },
                    new Div
                    {
                        Class = (ClassValue)"modal-head-text",
                        Children =
                        [
                            new Text(dialog.Title) { Class = (ClassValue)"modal-title" },
                            new Text(conflict is null ? dialog.Message : ConflictDetail(conflict)) { Class = (ClassValue)"modal-message" },
                        ],
                    },
                ],
            },
        };
        if (conflict is not null)
        {
            children.Add(new Div
            {
                Class = (ClassValue)"prop-grid",
                Children =
                [
                    PropRow(Awaf.Core.Loc.T("来源"), conflict.SourcePath, "wrap mono"),
                    PropRow(Awaf.Core.Loc.T("目标"), conflict.DestinationPath, "wrap mono"),
                ],
            });
        }
        children.Add(new Text(conflict is { IsDirectory: true }
            ? Awaf.Core.Loc.T("替换：用来源文件夹合并目标并覆盖同名文件；跳过：保留目标不改动；保留两者：自动使用新名称。")
            : Awaf.Core.Loc.T("替换：覆盖目标文件；跳过：保留目标不改动；保留两者：自动使用新名称。")) { Class = (ClassValue)"modal-message" });
        var applyRow = new Div
        {
            Id = "conflict-apply-all",
            Class = (ClassValue)"modal-check-row",
            OnClick = _ => store.ToggleConflictApplyAll(),
            Children =
            [
                new Div
                {
                    Class = (ClassValue)("switch" + (applyAll ? " is-on" : "")),
                    Children = [new Div { Class = (ClassValue)"switch-knob" }],
                },
                new Text(Awaf.Core.Loc.T("为本次操作的后续冲突应用相同选择")) { Class = (ClassValue)"modal-check-label" },
            ],
        };
        applyRow.Attributes["role"] = "checkbox";
        applyRow.Attributes["aria-checked"] = applyAll ? "true" : "false";
        applyRow.Attributes["aria-label"] = Awaf.Core.Loc.T("为本次操作的后续冲突应用相同选择");
        children.Add(applyRow);
        children.Add(new Div
        {
            Class = (ClassValue)"modal-actions modal-actions-three",
            Children =
            [
                Ui.Button("conflict-skip", Awaf.Core.Loc.T("跳过"), _ => store.ResolveConflictDialog(FileConflictDecision.Skip), "btn"),
                Ui.Button("conflict-rename", Awaf.Core.Loc.T("保留两者"), _ => store.ResolveConflictDialog(FileConflictDecision.Rename), "btn"),
                Ui.Button("conflict-replace", conflict is { IsDirectory: true } ? Awaf.Core.Loc.T("替换文件夹") : Awaf.Core.Loc.T("替换文件"), _ => store.ResolveConflictDialog(FileConflictDecision.Replace), "btn danger-solid"),
            ],
        });
        return new Div { Class = (ClassValue)"modal-inner", Children = children };
    }

    static string ConflictDetail(FileConflictInfo info)
    {
        string kind = info.IsDirectory ? Awaf.Core.Loc.T("文件夹") : Awaf.Core.Loc.T("文件");
        return Awaf.Core.Loc.T($"目标位置已存在名为“{info.Name}”的{kind}，请选择处理方式。");
    }

    static Node BuildProperties(AwafStore store, DialogState dialog)
    {
        if (dialog.PropertyRecycleEntry is { } recycleEntry)
            return RecycleUi.BuildProperties(store, recycleEntry);
        if (dialog.PropertyEntry is { } virtualEntry && !string.IsNullOrEmpty(dialog.PropertyArchivePath))
            return BuildArchiveProperties(store, virtualEntry, dialog.PropertyArchivePath!);
        var children = new NodeList();
        string path = dialog.PropertyPath ?? "";
        FileEntry? entry = null;
        string? missing = null;
        try
        {
            if (path.Length > 0 && PathUtil.Exists(path)) entry = DirectoryLister.FromPath(path);
            else missing = Awaf.Core.Loc.T("项目不存在或已被移动。");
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
                            new Text(Awaf.Core.Loc.T("属性")) { Class = (ClassValue)"modal-title" },
                            new Text(missing ?? Awaf.Core.Loc.T("无法读取此项目。")) { Class = (ClassValue)"modal-message" },
                        ],
                    },
                ],
            });
            children.Add(new Div { Class = (ClassValue)"modal-actions", Children = [Ui.Button("dialog-close", Awaf.Core.Loc.T("关闭"), _ => { store.CloseDialog(); store.FocusListSoon(); }, "btn primary")] });
            return new Div { Class = (ClassValue)"modal-inner", Children = children };
        }

        string displayName = entry.DisplayName(true);
        string attributesText = BuildAttributes(path, entry.IsDirectory);
        var meta = new Div { Class = (ClassValue)"prop-grid" };
        meta.Children.Add(PropRow(Awaf.Core.Loc.T("类型"), entry.TypeName));
        meta.Children.Add(PropRow(Awaf.Core.Loc.T("大小"), entry.IsDirectory ? store.FolderSizePropertyText(entry.Path) : Awaf.Core.Loc.T($"{Formatting.Size(entry.Size)}（{entry.Size.ToString("N0", CultureInfo.InvariantCulture)} 字节）")));
        meta.Children.Add(PropRow(Awaf.Core.Loc.T("修改时间"), Formatting.FullDate(entry.Modified)));
        meta.Children.Add(PropRow(Awaf.Core.Loc.T("创建时间"), Formatting.FullDate(entry.Created)));
        meta.Children.Add(PropRow(Awaf.Core.Loc.T("属性"), attributesText));
        meta.Children.Add(PropRow(Awaf.Core.Loc.T("位置"), entry.Path, "wrap mono"));
        if (!string.IsNullOrEmpty(entry.LinkTarget)) meta.Children.Add(PropRow(Awaf.Core.Loc.T("链接目标"), entry.LinkTarget!, "wrap mono"));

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
                Ui.IconButton("prop-copy-path", UiIcons.Copy, Awaf.Core.Loc.T("复制完整路径"), _ => store.CopyPathToClipboard(entry.Path), "icon-btn", size: "15px"),
            ],
        });
        children.Add(meta);

        if (!entry.IsDirectory)
        {
            var hash = store.HashState.Value;
            var hashCard = new Div { Class = (ClassValue)"prop-hash" };
            hashCard.Children.Add(new Text("SHA-256") { Class = (ClassValue)"prop-hash-label" });
            if (hash is null || hash.Computing)
                hashCard.Children.Add(new Text(Awaf.Core.Loc.T("正在计算文件哈希…")) { Class = (ClassValue)"prop-hash-value muted" });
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
                Ui.Button("prop-reveal", Awaf.Core.Loc.T("在文件资源管理器中显示"), _ => { store.RevealInExplorer(entry.Path); store.CloseDialog(); }, "btn"),
                Ui.Button("dialog-close", Awaf.Core.Loc.T("关闭"), _ => { store.CloseDialog(); store.FocusListSoon(); }, "btn primary"),
            ],
        });
        return new Div { Class = (ClassValue)"modal-inner", Children = children };
    }

    static Node BuildArchiveProperties(AwafStore store, FileEntry entry, string archivePath)
    {
        var children = new NodeList();
        string displayName = entry.DisplayName(true);
        var meta = new Div { Class = (ClassValue)"prop-grid" };
        meta.Children.Add(PropRow(Awaf.Core.Loc.T("类型"), entry.TypeName));
        meta.Children.Add(PropRow(Awaf.Core.Loc.T("大小"), entry.IsDirectory ? Awaf.Core.Loc.T("—（文件夹）") : Awaf.Core.Loc.T($"{Formatting.Size(entry.Size)}（{entry.Size.ToString("N0", CultureInfo.InvariantCulture)} 字节）")));
        meta.Children.Add(PropRow(Awaf.Core.Loc.T("属性"), Awaf.Core.Loc.T("只读（归档内条目）")));
        meta.Children.Add(PropRow(Awaf.Core.Loc.T("位置"), entry.Path, "wrap mono"));
        meta.Children.Add(PropRow(Awaf.Core.Loc.T("所属压缩包"), archivePath, "wrap mono"));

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
                        new Text(Awaf.Core.Loc.T("归档内条目 · 只读")) { Class = (ClassValue)"modal-message" },
                    ],
                },
                new Div { Class = (ClassValue)"flex-spacer" },
                Ui.IconButton("prop-copy-path", UiIcons.Copy, Awaf.Core.Loc.T("复制完整路径"), _ => store.CopyPathToClipboard(entry.Path), "icon-btn", size: "15px"),
            ],
        });
        children.Add(meta);

        var hashCard = new Div { Class = (ClassValue)"prop-hash" };
        hashCard.Children.Add(new Text("SHA-256") { Class = (ClassValue)"prop-hash-label" });
        hashCard.Children.Add(new Text(Awaf.Core.Loc.T("归档内条目不计算文件哈希；解压或退出归档后可查看真实文件属性。")) { Class = (ClassValue)"prop-hash-value muted" });
        children.Add(hashCard);

        children.Add(new Div
        {
            Class = (ClassValue)"modal-actions",
            Children =
            [
                Ui.Button("dialog-close", Awaf.Core.Loc.T("关闭"), _ => { store.CloseDialog(); store.FocusListSoon(); }, "btn primary"),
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
            if (isDirectory) parts.Add(Awaf.Core.Loc.T("文件夹"));
            if ((attrs & FileAttributes.ReadOnly) != 0) parts.Add(Awaf.Core.Loc.T("只读"));
            if ((attrs & FileAttributes.Hidden) != 0) parts.Add(Awaf.Core.Loc.T("隐藏"));
            if ((attrs & FileAttributes.System) != 0) parts.Add(Awaf.Core.Loc.T("系统"));
            if ((attrs & FileAttributes.ReparsePoint) != 0) parts.Add(Awaf.Core.Loc.T("重解析点"));
            if ((attrs & FileAttributes.Archive) != 0 && !isDirectory) parts.Add(Awaf.Core.Loc.T("存档"));
            return parts.Count == 0 ? Awaf.Core.Loc.T("普通") : string.Join("、", parts);
        }
        catch { return Awaf.Core.Loc.T("未知"); }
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

    static Node BuildUpdate(AwafStore store, DialogState dialog)
    {
        var snap = store.Update.Value;
        var release = snap.Latest;
        bool canSelfUpdate = store.CanSelfUpdate;
        bool skipped = release is not null && string.Equals(store.SkippedUpdateVersion.Value, release.VersionText, StringComparison.OrdinalIgnoreCase);
        _ = store.SkippedUpdateVersion.Value;
        var children = new NodeList();

        var head = new Div
        {
            Class = (ClassValue)"modal-head",
            Children =
            [
                new Div { Class = (ClassValue)"modal-icon tone-azure", Children = [Ui.Glyph(UiIcons.Download, "20px")] },
                new Div
                {
                    Class = (ClassValue)"modal-head-text",
                    Children =
                    [
                        new Div
                        {
                            Class = (ClassValue)"update-head-line",
                            Children =
                            [
                                new Text(Awaf.Core.Loc.T("软件更新")) { Class = (ClassValue)"modal-title" },
                                new Div { Class = (ClassValue)"update-ver-pill", Children = [new Text(Awaf.Core.Loc.T("当前 v") + AwafStore.CurrentVersionText)] },
                            ],
                        },
                        new Text(Awaf.Core.Loc.T($"更新来源：GitHub Releases · {UpdateService.RepoOwner}/{UpdateService.RepoName}")) { Class = (ClassValue)"update-sub" },
                    ],
                },
                new Div { Class = (ClassValue)"flex-spacer" },
                Ui.IconButton("dialog-x", UiIcons.Close, Awaf.Core.Loc.T("关闭"), _ => { store.CloseDialog(); store.FocusListSoon(); }, "icon-btn", size: "15px"),
            ],
        };
        children.Add(head);

        switch (snap.Phase)
        {
            case UpdatePhase.Checking:
            case UpdatePhase.Idle:
                children.Add(UpdateStatus("is-loading", UiIcons.Refresh, Awaf.Core.Loc.T("正在检查更新…"), Awaf.Core.Loc.T("正在向 GitHub Releases 查询最新稳定版本，请稍候。")));
                children.Add(UpdateActions(
                    Ui.Button("update-close", Awaf.Core.Loc.T("取消"), _ => { store.CloseDialog(); store.FocusListSoon(); }, "btn")));
                break;

            case UpdatePhase.UpToDate:
                children.Add(UpdateStatus("is-ok", UiIcons.CheckCircle, Awaf.Core.Loc.T($"已是最新版本 v{AwafStore.CurrentVersionText}"), Awaf.Core.Loc.T("当前安装的 Awaf 已是最新稳定版。")) );
                children.Add(UpdateFooter(Awaf.Core.Loc.T($"{UpdateService.RepoOwner}/{UpdateService.RepoName} · 发布于 {FormatPublished(release)}")));
                children.Add(UpdateActions(
                    Ui.IconTextButton("update-check", UiIcons.Refresh, Awaf.Core.Loc.T("重新检查"), __ => _ = store.CheckForUpdatesAsync(true), "btn", iconSize: "14px"),
                    Ui.IconTextButton("update-open-release", UiIcons.ExternalLink, Awaf.Core.Loc.T("打开发布页面"), _ => store.OpenUpdateReleasePage(release), "btn", iconSize: "14px"),
                    Ui.IconTextButton("update-open-pages", UiIcons.Globe, Awaf.Core.Loc.T("GitHub 主页"), _ => store.OpenGitHubPage(), "btn", iconSize: "14px"),
                    Ui.Button("update-close", Awaf.Core.Loc.T("关闭"), _ => { store.CloseDialog(); store.FocusListSoon(); }, "btn primary")));
                break;

            case UpdatePhase.Available when release is not null:
            {
                children.Add(UpdateReleaseCard(release, snap, showNotes: true));
                children.Add(UpdateStatus("", UiIcons.Sparkles, Awaf.Core.Loc.T($"发现新版本 v{release.VersionText}"),
                    canSelfUpdate
                        ? Awaf.Core.Loc.T("下载后会校验 SHA-256，校验通过即可一键重启并安装；不会覆盖用户设置。")
                        : Awaf.Core.Loc.T("当前为开发/非便携运行方式：下载后需手动运行新文件，或使用安装版 / 便携版以启用一键自动更新。")));
                children.Add(UpdateFooter(null));
                var actions = new NodeList
                {
                    Ui.IconTextButton("update-download", UiIcons.Download,
                        release.PortableAsset is null ? Awaf.Core.Loc.T("该版本无便携包") : Awaf.Core.Loc.T($"下载并安装 v{release.VersionText}"),
                        __ => _ = store.StartUpdateDownloadAsync(), "btn primary", disabled: release.PortableAsset is null, iconSize: "14px"),
                    Ui.IconTextButton("update-open-release", UiIcons.ExternalLink, Awaf.Core.Loc.T("打开发布页面"), _ => store.OpenUpdateReleasePage(release), "btn", iconSize: "14px"),
                    Ui.IconTextButton("update-open-pages", UiIcons.Globe, Awaf.Core.Loc.T("GitHub 主页"), _ => store.OpenGitHubPage(), "btn", iconSize: "14px"),
                    Ui.Button("update-skip", skipped ? Awaf.Core.Loc.T("恢复版本提示") : Awaf.Core.Loc.T("跳过此版本"), _ => store.ToggleSkipUpdateVersion(release), "btn"),
                    Ui.Button("update-close", Awaf.Core.Loc.T("稍后"), _ => { store.CloseDialog(); store.FocusListSoon(); }, "btn"),
                };
                children.Add(UpdateActions(actions));
                break;
            }

            case UpdatePhase.Downloading when release is not null:
            {
                int percent = (int)Math.Round(Math.Clamp(snap.Progress, 0, 1) * 100);
                var status = new Div
                {
                    Class = (ClassValue)"update-status-box",
                    Children =
                    [
                        new Div { Class = (ClassValue)"update-status-icon is-loading", Children = [Ui.Glyph(UiIcons.Download, "20px")] },
                        new Div
                        {
                            Class = (ClassValue)"update-status-text",
                            Children =
                            [
                                new Text(Awaf.Core.Loc.T($"正在下载 v{release.VersionText} · Awaf.exe")) { Class = (ClassValue)"update-status-title" },
                                new Text(snap.BytesTotal > 0
                                    ? $"{percent}% · {Formatting.Size(snap.BytesReceived)} / {Formatting.Size(snap.BytesTotal)}"
                                    : Awaf.Core.Loc.T($"{Formatting.Size(snap.BytesReceived)} 已下载")) { Class = (ClassValue)"update-status-sub" },
                            ],
                        },
                        new Text($"{percent}%") { Class = (ClassValue)"update-percent" },
                    ],
                };
                children.Add(status);
                children.Add(new Div
                {
                    Class = (ClassValue)"update-progress-track",
                    Children = [new Div { Class = (ClassValue)"update-progress-fill", Style = $"width:{Math.Clamp(percent, 1, 100)}%;" }],
                });
                children.Add(new Text(Awaf.Core.Loc.T($"下载位置：{store.Update.Peek().Latest?.PortableAsset?.Name ?? "Awaf.exe"} · 完成后自动校验 SHA-256；关闭窗口不会中断下载。")) { Class = (ClassValue)"update-hint" });
                children.Add(UpdateFooter(null));
                children.Add(UpdateActions(
                    Ui.IconTextButton("update-cancel", UiIcons.Close, Awaf.Core.Loc.T("取消下载"), _ => store.CancelUpdateDownload(), "btn", iconSize: "13px"),
                    Ui.IconTextButton("update-open-release", UiIcons.ExternalLink, Awaf.Core.Loc.T("在 GitHub 查看"), _ => store.OpenUpdateReleasePage(release), "btn ghost", iconSize: "13px")));
                break;
            }

            case UpdatePhase.Ready when release is not null:
            {
                children.Add(UpdateStatus("is-ok", UiIcons.Shield, Awaf.Core.Loc.T($"v{release.VersionText} 已下载并通过 SHA-256 校验"),
                    snap.DownloadPath is { Length: > 0 } dl ? Awaf.Core.Loc.T("更新包已保存到本机更新目录。重启后将替换当前程序，若新版本无法保持运行会自动回滚。") : Awaf.Core.Loc.T("更新包已准备好。")));
                if (snap.DownloadPath is { Length: > 0 } path)
                    children.Add(new Div
                    {
                        Class = (ClassValue)"update-path-box",
                        Children =
                        [
                            new Text(Awaf.Core.Loc.T("更新包")) { Class = (ClassValue)"update-path-label" },
                            new Text(path) { Class = (ClassValue)"update-path-value" },
                            snap.ExpectedSha256 is { Length: 64 } sha ? new Text("SHA-256  " + sha) { Class = (ClassValue)"update-path-hash" } : null,
                        ],
                    });
                if (!canSelfUpdate)
                    children.Add(new Text(Awaf.Core.Loc.T("当前为开发/非便携运行方式，应用内替换已禁用；请手动运行上面路径中的新版本，或使用发布版便携 / 安装包。")) { Class = (ClassValue)"update-warn" });
                children.Add(UpdateFooter(null));
                children.Add(UpdateActions(
                    Ui.IconTextButton("update-install", UiIcons.Refresh, Awaf.Core.Loc.T("立即重启并安装"), _ => store.InstallUpdateAndRestart(), "btn primary", disabled: !canSelfUpdate, iconSize: "14px"),
                    Ui.IconTextButton("update-open-release", UiIcons.ExternalLink, Awaf.Core.Loc.T("打开发布页面"), _ => store.OpenUpdateReleasePage(release), "btn", iconSize: "14px"),
                    Ui.Button("update-close", Awaf.Core.Loc.T("稍后"), _ => { store.CloseDialog(); store.FocusListSoon(); }, "btn")));
                break;
            }

            default:
            {
                string error = string.IsNullOrWhiteSpace(snap.Error) ? (string.IsNullOrWhiteSpace(snap.Message) ? Awaf.Core.Loc.T("更新未完成。") : snap.Message) : snap.Error!;
                children.Add(UpdateStatus("is-error", UiIcons.AlertCircle, Awaf.Core.Loc.T("更新未完成"), error));
                var newerRelease = release is not null && UpdateService.IsNewer(release, AwafStore.CurrentAppVersion) ? release : null;
                if (newerRelease is not null)
                    children.Add(UpdateReleaseCard(newerRelease, snap, showNotes: false));
                children.Add(UpdateFooter(null));
                var actions = new NodeList();
                if (newerRelease?.PortableAsset is not null)
                    actions.Add(Ui.IconTextButton("update-download", UiIcons.Download, Awaf.Core.Loc.T("重试下载"), __ => _ = store.StartUpdateDownloadAsync(), "btn primary", iconSize: "14px"));
                else
                    actions.Add(Ui.IconTextButton("update-check", UiIcons.Refresh, Awaf.Core.Loc.T("重新检查"), __ => _ = store.CheckForUpdatesAsync(true), "btn primary", iconSize: "14px"));
                actions.Add(Ui.IconTextButton("update-open-release", UiIcons.ExternalLink, Awaf.Core.Loc.T("打开发布页面"), _ => store.OpenUpdateReleasePage(newerRelease ?? release), "btn", iconSize: "14px"));
                actions.Add(Ui.IconTextButton("update-open-pages", UiIcons.Globe, Awaf.Core.Loc.T("GitHub 主页"), _ => store.OpenGitHubPage(), "btn", iconSize: "14px"));
                actions.Add(Ui.Button("update-close", Awaf.Core.Loc.T("关闭"), _ => { store.CloseDialog(); store.FocusListSoon(); }, "btn"));
                children.Add(UpdateActions(actions));
                break;
            }
        }

        return new Div { Class = (ClassValue)"modal-inner update-inner", Children = children };
    }

    static string FormatPublished(ReleaseInfo? release)
    {
        if (release is null || !DateTimeOffset.TryParse(release.PublishedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when))
            return Awaf.Core.Loc.T("未知");
        return when.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    static Node UpdateStatus(string variant, AwAUI.Svg.SvgDocument icon, string title, string text)
    {
        return new Div
        {
            Class = (ClassValue)("update-status-box " + variant),
            Children =
            [
                new Div { Class = (ClassValue)("update-status-icon " + variant), Children = [Ui.Glyph(icon, "20px")] },
                new Div
                {
                    Class = (ClassValue)"update-status-text",
                    Children =
                    [
                        new Text(title) { Class = (ClassValue)"update-status-title" },
                        new Text(text) { Class = (ClassValue)"update-status-sub" },
                    ],
                },
            ],
        };
    }

    static Node UpdateReleaseCard(ReleaseInfo release, UpdateSnapshot snap, bool showNotes)
    {
        var card = new Div { Class = (ClassValue)"update-release-card" };
        var top = new Div
        {
            Class = (ClassValue)"update-release-top",
            Children =
            [
                new Div { Class = (ClassValue)"update-release-icon", Children = [Ui.Glyph(UiIcons.Sparkles, "18px")] },
                new Div
                {
                    Class = (ClassValue)"update-release-info",
                    Children =
                    [
                        new Text(string.IsNullOrWhiteSpace(release.Name) ? $"v{release.VersionText}" : release.Name) { Class = (ClassValue)"update-release-title" },
                        new Text(string.IsNullOrWhiteSpace(release.Name) ? "GitHub Release" : $"{release.TagName} · GitHub Release") { Class = (ClassValue)"update-release-sub" },
                    ],
                },
                new Div { Class = (ClassValue)"flex-spacer" },
                new Text(Awaf.Core.Loc.T("发布于 ") + FormatPublished(release)) { Class = (ClassValue)"update-release-date" },
            ],
        };
        card.Children.Add(top);
        var meta = new List<string>();
        if (release.PortableAsset is { } asset && asset.Size > 0) meta.Add($"Awaf.exe {Formatting.Size(asset.Size)}");
        meta.Add(Awaf.Core.Loc.T("SHA-256 校验"));
        meta.Add("GitHub Releases");
        var chips = new Div { Class = (ClassValue)"update-release-chips" };
        foreach (string m in meta) chips.Children.Add(new Div { Class = (ClassValue)"update-chip", Children = [new Text(m)] });
        card.Children.Add(chips);
        if (showNotes)
        {
            string notes = string.IsNullOrWhiteSpace(release.Body) ? Awaf.Core.Loc.T("该版本没有附带更新说明。") : release.Body.Trim();
            card.Children.Add(new Div
            {
                Class = (ClassValue)"update-notes",
                Children = [new Text(notes) { Class = (ClassValue)"update-notes-text" }],
            });
        }
        return card;
    }

    static Node UpdateFooter(string? leftNote)
    {
        return new Div
        {
            Class = (ClassValue)"update-foot",
            Children =
            [
                Ui.Glyph(UiIcons.Shield, "13px", "update-foot-icon"),
                new Text((string.IsNullOrEmpty(leftNote) ? "" : leftNote + " · ") + Awaf.Core.Loc.T("更新包仅从 GitHub Releases 经 HTTPS 下载，应用前校验 SHA-256；不会上传任何本机数据。")) { Class = (ClassValue)"update-foot-text" },
            ],
        };
    }

    static Node UpdateActions(params Node[] actions) => UpdateActions(new NodeList(actions));

    static Node UpdateActions(NodeList actions)
    {
        var row = new Div { Class = (ClassValue)"modal-actions update-actions" };
        foreach (var action in actions) row.Children.Add(action);
        return row;
    }

    static Node BuildShortcuts(AwafStore store, DialogState dialog)
    {
        _ = store.KeymapVersion.Value;
        var list = new Div { Id = "shortcut-list", Class = (ClassValue)"shortcut-list" };
        list.Attributes["role"] = "list";
        list.Attributes["aria-label"] = Awaf.Core.Loc.T("快捷键列表");
        foreach (var item in store.GetShortcutList())
        {
            var row = new Div
            {
                Class = (ClassValue)"shortcut-row",
                Children =
                [
                    new Div { Class = (ClassValue)"shortcut-keys", Children = [new Text(item.Keys)] },
                    new Text(item.Description) { Class = (ClassValue)"shortcut-desc" },
                ],
            };
            row.Attributes["role"] = "listitem";
            list.Children.Add(row);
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
                        Ui.IconButton("dialog-x", UiIcons.Close, Awaf.Core.Loc.T("关闭"), _ => { store.CloseDialog(); store.FocusListSoon(); }, "icon-btn", size: "15px"),
                    ],
                },
                list,
                new Div
                {
                    Class = (ClassValue)"modal-actions",
                    Children = [Ui.Button("dialog-close", Awaf.Core.Loc.T("知道了"), _ => { store.CloseDialog(); store.FocusListSoon(); }, "btn primary")],
                },
            },
        };
    }

    static Node BuildAbout(AwafStore store, DialogState dialog)
    {
        var chips = new Div { Class = (ClassValue)"about-chips" };
        foreach (string chip in new[] { "C# 15", ".NET 10", "AwAUI " + AwafStore.CurrentAwAuiVersionText, "Windows", "xUnit", "NativeAOT ready" })
            chips.Children.Add(new Div { Class = (ClassValue)"about-chip", Children = [new Text(chip)] });

        var features = new Div { Class = (ClassValue)"about-features" };
        foreach (var (icon, title, text) in new (AwAUI.Svg.SvgDocument, string, string)[]
        {
            (UiIcons.Zap, Awaf.Core.Loc.T("Everything 级索引、全文内容搜索与 MCP"), Awaf.Core.Loc.T("Ctrl+Shift+S 文件名 / 内容双模式，有界全文搜索带行号与片段、智能筛选与保存预设；扁平缓存索引 3–8× 提速；只读 MCP / CLI 7 工具。")),
            (UiIcons.Eye, Awaf.Core.Loc.T("Markdown、PDF / Office、嵌套归档与 Quick Look"), Awaf.Core.Loc.T("PDF 元数据卡片与 DOCX/XLSX/PPTX 摘要 / 文本预览；归档内只读浏览、嵌套归档链与系统 bsdtar 7z/RAR 浏览；Quick Look 查找定位。")),
            (UiIcons.Layers, Awaf.Core.Loc.T("六套主题、虚拟滚动、拖放与标签页"), Awaf.Core.Loc.T("极简 + 自定义背景图；Details / List 万级目录虚拟滚动；拖拽文件到文件夹移动 / 复制与侧边栏标签页拖拽排序；聚合目录、历史重做与访问性语义。")),
            (UiIcons.Shield, Awaf.Core.Loc.T("Windows Shell、回收站与托盘"), Awaf.Core.Loc.T("真实 Shell 图标、回收站虚拟视图（还原 / 永久删除 / 清空）、系统托盘菜单、单实例路径转发、窗口位置恢复与可重映射快捷键。")),
            (UiIcons.Download, Awaf.Core.Loc.T("自动更新与 GitHub 引导"), Awaf.Core.Loc.T("启动时查询 GitHub Releases；HTTPS 下载 + SHA-256 校验后一键重启安装，新版本启动失败会自动回滚。")),
            (UiIcons.Github, Awaf.Core.Loc.T("本机只读 MCP / CLI 与开源协作"), Awaf.Core.Loc.T("--cli 查询列表 / 搜索 / 信息 / 文本 / 归档；--mcp stdio JSON-RPC 只读工具默认关闭、不监听端口、不修改文件；GitHub 发布与 Issue 一键打开。")),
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
                        new Image { Source = AppIcon.Source, Width = 76, Height = 76, Alt = Awaf.Core.Loc.T("Awaf 图标"), Class = (ClassValue)"about-logo" },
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
                                        new Text("v" + AwafStore.CurrentVersionText + " · Echo") { Class = (ClassValue)"about-version" },
                                    ],
                                },
                                new Text("Orbit through your files.") { Class = (ClassValue)"about-tagline" },
                                new Text(Awaf.Core.Loc.T("用 C# 与 AwAUI 打造的原生 Windows 文件资源管理器。")) { Class = (ClassValue)"about-sub" },
                            ],
                        },
                        new Div { Class = (ClassValue)"flex-spacer" },
                        Ui.IconButton("dialog-x", UiIcons.Close, Awaf.Core.Loc.T("关闭"), _ => { store.CloseDialog(); store.FocusListSoon(); }, "icon-btn", size: "15px"),
                    ],
                },
                chips,
                features,
                new Text(Awaf.Core.Loc.T("Awaf 是独立项目：参考 Arke 的公开产品形态与 Awam 的 AwAUI 工程实践实现，不包含二者的源码、图标或媒体资源。图标来自项目自定义的“未来玻璃感轨道文件夹”素材。")) { Class = (ClassValue)"about-note" },
                new Div
                {
                    Class = (ClassValue)"modal-actions",
                    Children =
                    [
                        Ui.IconTextButton("about-check-update", UiIcons.Download, Awaf.Core.Loc.T("检查更新"), _ => store.OpenUpdateDialog(), "btn", iconSize: "14px"),
                        Ui.IconTextButton("about-github", UiIcons.Github, Awaf.Core.Loc.T("GitHub 仓库"), _ => store.OpenGitHubRepository(), "btn", iconSize: "14px"),
                        Ui.IconTextButton("about-pages", UiIcons.Globe, Awaf.Core.Loc.T("项目主页"), _ => store.OpenGitHubPage(), "btn", iconSize: "14px"),
                        Ui.IconTextButton("about-shortcuts", UiIcons.Keyboard, Awaf.Core.Loc.T("键盘快捷键"), _ => { store.Dialog.Value = new DialogState(DialogKind.Shortcuts, Awaf.Core.Loc.T("键盘快捷键"), Awaf.Core.Loc.T("所有常用操作都可以脱离鼠标完成。")); }, "btn", iconSize: "14px"),
                        Ui.Button("dialog-close", Awaf.Core.Loc.T("关闭"), _ => { store.CloseDialog(); store.FocusListSoon(); }, "btn primary"),
                    ],
                },
            },
        };
    }
}

/// <summary>Right-side preferences sheet: appearance, browsing behavior, preview and about.</summary>
public sealed partial class SettingsOverlay : Component
{
    [ThreadStatic] static string? s_settingsFilter;
    [ThreadStatic] static HashSet<Node>? s_matchedRows;
    [ThreadStatic] static int s_settingsMatchCount;

    sealed record SettingsCategoryDef(string Id, string Label, string Tag, string Description, SvgDocument Icon);

    static SettingsCategoryDef[] SettingsCategories =>
    [
        new("appearance", Awaf.Core.Loc.T("外观与主题"), "APPEARANCE", Awaf.Core.Loc.T("主题预设、强调色、透明度、密度与背景图"), UiIcons.Palette),
        new("browsing", Awaf.Core.Loc.T("浏览与预览"), "BROWSING", Awaf.Core.Loc.T("默认视图、显示选项、图标、预览窗格与双窗格"), UiIcons.Mouse),
        new("window", Awaf.Core.Loc.T("窗口与系统"), "WINDOW & SYSTEM", Awaf.Core.Loc.T("托盘行为、聚合目录、右键菜单与默认文件管理器"), UiIcons.Laptop),
        new("ai", Awaf.Core.Loc.T("AI 与 MCP"), "AI & MCP", Awaf.Core.Loc.T("AI 工具接入、MCP 权限、审批队列与 Broker 状态"), UiIcons.Sparkles),
        new("index", Awaf.Core.Loc.T("索引与诊断"), "INDEX", Awaf.Core.Loc.T("USN/MFT 引擎、索引统计、搜索回退与性能诊断"), UiIcons.Cpu),
        new("shortcuts", Awaf.Core.Loc.T("快捷键与关于"), "SHORTCUTS & ABOUT", Awaf.Core.Loc.T("快捷键映射、更新渠道、版本与关于 Awaf"), UiIcons.Keyboard),
    ];

    static bool SettingsMatches(params string?[] texts)
    {
        string filter = s_settingsFilter ?? "";
        if (filter.Length == 0) return true;
        foreach (string token in filter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            bool found = false;
            foreach (string? text in texts)
            {
                if (text is not null && text.Contains(token, StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                    break;
                }
            }
            if (!found) return false;
        }
        return true;
    }

    protected override Node Build()
    {
        var store = Use<AwafStore>();
        if (!store.SettingsOpen.Value) return new Div();
        _ = store.SettingsQuery.Value;
        _ = store.SettingsCategory.Value;
        _ = store.Language.Value;
        _ = store.UiLanguageSetting.Value;
        string settingsFilter = (store.SettingsQuery.Value ?? "").Trim();
        string activeCategory = AwafStore.NormalizeSettingsCategory(store.SettingsCategory.Value);
        s_settingsFilter = settingsFilter;
        s_matchedRows = new HashSet<Node>();
        s_settingsMatchCount = 0;
        _ = store.IsLight.Value;
        _ = store.Accent.Value;
        _ = store.ThemePreset.Value;
        _ = store.SolidMode.Value;
        _ = store.AccentCustom.Value;
        _ = store.ThemeAccentDraft.Value;
        _ = store.GlassOpacity.Value;
        _ = store.Density.Value;
        _ = store.BackdropImagePath.Value;
        _ = store.BackdropOpacity.Value;
        _ = store.BackdropVersion.Value;
        _ = store.BackdropError.Value;
        _ = store.ThemeBackdropDraft.Value;
        _ = store.ShowHidden.Value;
        _ = store.ShowExtensions.Value;
        _ = store.FoldersFirst.Value;
        _ = store.ShowPreview.Value;
        _ = store.ReduceMotion.Value;
        _ = store.SingleClickOpen.Value;
        _ = store.ComputeFolderSizes.Value;
        _ = store.DualPaneEnabled.Value;
        _ = store.ViewMode.Value;
        _ = store.AutoCheckUpdates.Value;
        _ = store.FolderViewsVersion.Value;
        var updateSnap = store.Update.Value;

        string presetId = ThemeRuntime.NormalizePreset(store.ThemePreset.Value);
        string customHex = ThemeRuntime.NormalizeAccentCustom(store.AccentCustom.Value);
        bool hasCustomAccent = customHex.Length == 7;
        string density = ThemeRuntime.NormalizeDensity(store.Density.Value);
        double glassOpacity = ThemeRuntime.NormalizeGlassOpacity(store.GlassOpacity.Value);
        int glassPercent = (int)Math.Round(glassOpacity * 100, MidpointRounding.AwayFromZero);
        var accentInfo = ThemeRuntime.AccentInfo(store.Accent.Value);
        var presetInfo = ThemeRuntime.PresetInfo(presetId);
        bool solid = store.SolidMode.Value;
        string previewState = solid ? Awaf.Core.Loc.T("纯色模式 · 无毛玻璃") : Awaf.Core.Loc.T($"玻璃 {glassPercent}%");
        string previewChipText = solid ? "SOLID" : hasCustomAccent ? "CUSTOM" : presetInfo.Subtitle;

        var body = new Div
        {
            Key = "settings-scroll:" + activeCategory + (settingsFilter.Length > 0 ? ":search" : ""),
            Class = (ClassValue)"settings-scroll",
        };
        var appearanceNodes = new List<Node>();
        var browsingNodes = new List<Node>();
        var windowNodes = new List<Node>();
        var aiNodes = new List<Node>();
        var indexNodes = new List<Node>();
        var shortcutNodes = new List<Node>();
        _ = store.LibraryVersion.Value;
        _ = store.LibraryDraftVersion.Value;

        // Theme Studio live preview
        var previewChildren = new NodeList
        {
            new Div { Class = (ClassValue)"theme-preview-accent" },
            new Div
            {
                Class = (ClassValue)"theme-preview-text",
                Children =
                [
                    new Text(Awaf.Core.Loc.T("主题预览")) { Class = (ClassValue)"theme-preview-title" },
                    new Text($"{presetInfo.Label} · {(hasCustomAccent ? Awaf.Core.Loc.T("自定义 ") + customHex : Awaf.Core.Loc.T("预设 ") + accentInfo.Label)} · {previewState} · {(density == "compact" ? Awaf.Core.Loc.T("紧凑") : Awaf.Core.Loc.T("舒适"))}")
                        { Class = (ClassValue)"theme-preview-sub" },
                ],
            },
        };
        if (store.BackdropSource is { } previewBackdrop && store.BackdropImagePath.Value.Length > 0)
        {
            previewChildren.Add(new Image
            {
                Id = "theme-preview-backdrop",
                Class = (ClassValue)"theme-preview-backdrop",
                Source = previewBackdrop,
        Alt = Awaf.Core.Loc.T("背景图预览"),
            });
        }
        previewChildren.Add(new Div { Class = (ClassValue)"theme-preview-chip", Children = [new Text(previewChipText)] });
        previewChildren.Add(Ui.Button("theme-reset", Awaf.Core.Loc.T("重置"), _ => store.ResetAppearance(), "btn sm theme-reset-btn", tooltip: Awaf.Core.Loc.T("重置主题工作室设置（含背景图）")));
        var preview = new Div
        {
            Id = "theme-preview",
            Class = (ClassValue)("theme-preview" + (density == "compact" ? " is-compact" : "") + (solid ? " is-solid" : "")),
            Children = previewChildren,
        };

        // Solid color mode: flat, opaque classic Explorer appearance (overrides glass/gradients/shadows without changing preset).
        var solidCard = new AwAUI.UI.Button
        {
            Id = "set-solid-mode",
            Class = (ClassValue)("solid-mode-card" + (solid ? " is-active" : "")),
            OnClick = _ => store.ToggleSolidMode(),
            Children =
            [
                new Div
                {
                    Class = (ClassValue)"solid-mode-main",
                    Children =
                    [
                        new Div { Class = (ClassValue)"solid-mode-swatch" },
                        new Div
                        {
                            Class = (ClassValue)"solid-mode-text",
                            Children =
                            [
                                new Text(Awaf.Core.Loc.T("纯色模式 · SOLID")) { Class = (ClassValue)"solid-mode-title" },
                                new Text(Awaf.Core.Loc.T("经典系统文件管理器风格：纯色不透明表面、无毛玻璃 / 渐变 / 阴影，简洁自然")) { Class = (ClassValue)"solid-mode-desc" },
                            ],
                        },
                    ],
                },
                new Div
                {
                    Class = (ClassValue)("switch solid-mode-switch" + (solid ? " is-on" : "")),
                    Children = [new Div { Class = (ClassValue)"switch-knob" }],
                },
            ],
        };
        solidCard.Attributes["role"] = "switch";
        solidCard.Attributes["aria-checked"] = solid ? "true" : "false";
        solidCard.Attributes["aria-label"] = Awaf.Core.Loc.T("纯色模式 · SOLID");
        solidCard.Attributes["title"] = Awaf.Core.Loc.T("切换纯色模式：经典系统文件管理器风格，纯色不透明、无毛玻璃 / 渐变 / 阴影");
        var solidRow = new Div
        {
            Id = "theme-solid-mode",
            Class = (ClassValue)("theme-solid-row" + (solid ? " is-active" : "")),
            Children = [solidCard],
        };

        // Appearance: mode, presets, custom accent, glass opacity, density
        var themeSeg = new Div { Class = (ClassValue)"seg settings-seg" };
        themeSeg.Children.Add(SegButton("set-theme-dark", UiIcons.Moon, Awaf.Core.Loc.T("深色"), !store.IsLight.Value, () => store.SetLight(false)));
        themeSeg.Children.Add(SegButton("set-theme-light", UiIcons.Sun, Awaf.Core.Loc.T("浅色"), store.IsLight.Value, () => store.SetLight(true)));

        var modeCell = new Div
        {
            Class = (ClassValue)"theme-mode-cell",
            Children =
            [
                new Div
                {
                    Class = (ClassValue)"theme-block-head",
                    Children =
                    [
                        new Text(Awaf.Core.Loc.T("主题模式")) { Class = (ClassValue)"set-title" },
                        new Text(Awaf.Core.Loc.T("深色 / 浅色")) { Class = (ClassValue)"set-desc" },
                    ],
                },
                new Div
                {
                    Class = (ClassValue)"theme-mode-controls",
                    Children =
                    [
                        themeSeg,
                        new Div
                        {
                            Class = (ClassValue)"theme-motion",
                            Children =
                            [
                                new Text(Awaf.Core.Loc.T("减少动效")) { Class = (ClassValue)"theme-mini-label" },
                                ReduceMotionSwitch(store),
                            ],
                        },
                    ],
                },
            ],
        };

        var presetGrid = new Div { Class = (ClassValue)"theme-preset-grid" };
        foreach (var preset in ThemeRuntime.Presets)
        {
            string captured = preset.Id;
            bool active = string.Equals(presetId, captured, StringComparison.OrdinalIgnoreCase);
            var card = new AwAUI.UI.Button
            {
                Id = "theme-preset-" + captured,
                Class = (ClassValue)("theme-preset-card" + (active ? " is-active" : "")),
                OnClick = _ => store.SetThemePreset(captured),
                Children =
                [
                    new Div { Class = (ClassValue)("theme-preset-swatch preset-swatch-" + captured) },
                    new Div { Class = (ClassValue)"theme-preset-name", Children = [new Text(preset.Label)] },
                    new Div { Class = (ClassValue)"theme-preset-sub", Children = [new Text(preset.Subtitle)] },
                ],
            };
            card.Attributes["aria-pressed"] = active ? "true" : "false";
            card.Attributes["aria-label"] = Awaf.Core.Loc.T("主题预设：") + preset.Label;
            card.Attributes["title"] = Awaf.Core.Loc.T("主题预设：") + preset.Label + " · " + preset.Subtitle;
            presetGrid.Children.Add(card);
        }

        string currentAccentColor = hasCustomAccent ? customHex : accentInfo.Color;
        var accentStatus = new Div
        {
            Id = "theme-accent-status",
            Class = (ClassValue)"theme-custom-status",
            Children =
            [
                new Div
                {
                    Class = (ClassValue)"theme-accent-chip",
                    Children =
                    [
                        new Div { Class = (ClassValue)"theme-accent-dot", Style = $"background-color:{currentAccentColor};" },
                        new Text(hasCustomAccent ? Awaf.Core.Loc.T("自定义 ") + customHex : Awaf.Core.Loc.T("预设 ") + accentInfo.Label),
                    ],
                },
                new Text(hasCustomAccent ? Awaf.Core.Loc.T("已覆盖预设强调色。") : Awaf.Core.Loc.T("输入 #RRGGBB 覆盖预设色。")) { Class = (ClassValue)"set-desc" },
            ],
        };
        var customAccentInput = new Input
        {
            Id = "theme-accent-custom",
            Class = (ClassValue)"theme-hex-input",
            Value = store.ThemeAccentDraft.Value,
            Placeholder = "#4fd1c5",
            OnInput = e => store.ThemeAccentDraft.Value = e.Value,
            OnSubmit = _ => ApplyCustomAccent(store),
        };
        var customAccentActions = new Div
        {
            Class = (ClassValue)"theme-custom-actions",
            Children =
            [
                Ui.Button("theme-accent-apply", Awaf.Core.Loc.T("应用"), _ => ApplyCustomAccent(store), "btn sm primary"),
                Ui.Button("theme-accent-clear", Awaf.Core.Loc.T("恢复预设"), _ => store.ClearAccentCustom(), "btn sm"),
            ],
        };

        var accentRow = new Div { Class = (ClassValue)"accent-row" };
        foreach (var accent in ThemeRuntime.Accents)
        {
            string captured = accent.Id;
            bool active = !hasCustomAccent && string.Equals(ThemeRuntime.NormalizeAccent(store.Accent.Value), captured, StringComparison.OrdinalIgnoreCase);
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
            swatch.Attributes["title"] = Awaf.Core.Loc.T("强调色：") + accent.Label;
            swatch.Attributes["aria-label"] = Awaf.Core.Loc.T("强调色：") + accent.Label;
            accentRow.Children.Add(swatch);
        }

        var glassSeg = new Div { Class = (ClassValue)"theme-seg" };
        foreach (int percent in new[] { 60, 75, 85, 100 })
        {
            int captured = percent;
            bool active = glassPercent == captured;
            glassSeg.Children.Add(SegLabelButton("theme-glass-" + captured, captured + "%", active, () => store.SetGlassOpacity(captured / 100.0), Awaf.Core.Loc.T($"玻璃不透明度 {captured}%")));
        }

        var densitySeg = new Div { Class = (ClassValue)"theme-seg" };
        densitySeg.Children.Add(SegLabelButton("theme-density-comfortable", Awaf.Core.Loc.T("舒适"), density == "comfortable", () => store.SetDensity("comfortable"), Awaf.Core.Loc.T("界面密度：舒适")));
        densitySeg.Children.Add(SegLabelButton("theme-density-compact", Awaf.Core.Loc.T("紧凑"), density == "compact", () => store.SetDensity("compact"), Awaf.Core.Loc.T("界面密度：紧凑")));

        appearanceNodes.Add(Section(Awaf.Core.Loc.T("主题工作室"), "Theme Studio",
            new Div
            {
                Class = (ClassValue)"theme-top-grid",
                Children = [preview, modeCell, solidRow],
            },
            new Div
            {
                Class = (ClassValue)"theme-block",
                Children =
                [
                    new Div
                    {
                        Class = (ClassValue)"theme-block-head",
                        Children =
                        [
                            new Text(Awaf.Core.Loc.T("主题预设")) { Class = (ClassValue)"set-title" },
                            new Text(Awaf.Core.Loc.T("切换背景、玻璃面板与边框色调")) { Class = (ClassValue)"set-desc" },
                        ],
                    },
                    presetGrid,
                ],
            },
            new Div
            {
                Class = (ClassValue)"theme-accent-grid",
                Children =
                [
                    new Div
                    {
                        Class = (ClassValue)"theme-accent-cell",
                        Children =
                        [
                            new Div
                            {
                                Class = (ClassValue)"theme-block-head",
                                Children =
                                [
                                    new Text(Awaf.Core.Loc.T("自定义强调色")) { Class = (ClassValue)"set-title" },
                                    new Text(Awaf.Core.Loc.T("实时推导悬停/选中/描边色")) { Class = (ClassValue)"set-desc" },
                                ],
                            },
                            new Div
                            {
                                Class = (ClassValue)"theme-custom-row",
                                Children = [customAccentInput, customAccentActions],
                            },
                            accentStatus,
                        ],
                    },
                    new Div
                    {
                        Class = (ClassValue)"theme-accent-cell",
                        Children =
                        [
                            new Div
                            {
                                Class = (ClassValue)"theme-block-head",
                                Children =
                                [
                                    new Text(Awaf.Core.Loc.T("预设强调色")) { Class = (ClassValue)"set-title" },
                                    new Text(Awaf.Core.Loc.T("选择后退出自定义")) { Class = (ClassValue)"set-desc" },
                                ],
                            },
                            accentRow,
                        ],
                    },
                ],
            },
            new Div
            {
                Class = (ClassValue)"theme-dual-grid",
                Children =
                [
                    new Div
                    {
                        Class = (ClassValue)"theme-dual-cell",
                        Children =
                        [
                            new Div
                            {
                                Class = (ClassValue)"theme-block-head",
                                Children =
                                [
                                    new Text(Awaf.Core.Loc.T("玻璃不透明度")) { Class = (ClassValue)"set-title" },
                                    new Text(Awaf.Core.Loc.T($"当前 {glassPercent}%")) { Class = (ClassValue)"set-desc" },
                                ],
                            },
                            glassSeg,
                        ],
                    },
                    new Div
                    {
                        Class = (ClassValue)"theme-dual-cell",
                        Children =
                        [
                            new Div
                            {
                                Class = (ClassValue)"theme-block-head",
                                Children =
                                [
                                    new Text(Awaf.Core.Loc.T("界面密度")) { Class = (ClassValue)"set-title" },
                                    new Text(density == "compact" ? Awaf.Core.Loc.T("紧凑") : Awaf.Core.Loc.T("舒适")) { Class = (ClassValue)"set-desc" },
                                ],
                            },
                            densitySeg,
                        ],
                    },
                ],
            },
            BuildBackdropBlock(store)));

        // Language
        var languageSeg = new Div { Class = (ClassValue)"seg settings-seg" };
        languageSeg.Children.Add(SegButton("set-lang-auto", UiIcons.Globe, Awaf.Core.Loc.T("跟随系统"), store.UiLanguageSetting.Value == "auto", () => store.SetUiLanguage("auto")));
        languageSeg.Children.Add(SegButton("set-lang-zh", UiIcons.Globe, Awaf.Core.Loc.T("简体中文"), store.UiLanguageSetting.Value == "zh", () => store.SetUiLanguage("zh")));
        languageSeg.Children.Add(SegButton("set-lang-en", UiIcons.Globe, "English", store.UiLanguageSetting.Value == "en", () => store.SetUiLanguage("en")));
        appearanceNodes.Add(Section(Awaf.Core.Loc.T("语言"), "Language",
            new Div
            {
                Class = (ClassValue)"set-row vertical",
                Children =
                [
                    new Div
                    {
                        Class = (ClassValue)"set-text",
                        Children = [new Text(Awaf.Core.Loc.T("界面语言")) { Class = (ClassValue)"set-title" }, new Text(Awaf.Core.Loc.T("默认跟随 Windows 显示语言，也可手动选择简体中文或 English。")) { Class = (ClassValue)"set-desc" }],
                    },
                    languageSeg,
                ],
            }));

        // Browsing
        var viewSeg = new Div { Class = (ClassValue)"seg settings-seg settings-view-seg" };
        viewSeg.Children.Add(SegButton("set-view-details", UiIcons.List, Awaf.Core.Loc.T("详细信息"), store.ViewMode.Value == ViewMode.Details, () => store.SetViewMode(ViewMode.Details)));
        viewSeg.Children.Add(SegButton("set-view-icons", UiIcons.Grid, Awaf.Core.Loc.T("图标"), store.ViewMode.Value == ViewMode.Icons, () => store.SetViewMode(ViewMode.Icons)));
        viewSeg.Children.Add(SegButton("set-view-list", UiIcons.PanelLeft, Awaf.Core.Loc.T("列表"), store.ViewMode.Value == ViewMode.List, () => store.SetViewMode(ViewMode.List)));
        viewSeg.Children.Add(SegButton("set-view-photos", UiIcons.Image, Awaf.Core.Loc.T("照片"), store.ViewMode.Value == ViewMode.Photos, () => store.SetViewMode(ViewMode.Photos)));
        viewSeg.Children.Add(SegButton("set-view-columns", UiIcons.Columns, Awaf.Core.Loc.T("分栏"), store.ViewMode.Value == ViewMode.Columns, () => store.SetViewMode(ViewMode.Columns)));
        browsingNodes.Add(Section(Awaf.Core.Loc.T("浏览"), "Browsing",
            ToggleRow("set-hidden", Awaf.Core.Loc.T("显示隐藏文件"), Awaf.Core.Loc.T("显示具有“隐藏”或“系统”属性的项目。"), store.ShowHidden.Value, store.ToggleHidden),
            ToggleRow("set-ext", Awaf.Core.Loc.T("显示文件扩展名"), Awaf.Core.Loc.T("关闭后，常规文件的扩展名会被隐藏；快捷方式始终显示完整名称。"), store.ShowExtensions.Value, store.ToggleShowExtensions),
            ToggleRow("set-folders", Awaf.Core.Loc.T("文件夹优先"), Awaf.Core.Loc.T("排序时始终把文件夹放在文件之前。"), store.FoldersFirst.Value, store.ToggleFoldersFirst),
            ToggleRow("set-single-click", Awaf.Core.Loc.T("单击打开项目"), Awaf.Core.Loc.T("无需双击，单击即可打开文件夹与文件。"), store.SingleClickOpen.Value, store.ToggleSingleClickOpen),
            ToggleRow("set-folder-size", Awaf.Core.Loc.T("计算文件夹大小"), Awaf.Core.Loc.T("在大小列、提示与属性中后台递归统计文件夹总大小；遇到大目录或网络驱动器导致 CPU 飙升时可关闭，关闭后文件夹大小显示为“—”。"), store.ComputeFolderSizes.Value, store.ToggleComputeFolderSizes),
            new Div { Class = (ClassValue)"set-row vertical", Children = [new Div { Class = (ClassValue)"set-text", Children = [new Text(Awaf.Core.Loc.T("默认视图")) { Class = (ClassValue)"set-title" }, new Text(Awaf.Core.Loc.T("切换标签页或未记忆目录时使用的浏览方式。")) { Class = (ClassValue)"set-desc" }] }, viewSeg] },
            Row(Awaf.Core.Loc.T("文件夹视图记忆"), store.FolderViewCount == 0
                    ? Awaf.Core.Loc.T("已按文件夹记住视图与排序；未单独设置的子文件夹继承最近上级。")
                    : Awaf.Core.Loc.T($"已记住 {store.FolderViewCount} 个文件夹的视图与排序；未单独设置的子文件夹继承最近上级。"),
                Ui.Button("settings-clear-folder-views", Awaf.Core.Loc.T("清除记忆"), _ => store.ClearFolderViews(), "btn sm", disabled: store.FolderViewCount == 0)),
            BuildShellIconRow(store)));

        // Window placement, tray and recent history cleanup
        windowNodes.Add(FilterCustomSection(BuildWindowSection(store),
            Awaf.Core.Loc.T("窗口"), Awaf.Core.Loc.T("托盘"), Awaf.Core.Loc.T("关闭到托盘"), Awaf.Core.Loc.T("记住窗口"), Awaf.Core.Loc.T("最近记录"), "Window", "Tray"));
        windowNodes.Add(FilterCustomSection(BuildLibrarySection(store),
            Awaf.Core.Loc.T("聚合"), Awaf.Core.Loc.T("聚合库"), Awaf.Core.Loc.T("来源目录"), Awaf.Core.Loc.T("文档"), Awaf.Core.Loc.T("图片"), Awaf.Core.Loc.T("音乐"), Awaf.Core.Loc.T("视频"), Awaf.Core.Loc.T("下载"), "Library"));
        windowNodes.Add(FilterCustomSection(BuildShellIntegrationSection(store),
            Awaf.Core.Loc.T("系统集成"), "Shell", Awaf.Core.Loc.T("右键菜单"), Awaf.Core.Loc.T("默认文件管理器"), Awaf.Core.Loc.T("资源管理器"), Awaf.Core.Loc.T("注册")));
        aiNodes.Add(FilterCustomSection(BuildAgentIntegrationSection(store),
            Awaf.Core.Loc.T("AI 集成"), "MCP", "Claude", "Codex", "Cursor", "Gemini", "Skill", "Broker", Awaf.Core.Loc.T("审批"), Awaf.Core.Loc.T("权限"), Awaf.Core.Loc.T("审计"), Awaf.Core.Loc.T("客户端")));
        indexNodes.Add(FilterCustomSection(BuildIndexDiagnosticsSection(store),
            Awaf.Core.Loc.T("索引"), Awaf.Core.Loc.T("搜索诊断"), "USN", "MFT", Awaf.Core.Loc.T("扫描"), Awaf.Core.Loc.T("工作进程"), Awaf.Core.Loc.T("缓存"), Awaf.Core.Loc.T("极速"), Awaf.Core.Loc.T("常驻"), Awaf.Core.Loc.T("内存"), "Index", "Diagnostics"));

        // Remappable keyboard shortcuts
        shortcutNodes.Add(FilterCustomSection(BuildShortcutsSection(store),
            Awaf.Core.Loc.T("快捷键"), Awaf.Core.Loc.T("键盘"), Awaf.Core.Loc.T("按键"), Awaf.Core.Loc.T("热键"), "Shortcut", "Keymap"));

        // Preview
        browsingNodes.Add(Section(Awaf.Core.Loc.T("预览窗格"), "Preview",
            ToggleRow("set-preview", Awaf.Core.Loc.T("显示预览窗格"), Awaf.Core.Loc.T("在文件列表右侧显示图片、文本与元数据预览。"), store.ShowPreview.Value, store.TogglePreview)));

        // Dual-pane / split view
        browsingNodes.Add(Section(Awaf.Core.Loc.T("双窗格"), "Dual Pane",
            ToggleRow("set-dual-pane", Awaf.Core.Loc.T("开启双窗格（左右分栏）"), Awaf.Core.Loc.T("在主区域并排显示两个文件窗格；右侧窗格拥有独立位置、历史、选择与预览，可用 Ctrl + \\ 快速切换。"), store.DualPaneEnabled.Value, store.ToggleDualPane)));

        // Updates & GitHub
        string updateLine = updateSnap.Phase switch
        {
            UpdatePhase.Available => Awaf.Core.Loc.T($"发现新版本 v{updateSnap.Latest?.VersionText}，可前往更新中心下载。"),
            UpdatePhase.Ready => Awaf.Core.Loc.T($"v{updateSnap.Latest?.VersionText} 已下载并通过校验，等待重启安装。"),
            UpdatePhase.UpToDate => Awaf.Core.Loc.T($"已是最新版本 v{AwafStore.CurrentVersionText}。"),
            UpdatePhase.Checking => Awaf.Core.Loc.T("正在检查更新…"),
            UpdatePhase.Downloading => Awaf.Core.Loc.T("正在后台下载更新…"),
            UpdatePhase.Failed => string.IsNullOrEmpty(updateSnap.Error) ? Awaf.Core.Loc.T("上次检查未完成，可重试或打开发布页。") : updateSnap.Error!,
            _ => Awaf.Core.Loc.T($"当前版本 v{AwafStore.CurrentVersionText}；启动后自动查询 GitHub Releases，发现新版本会主动弹窗提示。"),
        };
        var updateActions = new Div { Class = (ClassValue)"settings-update-actions" };
        updateActions.Children.Add(Ui.IconTextButton("settings-check-update", UiIcons.Refresh, Awaf.Core.Loc.T("检查更新"), _ => store.OpenUpdateDialog(), "btn sm", iconSize: "13px"));
        updateActions.Children.Add(Ui.IconTextButton("settings-open-releases", UiIcons.Github, "GitHub Releases", _ => store.OpenGitHubReleases(), "btn sm", iconSize: "13px"));
        updateActions.Children.Add(Ui.IconTextButton("settings-open-pages", UiIcons.Globe, Awaf.Core.Loc.T("GitHub 主页"), _ => store.OpenGitHubPage(), "btn sm", iconSize: "13px"));
        shortcutNodes.Add(Section(Awaf.Core.Loc.T("软件更新与 GitHub"), "Updates & GitHub",
            ToggleRow("set-auto-update", Awaf.Core.Loc.T("启动时自动检查更新"), Awaf.Core.Loc.T("启动约 3 秒后查询 GitHub Releases 最新稳定版；发现新版本会主动弹窗，由你选择立即更新、稍后或跳过此版本，不会自动安装。"), store.AutoCheckUpdates.Value, store.ToggleAutoCheckUpdates),
            new Div
            {
                Class = (ClassValue)"set-row vertical",
                Children =
                [
                    new Div
                    {
                        Class = (ClassValue)"set-text",
                        Children = [new Text(Awaf.Core.Loc.T("版本与发布")) { Class = (ClassValue)"set-title" }, new Text(updateLine) { Class = (ClassValue)"set-desc" }],
                    },
                    updateActions,
                ],
            }));

        // About card
        shortcutNodes.Add(new Div
        {
            Class = (ClassValue)"settings-about",
            Children =
            [
                new Image { Source = AppIcon.Source, Width = 46, Height = 46, Alt = Awaf.Core.Loc.T("Awaf 图标"), Class = (ClassValue)"settings-about-logo" },
                new Div
                {
                    Class = (ClassValue)"settings-about-text",
                    Children =
                    [
                        new Text("Awaf · Orbit") { Class = (ClassValue)"settings-about-title" },
                        new Text(Awaf.Core.Loc.T($"版本 {AwafStore.CurrentVersionText} · C# 15 · .NET 10 · AwAUI {AwafStore.CurrentAwAuiVersionText}")) { Class = (ClassValue)"settings-about-sub" },
                    ],
                },
                new Div { Class = (ClassValue)"flex-spacer" },
                Ui.IconButton("settings-shortcuts", UiIcons.Keyboard, Awaf.Core.Loc.T("键盘快捷键"), _ => { store.CloseSettings(); store.OpenShortcutsDialog(); }, "icon-btn", size: "15px"),
                Ui.IconButton("settings-about", UiIcons.Info, Awaf.Core.Loc.T("关于 Awaf"), _ => { store.CloseSettings(); store.OpenAboutDialog(); }, "icon-btn", size: "15px"),
            ],
        });

        foreach (var category in SettingsCategories)
        {
            List<Node> nodes = category.Id switch
            {
                "appearance" => appearanceNodes,
                "browsing" => browsingNodes,
                "window" => windowNodes,
                "ai" => aiNodes,
                "index" => indexNodes,
                _ => shortcutNodes,
            };
            bool visible = settingsFilter.Length > 0 || string.Equals(activeCategory, category.Id, StringComparison.Ordinal);
            var panel = new Div
            {
                Id = "settings-panel-" + category.Id,
                Class = (ClassValue)("settings-category-panel" + (visible ? " is-active" : "")),
                Style = visible ? "" : "display:none;",
            };
            panel.Attributes["role"] = "tabpanel";
            panel.Attributes["aria-label"] = category.Label;
            panel.Children.Add(BuildCategoryIntro(category));
            foreach (var node in nodes) panel.Children.Add(node);
            body.Children.Add(panel);
        }

        if (settingsFilter.Length > 0 && s_settingsMatchCount == 0)
        {
            body.Children.Add(new Div
            {
                Id = "settings-search-empty",
                Class = (ClassValue)"settings-search-empty",
                Children = [new Text(Awaf.Core.Loc.T($"没有找到匹配“{settingsFilter}”的设置项，请尝试其他关键字。"))],
            });
        }

        var searchChildren = new NodeList
        {
            new Icon(UiIcons.Search) { Size = "14px", Class = (ClassValue)"search-icon" },
            new Input
            {
                Id = "settings-search-input",
                Class = (ClassValue)"settings-search-input",
                Value = store.SettingsQuery.Value,
Placeholder = Awaf.Core.Loc.T("搜索设置，例如：文件夹大小、主题、托盘…"),
                OnInput = e => store.SetSettingsQuery(e.Value),
                OnKeyDown = e =>
                {
                    if (e.Key.Equals("Escape", StringComparison.OrdinalIgnoreCase))
                    {
                        e.PreventDefault();
                        e.StopPropagation();
                        store.SetSettingsQuery("");
                    }
                },
            },
        };
        if (settingsFilter.Length > 0)
        {
            searchChildren.Add(Ui.IconButton("settings-search-clear", UiIcons.Close, Awaf.Core.Loc.T("清除设置搜索"), _ => store.SetSettingsQuery(""), "icon-btn settings-search-clear", size: "12px"));
        }
        var settingsSearch = new Div
        {
            Class = (ClassValue)"settings-search",
            Children = searchChildren,
        };

        var drawer = new Div
        {
            Id = "settings-drawer",
            Class = (ClassValue)"settings-drawer",
            OnPointerDown = e => e.StopPropagation(),
            OnClick = e => e.StopPropagation(),
            OnKeyDown = e =>
            {
                // Portal surfaces live outside app-root; route through HandleShortcut so keymap recording
                // intercepts keys first and Esc still closes settings / cancels recording consistently.
                if (store.HandleShortcut(e))
                {
                    e.PreventDefault();
                    e.StopPropagation();
                }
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
                                new Text(Awaf.Core.Loc.T("设置")) { Class = (ClassValue)"settings-title" },
                                new Text("PREFERENCES") { Class = (ClassValue)"settings-tag" },
                            ],
                        },
                        new Div { Class = (ClassValue)"flex-spacer" },
                        settingsSearch,
                        Ui.IconButton("settings-close", UiIcons.Close, Awaf.Core.Loc.T("关闭设置 (Esc)"), _ => { store.CloseSettings(); store.FocusListSoon(); }, "icon-btn settings-close", size: "15px"),
                    ],
                },
                new Div
                {
                    Class = (ClassValue)"settings-main",
                    Children = [BuildSettingsNav(store, activeCategory, settingsFilter.Length > 0), body],
                },
                new Div
                {
                    Class = (ClassValue)"settings-foot",
                    Children =
                    [
                        Ui.Glyph(UiIcons.Shield, "13px"),
                        new Text(Awaf.Core.Loc.T("所有设置只保存在本机，不联网、不收集遥测。")) { Class = (ClassValue)"settings-foot-text" },
                    ],
                },
            ],
        };

        drawer.Attributes["role"] = "dialog";
        drawer.Attributes["aria-modal"] = "true";
        drawer.Attributes["aria-label"] = Awaf.Core.Loc.T("设置");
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

    static Div BuildCategoryIntro(SettingsCategoryDef category)
    {
        var copy = new Div { Class = (ClassValue)"settings-category-copy" };
        copy.Children.Add(new Text(category.Label) { Class = (ClassValue)"settings-category-title" });
        copy.Children.Add(new Text(category.Description) { Class = (ClassValue)"settings-category-desc" });
        return new Div
        {
            Id = "settings-cat-intro-" + category.Id,
            Class = (ClassValue)"settings-category-intro",
            Children =
            [
                new Div { Class = (ClassValue)"settings-category-orb", Children = [Ui.Glyph(category.Icon, "20px")] },
                copy,
                new Div { Class = (ClassValue)"settings-category-tag", Children = [new Text(category.Tag)] },
            ],
        };
    }

    static Div BuildSettingsNav(AwafStore store, string activeCategory, bool searching)
    {
        var nav = new Div
        {
            Id = "settings-nav",
            Class = (ClassValue)("settings-nav" + (searching ? " is-searching" : "")),
        };
        var head = new Div { Class = (ClassValue)"settings-nav-head" };
        head.Children.Add(new Text(Awaf.Core.Loc.T("设置分类")) { Class = (ClassValue)"settings-nav-head-title" });
        head.Children.Add(new Text(searching ? Awaf.Core.Loc.T("正在跨分类搜索") : "CATEGORIES") { Class = (ClassValue)"settings-nav-head-sub" });
        nav.Children.Add(head);
        foreach (var category in SettingsCategories)
        {
            bool active = !searching && string.Equals(activeCategory, category.Id, StringComparison.Ordinal);
            var item = new AwAUI.UI.Button
            {
                Id = "settings-cat-" + category.Id,
                Class = (ClassValue)("settings-nav-item" + (active ? " is-active" : "")),
                OnClick = _ =>
                {
                    store.SetSettingsQuery("");
                    store.SetSettingsCategory(category.Id);
                },
                Children =
                [
                    new Div { Class = (ClassValue)"settings-nav-icon", Children = [Ui.Glyph(category.Icon, "16px")] },
                    new Div
                    {
                        Class = (ClassValue)"settings-nav-text",
                        Children =
                        [
                            new Text(category.Label) { Class = (ClassValue)"settings-nav-label" },
                            new Text(category.Description) { Class = (ClassValue)"settings-nav-desc" },
                        ],
                    },
                    Ui.Glyph(UiIcons.ChevronRight, "13px", "settings-nav-chevron"),
                ],
            };
            item.Attributes["role"] = "tab";
            item.Attributes["aria-selected"] = active ? "true" : "false";
            item.Attributes["aria-controls"] = "settings-panel-" + category.Id;
            item.Attributes["aria-label"] = category.Label;
            item.Attributes["title"] = category.Label + " ? " + category.Description;
            nav.Children.Add(item);
        }
        nav.Children.Add(new Div { Class = (ClassValue)"flex-spacer" });
        var hint = new Div { Class = (ClassValue)"settings-nav-hint" };
        hint.Children.Add(Ui.Glyph(UiIcons.Search, "13px"));
        hint.Children.Add(new Text(Awaf.Core.Loc.T("按关键词可跨分类搜索全部设置项")));
        nav.Children.Add(hint);
        return nav;
    }

    static void ApplyCustomAccent(AwafStore store)
    {
        if (!store.SetAccentCustom(store.ThemeAccentDraft.Value))
            store.Notify(Awaf.Core.Loc.T("自定义强调色格式无效，请使用 #RRGGBB（例如 #4fd1c5）。"), NoticeKind.Warning);
    }

    static Node SegLabelButton(string id, string label, bool active, Action onClick, string tooltip)
    {
        var button = Ui.Button(id, label, _ => onClick(), active ? "seg-opt is-active" : "seg-opt", tooltip: tooltip);
        button.Attributes["aria-pressed"] = active ? "true" : "false";
        return button;
    }

    static Node FilterCustomSection(Node section, params string[] keywords)
    {
        string filter = s_settingsFilter ?? "";
        if (filter.Length == 0) return section;
        if (!SettingsMatches(keywords))
            return new Div { Class = (ClassValue)"set-section is-filtered-out", Style = "display:none;" };
        s_settingsMatchCount++;
        return section;
    }

    static Node Section(string title, string tag, params Node[] rows)
    {
        string filter = s_settingsFilter ?? "";
        bool sectionMatches = filter.Length == 0 || SettingsMatches(title, tag);
        var visibleRows = new List<Node>();
        if (filter.Length == 0)
        {
            visibleRows.AddRange(rows);
        }
        else if (sectionMatches)
        {
            s_settingsMatchCount++;
            visibleRows.AddRange(rows);
        }
        else
        {
            foreach (var row in rows)
            {
                if (row is not null && s_matchedRows is not null && s_matchedRows.Contains(row))
                {
                    visibleRows.Add(row);
                }
                else if (row is Div hiddenRow)
                {
                    hiddenRow.Style = "display:none;";
                }
            }
            if (visibleRows.Count == 0)
            {
                var hidden = new Div { Class = (ClassValue)"set-section is-filtered-out", Style = "display:none;" };
                return hidden;
            }
        }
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
        foreach (var row in visibleRows) section.Children.Add(row);
        return section;
    }

    static Button ReduceMotionSwitch(AwafStore store)
    {
        bool on = store.ReduceMotion.Value;
        var button = new AwAUI.UI.Button
        {
            Id = "set-reduce-motion",
            Class = (ClassValue)("switch" + (on ? " is-on" : "")),
            OnClick = _ => store.ToggleReduceMotion(),
            Children = [new Div { Class = (ClassValue)"switch-knob" }],
        };
        button.Attributes["role"] = "switch";
        button.Attributes["aria-checked"] = on ? "true" : "false";
        button.Attributes["aria-label"] = Awaf.Core.Loc.T("减少动效");
        button.Attributes["title"] = Awaf.Core.Loc.T("减少动效");
        return button;
    }

    static Div Row(string title, string desc, Node control)
    {
        bool match = SettingsMatches(title, desc);
        var row = new Div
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
        if (match)
        {
            s_matchedRows?.Add(row);
            if ((s_settingsFilter ?? "").Length > 0) s_settingsMatchCount++;
        }
        return row;
    }

    static Div ToggleRow(string id, string title, string desc, bool on, Action toggle)
    {
        bool match = SettingsMatches(title, desc);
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
        var row = new Div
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
                button,
            ],
        };
        if (match)
        {
            s_matchedRows?.Add(row);
            if ((s_settingsFilter ?? "").Length > 0) s_settingsMatchCount++;
        }
        return row;
    }

    static Node SegButton(string id, AwAUI.Svg.SvgDocument icon, string label, bool active, Action onClick)
    {
        return Ui.IconTextButton(id, icon, label, _ => onClick(), active ? "seg-opt is-active" : "seg-opt", tooltip: label, iconSize: "14px");
    }
}
