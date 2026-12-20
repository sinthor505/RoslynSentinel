using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
public class NamedLookupMissResourceTests
{
    private IWorkspaceManager _workspaceManager = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { ("Test.cs", "public class C { }") });
        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    [Test]
    public async Task DetectMemoryLeaksAsync_MissingFile_ThrowsNotFound()
    {
        var engine = new ResourceSafetyEngine(_workspaceManager);
        await Assert.ThrowsAsync<NotFoundException>(() => engine.DetectMemoryLeaksAsync(new FilePathWrapper("DoesNotExist.cs")));
    }

    [Test]
    public async Task FindFinalizerOnDisposableAsync_UnknownProject_ThrowsNotFound()
    {
        var engine = new ResourceSafetyEngine(_workspaceManager);
        await Assert.ThrowsAsync<NotFoundException>(() => engine.FindFinalizerOnDisposableAsync(projectName: "NoSuchProject"));
    }

    [Test]
    public async Task AnalyzeStackOverflowRisksAsync_MissingFile_ThrowsNotFound()
    {
        var engine = new StackOverflowEngine(_workspaceManager);
        await Assert.ThrowsAsync<NotFoundException>(() => engine.AnalyzeStackOverflowRisksAsync(new FilePathWrapper("DoesNotExist.cs")));
    }

    [Test]
    public async Task GeneratePathDrivenTestsAsync_MissingFile_ThrowsNotFound()
    {
        var engine = new PathDrivenTestEngine(_workspaceManager);
        await Assert.ThrowsAsync<NotFoundException>(() => engine.GeneratePathDrivenTestsAsync(new FilePathWrapper("DoesNotExist.cs"), "Foo"));
    }
}
