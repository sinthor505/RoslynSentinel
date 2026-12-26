using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.NamedArguments;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

// A bare scopeName that matches two files is refused with one retry per candidate. Each test takes the scopeName
// of every retry from the refusal and runs it, for each tool that names its path input scopeName.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class AmbiguousScopeNameRetryTests
{
    private const string BareName = "Order.cs";

    private const string SourceA = "namespace A;\r\n\r\npublic class Order\r\n{\r\n    public int Count { get; set; }\r\n\r\n    /// <summary>Reads <see cref=\"Count\"/>.</summary>\r\n    public void M(int first, int second) { }\r\n\r\n    public void Run() => M(1, 2);\r\n}\r\n";

    private static InMemoryWorkspace CreateWorkspace()
    {
        var workspace = InMemoryWorkspace.Create(("A/Order.cs", SourceA), ("B/Order.cs", SourceA.Replace("namespace A;", "namespace B;")));
        workspace.Manager.SolutionPath = workspace.PathOf("InMemory.sln");
        return workspace;
    }

    private static List<string> ScopeNameRetries(ResultError refused)
    {
        Assert.That(refused.ErrorCode, Is.EqualTo(FailureCode.Ambiguous), refused.Message);
        var fact = refused.Facts.OfType<AmbiguousPathHint>().Single();
        Assert.That(fact.RequestedName, Is.EqualTo(BareName));
        Assert.That(fact.CandidatePaths, Has.Count.EqualTo(2));
        return [.. fact.CandidatePaths];
    }

    [Test]
    public async Task NamedArguments_AmbiguousBareName_EachRetrySucceedsAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = new NamedArgumentsService(
            new NamedArgumentsEngine(workspace.Manager),
            RoslynSentinel.Tests.Support.Basic.TestEngines.ValidationEngine(workspace.Manager),
            workspace.Manager,
            NullLogger<NamedArgumentsService>.Instance,
            new ValidateAndApplyService(null));
        Task<object> CallAsync(string scopeName) => tools.NamedArgumentsTool(
            reason: "test message", scope: NamedArgumentsScope.file, scopeName: scopeName, targetSymbol: null, minParameters: null,
            literalArgumentsOnly: false, mode: SemanticReplaceMode.apply);

        var refused = await ServiceError.ExpectAsync(() => CallAsync(BareName));

        foreach (var scopeName in ScopeNameRetries(refused))
        {
            Assert.That(ServiceError.IsError(await CallAsync(scopeName)), Is.False);
        }

        Assert.That(workspace.ReadText("A/Order.cs"), Does.Contain("M(first: 1, second: 2)"));
        Assert.That(workspace.ReadText("B/Order.cs"), Does.Contain("M(first: 1, second: 2)"));
    }

    [Test]
    public async Task QualifyCrefs_AmbiguousBareName_EachRetrySucceedsAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = new QualifyCrefsService(
            RoslynSentinel.Tests.Support.Basic.TestEngines.ValidationEngine(workspace.Manager),
            workspace.Manager,
            NullLogger.Instance,
            new ValidateAndApplyService(null));
        Task<object> CallAsync(string scopeName) => tools.QualifyAsync(
            scope: ScopeLevel.file, scopeName: scopeName, containingType: null, dryRun: false, returnDiff: false,
            cancellationToken: CancellationToken.None);

        var refused = await ServiceError.ExpectAsync(() => CallAsync(BareName));

        foreach (var scopeName in ScopeNameRetries(refused))
        {
            Assert.That(ServiceError.IsError(await CallAsync(scopeName)), Is.False);
        }

        Assert.That(workspace.ReadText("A/Order.cs"), Does.Contain("cref=\"Order.Count\""));
        Assert.That(workspace.ReadText("B/Order.cs"), Does.Contain("cref=\"Order.Count\""));
    }

    [Test]
    public async Task GetDiagnostics_AmbiguousBareName_EachRetrySucceedsAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceBuildTest;
        Task<object> CallAsync(string scopeName) => tools.GetDiagnostics(reason: "test message", scope: ScopeLevel.file, scopeName: scopeName);

        var refused = await ServiceError.ExpectAsync(() => CallAsync(BareName));

        foreach (var scopeName in ScopeNameRetries(refused))
        {
            Assert.That(ServiceError.IsError(await CallAsync(scopeName)), Is.False);
        }
    }

    [Test]
    public async Task Build_FileScopeAmbiguousBareName_EachRetrySucceedsAsync()
    {
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceBuildTest;
        Task<object> CallAsync(string scopeName) => tools.Build(reason: "test message", level: BuildVerifyLevel.quickBuild, scope: ScopeLevel.file, scopeName: scopeName);

        var refused = await ServiceError.ExpectAsync(() => CallAsync(BareName));

        foreach (var scopeName in ScopeNameRetries(refused))
        {
            Assert.That(ServiceError.IsError(await CallAsync(scopeName)), Is.False);
        }
    }
}
