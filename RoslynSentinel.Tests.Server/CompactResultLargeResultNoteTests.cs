using System.Text;
using System.Text.Json;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The detached changedFiles of a real apply are named by the marshaller's largeResult pointer. Lives here because only a
/// process with the server assembly renders that pointer's GetLargeResult call (the other compact-result cases are
/// CompactResultDefaultTests in Tests.Services.Basic).
/// </summary>
[TestFixture]
[NonParallelizable]
[Category("RefactoringStructuralTools")]
public class CompactResultLargeResultNoteTests
{
    private const string FixtureRelativePath = "ContosoOrders.Core/CompactResultFixture.cs";

    // The hint catalog force-loads only Tools.*; GetLargeResult is declared by the server assembly.
    [OneTimeSetUp]
    public void LoadServerToolAssembly() => _ = typeof(LargeResultTools).Assembly;

    [SetUp]
    [TearDown]
    public void ResetContext() => OperationContext.Set(null);

    // About 150 lines: enough that echoing the whole file on a real apply would be the noise the default removes.
    private static readonly string FixtureSource = BuildFixtureSource();

    private static string BuildFixtureSource()
    {
        var sb = new StringBuilder();
        sb.Append("namespace ContosoOrders.Core;\n\npublic class CompactTarget\n{\n    public int Target() => 1;\n");
        for (var i = 0; i < 35; i++)
        {
            sb.Append($"\n    public int Filler{i}(int x)\n    {{\n        var y = x + {i};\n        return y * 2;\n    }}\n");
        }

        sb.Append("}\n");
        return sb.ToString();
    }

    private static RefactoringStructuralTools BuildTools(IWorkspaceManager workspaceManager)
    {
        return TestTools.RefactoringStructuralTools(workspaceManager);
    }

    private static Task<AppliedChangeSummary> AddVirtualAsync(
        RefactoringStructuralTools tools, InMemoryWorkspace workspace, bool dryRun = false, bool returnDiff = false) =>
        tools.ModifyModifierTool(
            reason: "test compact result default",
            filePath: workspace.PathOf(FixtureRelativePath),
            targetName: "Target",
            modifier: NonAccessibilityModifier.@virtual,
            action: AddRemoveAction.add,
            dryRun: dryRun,
            returnDiff: returnDiff);

    [Test]
    public async Task ModifyModifier_Applied_DetachesTheUpdatedTextAsChangedFilesAndNotePointsAtLargeResultAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var context = new OperationContext("agent-1", "implementer", "ModifyModifier", "test detach", 0);
        OperationContext.Set(context);

        var result = await AddVirtualAsync(tools, workspace);

        Assert.That(ServiceError.IsError(result), Is.False);
        var summary = result;
        Assert.That(summary.ChangedContent, Is.Null);
        var rows = context.ChangedFiles;
        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(rows[0].Path, Does.EndWith("CompactResultFixture.cs"));
        Assert.That(rows[0].Text, Does.Contain("public virtual int Target()"), "the detached text must be the updated file");
        Assert.That(JsonSerializer.Serialize(summary), Does.Not.Contain("public virtual int Target()"), "the file text is not in the serialized summary");
        Assert.That(summary.Facts, Is.EqualTo(new IEngineHint[] { new UndoChangeHint(summary.ChangeId!), new ReadTargetHint(summary.AffectedFiles.Single().ToString()) }));
        var pointer = await AppliedChangeSummaryLargeResultNoteTests.StorePointerAsync(summary);
        Assert.That(pointer.ResultId, Is.Not.Empty);
        Assert.That(pointer.Message, Does.Contain("successData.changedFiles"));
    }
}
