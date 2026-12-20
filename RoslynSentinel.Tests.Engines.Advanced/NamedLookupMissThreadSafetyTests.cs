// Named-lookup miss tests for ThreadSafetyEngine: a caller-named file or project that
// does not exist throws NotFoundException instead of returning an empty list.
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("ThreadSafetyEngine")]
public class NamedLookupMissThreadSafetyTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private ThreadSafetyEngine _engine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Advanced.TestEnginesAdvanced.ThreadSafetyEngine(_workspaceManager);
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", "public class C { }")]));
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    [Test]
    public async Task FindCasLoopWithoutBackoffAsync_MissingFile_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _engine.FindCasLoopWithoutBackoffAsync(filePath: "DoesNotExist.cs"));
    }

    [Test]
    public async Task FindUnsafeLazyInitAsync_UnknownProject_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _engine.FindUnsafeLazyInitAsync(projectName: "NoSuchProject"));
    }

    [Test]
    public async Task FindCasLoopWithoutBackoffAsync_UnknownProject_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _engine.FindCasLoopWithoutBackoffAsync(projectName: "NoSuchProject"));
    }

    [Test]
    public async Task FindDoubleCheckedLockingAsync_UnknownProject_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _engine.FindDoubleCheckedLockingAsync(projectName: "NoSuchProject"));
    }

    [Test]
    public async Task FindCheckThenActOnDictionaryAsync_UnknownProject_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _engine.FindCheckThenActOnDictionaryAsync(projectName: "NoSuchProject"));
    }
}
