using System.Text;
using System.Text.Json;
using Awaf.Core;

namespace Awaf.Tests;

public class McpWriteToolsTests
{
    static string J(string value) => JsonSerializer.Serialize(value);

    static string Request(string method, string idJson, string? paramsJson = null) =>
        paramsJson is null
            ? $"{{\"jsonrpc\":\"2.0\",\"id\":{idJson},\"method\":{J(method)}}}"
            : $"{{\"jsonrpc\":\"2.0\",\"id\":{idJson},\"method\":{J(method)},\"params\":{paramsJson}}}";

    static string ToolCall(string name, string argsJson, string idJson = "1") =>
        Request("tools/call", idJson, $"{{\"name\":{J(name)},\"arguments\":{argsJson}}}");

    static string Initialize(string? clientName = null, string? clientVersion = null)
    {
        string client = clientName is null && clientVersion is null
            ? ""
            : $",\"clientInfo\":{{\"name\":{J(clientName ?? "")},\"version\":{J(clientVersion ?? "")}}}";
        return Request("initialize", "0", $"{{\"protocolVersion\":\"2025-06-18\"{client}}}");
    }

    static List<JsonElement> RunLines(McpServerOptions? options, params string[] lines)
    {
        var reader = new StringReader(string.Join("\n", lines) + "\n");
        var output = new StringWriter();
        var error = new StringWriter();
        int exit = options is null
            ? LocalMcpServer.Run(reader, output, error)
            : LocalMcpServer.Run(reader, output, error, options);
        Assert.Equal(0, exit);
        var messages = new List<JsonElement>();
        foreach (string line in output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            using var doc = JsonDocument.Parse(line);
            messages.Add(doc.RootElement.Clone());
        }
        return messages;
    }

    static (bool IsError, string Text, JsonElement Data) DecodeToolResult(JsonElement message)
    {
        Assert.True(!message.TryGetProperty("error", out JsonElement rpcError), $"Unexpected RPC error: {rpcError}");
        JsonElement result = message.GetProperty("result");
        bool isError = result.GetProperty("isError").GetBoolean();
        string text = result.GetProperty("content")[0].GetProperty("text").GetString()!;
        using var doc = JsonDocument.Parse(text);
        return (isError, text, doc.RootElement.Clone());
    }

    static (bool IsError, string Text, JsonElement Data) Call(McpServerOptions? options, string name, string argsJson)
    {
        List<JsonElement> messages = RunLines(options, ToolCall(name, argsJson));
        Assert.Single(messages);
        return DecodeToolResult(messages[0]);
    }

    static McpServerOptions Writable(string? allowedRoot = null, bool permanent = false) => new()
    {
        AllowWrite = true,
        AllowedRoots = allowedRoot is null ? [] : [allowedRoot],
        AllowPermanentDelete = permanent,
    };

    [Fact]
    public void DefaultOptions_AreReadOnly_AuditDisabled_AndBlockWrites()
    {
        var defaults = new McpServerOptions();
        Assert.False(defaults.AllowWrite);
        Assert.Empty(defaults.AllowedRoots);
        Assert.False(defaults.AllowPermanentDelete);
        Assert.False(defaults.AuditEnabled);
        Assert.Null(defaults.LedgerPath);

        using var ws = new TempWorkspace("mcp-readonly");
        ws.Write("hello.txt", "hello");
        var list = Call(null, "awaf_list_directory", $"{{\"path\":{J(ws.Root)}}}");
        Assert.False(list.IsError);
        Assert.True(list.Data.GetProperty("shown").GetInt32() >= 1);

        string target = ws.PathOf("new.txt");
        var blocked = Call(null, "awaf_create_file", $"{{\"path\":{J(target)},\"content\":\"x\"}}");
        Assert.True(blocked.IsError);
        Assert.True(blocked.Data.GetProperty("succeeded").GetBoolean() == false);
        Assert.True(blocked.Data.GetProperty("blocked").GetBoolean());
        Assert.False(File.Exists(target));
        Assert.Equal(new[] { "hello.txt" }, Directory.EnumerateFiles(ws.Root).Select(p => Path.GetFileName(p)!).ToArray());
    }

