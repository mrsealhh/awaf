using System.Text;
using System.Text.Json;
using Awaf.App;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.Tests;

public sealed class McpApprovalTests
{
    static string J(string value) => JsonSerializer.Serialize(value);

    static string Request(string method, string idJson, string? paramsJson = null) =>
        paramsJson is null
            ? $"{{\"jsonrpc\":\"2.0\",\"id\":{idJson},\"method\":{J(method)}}}"
            : $"{{\"jsonrpc\":\"2.0\",\"id\":{idJson},\"method\":{J(method)},\"params\":{paramsJson}}}";

    static string ToolCall(string name, string argsJson, string idJson = "1") =>
        Request("tools/call", idJson, $"{{\"name\":{J(name)},\"arguments\":{argsJson}}}");

    static (bool IsError, string Text, JsonElement Data) Call(McpServerOptions? options, string name, string argsJson)
    {
        var reader = new StringReader(ToolCall(name, argsJson) + "\n");
        var output = new StringWriter();
        var error = new StringWriter();
        int exit = options is null
            ? LocalMcpServer.Run(reader, output, error)
            : LocalMcpServer.Run(reader, output, error, options);
        Assert.Equal(0, exit);
        string line = output.ToString().Trim();
        using JsonDocument message = JsonDocument.Parse(line);
        Assert.False(message.RootElement.TryGetProperty("error", out JsonElement rpcError), $"Unexpected RPC error: {rpcError}");
        JsonElement result = message.RootElement.GetProperty("result");
        bool isError = result.GetProperty("isError").GetBoolean();
        string text = result.GetProperty("content")[0].GetProperty("text").GetString()!;
        using JsonDocument doc = JsonDocument.Parse(text);
        return (isError, text, doc.RootElement.Clone());
    }

    static McpServerOptions Writable(string approvalPath, string? root = null, bool permanent = false, bool requireApproval = true) => new()
    {
        AllowWrite = true,
        AllowedRoots = root is null ? [] : [root],
        AllowPermanentDelete = permanent,
        RequireApproval = requireApproval,
        ApprovalPath = approvalPath,
    };

