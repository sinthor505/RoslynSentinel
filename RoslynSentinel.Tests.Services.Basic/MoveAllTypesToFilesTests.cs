using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Services.Basic;

// MoveAllTypesToFiles tests split out of MoveTypeAndExtractTests (Advanced) so they run against the Basic core tools.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MoveAllTypesToFilesTests
{
    private static readonly string CrlfSimpleSource = Sources.Order.ReplaceLineEndings("\r\n");

    // --- MoveAllTypesToFiles (file scope) ---
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task MoveAllTypesToFiles_FileScope_EachTypeGetsOwnFile()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await tools.MoveAllTypesToFilesTool(reason: "test message", scope: ScopeLevel.file, target: workspace.PathOf("Order.cs"));
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("Status.cs"), Does.Contain("enum Status"));
        Assert.That(workspace.ReadText("IService.cs"), Does.Contain("interface IService"));
        Assert.That(workspace.ReadText("Order.cs"), Does.Not.Contain("enum Status"));
    }

    // --- MoveAllTypesToFiles (project scope) ---
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task MoveAllTypesToFilesInProject_ProjectScope_MovesStatusToOwnFile()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await tools.MoveAllTypesToFilesTool(reason: "test message", scope: ScopeLevel.project, target: "InMemoryProject");
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("Status.cs"), Does.Contain("enum Status"));
    }

    // --- MoveAllTypesToFiles (solution scope) ---
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task MoveAllTypesToFilesInSolution_SolutionScope_MovesStatusToOwnFile()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await tools.MoveAllTypesToFilesTool(reason: "test message", scope: ScopeLevel.solution);
        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("Status.cs"), Does.Contain("enum Status"));
    }

    // --- MoveAllTypesToFiles (file scope, solution-relative target) ---
    [TestCase("Models/Order.cs")]
    [TestCase("Models\\Order.cs")]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task MoveAllTypesToFiles_FileScope_SolutionRelativeTarget_MovesTypes(string target)
    {
        using var workspace = InMemoryWorkspace.Create(("Models/Order.cs", CrlfSimpleSource));
        workspace.Manager.SolutionPath = workspace.PathOf("InMemory.sln");
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await tools.MoveAllTypesToFilesTool(reason: "test message", scope: ScopeLevel.file, target: target);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(workspace.ReadText("Models/Status.cs"), Does.Contain("enum Status"));
        Assert.That(workspace.ReadText("Models/Order.cs"), Does.Not.Contain("enum Status"));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task MoveAllTypesToFiles_FileScope_WrongFolder_SuggestedPathIsAcceptedInRelativeForm()
    {
        using var workspace = InMemoryWorkspace.Create(("Models/Order.cs", CrlfSimpleSource));
        workspace.Manager.SolutionPath = workspace.PathOf("InMemory.sln");
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var miss = await ServiceError.ExpectAsync(() => tools.MoveAllTypesToFilesTool(reason: "test message", scope: ScopeLevel.file, target: "Wrong/Order.cs"));

        Assert.That(miss.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var suggested = miss.Facts.OfType<RoslynSentinel.Common.NotFound.FileNotFoundHint>()
            .Single(h => h.Key == RoslynSentinel.Common.NotFound.FileNotFoundHintKey.Candidate).Path!;
        var relative = Path.GetRelativePath(workspace.PathOf("."), suggested).Replace('\\', '/');

        var retry = await tools.MoveAllTypesToFilesTool(reason: "test message", scope: ScopeLevel.file, target: relative);

        Assert.That(ServiceError.IsError(retry), Is.False);
        Assert.That(workspace.ReadText("Models/Status.cs"), Does.Contain("enum Status"));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task MoveAllTypesToFiles_FileScope_AmbiguousBareName_EachRetrySetsTargetAndSucceeds()
    {
        const string first = "namespace A;\r\n\r\npublic class Order\r\n{\r\n}\r\n\r\npublic enum Status\r\n{\r\n    Open,\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("A/Order.cs", first), ("B/Order.cs", first.Replace("namespace A;", "namespace B;")));
        workspace.Manager.SolutionPath = workspace.PathOf("InMemory.sln");
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var refused = await ServiceError.ExpectAsync(() => tools.MoveAllTypesToFilesTool(reason: "test message", scope: ScopeLevel.file, target: "Order.cs"));

        Assert.That(refused.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var fact = refused.Facts.OfType<RoslynSentinel.Common.EngineHints.AmbiguousPathHint>().Single();
        Assert.That(fact.RequestedName, Is.EqualTo("Order.cs"));
        var retries = fact.CandidatePaths;
        Assert.That(retries, Has.Count.EqualTo(2));

        foreach (var target in retries)
        {
            var retry = await tools.MoveAllTypesToFilesTool(reason: "test message", scope: ScopeLevel.file, target: target);
            Assert.That(ServiceError.IsError(retry), Is.False);
        }

        Assert.That(workspace.ReadText("A/Status.cs"), Does.Contain("enum Status"));
        Assert.That(workspace.ReadText("B/Status.cs"), Does.Contain("enum Status"));
    }
}
