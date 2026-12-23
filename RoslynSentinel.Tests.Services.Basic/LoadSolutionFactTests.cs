// LoadSolution and its write refusal report typed facts and family exceptions; no dotnet process and no disk load.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Basic.ProjectAdmin;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
public class LoadSolutionFactTests
{
    private string _directory = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(ScratchRoot.Resolve(), "LoadSolutionFactTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Test]
    public async Task AlreadyLoaded_ReloadHintCarriesSolutionPath()
    {
        using var workspace = InMemoryWorkspace.Create(("A.cs", "public class A { }"));
        var solutionPath = Path.Combine(_directory, "Loaded.slnx");
        workspace.Manager.SolutionPath = solutionPath;

        var result = (LoadSolutionResult)await CreateService(workspace.Manager)
            .LoadSolution(new ToolCallReason("load the loaded solution again"), solutionPath);

        Assert.That(result.Facts, Is.EqualTo(new[] { new WorkspaceReloadHint(solutionPath) }));
    }

    [Test]
    public async Task FailuresMapToFamily()
    {
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        var service = CreateService(workspaceManager);
        // The fake has no disk load, so an existing solution file fails with an unexpected exception.
        var existing = Path.Combine(_directory, "Existing.slnx");
        File.WriteAllText(existing, "<Solution />");
        var missing = Path.Combine(_directory, "Missing.slnx");

        var unexpected = await Assert.ThrowsAsync<OperationBlockedException>(
            () => service.LoadSolution(new ToolCallReason("load fails unexpectedly"), existing));
        var notFound = await Assert.ThrowsAsync<NotFoundException>(
            () => service.LoadSolution(new ToolCallReason("load a missing file"), missing));

        Assert.That(unexpected!.ErrorCode, Is.EqualTo(FailureCode.Exception));
        Assert.That(unexpected.Facts, Is.EqualTo(new[] { new WorkspaceReloadHint(existing) }));
        Assert.That(notFound!.Facts, Is.EqualTo(new[] { new SolutionSearchHint(_directory) }));
    }

    [Test]
    public async Task WriteRefusalMapsToEditRefusedWithItsFacts()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Tracked.cs", "public class Tracked { }"),
            ("Target.cs", "public class Target { private void Unused() { } }"));
        var opened = workspace.Manager.OperationLedger.TryOpen(
            "MoveMember",
            [
                new CallSiteLedgerEntry
                {
                    EntryId = "entry-1",
                    FilePath = workspace.PathOf("Tracked.cs"),
                    Line = 1,
                    BrokenExpression = "a.Foo()",
                    OldStaticType = "A",
                    Status = CallSiteStatus.Ambiguous,
                }
            ],
            out var rejectionReason,
            openingChangeId: "move-change-id");
        Assert.That(opened, Is.True, rejectionReason);

        var refused = await Assert.ThrowsAsync<EditRefusedException>(
            () => Support.Basic.TestTools.CoreRefactoringService(workspace.Manager).DeleteUnusedSymbol(new ToolCallReason("delete while the ledger is open"), workspace.PathOf("Target.cs"), symbolName: "Unused"));

        Assert.That(refused!.ErrorCode, Is.EqualTo(FailureCode.ScopedLedgerBlocked));
        Assert.That(refused.Facts.OfType<LedgerHint>().Select(f => f.Key), Is.EqualTo(new[] { LedgerHintKey.List }));
    }

    private static WorkspaceProjectManagementService CreateService(FakeWorkspaceManager workspaceManager)
    {
        var provider = Support.Basic.TestTools.ToolContainer(workspaceManager);
        return new WorkspaceProjectManagementService(
            workspaceManager, provider.GetRequiredService<StructuralRefinementEngine>(), NullLogger<WorkspaceProjectManagementService>.Instance, provider.GetRequiredService<ProjectSetupEngine>(), SolutionRestore.NoOpRestoreForTests);
    }
}
