using Awaf.Core;

namespace Awaf.Tests;

public sealed class IndexPruneRulesTests
{
    [Theory]
    [InlineData("node_modules")]
    [InlineData(".git")]
    [InlineData(".hg")]
    [InlineData(".svn")]
    [InlineData("__pycache__")]
    [InlineData(".venv")]
    [InlineData("venv")]
    [InlineData("target")]
    [InlineData(".vs")]
    [InlineData(".idea")]
    [InlineData(".gradle")]
    [InlineData(".next")]
    [InlineData(".nuget")]
    [InlineData("$Recycle.Bin")]
    [InlineData("System Volume Information")]
    [InlineData("$WinREAgent")]
    [InlineData("PerfLogs")]
    public void Default_skips_well_known_directories(string name)
    {
        var rules = IndexPruneRules.Default;
        Assert.True(rules.IsDefaultSkippedName(name));
        Assert.True(rules.ShouldSkipDirectoryContents(name, @"C:\work\" + name, isRoot: false));
    }

    [Theory]
    [InlineData("NODE_MODULES")]
    [InlineData("Node_Modules")]
    [InlineData("__PYCACHE__")]
    [InlineData(".GIT")]
    [InlineData("SYSTEM VOLUME INFORMATION")]
    [InlineData("$recycle.bin")]
    public void Matching_is_case_insensitive(string name)
    {
        var rules = IndexPruneRules.Default;
        Assert.True(rules.IsDefaultSkippedName(name));
        Assert.True(rules.ShouldSkipDirectoryContents(name, @"C:\work\" + name, isRoot: false));
    }

    [Theory]
    [InlineData("node_modules")]
    [InlineData(".git")]
    [InlineData("bin")]
    [InlineData("obj")]
    [InlineData("__pycache__")]
    public void Root_directory_is_never_skipped(string name)
    {
        var rules = IndexPruneRules.Default;
        Assert.False(rules.ShouldSkipDirectoryContents(name, @"C:\" + name, isRoot: true));
    }

    [Fact]
    public void Ordinary_user_directories_are_not_skipped()
    {
        var rules = IndexPruneRules.Default;
        Assert.False(rules.ShouldSkipDirectoryContents("src", @"C:\work\src", isRoot: false));
        Assert.False(rules.ShouldSkipDirectoryContents("documents", @"C:\work\documents", isRoot: false));
        Assert.False(rules.ShouldSkipDirectoryContents("bin", @"C:\Users\me\data\bin", isRoot: false));
        Assert.False(rules.ShouldSkipDirectoryContents("obj", @"C:\Users\me\data\obj", isRoot: false));
        Assert.False(rules.IsDefaultSkippedName("bin"));
        Assert.False(rules.IsDefaultSkippedName("obj"));
    }

    [Fact]
    public void Recovery_is_skipped_at_drive_root_or_when_hidden_or_system_only()
    {
        var rules = IndexPruneRules.Default;
        Assert.True(rules.ShouldSkipDirectoryContents("Recovery", @"C:\Recovery", isRoot: false));
        Assert.True(rules.ShouldSkipDirectoryContents("recovery", @"D:\Recovery", isRoot: false));
        Assert.False(rules.ShouldSkipDirectoryContents("Recovery", @"C:\Users\me\Recovery", isRoot: false));
        Assert.False(rules.ShouldSkipDirectoryContents("Recovery", @"C:\Users\me\Documents\Recovery", isRoot: false));
        // Attribute-aware overload trusts System/Hidden even for a nested folder.
        Assert.True(rules.ShouldSkipDirectoryContents("Recovery", @"C:\Users\me\Recovery", isRoot: false, FileAttributes.Hidden));
        Assert.True(rules.ShouldSkipDirectoryContents("Recovery", @"C:\Users\me\Recovery", isRoot: false, FileAttributes.System));
        Assert.False(rules.ShouldSkipDirectoryContents("Recovery", @"C:\Users\me\Recovery", isRoot: false, FileAttributes.Directory));
    }

    [Theory]
    [InlineData("app.csproj")]
    [InlineData("Solution.sln")]
    [InlineData("Solution.slnx")]
    public void Bin_and_obj_are_skipped_only_next_to_project_or_solution_files(string projectFile)
    {
        string temp = Path.Combine(Path.GetTempPath(), "awaf-prune-" + Guid.NewGuid().ToString("N"));
        try
        {
            string projectDir = Path.Combine(temp, "project");
            Directory.CreateDirectory(Path.Combine(projectDir, "bin"));
            Directory.CreateDirectory(Path.Combine(projectDir, "obj"));
            File.WriteAllText(Path.Combine(projectDir, projectFile), "");

            string plainDir = Path.Combine(temp, "plain");
            Directory.CreateDirectory(Path.Combine(plainDir, "bin"));
            Directory.CreateDirectory(Path.Combine(plainDir, "obj"));

            string nestedDir = Path.Combine(temp, "project", "src", "sub");
            Directory.CreateDirectory(Path.Combine(nestedDir, "bin"));

            var rules = IndexPruneRules.Default;
            Assert.True(rules.ShouldSkipDirectoryContents("bin", Path.Combine(projectDir, "bin"), isRoot: false));
            Assert.True(rules.ShouldSkipDirectoryContents("obj", Path.Combine(projectDir, "obj"), isRoot: false));
            Assert.True(rules.ShouldSkipDirectoryContents("BIN", Path.Combine(projectDir, "bin"), isRoot: false));

            Assert.False(rules.ShouldSkipDirectoryContents("bin", Path.Combine(plainDir, "bin"), isRoot: false));
            Assert.False(rules.ShouldSkipDirectoryContents("obj", Path.Combine(plainDir, "obj"), isRoot: false));
            // Sibling check is per-parent, not ancestor-wide.
            Assert.False(rules.ShouldSkipDirectoryContents("bin", Path.Combine(nestedDir, "bin"), isRoot: false));
            // Without a path the conditional rule cannot fire.
            Assert.False(rules.ShouldSkipDirectoryContents("bin"));
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public void Custom_rules_add_and_remove_names()
    {
        var extra = IndexPruneRules.Create(["custom_cache", "MyBuildOutput"]);
        Assert.True(extra.IsDefaultSkippedName("custom_cache"));
        Assert.True(extra.IsDefaultSkippedName("mybuildoutput"));
        Assert.True(extra.ShouldSkipDirectoryContents("custom_cache", @"C:\work\custom_cache", isRoot: false));
        // Defaults are still active.
        Assert.True(extra.ShouldSkipDirectoryContents("node_modules", @"C:\work\node_modules", isRoot: false));

        var onlyExtra = IndexPruneRules.Create(["custom_cache"], includeDefaults: false);
        Assert.True(onlyExtra.ShouldSkipDirectoryContents("custom_cache", @"C:\work\custom_cache", isRoot: false));
        Assert.False(onlyExtra.ShouldSkipDirectoryContents("node_modules", @"C:\work\node_modules", isRoot: false));
        Assert.False(onlyExtra.IsDefaultSkippedName("node_modules"));
    }

    [Fact]
    public void Parse_supports_plus_minus_and_clear_all_tokens()
    {
        var rules = IndexPruneRules.Parse("+custom_cache; -node_modules; -.git ; .svelte-kit");
        Assert.True(rules.ShouldSkipDirectoryContents("custom_cache", @"C:\w\custom_cache", isRoot: false));
        Assert.True(rules.ShouldSkipDirectoryContents(".svelte-kit", @"C:\w\.svelte-kit", isRoot: false));
        Assert.False(rules.ShouldSkipDirectoryContents("node_modules", @"C:\w\node_modules", isRoot: false));
        Assert.False(rules.IsDefaultSkippedName(".git"));
        Assert.True(rules.ShouldSkipDirectoryContents("__pycache__", @"C:\w\__pycache__", isRoot: false));

        var cleared = IndexPruneRules.Parse("-*");
        Assert.False(cleared.ShouldSkipDirectoryContents("node_modules", @"C:\w\node_modules", isRoot: false));
        Assert.Empty(cleared.SkippedNames);
    }

    [Fact]
    public void Parse_can_disable_conditional_bin_obj_rule()
    {
        string temp = Path.Combine(Path.GetTempPath(), "awaf-prune-" + Guid.NewGuid().ToString("N"));
        try
        {
            string projectDir = Path.Combine(temp, "project");
            Directory.CreateDirectory(Path.Combine(projectDir, "bin"));
            File.WriteAllText(Path.Combine(projectDir, "app.csproj"), "");

            var rules = IndexPruneRules.Parse("-bin");
            Assert.False(rules.ShouldSkipDirectoryContents("bin", Path.Combine(projectDir, "bin"), isRoot: false));
            Assert.True(rules.ShouldSkipDirectoryContents("obj", Path.Combine(projectDir, "obj"), isRoot: false));
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public void FromEnvironment_reads_AWAF_INDEX_PRUNE_and_restores_variable()
    {
        string? previous = Environment.GetEnvironmentVariable(IndexPruneRules.EnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(IndexPruneRules.EnvironmentVariable, null);
            var fallback = IndexPruneRules.FromEnvironment();
            Assert.True(fallback.ShouldSkipDirectoryContents("node_modules", @"C:\w\node_modules", isRoot: false));

            Environment.SetEnvironmentVariable(IndexPruneRules.EnvironmentVariable, "+env_skip; -node_modules");
            var env = IndexPruneRules.FromEnvironment();
            Assert.True(env.ShouldSkipDirectoryContents("env_skip", @"C:\w\env_skip", isRoot: false));
            Assert.False(env.ShouldSkipDirectoryContents("node_modules", @"C:\w\node_modules", isRoot: false));

            var envNoDefaults = IndexPruneRules.FromEnvironment(includeDefaults: false);
            Assert.True(envNoDefaults.ShouldSkipDirectoryContents("env_skip", @"C:\w\env_skip", isRoot: false));
            Assert.False(envNoDefaults.ShouldSkipDirectoryContents(".git", @"C:\w\.git", isRoot: false));
        }
        finally
        {
            Environment.SetEnvironmentVariable(IndexPruneRules.EnvironmentVariable, previous);
        }
    }

    [Fact]
    public void Rules_are_read_only_and_deterministic()
    {
        var rules = IndexPruneRules.Create(["zeta", "alpha"]);
        var first = rules.SkippedNames.ToArray();
        Assert.Contains("alpha", first);
        Assert.Contains("zeta", first);
        Assert.Equal(first, rules.SkippedNames.ToArray());
        // Instances do not leak state into the shared default.
        Assert.False(IndexPruneRules.Default.ShouldSkipDirectoryContents("zeta", @"C:\w\zeta", isRoot: false));
    }
}
