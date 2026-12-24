using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.MemberMove;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Common;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Basic;

#pragma warning disable CS8618
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Tool-level proof that MoveMemberTool refuses a real (non-dry-run) move that leaves call sites unresolved when the
/// process runs in MultiAgent mode, before anything is written. The test-only seam adds one pending ledger entry to the
/// real move result. Dry runs and SingleAgent mode keep their existing behaviour.
/// </summary>
[TestFixture]
// AgentOperatingModeOptions is a process-wide static: the mode selected by one fixture would leak into parallel fixtures.
[NonParallelizable]
public class MoveMemberToolMultiAgentRefusalTests
{
    private const string Eol = "\r\n";
    private const string FileName = "Refactor.cs";

    private const string MultiAgentMarker = "MultiAgent mode";

    private static readonly string OriginalText = Lines(
        "namespace Example;",
        "",
        "public class Src",
        "{",
        "    public static int Foo(int x) { return x + 1; }",
        "}",
        "",
        "public class Target",
        "{",
        "}");

    private IWorkspaceManager _workspaceManager;

    [SetUp]
    public void Setup()
    {
        AgentOperatingModeOptions.Configure(Array.Empty<string>());
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
    }

    [TearDown]
    public void TearDown()
    {
        AgentOperatingModeOptions.Configure(Array.Empty<string>());
        _workspaceManager?.Dispose();
    }

    private void SetRefactorSource()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(FileName, OriginalText)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private CoreRefactoringService CreateSeamTools()
    {
        var symbolNav = Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
        var validation = Support.Basic.TestTools.Create<ValidationEngine>(_workspaceManager);
        var engine = new PendingLedgerMemberMoveEngine(_workspaceManager, validation);
        return CreateTools(engine, symbolNav, validation);
    }

    private CoreRefactoringService CreateTools(MemberMoveEngine memberEngine, SymbolNavigationEngine symbolNav, ValidationEngine validation)
    {
        return new CoreRefactoringService(
            Support.Basic.TestTools.Create<BasicRefactoringEngine>(_workspaceManager),
            memberEngine,
            symbolNav,
            _workspaceManager,
            validation,
            NullLogger<CoreRefactoringService>.Instance,
            new ValidateAndApplyService(null),
            Support.Basic.TestTools.Create<StructuralRefinementEngine>(_workspaceManager));
    }

