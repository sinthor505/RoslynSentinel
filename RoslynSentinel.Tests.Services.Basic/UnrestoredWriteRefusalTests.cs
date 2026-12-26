using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Rename;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Services.Basic.Snippets;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Services.Core.WorkspaceManagement;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Every write that rewrites uses found by a reference search, or removes code because none were found, refuses while a
/// project of the loaded solution is unrestored, for a dry run too. A real workspace over the ContosoOrders fixture copy,
/// which has no obj/, so every project of it counts as unrestored until a (faked) restore has run. The real load is
/// needed: the check reads the project files of the loaded solution. The Advanced tools have their own fixture in
/// RoslynSentinel.Tests.Services.Advanced.
/// </summary>
[TestFixture]
public class UnrestoredWriteRefusalTests
{
    private const string ShelfPath = "ContosoOrders.Core/Gate/Shelf.cs";
    private const string CallerPath = "ContosoOrders.Core/Gate/Caller.cs";
    private const string MovedShelfPath = "ContosoOrders.Core/Other/Shelf.cs";
    private const string ProjectName = "ContosoOrders.Core";
    private const string StockId = "M:Gate.Shelf.Stock(System.Int32,System.Int32)";

    private const string ShelfSource =
        "namespace Gate;\r\n\r\npublic class Shelf\r\n{\r\n    public int Stock(int first, int second) => first - second;\r\n\r\n    public int Use<TItem>(TItem item)\r\n    {\r\n        var total = Stock(2, 1);\r\n        System.Func<int, int> twice = value => value * 2;\r\n        return twice(total);\r\n    }\r\n}\r\n";

    private const string CallerSource =
        "namespace Gate;\r\n\r\npublic class Caller\r\n{\r\n    public int Call(Shelf shelf) => shelf.Stock(3, 4);\r\n}\r\n";

    private PersistentWorkspaceManager _workspaceManager = null!;
    private TestSolutionFixture _fixture = null!;

    [SetUp]
    public async Task Setup()
    {
        _workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        _fixture = new TestSolutionFixture();
        await _fixture.AddFileToSolution(_workspaceManager, ShelfPath, ShelfSource, reloadSolution: false);
        await _fixture.AddFileToSolution(_workspaceManager, CallerPath, CallerSource, reloadSolution: false);
        await _workspaceManager.LoadSolutionAsync(_fixture.SolutionPath);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager.Dispose();
        _fixture.Dispose();
    }

    private string ShelfFile => Path.Combine(_fixture.SolutionDirectory, ShelfPath);

    private Task<object> Rename(bool dryRun) =>
        Support.Basic.TestTools.RefactoringSignatureService(_workspaceManager).RenameSymbol("rename the stock method", ProjectName, StockId, "Count", dryRun: dryRun);

    private Task<object> RenameBySnippet(string contextSnippet, string symbolName) =>
        Support.Basic.TestTools.RefactoringSignatureService(_workspaceManager).RenameSymbol(
            "rename a name by snippet", null, null, "renamed", filePath: ShelfFile, contextSnippet: contextSnippet, symbolName: symbolName);

    private async Task<object> SwapParameters(bool dryRun) =>
        await Support.Basic.TestTools.CoreRefactoringService(_workspaceManager).ChangeSignatureTool(
            "swap the parameters", ShelfFile, "Stock",
            [new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(OriginalIndex: 0)], dryRun: dryRun);

    private async Task<object> MoveShelfFile(MoveFileNamespaceHandling namespaceHandling) =>
        await Support.Basic.TestTools.WholeFileWriteService(_workspaceManager).MoveFileTool(
            "move the shelf file",
            [new FileMovePair { SourcePath = ShelfFile, DestinationPath = Path.Combine(_fixture.SolutionDirectory, MovedShelfPath) }],
            namespaceHandling);

    private Task<ReplaceSnippetResult> Replace(string oldContent, string newContent) =>
        WorkspaceServiceSet.Create(_workspaceManager).WorkspaceFileEdit.ReplaceSnippet(
            reason: "edit the shelf text", action: ProposedChangeAction.apply, filePath: ShelfFile, oldContent: oldContent, newContent: newContent);

