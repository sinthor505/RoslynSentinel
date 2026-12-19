using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class ArchitectureDocFreshnessTests
{

    [Test]
    public void ToolsArchitectureDocFreshness_WhenUpdateEnvVarSet_RegeneratesFile()
    {
        GeneratedDocFile.RegenerateWhenRequested("architecture_tools.md", ArchitectureDocGenerator.GenerateToolsMarkdown());
    }

    [Test]
    [Category("Ratchet")]
    public void ToolsArchitectureDocFreshness_WhenCommittedFileExists_MatchesRegeneratedContent()
    {
        GeneratedDocFile.AssertCommittedFileIsFresh("architecture_tools.md", ArchitectureDocGenerator.GenerateToolsMarkdown());
    }

    [Test]
    public void ProjectsArchitectureDocFreshness_WhenUpdateEnvVarSet_RegeneratesFile()
    {
        GeneratedDocFile.RegenerateWhenRequested("architecture_projects.md", ArchitectureDocGenerator.GenerateProjectsMarkdown());
    }

    [Test]
    [Category("Ratchet")]
    public void ProjectsArchitectureDocFreshness_WhenCommittedFileExists_MatchesRegeneratedContent()
    {
        GeneratedDocFile.AssertCommittedFileIsFresh("architecture_projects.md", ArchitectureDocGenerator.GenerateProjectsMarkdown());
    }

    [TestCaseSource(typeof(RoslynSentinel.Tests.Server.GeneratedDocFile), nameof(RoslynSentinel.Tests.Server.GeneratedDocFile.ShippedToolsetNames))]
    public void ToolsetsArchitectureDocFreshness_WhenUpdateEnvVarSet_RegeneratesFile(string toolsetName)
    {
        GeneratedDocFile.RegenerateWhenRequested("toolsets/" + toolsetName + ".txt", GeneratedDocFile.ResolvedToolsetNames(toolsetName));
    }

    [TestCaseSource(typeof(RoslynSentinel.Tests.Server.GeneratedDocFile), nameof(RoslynSentinel.Tests.Server.GeneratedDocFile.ShippedToolsetNames))]
    [Category("Ratchet")]
    public void ToolsetsArchitectureDocFreshness_WhenCommittedFileExists_MatchesRegeneratedContent(string toolsetName)
    {
        GeneratedDocFile.AssertCommittedFileIsFresh("toolsets/" + toolsetName + ".txt", GeneratedDocFile.ResolvedToolsetNames(toolsetName));
    }

    [Test]
    public void CallToolFiltersDocFreshness_WhenUpdateEnvVarSet_RegeneratesFile()
    {
        GeneratedDocFile.RegenerateWhenRequested("call_tool_filters.md", GenerateCallToolFiltersMarkdown());
    }

    [Test]
    [Category("Ratchet")]
    public void CallToolFiltersDocFreshness_WhenCommittedFileExists_MatchesRegeneratedContent()
    {
        GeneratedDocFile.AssertCommittedFileIsFresh("call_tool_filters.md", GenerateCallToolFiltersMarkdown());
    }

    // The optional stages are left out of the table: whether they are present depends on process-wide options.
    private static string GenerateCallToolFiltersMarkdown()
    {
        var rows = RoslynSentinelServiceExtensionsBasic.CallToolFilterNames
            .Where(name => name is not ("NearMissRecord" or "ErrorPolicy"))
            .Select((name, index) => $"| {index + 1} | {name} |\n");
        return "# Call-tool filter stages\n\n"
            + "Generated from `CallToolFilterNames`; do not edit. Regenerate with `scripts/Generate-ArchitectureMap.ps1`.\n\n"
            + "Outermost first. Optional stages, not listed: `NearMissRecord` (directly inside `ToolTelemetry`), `ErrorPolicy` (directly outside `WorkspaceNotLoaded`).\n\n"
            + "| # | Stage |\n|---|---|\n"
            + string.Concat(rows);
    }

    [Test]
    public void ToolsMarkdown_ClaudeLeanModeIsPerTool_NotPerClass()
    {
        var markdown = ArchitectureDocGenerator.GenerateToolsMarkdown();

        var build = GeneratedDocFile.FindModes(markdown, "WorkspaceTools", "Build");
        var listAll = GeneratedDocFile.FindModes(markdown, "WorkspaceReadNavigationTools", "ListAll");
        var bridge = GeneratedDocFile.FindModes(markdown, "AsyncifyTools", "BridgeAsyncMethods");
        var parameterEdit = GeneratedDocFile.FindModes(markdown, "ParameterEditTools", "ParameterEdit");
        var modifyEnum = GeneratedDocFile.FindModes(markdown, "RefactoringStructuralTools", "ModifyEnum");

        Assert.That(build, Is.Not.Null, "WorkspaceTools|Build row missing");
        Assert.That(listAll, Is.Not.Null, "WorkspaceReadNavigationTools|ListAll row missing");
        Assert.That(bridge, Is.Not.Null, "AsyncifyTools|BridgeAsyncMethods row missing");
        Assert.That(parameterEdit, Is.Not.Null, "ParameterEditTools|ParameterEdit row missing");
        Assert.That(modifyEnum, Is.Not.Null, "RefactoringStructuralTools|ModifyEnum row missing");

        // Core allow-list tool: plain claude-lean, other class modes untouched.
        Assert.That(build, Does.Contain(ArchitectureDocGenerator.ClaudeLeanCoreLabel));
        Assert.That(build, Does.Contain("Workspace"));

        // Same class as BuildTool, but not on the allow-list: the class is loaded, the tool is hidden.
        Assert.That(listAll!.Any(mode => mode.StartsWith("claude-lean", StringComparison.Ordinal)), Is.False);
        Assert.That(listAll, Does.Contain("Workspace"));

        // Advanced tool outside the allow-list.
        Assert.That(bridge!.Any(mode => mode.StartsWith("claude-lean", StringComparison.Ordinal)), Is.False);

        // Tools enabled only on demand carry no claude-lean entry.
        Assert.That(parameterEdit!.Any(mode => mode.StartsWith("claude-lean", StringComparison.Ordinal)), Is.False);
        Assert.That(modifyEnum!.Any(mode => mode.StartsWith("claude-lean", StringComparison.Ordinal)), Is.False);
        Assert.That(modifyEnum, Does.Contain("Refactor"));
    }

    [Test]
    public void DescribeDifferences_ShowsLineNumbersExpectedAndActual_AndCapsTheOutput()
    {
        var expected = string.Join("\r\n", Enumerable.Range(1, 30).Select(i => $"row {i}"));
        var actual = string.Join("\n", Enumerable.Range(1, 30).Select(i => i % 2 == 0 ? $"changed {i}" : $"row {i}"));

        var message = GeneratedDocFile.DescribeDifferences(expected, actual, maxLines: 3);

        Assert.That(message, Does.StartWith("15 differing line(s)"));
        Assert.That(message, Does.Contain("line 2:"));
        Assert.That(message, Does.Contain("expected: row 2"));
        Assert.That(message, Does.Contain("actual:   changed 2"));
        Assert.That(message, Does.Contain("line 6:"));
        Assert.That(message, Does.Not.Contain("line 8:"));
        Assert.That(message, Does.Contain("... and 12 more differing line(s)"));

        Assert.That(GeneratedDocFile.DescribeDifferences("a\r\nb", "a\nb"), Does.StartWith("0 differing line(s)"));
    }
}
