using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

// Tool-level tests for the grouped MoveFile refusal (plan Step 21, rows T21.1-T21.2). The grouping runs inside the compile gate's describer,
// which is in the service layer and refuses before any write, so these run on SeededContosoOrders (fake manager plus disk copies).
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("WholeFileWriteTools")]
public sealed class MoveFileSetErrorGroupTests
{
    private static WholeFileWriteService BuildTools(IWorkspaceManager manager, WorkspaceServiceSet workspaceTools)
    {
        var diffEngine = Support.Basic.TestEngines.DiffEngine();
        var validationEngine = Support.Basic.TestEngines.ValidationEngine(manager, diffEngine, NullLogger<ValidationEngine>.Instance);
        return Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(RoslynSentinel.Tests.Support.Basic.TestTools.ToolContainer(manager), manager, validationEngine, diffEngine, NullLogger<WholeFileWriteService>.Instance, Support.Basic.TestEngines.SymbolNavigationEngine(manager, NullLogger<SymbolNavigationEngine>.Instance));
    }

    private static WholeFileWriteService BuildTools(IWorkspaceManager manager) => BuildTools(manager,RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager));

    // Calls MoveFile with one list of pairs (a set of one is a single move).
    private static Task<NamespaceChangeView> MoveSetAsync(WholeFileWriteService tools, IEnumerable<(string Source, string Destination)> pairs, MoveFileNamespaceHandling handling, bool dryRun = false)
    {
        var moves = pairs.Select(pair => new FileMovePair { SourcePath = pair.Source, DestinationPath = pair.Destination }).ToList();
        return tools.MoveFileTool(reason: "test message", moves: moves, namespaceHandling: handling, dryRun: dryRun);
    }

    // The effects are recorded through ToolCallContext.Current, so a call context must be set before the MoveFile call.
    private static void StartMoveCall()
    {
        var context = new OperationContext("agent-1", "coder", "MoveFile", "move the set", 0) { SessionId = "session-1" };
        context.AssignOperationId("c3e5a7b9");
        OperationContext.Set(context);
    }

    private static void AssertValidationFailed(ResultError error)
    {
        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
    }

    // The error groups ride on StructuredDetail as one extra item after any EditImpactDetail items, so the list is found by type, not by index.
    private static IReadOnlyList<MoveSetErrorGroup> GroupsOf(ResultError error)
    {
        Assert.That(error.StructuredDetail, Is.Not.Null, "The refusal carries structured detail.");
        var lists = error.StructuredDetail!.OfType<IReadOnlyList<MoveSetErrorGroup>>().ToList();
        Assert.That(lists, Has.Count.EqualTo(1), "Exactly one error-group list is in the detail.");
        return lists[0];
    }

    // MessageTextSubject: the wording is under test - a file already in moves is never offered for adding.
    [Test]
    [Category("MessageTextSubject")]
    public async Task GateRefusal_GroupsErrorsBySetFile_Async()
    {
        using var seeded = SeededContosoOrders.Create(
            ("ContosoOrders.Tests/GroupA.cs", "namespace ContosoOrders.Tests;\r\n\r\npublic class GroupA\r\n{\r\n    public GroupB? Peer { get; set; }\r\n}\r\n"),
            ("ContosoOrders.Tests/GroupB.cs", "namespace ContosoOrders.Tests;\r\n\r\npublic class GroupB\r\n{\r\n}\r\n"));
        var aSource = seeded.PathOf("ContosoOrders.Tests/GroupA.cs");
        var aDestination = seeded.PathOf("ContosoOrders.Core/GroupSet/GroupA.cs");
        var manager = seeded.Manager;
        StartMoveCall();

        // Only GroupA moves; Core cannot see GroupB in Tests, so the destination file breaks.
        var result = await ServiceError.ExpectAsync(() => MoveSetAsync(BuildTools(manager), [(aSource, aDestination)], MoveFileNamespaceHandling.keep));

        AssertValidationFailed(result);
        var groups = GroupsOf(result);
        var destinationGroup = groups.SingleOrDefault(group => !group.OutsideSet && PathComparison.Comparer.Equals(group.FilePath, aDestination));
        Assert.That(destinationGroup, Is.Not.Null, "The errors bind to the destination of GroupA.cs, inside the set.");
        Assert.That(destinationGroup!.Diagnostics, Is.Not.Empty, "The set file's group lists its compile errors.");
        Assert.That(PathComparison.Comparer.Equals(destinationGroup.SourcePath, aSource), Is.True, "The group names the original source path.");
        // SIGNAL-GAP: the offered next step has no typed field. Every error is in a file already in moves, so adding files must not be offered.
        Assert.That(result.Message, Does.Not.Contain("add them to moves"));
        Assert.That(manager.WorkspaceVersion, Is.Zero, "Nothing was applied.");
    }

    // MessageTextSubject: the wording is under test - the refusal names the files to add to moves.
    [Test]
    [Category("MessageTextSubject")]
    public async Task GateRefusal_ErrorOutsideSet_GoesToOutsideGroupAsync()
    {
        using var seeded = SeededContosoOrders.Create(
            ("ContosoOrders.Tests/GroupHidden.cs", "namespace ContosoOrders.Tests;\r\n\r\ninternal class GroupHidden\r\n{\r\n    public int Value { get; set; }\r\n}\r\n"),
            ("ContosoOrders.Tests/GroupUser.cs", "namespace ContosoOrders.Tests;\r\n\r\npublic class GroupUser\r\n{\r\n    public GroupHidden? Item { get; set; }\r\n}\r\n"));
        var hiddenSource = seeded.PathOf("ContosoOrders.Tests/GroupHidden.cs");
        var hiddenDestination = seeded.PathOf("ContosoOrders.Core/GroupSet/GroupHidden.cs");
        var manager = seeded.Manager;
        StartMoveCall();

        // GroupHidden is internal; once it lives in Core, GroupUser (not in the set) cannot see it.
        var result = await ServiceError.ExpectAsync(() => MoveSetAsync(BuildTools(manager), [(hiddenSource, hiddenDestination)], MoveFileNamespaceHandling.keep));

        AssertValidationFailed(result);
        var groups = GroupsOf(result);
        var outsideGroup = groups.SingleOrDefault(group => group.OutsideSet);
        Assert.That(outsideGroup, Is.Not.Null, "The break in a non-set file is reported in the outside group.");
        Assert.That(outsideGroup!.Diagnostics, Is.Not.Empty, "The outside group lists its compile errors.");
        Assert.That(outsideGroup.SourcePath, Is.Null, "The outside group has no source path.");
        // SIGNAL-GAP: the files offered for moves have no typed field.
        Assert.That(result.Message, Does.Contain("GroupUser.cs"));
    }
}
