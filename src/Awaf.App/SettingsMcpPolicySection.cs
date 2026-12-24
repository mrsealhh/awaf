using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class SettingsOverlay
{
    static Node BuildMcpPolicyCard(AwafStore store)
    {
        bool allowWrite = store.McpAllowWrite;
        bool allowPermanentDelete = store.McpAllowPermanentDelete;
        bool auditEnabled = store.McpAuditEnabled;
        string error = store.McpRootError.Value;
        var roots = store.McpAllowedRoots;

        var card = new Div
        {
            Id = "mcp-policy-card",
            Class = (ClassValue)"agent-card mcp-policy-card",
        };

        var head = new Div { Class = (ClassValue)"agent-card-head mcp-policy-head" };
        head.Children.Add(new Div
        {
            Class = (ClassValue)"agent-card-icon mcp-policy-icon",
            Children = [Ui.Glyph(UiIcons.Shield, "15px")],
        });
        head.Children.Add(new Div
        {
            Class = (ClassValue)"agent-card-title-wrap",
            Children =
            [
                new Div
                {
                    Class = (ClassValue)"agent-card-title-line",
                    Children =
                    [
                        new Text("MCP 权限与审计") { Id = "mcp-policy-title", Class = (ClassValue)"agent-card-title" },
                        new Text("MCP") { Class = (ClassValue)"agent-badge mcp-policy-badge" },
                    ],
                },
                new Text("权限与审计改动对新启动的 MCP 会话生效，已运行的会话需重启客户端（Awaf.exe --mcp）后生效。")
                {
                    Id = "mcp-policy-note",
                    Class = (ClassValue)"agent-card-desc mcp-policy-note",
                },
            ],
        });
        card.Children.Add(head);

        card.Children.Add(McpToggleRow(
            "settings-mcp-allow-write",
            "允许 AI 写入文件",
            "默认只读。开启后允许 awaf_create_folder / awaf_create_file / awaf_write_text / awaf_copy / awaf_move / awaf_rename / awaf_delete；新启动的 MCP 会话生效，已运行会话需重启客户端。",
            allowWrite,
            disabled: false,
            () => store.SetMcpAllowWrite(!store.McpAllowWrite)));

        card.Children.Add(McpToggleRow(
            "settings-mcp-allow-permanent-delete",
            "允许永久删除",
            "默认删除时移到回收站。开启后 awaf_delete 可传 permanent=true 永久删除（仍需 confirm=true）；需先开启“允许 AI 写入文件”。",
            allowPermanentDelete,
            disabled: !allowWrite,
            () => store.SetMcpAllowPermanentDelete(!store.McpAllowPermanentDelete)));

        card.Children.Add(McpToggleRow(
            "settings-mcp-audit",
            "记录 AI 调用审计",
            "仅记录调用元数据（工具名、路径、结果等，不含文件内容）到 %LOCALAPPDATA%\\Awaf\\agent\\ledger.jsonl，便于追溯。",
            auditEnabled,
            disabled: false,
            () => store.SetMcpAuditEnabled(!store.McpAuditEnabled)));

        var rootsWrap = new Div { Class = (ClassValue)"mcp-roots" };
        rootsWrap.Children.Add(new Div
        {
            Class = (ClassValue)"mcp-roots-head",
            Children =
            [
                new Text("允许写入的根目录") { Class = (ClassValue)"mcp-roots-title" },
                new Text($"{roots.Count}/{AwafSettings.MaxMcpAllowedRoots}") { Class = (ClassValue)"mcp-roots-count" },
            ],
        });
        rootsWrap.Children.Add(new Text("允许写入的根目录（留空 = 允许任意非受保护本地路径；添加后仅允许这些目录内的写入）")
        {
            Id = "mcp-roots-desc",
            Class = (ClassValue)"set-desc mcp-roots-desc",
        });

        if (roots.Count == 0)
        {
            rootsWrap.Children.Add(new Text("尚未添加允许目录（当前允许写入任意非受保护本地路径）。")
            {
                Id = "mcp-roots-empty",
                Class = (ClassValue)"mcp-empty",
            });
        }
        else
        {
            var list = new Div { Class = (ClassValue)"mcp-roots-list" };
            for (int i = 0; i < roots.Count; i++)
            {
                int index = i;
                string root = roots[i];
                var row = new Div
                {
                    Id = "mcp-root-row-" + index,
                    Class = (ClassValue)"mcp-root-row",
                };
                row.Children.Add(new Div
                {
                    Class = (ClassValue)"mcp-root-icon",
                    Children = [Ui.Glyph(UiIcons.Folder, "13px")],
                });
                row.Children.Add(new Text(root)
                {
                    Id = "mcp-root-path-" + index,
                    Class = (ClassValue)"mcp-root-path",
                });
                row.Children.Add(Ui.IconButton(
                    "mcp-root-remove-" + index,
                    UiIcons.Close,
                    "移除允许目录",
                    _ => store.RemoveMcpAllowedRootAt(index),
                    "icon-btn mcp-root-remove",
                    size: "12px"));
                row.Attributes["title"] = root;
                list.Children.Add(row);
            }
            rootsWrap.Children.Add(list);
        }

        var addRow = new Div { Class = (ClassValue)"mcp-root-add-row" };
        addRow.Children.Add(new Input
        {
            Id = "mcp-root-input",
            Class = (ClassValue)"mcp-root-input",
            Value = store.McpRootInput,
            Placeholder = @"输入允许写入的文件夹完整路径，例如 D:\Work",
            OnInput = e => store.SetMcpRootDraft(e.Value),
            OnSubmit = _ => AddMcpRootFromInput(store),
        });
        addRow.Children.Add(Ui.Button(
            "mcp-root-add",
            "添加目录",
            _ => AddMcpRootFromInput(store),
            "btn sm mcp-root-add",
            tooltip: "添加允许 AI 写入的根目录（必须已存在的本地文件夹）"));
        if (roots.Count > 0)
        {
            addRow.Children.Add(Ui.Button(
                "mcp-roots-clear",
                "清空",
                _ => store.ClearMcpAllowedRoots(),
                "btn sm mcp-roots-clear",
                tooltip: "清空允许目录；清空后允许写入任意非受保护本地路径"));
        }
        rootsWrap.Children.Add(addRow);

        if (error.Length > 0)
        {
            rootsWrap.Children.Add(new Text(error)
            {
                Id = "mcp-root-error",
                Class = (ClassValue)"mcp-error",
            });
        }
        rootsWrap.Children.Add(new Text("受保护的系统或应用路径始终拒绝写入（如 Windows、Program Files、Awaf 数据目录等）；允许根目录仅缩小写入范围。")
        {
            Id = "mcp-protected-note",
            Class = (ClassValue)"set-desc mcp-hint",
        });
        card.Children.Add(rootsWrap);

        var commandRow = new Div { Class = (ClassValue)"mcp-command-row" };
        commandRow.Children.Add(new Text("MCP 启动命令") { Class = (ClassValue)"mcp-command-label" });
        commandRow.Children.Add(new Text("Awaf.exe --mcp")
        {
            Id = "mcp-command",
            Class = (ClassValue)"mcp-command-text",
        });
        commandRow.Children.Add(Ui.IconTextButton(
            "mcp-copy-command",
            UiIcons.Copy,
            "复制",
            ev => { _ = store.CopyTextAsync("Awaf.exe --mcp", "已复制 MCP 启动命令：Awaf.exe --mcp"); },
            "btn sm mcp-copy-btn",
            tooltip: "复制 MCP 启动命令：Awaf.exe --mcp",
            iconSize: "12px"));
        card.Children.Add(commandRow);

        var ledgerRow = new Div { Class = (ClassValue)"mcp-ledger-row" };
        ledgerRow.Children.Add(new Text("审计账本") { Class = (ClassValue)"mcp-command-label" });
        ledgerRow.Children.Add(new Text(AppPaths.AgentLedgerFile)
        {
            Id = "mcp-ledger-path",
            Class = (ClassValue)"mcp-command-text",
        });
        card.Children.Add(ledgerRow);

        return card;
    }

    static Node McpToggleRow(string id, string title, string desc, bool on, bool disabled, Action toggle)
    {
        var button = new AwAUI.UI.Button
        {
            Id = id,
            Class = (ClassValue)("switch mcp-switch" + (on ? " is-on" : "") + (disabled ? " disabled" : "")),
            OnClick = disabled ? null : _ => toggle(),
            Disabled = disabled,
            Children = [new Div { Class = (ClassValue)"switch-knob" }],
        };
        button.Attributes["role"] = "switch";
        button.Attributes["aria-checked"] = on ? "true" : "false";
        if (disabled) button.Attributes["aria-disabled"] = "true";
        button.Attributes["aria-label"] = title;
        button.Attributes["title"] = disabled ? "需先开启“允许 AI 写入文件”" : title;
        return new Div
        {
            Id = id + "-row",
            Class = (ClassValue)"mcp-toggle-row",
            Children =
            [
                new Div
                {
                    Class = (ClassValue)"mcp-toggle-text",
                    Children =
                    [
                        new Text(title) { Class = (ClassValue)("mcp-toggle-title" + (disabled ? " is-disabled" : "")) },
                        new Text(desc) { Class = (ClassValue)"set-desc mcp-toggle-desc" },
                    ],
                },
                button,
            ],
        };
    }

    static void AddMcpRootFromInput(AwafStore store)
    {
        store.TryAddMcpAllowedRoot(store.McpRootInput, out _);
    }
}
