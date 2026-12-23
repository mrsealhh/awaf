using Awaf.Core;
using AwAUI.Svg;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Global quick search overlay (Ctrl+Shift+S): searches across fixed drives (or explicit roots) using the
/// persistent filename index (file name mode) or bounded full-text content search (content mode), with
/// debounce, live progress, saved search presets and keyboard/mouse activation.
/// </summary>
public sealed class QuickSearchOverlay : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        if (!store.QuickSearchOpen.Value) return new Div();
        _ = store.QuickSearchVersion.Value;
        QuickSearchMode mode = store.QuickSearchMode.Value;
        string query = store.QuickSearchQuery.Value;
        var results = store.QuickSearchResults.Value;
        var contentResults = store.QuickSearchContentResults.Value;
        _ = store.QuickSearchContentScannedFiles.Value;
        bool contentMode = mode == QuickSearchMode.Content;
        int resultCount = contentMode ? contentResults.Count : results.Count;
        bool loading = store.QuickSearchLoading.Value;
        bool indexing = store.QuickSearchIndexing.Value;
        string scope = store.QuickSearchScopeText;
        string status = store.QuickSearchStatusText;
        string indexIndicatorText = store.QuickSearchIndexIndicator;
        string indexIndicatorDetail = store.QuickSearchIndexIndicatorDetail;
        string? error = store.QuickSearchError.Value;
        int selected = resultCount == 0 ? 0 : Math.Clamp(store.QuickSearchSelectedIndex.Value, 0, resultCount - 1);
        IReadOnlyList<string> terms = SearchQuery.TryParse(query, out SearchQuery parsed, out _) ? parsed.Terms : Array.Empty<string>();
        bool saveBarOpen = store.QuickSearchSaveBarOpen.Value;
        string saveName = store.QuickSearchSaveName.Value;
        var savedSearches = store.SavedSearches.Value;
        _ = store.SavedSearchesVersion.Value;

        Button modeButton = Ui.Button(
            "quick-search-mode-btn",
            contentMode ? "内容" : "文件名",
            e =>
            {
                e.StopPropagation();
                store.ToggleQuickSearchMode();
            },
            "btn sm quick-search-mode-btn" + (contentMode ? " is-content" : ""),
            tooltip: contentMode ? "当前：文件内容搜索（点击或 Ctrl+Tab 切换到文件名）" : "当前：文件名搜索（点击或 Ctrl+Tab 切换到文件内容）");
        modeButton.Style = contentMode
            ? "border-color:var(--accent);color:var(--accent);white-space:nowrap;"
            : "white-space:nowrap;";
        modeButton.Attributes["aria-pressed"] = contentMode ? "true" : "false";

        var quickSearchInput = new Input
        {
            Id = "quick-search-input",
            Ref = store.QuickSearchInputRef,
            Class = (ClassValue)"cmdk-input quick-search-input",
            Value = query,
            Placeholder = contentMode
                ? "搜索文件内容：多词 AND，可附加 type: / ext: / size: / modified:…"
                : "全局搜索：输入文件名，或 type:image / ext:cs / size:>1mb…",
            OnInput = e => store.SetQuickSearchQuery(e.Value),
            OnKeyDown = e =>
            {
                if (store.HandleQuickSearchKeyDown(e))
                {
                    e.PreventDefault();
                    e.StopPropagation();
                }
            },
        };
        quickSearchInput.Attributes["role"] = "searchbox";
        quickSearchInput.Attributes["aria-label"] = contentMode ? "搜索文件内容" : "全局快速搜索";
        Button clearButton = Ui.IconButton(
            "quick-search-clear",
            UiIcons.Close,
            "清空搜索内容",
            e =>
            {
                e.StopPropagation();
                store.ClearQuickSearchQuery();
            },
            "icon-btn search-clear quick-search-clear-btn",
            disabled: query.Length == 0,
            size: "13px");
        var head = new Div
        {
            Class = (ClassValue)"cmdk-head quick-search-head",
            Children =
            [
                Ui.Glyph(UiIcons.Search, "18px", "cmdk-search-icon"),
                quickSearchInput,
                clearButton,
                modeButton,
                new Div { Class = (ClassValue)"search-kbd", Children = [new Text("ESC")] },
                Ui.IconButton("quick-search-close", UiIcons.Close, "关闭快速搜索 (Esc)", e =>
                {
                    e.StopPropagation();
                    store.CloseQuickSearch();
                }, "icon-btn quick-search-close-btn", size: "14px"),
            ],
        };

        var statusChildren = new NodeList();
        if (loading)
        {
            statusChildren.Add(new Div { Class = (ClassValue)(indexing ? "task-spinner" : "quick-search-pulse") });
        }
        var indexIndicator = new Div
        {
            Id = "quick-search-index-indicator",
            Class = (ClassValue)("quick-search-index-indicator" + (indexIndicatorText == "更新中" ? " is-updating" : indexIndicatorText == "直接扫描" ? " is-scanning" : " is-ready")),
            Style = "display:inline-flex;align-items:center;font-size:11px;line-height:1.4;padding:1px 7px;border-radius:999px;border:1px solid var(--border);white-space:nowrap;flex:none;margin-right:8px;",
            Children = [new Text(indexIndicatorText)],
        };
        indexIndicator.Attributes["title"] = indexIndicatorDetail;
        indexIndicator.Attributes["aria-label"] = indexIndicatorDetail;
        indexIndicator.Attributes["data-state"] = indexIndicatorText;
        statusChildren.Add(indexIndicator);
        var statusText = new Text(status) { Class = (ClassValue)"quick-search-status-text" };
        statusChildren.Add(statusText);
        var statusBar = new Div
        {
            Id = "quick-search-status",
            Class = (ClassValue)"cmdk-foot quick-search-status",
            Style = "height:auto;min-height:36px;padding:7px 16px;white-space:normal;",
            Children = statusChildren,
        };
        statusBar.Attributes["role"] = "status";
        statusBar.Attributes["aria-live"] = "polite";

        var list = new Div
        {
            Id = "quick-search-results",
            Class = (ClassValue)"cmdk-list quick-search-results",
            Style = "max-height:440px;min-height:120px;",
        };
        list.Attributes["role"] = "listbox";
        list.Attributes["aria-label"] = "快速搜索结果";
        list.Attributes["aria-activedescendant"] = resultCount > 0
            ? "quick-search-row-" + selected.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : "";

        if (string.IsNullOrWhiteSpace(query))
        {
            if (contentMode)
            {
                list.Children.Add(EmptyPanel("quick-search-empty", UiIcons.Search, "全局内容搜索",
                    $"范围：{scope} · 在文本、代码、Markdown、配置文件中搜索内容（多词 AND，引号短语），支持 ext: / type: / size: / modified: 附加筛选；Ctrl+Tab 切换模式。"));
            }
            else
            {
                list.Children.Add(EmptyPanel("quick-search-empty", UiIcons.Search, "全局快速搜索",
                    $"范围：{scope} · 输入文件名即可边输边搜，支持 type: / ext: / size: / modified: 智能筛选；↑↓ 选择，Enter 打开，Ctrl+Enter 定位。"));
            }
        }
        else if (resultCount == 0 && loading)
        {
            string hint;
            if (contentMode)
            {
                int scannedFiles = store.QuickSearchContentScannedFiles.Value;
                hint = scannedFiles > 0
                    ? $"正在搜索文件内容…（已扫描 {scannedFiles} 个文件）"
                    : "正在搜索文件内容…";
            }
            else
            {
                hint = indexing && store.QuickSearchActiveRoot.Value.Length > 0
                    ? $"正在建立索引：{store.QuickSearchActiveRoot.Value}"
                    : "正在搜索…";
            }
            list.Children.Add(new Div
            {
                Id = "quick-search-loading",
                Class = (ClassValue)"cmdk-empty quick-search-loading",
                Children =
                [
                    new Div { Class = (ClassValue)"task-spinner" },
                    new Text(hint) { Class = (ClassValue)"cmdk-empty-title" },
                    new Text(scope) { Class = (ClassValue)"cmdk-empty-sub" },
                ],
            });
        }
        else if (resultCount == 0)
        {
            string title = error ?? "没有找到匹配项";
            string subtitle = contentMode
                ? $"范围：{scope} · 内容模式：试试更短的关键字（多词需同时出现），或减少 ext: / type: / size: / modified: 筛选。"
                : $"范围：{scope} · 试试更短的关键字，或使用 type: / ext: / size: / modified: 筛选。";
            list.Children.Add(EmptyPanel("quick-search-empty", error is null ? UiIcons.Search : UiIcons.AlertCircle, title, subtitle));
        }
        else if (contentMode)
        {
            for (int i = 0; i < contentResults.Count; i++)
            {
                ContentSearchHit hit = contentResults[i];
                int captured = i;
                bool active = i == selected;
                string folder = string.IsNullOrEmpty(hit.RelativeFolder) ? hit.Root : Path.Combine(hit.Root, hit.RelativeFolder);
                string kindLabel = hit.Entry.TypeName;
                var row = new Div
                {
                    Id = "quick-search-row-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Key = "qs:" + hit.Path,
                    Class = (ClassValue)("cmdk-item quick-search-row quick-search-content-row" + (active ? " is-active" : "")),
                    OnClick = e => { _ = store.ActivateQuickSearchResultAsync(captured); },
                    OnPointerMove = _ =>
                    {
                        if (store.QuickSearchSelectedIndex.Peek() != captured) store.SetQuickSearchSelectedIndex(captured);
                    },
                    Children =
                    [
                        new Div { Class = (ClassValue)"cmdk-icon", Children = [Ui.Glyph(UiIcons.ForKind(hit.Entry.Kind), "15px")] },
                        new Div
                        {
                            Class = (ClassValue)"cmdk-item-text",
                            Children =
                            [
                                NameNode(hit.Name, terms),
                                SnippetNode(hit.Snippet, hit.MatchStart, hit.MatchLength,
                                    i == 0 ? "quick-search-snippet" : "quick-search-snippet-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                                new Text($"{folder} · 第 {hit.LineNumber} 行第 {hit.Column} 列")
                                {
                                    Class = (ClassValue)"cmdk-item-sub quick-search-location",
                                },
                            ],
                        },
                        new Text(kindLabel) { Class = (ClassValue)"cmdk-item-cat" },
                        new Div
                        {
                            Class = (ClassValue)"cmdk-shortcut quick-search-source is-content",
                            Style = "color:var(--accent);border-color:var(--accent-border);",
                            Children = [new Text("内容")],
                        },
                    ],
                };
                row.Attributes["title"] = hit.Path;
                row.Attributes["role"] = "option";
                row.Attributes["aria-selected"] = active ? "true" : "false";
                row.Attributes["aria-label"] = hit.Name;
                list.Children.Add(row);
            }
        }
        else
        {
            for (int i = 0; i < results.Count; i++)
            {
                QuickSearchHit hit = results[i];
                int captured = i;
                bool active = i == selected;
                string folder = string.IsNullOrEmpty(hit.RelativeFolder) ? hit.Root : Path.Combine(hit.Root, hit.RelativeFolder);
                string kindLabel = hit.Entry.IsDirectory ? "文件夹" : hit.Entry.TypeName;
                var row = new Div
                {
                    Id = "quick-search-row-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Key = "qs:" + hit.Path,
                    Class = (ClassValue)("cmdk-item quick-search-row" + (active ? " is-active" : "")),
                    OnClick = e => { _ = store.ActivateQuickSearchResultAsync(captured); },
                    OnPointerMove = _ =>
                    {
                        if (store.QuickSearchSelectedIndex.Peek() != captured) store.SetQuickSearchSelectedIndex(captured);
                    },
                    Children =
                    [
                        new Div { Class = (ClassValue)"cmdk-icon", Children = [Ui.Glyph(UiIcons.ForKind(hit.Entry.Kind), "15px")] },
                        new Div
                        {
                            Class = (ClassValue)"cmdk-item-text",
                            Children =
                            [
                                NameNode(hit.Name, terms),
                                new Text(folder) { Class = (ClassValue)"cmdk-item-sub" },
                            ],
                        },
                        new Text(kindLabel) { Class = (ClassValue)"cmdk-item-cat" },
                        new Div
                        {
                            Class = (ClassValue)("cmdk-shortcut quick-search-source" + (hit.FromIndex ? " is-indexed" : "")),
                            Style = hit.FromIndex ? "color:var(--accent);border-color:var(--accent-border);" : "",
                            Children = [new Text(hit.FromIndex ? "索引" : "扫描")],
                        },
                    ],
                };
                row.Attributes["title"] = hit.Path;
                row.Attributes["role"] = "option";
                row.Attributes["aria-selected"] = active ? "true" : "false";
                row.Attributes["aria-label"] = hit.Name;
                list.Children.Add(row);
            }
        }
        if (loading && resultCount > 0)
        {
            list.Children.Add(new Div
            {
                Class = (ClassValue)"quick-search-refreshing",
                Children = [new Text(contentMode ? "正在刷新内容匹配…" : "正在刷新结果…") { Class = (ClassValue)"cmdk-item-sub" }],
            });
        }

        var footer = new Div
        {
            Class = (ClassValue)"cmdk-foot quick-search-foot",
            Children =
            [
                new Text(contentMode
                    ? "↑↓ 选择 · Enter 打开 · Ctrl+Enter 定位 · Ctrl+Tab 切换模式 · Esc 关闭"
                    : "↑↓ 选择 · Enter 打开 · Ctrl+Enter 定位 · Esc 关闭") { Class = (ClassValue)"cmdk-foot-hint" },
                new Div { Class = (ClassValue)"flex-spacer" },
                Ui.Button("quick-search-save", "保存预设", e =>
                {
                    e.StopPropagation();
                    store.OpenQuickSearchSaveBar();
                }, "btn sm quick-search-save-btn", disabled: string.IsNullOrWhiteSpace(query) || saveBarOpen, tooltip: "保存当前搜索为预设"),
                new Text(resultCount == 0 ? "0 项" : $"{selected + 1} / {resultCount}") { Id = "quick-search-count", Class = (ClassValue)"cmdk-foot-count" },
            ],
        };

        var panelChildren = new NodeList { head };
        if (saveBarOpen)
        {
            panelChildren.Add(new Div
            {
                Id = "quick-search-save-bar",
                Class = (ClassValue)"quick-search-save-bar",
                Style = "display:flex;flex-direction:row;align-items:center;gap:8px;padding:8px 16px;border-top:1px solid var(--border);",
                Children =
                [
                    new Text("保存为预设") { Class = (ClassValue)"quick-search-save-label" },
                    new Input
                    {
                        Id = "quick-search-save-name",
                        Ref = store.QuickSearchSaveInputRef,
                        Class = (ClassValue)"cmdk-input quick-search-save-input",
                        Value = saveName,
                        Placeholder = "预设名称（最多 40 字，留空使用查询内容）",
                        OnInput = e => store.SetQuickSearchSaveName(e.Value),
                        OnKeyDown = e =>
                        {
                            if (store.HandleQuickSearchKeyDown(e))
                            {
                                e.PreventDefault();
                                e.StopPropagation();
                            }
                        },
                    },
                    Ui.Button("quick-search-save-confirm", "保存", e =>
                    {
                        e.StopPropagation();
                        store.ConfirmQuickSearchSave();
                    }, "btn primary sm"),
                    Ui.Button("quick-search-save-cancel", "取消", e =>
                    {
                        e.StopPropagation();
                        store.CloseQuickSearchSaveBar();
                    }, "btn sm"),
                    new Text("Enter 保存 · Esc 取消") { Class = (ClassValue)"cmdk-foot-hint" },
                ],
            });
        }
        if (savedSearches.Count > 0)
        {
            var savedBar = new Div
            {
                Id = "quick-search-saved",
                Class = (ClassValue)"quick-search-saved-bar",
                Style = "display:flex;flex-direction:row;flex-wrap:wrap;align-items:center;gap:6px;padding:8px 16px;border-bottom:1px solid var(--border);",
            };
            savedBar.Children.Add(new Text("已存预设") { Class = (ClassValue)"quick-search-saved-label" });
            foreach (SavedSearch saved in savedSearches)
            {
                string id = saved.Id;
                bool isContent = string.Equals(saved.Mode, "content", StringComparison.OrdinalIgnoreCase);
                string label = (isContent ? "内容 · " : "文件名 · ") + saved.Name;
                var apply = Ui.Button("quick-search-saved-" + id, label, e =>
                {
                    e.StopPropagation();
                    store.ApplySavedSearch(id);
                }, "btn sm quick-search-saved-apply", tooltip: "应用预设：" + saved.Query);
                var delete = Ui.IconButton("quick-search-saved-delete-" + id, UiIcons.Close, "删除预设：" + saved.Name, e =>
                {
                    e.StopPropagation();
                    store.DeleteSavedSearch(id);
                }, "icon-btn quick-search-saved-delete", size: "12px");
                savedBar.Children.Add(new Div
                {
                    Class = (ClassValue)"quick-search-saved-chip",
                    Style = "display:flex;flex-direction:row;align-items:center;gap:2px;",
                    Children = [apply, delete],
                });
            }
            panelChildren.Add(savedBar);
        }
        panelChildren.Add(statusBar);
        panelChildren.Add(list);
        panelChildren.Add(footer);

        var quickPanel = new Div
        {
            Id = "quick-search-panel",
            Class = (ClassValue)"cmdk-panel quick-search-panel",
            Style = "width:780px;max-width:92vw;max-height:78vh;",
            OnPointerDown = e => e.StopPropagation(),
            OnClick = e => e.StopPropagation(),
            Children = panelChildren,
        };
        quickPanel.Attributes["role"] = "dialog";
        quickPanel.Attributes["aria-modal"] = "true";
        quickPanel.Attributes["aria-label"] = "快速搜索";
        return new Div
        {
            Id = "quick-search-overlay",
            Class = (ClassValue)(ThemeRuntime.ScopeClass(store) + " overlay-layer cmdk-backdrop quick-search-backdrop"),
            OnPointerDown = e =>
            {
                if (ReferenceEquals(e.Target, e.CurrentTarget)) store.CloseQuickSearch();
            },
            Children = [quickPanel],
        };
    }

    static Node EmptyPanel(string id, SvgDocument icon, string title, string subtitle) =>
        new Div
        {
            Id = id,
            Class = (ClassValue)"cmdk-empty quick-search-empty",
            Children =
            [
                Ui.Glyph(icon, "24px", "cmdk-empty-icon"),
                new Text(title) { Class = (ClassValue)"cmdk-empty-title" },
                new Text(subtitle) { Class = (ClassValue)"cmdk-empty-sub" },
            ],
        };

    static Node SnippetNode(string snippet, int start, int length, string id)
    {
        var div = new Div
        {
            Id = id,
            Class = (ClassValue)"cmdk-item-sub quick-search-snippet",
            Style = "display:block;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;",
        };
        if (snippet.Length == 0) return div;
        start = Math.Clamp(start, 0, snippet.Length);
        length = Math.Clamp(length, 0, snippet.Length - start);
        if (start > 0) div.Children.Add(new Text(snippet[..start]));
        if (length > 0)
        {
            div.Children.Add(new Text(snippet.Substring(start, length))
            {
                Class = (ClassValue)"quick-search-match",
                Style = "color:var(--accent);font-weight:800;",
            });
        }
        if (start + length < snippet.Length) div.Children.Add(new Text(snippet[(start + length)..]));
        return div;
    }

    static Node NameNode(string name, IReadOnlyList<string> terms)
    {
        var title = new Div
        {
            Class = (ClassValue)"cmdk-item-title quick-search-name",
            Style = "display:flex;flex-direction:row;align-items:center;white-space:nowrap;overflow:hidden;min-width:0;",
        };
        if (terms.Count == 0 || name.Length == 0)
        {
            title.Children.Add(new Text(name) { Style = "white-space:nowrap;" });
            return title;
        }

        int position = 0;
        while (position < name.Length)
        {
            int bestIndex = -1, bestLength = 0;
            foreach (string term in terms)
            {
                if (term.Length == 0) continue;
                int found = name.IndexOf(term, position, StringComparison.OrdinalIgnoreCase);
                if (found >= 0 && (bestIndex < 0 || found < bestIndex || (found == bestIndex && term.Length > bestLength)))
                {
                    bestIndex = found;
                    bestLength = term.Length;
                }
            }
            if (bestIndex < 0)
            {
                title.Children.Add(new Text(name[position..]) { Style = "white-space:nowrap;" });
                break;
            }
            if (bestIndex > position)
                title.Children.Add(new Text(name[position..bestIndex]) { Style = "white-space:nowrap;" });
            title.Children.Add(new Text(name.Substring(bestIndex, bestLength))
            {
                Class = (ClassValue)"quick-search-match",
                Style = "color:var(--accent);font-weight:800;white-space:nowrap;",
            });
            position = bestIndex + bestLength;
        }
        return title;
    }
}
