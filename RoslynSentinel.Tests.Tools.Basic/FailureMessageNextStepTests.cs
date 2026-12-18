using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Tools.Basic;

[TestFixture]
[Category("WorkspaceTools")]
public class FailureMessageNextStepTests
{
    private static WorkspaceTools BuildTools(IWorkspaceManager workspaceManager) =>
        TestTools.WorkspaceTools(workspaceManager);

    [Test]
    public async Task ListSolutionItems_UnknownKind_ListsValidValuesAndNextCallAsync()
    {
        using var workspace = InMemoryWorkspace.Create(("ContosoOrders.Core/Helper.cs", "namespace TestProj;\n\npublic static class Helper\n{\n}\n"));
        var workspaceTools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => workspaceTools.ListSolutionItemsTool(reason: "test message", (SolutionItemsKind)999));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Does.Contain("Valid values:").And.Contain("projects"));
        Assert.That(result.ErrorData.Message, Does.Contain("Next: ListSolutionItems("));
    }

    [Test]
    public async Task LoadSolution_TimeoutOutOfRange_NextStepNamesLoadSolutionAsync()
    {
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.LoadSolutionTool(reason: "test message", "ok.sln", timeoutSeconds: 0));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Does.Contain("Next: LoadSolution("));
    }

    [Test]
    public async Task LoadSolution_MissingFile_NextStepMatchesErrorCodeAsync()
    {
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        var workspaceTools = BuildTools(workspaceManager);
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "Missing.sln");

        var result = await TestCall.Run(() => workspaceTools.LoadSolutionTool(reason: "test message", missing));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound), result.ErrorData.Message);
        Assert.That(result.ErrorData.Message, Does.Contain("failed to load"));
        Assert.That(result.ErrorData.Message, Does.Contain("Next: ListWorkspaceSolutions("));
    }
}