    [Fact]
    public void CreateFolderAndFile_DryRun_WritesTextAppendAndOverwrite()
    {
        using var ws = new TempWorkspace("mcp-create");
        McpServerOptions options = Writable();

        string folder = ws.PathOf("sub");
        var planFolder = Call(options, "awaf_create_folder", $"{{\"path\":{J(folder)},\"dry_run\":true}}");
        Assert.False(planFolder.IsError);
        Assert.True(planFolder.Data.GetProperty("dry_run").GetBoolean());
        Assert.False(Directory.Exists(folder));

        var makeFolder = Call(options, "awaf_create_folder", $"{{\"path\":{J(folder)}}}");
        Assert.False(makeFolder.IsError);
        Assert.True(Directory.Exists(folder));
        var duplicateFolder = Call(options, "awaf_create_folder", $"{{\"path\":{J(folder)}}}");
        Assert.True(duplicateFolder.IsError);
        Assert.True(duplicateFolder.Data.GetProperty("blocked").GetBoolean() == false);

        string file = ws.PathOf("sub/note.txt");
        var planFile = Call(options, "awaf_create_file", $"{{\"path\":{J(file)},\"content\":\"采用\"}}");
        Assert.False(planFile.IsError);
        byte[] created = File.ReadAllBytes(file);
        Assert.Equal("采用", new UTF8Encoding(false).GetString(created));
        Assert.False(created.Length >= 3 && created[0] == 0xEF && created[1] == 0xBB && created[2] == 0xBF);
        var duplicateFile = Call(options, "awaf_create_file", $"{{\"path\":{J(file)},\"content\":\"other\"}}");
        Assert.True(duplicateFile.IsError);
        Assert.Equal("采用", File.ReadAllText(file, new UTF8Encoding(false)));

        string textFile = ws.PathOf("text.txt");
        var writeNew = Call(options, "awaf_write_text", $"{{\"path\":{J(textFile)},\"content\":\"one\"}}");
        Assert.False(writeNew.IsError);
        Assert.Equal("one", File.ReadAllText(textFile));
        Assert.Equal(3, writeNew.Data.GetProperty("bytes").GetInt64());

        var overwritePlan = Call(options, "awaf_write_text", $"{{\"path\":{J(textFile)},\"content\":\"changed\",\"dry_run\":true}}");
        Assert.False(overwritePlan.IsError);
        Assert.Equal("one", File.ReadAllText(textFile));

        var overwrite = Call(options, "awaf_write_text", $"{{\"path\":{J(textFile)},\"content\":\"two\"}}");
        Assert.False(overwrite.IsError);
        Assert.Equal("two", File.ReadAllText(textFile));

        var append = Call(options, "awaf_write_text", $"{{\"path\":{J(textFile)},\"content\":\"+three\",\"append\":true}}");
        Assert.False(append.IsError);
        Assert.Equal("two+three", File.ReadAllText(textFile));

        var appendPlan = Call(options, "awaf_write_text", $"{{\"path\":{J(textFile)},\"content\":\"X\",\"append\":true,\"dry_run\":true}}");
        Assert.False(appendPlan.IsError);
        Assert.Equal("two+three", File.ReadAllText(textFile));

        var createPlan = Call(options, "awaf_write_text", $"{{\"path\":{J(ws.PathOf("plan.txt"))},\"content\":\"x\",\"dry_run\":true}}");
        Assert.False(createPlan.IsError);
        Assert.False(File.Exists(ws.PathOf("plan.txt")));
        Assert.Equal("create", createPlan.Data.GetProperty("items")[0].GetProperty("action").GetString());

        var fileAsFolder = Call(options, "awaf_create_folder", $"{{\"path\":{J(textFile)}}}");
        Assert.True(fileAsFolder.IsError);
    }

