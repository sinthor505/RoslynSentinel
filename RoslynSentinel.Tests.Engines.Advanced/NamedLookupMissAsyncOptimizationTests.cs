using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("AsyncAnalysisEngine")]
internal class NamedLookupMissAsyncOptimizationTests
{
    [Test]
    public async Task FindMigrationCandidatesAsync_UnknownProject_ThrowsNotFound()
    {
        using var workspace = FakeWorkspaceManager.ReadWrite();
        workspace.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { ("Test.cs", "public class C { }") }));
        var engine = new AsyncOptimizationEngine(workspace);
        await Assert.ThrowsAsync<NotFoundException>(() => engine.FindMigrationCandidatesAsync(projectName: "NoSuchProject"));
    }

    [Test]
    public async Task RemoveMigrationCandidatesAsync_MissingFile_ThrowsNotFound()
    {
        using var workspace = FakeWorkspaceManager.ReadWrite();
        workspace.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { ("Test.cs", "public class C { }") }));
        var engine = new AsyncOptimizationEngine(workspace);
        await Assert.ThrowsAsync<NotFoundException>(() => engine.RemoveMigrationCandidatesAsync(filePath: "DoesNotExist.cs"));
    }

    [Test]
    public async Task ApplyCancellationTokenToFileAsync_MissingFile_ThrowsNotFound()
    {
        using var workspace = FakeWorkspaceManager.ReadWrite();
        workspace.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { ("Test.cs", "public class C { }") }));
        var engine = new AsyncOptimizationEngine(workspace);
        await Assert.ThrowsAsync<NotFoundException>(() => engine.ApplyCancellationTokenToFileAsync("DoesNotExist.cs"));
    }
}

[TestFixture]
[Category("AsyncAnalysisEngine")]
internal class NamedLookupMissAsyncBatchTests
{
    [Test]
    public async Task FindAllBridgeWrapperMethodsAsync_UnknownProject_ThrowsNotFound()
    {
        using var workspace = FakeWorkspaceManager.ReadWrite();
        workspace.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { ("Test.cs", "public class C { }") }));
        // FindAllBridgeWrapperMethodsAsync only uses the workspace before the lookup throws, so the other collaborators are not needed here.
        var engine = new AsyncBatchEngine(workspace, new AsyncOptimizationEngine(workspace), null!, null!, null!, null!);
        await Assert.ThrowsAsync<NotFoundException>(() => engine.FindAllBridgeWrapperMethodsAsync(projectName: "NoSuchProject"));
    }
}