    private async Task<object> Operation(string operation, bool dryRun)
    {
        var core = Support.Basic.TestTools.CoreRefactoringService(_workspaceManager);
        var signature = Support.Basic.TestTools.RefactoringSignatureService(_workspaceManager);
        var structural = Support.Basic.TestTools.RefactoringStructuralService(_workspaceManager);
        return operation switch
        {
            "RenameSymbol" => await Rename(dryRun),
            "RenameSymbol method parameter" => await RenameBySnippet("public int Stock(int first, int second)", "first"),
            "ChangeSignature" => await SwapParameters(dryRun),
            "MoveMember" => await core.MoveMemberTool("move the stock method", ShelfFile, "Shelf", ["Stock"], "Bin", dryRun: dryRun),
            "RetargetForwarderCallers" => await core.RetargetForwarderCallersTool("retarget the callers", ShelfFile, "Shelf", dryRun: dryRun),
            "ChangeNamespace" => await core.ChangeNamespaceTool("change the namespace", ShelfFile, "Gate.Moved", dryRun: dryRun),
            "DeleteUnusedSymbol" => await core.DeleteUnusedSymbol("delete the unused method", ShelfFile, symbolName: "Use"),
            "MethodSignature remove" => await signature.MethodSignature("remove a parameter", ShelfFile, MethodParameterAction.remove, "Stock", "second", dryRun: dryRun),
            "MethodSignature removeParams" => await signature.MethodSignature("remove the params modifier", ShelfFile, MethodParameterAction.removeParams, "Stock", dryRun: dryRun),
            "ConstructorParameter remove" => await signature.ConstructorParameter("remove a constructor parameter", ShelfFile, AddRemoveViewAction.remove, "Shelf", "stock", dryRun: dryRun),
            "Member remove" => await structural.Member("remove one member", ShelfFile, MemberAction.remove, memberName: "Use", dryRun: dryRun),
            "Member remove set" => await structural.Member("remove several members", ShelfFile, MemberAction.remove, memberNames: ["Use", "Stock"], dryRun: dryRun),
            "ModifyModifier add static" => await structural.ModifyModifier("make the method static", ShelfFile, "Stock", NonAccessibilityModifier.@static, AddRemoveAction.add, dryRun: dryRun),
            "MoveFile update" => await MoveShelfFile(MoveFileNamespaceHandling.update),
            "MoveFile copyAndObsolete" => await MoveShelfFile(MoveFileNamespaceHandling.copyAndObsolete),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "unknown operation"),
        };
    }

    private Dictionary<string, string> ReadSources() =>
        Directory.EnumerateFiles(_fixture.SolutionDirectory, "*.cs", SearchOption.AllDirectories)
            .ToDictionary(path => path, File.ReadAllText);

    private Task LoadWithRestoreAsync(Func<string, TimeSpan, CancellationToken, Task<SolutionRestoreResult>> restore) =>
        new WorkspaceManagementService(_workspaceManager, NullLogger<WorkspaceManagementService>.Instance, restore, backgroundReloadSource: _workspaceManager.LoadTracking)
            .LoadSolution(new ToolCallReason("reload with a faked restore"), _fixture.SolutionPath, forceReload: true, timeoutSeconds: 120);

    private static Task<SolutionRestoreResult> Succeeds(string path, TimeSpan timeout, CancellationToken token) =>
        Task.FromResult(new SolutionRestoreResult(true, true, false, 0, "", TimeSpan.FromSeconds(1)));

    private static Task<SolutionRestoreResult> Fails(string path, TimeSpan timeout, CancellationToken token) =>
        Task.FromResult(new SolutionRestoreResult(false, true, false, 1, "error NU1101: Unable to find package Foo", TimeSpan.FromSeconds(1)));

    private async Task AssertRefusedAndNothingWrittenAsync(Func<Task> call)
    {
        var before = ReadSources();

        // SIGNAL-GAP: the unrestored project names and the failed restore's error are only in the message text.
        var refusal = await Assert.ThrowsAsync<PreconditionNotMetException>(async () => await call());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal!.ErrorCode, Is.EqualTo(FailureCode.PreconditionNotMet));
            Assert.That(refusal.Facts, Is.EqualTo(new[] { new WorkspaceReloadHint(_fixture.SolutionPath) }));
            Assert.That(ReadSources(), Is.EquivalentTo(before));
        }
    }

    [TestCase("RenameSymbol", false)]
    [TestCase("RenameSymbol", true)]
    [TestCase("RenameSymbol method parameter", false)]
    [TestCase("ChangeSignature", false)]
    [TestCase("ChangeSignature", true)]
    [TestCase("MoveMember", false)]
    [TestCase("MoveMember", true)]
    [TestCase("RetargetForwarderCallers", false)]
    [TestCase("ChangeNamespace", false)]
    [TestCase("ChangeNamespace", true)]
    [TestCase("DeleteUnusedSymbol", false)]
    [TestCase("MethodSignature remove", false)]
    [TestCase("MethodSignature remove", true)]
    [TestCase("MethodSignature removeParams", false)]
    [TestCase("ConstructorParameter remove", false)]
    [TestCase("Member remove", false)]
    [TestCase("Member remove", true)]
    [TestCase("Member remove set", false)]
    [TestCase("ModifyModifier add static", false)]
    [TestCase("ModifyModifier add static", true)]
    [TestCase("MoveFile update", false)]
    [TestCase("MoveFile copyAndObsolete", false)]
    public async Task ReferenceDependentWrite_UnrestoredSolution_IsRefused(string operation, bool dryRun) =>
        await AssertRefusedAndNothingWrittenAsync(() => Operation(operation, dryRun));

    [Test]
    public async Task TextEditAppliedAsARename_UnrestoredSolution_IsRefused()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);

        await AssertRefusedAndNothingWrittenAsync(() => Replace("public int Stock(int first, int second)", "public int Count(int first, int second)"));
    }

    [Test]
    public async Task OrdinaryTextEdit_GoesThroughWhenUnrestored()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(true);

        await Replace("first - second", "second - first");

        Assert.That(await File.ReadAllTextAsync(ShelfFile), Does.Contain("second - first"));
    }

    [Test]
    public async Task OneDeclarationOperations_GoThroughWhenUnrestored()
    {
        var signature = Support.Basic.TestTools.RefactoringSignatureService(_workspaceManager);

        await signature.ChangeAccessibility("narrow one method", ShelfFile, "Use", AccessibilityLevel.@internal);
        await signature.MethodSignature("add an optional parameter", ShelfFile, MethodParameterAction.add, "Stock", "third", "int", defaultValue: "0");

        var text = await File.ReadAllTextAsync(ShelfFile);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.Contain("internal int Use"));
            Assert.That(text, Does.Contain("int third = 0"));
        }
    }

    [TestCase("var total = Stock(2, 1);", "total", TestName = "RenameSymbol_Local_GoesThroughWhenUnrestored")]
    [TestCase("public int Use<TItem>(TItem item)", "TItem", TestName = "RenameSymbol_TypeParameter_GoesThroughWhenUnrestored")]
    [TestCase("System.Func<int, int> twice = value => value * 2;", "value", TestName = "RenameSymbol_LambdaParameter_GoesThroughWhenUnrestored")]
    public async Task RenameSymbol_NameUsedOnlyInItsDeclaringCode_GoesThroughWhenUnrestored(string contextSnippet, string symbolName)
    {
        var result = await RenameBySnippet(contextSnippet, symbolName);

        Assert.That(Support.Basic.ServiceError.IsError(result), Is.False);
        Assert.That(await File.ReadAllTextAsync(ShelfFile), Is.Not.EqualTo(ShelfSource));
    }

    [Test]
    public async Task ProjectsStillFlaggedAfterASuccessfulRestore_AreNotRefused()
    {
        await LoadWithRestoreAsync(Succeeds);

        await SwapParameters(dryRun: true);
        await Rename(dryRun: true);
    }

    [Test]
    public async Task FailedRestore_IsRunAgainByForceReload_AndASuccessLiftsTheRefusal()
    {
        var restores = 0;
        Task<SolutionRestoreResult> CountedFailure(string path, TimeSpan timeout, CancellationToken token)
        {
            restores++;
            return Fails(path, timeout, token);
        }

        await LoadWithRestoreAsync(CountedFailure);
        await LoadWithRestoreAsync(CountedFailure);

        Assert.That(restores, Is.EqualTo(2), "forceReload restores again after a failed restore");
        await AssertRefusedAndNothingWrittenAsync(() => Rename(dryRun: false));

        await LoadWithRestoreAsync(Succeeds);
        await Rename(dryRun: false);

        Assert.That(await File.ReadAllTextAsync(ShelfFile), Is.Not.EqualTo(ShelfSource));
    }

    [Test]
    public async Task ChangeSignature_InMemorySolution_IsNotRefused()
    {
        using var workspace = InMemoryWorkspace.Create((ShelfPath, ShelfSource));

        await Support.Basic.TestTools.CoreRefactoringService(workspace.Manager).ChangeSignatureTool(
            "swap the parameters", workspace.PathOf(ShelfPath), "Stock",
            [new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(OriginalIndex: 0)], dryRun: true);
    }
}
