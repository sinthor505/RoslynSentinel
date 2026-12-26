using Microsoft.Extensions.Logging.Abstractions;

#pragma warning disable CS8618
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic.SmallRefactors;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Pins the <c>ErrorCode</c> of <c>MsToolAugmentEngine</c> failures that public input can reach.
/// One test per distinct code. <c>Exception</c> (internal faults) and <c>EolChangeRefused</c> (needs a
/// write refusal) are not reachable from public input and are not pinned here.
/// </summary>
[TestFixture]
[Category("MsToolAugmentEngine")] // sentinel:auto-category
public class MsToolAugmentErrorCodeTests
{
    private FakeWorkspaceManager _workspaceManager;
    private MsToolAugmentEngine _engine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestEngines.MsToolAugmentEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }

    private void SetSource(string source, string fileName = "Entity.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    public async Task ExtractMethodSafe_MissingMethodName_ThrowsNotFound()
    {
        SetSource("public class Entity\n{\n    public void Run() { int a = 1; }\n}\n");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.ExtractMethodSafeAsync("Entity.cs", "Extracted", "Missing", extractEntireBody: true));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.MissingTargetName, Is.EqualTo("Missing"));
    }

    [Test]
    public async Task ExtractMethodSafe_EmptyBody_ThrowsTargetIneligible()
    {
        SetSource("public class Entity\n{\n    public void Noop() { }\n}\n");

        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () => await _engine.ExtractMethodSafeAsync("Entity.cs", "Extracted", "Noop", extractEntireBody: true));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }

    [Test]
    public async Task ExtractMethodSafe_OverloadedMethodName_ThrowsAmbiguous()
    {
        SetSource("public class Entity\n{\n    public void Run() { int a = 1; }\n    public void Run(int x) { int b = 2; }\n}\n");

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () => await _engine.ExtractMethodSafeAsync("Entity.cs", "Extracted", "Run", extractEntireBody: true));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
    }
}
