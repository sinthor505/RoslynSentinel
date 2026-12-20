using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("AsyncAnalysisEngine")]
internal class NamedLookupMissAsyncSafetyTests
{
    [Test]
    public async Task DetectAsyncVoidMethods_MissingFile_ThrowsNotFound()
    {
        using var workspace = FakeWorkspaceManager.ReadWrite();
        workspace.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { ("Test.cs", "public class C { }") }));
        var engine = new AsyncAnalysisEngine(workspace);
        await Assert.ThrowsAsync<NotFoundException>(() => engine.DetectAsyncVoidMethodsAsync("DoesNotExist.cs"));
    }

    [Test]
    public async Task FindUnawaitedFireAndForget_MissingFile_ThrowsNotFound()
    {
        using var workspace = FakeWorkspaceManager.ReadWrite();
        workspace.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { ("Test.cs", "public class C { }") }));
        var engine = new AsyncAnalysisEngine(workspace);
        await Assert.ThrowsAsync<NotFoundException>(() => engine.FindUnawaitedFireAndForgetAsync("DoesNotExist.cs"));
    }
}
