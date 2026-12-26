using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// An applied MemberTool add must return line changes, not the whole file back as changedContent
/// (docs/current/plans/closed/plan_mutating_and_test_tool_result_noise.md, Step 2). Dry runs and autoStage=false results
/// still carry the content: nothing was written, so the content is the result.
/// Runs on an InMemoryWorkspace, which has no solution root: the offloaded content file cannot be written there, so
/// the response carries no large-result handle by design (fail-closed) and that is not asserted.
/// NonParallelizable: another fixture flips the process-wide ChangedContentOptions.InlineOnApply, which these
/// assertions depend on.
/// </summary>
[TestFixture]
[NonParallelizable]
[Category("RefactoringStructuralTools")] // sentinel:auto-category
public class MemberAddResultSizeTests
{
    private const string FixtureRelativePath = "ContosoOrders.Core/MemberAddResultSizeFixture.cs";

    // About 200 lines so that a whole-file echo would be obviously large.
    private static readonly string FixtureSource = BuildFixtureSource();

    private static string BuildFixtureSource()
    {
        var sb = new StringBuilder();
        sb.Append("namespace ContosoOrders.Core;\n\npublic class MemberAddTarget\n{\n    public int Existing() => 1;\n");
        for (var i = 0; i < 45; i++)
        {
            sb.Append($"\n    public int Filler{i}(int x)\n    {{\n        var y = x + {i};\n        return y * 2;\n    }}\n");
        }

        sb.Append("}\n");
        return sb.ToString();
    }

    private static RefactoringStructuralService BuildTools(IWorkspaceManager workspaceManager)
    {
        return RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspaceManager);
    }

    private static Task<object> AddMemberAsync(
        RefactoringStructuralService tools, InMemoryWorkspace workspace, bool dryRun = false) =>
        tools.Member(
            reason: "test add member result size",
            filePath: workspace.PathOf(FixtureRelativePath),
            operation: MemberAction.addMember,
            containerName: "MemberAddTarget",
            newMemberSource: "public int Added() => 42;",
            autoStage: true, dryRun: dryRun);

    private static Task<object> AddTopLevelTypeAsync(
        RefactoringStructuralService tools, InMemoryWorkspace workspace, bool dryRun = false) =>
        tools.Member(
            reason: "test add top level type result size",
            filePath: workspace.PathOf(FixtureRelativePath),
            operation: MemberAction.addTopLevelType,
            newMemberSource: "public class AddedTopLevelType\n{\n    public int Value => 7;\n}",
            autoStage: true, dryRun: dryRun);

    [Test]
    public async Task Member_AddMember_AppliedResultDoesNotEchoWholeFileAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);

        var result = await AddMemberAsync(tools, workspace);

        Assert.That(ServiceError.IsError(result), Is.False);
        var summary = (AppliedChangeSummary)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(summary.DryRun, Is.False);
            Assert.That(summary.ChangedContent, Is.Null, "an applied add must not echo the whole file");
            Assert.That(summary.LineChanges, Is.Not.Null.And.Not.Empty);
            Assert.That(summary.Facts, Does.Contain(new ReadTargetHint(summary.AffectedFiles.Single().ToString())));
        }
        Assert.That(workspace.ReadText(FixtureRelativePath), Does.Contain("public int Added() => 42;"), "the add must have landed");
    }

    [Test]
    public async Task Member_AddMember_DryRunReturnsDiffNotChangedContentAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await AddMemberAsync(tools, workspace, dryRun: true);

        Assert.That(ServiceError.IsError(result), Is.False);
        var summary = (AppliedChangeSummary)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(summary.DryRun, Is.True);
            Assert.That(summary.ChangedContent, Is.Null, "a dry run must not echo the whole file");
            Assert.That(summary.Diff, Is.Not.Null.And.Not.Empty);
        }
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "a dry run must not write");
    }

    [Test]
    public async Task Member_AddTopLevelType_AppliedResultDoesNotEchoWholeFileAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);

        var result = await AddTopLevelTypeAsync(tools, workspace);

        Assert.That(ServiceError.IsError(result), Is.False);
        var summary = (AppliedChangeSummary)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(summary.DryRun, Is.False);
            Assert.That(summary.ChangedContent, Is.Null, "an applied addTopLevelType must not echo the whole file");
            Assert.That(summary.LineChanges, Is.Not.Null.And.Not.Empty);
            Assert.That(summary.Facts, Does.Contain(new ReadTargetHint(summary.AffectedFiles.Single().ToString())));
        }
        Assert.That(workspace.ReadText(FixtureRelativePath), Does.Contain("class AddedTopLevelType"), "the type must have landed");
    }
}
