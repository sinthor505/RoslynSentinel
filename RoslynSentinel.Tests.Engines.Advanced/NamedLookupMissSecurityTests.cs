using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
public class NamedLookupMissSecurityTests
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
    public async Task AnalyzeSecurityAsync_MissingFile_ThrowsNotFound()
    {
        var engine = new SecurityEngine(_workspaceManager);
        await Assert.ThrowsAsync<NotFoundException>(() => engine.AnalyzeSecurityAsync("DoesNotExist.cs"));
    }

    [Test]
    public async Task FindNullDereferenceChainAsync_MissingFile_ThrowsNotFound()
    {
        var engine = new SecurityAndSafetyEngine(_workspaceManager);
        await Assert.ThrowsAsync<NotFoundException>(() => engine.FindNullDereferenceChainAsync("DoesNotExist.cs"));
    }

    [Test]
    public async Task FindHardcodedPathsAsync_UnknownProject_ThrowsNotFound()
    {
        var engine = new SecurityEngine(_workspaceManager);
        await Assert.ThrowsAsync<NotFoundException>(() => engine.FindHardcodedPathsAsync(projectName: "NoSuchProject"));
    }
}
