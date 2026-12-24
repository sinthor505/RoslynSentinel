using Microsoft.Extensions.Logging.Abstractions;

using System.IO;
using System.Text.Json;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.NamedArguments;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.Refactoring;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Tests for NamedArgumentsTools: positional-to-named argument conversion with preview/apply modes and argument validation.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("NamedArgumentsTools")] // sentinel:auto-category
public class NamedArgumentsToolTests
{
    private const string Source = @"public class C
{
    public void M(int first, int second) { }
    public void N(int only) { }

    public void Run()
    {
        M(1, 2);
        N(3);
    }
}";

    private const string FixtureRelativePath = "ContosoOrders.Core/NamedArgumentsFixture.cs";

    private static NamedArgumentsService BuildTools(IWorkspaceManager workspaceManager) =>
    new(new NamedArgumentsEngine(workspaceManager),
        Support.Basic.TestEngines.ValidationEngine(workspaceManager),
        workspaceManager,
        NullLogger<NamedArgumentsService>.Instance,
        new ValidateAndApplyService(null));

    [Test]
    [Description("Preview reports per-file counts and leaves the file untouched")]
    public async Task NamedArguments_Preview_ReportsCountsWithoutWriting()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, Source));
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.NamedArgumentsTool(
            reason: new ToolCallReason("testing preview mode"),
            scope: NamedArgumentsScope.file, scopeName: workspace.PathOf(FixtureRelativePath), targetSymbol: null, minParameters: null,
            literalArgumentsOnly: false, mode: SemanticReplaceMode.preview));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var json = JsonSerializer.Serialize(result.SuccessData);
        Assert.That(json, Does.Contain("\"totalCallSites\":1"));
        Assert.That(json, Does.Contain("\"totalArguments\":2"));
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(Source));
    }

    [Test]
    [Description("Apply names the arguments of multi-parameter calls and skips single-parameter calls by default")]
    public async Task NamedArguments_Apply_NamesArgumentsOnDisk()
    {
        // Kept on disk on purpose: the single end-to-end apply smoke for this tool (real write through
        // PersistentWorkspaceManager, then read back from disk). Other apply tests use InMemoryWorkspace.
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        var tools = BuildTools(workspaceManager);

        var targetFile = Directory.EnumerateFiles(fixture.SolutionDirectory, "*.cs", SearchOption.AllDirectories).First();
        File.WriteAllText(targetFile, Source, System.Text.Encoding.UTF8);
        await workspaceManager.LoadSolutionAsync(fixture.SolutionPath);

        var result = await TestCall.Run(() => tools.NamedArgumentsTool(
            reason: new ToolCallReason("testing apply mode"),
            scope: NamedArgumentsScope.file, scopeName: targetFile, targetSymbol: null, minParameters: null,
            literalArgumentsOnly: false, mode: SemanticReplaceMode.apply));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var disk = File.ReadAllText(targetFile);
        Assert.That(disk, Does.Contain("M(first: 1, second: 2);"));
        Assert.That(disk, Does.Contain("N(3);"));
    }

    [Test]
    [Description("A bare file name that is the only loaded file with that name resolves to it: the arguments are named on disk and the result carries a FileResolved finding")]
    public async Task NamedArguments_Apply_BareFileName_ResolvesAndCarriesFileResolvedFinding()
    {
        // Real disk on purpose: the write must land in the file the bare name resolved to.
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        var tools = BuildTools(workspaceManager);
        const string relativePath = "ContosoOrders.Core/NamedArgumentsBareName.cs";
        await fixture.AddFileToSolution(workspaceManager, relativePath, Source);

        var result = await TestCall.Run(() => tools.NamedArgumentsTool(
            reason: new ToolCallReason("testing bare file name apply"),
            scope: NamedArgumentsScope.file, scopeName: "NamedArgumentsBareName.cs", targetSymbol: null, minParameters: null,
            literalArgumentsOnly: false, mode: SemanticReplaceMode.apply));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var root = JsonDocument.Parse(JsonSerializer.Serialize(result.SuccessData, new JsonSerializerOptions(JsonSerializerDefaults.Web))).RootElement;
        Assert.That(root.TryGetProperty("otherData", out var otherData), Is.True);
        var sources = otherData.EnumerateArray().Select(item => item.GetProperty("source").GetString()).ToList();
        Assert.That(sources, Does.Contain("FileResolved"));
        var disk = File.ReadAllText(Path.Combine(fixture.SolutionDirectory, relativePath));
        Assert.That(disk, Does.Contain("M(first: 1, second: 2);"));
        Assert.That(disk, Does.Contain("N(3);"));
    }

    [Test]
    [Description("targetSymbol narrows the conversion to one method and lowers the default minimum to 1")]
    public async Task NamedArguments_TargetSymbol_ConvertsOnlyThatMethod()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, Source));
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.NamedArgumentsTool(
            reason: new ToolCallReason("testing targetSymbol"),
            scope: NamedArgumentsScope.solution, scopeName: null, targetSymbol: "M:C.N(System.Int32)", minParameters: null,
            literalArgumentsOnly: false, mode: SemanticReplaceMode.apply));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var content = workspace.ReadText(FixtureRelativePath);
        Assert.That(content, Does.Contain("N(only: 3);"));
        Assert.That(content, Does.Contain("M(1, 2);"));
    }

    [Test]
    [Description("scopeName is rejected for solution scope with an actionable message")]
    public async Task NamedArguments_SolutionScopeWithScopeName_ReturnsInvalidArgument()
    {
        using var workspace = InMemoryWorkspace.Create();
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.NamedArgumentsTool(
            reason: new ToolCallReason("testing validation"),
            scope: NamedArgumentsScope.solution, scopeName: "Some.Project", targetSymbol: null, minParameters: null,
            literalArgumentsOnly: false, mode: SemanticReplaceMode.preview));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("scopeName"));
    }

    [Test]
    [Description("project and file scope require scopeName")]
    public async Task NamedArguments_ProjectScopeWithoutScopeName_ReturnsInvalidArgument()
    {
        using var workspace = InMemoryWorkspace.Create();
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.NamedArgumentsTool(
            reason: new ToolCallReason("testing validation"),
            scope: NamedArgumentsScope.project, scopeName: null, targetSymbol: null, minParameters: null,
            literalArgumentsOnly: false, mode: SemanticReplaceMode.preview));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("scopeName is required"));
    }

    [Test]
    [Description("minParameters below 1 is rejected")]
    public async Task NamedArguments_MinParametersZero_ReturnsInvalidArgument()
    {
        using var workspace = InMemoryWorkspace.Create();
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.NamedArgumentsTool(
            reason: new ToolCallReason("testing validation"),
            scope: NamedArgumentsScope.solution, scopeName: null, targetSymbol: null, minParameters: 0,
            literalArgumentsOnly: false, mode: SemanticReplaceMode.preview));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.Message, Does.Contain("minParameters"));
    }
}
