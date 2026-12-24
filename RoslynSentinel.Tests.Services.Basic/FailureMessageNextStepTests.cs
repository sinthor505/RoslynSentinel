using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Services.Core.WorkspaceManagement;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("WorkspaceTools")]
public class FailureMessageNextStepTests
{
    private static WorkspaceServiceSet BuildTools(IWorkspaceManager workspaceManager) =>
        RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspaceManager);

    [Test]
    public async Task ListSolutionItems_UnknownKind_ListsValidValuesAndNextCallAsync()
    {
        using var workspace = InMemoryWorkspace.Create(("ContosoOrders.Core/Helper.cs", "namespace TestProj;\n\npublic static class Helper\n{\n}\n"));
        var workspaceTools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceManagement.ListSolutionItems(reason: "test message", kind: (SolutionItemsKind)999));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Message, Does.Contain("Valid values:").And.Contain("projects"));
        Assert.That(result.ErrorData.Facts, Has.Some.TypeOf<SolutionItemsHint>());
    }

    [Test]
    public async Task LoadSolution_TimeoutOutOfRange_NextStepNamesLoadSolutionAsync()
    {
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        var workspaceTools = BuildTools(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceManagement.LoadSolution(reason: "test message", solutionPath: "ok.sln", timeoutSeconds: 0));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        var retry = result.ErrorData.Facts.OfType<RetryInputsHint>().Single();
        Assert.That(retry.Set["timeoutSeconds"], Is.EqualTo("30"));
        Assert.That(retry.Remove, Is.Empty);
    }

    [Test]
    public async Task LoadSolution_MissingFile_NextStepMatchesErrorCodeAsync()
    {
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        var workspaceTools = BuildTools(workspaceManager);
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "Missing.sln");

        var result = await TestCall.Run(() => workspaceTools.WorkspaceManagement.LoadSolution(reason: "test message", solutionPath: missing));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound), result.ErrorData.Message);
        Assert.That(result.ErrorData.Message, Does.Contain("failed to load"));
        Assert.That(result.ErrorData.Facts, Has.Some.TypeOf<SolutionSearchHint>());
    }
}
