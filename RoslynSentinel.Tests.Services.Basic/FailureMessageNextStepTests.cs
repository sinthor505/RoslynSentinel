using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Services.Core.WorkspaceManagement;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;
using RoslynSentinel.Common.ErrorVocabulary;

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

        var result = await ServiceError.ExpectAsync(() => workspaceTools.WorkspaceManagement.ListSolutionItems(reason: "test message", kind: (SolutionItemsKind)999));

        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.Message, Does.Contain("Valid values:").And.Contain("projects"));
        Assert.That(result.Facts, Has.Some.TypeOf<SolutionItemsHint>());
    }

    [Test]
    public async Task LoadSolution_TimeoutOutOfRange_NextStepNamesLoadSolutionAsync()
    {
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        var workspaceTools = BuildTools(workspaceManager);

        var result = await ServiceError.ExpectAsync(() => workspaceTools.WorkspaceManagement.LoadSolution(reason: "test message", solutionPath: "ok.sln", timeoutSeconds: 0));

        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        var retry = result.Facts.OfType<RetryInputsHint>().Single();
        Assert.That(retry.Set["timeoutSeconds"], Is.EqualTo("30"));
        Assert.That(retry.Remove, Is.Empty);
    }

    [Test]
    public async Task LoadSolution_MissingFile_NextStepMatchesErrorCodeAsync()
    {
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        var workspaceTools = BuildTools(workspaceManager);
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "Missing.sln");

        var result = await ServiceError.ExpectAsync(() => workspaceTools.WorkspaceManagement.LoadSolution(reason: "test message", solutionPath: missing));

        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.NotFound), result.Message);
        Assert.That(result.Message, Does.Contain("failed to load"));
        Assert.That(result.Facts, Has.Some.TypeOf<SolutionSearchHint>());
    }

    [Test]
    public async Task LoadSolution_OtherSolutionLoadedAndNewOneBroken_OffersNoReloadOfTheBrokenFileAsync()
    {
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        workspaceManager.LoadException = new SolutionLoadFailedException("Solution 'Broken.sln' failed to load: no projects were found.");
        var directory = Directory.CreateTempSubdirectory("loadfailedother").FullName;
        var broken = Path.Combine(directory, "Broken.sln");
        await File.WriteAllTextAsync(broken, "this is not a solution file");
        workspaceManager.SolutionPath = Path.Combine(directory, "Loaded.sln");
        workspaceManager.LoadStatusOverride = SolutionLoadStatus.Loaded;
        var workspaceTools = BuildTools(workspaceManager);
        try
        {
            var result = await ServiceError.ExpectAsync(() => workspaceTools.WorkspaceManagement.LoadSolution(reason: "test message", solutionPath: broken));

            Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.LoadFailed), result.Message);
            Assert.That(result.Facts.OfType<WorkspaceReloadHint>(), Is.Empty);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task LoadSolution_ExistingFileThatCannotOpen_IsLoadFailedAsync()
    {
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        workspaceManager.LoadException = new SolutionLoadFailedException("Solution 'Broken.sln' failed to load: no projects were found.");
        var workspaceTools = BuildTools(workspaceManager);
        var directory = Directory.CreateTempSubdirectory("loadfailed").FullName;
        var broken = Path.Combine(directory, "Broken.sln");
        await File.WriteAllTextAsync(broken, "this is not a solution file");
        try
        {
            var result = await ServiceError.ExpectAsync(() => workspaceTools.WorkspaceManagement.LoadSolution(reason: "test message", solutionPath: broken));

            Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.LoadFailed), result.Message);
            Assert.That(result.Facts, Has.Some.TypeOf<WorkspaceReloadHint>());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
