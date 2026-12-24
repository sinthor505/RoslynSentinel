using Microsoft.Extensions.Logging.Abstractions;


using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

// Step 5e slice 6 (inventory C5a): a relative solution path that resolves under none of the candidate directories
// reports the paths it tried as the fact, and names LoadSolution's own parameters as options, not as an order.
[TestFixture]
[Category("WorkspaceTools")]
public class SolutionPathMissTests
{
    [Test]
    public async Task LoadSolution_RelativePathUnderNoCandidateDirectory_ListsTriedPathsAndNamesOptionsAsync()
    {
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        var workspaceTools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspaceManager);

        var result = await TestCall.Run(() => workspaceTools.WorkspaceManagement.LoadSolution(reason: "relative path miss", solutionPath: "NoSuchFolder/Missing.sln"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData.Message;
        Assert.That(message, Does.Contain("Could not resolve relative solution path 'NoSuchFolder/Missing.sln'."));
        Assert.That(message, Does.Contain("Tried: ").And.Contain("Missing.sln"));
        Assert.That(result.ErrorData.Facts.OfType<SolutionSearchHint>().Single().WorkspacePath, Is.Not.Null.And.Not.Empty);
        Assert.That(message, Does.Not.Contain("Pass an absolute path"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(message, Does.Not.Contain("tell the user"));
    }
}