    private async Task<string> ReadCommittedRefactorText()
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var doc = solution.Projects.SelectMany(p => p.Documents).Single(d => d.Name == FileName);
        return (await doc.GetTextAsync()).ToString();
    }

    private static string Lines(params string[] lines) => string.Join(Eol, lines) + Eol;

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MultiAgent_RealApplyWithUnresolvedCallSites_IsRefusedBeforeAnythingIsWritten()
    {
        AgentOperatingModeOptions.Configure(new[] { "--operating-mode=multi-agent" });
        SetRefactorSource();
        var tools = CreateSeamTools();

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: FileName, sourceClassName: "Src", memberNames: ["Foo"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));

        Assert.That(result.IsError, Is.True, "MultiAgent mode must refuse a real move that leaves call sites unresolved");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.UnresolvedCallSites), $"{result.ErrorData?.Message} | Detail: {result.ErrorData?.Detail}");
        Assert.That(result.ErrorData?.Message, Does.Contain(MultiAgentMarker), "The refusal must name the MultiAgent mode");
        Assert.That(System.IO.File.Exists(System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), FileName)), Is.False,
            "A refused move must not write Refactor.cs to disk");
        Assert.That(await ReadCommittedRefactorText(), Is.EqualTo(OriginalText), "A refused move must not change the committed text");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MultiAgent_DryRun_IsNotRefused()
    {
        AgentOperatingModeOptions.Configure(new[] { "--operating-mode=multi-agent" });
        SetRefactorSource();
        var tools = CreateSeamTools();

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: FileName, sourceClassName: "Src", memberNames: ["Foo"], targetClassName: "Target", dryRun: true, oldMember: MoveMemberOldMember.keepDelegator));

        Assert.That(result.ErrorData?.Message ?? string.Empty, Does.Not.Contain(MultiAgentMarker), "A dry run must not be refused by the MultiAgent check");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task SingleAgent_RealApplyWithUnresolvedCallSites_IsNotRefusedByTheModeCheck()
    {
        AgentOperatingModeOptions.Configure(new[] { "--operating-mode=single-agent" });
        SetRefactorSource();
        var tools = CreateSeamTools();

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: FileName, sourceClassName: "Src", memberNames: ["Foo"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));

        Assert.That(result.ErrorData?.Message ?? string.Empty, Does.Not.Contain(MultiAgentMarker), "SingleAgent mode must not be refused by the MultiAgent check");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MultiAgent_ForwardMode_IsNotRefusedByTheModeCheck()
    {
        AgentOperatingModeOptions.Configure(new[] { "--operating-mode=multi-agent" });
        var source = Lines(
            "namespace Example;",
            "",
            "public class New",
            "{",
            "    public int Base(int x) => x;",
            "}",
            "",
            "public class Old",
            "{",
            "    private readonly New _new = new New();",
            "",
            "    public int M(int x) => x + 1;",
            "}");
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(FileName, source)]);
        _workspaceManager.SetTestSolution(solution);
        var validation = Support.Basic.TestTools.Create<ValidationEngine>(_workspaceManager);
        var tools = CreateTools(new MemberMoveEngine(_workspaceManager, validation), Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager), validation);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: FileName, sourceClassName: "Old", memberNames: ["M"], targetClassName: "New", unresolvedSites: UnresolvedSitesMode.forwardUnresolved));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        Assert.That(result.SuccessData!.OtherData.Any(item => item.Source == OtherDataItem.Sources.MoveMemberRetarget), Is.True, "The retarget phase reports through the MoveMemberRetarget source.");
        var text = await ReadCommittedRefactorText();
        Assert.That(text, Does.Contain("public int M(int x) => x + 1;"), "The move applied: M is in New.");
        Assert.That(text, Does.Not.Contain("this._new.M(x)"), "No caller references the forwarder, so the retarget phase removes it.");
    }

    /// <summary>
    /// Test-only seam: simulates a move that succeeds but leaves one unresolved call site. The real move is untouched;
    /// only PendingLedgerEntries is added to its result.
    /// </summary>
    private sealed class PendingLedgerMemberMoveEngine : MemberMoveEngine
    {
        public PendingLedgerMemberMoveEngine(IWorkspaceManager workspaceManager, ValidationEngine validationEngine)
            : base(workspaceManager, validationEngine)
        {
        }

        public override async Task<MoveMemberResult> MoveMemberAsync(FilePathWrapper filePath, string className, string[] memberNames, string targetClassName, FilePathWrapper? targetFilePath = null, CancellationToken cancellationToken = default, bool autoResolveCallSites = true, Dictionary<string, string>? callSiteFixups = null, IReadOnlyDictionary<string, string>? fieldMap = null, MoveMemberOldMember oldMember = MoveMemberOldMember.remove, string? forwarderReceiver = null, bool createStaticTarget = false)
        {
            var result = await base.MoveMemberAsync(filePath, className, memberNames, targetClassName, targetFilePath, cancellationToken, autoResolveCallSites, callSiteFixups, fieldMap, oldMember, forwarderReceiver, createStaticTarget);
            return result with { PendingLedgerEntries = [SeamEntry(FileName)] };
        }
    }

    private static CallSiteLedgerEntry SeamEntry(string filePath) => new CallSiteLedgerEntry
    {
        EntryId = "seam0001",
        FilePath = filePath,
        Line = 1,
        BrokenExpression = "Foo",
        OldStaticType = "Src",
        Status = CallSiteStatus.NoCandidateIntroducible,
    };
}
