using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests;
using RoslynSentinel.Tests.Fakes;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Member(addMember) with two declarations in newMemberSource, against the edit-effect and undo contract: one write and one
/// changeId for the whole block; UndoChange restores the file byte for byte; each declaration records its own Added effect
/// on the ambient ToolCallContext; a refused or dry-run add records nothing; the undo marks both committed effects reverted.
/// The on-disk cases use a real PersistentWorkspaceManager so the blob stamps the change id (an InMemoryWorkspace cannot undo).
/// </summary>
[TestFixture]
[Category("RefactoringStructuralTools")]
public class MemberAddManyUndoTests
{
    private const string HolderPath = "ContosoOrders.Core/Mu/Holder.cs";

    private const string HolderSource = """
        namespace Mu;

        public class Holder
        {
            public int Seed() => 0;
        }
        """;

    private const string TwoMembers = "public int A() => 1;\n\npublic int B() => 2;";

    private PersistentWorkspaceManager _workspaceManager;
    private TestSolutionFixture? _fixture;

    // Deviation from EditEffectUndoTests: the on-disk workspace is opened per test by OpenOnDiskAsync instead of in SetUp,
    // because the effect-recording tests run on an InMemoryWorkspace and should not pay for a solution load.
    [SetUp]
    public void ResetContext()
    {
        OperationContext.Set(null);
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        _workspaceManager?.Dispose();
        _fixture?.Dispose();
        _fixture = null;
    }

    private async Task OpenOnDiskAsync()
    {
        _workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        _fixture = new TestSolutionFixture();
        await _fixture.AddFileToSolution(_workspaceManager, HolderPath, HolderSource, reloadSolution: false);
        await _workspaceManager.LoadSolutionAsync(_fixture.SolutionPath);
    }

    private string HolderFullPath => Path.Combine(_fixture!.SolutionDirectory, HolderPath);

