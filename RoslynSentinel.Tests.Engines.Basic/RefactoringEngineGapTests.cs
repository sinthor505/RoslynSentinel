// Battery #25 -> Gap Coverage: 40 untested engine methods across 14 engines
// Each group covers the specific methods that had zero test references.
// All tests use in-memory AdhocWorkspace via TestSolutionBuilder (no MSBuild/project loading).
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;

using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
[Category("BasicRefactoringEngine")] // sentinel:auto-category
public class RefactoringEngineGapTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private BasicRefactoringEngine _basicRefactoringEngine = null!;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _basicRefactoringEngine = Support.Basic.TestTools.Create<BasicRefactoringEngine>(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }

    [Test]
    public async Task ConvertIndexerToMethodAsync_SimpleIndexer_ReturnsNonNull()
    {
        var source = @"
public class Cache {
    private string[] _data = new string[10];
    public string this[int key] => _data[key];
}";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Cache.cs", source)]);
        _workspaceManager.SetTestSolution(solution);
        var result = await _basicRefactoringEngine.ConvertIndexerToMethodAsync("Cache.cs");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified)); Assert.That(result.UpdatedText, Does.Contain("Get("));
    }

    [Test]
    public async Task ConvertIndexerToMethodAsync_MissingFile_ThrowsNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Other.cs", "public class X {}")]);
        _workspaceManager.SetTestSolution(solution);
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _basicRefactoringEngine.ConvertIndexerToMethodAsync("NoFile.cs"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }
}
