using Awaf.Core;
using AwAUI.Svg;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Global quick search overlay (Ctrl+Shift+S): searches across fixed drives (or explicit roots) using the
/// persistent filename index with debounce, live per-root indexing progress and keyboard/mouse activation.
/// </summary>
public sealed class QuickSearchOverlay : Component
{
    protected override Node Build()
    {
        var store = Use<AwafStore>();
        if (!store.QuickSearchOpen.Value) return new Div();
        _ = store.QuickSearchVersion.Value;
        _ = store.QuickSearchQuery.Value;
        _ = store.QuickSearchResults.Value;
        _ = store.QuickSearchLoading.Value;
        _ = store.QuickSearchIndexing.Value;
        _ = store.QuickSearchSelectedIndex.Value;

        string query = store.QuickSearchQuery.Value;
        var results = store.QuickSearchResults.Value;
        bool loading = store.QuickSearchLoading.Value;
        bool indexing = store.QuickSearchIndexing.Value;
        string scope = store.QuickSearchScopeText;
        string status = store.QuickSearchStatusText;
        string? error = store.QuickSearchError.Value;
        int selected = results.Count == 0 ? 0 : Math.Clamp(store.QuickSearchSelectedIndex.Value, 0, results.Count - 1);
        IReadOnlyList<string> terms = SearchQuery.TryParse(query, out SearchQuery parsed, out _) ? parsed.Terms : Array.Empty<string>();

        var head = new Div
        {
            Class = (ClassValue)"cmdk-head quick-search-head",
            Children =
            [
                Ui.Glyph(UiIcons.Search, "18px", "cmdk-search-icon"),
                new Input
                {
                    Id = "quick-search-input",
                    Ref = store.QuickSearchInputRef,
                    Class = (ClassValue)"cmdk-input quick-search-input",
                    Value = query,
                    Placeholder = "全局搜索：输入文件名，或 type:image / ext:cs / size:>1mb…",
                    OnInput = e => store.SetQuickSearchQuery(e.Value),
                    OnKeyDown = e =>
                    {
                        if (store.HandleQuickSearchKeyDown(e))
                        {
                            e.PreventDefault();
                            e.StopPropagation();
                        }
                    },
                },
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
        var statusText = new Text(status) { Class = (ClassValue)"quick-search-status-text" };
        statusChildren.Add(statusText);
        var statusBar = new Div
        {
            Id = "quick-search-status",
            Class = (ClassValue)"cmdk-foot quick-search-status",
            Style = "height:auto;min-height:36px;padding:7px 16px;white-space:normal;",
            Children = statusChildren,
        };

        var list = new Div
        {
            Id = "quick-search-results",
            Class = (ClassValue)"cmdk-list quick-search-results",
            Style = "max-height:440px;min-height:120px;",
        };

        if (string.IsNullOrWhiteSpace(query))
        {
            list.Children.Add(EmptyPanel("quick-search-empty", UiIcons.Search, "全局快速搜索",
                $"范围：{scope} · 输入文件名即可边输边搜，支持 type: / ext: / size: / modified: 智能筛选；↑↓ 选择，Enter 打开，Ctrl+Enter 定位。"));
        }
        else if (results.Count == 0 && loading)
        {
            string hint = indexing && store.QuickSearchActiveRoot.Value.Length > 0
                ? $"正在建立索引：{store.QuickSearchActiveRoot.Value}"
                : "正在搜索…";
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
        else if (results.Count == 0)
        {
            string title = error ?? "没有找到匹配项";
            list.Children.Add(EmptyPanel("quick-search-empty", error is null ? UiIcons.Search : UiIcons.AlertCircle, title,
                $"范围：{scope} · 试试更短的关键字，或使用 type: / ext: / size: / modified: 筛选。"));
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
                row.Attributes["aria-selected"] = active ? "true" : "false";
                list.Children.Add(row);
            }
        }
        if (loading && results.Count > 0)
        {
            list.Children.Add(new Div
            {
                Class = (ClassValue)"quick-search-refreshing",
                Children = [new Text("正在刷新结果…") { Class = (ClassValue)"cmdk-item-sub" }],
            });
        }

        var footer = new Div
        {
            Class = (ClassValue)"cmdk-foot quick-search-foot",
            Children =
            [
                new Text("↑↓ 选择 · Enter 打开 · Ctrl+Enter 定位 · Esc 关闭") { Class = (ClassValue)"cmdk-foot-hint" },
                new Div { Class = (ClassValue)"flex-spacer" },
                new Text(results.Count == 0 ? "0 项" : $"{selected + 1} / {results.Count}") { Id = "quick-search-count", Class = (ClassValue)"cmdk-foot-count" },
            ],
        };

        return new Div
        {
            Id = "quick-search-overlay",
            Class = (ClassValue)(ThemeRuntime.ScopeClass(store) + " overlay-layer cmdk-backdrop quick-search-backdrop"),
            OnPointerDown = e =>
            {
                if (ReferenceEquals(e.Target, e.CurrentTarget)) store.CloseQuickSearch();
            },
            Children =
            [
                new Div
                {
                    Id = "quick-search-panel",
                    Class = (ClassValue)"cmdk-panel quick-search-panel",
                    Style = "width:780px;max-width:92vw;max-height:78vh;",
                    OnPointerDown = e => e.StopPropagation(),
                    OnClick = e => e.StopPropagation(),
                    Children = [head, statusBar, list, footer],
                },
            ],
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