    private WorkspaceFileEditService NewEditService() => new(
        _workspaceManager,
       Support.Basic.TestTools.Create<WorkspaceReadNavigationService>(_workspaceManager),
        NullLogger.Instance,
        Support.Basic.TestEngines.ValidationEngine(_workspaceManager),
        Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager),
editEffectIndexProvider: _workspaceManager.EditAttribution,
 editAttributionLedgerProvider: _workspaceManager.EditAttribution);

    private static OperationContext StartCall(string toolName)
    {
        var context = new OperationContext("agent-1", "coder", toolName, "emit an effect", 0) { SessionId = "session-1" };
        context.AssignOperationId("a76e9f1c");
        OperationContext.Set(context);
        return context;
    }

    [Test]
    public async Task AddTwoMembers_UndoChange_RestoresTheFileByteForByte()
    {
        await OpenOnDiskAsync();
        var before = await File.ReadAllBytesAsync(HolderFullPath);
        var impl =Support.Basic.TestTools.RefactoringStructuralService(_workspaceManager);

        var add = await impl.Member(
            reason: "add two methods in one call",
            filePath: HolderFullPath,
            operation: MemberAction.addMember,
            containerName: "Holder",
            newMemberSource: TwoMembers);

        Assert.That(ServiceError.IsError(add), Is.False);
        var summary = add as AppliedChangeSummary;
        Assert.That(summary?.ChangeId, Is.Not.Null.And.Not.Empty, "no changeId in the add result; serialized: " + JsonSerializer.Serialize(add));
        var changeId = summary!.ChangeId!;
        Assert.That(changeId, Is.Not.Empty);
        var added = await File.ReadAllTextAsync(HolderFullPath);
        Assert.That(added, Does.Contain("public int A() => 1;").And.Contain("public int B() => 2;"), "both members must be written before the undo");

        var undo = await NewEditService().UndoChange(new ToolCallReason("undo the two-member add"), changeId);

        Assert.That(ServiceError.IsError(undo), Is.False);
        Assert.That(await File.ReadAllBytesAsync(HolderFullPath), Is.EqualTo(before), "the undo restores the exact bytes, so both members are gone");
    }

    [Test]
    public async Task AddTwoMembers_RecordsTwoAddedEffectsNamedAfterTheContainer()
    {
        using var workspace = InMemoryWorkspace.Create((HolderPath, HolderSource));
        var impl =Support.Basic.TestTools.RefactoringStructuralService(workspace.Manager);
        var context = StartCall("Member");

        var result = await impl.Member(
            reason: "add two methods in one call",
            filePath: workspace.PathOf(HolderPath),
            operation: MemberAction.addMember,
            containerName: "Holder",
            newMemberSource: TwoMembers);

        Assert.That(ServiceError.IsError(result), Is.False);
        var index = workspace.Manager.EditAttribution.EditEffects;
        Assert.That(index.Count, Is.EqualTo(2), "one Added effect per declaration in the block");
        var effects = index.Find("A").Concat(index.Find("B")).ToList();
        Assert.That(effects, Has.Count.EqualTo(2));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(effects[0].Kind, Is.EqualTo(EditEffectKind.Added));
            Assert.That(effects[0].SimpleName, Is.EqualTo("A"));
            Assert.That(effects[0].SymbolDisplay, Is.EqualTo("Holder.A"));
            Assert.That(effects[1].Kind, Is.EqualTo(EditEffectKind.Added));
            Assert.That(effects[1].SimpleName, Is.EqualTo("B"));
            Assert.That(effects[1].SymbolDisplay, Is.EqualTo("Holder.B"));
        }
    }

    [Test]
    public async Task AddTwoMembers_SecondDeclarationFailsCompileGate_RecordsNothing()
    {
        using var workspace = InMemoryWorkspace.Create((HolderPath, HolderSource));
        var impl =Support.Basic.TestTools.RefactoringStructuralService(workspace.Manager);
        var context = StartCall("Member");

        var result = await ServiceError.ExpectAsync(() => impl.Member(
            reason: "add with an undefined type in the second declaration",
            filePath: workspace.PathOf(HolderPath),
            operation: MemberAction.addMember,
            containerName: "Holder",
            newMemberSource: "public int A() => 1;\n\npublic Missing M2() => null;"));

        Assert.That(context.TakePendingEffects(), Is.Empty, "a refused add records no effects");
        Assert.That(workspace.Manager.EditAttribution.EditEffects.Count, Is.EqualTo(0));
    }

    [Test]
    public async Task AddTwoMembers_DryRun_RecordsNothing()
    {
        using var workspace = InMemoryWorkspace.Create((HolderPath, HolderSource));
        var impl =Support.Basic.TestTools.RefactoringStructuralService(workspace.Manager);
        var context = StartCall("Member");

        var result = await impl.Member(
            reason: "dry run add of two methods",
            filePath: workspace.PathOf(HolderPath),
            operation: MemberAction.addMember,
            containerName: "Holder",
            newMemberSource: TwoMembers,
            dryRun: true);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(context.TakePendingEffects(), Is.Empty, "a dry run writes nothing, so it records nothing");
        Assert.That(workspace.Manager.EditAttribution.EditEffects.Count, Is.EqualTo(0));
    }

    [Test]
    public async Task AddTwoMembers_ThenUndo_MarksBothCommittedEffectsReverted()
    {
        await OpenOnDiskAsync();
        var context = new OperationContext("agent-a", "implementer", "Member", "add two methods", 0) { SessionId = "session-1" };
        context.AssignOperationId("a76e9f1c");
        OperationContext.Set(context);
        var impl =Support.Basic.TestTools.RefactoringStructuralService(_workspaceManager);

        var add = await impl.Member(
            reason: "add two methods in one call",
            filePath: HolderFullPath,
            operation: MemberAction.addMember,
            containerName: "Holder",
            newMemberSource: TwoMembers);

        Assert.That(ServiceError.IsError(add), Is.False);
        var summary = add as AppliedChangeSummary;
        Assert.That(summary?.ChangeId, Is.Not.Null.And.Not.Empty, "no changeId in the add result; serialized: " + JsonSerializer.Serialize(add));
        var changeId = summary!.ChangeId!;
        var index = _workspaceManager.EditAttribution.EditEffects;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(index.Find("A"), Has.Count.EqualTo(1), "the chokepoint committed the A effect with the write");
            Assert.That(index.Find("B"), Has.Count.EqualTo(1), "the chokepoint committed the B effect with the write");
            Assert.That(index.Find("A")[0].ChangeId, Is.EqualTo(changeId), "the blob write stamped A with the change id");
            Assert.That(index.Find("B")[0].ChangeId, Is.EqualTo(changeId), "the blob write stamped B with the change id");
        }

        var undo = await NewEditService().UndoChange(new ToolCallReason("undo the two-member add"), changeId);

        Assert.That(ServiceError.IsError(undo), Is.False);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(index.Find("A"), Is.Empty, "a reverted effect is excluded from lookups");
            Assert.That(index.Find("B"), Is.Empty, "a reverted effect is excluded from lookups");
            Assert.That(index.Count, Is.EqualTo(2), "both entries are kept, marked reverted");
        }
    }
}
