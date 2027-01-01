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
                        new Text(Awaf.Core.Loc.T("MCP 权限与审计")) { Id = "mcp-policy-title", Class = (ClassValue)"agent-card-title" },
                        new Text("MCP") { Class = (ClassValue)"agent-badge mcp-policy-badge" },
                    ],
                },
                new Text(Awaf.Core.Loc.T("权限与审计改动对新启动的 MCP 会话生效，已运行的会话需重启客户端（Awaf.exe --mcp）后生效。"))
                {
                    Id = "mcp-policy-note",
                    Class = (ClassValue)"agent-card-desc mcp-policy-note",
                },
            ],
        });
        card.Children.Add(head);

        card.Children.Add(McpToggleRow(
            "settings-mcp-allow-write",
            Awaf.Core.Loc.T("允许 AI 写入文件"),
            Awaf.Core.Loc.T("默认只读。开启后允许 awaf_create_folder / awaf_create_file / awaf_write_text / awaf_copy / awaf_move / awaf_rename / awaf_delete；新启动的 MCP 会话生效，已运行会话需重启客户端。"),
            allowWrite,
            disabled: false,
            () => store.SetMcpAllowWrite(!store.McpAllowWrite)));

        card.Children.Add(McpToggleRow(
            "settings-mcp-allow-permanent-delete",
            Awaf.Core.Loc.T("允许永久删除"),
            Awaf.Core.Loc.T("默认删除时移到回收站。开启后 awaf_delete 可传 permanent=true 永久删除（仍需 confirm=true）；需先开启“允许 AI 写入文件”。"),
            allowPermanentDelete,
            disabled: !allowWrite,
            () => store.SetMcpAllowPermanentDelete(!store.McpAllowPermanentDelete)));

        card.Children.Add(McpToggleRow(
            "settings-mcp-require-approval",
            Awaf.Core.Loc.T("高风险操作需人工审批"),
            Awaf.Core.Loc.T("开启后，awaf_delete 与非 dry_run 的 conflict=overwrite 的 awaf_copy/awaf_move 不会立即执行，而是进入本机待审批队列，需在本机设置中批准后才会按当前权限重新校验并执行。dry_run 预览不受影响；新启动的 MCP 会话生效。"),
            store.McpRequireApproval,
            disabled: false,
            () => store.SetMcpRequireApproval(!store.McpRequireApproval)));

        card.Children.Add(McpToggleRow(
            "settings-mcp-audit",
            Awaf.Core.Loc.T("记录 AI 调用审计"),
            Awaf.Core.Loc.T("仅记录调用元数据（工具名、路径、结果等，不含文件内容）到 %LOCALAPPDATA%\\Awaf\\agent\\ledger.jsonl，便于追溯。"),
            auditEnabled,
            disabled: false,
            () => store.SetMcpAuditEnabled(!store.McpAuditEnabled)));

        var rootsWrap = new Div { Class = (ClassValue)"mcp-roots" };
        rootsWrap.Children.Add(new Div
        {
            Class = (ClassValue)"mcp-roots-head",
            Children =
            [
                new Text(Awaf.Core.Loc.T("允许写入的根目录")) { Class = (ClassValue)"mcp-roots-title" },
                new Text($"{roots.Count}/{AwafSettings.MaxMcpAllowedRoots}") { Class = (ClassValue)"mcp-roots-count" },
            ],
        });
        rootsWrap.Children.Add(new Text(Awaf.Core.Loc.T("允许写入的根目录（留空 = 允许任意非受保护本地路径；添加后仅允许这些目录内的写入）"))
        {
            Id = "mcp-roots-desc",
            Class = (ClassValue)"set-desc mcp-roots-desc",
        });

        if (roots.Count == 0)
        {
            rootsWrap.Children.Add(new Text(Awaf.Core.Loc.T("尚未添加允许目录（当前允许写入任意非受保护本地路径）。"))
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
                    Awaf.Core.Loc.T("移除允许目录"),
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
            Placeholder = Awaf.Core.Loc.T(@"输入允许写入的文件夹完整路径，例如 D:\Work"),
            OnInput = e => store.SetMcpRootDraft(e.Value),
            OnSubmit = _ => AddMcpRootFromInput(store),
        });
        addRow.Children.Add(Ui.Button(
            "mcp-root-add",
            Awaf.Core.Loc.T("添加目录"),
            _ => AddMcpRootFromInput(store),
            "btn sm mcp-root-add",
            tooltip: Awaf.Core.Loc.T("添加允许 AI 写入的根目录（必须已存在的本地文件夹）")));
        if (roots.Count > 0)
        {
            addRow.Children.Add(Ui.Button(
                "mcp-roots-clear",
                Awaf.Core.Loc.T("清空"),
                _ => store.ClearMcpAllowedRoots(),
                "btn sm mcp-roots-clear",
                tooltip: Awaf.Core.Loc.T("清空允许目录；清空后允许写入任意非受保护本地路径")));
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
        rootsWrap.Children.Add(new Text(Awaf.Core.Loc.T("受保护的系统或应用路径始终拒绝写入（如 Windows、Program Files、Awaf 数据目录等）；允许根目录仅缩小写入范围。"))
        {
            Id = "mcp-protected-note",
            Class = (ClassValue)"set-desc mcp-hint",
        });
        card.Children.Add(rootsWrap);

        _ = store.McpClientDraftVersion.Value;
        _ = store.McpClientError.Value;
        card.Children.Add(BuildMcpClientPoliciesPanel(store));
        card.Children.Add(BuildMcpApprovalsPanel(store));

        var commandRow = new Div { Class = (ClassValue)"mcp-command-row" };
        commandRow.Children.Add(new Text(Awaf.Core.Loc.T("MCP 启动命令")) { Class = (ClassValue)"mcp-command-label" });
        commandRow.Children.Add(new Text("Awaf.exe --mcp")
        {
            Id = "mcp-command",
            Class = (ClassValue)"mcp-command-text",
        });
        commandRow.Children.Add(Ui.IconTextButton(
            "mcp-copy-command",
            UiIcons.Copy,
            Awaf.Core.Loc.T("复制"),
            ev => { _ = store.CopyTextAsync("Awaf.exe --mcp", Awaf.Core.Loc.T("已复制 MCP 启动命令：Awaf.exe --mcp")); },
            "btn sm mcp-copy-btn",
            tooltip: Awaf.Core.Loc.T("复制 MCP 启动命令：Awaf.exe --mcp"),
            iconSize: "12px"));
        card.Children.Add(commandRow);

        var ledgerRow = new Div { Class = (ClassValue)"mcp-ledger-row" };
        ledgerRow.Children.Add(new Text(Awaf.Core.Loc.T("审计账本")) { Class = (ClassValue)"mcp-command-label" });
        ledgerRow.Children.Add(new Text(AppPaths.AgentLedgerFile)
        {
            Id = "mcp-ledger-path",
            Class = (ClassValue)"mcp-command-text",
        });
        card.Children.Add(ledgerRow);

        return card;
    }

    static Node BuildMcpClientPoliciesPanel(AwafStore store)
    {
        var rules = store.McpClientPolicies;
        bool draftWrite = store.McpClientAllowWriteDraft;
        bool draftPermanent = store.McpClientAllowPermanentDeleteDraft;
        string error = store.McpClientError.Value;

        var wrap = new Div
        {
            Id = "settings-mcp-clients",
            Class = (ClassValue)"mcp-clients",
        };
        var head = new Div
        {
            Class = (ClassValue)"mcp-clients-head",
            Children =
            [
                new Text(Awaf.Core.Loc.T("按 AI 客户端覆盖权限")) { Class = (ClassValue)"mcp-clients-title" },
                new Text($"{rules.Count}/{AwafSettings.MaxMcpClientPolicies}") { Class = (ClassValue)"mcp-clients-count" },
            ],
        };
        wrap.Children.Add(head);
        wrap.Children.Add(new Text(Awaf.Core.Loc.T("为不同 AI 客户端设置独立权限。按 MCP 会话的 clientInfo.name 优先匹配，其次匹配父进程名；同一身份下精确匹配优先于通配符（*），更具体的通配符优先。未命中规则的客户端沿用上方全局设置。"))
        {
            Id = "settings-mcp-clients-desc",
            Class = (ClassValue)"set-desc mcp-roots-desc",
        });

        if (rules.Count == 0)
        {
            wrap.Children.Add(new Text(Awaf.Core.Loc.T("尚未添加客户端规则（所有客户端沿用上方全局设置）。"))
            {
                Id = "settings-mcp-clients-empty",
                Class = (ClassValue)"mcp-empty",
            });
        }
        else
        {
            var list = new Div { Class = (ClassValue)"mcp-clients-list" };
            for (int i = 0; i < rules.Count; i++)
            {
                int index = i;
                McpClientPolicy rule = rules[i];
                var row = new Div
                {
                    Id = "settings-mcp-client-row-" + index,
                    Class = (ClassValue)"mcp-client-row",
                };
                row.Children.Add(new Div
                {
                    Class = (ClassValue)"mcp-root-icon",
                    Children = [Ui.Glyph(UiIcons.Shield, "13px")],
                });
                string permission = rule.AllowWrite
                    ? rule.AllowPermanentDelete ? Awaf.Core.Loc.T("允许写入 · 允许永久删除") : Awaf.Core.Loc.T("允许写入")
                    : Awaf.Core.Loc.T("只读");
                string rootsText = rule.AllowedRoots is { Count: > 0 }
                    ? Awaf.Core.Loc.T("允许目录：") + string.Join("; ", rule.AllowedRoots)
                    : Awaf.Core.Loc.T("允许目录：沿用全局");
                string summary = $"{rule.ClientPattern} · {permission} · {rootsText}";
                row.Children.Add(new Text(summary)
                {
                    Id = "settings-mcp-client-label-" + index,
                    Class = (ClassValue)"mcp-client-label",
                });
                row.Children.Add(Ui.IconButton(
                    "settings-mcp-client-remove-" + index,
                    UiIcons.Close,
                    Awaf.Core.Loc.T("移除客户端权限规则"),
                    _ => store.RemoveMcpClientPolicyAt(index),
                    "icon-btn mcp-root-remove",
                    size: "12px"));
                row.Attributes["title"] = summary;
                list.Children.Add(row);
            }
            wrap.Children.Add(list);
        }

        var fields = new Div { Class = (ClassValue)"mcp-client-fields" };
        var patternInput = new Input
        {
            Id = "settings-mcp-client-input",
            Class = (ClassValue)"mcp-root-input mcp-client-input",
            Value = store.McpClientInput,
            Placeholder = Awaf.Core.Loc.T("AI 客户端名称或通配符，例如 Codex、claude-code 或 *"),
            OnInput = e => store.SetMcpClientDraft(e.Value),
            OnSubmit = _ => AddMcpClientPolicyFromInput(store),
        };
        patternInput.Attributes["aria-label"] = Awaf.Core.Loc.T("AI 客户端名称或通配符模式");
        fields.Children.Add(patternInput);

        fields.Children.Add(McpToggleRow(
            "settings-mcp-client-allow-write",
            Awaf.Core.Loc.T("该客户端允许写入文件"),
            Awaf.Core.Loc.T("命中此规则的会话允许创建/写入/复制/移动/重命名/删除；未命中时沿用全局设置。"),
            draftWrite,
            disabled: false,
            () => store.SetMcpClientAllowWriteDraft(!store.McpClientAllowWriteDraft),
            Awaf.Core.Loc.T("不启用时命中此规则的客户端保持只读。")));

        fields.Children.Add(McpToggleRow(
            "settings-mcp-client-allow-permanent-delete",
            Awaf.Core.Loc.T("该客户端允许永久删除"),
            Awaf.Core.Loc.T("命中此规则的会话可传 permanent=true 永久删除（仍需 confirm=true）；需先开启“该客户端允许写入文件”。"),
            draftPermanent,
            disabled: !draftWrite,
            () => store.SetMcpClientAllowPermanentDeleteDraft(!store.McpClientAllowPermanentDeleteDraft),
            Awaf.Core.Loc.T("需先开启“该客户端允许写入文件”")));

        var rootsInput = new Input
        {
            Id = "settings-mcp-client-roots-input",
            Class = (ClassValue)"mcp-root-input mcp-client-roots-input",
            Value = store.McpClientRootsInput,
            Placeholder = Awaf.Core.Loc.T(@"可选允许目录，多个用 ; 分隔，例如 D:\Work; E:\Data（留空沿用全局允许目录）"),
            OnInput = e => store.SetMcpClientRootsDraft(e.Value),
            OnSubmit = _ => AddMcpClientPolicyFromInput(store),
        };
        rootsInput.Attributes["aria-label"] = Awaf.Core.Loc.T("可选的客户端允许写入根目录");
        fields.Children.Add(rootsInput);
        wrap.Children.Add(fields);

        var addRow = new Div { Class = (ClassValue)"mcp-root-add-row" };
        addRow.Children.Add(Ui.Button(
            "settings-mcp-client-add",
            Awaf.Core.Loc.T("添加规则"),
            _ => AddMcpClientPolicyFromInput(store),
            "btn sm mcp-root-add",
            tooltip: Awaf.Core.Loc.T("添加按 AI 客户端生效的 MCP 权限规则")));
        if (rules.Count > 0)
        {
            addRow.Children.Add(Ui.Button(
                "settings-mcp-client-clear",
                Awaf.Core.Loc.T("清空规则"),
                _ => store.ClearMcpClientPolicies(),
                "btn sm mcp-roots-clear",
                tooltip: Awaf.Core.Loc.T("清空所有按客户端权限规则；所有客户端恢复沿用全局设置")));
        }
        wrap.Children.Add(addRow);

        if (error.Length > 0)
        {
            wrap.Children.Add(new Text(error)
            {
                Id = "settings-mcp-client-error",
                Class = (ClassValue)"mcp-error",
            });
        }
        wrap.Children.Add(new Text(Awaf.Core.Loc.T("受保护路径、驱动器根目录、8 MiB 内容上限与 confirm 要求始终生效，客户端规则只能覆盖写入/永久删除/允许目录，不能突破这些限制。"))
        {
            Id = "settings-mcp-client-hint",
            Class = (ClassValue)"set-desc mcp-hint",
        });
        return wrap;
    }

    static Node BuildMcpApprovalsPanel(AwafStore store)
    {
        var pending = store.PendingAgentApprovals;
        string error = store.AgentApprovalError.Value;
        int expired = store.AgentApprovalExpiredCount.Value;

        var wrap = new Div
        {
            Id = "settings-mcp-approvals",
            Class = (ClassValue)"mcp-approvals",
        };
        var head = new Div
        {
            Class = (ClassValue)"mcp-roots-head mcp-approvals-head",
            Children =
            [
                new Text(Awaf.Core.Loc.T("待审批的高风险操作")) { Class = (ClassValue)"mcp-roots-title" },
                new Text($"{pending.Count}/{AgentApprovalService.MaxPending}")
                {
                    Id = "mcp-approval-count",
                    Class = (ClassValue)"mcp-roots-count",
                },
            ],
        };
        var refresh = Ui.Button(
            "mcp-approval-refresh",
            Awaf.Core.Loc.T("刷新"),
            _ => store.RefreshAgentApprovals(),
            "btn sm mcp-approval-refresh",
            tooltip: Awaf.Core.Loc.T("重新读取待审批操作"));
        refresh.Attributes["aria-label"] = Awaf.Core.Loc.T("刷新待审批操作");
        head.Children.Add(refresh);
        wrap.Children.Add(head);
        wrap.Children.Add(new Text(Awaf.Core.Loc.T("仅本机用户可在此批准或拒绝；MCP 工具无法自行批准。批准时会按当前 MCP 权限重新校验后执行；超过 24 小时自动过期清理。"))
        {
            Id = "mcp-approval-note",
            Class = (ClassValue)"set-desc mcp-hint mcp-approval-note",
        });

        if (error.Length > 0)
        {
            wrap.Children.Add(new Text(error)
            {
                Id = "mcp-approval-error",
                Class = (ClassValue)"mcp-error",
            });
        }
        if (expired > 0)
        {
            wrap.Children.Add(new Text(Awaf.Core.Loc.T($"已忽略并清理 {expired} 条过期审批（超过 24 小时）。"))
            {
                Id = "mcp-approval-expired",
                Class = (ClassValue)"set-desc mcp-approval-expired",
            });
        }

        if (pending.Count == 0)
        {
            wrap.Children.Add(new Text(error.Length > 0 ? Awaf.Core.Loc.T("无法读取待审批操作。") : Awaf.Core.Loc.T("当前没有待审批的高风险操作。"))
            {
                Id = "mcp-approval-empty",
                Class = (ClassValue)"mcp-empty",
            });
            return wrap;
        }

        var list = new Div { Class = (ClassValue)"mcp-approvals-list" };
        for (int i = 0; i < pending.Count; i++)
        {
            int index = i;
            AgentApprovalRequest request = pending[i];
            string operationLabel = request.Operation switch
            {
                "delete" => request.Permanent ? Awaf.Core.Loc.T("永久删除") : Awaf.Core.Loc.T("删除"),
                "copy" => Awaf.Core.Loc.T("覆盖复制"),
                "move" => Awaf.Core.Loc.T("覆盖移动"),
                _ => string.IsNullOrWhiteSpace(request.Operation) ? Awaf.Core.Loc.T("未知操作") : request.Operation,
            };
            string title = $"{operationLabel} · {request.Tool}";
            string client = string.IsNullOrWhiteSpace(request.Client) ? "unknown" : request.Client;
            string pathText = request.Paths.Count == 0
                ? Awaf.Core.Loc.T("(无路径)")
                : string.Join("; ", request.Paths.Take(4)) + (request.Paths.Count > 4 ? $" … (+{request.Paths.Count - 4})" : "");
            string created = request.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            string expires = request.ExpiresUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);

            var row = new Div
            {
                Id = "mcp-approval-row-" + index,
                Class = (ClassValue)"mcp-approval-row",
            };
            row.Children.Add(new Text(title)
            {
                Id = "mcp-approval-title-" + index,
                Class = (ClassValue)"mcp-approval-title",
            });
            row.Children.Add(new Text(Awaf.Core.Loc.T($"操作：{request.Operation} · 工具：{request.Tool} · 客户端：{client} · 时间：{created} · 有效期至：{expires}"))
            {
                Id = "mcp-approval-meta-" + index,
                Class = (ClassValue)"set-desc mcp-approval-meta",
            });
            row.Children.Add(new Text(Awaf.Core.Loc.T("目标：") + pathText)
            {
                Id = "mcp-approval-paths-" + index,
                Class = (ClassValue)"set-desc mcp-approval-paths",
            });

            var actions = new Div { Class = (ClassValue)"mcp-approval-actions" };
            var approve = Ui.Button(
                "mcp-approval-approve-" + index,
                Awaf.Core.Loc.T("批准并执行"),
                _ => store.ApproveAgentApprovalAt(index),
                "btn sm primary mcp-approval-approve",
                tooltip: Awaf.Core.Loc.T($"批准并执行 {operationLabel}（{request.Tool}）"));
            approve.Attributes["aria-label"] = Awaf.Core.Loc.T($"批准并执行 {title}");
            var reject = Ui.Button(
                "mcp-approval-reject-" + index,
                Awaf.Core.Loc.T("拒绝"),
                _ => store.RejectAgentApprovalAt(index),
                "btn sm mcp-approval-reject",
                tooltip: Awaf.Core.Loc.T($"拒绝 {operationLabel}（{request.Tool}）"));
            reject.Attributes["aria-label"] = Awaf.Core.Loc.T($"拒绝 {title}");
            actions.Children.Add(approve);
            actions.Children.Add(reject);
            row.Children.Add(actions);
            row.Attributes["title"] = $"{title} · {client} · {pathText}";
            list.Children.Add(row);
        }
        wrap.Children.Add(list);
        return wrap;
    }

    static void AddMcpClientPolicyFromInput(AwafStore store)
    {
        store.TryAddMcpClientPolicy(
            store.McpClientInput,
            store.McpClientAllowWriteDraft,
            store.McpClientAllowPermanentDeleteDraft,
            store.McpClientRootsInput,
            out _);
    }

    static Node McpToggleRow(string id, string title, string desc, bool on, bool disabled, Action toggle, string? disabledTip = null)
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
        button.Attributes["title"] = disabled ? disabledTip ?? Awaf.Core.Loc.T("需先开启“允许 AI 写入文件”") : title;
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