    [Fact]
    public void Policy_AllowedRootsBoundary_Protected_RelativeAndVirtualPaths()
    {
        using var ws = new TempWorkspace("mcp-policy");
        string allowed = ws.Dir("allowed");
        string sibling = ws.Dir("allowed2");
        McpServerOptions options = Writable(allowed);

        var ok = Call(options, "awaf_create_folder", $"{{\"path\":{J(Path.Combine(allowed, "ok"))}}}");
        Assert.False(ok.IsError);
        Assert.True(Directory.Exists(Path.Combine(allowed, "ok")));

        var siblingResult = Call(options, "awaf_create_folder", $"{{\"path\":{J(Path.Combine(sibling, "no"))}}}");
        Assert.True(siblingResult.IsError);
        Assert.True(siblingResult.Data.GetProperty("blocked").GetBoolean());
        Assert.False(Directory.Exists(Path.Combine(sibling, "no")));

        var outside = Call(options, "awaf_create_folder", $"{{\"path\":{J(ws.PathOf("outside"))}}}");
        Assert.True(outside.IsError);
        Assert.True(outside.Data.GetProperty("blocked").GetBoolean());

        var relative = Call(options, "awaf_create_folder", "{\"path\":\"relative-folder\"}");
        Assert.True(relative.IsError);
        Assert.False(relative.Data.GetProperty("blocked").GetBoolean());
        Assert.Contains("绝对", relative.Data.GetProperty("errors")[0].GetString());

        var virtualPath = Call(options, "awaf_create_folder", "{\"path\":\"awaf://library/docs\"}");
        Assert.True(virtualPath.IsError);

        McpServerOptions unrestricted = Writable();
        string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrEmpty(windowsDir))
        {
            var protectedResult = Call(unrestricted, "awaf_create_folder", $"{{\"path\":{J(Path.Combine(windowsDir, "awaf-should-not-exist"))}}}");
            Assert.True(protectedResult.IsError);
            Assert.True(protectedResult.Data.GetProperty("blocked").GetBoolean());
        }
        var dataResult = Call(unrestricted, "awaf_create_folder", $"{{\"path\":{J(Path.Combine(AppPaths.DataDirectory, "x"))}}}");
        Assert.True(dataResult.IsError);
        Assert.True(dataResult.Data.GetProperty("blocked").GetBoolean());
        Assert.True(McpPolicy.IsProtectedPath(Path.Combine(windowsDir, "System32")));
        Assert.False(McpPolicy.IsProtectedPath(Path.Combine(ws.Root, "normal")));
    }

    [Fact]
    public void CopyMove_Rename_ConflictPolicies_MultiSource_DryRun()
    {
        using var ws = new TempWorkspace("mcp-transfer");
        string srcDir = ws.Dir("src");
        string destDir = ws.Dir("dest");
        string a = ws.Write("src/a.txt", "A");
        string b = ws.Write("src/b.txt", "B");
        McpServerOptions options = Writable(ws.Root);

        var dryCopy = Call(options, "awaf_copy", $"{{\"sources\":[{J(a)},{J(b)}],\"destination\":{J(destDir)},\"dry_run\":true}}");
        Assert.False(dryCopy.IsError);
        Assert.True(dryCopy.Data.GetProperty("dry_run").GetBoolean());
        Assert.Equal(2, dryCopy.Data.GetProperty("items").GetArrayLength());
        Assert.Empty(Directory.EnumerateFileSystemEntries(destDir));

        var copyMulti = Call(options, "awaf_copy", $"{{\"sources\":[{J(a)},{J(b)}],\"destination\":{J(destDir)}}}");
        Assert.False(copyMulti.IsError);
        Assert.Equal("A", File.ReadAllText(Path.Combine(destDir, "a.txt")));
        Assert.Equal("B", File.ReadAllText(Path.Combine(destDir, "b.txt")));

        // conflict=fail is a preflight failure: one conflicting source aborts the whole batch without partial copies.
        string c = ws.Write("src/c.txt", "C");
        var fail = Call(options, "awaf_copy", $"{{\"sources\":[{J(c)},{J(a)}],\"destination\":{J(destDir)},\"conflict\":\"fail\"}}");
        Assert.True(fail.IsError);
        Assert.False(File.Exists(Path.Combine(destDir, "c.txt")));
        Assert.Equal("A", File.ReadAllText(Path.Combine(destDir, "a.txt")));

        ws.Write("src/a.txt", "A2");
        var rename = Call(options, "awaf_copy", $"{{\"sources\":[{J(a)}],\"destination\":{J(destDir)},\"conflict\":\"rename\"}}");
        Assert.False(rename.IsError);
        string renamedCopy = Path.Combine(destDir, "a - Copy.txt");
        Assert.True(File.Exists(renamedCopy));
        Assert.Equal("A2", File.ReadAllText(renamedCopy));
        Assert.Equal("A", File.ReadAllText(Path.Combine(destDir, "a.txt")));

        var skip = Call(options, "awaf_copy", $"{{\"sources\":[{J(a)}],\"destination\":{J(destDir)},\"conflict\":\"skip\"}}");
        Assert.False(skip.IsError);
        Assert.Equal(1, skip.Data.GetProperty("skipped").GetInt32());
        Assert.Equal("A", File.ReadAllText(Path.Combine(destDir, "a.txt")));

        ws.Write("src/a.txt", "A3");
        var overwriteDenied = Call(options, "awaf_copy", $"{{\"sources\":[{J(a)}],\"destination\":{J(destDir)},\"conflict\":\"overwrite\"}}");
        Assert.True(overwriteDenied.IsError);
        Assert.True(overwriteDenied.Data.GetProperty("blocked").GetBoolean());
        Assert.Equal("A", File.ReadAllText(Path.Combine(destDir, "a.txt")));

        var overwrite = Call(options, "awaf_copy", $"{{\"sources\":[{J(a)}],\"destination\":{J(destDir)},\"conflict\":\"overwrite\",\"confirm\":true}}");
        Assert.False(overwrite.IsError);
        Assert.Equal("A3", File.ReadAllText(Path.Combine(destDir, "a.txt")));
        Assert.True(overwrite.Data.GetProperty("items")[0].GetProperty("overwritten").GetBoolean());

        var badConflict = Call(options, "awaf_copy", $"{{\"sources\":[{J(a)}],\"destination\":{J(destDir)},\"conflict\":\"bogus\"}}");
        Assert.True(badConflict.IsError);

        string moveDir = ws.Dir("moved");
        var dryMove = Call(options, "awaf_move", $"{{\"sources\":[{J(b)}],\"destination\":{J(moveDir)},\"dry_run\":true}}");
        Assert.False(dryMove.IsError);
        Assert.True(File.Exists(b));
        Assert.False(File.Exists(Path.Combine(moveDir, "b.txt")));

        var move = Call(options, "awaf_move", $"{{\"sources\":[{J(b)}],\"destination\":{J(moveDir)}}}");
        Assert.False(move.IsError);
        Assert.False(File.Exists(b));
        Assert.Equal("B", File.ReadAllText(Path.Combine(moveDir, "b.txt")));

        var sameFolderMove = Call(options, "awaf_move", $"{{\"sources\":[{J(Path.Combine(moveDir, "b.txt"))}],\"destination\":{J(moveDir)}}}");
        Assert.False(sameFolderMove.IsError);
        Assert.Equal("B", File.ReadAllText(Path.Combine(moveDir, "b.txt")));

        string folderToMove = ws.Dir("folder");
        var selfMove = Call(options, "awaf_move", $"{{\"sources\":[{J(folderToMove)}],\"destination\":{J(Path.Combine(folderToMove, "inner"))}}}");
        Assert.True(selfMove.IsError);

        var missingSource = Call(options, "awaf_copy", $"{{\"sources\":[{J(ws.PathOf("missing.txt"))}],\"destination\":{J(destDir)}}}");
        Assert.True(missingSource.IsError);
        var missingDest = Call(options, "awaf_copy", $"{{\"sources\":[{J(a)}],\"destination\":{J(ws.PathOf("no-dest"))}}}");
        Assert.True(missingDest.IsError);

        // rename
        var renamePlan = Call(options, "awaf_rename", $"{{\"path\":{J(a)},\"new_name\":\"renamed.txt\",\"dry_run\":true}}");
        Assert.False(renamePlan.IsError);
        Assert.True(File.Exists(a));
        var renamed = Call(options, "awaf_rename", $"{{\"path\":{J(a)},\"new_name\":\"renamed.txt\"}}");
        Assert.False(renamed.IsError);
        string renamedPath = Path.Combine(srcDir, "renamed.txt");
        Assert.True(File.Exists(renamedPath));
        Assert.False(File.Exists(a));

        var badName = Call(options, "awaf_rename", $"{{\"path\":{J(renamedPath)},\"new_name\":\"bad/name.txt\"}}");
        Assert.True(badName.IsError);
        var reservedName = Call(options, "awaf_rename", $"{{\"path\":{J(renamedPath)},\"new_name\":\"CON\"}}");
        Assert.True(reservedName.IsError);
        var missingRename = Call(options, "awaf_rename", $"{{\"path\":{J(ws.PathOf("nope.txt"))},\"new_name\":\"x.txt\"}}");
        Assert.True(missingRename.IsError);
        Assert.True(File.Exists(renamedPath));
    }

    [Fact]
    public void Delete_RequiresConfirm_PermanentPolicy_DryRun_AndRejectsDriveRoot()
    {
        using var ws = new TempWorkspace("mcp-delete");
        string file = ws.Write("del.txt", "data");
        string dryTarget = ws.Write("dry.txt", "data");
        McpServerOptions options = Writable();

        var noConfirm = Call(options, "awaf_delete", $"{{\"paths\":[{J(file)}]}}");
        Assert.True(noConfirm.IsError);
        Assert.True(noConfirm.Data.GetProperty("blocked").GetBoolean());
        Assert.True(File.Exists(file));

        var dryRun = Call(options, "awaf_delete", $"{{\"paths\":[{J(dryTarget)}],\"dry_run\":true}}");
        Assert.False(dryRun.IsError);
        Assert.True(dryRun.Data.GetProperty("dry_run").GetBoolean());
        Assert.Equal("recycle", dryRun.Data.GetProperty("items")[0].GetProperty("action").GetString());
        Assert.True(File.Exists(dryTarget));

        var permanentDenied = Call(options, "awaf_delete", $"{{\"paths\":[{J(file)}],\"permanent\":true,\"confirm\":true}}");
        Assert.True(permanentDenied.IsError);
        Assert.True(permanentDenied.Data.GetProperty("blocked").GetBoolean());
        Assert.True(File.Exists(file));

        McpServerOptions permanentOptions = Writable(permanent: true);
        var permanentDry = Call(permanentOptions, "awaf_delete", $"{{\"paths\":[{J(dryTarget)}],\"permanent\":true,\"dry_run\":true}}");
        Assert.False(permanentDry.IsError);
        Assert.Equal("permanent", permanentDry.Data.GetProperty("items")[0].GetProperty("action").GetString());
        Assert.True(File.Exists(dryTarget));

        var permanent = Call(permanentOptions, "awaf_delete", $"{{\"paths\":[{J(file)},{J(dryTarget)}],\"permanent\":true,\"confirm\":true}}");
        Assert.False(permanent.IsError);
        Assert.False(File.Exists(file));
        Assert.False(File.Exists(dryTarget));

        var missing = Call(permanentOptions, "awaf_delete", $"{{\"paths\":[{J(file)}],\"permanent\":true,\"confirm\":true}}");
        Assert.True(missing.IsError);

        string driveRoot = Path.GetPathRoot(ws.Root)!;
        var rootDelete = Call(permanentOptions, "awaf_delete", $"{{\"paths\":[{J(driveRoot)}],\"permanent\":true,\"confirm\":true}}");
        Assert.True(rootDelete.IsError);
        var rootRename = Call(permanentOptions, "awaf_rename", $"{{\"path\":{J(driveRoot)},\"new_name\":\"x\"}}");
        Assert.True(rootRename.IsError);
    }

    [Fact]
    public void InvalidArguments_ReturnStructuredErrors_NoUncaughtExceptions()
    {
        using var ws = new TempWorkspace("mcp-args");
        McpServerOptions options = Writable(ws.Root);

        var missing = Call(options, "awaf_create_file", "{}");
        Assert.True(missing.IsError);
        Assert.False(missing.Data.GetProperty("succeeded").GetBoolean());
        Assert.Equal("create", missing.Data.GetProperty("operation").GetString());
        Assert.True(missing.Data.GetProperty("errors").GetArrayLength() >= 1);

        var badArray = Call(options, "awaf_copy", $"{{\"sources\":\"not-array\",\"destination\":{J(ws.Root)}}}");
        Assert.True(badArray.IsError);
        Assert.Equal("copy", badArray.Data.GetProperty("operation").GetString());

        var emptyArray = Call(options, "awaf_delete", $"{{\"paths\":[],\"confirm\":true}}");
        Assert.True(emptyArray.IsError);

        var badType = Call(options, "awaf_write_text", $"{{\"path\":{J(ws.PathOf("a.txt"))},\"content\":123}}");
        Assert.True(badType.IsError);

        var nonexistentParent = Call(options, "awaf_write_text", $"{{\"path\":{J(ws.PathOf("missing-dir/a.txt"))},\"content\":\"x\"}}");
        Assert.True(nonexistentParent.IsError);

        var dirAsFile = Call(options, "awaf_write_text", $"{{\"path\":{J(ws.Root)},\"content\":\"x\"}}");
        Assert.True(dirAsFile.IsError);
    }

    [Fact]
    public void Settings_McpFields_DefaultNormalizeCloneAndRoundTrip()
    {
        var settings = new AwafSettings();
        Assert.False(settings.McpAllowWrite);
        Assert.Empty(settings.McpAllowedRoots);
        Assert.False(settings.McpAllowPermanentDelete);
        Assert.True(settings.McpAuditEnabled);

        var roots = new List<string>
        {
            "  \"C:\\Work\\Project\\\"  ",
            "c:\\work\\project",
            "   ",
            "D:\\Data\\",
        };
        for (int i = 0; i < 40; i++) roots.Add($"E:\\Root{i}");
        settings.McpAllowedRoots = roots;
        settings.McpAllowWrite = true;
        settings.McpAllowPermanentDelete = true;
        settings.McpAuditEnabled = false;
        settings.Normalize();
        Assert.Equal(AwafSettings.MaxMcpAllowedRoots, settings.McpAllowedRoots.Count);
        Assert.Equal(@"C:\Work\Project", settings.McpAllowedRoots[0]);
        Assert.Equal(@"D:\Data", settings.McpAllowedRoots[1]);
        Assert.Equal(@"E:\Root0", settings.McpAllowedRoots[2]);
        Assert.Equal(settings.McpAllowedRoots.Count, settings.McpAllowedRoots.Distinct(StringComparer.OrdinalIgnoreCase).Count());

        AwafSettings clone = settings.Clone();
        Assert.True(clone.McpAllowWrite);
        Assert.True(clone.McpAllowPermanentDelete);
        Assert.False(clone.McpAuditEnabled);
        clone.McpAllowedRoots.Add(@"Z:\Extra");
        Assert.NotEqual(settings.McpAllowedRoots.Count, clone.McpAllowedRoots.Count);

        using var ws = new TempWorkspace("mcp-settings");
        string settingsPath = ws.PathOf("settings.json");
        Assert.True(SettingsStore.Save(settings, settingsPath));
        AwafSettings loaded = SettingsStore.LoadReadOnly(settingsPath);
        Assert.True(loaded.McpAllowWrite);
        Assert.True(loaded.McpAllowPermanentDelete);
        Assert.False(loaded.McpAuditEnabled);
        Assert.Equal(settings.McpAllowedRoots, loaded.McpAllowedRoots);
        AwafSettings loaded2 = SettingsStore.Load(settingsPath);
        Assert.Equal(settings.McpAllowedRoots, loaded2.McpAllowedRoots);
    }
}
