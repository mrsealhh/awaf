using System.Globalization;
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
        bool contentRegex = store.QuickSearchContentRegex.Value;
        bool contentCaseSensitive = store.QuickSearchContentCaseSensitive.Value;
        bool contentFixed = store.QuickSearchContentFixed.Value;
        int contentContextLines = Math.Clamp(store.QuickSearchContentContextLines.Value, 0, AwafStore.MaxQuickSearchContentContextLines);
        int contentMaxHits = store.QuickSearchContentMaxHitsEffective;
        string contentGlobs = store.QuickSearchContentGlobs.Value;
        string contentOptionsSummary = store.QuickSearchContentOptionsSummary;
        int resultCount = contentMode ? contentResults.Count : results.Count;
        bool loading = store.QuickSearchLoading.Value;
        bool indexing = store.QuickSearchIndexing.Value;
        string scope = store.QuickSearchScopeText;
        string status = store.QuickSearchStatusText;
        string indexIndicatorText = store.QuickSearchIndexIndicator;
        string indexIndicatorDetail = store.QuickSearchIndexIndicatorDetail;
        _ = store.IndexDiagnosticsVersion.Value;
        string indexDiagnosticText = store.QuickSearchIndexDiagnosticText;
        string indexDiagnosticDetail = store.QuickSearchIndexDiagnosticDetail;
        string indexEngineBadge = store.QuickSearchIndexEngineBadge;
        string? error = store.QuickSearchError.Value;
        int selected = resultCount == 0 ? 0 : Math.Clamp(store.QuickSearchSelectedIndex.Value, 0, resultCount - 1);
        IReadOnlyList<string> terms = SearchQuery.TryParse(query, out SearchQuery parsed, out _) ? parsed.Terms : Array.Empty<string>();
        bool saveBarOpen = store.QuickSearchSaveBarOpen.Value;
        string saveName = store.QuickSearchSaveName.Value;
        var savedSearches = store.SavedSearches.Value;
        _ = store.SavedSearchesVersion.Value;

        Button modeButton = Ui.Button(
            "quick-search-mode-btn",
            contentMode ? Awaf.Core.Loc.T("内容") : Awaf.Core.Loc.T("文件名"),
            e =>
            {
                e.StopPropagation();
                store.ToggleQuickSearchMode();
            },
            "btn sm quick-search-mode-btn" + (contentMode ? " is-content" : ""),
            tooltip: contentMode ? Awaf.Core.Loc.T("当前：文件内容搜索（点击或 Ctrl+Tab 切换到文件名）") : Awaf.Core.Loc.T("当前：文件名搜索（点击或 Ctrl+Tab 切换到文件内容）"));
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
                ? Awaf.Core.Loc.T("搜索文件内容：多词 AND，可附加 type: / ext: / size: / modified:…")
                : Awaf.Core.Loc.T("全局搜索：输入文件名，或 type:image / ext:cs / size:>1mb…"),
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
        quickSearchInput.Attributes["aria-label"] = contentMode ? Awaf.Core.Loc.T("搜索文件内容") : Awaf.Core.Loc.T("全局快速搜索");
        Button clearButton = Ui.IconButton(
            "quick-search-clear",
            UiIcons.Close,
            Awaf.Core.Loc.T("清空搜索内容"),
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
                Ui.IconButton("quick-search-close", UiIcons.Close, Awaf.Core.Loc.T("关闭快速搜索 (Esc)"), e =>
                {
                    e.StopPropagation();
                    store.CloseQuickSearch();
                }, "icon-btn quick-search-close-btn", size: "14px"),
            ],
        };

        Div? contentOptionsBar = null;
        if (contentMode)
        {
            Button regexButton = Ui.Button(
                "quick-search-opt-regex",
                Awaf.Core.Loc.T("正则"),
                e =>
                {
                    e.StopPropagation();
                    store.ToggleQuickSearchContentRegex();
                    store.FocusLater(store.QuickSearchInputRef);
                },
                "btn sm quick-search-opt-btn" + (contentRegex ? " is-active" : ""),
                tooltip: Awaf.Core.Loc.T("正则表达式匹配（如 needle\\d+、^class）；与固定字符串同时开启时固定字符串优先"));
            regexButton.Attributes["aria-label"] = Awaf.Core.Loc.T("正则表达式匹配");
            regexButton.Attributes["aria-pressed"] = contentRegex ? "true" : "false";

            Button caseButton = Ui.Button(
                "quick-search-opt-case",
                Awaf.Core.Loc.T("区分大小写"),
                e =>
                {
                    e.StopPropagation();
                    store.ToggleQuickSearchContentCaseSensitive();
                    store.FocusLater(store.QuickSearchInputRef);
                },
                "btn sm quick-search-opt-btn" + (contentCaseSensitive ? " is-active" : ""),
                tooltip: Awaf.Core.Loc.T("区分大小写匹配（关闭时忽略大小写）"));
            caseButton.Attributes["aria-label"] = Awaf.Core.Loc.T("区分大小写");
            caseButton.Attributes["aria-pressed"] = contentCaseSensitive ? "true" : "false";

            Button fixedButton = Ui.Button(
                "quick-search-opt-fixed",
                Awaf.Core.Loc.T("固定字符串"),
                e =>
                {
                    e.StopPropagation();
                    store.ToggleQuickSearchContentFixed();
                    store.FocusLater(store.QuickSearchInputRef);
                },
                "btn sm quick-search-opt-btn" + (contentFixed ? " is-active" : ""),
                tooltip: Awaf.Core.Loc.T("按字面量匹配整段查询（特殊字符不再解释）；优先于正则"));
            fixedButton.Attributes["aria-label"] = Awaf.Core.Loc.T("固定字符串匹配");
            fixedButton.Attributes["aria-pressed"] = contentFixed ? "true" : "false";

            string contextLabel = contentContextLines == 0 ? Awaf.Core.Loc.T("上下文:关") : Awaf.Core.Loc.T($"上下文:{contentContextLines}");
            string contextTooltip = contentContextLines == 0
                ? Awaf.Core.Loc.T("上下文行数：关闭（点击切换 0/1/2/3 行）")
                : Awaf.Core.Loc.T($"上下文行数：{contentContextLines} 行（点击切换 0/1/2/3 行）");
            Button contextButton = Ui.Button(
                "quick-search-opt-context",
                contextLabel,
                e =>
                {
                    e.StopPropagation();
                    store.CycleQuickSearchContentContextLines();
                    store.FocusLater(store.QuickSearchInputRef);
                },
                "btn sm quick-search-opt-btn" + (contentContextLines > 0 ? " is-active" : ""),
                tooltip: contextTooltip);
            contextButton.Attributes["aria-label"] = contextTooltip;
            contextButton.Attributes["aria-pressed"] = contentContextLines > 0 ? "true" : "false";

            string maxHitsTooltip = Awaf.Core.Loc.T($"每文件最多返回命中数：{contentMaxHits} 条（点击循环 1/2/3/5 条；1 条为经典每文件单条）");
            Button maxHitsButton = Ui.Button(
                "quick-search-opt-multihit",
                Awaf.Core.Loc.T($"每文件:{contentMaxHits}"),
                e =>
                {
                    e.StopPropagation();
                    store.CycleQuickSearchContentMaxHitsPerFile();
                    store.FocusLater(store.QuickSearchInputRef);
                },
                "btn sm quick-search-opt-btn quick-search-opt-multihit" + (contentMaxHits > 1 ? " is-active" : ""),
                tooltip: maxHitsTooltip);
            maxHitsButton.Attributes["aria-label"] = Awaf.Core.Loc.T($"每文件最多命中数（当前 {contentMaxHits}，可切换 1/2/3/5）");
            maxHitsButton.Attributes["aria-pressed"] = contentMaxHits > 1 ? "true" : "false";
            maxHitsButton.Attributes["data-max-hits"] = contentMaxHits.ToString(System.Globalization.CultureInfo.InvariantCulture);

            var globsInput = new Input
            {
                Id = "quick-search-opt-globs",
                Ref = store.QuickSearchGlobsInputRef,
                Class = (ClassValue)"cmdk-input quick-search-opt-globs",
                Value = contentGlobs,
                Placeholder = Awaf.Core.Loc.T("文件过滤 glob：*.cs, !bin/**（逗号或空格分隔）"),
                OnInput = e => store.SetQuickSearchContentGlobs(e.Value),
                OnKeyDown = e =>
                {
                    string key = e.Key ?? "";
                    if (key.Equals("Enter", StringComparison.OrdinalIgnoreCase))
                    {
                        // Globs are applied live; Enter must not submit/close/activate a result.
                        e.PreventDefault();
                        e.StopPropagation();
                        return;
                    }
                    if (store.HandleQuickSearchKeyDown(e))
                    {
                        e.PreventDefault();
                        e.StopPropagation();
                    }
                },
            };
            globsInput.Attributes["aria-label"] = Awaf.Core.Loc.T("文件过滤 glob（逗号或空格分隔，最多 32 条）");
            globsInput.Attributes["title"] = Awaf.Core.Loc.T("包含/排除模式，例如 *.cs !bin/**；逗号或空格分隔，最多 32 条");

            contentOptionsBar = new Div
            {
                Id = "quick-search-content-options",
                Class = (ClassValue)"quick-search-content-options",
                Children =
                [
                    new Text(Awaf.Core.Loc.T("内容选项")) { Class = (ClassValue)"quick-search-opt-label" },
                    regexButton,
                    caseButton,
                    fixedButton,
                    contextButton,
                    maxHitsButton,
                    globsInput,
                ],
            };
            contentOptionsBar.Attributes["role"] = "toolbar";
            contentOptionsBar.Attributes["aria-label"] = Awaf.Core.Loc.T("内容搜索高级选项");
        }

        var statusChildren = new NodeList();
        if (loading)
        {
            statusChildren.Add(new Div { Class = (ClassValue)(indexing ? "task-spinner" : "quick-search-pulse") });
        }
        var indexIndicator = new Div
        {
            Id = "quick-search-index-indicator",
            Class = (ClassValue)("quick-search-index-indicator" + (indexIndicatorText == Awaf.Core.Loc.T("更新中") ? " is-updating" : indexIndicatorText == Awaf.Core.Loc.T("直接扫描") ? " is-scanning" : " is-ready")),
            Style = "display:inline-flex;align-items:center;font-size:11px;line-height:1.4;padding:1px 7px;border-radius:999px;border:1px solid var(--border);white-space:nowrap;flex:none;margin-right:8px;",
            Children = [new Text(indexIndicatorText)],
        };
        indexIndicator.Attributes["title"] = indexIndicatorDetail + " · " + indexDiagnosticText;
        indexIndicator.Attributes["aria-label"] = indexIndicatorDetail + " · " + indexDiagnosticText;
        indexIndicator.Attributes["data-state"] = indexIndicatorText;
        statusChildren.Add(indexIndicator);
        var statusText = new Text(status) { Class = (ClassValue)"quick-search-status-text" };
        statusChildren.Add(statusText);
        var indexDetail = new Div
        {
            Id = "quick-search-index-detail",
            Class = (ClassValue)"quick-search-index-detail",
            Children =
            [
                new Div
                {
                    Id = "quick-search-index-badge",
                    Class = (ClassValue)"quick-search-index-badge",
                    Children = [new Text(indexEngineBadge)],
                },
                new Text(indexDiagnosticText) { Class = (ClassValue)"quick-search-index-detail-text" },
            ],
        };
        indexDetail.Attributes["title"] = indexDiagnosticDetail;
        indexDetail.Attributes["aria-label"] = indexDiagnosticDetail;
        indexDetail.Attributes["role"] = "note";
        statusChildren.Add(indexDetail);
        var statusBar = new Div
        {
            Id = "quick-search-status",
            Class = (ClassValue)"cmdk-foot quick-search-status",
            Style = "height:auto;min-height:36px;padding:7px 16px;white-space:normal;flex-wrap:wrap;row-gap:4px;",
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
        list.Attributes["aria-label"] = Awaf.Core.Loc.T("快速搜索结果");
        list.Attributes["aria-activedescendant"] = resultCount > 0
            ? "quick-search-row-" + selected.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : "";

        string contentOptionSuffix = contentOptionsSummary.Length == 0 ? "" : Awaf.Core.Loc.T($" · 当前选项：{contentOptionsSummary}");
        if (string.IsNullOrWhiteSpace(query))
        {
            if (contentMode)
            {
                list.Children.Add(EmptyPanel("quick-search-empty", UiIcons.Search, Awaf.Core.Loc.T("全局内容搜索"),
                    Awaf.Core.Loc.T($"范围：{scope} · 在文本、代码、Markdown、配置文件中搜索内容（多词 AND，引号短语），支持 ext: / type: / size: / modified: 附加筛选；Ctrl+Tab 切换模式。{contentOptionSuffix}")));
            }
            else
            {
                list.Children.Add(EmptyPanel("quick-search-empty", UiIcons.Search, Awaf.Core.Loc.T("全局快速搜索"),
                    Awaf.Core.Loc.T($"范围：{scope} · 输入文件名即可边输边搜，支持 type: / ext: / size: / modified: 智能筛选；↑↓ 选择，Enter 打开，Ctrl+Enter 定位。")));
            }
        }
        else if (resultCount == 0 && loading)
        {
            string hint;
            if (contentMode)
            {
                int scannedFiles = store.QuickSearchContentScannedFiles.Value;
                hint = scannedFiles > 0
                    ? Awaf.Core.Loc.T($"正在搜索文件内容…（已扫描 {scannedFiles} 个文件）{contentOptionSuffix}")
                    : Awaf.Core.Loc.T("正在搜索文件内容…") + contentOptionSuffix;
            }
            else
            {
                hint = indexing && store.QuickSearchActiveRoot.Value.Length > 0
                    ? Awaf.Core.Loc.T($"正在建立索引：{store.QuickSearchActiveRoot.Value}")
                    : Awaf.Core.Loc.T("正在搜索…");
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
            string title = error ?? Awaf.Core.Loc.T("没有找到匹配项");
            string subtitle = contentMode
                ? Awaf.Core.Loc.T($"范围：{scope} · 内容模式：试试更短的关键字（多词需同时出现），或减少 ext: / type: / size: / modified: 筛选。{contentOptionSuffix}")
                : Awaf.Core.Loc.T($"范围：{scope} · 试试更短的关键字，或使用 type: / ext: / size: / modified: 筛选。");
            list.Children.Add(EmptyPanel("quick-search-empty", error is null ? UiIcons.Search : UiIcons.AlertCircle, title, subtitle));
        }
        else if (contentMode)
        {
            if (contentMaxHits > 1)
            {
                int groupIndex = 0;
                int hitIndex = 0;
                while (hitIndex < contentResults.Count)
                {
                    ContentSearchHit first = contentResults[hitIndex];
                    int groupEnd = hitIndex + 1;
                    while (groupEnd < contentResults.Count &&
                           string.Equals(contentResults[groupEnd].Path, first.Path, StringComparison.OrdinalIgnoreCase))
                        groupEnd++;
                    int groupCount = groupEnd - hitIndex;
                    string groupFolder = string.IsNullOrEmpty(first.RelativeFolder) ? first.Root : Path.Combine(first.Root, first.RelativeFolder);
                    var groupHead = new Div
                    {
                        Id = "quick-search-content-group-head-" + groupIndex.ToString(CultureInfo.InvariantCulture),
                        Class = (ClassValue)"quick-search-content-group-head",
                        Children =
                        [
                            new Div { Class = (ClassValue)"cmdk-icon", Children = [Ui.Glyph(UiIcons.ForKind(first.Entry.Kind), "15px")] },
                            new Div
                            {
                                Class = (ClassValue)"cmdk-item-text",
                                Children =
                                [
                                    NameNode(first.Name, terms),
                                    new Text(groupFolder) { Class = (ClassValue)"cmdk-item-sub quick-search-content-group-path" },
                                ],
                            },
                            new Text(first.Entry.TypeName) { Class = (ClassValue)"cmdk-item-cat" },
                            new Text(Awaf.Core.Loc.T($"{groupCount} 处")) { Class = (ClassValue)"quick-search-content-hitcount" },
                            new Div
                            {
                                Class = (ClassValue)"cmdk-shortcut quick-search-source is-content",
                                Style = "color:var(--accent);border-color:var(--accent-border);",
                                Children = [new Text(Awaf.Core.Loc.T("内容"))],
                            },
                        ],
                    };
                    groupHead.Attributes["title"] = first.Path;
                    groupHead.Attributes["role"] = "presentation";
                    groupHead.Attributes["aria-label"] = Awaf.Core.Loc.T($"{first.Name} · {groupFolder} · 共 {groupCount} 处匹配");

                    var groupChildren = new NodeList { groupHead };
                    for (int j = hitIndex; j < groupEnd; j++)
                    {
                        ContentSearchHit hit = contentResults[j];
                        int captured = j;
                        bool active = j == selected;
                        var hitChildren = new NodeList();
                        hitChildren.Add(new Text(Awaf.Core.Loc.T($"行 {hit.LineNumber} · 列 {hit.Column}"))
                        {
                            Class = (ClassValue)"cmdk-item-sub quick-search-location quick-search-hit-location",
                        });
                        if (hit.ContextBefore.Count > 0)
                        {
                            foreach (string line in hit.ContextBefore)
                                hitChildren.Add(new Text("  " + line) { Class = (ClassValue)"cmdk-item-sub quick-search-context" });
                        }
                        hitChildren.Add(SnippetNode(hit.Snippet, hit.MatchStart, hit.MatchLength,
                            j == 0 ? "quick-search-snippet" : "quick-search-snippet-" + j.ToString(CultureInfo.InvariantCulture)));
                        if (hit.ContextAfter.Count > 0)
                        {
                            foreach (string line in hit.ContextAfter)
                                hitChildren.Add(new Text("  " + line) { Class = (ClassValue)"cmdk-item-sub quick-search-context" });
                        }
                        var hitRow = new Div
                        {
                            Id = "quick-search-row-" + j.ToString(CultureInfo.InvariantCulture),
                            Key = "qs:" + hit.Path + ":" + j.ToString(CultureInfo.InvariantCulture),
                            Class = (ClassValue)("cmdk-item quick-search-row quick-search-content-row quick-search-content-hit" + (active ? " is-active" : "")),
                            OnClick = e => { _ = store.ActivateQuickSearchResultAsync(captured); },
                            OnPointerMove = _ =>
                            {
                                if (store.QuickSearchSelectedIndex.Peek() != captured) store.SetQuickSearchSelectedIndex(captured);
                            },
                            Children =
                            [
                                new Div
                                {
                                    Class = (ClassValue)"cmdk-item-text quick-search-hit-text",
                                    Children = hitChildren,
                                },
                            ],
                        };
                        hitRow.Attributes["title"] = hit.Path + Awaf.Core.Loc.T(" · 行 ") + hit.LineNumber.ToString(CultureInfo.InvariantCulture) + Awaf.Core.Loc.T(" · 列 ") + hit.Column.ToString(CultureInfo.InvariantCulture);
                        hitRow.Attributes["role"] = "option";
                        hitRow.Attributes["aria-selected"] = active ? "true" : "false";
                        hitRow.Attributes["aria-label"] = Awaf.Core.Loc.T($"{hit.Name} 第 {hit.LineNumber} 行第 {hit.Column} 列");
                        hitRow.Attributes["data-hit-index"] = captured.ToString(CultureInfo.InvariantCulture);
                        hitRow.Attributes["data-line"] = hit.LineNumber.ToString(CultureInfo.InvariantCulture);
                        hitRow.Attributes["data-column"] = hit.Column.ToString(CultureInfo.InvariantCulture);
                        groupChildren.Add(hitRow);
                    }
                    var group = new Div
                    {
                        Id = "quick-search-content-group-" + groupIndex.ToString(CultureInfo.InvariantCulture),
                        Key = "qsg:" + first.Path + ":" + groupIndex.ToString(CultureInfo.InvariantCulture),
                        Class = (ClassValue)"quick-search-content-group",
                        Children = groupChildren,
                    };
                    group.Attributes["role"] = "group";
                    group.Attributes["aria-label"] = Awaf.Core.Loc.T($"{first.Name}（{groupCount} 处匹配）");
                    list.Children.Add(group);
                    groupIndex++;
                    hitIndex = groupEnd;
                }
            }
            else
            {
                for (int i = 0; i < contentResults.Count; i++)
                {
                    ContentSearchHit hit = contentResults[i];
                    int captured = i;
                    bool active = i == selected;
                    string folder = string.IsNullOrEmpty(hit.RelativeFolder) ? hit.Root : Path.Combine(hit.Root, hit.RelativeFolder);
                    string kindLabel = hit.Entry.TypeName;
                    var contentTextChildren = new NodeList { NameNode(hit.Name, terms) };
                    if (hit.ContextBefore.Count > 0)
                    {
                        foreach (string line in hit.ContextBefore)
                            contentTextChildren.Add(new Text("  " + line) { Class = (ClassValue)"cmdk-item-sub quick-search-context" });
                    }
                    contentTextChildren.Add(SnippetNode(hit.Snippet, hit.MatchStart, hit.MatchLength,
                        i == 0 ? "quick-search-snippet" : "quick-search-snippet-" + i.ToString(CultureInfo.InvariantCulture)));
                    if (hit.ContextAfter.Count > 0)
                    {
                        foreach (string line in hit.ContextAfter)
                            contentTextChildren.Add(new Text("  " + line) { Class = (ClassValue)"cmdk-item-sub quick-search-context" });
                    }
                    contentTextChildren.Add(new Text(Awaf.Core.Loc.T($"{folder} · 第 {hit.LineNumber} 行第 {hit.Column} 列"))
                    {
                        Class = (ClassValue)"cmdk-item-sub quick-search-location",
                    });
                    var row = new Div
                    {
                        Id = "quick-search-row-" + i.ToString(CultureInfo.InvariantCulture),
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
                                Children = contentTextChildren,
                            },
                            new Text(kindLabel) { Class = (ClassValue)"cmdk-item-cat" },
                            new Div
                            {
                                Class = (ClassValue)"cmdk-shortcut quick-search-source is-content",
                                Style = "color:var(--accent);border-color:var(--accent-border);",
                                Children = [new Text(Awaf.Core.Loc.T("内容"))],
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
        }
        else
        {
            for (int i = 0; i < results.Count; i++)
            {
                QuickSearchHit hit = results[i];
                int captured = i;
                bool active = i == selected;
                string folder = string.IsNullOrEmpty(hit.RelativeFolder) ? hit.Root : Path.Combine(hit.Root, hit.RelativeFolder);
                string kindLabel = hit.Entry.IsDirectory ? Awaf.Core.Loc.T("文件夹") : hit.Entry.TypeName;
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
                            Children = [new Text(hit.FromIndex ? Awaf.Core.Loc.T("索引") : Awaf.Core.Loc.T("扫描"))],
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
                Children = [new Text(contentMode ? Awaf.Core.Loc.T("正在刷新内容匹配…") : Awaf.Core.Loc.T("正在刷新结果…")) { Class = (ClassValue)"cmdk-item-sub" }],
            });
        }

        var footer = new Div
        {
            Class = (ClassValue)"cmdk-foot quick-search-foot",
            Children =
            [
                new Text(contentMode
                    ? Awaf.Core.Loc.T("↑↓ 选择 · Enter 打开 · Ctrl+Enter 定位 · Ctrl+Tab 切换模式 · Esc 关闭")
                    : Awaf.Core.Loc.T("↑↓ 选择 · Enter 打开 · Ctrl+Enter 定位 · Esc 关闭")) { Class = (ClassValue)"cmdk-foot-hint" },
                new Div { Class = (ClassValue)"flex-spacer" },
                Ui.Button("quick-search-save", Awaf.Core.Loc.T("保存预设"), e =>
                {
                    e.StopPropagation();
                    store.OpenQuickSearchSaveBar();
                }, "btn sm quick-search-save-btn", disabled: string.IsNullOrWhiteSpace(query) || saveBarOpen, tooltip: Awaf.Core.Loc.T("保存当前搜索为预设")),
                new Text(resultCount == 0 ? Awaf.Core.Loc.T("0 项") : $"{selected + 1} / {resultCount}") { Id = "quick-search-count", Class = (ClassValue)"cmdk-foot-count" },
            ],
        };

        var panelChildren = new NodeList { head };
        if (contentOptionsBar is not null) panelChildren.Add(contentOptionsBar);
        if (saveBarOpen)
        {
            panelChildren.Add(new Div
            {
                Id = "quick-search-save-bar",
                Class = (ClassValue)"quick-search-save-bar",
                Style = "display:flex;flex-direction:row;align-items:center;gap:8px;padding:8px 16px;border-top:1px solid var(--border);",
                Children =
                [
                    new Text(Awaf.Core.Loc.T("保存为预设")) { Class = (ClassValue)"quick-search-save-label" },
                    new Input
                    {
                        Id = "quick-search-save-name",
                        Ref = store.QuickSearchSaveInputRef,
                        Class = (ClassValue)"cmdk-input quick-search-save-input",
                        Value = saveName,
                        Placeholder = Awaf.Core.Loc.T("预设名称（最多 40 字，留空使用查询内容）"),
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
                    Ui.Button("quick-search-save-confirm", Awaf.Core.Loc.T("保存"), e =>
                    {
                        e.StopPropagation();
                        store.ConfirmQuickSearchSave();
                    }, "btn primary sm"),
                    Ui.Button("quick-search-save-cancel", Awaf.Core.Loc.T("取消"), e =>
                    {
                        e.StopPropagation();
                        store.CloseQuickSearchSaveBar();
                    }, "btn sm"),
                    new Text(Awaf.Core.Loc.T("Enter 保存 · Esc 取消")) { Class = (ClassValue)"cmdk-foot-hint" },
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
            savedBar.Children.Add(new Text(Awaf.Core.Loc.T("已存预设")) { Class = (ClassValue)"quick-search-saved-label" });
            foreach (SavedSearch saved in savedSearches)
            {
                string id = saved.Id;
                bool isContent = string.Equals(saved.Mode, "content", StringComparison.OrdinalIgnoreCase);
                string label = (isContent ? Awaf.Core.Loc.T("内容 · ") : Awaf.Core.Loc.T("文件名 · ")) + saved.Name;
                string optionSummary = isContent ? saved.ContentOptionsSummary : "";
                string applyTooltip = Awaf.Core.Loc.T("应用预设：") + saved.Query + (optionSummary.Length > 0 ? Awaf.Core.Loc.T(" · 选项：") + optionSummary : "");
                var apply = Ui.Button("quick-search-saved-" + id, label, e =>
                {
                    e.StopPropagation();
                    store.ApplySavedSearch(id);
                }, "btn sm quick-search-saved-apply", tooltip: applyTooltip);
                apply.Attributes["aria-label"] = label + (optionSummary.Length > 0 ? "（" + optionSummary + "）" : "");
                apply.Attributes["data-options"] = optionSummary;
                var delete = Ui.IconButton("quick-search-saved-delete-" + id, UiIcons.Close, Awaf.Core.Loc.T("删除预设：") + saved.Name, e =>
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
        quickPanel.Attributes["aria-label"] = Awaf.Core.Loc.T("快速搜索");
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
