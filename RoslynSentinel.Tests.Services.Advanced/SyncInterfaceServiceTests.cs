using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Advanced.Refactoring;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Support.Basic;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Advanced;

[TestFixture]
[Category("StructuralRefactoringEngine")] // sentinel:auto-category
public class SyncInterfaceServiceTests
{
    private IWorkspaceManager _workspaceManager;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        // Load a minimal solution so the engine reaches the "file/class not found" return path
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Stub.cs", "public interface IFoo { } public class Foo : IFoo { }")]);
        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    public async Task SyncInterfaceToImplementation_Tool_FileNotInWorkspace_ReturnsNotFoundError()
    {
        var service = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<AdvancedRefactoringService>(_workspaceManager);
        var result = await ServiceError.ExpectAsync(() => service.SyncInterfaceTool(reason: "test message", "nonexistent.cs", "IGhost", SyncInterfaceAction.sync, "Ghost"));
        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }
}