    static JsonElement ParseArray(string path)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path, new UTF8Encoding(false)));
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        return doc.RootElement.Clone();
    }

    static List<JsonElement> ReadLedger(string path)
    {
        var records = new List<JsonElement>();
        foreach (string line in File.ReadAllLines(path, new UTF8Encoding(false)))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using JsonDocument doc = JsonDocument.Parse(line);
            records.Add(doc.RootElement.Clone());
        }
        return records;
    }

    static AgentApprovalRequest SampleRequest(string tool = "awaf_delete", string operation = "delete", string path = @"C:\Temp\sample.txt") => new()
    {
        Tool = tool,
        Operation = operation,
        Client = "test-client",
        Paths = [path],
        Sources = operation == "delete" ? [] : [path],
        Destination = operation == "delete" ? null : @"C:\Temp\dest",
        Permanent = false,
        Confirm = true,
        Conflict = operation == "delete" ? null : "overwrite",
    };

    [Fact]
    public void Defaults_RequireApprovalFalse_And_DisabledSettingPreservesExistingBehavior()
    {
        var defaults = new McpServerOptions();
        Assert.False(defaults.RequireApproval);
        Assert.Equal(AppPaths.AgentApprovalsFile, defaults.ApprovalPath);
        Assert.EndsWith(Path.Combine("Awaf", "agent", "approvals.json"), AppPaths.AgentApprovalsFile);

        using var ws = new TempWorkspace("mcp-approval-disabled");
        string approvalPath = ws.PathOf("agent/approvals.json");
        string file = ws.Write("del.txt", "data");
        McpServerOptions options = Writable(approvalPath, ws.Root, permanent: true, requireApproval: false);

        var delete = Call(options, "awaf_delete", $"{{\"paths\":[{J(file)}],\"permanent\":true,\"confirm\":true}}");
        Assert.False(delete.IsError);
        Assert.True(delete.Data.GetProperty("succeeded").GetBoolean());
        Assert.False(delete.Data.TryGetProperty("approvalRequired", out _));
        Assert.False(File.Exists(file));
        Assert.False(File.Exists(approvalPath));

        string src = ws.Write("src.txt", "new");
        string dest = ws.Dir("dest");
        ws.Write("dest/src.txt", "old");
        var copy = Call(options, "awaf_copy", $"{{\"sources\":[{J(src)}],\"destination\":{J(dest)},\"conflict\":\"overwrite\",\"confirm\":true}}");
        Assert.False(copy.IsError);
        Assert.Equal("new", File.ReadAllText(Path.Combine(dest, "src.txt")));
        Assert.False(File.Exists(approvalPath));
    }

    [Fact]
    public void RequireApproval_DeleteQueuesWithoutExecuting_AndDryRunStillPreviews()
    {
        using var ws = new TempWorkspace("mcp-approval-delete");
        string approvalPath = ws.PathOf("agent/approvals.json");
        string file = ws.Write("del.txt", "data");
        McpServerOptions options = Writable(approvalPath, ws.Root);

        var dry = Call(options, "awaf_delete", $"{{\"paths\":[{J(file)}],\"dry_run\":true}}");
        Assert.False(dry.IsError);
        Assert.True(dry.Data.GetProperty("dry_run").GetBoolean());
        Assert.True(dry.Data.GetProperty("succeeded").GetBoolean());
        Assert.True(File.Exists(file));
        Assert.False(File.Exists(approvalPath));

        var pending = Call(options, "awaf_delete", $"{{\"paths\":[{J(file)}],\"confirm\":true}}");
        Assert.True(pending.IsError);
        JsonElement data = pending.Data;
        Assert.False(data.GetProperty("succeeded").GetBoolean());
        Assert.True(data.GetProperty("blocked").GetBoolean());
        Assert.True(data.GetProperty("approvalRequired").GetBoolean());
        Assert.False(data.GetProperty("executed").GetBoolean());
        Assert.False(data.GetProperty("dry_run").GetBoolean());
        Assert.Equal("delete", data.GetProperty("operation").GetString());
        Assert.False(string.IsNullOrWhiteSpace(data.GetProperty("approvalId").GetString()));
        Assert.Contains("审批", data.GetProperty("message").GetString());
        Assert.Equal(file, data.GetProperty("items")[0].GetProperty("path").GetString());
        Assert.Equal("recycle", data.GetProperty("items")[0].GetProperty("action").GetString());
        Assert.Contains("审批", data.GetProperty("errors")[0].GetString());
        Assert.True(File.Exists(file));

        Assert.True(File.Exists(approvalPath));
        JsonElement records = ParseArray(approvalPath);
        Assert.Equal(1, records.GetArrayLength());
        JsonElement record = records[0];
        Assert.Equal(data.GetProperty("approvalId").GetString(), record.GetProperty("Id").GetString());
        Assert.Equal("awaf_delete", record.GetProperty("Tool").GetString());
        Assert.Equal("delete", record.GetProperty("Operation").GetString());
        Assert.Contains(file, record.GetProperty("Paths").EnumerateArray().Select(p => p.GetString()));
        Assert.True(record.GetProperty("ExpiresUtc").GetDateTime() > record.GetProperty("CreatedUtc").GetDateTime());
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(approvalPath)!, "*.tmp"));
    }

    [Fact]
    public void PolicyProtectedAllowedRootsConfirmAndValidation_RejectBeforeCreatingApproval()
    {
        using var ws = new TempWorkspace("mcp-approval-policy");
        string approvalPath = ws.PathOf("agent/approvals.json");
        string allowed = ws.Dir("allowed");
        string inside = ws.Write("allowed/inside.txt", "x");
        string outside = ws.Write("outside.txt", "x");
        McpServerOptions scoped = Writable(approvalPath, allowed);

        var outsideResult = Call(scoped, "awaf_delete", $"{{\"paths\":[{J(outside)}],\"confirm\":true}}");
        Assert.True(outsideResult.IsError);
        Assert.True(outsideResult.Data.GetProperty("blocked").GetBoolean());
        Assert.False(outsideResult.Data.TryGetProperty("approvalRequired", out _));
        Assert.True(File.Exists(outside));
        Assert.False(File.Exists(approvalPath));

        var noConfirm = Call(scoped, "awaf_delete", $"{{\"paths\":[{J(inside)}]}}");
        Assert.True(noConfirm.IsError);
        Assert.True(noConfirm.Data.GetProperty("blocked").GetBoolean());
        Assert.True(File.Exists(inside));
        Assert.False(File.Exists(approvalPath));

        var permanentDenied = Call(scoped, "awaf_delete", $"{{\"paths\":[{J(inside)}],\"permanent\":true,\"confirm\":true}}");
        Assert.True(permanentDenied.IsError);
        Assert.True(permanentDenied.Data.GetProperty("blocked").GetBoolean());
        Assert.True(File.Exists(inside));
        Assert.False(File.Exists(approvalPath));

        string dest = ws.Dir("allowed/dest");
        ws.Write("allowed/dest/inside.txt", "old");
        var overwriteNoConfirm = Call(scoped, "awaf_copy", $"{{\"sources\":[{J(inside)}],\"destination\":{J(dest)},\"conflict\":\"overwrite\"}}");
        Assert.True(overwriteNoConfirm.IsError);
        Assert.True(overwriteNoConfirm.Data.GetProperty("blocked").GetBoolean());
        Assert.False(File.Exists(approvalPath));

        var missingSource = Call(scoped, "awaf_move", $"{{\"sources\":[{J(ws.PathOf("allowed/missing.txt"))}],\"destination\":{J(dest)},\"conflict\":\"overwrite\",\"confirm\":true}}");
        Assert.True(missingSource.IsError);
        Assert.False(File.Exists(approvalPath));

        McpServerOptions unrestricted = Writable(approvalPath, root: null);
        string protectedPath = Path.Combine(AppPaths.DataDirectory, "approval-should-not-exist-" + Guid.NewGuid().ToString("N"));
        var protectedResult = Call(unrestricted, "awaf_delete", $"{{\"paths\":[{J(protectedPath)}],\"confirm\":true}}");
        Assert.True(protectedResult.IsError);
        Assert.True(protectedResult.Data.GetProperty("blocked").GetBoolean());
        Assert.False(File.Exists(approvalPath));

        Assert.True(File.Exists(inside));
        Assert.Empty(new AgentApprovalService(approvalPath).ListPending());
    }

    [Fact]
    public void PendingQueue_IsBoundedAtomicUniqueAndPrunesExpired()
    {
        using var ws = new TempWorkspace("mcp-approval-queue");
        string approvalPath = ws.PathOf("agent/approvals.json");
        var service = new AgentApprovalService(approvalPath);
        DateTime now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < AgentApprovalService.MaxPending; i++)
        {
            AgentApprovalEnqueueResult added = service.Add(SampleRequest(path: $@"C:\Temp\file{i}.txt"), now);
            Assert.True(added.Queued, added.Error);
            Assert.NotNull(added.Approval);
            Assert.True(ids.Add(added.Approval!.Id));
        }
        Assert.Equal(AgentApprovalService.MaxPending, ParseArray(approvalPath).GetArrayLength());

        AgentApprovalEnqueueResult overflow = service.Add(SampleRequest(path: @"C:\Temp\overflow.txt"), now);
        Assert.False(overflow.Queued);
        Assert.Contains(AgentApprovalService.MaxPending.ToString(), overflow.Error);
        Assert.Equal(AgentApprovalService.MaxPending, ParseArray(approvalPath).GetArrayLength());
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(approvalPath)!, "*.tmp"));

        // Expired records are pruned on inspect/load and on the next add.
        string expiryPath = ws.PathOf("agent/expiry.json");
        var expiryService = new AgentApprovalService(expiryPath);
        AgentApprovalEnqueueResult expired = expiryService.Add(new AgentApprovalRequest
        {
            Tool = "awaf_delete",
            Operation = "delete",
            Client = "c",
            Paths = [@"C:\Temp\old.txt"],
            CreatedUtc = now.AddHours(-25),
            ExpiresUtc = now.AddHours(-1),
            Confirm = true,
        }, now);
        Assert.True(expired.Queued);
        AgentApprovalSnapshot snapshot = expiryService.Inspect(now);
        Assert.Empty(snapshot.Pending);
        Assert.Equal(1, snapshot.ExpiredCount);
        Assert.Equal(0, ParseArray(expiryPath).GetArrayLength());

        string prunePath = ws.PathOf("agent/prune.json");
        var pruneService = new AgentApprovalService(prunePath);
        Assert.True(pruneService.Add(new AgentApprovalRequest
        {
            Tool = "awaf_delete",
            Operation = "delete",
            Client = "c",
            Paths = [@"C:\Temp\old.txt"],
            CreatedUtc = now.AddHours(-25),
            ExpiresUtc = now.AddHours(-1),
            Confirm = true,
        }, now).Queued);
        Assert.True(pruneService.Add(SampleRequest(path: @"C:\Temp\fresh.txt"), now).Queued);
        JsonElement pruned = ParseArray(prunePath);
        Assert.Equal(1, pruned.GetArrayLength());
        Assert.Contains("fresh.txt", pruned[0].GetProperty("Paths")[0].GetString());

        // Concurrent adds remain valid JSON because writes use a lock and atomic temp-file replace.
        string concurrentPath = ws.PathOf("agent/concurrent.json");
        var concurrentService = new AgentApprovalService(concurrentPath);
        var results = new AgentApprovalEnqueueResult[12];
        Parallel.For(0, results.Length, i => results[i] = concurrentService.Add(SampleRequest(path: $@"C:\Temp\p{i}.txt"), now));
        Assert.All(results, r => Assert.True(r.Queued, r.Error));
        Assert.Equal(results.Length, ParseArray(concurrentPath).GetArrayLength());
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(concurrentPath)!, "*.tmp"));
    }

    [Fact]
    public void ApproveDelete_RevalidatesPolicy_RecycleAndPermanentSemantics()
    {
        using var ws = new TempWorkspace("mcp-approval-delete-exec");
        string approvalPath = ws.PathOf("agent/approvals.json");
        var service = new AgentApprovalService(approvalPath);
        string ledger = ws.PathOf("ledger.jsonl");

        // Recycle delete: queue -> denied when allowed roots change -> requeue -> approved.
        string file = ws.Write("recycle.txt", "data");
        McpServerOptions options = Writable(approvalPath, ws.Root);
        var pending = Call(options, "awaf_delete", $"{{\"paths\":[{J(file)}],\"confirm\":true}}");
        Assert.True(pending.Data.GetProperty("approvalRequired").GetBoolean());
        string id = pending.Data.GetProperty("approvalId").GetString()!;

        string other = ws.Dir("other");
        McpServerOptions wrongRoot = Writable(approvalPath, other);
        AgentApprovalDecision denied = service.Approve(id, wrongRoot);
        Assert.Equal(AgentApprovalOutcome.Denied, denied.Outcome);
        Assert.False(denied.Succeeded);
        Assert.False(denied.Executed);
        Assert.True(File.Exists(file));
        Assert.Empty(service.ListPending());

        // Disabled write also revalidates as denied.
        pending = Call(options, "awaf_delete", $"{{\"paths\":[{J(file)}],\"confirm\":true}}");
        id = pending.Data.GetProperty("approvalId").GetString()!;
        McpServerOptions writeDisabled = new()
        {
            AllowWrite = false,
            AllowedRoots = [ws.Root],
            RequireApproval = true,
            ApprovalPath = approvalPath,
        };
        AgentApprovalDecision writeDenied = service.Approve(id, writeDisabled);
        Assert.Equal(AgentApprovalOutcome.Denied, writeDenied.Outcome);
        Assert.True(File.Exists(file));

        pending = Call(options, "awaf_delete", $"{{\"paths\":[{J(file)}],\"confirm\":true}}");
        id = pending.Data.GetProperty("approvalId").GetString()!;
        McpServerOptions auditOptions = new()
        {
            AllowWrite = true,
            AllowedRoots = [ws.Root],
            RequireApproval = true,
            ApprovalPath = approvalPath,
            AuditEnabled = true,
            LedgerPath = ledger,
        };
        AgentApprovalDecision approved = service.Approve(id, auditOptions);
        Assert.Equal(AgentApprovalOutcome.Approved, approved.Outcome);
        Assert.True(approved.Succeeded);
        Assert.True(approved.Executed);
        Assert.False(File.Exists(file));
        Assert.Empty(service.ListPending());

        // Permanent delete: policy revalidation can deny an already-queued permanent delete.
        string permFile = ws.Write("permanent.txt", "data");
        McpServerOptions permanentOptions = Writable(approvalPath, ws.Root, permanent: true);
        var permPending = Call(permanentOptions, "awaf_delete", $"{{\"paths\":[{J(permFile)}],\"permanent\":true,\"confirm\":true}}");
        Assert.True(permPending.Data.GetProperty("approvalRequired").GetBoolean());
        string permId = permPending.Data.GetProperty("approvalId").GetString()!;
        McpServerOptions permanentNowDisabled = Writable(approvalPath, ws.Root, permanent: false);
        AgentApprovalDecision permanentDenied = service.Approve(permId, permanentNowDisabled);
        Assert.Equal(AgentApprovalOutcome.Denied, permanentDenied.Outcome);
        Assert.False(permanentDenied.Succeeded);
        Assert.True(File.Exists(permFile));

        permPending = Call(permanentOptions, "awaf_delete", $"{{\"paths\":[{J(permFile)}],\"permanent\":true,\"confirm\":true}}");
        permId = permPending.Data.GetProperty("approvalId").GetString()!;
        AgentApprovalDecision permanentApproved = service.Approve(permId, permanentOptions);
        Assert.True(permanentApproved.Succeeded, permanentApproved.Message);
        Assert.False(File.Exists(permFile));

        // Protected path inserted directly into the queue is still rejected at approval time.
        AgentApprovalRequest protectedRequest = SampleRequest(path: Path.Combine(AppPaths.DataDirectory, "approval-protected-" + Guid.NewGuid().ToString("N")));
        protectedRequest.Permanent = true;
        var added = service.Add(protectedRequest);
        Assert.True(added.Queued);
        AgentApprovalDecision protectedDenied = service.Approve(added.Approval!.Id, permanentOptions);
        Assert.Equal(AgentApprovalOutcome.Denied, protectedDenied.Outcome);
        Assert.False(protectedDenied.Succeeded);
    }

    [Fact]
    public void ApproveOverwriteCopyAndMove_ExecutesAndRespectsCurrentPolicy()
    {
        using var ws = new TempWorkspace("mcp-approval-transfer");
        string approvalPath = ws.PathOf("agent/approvals.json");
        var service = new AgentApprovalService(approvalPath);
        string src = ws.Write("src/a.txt", "NEW");
        string dest = ws.Dir("dest");
        string destFile = ws.Write("dest/a.txt", "OLD");
        McpServerOptions options = Writable(approvalPath, ws.Root);

        var copyPending = Call(options, "awaf_copy", $"{{\"sources\":[{J(src)}],\"destination\":{J(dest)},\"conflict\":\"overwrite\",\"confirm\":true}}");
        Assert.True(copyPending.IsError);
        Assert.True(copyPending.Data.GetProperty("approvalRequired").GetBoolean());
        Assert.False(copyPending.Data.GetProperty("executed").GetBoolean());
        Assert.Equal("copy", copyPending.Data.GetProperty("operation").GetString());
        Assert.Equal(1, copyPending.Data.GetProperty("items").GetArrayLength());
        Assert.Equal(src, copyPending.Data.GetProperty("items")[0].GetProperty("path").GetString());
        Assert.Equal(destFile, copyPending.Data.GetProperty("items")[0].GetProperty("destination").GetString());
        Assert.Equal("OLD", File.ReadAllText(destFile));

        string copyId = copyPending.Data.GetProperty("approvalId").GetString()!;
        AgentApprovalDecision copyApproved = service.Approve(copyId, options);
        Assert.True(copyApproved.Succeeded, copyApproved.Message);
        Assert.Equal("NEW", File.ReadAllText(destFile));

        // Move overwrite: deny when allowed roots no longer include the workspace, then allow.
        string moveSrc = ws.Write("src/b.txt", "MOVED");
        string moveDestFile = ws.Write("dest/b.txt", "OLD-B");
        var movePending = Call(options, "awaf_move", $"{{\"sources\":[{J(moveSrc)}],\"destination\":{J(dest)},\"conflict\":\"overwrite\",\"confirm\":true}}");
        Assert.True(movePending.IsError);
        Assert.True(movePending.Data.GetProperty("approvalRequired").GetBoolean());
        string moveId = movePending.Data.GetProperty("approvalId").GetString()!;
        string outside = ws.Dir("outside-root");
        AgentApprovalDecision moveDenied = service.Approve(moveId, Writable(approvalPath, outside));
        Assert.Equal(AgentApprovalOutcome.Denied, moveDenied.Outcome);
        Assert.True(File.Exists(moveSrc));
        Assert.Equal("OLD-B", File.ReadAllText(moveDestFile));

        movePending = Call(options, "awaf_move", $"{{\"sources\":[{J(moveSrc)}],\"destination\":{J(dest)},\"conflict\":\"overwrite\",\"confirm\":true}}");
        moveId = movePending.Data.GetProperty("approvalId").GetString()!;
        AgentApprovalDecision moveApproved = service.Approve(moveId, options);
        Assert.True(moveApproved.Succeeded, moveApproved.Message);
        Assert.False(File.Exists(moveSrc));
        Assert.Equal("MOVED", File.ReadAllText(moveDestFile));

        // Dry-run overwrite still previews without approval.
        string drySrc = ws.Write("src/c.txt", "C");
        var dry = Call(options, "awaf_copy", $"{{\"sources\":[{J(drySrc)}],\"destination\":{J(dest)},\"conflict\":\"overwrite\",\"confirm\":true,\"dry_run\":true}}");
        Assert.False(dry.IsError);
        Assert.True(dry.Data.GetProperty("dry_run").GetBoolean());
        Assert.False(dry.Data.TryGetProperty("approvalRequired", out _));
        Assert.False(File.Exists(Path.Combine(dest, "c.txt")));
        Assert.Empty(service.ListPending());

        // Non-high-risk conflict modes never queue.
        string skipSrc = ws.Write("src/a.txt", "SKIPPED");
        var skip = Call(options, "awaf_copy", $"{{\"sources\":[{J(skipSrc)}],\"destination\":{J(dest)},\"conflict\":\"skip\"}}");
        Assert.False(skip.IsError);
        Assert.Equal("NEW", File.ReadAllText(destFile));
        Assert.Empty(service.ListPending());
    }

    [Fact]
    public void RejectExpiredAndMCPCannotApprove()
    {
        using var ws = new TempWorkspace("mcp-approval-reject");
        string approvalPath = ws.PathOf("agent/approvals.json");
        var service = new AgentApprovalService(approvalPath);
        string file = ws.Write("del.txt", "data");
        McpServerOptions options = Writable(approvalPath, ws.Root);

        var pending = Call(options, "awaf_delete", $"{{\"paths\":[{J(file)}],\"confirm\":true}}");
        string id = pending.Data.GetProperty("approvalId").GetString()!;

        // MCP has no approve tool and cannot mutate the queue.
        foreach (string toolName in new[] { "awaf_approve", "awaf_approval_approve", "awaf_approval_approve_tool" })
        {
            var unknown = Call(options, toolName, $"{{\"approvalId\":{J(id)}}}");
            Assert.True(unknown.IsError);
            Assert.False(unknown.Data.TryGetProperty("succeeded", out _));
        }
        var stillPending = service.ListPending();
        Assert.Single(stillPending);
        Assert.Equal(id, stillPending[0].Id);
        Assert.True(File.Exists(file));

        AgentApprovalDecision rejected = service.Reject(id);
        Assert.Equal(AgentApprovalOutcome.Rejected, rejected.Outcome);
        Assert.False(rejected.Succeeded);
        Assert.False(rejected.Executed);
        Assert.True(File.Exists(file));
        Assert.Empty(service.ListPending());
        Assert.Equal(0, ParseArray(approvalPath).GetArrayLength());

        Assert.Equal(AgentApprovalOutcome.NotFound, service.Reject(id).Outcome);
        Assert.Equal(AgentApprovalOutcome.NotFound, service.Approve(id, options).Outcome);

        pending = Call(options, "awaf_delete", $"{{\"paths\":[{J(file)}],\"confirm\":true}}");
        id = pending.Data.GetProperty("approvalId").GetString()!;
        DateTime future = DateTime.UtcNow.AddHours(25);
        AgentApprovalDecision expired = service.Approve(id, options, future);
        Assert.Equal(AgentApprovalOutcome.Expired, expired.Outcome);
        Assert.False(expired.Succeeded);
        Assert.False(expired.Executed);
        Assert.True(File.Exists(file));
        Assert.Empty(service.ListPending(future));
    }

    [Fact]
    public void AuditLedger_LogsPendingAttemptAndLocalApprovedExecution()
    {
        using var ws = new TempWorkspace("mcp-approval-audit");
        string approvalPath = ws.PathOf("agent/approvals.json");
        string ledger = ws.PathOf("agent/ledger.jsonl");
        string file = ws.Write("audit-del.txt", "SECRET_FILE_CONTENT");
        var options = new McpServerOptions
        {
            AllowWrite = true,
            AllowedRoots = [ws.Root],
            RequireApproval = true,
            ApprovalPath = approvalPath,
            AuditEnabled = true,
            LedgerPath = ledger,
            ParentProcessNameResolver = _ => "parentproc",
        };

        var pending = Call(options, "awaf_delete", $"{{\"paths\":[{J(file)}],\"confirm\":true}}");
        Assert.True(pending.IsError);
        string id = pending.Data.GetProperty("approvalId").GetString()!;
        List<JsonElement> records = ReadLedger(ledger);
        Assert.Single(records);
        JsonElement first = records[0];
        Assert.Equal("awaf_delete", first.GetProperty("tool").GetString());
        Assert.Equal("write", first.GetProperty("category").GetString());
        Assert.Equal("delete", first.GetProperty("operation").GetString());
        Assert.False(first.GetProperty("success").GetBoolean());
        Assert.True(first.GetProperty("blocked").GetBoolean());
        Assert.False(first.GetProperty("dryRun").GetBoolean());
        Assert.Contains("审批", first.GetProperty("error").GetString());
        Assert.Contains(file, first.GetProperty("paths").EnumerateArray().Select(p => p.GetString()));
        Assert.DoesNotContain("SECRET_FILE_CONTENT", File.ReadAllText(ledger, new UTF8Encoding(false)));

        var service = new AgentApprovalService(approvalPath);
        AgentApprovalDecision approved = service.Approve(id, options);
        Assert.True(approved.Succeeded, approved.Message);
        Assert.False(File.Exists(file));

        records = ReadLedger(ledger);
        Assert.Equal(2, records.Count);
        JsonElement second = records[1];
        Assert.Equal("local-ui", second.GetProperty("client").GetString());
        Assert.Equal("awaf_delete", second.GetProperty("tool").GetString());
        Assert.Equal("write", second.GetProperty("category").GetString());
        Assert.Equal("delete", second.GetProperty("operation").GetString());
        Assert.True(second.GetProperty("success").GetBoolean());
        Assert.False(second.GetProperty("blocked").GetBoolean());
        Assert.Contains(file, second.GetProperty("paths").EnumerateArray().Select(p => p.GetString()));
    }

    [Fact]
    public void Settings_McpRequireApproval_NormalizesClonesAndRoundTrips()
    {
        var settings = new AwafSettings();
        Assert.False(settings.McpRequireApproval);

        settings.McpRequireApproval = true;
        settings.Normalize();
        Assert.True(settings.McpRequireApproval);
        AwafSettings clone = settings.Clone();
        Assert.True(clone.McpRequireApproval);
        clone.McpRequireApproval = false;
        Assert.True(settings.McpRequireApproval);

        using var ws = new TempWorkspace("mcp-approval-settings");
        string settingsPath = ws.PathOf("settings.json");
        Assert.True(SettingsStore.Save(settings, settingsPath));
        Assert.True(SettingsStore.LoadReadOnly(settingsPath).McpRequireApproval);
        Assert.True(SettingsStore.Load(settingsPath).McpRequireApproval);
    }

    static void ScrollTo(HeadlessApp app, string id)
    {
        var target = app.RequireById(id);
        var scroll = app.Descendants().FirstOrDefault(e => e.Classes.Contains("settings-scroll"));
        var controller = scroll?.ScrollController ?? scroll?.GetScrollContainer();
        if (scroll is null || controller is null) return;
        double desired = target.BoundingRect.Y + controller.OffsetY - scroll.BoundingRect.Y - 180;
        desired = Math.Clamp(desired, 0, Math.Max(0, controller.MaxOffset.Y));
        _ = controller.ScrollTo(controller.OffsetX, desired, AwAUI.UI.ScrollAnimation.Instant);
        app.Pump(3);
    }

    static void ClickSetting(HeadlessApp app, string id)
    {
        ScrollTo(app, id);
        app.Click(app.RequireById(id));
        app.Pump(3);
    }

    [Fact]
    public void Headless_SettingsApprovalPanel_TogglePendingApproveRejectRefreshAndStates()
    {
        using var ws = new TempWorkspace("mcp-approval-ui");
        string settingsPath = ws.PathOf("settings.json");
        string approvalPath = ws.PathOf("agent/approvals.json");
        string ledgerPath = ws.PathOf("agent/ledger.jsonl");
        string file1 = ws.Write("one.txt", "1");
        string file2 = ws.Write("two.txt", "2");

        using var store = new AwafStore(
            persist: true,
            settingsPath: settingsPath,
            restoreSession: false,
            autoLoad: false,
            agentApprovalPath: approvalPath,
            agentLedgerPath: ledgerPath);
        using var app = HeadlessApp.Start(store);
        store.OpenSettings("ai");
        app.Pump(4);

        Assert.NotNull(app.FindById("settings-mcp-require-approval"));
        Assert.NotNull(app.FindById("settings-mcp-approvals"));
        Assert.NotNull(app.FindById("mcp-approval-note"));
        Assert.NotNull(app.FindById("mcp-approval-refresh"));
        Assert.NotNull(app.FindById("mcp-approval-empty"));
        Assert.Equal("0/32", app.RequireById("mcp-approval-count").TextContent);
        Assert.False(store.McpRequireApproval);

        ClickSetting(app, "settings-mcp-require-approval");
        Assert.True(store.McpRequireApproval);
        Assert.True(SettingsStore.LoadReadOnly(settingsPath).McpRequireApproval);
        Assert.Equal("true", app.RequireById("settings-mcp-require-approval").GetAttribute("aria-checked"));
        store.SetMcpAllowWrite(true);
        app.Pump(2);

        var options = new McpServerOptions
        {
            AllowWrite = true,
            AllowedRoots = [ws.Root],
            RequireApproval = true,
            ApprovalPath = approvalPath,
            AuditEnabled = true,
            LedgerPath = ledgerPath,
            ParentProcessNameResolver = _ => null,
        };
        var p1 = Call(options, "awaf_delete", $"{{\"paths\":[{J(file1)}],\"confirm\":true}}");
        var p2 = Call(options, "awaf_delete", $"{{\"paths\":[{J(file2)}],\"confirm\":true}}");
        Assert.True(p1.Data.GetProperty("approvalRequired").GetBoolean());
        Assert.True(p2.Data.GetProperty("approvalRequired").GetBoolean());
        Assert.True(File.Exists(file1));
        Assert.True(File.Exists(file2));

        ClickSetting(app, "mcp-approval-refresh");
        app.Pump(2);
        Assert.Equal("2/32", app.RequireById("mcp-approval-count").TextContent);
        Assert.NotNull(app.FindById("mcp-approval-row-0"));
        Assert.NotNull(app.FindById("mcp-approval-row-1"));
        Assert.Null(app.FindById("mcp-approval-empty"));
        string row0Text = app.RequireById("mcp-approval-row-0").TextContent;
        Assert.Contains("delete", row0Text);
        Assert.Contains("awaf_delete", row0Text);
        Assert.Contains("unknown", row0Text);
        Assert.Contains(file1, row0Text);
        Assert.Matches(@"\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}", row0Text);
        Assert.NotNull(app.FindById("mcp-approval-approve-0"));
        Assert.NotNull(app.FindById("mcp-approval-reject-0"));
        Assert.NotNull(app.FindById("mcp-approval-approve-1"));
        Assert.NotNull(app.FindById("mcp-approval-reject-1"));
        Assert.False(string.IsNullOrWhiteSpace(app.RequireById("mcp-approval-approve-0").GetAttribute("aria-label")));
        Assert.False(string.IsNullOrWhiteSpace(app.RequireById("mcp-approval-reject-0").GetAttribute("aria-label")));

        // Approve row 0 (oldest: file1), reject remaining row (file2).
        ClickSetting(app, "mcp-approval-approve-0");
        app.Pump(4);
        Assert.False(File.Exists(file1));
        Assert.True(File.Exists(file2));
        Assert.Equal("1/32", app.RequireById("mcp-approval-count").TextContent);
        Assert.NotNull(app.FindById("mcp-approval-row-0"));
        Assert.Null(app.FindById("mcp-approval-row-1"));
        Assert.Contains(file2, app.RequireById("mcp-approval-row-0").TextContent);
        Assert.Contains("local-ui", File.ReadAllText(ledgerPath, new UTF8Encoding(false)));

        ClickSetting(app, "mcp-approval-reject-0");
        app.Pump(4);
        Assert.True(File.Exists(file2));
        Assert.Equal("0/32", app.RequireById("mcp-approval-count").TextContent);
        Assert.NotNull(app.FindById("mcp-approval-empty"));
        Assert.Null(app.FindById("mcp-approval-row-0"));
        Assert.Equal(0, ParseArray(approvalPath).GetArrayLength());

        // Refresh surfaces the expired-record state after pruning.
        var service = new AgentApprovalService(approvalPath);
        DateTime now = DateTime.UtcNow;
        Assert.True(service.Add(new AgentApprovalRequest
        {
            Tool = "awaf_delete",
            Operation = "delete",
            Client = "expired-client",
            Paths = [file2],
            Confirm = true,
            CreatedUtc = now.AddHours(-25),
            ExpiresUtc = now.AddHours(-1),
        }, now).Queued);
        ClickSetting(app, "mcp-approval-refresh");
        app.Pump(3);
        Assert.NotNull(app.FindById("mcp-approval-expired"));
        Assert.Contains("过期", app.RequireById("mcp-approval-expired").TextContent);
        Assert.NotNull(app.FindById("mcp-approval-empty"));
        Assert.Equal(0, ParseArray(approvalPath).GetArrayLength());

        // Corrupt queue file surfaces an inline error state instead of throwing.
        File.WriteAllText(approvalPath, "{not valid json", new UTF8Encoding(false));
        ClickSetting(app, "mcp-approval-refresh");
        app.Pump(3);
        Assert.NotNull(app.FindById("mcp-approval-error"));
        Assert.Contains("无法读取", app.RequireById("mcp-approval-error").TextContent);
        Assert.NotNull(app.FindById("mcp-approval-empty"));
        Assert.Equal(0, app.ErrorCount);
        Assert.Equal(0, app.WarningCount);
    }
}
