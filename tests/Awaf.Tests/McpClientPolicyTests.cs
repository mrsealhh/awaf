using System.Text;
using System.Text.Json;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class McpClientPolicyTests
{
    static string J(string value) => JsonSerializer.Serialize(value);

    static string Request(string method, string idJson, string? paramsJson = null) =>
        paramsJson is null
            ? $"{{\"jsonrpc\":\"2.0\",\"id\":{idJson},\"method\":{J(method)}}}"
            : $"{{\"jsonrpc\":\"2.0\",\"id\":{idJson},\"method\":{J(method)},\"params\":{paramsJson}}}";

    static string ToolCall(string name, string argsJson, string idJson = "1") =>
        Request("tools/call", idJson, $"{{\"name\":{J(name)},\"arguments\":{argsJson}}}");

    static string Initialize(string? clientName, string? clientVersion = "1.0") =>
        Request("initialize", "0", $"{{\"protocolVersion\":\"2025-06-18\",\"clientInfo\":{{\"name\":{J(clientName ?? "")},\"version\":{J(clientVersion ?? "")}}}}}");

    static List<JsonElement> RunLines(McpServerOptions options, params string[] lines)
    {
        var reader = new StringReader(string.Join("\n", lines) + "\n");
        var output = new StringWriter();
        var error = new StringWriter();
        int exit = LocalMcpServer.Run(reader, output, error, options);
        Assert.Equal(0, exit);
        var messages = new List<JsonElement>();
        foreach (string line in output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            using var doc = JsonDocument.Parse(line);
            messages.Add(doc.RootElement.Clone());
        }
        return messages;
    }

    static (bool IsError, JsonElement Data) DecodeToolResult(JsonElement message)
    {
        Assert.False(message.TryGetProperty("error", out JsonElement rpcError), $"Unexpected RPC error: {rpcError}");
        JsonElement result = message.GetProperty("result");
        bool isError = result.GetProperty("isError").GetBoolean();
        string text = result.GetProperty("content")[0].GetProperty("text").GetString()!;
        using var doc = JsonDocument.Parse(text);
        return (isError, doc.RootElement.Clone());
    }

    static (bool IsError, JsonElement Data) CallInSession(McpServerOptions options, string? clientName, string tool, string argsJson)
    {
        List<JsonElement> messages = RunLines(options, Initialize(clientName), ToolCall(tool, argsJson, "1"));
        Assert.Equal(2, messages.Count);
        return DecodeToolResult(messages[1]);
    }

    // ---- Settings model ------------------------------------------------------------------------------

    [Fact]
    public void ClientPolicyPatterns_MatchCaseInsensitivelyWithWildcards()
    {
        Assert.True(McpClientPolicy.MatchesPattern("Codex", "codex"));
        Assert.True(McpClientPolicy.MatchesPattern("  claude-code  ", "CLAUDE-CODE"));
        Assert.False(McpClientPolicy.MatchesPattern("codex", "codex-cli"));
        Assert.True(McpClientPolicy.MatchesPattern("*", "anything"));
        Assert.True(McpClientPolicy.MatchesPattern("codex*", "codex-cli"));
        Assert.True(McpClientPolicy.MatchesPattern("*code", "claude-code"));
        Assert.True(McpClientPolicy.MatchesPattern("c*d*x", "CoDeX"));
        Assert.True(McpClientPolicy.MatchesPattern("***", "x"));
        Assert.False(McpClientPolicy.MatchesPattern("codex?", "codex1"));
        Assert.False(McpClientPolicy.MatchesPattern("", "codex"));
        Assert.False(McpClientPolicy.MatchesPattern("*", ""));
        Assert.False(McpClientPolicy.MatchesPattern("codex", null));
        Assert.True(McpClientPolicy.IsExactPattern("codex"));
        Assert.False(McpClientPolicy.IsExactPattern("codex*"));
        Assert.Equal(5, McpClientPolicy.LiteralCount("codex*"));
        Assert.Equal(0, McpClientPolicy.LiteralCount("***"));
    }

    [Fact]
    public void ClientPolicies_SettingsNormalizeClonePersistAndRoundTrip()
    {
        var settings = new AwafSettings();
        Assert.Empty(settings.McpClientPolicies);

        var raw = new List<McpClientPolicy?>
        {
            null,
            new McpClientPolicy { ClientPattern = "   ", AllowWrite = true },
            new McpClientPolicy
            {
                ClientPattern = "  Codex  ",
                AllowWrite = true,
                AllowPermanentDelete = true,
                AllowedRoots = ["  \"C:\\Work\\Project\\\"  ", "c:\\work\\project", "   ", "D:\\Data\\"],
            },
            new McpClientPolicy { ClientPattern = "codex", AllowWrite = false },
            new McpClientPolicy { ClientPattern = new string('a', 200), AllowWrite = false },
            new McpClientPolicy { ClientPattern = "claude-code", AllowWrite = false, AllowedRoots = ["E:\\Notes"] },
        };
        settings.McpClientPolicies = raw!;
        settings.Normalize();

        Assert.Equal(3, settings.McpClientPolicies.Count);
        Assert.Equal("Codex", settings.McpClientPolicies[0].ClientPattern);
        Assert.True(settings.McpClientPolicies[0].AllowWrite);
        Assert.True(settings.McpClientPolicies[0].AllowPermanentDelete);
        Assert.Equal([@"C:\Work\Project", @"D:\Data"], settings.McpClientPolicies[0].AllowedRoots);
        Assert.Equal(AwafSettings.MaxMcpClientPatternLength, settings.McpClientPolicies[1].ClientPattern.Length);
        Assert.Equal("claude-code", settings.McpClientPolicies[2].ClientPattern);
        Assert.False(settings.McpClientPolicies[2].AllowWrite);
        Assert.Equal([@"E:\Notes"], settings.McpClientPolicies[2].AllowedRoots);

        // Exceeding the rule cap deterministically keeps the first 32 normalized entries.
        var many = new List<McpClientPolicy>();
        for (int i = 0; i < AwafSettings.MaxMcpClientPolicies + 10; i++)
            many.Add(new McpClientPolicy { ClientPattern = "ai-" + i, AllowWrite = i % 2 == 0 });
        var normalizedMany = AwafSettings.NormalizeMcpClientPolicies(many);
        Assert.Equal(AwafSettings.MaxMcpClientPolicies, normalizedMany.Count);
        Assert.Equal("ai-0", normalizedMany[0].ClientPattern);
        Assert.Equal("ai-" + (AwafSettings.MaxMcpClientPolicies - 1), normalizedMany[^1].ClientPattern);

        // Clone is deep; mutating the clone never leaks into the source.
        AwafSettings clone = settings.Clone();
        Assert.Equal(3, clone.McpClientPolicies.Count);
        clone.McpClientPolicies[0].ClientPattern = "changed";
        clone.McpClientPolicies[0].AllowedRoots.Add(@"Z:\Extra");
        clone.McpClientPolicies.RemoveAt(2);
        Assert.Equal("Codex", settings.McpClientPolicies[0].ClientPattern);
        Assert.Equal(2, settings.McpClientPolicies[0].AllowedRoots.Count);
        Assert.Equal(3, settings.McpClientPolicies.Count);

        using var ws = new TempWorkspace("mcp-client-settings");
        string path = ws.PathOf("settings.json");
        Assert.True(SettingsStore.Save(settings, path));
        AwafSettings loaded = SettingsStore.LoadReadOnly(path);
        Assert.Equal(3, loaded.McpClientPolicies.Count);
        Assert.Equal("Codex", loaded.McpClientPolicies[0].ClientPattern);
        Assert.True(loaded.McpClientPolicies[0].AllowWrite);
        Assert.True(loaded.McpClientPolicies[0].AllowPermanentDelete);
        Assert.Equal([@"C:\Work\Project", @"D:\Data"], loaded.McpClientPolicies[0].AllowedRoots);
        Assert.Equal([@"E:\Notes"], loaded.McpClientPolicies[2].AllowedRoots);
    }

    // ---- Policy resolution precedence ----------------------------------------------------------------

    [Fact]
    public void Policy_ForClient_ResolvesExactBeforeWildcardAndClientBeforeParent()
    {
        using var ws = new TempWorkspace("mcp-client-precedence");
        string globalRoot = ws.Dir("global-root");
        string wildRoot = ws.Dir("wild-root");
        string exactRoot = ws.Dir("exact-root");
        var options = new McpServerOptions
        {
            AllowWrite = false,
            AllowPermanentDelete = false,
            AllowedRoots = [globalRoot],
            ClientPolicies =
            [
                new McpClientPolicy { ClientPattern = "*", AllowWrite = true, AllowPermanentDelete = true, AllowedRoots = [wildRoot] },
                new McpClientPolicy { ClientPattern = "codex*", AllowWrite = true, AllowPermanentDelete = false, AllowedRoots = [] },
                new McpClientPolicy { ClientPattern = "Codex", AllowWrite = false, AllowPermanentDelete = false, AllowedRoots = [exactRoot] },
            ],
        };

        // Exact match wins over wildcard even when the wildcard rule is listed first.
        McpPolicy exact = McpPolicy.ForClient(options, "cOdEx", "parent");
        Assert.Equal("Codex", exact.MatchedClientPattern);
        Assert.False(exact.AllowWrite);
        Assert.False(exact.AllowPermanentDelete);
        Assert.Equal([exactRoot], exact.AllowedRoots);

        // More specific wildcard beats the catch-all and inherits global roots when rule roots are empty.
        McpPolicy specific = McpPolicy.ForClient(options, "codex-cli", "parent");
        Assert.Equal("codex*", specific.MatchedClientPattern);
        Assert.True(specific.AllowWrite);
        Assert.False(specific.AllowPermanentDelete);
        Assert.Equal([globalRoot], specific.AllowedRoots);

        // Catch-all applies when nothing more specific matches.
        McpPolicy catchAll = McpPolicy.ForClient(options, "other-ai", "parent");
        Assert.Equal("*", catchAll.MatchedClientPattern);
        Assert.True(catchAll.AllowWrite);
        Assert.True(catchAll.AllowPermanentDelete);
        Assert.Equal([wildRoot], catchAll.AllowedRoots);

        // No rules or blank identity: global settings apply unchanged.
        var globalOnly = new McpServerOptions
        {
            AllowWrite = true,
            AllowPermanentDelete = true,
            AllowedRoots = [globalRoot],
            ClientPolicies = [new McpClientPolicy { ClientPattern = "codex", AllowWrite = false }],
        };
        McpPolicy unmatched = McpPolicy.ForClient(globalOnly, "claude-code", "node");
        Assert.Null(unmatched.MatchedClientPattern);
        Assert.True(unmatched.AllowWrite);
        Assert.True(unmatched.AllowPermanentDelete);
        Assert.Equal([globalRoot], unmatched.AllowedRoots);
        McpPolicy noIdentity = McpPolicy.ForClient(globalOnly, null, "");
        Assert.Null(noIdentity.MatchedClientPattern);
        Assert.True(noIdentity.AllowWrite);

        // clientInfo.name wins over parent process; parent only used when client name has no matching rule.
        var parentOptions = new McpServerOptions
        {
            ClientPolicies =
            [
                new McpClientPolicy { ClientPattern = "claude-code", AllowWrite = false },
                new McpClientPolicy { ClientPattern = "codex-parent", AllowWrite = true, AllowedRoots = [exactRoot] },
            ],
        };
        McpPolicy clientWins = McpPolicy.ForClient(parentOptions, "claude-code", "codex-parent");
        Assert.Equal("claude-code", clientWins.MatchedClientPattern);
        Assert.False(clientWins.AllowWrite);
        McpPolicy parentFallback = McpPolicy.ForClient(parentOptions, "unknown-client", "codex-parent");
        Assert.Equal("codex-parent", parentFallback.MatchedClientPattern);
        Assert.True(parentFallback.AllowWrite);
        Assert.Equal([exactRoot], parentFallback.AllowedRoots);

        // Equal-specificity wildcard ties keep the first rule order.
        var tieOptions = new McpServerOptions
        {
            ClientPolicies =
            [
                new McpClientPolicy { ClientPattern = "codex*", AllowWrite = true },
                new McpClientPolicy { ClientPattern = "*codex", AllowWrite = false },
            ],
        };
        Assert.Equal("codex*", McpPolicy.ForClient(tieOptions, "codex", "parent").MatchedClientPattern);
    }

    // ---- Live server enforcement ---------------------------------------------------------------------

    [Fact]
    public void Server_PerClientRules_OverrideGlobalEnforceRootsProtectedDriveRootAndPermanentDelete()
    {
        using var ws = new TempWorkspace("mcp-client-enforce");
        string root = ws.Dir("work");
        string sibling = ws.Dir("sibling");
        var options = new McpServerOptions
        {
            AllowWrite = false, // global default stays read-only
            AllowPermanentDelete = false,
            AllowedRoots = [],
            ParentProcessNameResolver = _ => "node",
            ClientPolicies =
            [
                new McpClientPolicy { ClientPattern = "claude-code", AllowWrite = false },
                new McpClientPolicy { ClientPattern = "Codex*", AllowWrite = true, AllowPermanentDelete = false, AllowedRoots = [root] },
                new McpClientPolicy { ClientPattern = "admin-tool", AllowWrite = true, AllowPermanentDelete = true, AllowedRoots = [root] },
            ],
        };

        // claude-code stays read-only by rule even if the client name contains Codex-like casing elsewhere.
        string claudeTarget = Path.Combine(root, "claude.txt");
        var claude = CallInSession(options, "Claude-Code", "awaf_create_file", $"{{\"path\":{J(claudeTarget)},\"content\":\"x\"}}");
        Assert.True(claude.IsError);
        Assert.True(claude.Data.GetProperty("blocked").GetBoolean());
        Assert.False(File.Exists(claudeTarget));

        // Unmatched clients keep the global read-only default unchanged.
        string unmatchedTarget = Path.Combine(root, "unmatched.txt");
        var unmatched = CallInSession(options, "other-bot", "awaf_create_file", $"{{\"path\":{J(unmatchedTarget)},\"content\":\"x\"}}");
        Assert.True(unmatched.IsError);
        Assert.True(unmatched.Data.GetProperty("blocked").GetBoolean());
        Assert.False(File.Exists(unmatchedTarget));

        // Wildcard + rule roots can grant write even though global AllowWrite is false.
        string codexTarget = Path.Combine(root, "codex.txt");
        var codex = CallInSession(options, "Codex-Desktop", "awaf_create_file", $"{{\"path\":{J(codexTarget)},\"content\":\"ok\"}}");
        Assert.False(codex.IsError);
        Assert.True(File.Exists(codexTarget));

        // Rule allowed roots are enforced: sibling folder is outside the rule's root.
        var outside = CallInSession(options, "Codex-Desktop", "awaf_create_file", $"{{\"path\":{J(Path.Combine(sibling, "no.txt"))},\"content\":\"x\"}}");
        Assert.True(outside.IsError);
        Assert.True(outside.Data.GetProperty("blocked").GetBoolean());
        Assert.False(File.Exists(Path.Combine(sibling, "no.txt")));

        // Protected system locations and drive roots remain blocked regardless of a matched write rule.
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrEmpty(windows))
        {
            var protectedCall = CallInSession(options, "Codex-Desktop", "awaf_create_folder", $"{{\"path\":{J(Path.Combine(windows, "awaf-per-client-should-not-exist"))}}}");
            Assert.True(protectedCall.IsError);
            Assert.True(protectedCall.Data.GetProperty("blocked").GetBoolean());
        }
        string driveRoot = Path.GetPathRoot(ws.Root)!;
        var rootDelete = CallInSession(options, "Codex-Desktop", "awaf_delete", $"{{\"paths\":[{J(driveRoot)}],\"confirm\":true}}");
        Assert.True(rootDelete.IsError);
        Assert.False(Directory.Exists(Path.Combine(driveRoot, "awaf-per-client-should-not-exist")));

        // Permanent delete stays denied for Codex (rule permanent=false) but allowed for admin-tool.
        string permanentTarget = ws.Write("work/perm.txt", "data");
        var codexPermanent = CallInSession(options, "Codex-Desktop", "awaf_delete", $"{{\"paths\":[{J(permanentTarget)}],\"permanent\":true,\"dry_run\":true}}");
        Assert.True(codexPermanent.IsError);
        Assert.True(codexPermanent.Data.GetProperty("blocked").GetBoolean());
        var adminPermanent = CallInSession(options, "admin-tool", "awaf_delete", $"{{\"paths\":[{J(permanentTarget)}],\"permanent\":true,\"dry_run\":true}}");
        Assert.False(adminPermanent.IsError);
        Assert.Equal("permanent", adminPermanent.Data.GetProperty("items")[0].GetProperty("action").GetString());

        // A matched rule can also explicitly deny write when the global default allows it.
        var allowGlobal = new McpServerOptions
        {
            AllowWrite = true,
            AllowedRoots = [root],
            ParentProcessNameResolver = _ => "node",
            ClientPolicies = [new McpClientPolicy { ClientPattern = "readonly-bot", AllowWrite = false }],
        };
        string deniedTarget = Path.Combine(root, "readonly.txt");
        var denied = CallInSession(allowGlobal, "readonly-bot", "awaf_create_file", $"{{\"path\":{J(deniedTarget)},\"content\":\"x\"}}");
        Assert.True(denied.IsError);
        Assert.True(denied.Data.GetProperty("blocked").GetBoolean());
        Assert.False(File.Exists(deniedTarget));
        string otherTarget = Path.Combine(root, "global.txt");
        var allowedGlobal = CallInSession(allowGlobal, "other-bot", "awaf_create_file", $"{{\"path\":{J(otherTarget)},\"content\":\"x\"}}");
        Assert.False(allowedGlobal.IsError);
        Assert.True(File.Exists(otherTarget));

        // Parent process identity is used when clientInfo.name has no matching rule.
        var parentRuleOptions = new McpServerOptions
        {
            AllowWrite = false,
            ParentProcessNameResolver = _ => "CodexParent",
            ClientPolicies = [new McpClientPolicy { ClientPattern = "CodexParent", AllowWrite = true, AllowedRoots = [root] }],
        };
        var viaParent = RunLines(parentRuleOptions,
            Initialize(null),
            ToolCall("awaf_create_folder", $"{{\"path\":{J(Path.Combine(root, "parent-allowed"))}}}", "1"));
        Assert.Equal(2, viaParent.Count);
        Assert.False(DecodeToolResult(viaParent[1]).IsError);
        Assert.True(Directory.Exists(Path.Combine(root, "parent-allowed")));

        // Re-initializing with a different client name re-resolves the policy for later calls.
        string firstBlocked = Path.Combine(root, "first.txt");
        string secondAllowed = Path.Combine(root, "second.txt");
        var switched = RunLines(options,
            Initialize("claude-code"),
            ToolCall("awaf_create_file", $"{{\"path\":{J(firstBlocked)},\"content\":\"x\"}}", "1"),
            Initialize("Codex-Desktop"),
            ToolCall("awaf_create_file", $"{{\"path\":{J(secondAllowed)},\"content\":\"y\"}}", "2"));
        Assert.Equal(4, switched.Count);
        Assert.True(DecodeToolResult(switched[1]).IsError);
        Assert.False(File.Exists(firstBlocked));
        Assert.False(DecodeToolResult(switched[3]).IsError);
        Assert.True(File.Exists(secondAllowed));
    }

    [Fact]
    public void Server_RuleRootsOverrideGlobalAndEmptyRuleRootsInheritGlobal()
    {
        using var ws = new TempWorkspace("mcp-client-roots");
        string root = ws.Dir("work");
        string only = ws.Dir("only");
        string inherited = ws.Dir("inherited");
        var options = new McpServerOptions
        {
            AllowWrite = false,
            AllowedRoots = [inherited],
            ParentProcessNameResolver = _ => "node",
            ClientPolicies =
            [
                new McpClientPolicy { ClientPattern = "narrow", AllowWrite = true, AllowedRoots = [only] },
                new McpClientPolicy { ClientPattern = "inherit", AllowWrite = true, AllowedRoots = [] },
            ],
        };

        // Non-empty rule roots replace the global root list.
        var narrowOk = CallInSession(options, "narrow", "awaf_create_folder", $"{{\"path\":{J(Path.Combine(only, "ok"))}}}");
        Assert.False(narrowOk.IsError);
        var narrowGlobalDenied = CallInSession(options, "narrow", "awaf_create_folder", $"{{\"path\":{J(Path.Combine(inherited, "no"))}}}");
        Assert.True(narrowGlobalDenied.IsError);
        Assert.True(narrowGlobalDenied.Data.GetProperty("blocked").GetBoolean());
        Assert.False(Directory.Exists(Path.Combine(inherited, "no")));

        // Empty rule roots inherit the global allowed roots.
        var inheritOk = CallInSession(options, "inherit", "awaf_create_folder", $"{{\"path\":{J(Path.Combine(inherited, "ok"))}}}");
        Assert.False(inheritOk.IsError);
        var inheritOutside = CallInSession(options, "inherit", "awaf_create_folder", $"{{\"path\":{J(Path.Combine(root, "no"))}}}");
        Assert.True(inheritOutside.IsError);
        Assert.True(inheritOutside.Data.GetProperty("blocked").GetBoolean());
    }
}
