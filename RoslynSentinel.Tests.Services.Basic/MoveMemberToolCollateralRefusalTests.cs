using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.MemberMove;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.Refactoring;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Tool-level proof that MoveMemberTool surfaces the collateral-change refusal unmasked. The test-only engine
/// subclass runs a real keepDelegator move, then normalizes the source file's text (drops the blank line after the
/// namespace line), a change the move did not make. The guard must refuse it with CollateralChangeRefused and write
/// nothing. Control: the plain engine passes the same call, so the refusal is the normalizer's doing.
/// </summary>
[TestFixture]
public class MoveMemberToolCollateralRefusalTests
{
    private const string Eol = "\r\n";
    private const string FileName = "Refactor.cs";

    private const string CallerFileName = "Caller.cs";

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

    private static readonly string InstanceSourceText = Lines(
    "namespace Example;",
    "",
    "public class A",
    "{",
    "    public int Count(string s, bool b) => s.Length;",
    "}");

    private static readonly string CallerText = Lines(
    "namespace Example;",
    "",
    "public class C",
    "{",
    "    int M() { var a = new A(); return a.Count(\"test\", true); }",
    "}");

    private IWorkspaceManager _workspaceManager;
    private string? _projectDir;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
        _projectDir = null;
    }

    private void SetRefactorSource()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(FileName, OriginalText)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private void SetInstanceSolution()
    {
        // Absolute document paths under the project directory, so the engine derives Counter.cs's path under
        // the project and FindContainingProject can place it. Nothing is written there: the fake keeps the files in memory.
        _projectDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "RoslynSentinelMoveMember", System.Guid.NewGuid().ToString("N"));
        var refactorPath = System.IO.Path.Combine(_projectDir, FileName);
        var callerPath = System.IO.Path.Combine(_projectDir, CallerFileName);
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            System.IO.Path.Combine(_projectDir, "TestProj.csproj"),
            [(FileName, InstanceSourceText, refactorPath), (CallerFileName, CallerText, callerPath)]);
        _workspaceManager.SetTestSolution(solution);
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

    private async Task<string> ReadCommittedText(string fileName)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var doc = solution.Projects.SelectMany(p => p.Documents).Single(d => d.Name == fileName);
        return (await doc.GetTextAsync()).ToString();
    }

    private static string Lines(params string[] lines) => string.Join(Eol, lines) + Eol;

    [Test]
        public async Task MoveMember_NormalizedSourceFile_IsRefusedUnmaskedAndWritesNothing()
    {
        SetRefactorSource();
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var symbolNav = provider.GetRequiredService<SymbolNavigationEngine>();
        var validation = provider.GetRequiredService<ValidationEngine>();
        var engine = new NormalizingMemberMoveEngine(_workspaceManager, validation);
        var tools = CreateTools(engine, symbolNav, validation);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: FileName, sourceClassName: "Src", memberNames: ["Foo"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));

        Assert.That(result.IsError, Is.True, "The guard must refuse the normalized source text");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.CollateralChangeRefused), $"{result.ErrorData?.Message} | Detail: {result.ErrorData?.Detail}");
        Assert.That(result.ErrorData?.Message, Does.Contain(FileName), "The refusal must name the file it refused");
        Assert.That(await ReadCommittedRefactorText(), Is.EqualTo(OriginalText), "A refused move must not change the committed text");
    }

    [Test]
        public async Task MoveMember_PlainEngine_SameCallSucceeds()
    {
        SetRefactorSource();
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var symbolNav = provider.GetRequiredService<SymbolNavigationEngine>();
        var validation = provider.GetRequiredService<ValidationEngine>();
        var engine = provider.GetRequiredService<MemberMoveEngine>();
        var tools = CreateTools(engine, symbolNav, validation);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: FileName, sourceClassName: "Src", memberNames: ["Foo"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message} | Detail: {result.ErrorData?.Detail}");
    }

    [Test]
        public async Task MoveMember_DryRun_ReturnsEditSpansForTheTouchedFilesAndWritesNothing()
    {
        SetRefactorSource();
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var symbolNav = provider.GetRequiredService<SymbolNavigationEngine>();
        var validation = provider.GetRequiredService<ValidationEngine>();
        var engine = provider.GetRequiredService<MemberMoveEngine>();
        var tools = CreateTools(engine, symbolNav, validation);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: FileName, sourceClassName: "Src", memberNames: ["Foo"], targetClassName: "Target", dryRun: true, oldMember: MoveMemberOldMember.keepDelegator));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message} | Detail: {result.ErrorData?.Detail}");
        var summary = (AppliedChangeSummary)result.SuccessData!;
        Assert.That(summary.DryRun, Is.True);
        Assert.That(summary.EditSpans, Is.Not.Null.And.Not.Empty, "A dry run must report the edit spans it validated");
        Assert.That(summary.ChangedContent, Is.Null, "A dry run is compact by default: it must not echo the whole proposed files");
        Assert.That(summary.LineChanges, Is.Not.Null.And.Not.Empty, "A dry run must report per-file line counts instead");
        Assert.That(summary.Note, Does.Contain("returnDiff: true"), "The note must say how to get the diff");

        var touchedFiles = summary.AffectedFiles.Select(f => f.ToString()).ToList();
        foreach (var span in summary.EditSpans!)
        {
            Assert.That(touchedFiles, Does.Contain(span.FilePath), "Every span must belong to a touched file");
            Assert.That(span.Start, Is.GreaterThanOrEqualTo(0));
            Assert.That(span.Length, Is.GreaterThanOrEqualTo(0));
            Assert.That(span.Start + span.Length, Is.LessThanOrEqualTo(OriginalText.Length), "A span must lie inside the original text");
            Assert.That(span.NewTextTruncated, Is.False, "The forwarder text is short, so it must not be truncated");
        }

        // The move touches only Refactor.cs. Replaying the spans against the ORIGINAL text, last span first,
        // must reproduce the proposed content.
        Assert.That(summary.EditSpans!.All(s => s.FilePath == FileName), Is.True, "This single-file move must only report spans for Refactor.cs");
        var replayed = OriginalText;
        foreach (var span in summary.EditSpans!.OrderByDescending(s => s.Start))
        {
            replayed = replayed.Remove(span.Start, span.Length).Insert(span.Start, span.NewText);
        }

        Assert.That(await ReadCommittedRefactorText(), Is.EqualTo(OriginalText), "A dry run must not change the committed text");

        // The dry run no longer carries the proposed content, so the replayed spans are checked against what the same move
        // really writes: applying the spans to the original text must reproduce the committed text after a real apply.
        var applied = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: FileName, sourceClassName: "Src", memberNames: ["Foo"], targetClassName: "Target", dryRun: false, oldMember: MoveMemberOldMember.keepDelegator));
        Assert.That(applied.IsError, Is.False, $"{applied.ErrorData?.ErrorCode}: {applied.ErrorData?.Message}");
        Assert.That(replayed, Is.EqualTo(await ReadCommittedRefactorText()), "Applying the spans to the original text must reproduce the content a real apply writes");
    }

    [Test]
        public async Task MoveMember_DryRun_ReturnDiffShowsTheDiffNotTheWholeFileAndWritesNothing()
    {
        SetRefactorSource();
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var symbolNav = provider.GetRequiredService<SymbolNavigationEngine>();
        var validation = provider.GetRequiredService<ValidationEngine>();
        var engine = provider.GetRequiredService<MemberMoveEngine>();
        var tools = CreateTools(engine, symbolNav, validation);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: FileName, sourceClassName: "Src", memberNames: ["Foo"], targetClassName: "Target", dryRun: true, returnDiff: true, oldMember: MoveMemberOldMember.keepDelegator));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message} | Detail: {result.ErrorData?.Detail}");
        var summary = (AppliedChangeSummary)result.SuccessData!;
        Assert.That(summary.DryRun, Is.True);
        Assert.That(summary.Diff, Is.Not.Null.And.Not.Empty, "returnDiff: true must return the diff on a dry run");
        Assert.That(summary.ChangedContent, Is.Null, "the diff is the preview, never the diff and the whole file");
        Assert.That(summary.Note, Does.Contain("The diff is the preview."));
        Assert.That(await ReadCommittedRefactorText(), Is.EqualTo(OriginalText), "A dry run must not change the committed text");
    }

    [Test]
        public async Task MoveMember_RealApply_ReturnsNoEditSpans()
    {
        SetRefactorSource();
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var symbolNav = provider.GetRequiredService<SymbolNavigationEngine>();
        var validation = provider.GetRequiredService<ValidationEngine>();
        var engine = provider.GetRequiredService<MemberMoveEngine>();
        var tools = CreateTools(engine, symbolNav, validation);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: FileName, sourceClassName: "Src", memberNames: ["Foo"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message} | Detail: {result.ErrorData?.Detail}");
        var summary = (AppliedChangeSummary)result.SuccessData!;
        Assert.That(summary.DryRun, Is.False);
        Assert.That(summary.EditSpans, Is.Null, "A real apply must not report edit spans");
    }

    [Test]
        // MessageTextSubject: the refusal naming the unresolvedSites retry mode and callSiteFixups is the behaviour under test (plan_movemember_unresolved_call_sites Q7).
    [Category("MessageTextSubject")]
    public async Task MoveMember_InstanceToNewClass_LocalReceiverCaller_IsRefusedWithUnresolvedCallSitesAndWritesNothing()
    {
        SetInstanceSolution();
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var symbolNav = provider.GetRequiredService<SymbolNavigationEngine>();
        var validation = provider.GetRequiredService<ValidationEngine>();
        var engine = provider.GetRequiredService<MemberMoveEngine>();
        var tools = CreateTools(engine, symbolNav, validation);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: System.IO.Path.Combine(_projectDir, FileName), sourceClassName: "A", memberNames: ["Count"], targetClassName: "Counter", oldMember: MoveMemberOldMember.remove));

        Assert.That(result.IsError, Is.True, "A local-receiver call site with no callSiteFixups must be refused");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.UnresolvedCallSites),
            $"{result.ErrorData?.Message} | Detail: {result.ErrorData?.Detail}");
        Assert.That(result.ErrorData?.Message, Does.Contain("callSiteFixups"), "The refusal must tell the caller to retry with callSiteFixups");
        var retries = result.ErrorData!.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>().ToList();
        Assert.That(retries.Select(retry => retry.Set.GetValueOrDefault("unresolvedSites")).Where(mode => mode is not null), Is.EqualTo(new[] { nameof(UnresolvedSitesMode.introduceThenForward), nameof(UnresolvedSitesMode.forwardUnresolved) }), "The refusal must carry both forwarding retries");
        Assert.That(retries.Count(retry => retry.Set.ContainsKey("callSiteFixups")), Is.EqualTo(1), "The refusal must carry the callSiteFixups retry");
        Assert.That(result.ErrorData?.StructuredDetail, Has.Count.EqualTo(1), "The refusal must group the sites by file: one UnresolvedCallSiteGroup per caller file (Caller.cs)");
        Assert.That(result.ErrorData?.StructuredDetail, Is.All.InstanceOf<UnresolvedCallSiteGroup>(), "Each StructuredDetail item must be a per-file UnresolvedCallSiteGroup");
        Assert.That(await ReadCommittedText(FileName), Is.EqualTo(InstanceSourceText), "A refused move must not change the committed source text");
        Assert.That(await ReadCommittedText(CallerFileName), Is.EqualTo(CallerText), "A refused move must not change the committed caller text");

        var replayed = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: System.IO.Path.Combine(_projectDir, FileName), sourceClassName: "A", memberNames: ["Count"], targetClassName: "Counter", unresolvedSites: UnresolvedSitesMode.introduceThenForward));
        Assert.That(replayed.IsError, Is.False, $"The forwarding retry must be accepted: {replayed.ErrorData?.Message}");
    }

    [Test]
        public async Task MoveMember_InstanceToNewClass_LocalReceiverCaller_RetryWithNewFixupSucceeds()
    {
        SetInstanceSolution();
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var symbolNav = provider.GetRequiredService<SymbolNavigationEngine>();
        var validation = provider.GetRequiredService<ValidationEngine>();
        var engine = provider.GetRequiredService<MemberMoveEngine>();
        var tools = CreateTools(engine, symbolNav, validation);
        var fixups = new Dictionary<string, string> { ["*"] = "new" };

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: System.IO.Path.Combine(_projectDir, FileName), sourceClassName: "A", memberNames: ["Count"], targetClassName: "Counter", callSiteFixups: fixups, oldMember: MoveMemberOldMember.remove));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message} | Detail: {result.ErrorData?.Detail}");
        var callerText = await ReadCommittedText(CallerFileName);
        Assert.That(callerText, Does.Contain("new Counter().Count(\"test\", true)"), "The caller must call the moved member through a new zero-argument receiver");
        Assert.That(callerText, Does.Not.Contain("a.Count("), "The local-receiver call must no longer go through the source instance");
    }

    [Test]
        public async Task MoveMember_SkippedCallSiteAndNormalizedText_CollateralRefusalIsNotMaskedByUnresolvedCallSites()
    {
        SetInstanceSolution();
        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var symbolNav = provider.GetRequiredService<SymbolNavigationEngine>();
        var validation = provider.GetRequiredService<ValidationEngine>();
        var engine = new NormalizingMemberMoveEngine(_workspaceManager, validation);
        var tools = CreateTools(engine, symbolNav, validation);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: System.IO.Path.Combine(_projectDir, FileName), sourceClassName: "A", memberNames: ["Count"], targetClassName: "Counter", oldMember: MoveMemberOldMember.remove));

        Assert.That(engine.LastResult?.SkippedCallSites.Count, Is.GreaterThan(0), "The engine must record the local-receiver call site as skipped for this test to pin the exemption");
        Assert.That(result.IsError, Is.True, "The guard must refuse the normalized source text");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.CollateralChangeRefused),
            $"A collateral refusal must not be replaced by UnresolvedCallSites: {result.ErrorData?.Message} | Detail: {result.ErrorData?.Detail}");
        Assert.That(result.ErrorData?.Message, Does.Contain(FileName), "The refusal must name the file it refused");
        Assert.That(await ReadCommittedText(FileName), Is.EqualTo(InstanceSourceText), "A refused move must not change the committed source text");
        Assert.That(await ReadCommittedText(CallerFileName), Is.EqualTo(CallerText), "A refused move must not change the committed caller text");
    }

    [Test]
        public async Task MoveMember_PendingLedgerRealApply_OpensLedgerThatBlocksOnlyUnrelatedFiles()
    {
        SetRefactorSource();
        var tools = CreateLedgerSeamTools();

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: FileName, sourceClassName: "Src", memberNames: ["Foo"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message} | Detail: {result.ErrorData?.Detail}");
        var summary = (AppliedChangeSummary)result.SuccessData!;
        Assert.That(summary.Description, Does.Contain("Opened a scoped operation ledger with 1 unresolved call site(s)"));

        var ledger = _workspaceManager.OperationLedger;
        Assert.That(ledger.GetOpenEntries(), Has.Count.EqualTo(1), "The opened ledger must hold the one pending entry");
        Assert.That(ledger.IsBlocked(FileName, out _), Is.False, "The moved member's own file must stay writable");
        Assert.That(ledger.IsBlocked(CallerFileName, out var reason), Is.True, "An unrelated file must be refused while the ledger is open");
        Assert.That(reason, Is.Not.Null);
    }

    [Test]
        public async Task MoveMember_PendingLedgerDryRun_OpensNoLedger()
    {
        SetRefactorSource();
        var tools = CreateLedgerSeamTools();

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: FileName, sourceClassName: "Src", memberNames: ["Foo"], targetClassName: "Target", dryRun: true, oldMember: MoveMemberOldMember.keepDelegator));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message} | Detail: {result.ErrorData?.Detail}");
        var summary = (AppliedChangeSummary)result.SuccessData!;
        Assert.That(summary.Description, Does.Not.Contain("scoped operation ledger"), "A dry run must not mention opening a ledger");
        Assert.That(_workspaceManager.OperationLedger.GetOpenEntries(), Is.Empty, "A dry run must not open a ledger");
    }

    [Test]
        public async Task MoveMember_PendingLedgerWhileLedgerAlreadyOpen_TakesTheWarningBranch()
    {
        SetRefactorSource();
        var ledger = _workspaceManager.OperationLedger;
        Assert.That(ledger.TryOpen("Preexisting", [SeamEntry(FileName)], out _), Is.True, "Precondition: a ledger is already open");
        var tools = CreateLedgerSeamTools();

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: FileName, sourceClassName: "Src", memberNames: ["Foo"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message} | Detail: {result.ErrorData?.Detail}");
        var summary = (AppliedChangeSummary)result.SuccessData!;
        Assert.That(summary.Description, Does.Contain("WARNING:").And.Contain("a ledger could not be opened"));
        Assert.That(ledger.GetOpenEntries().Single().FilePath, Is.EqualTo(FileName), "The pre-existing ledger must stay the open one");
    }

    private CoreRefactoringService CreateLedgerSeamTools()
    {
        var symbolNav = Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
        var validation = Support.Basic.TestTools.Create<ValidationEngine>(_workspaceManager);
        var engine = new PendingLedgerMemberMoveEngine(_workspaceManager, validation);
        return CreateTools(engine, symbolNav, validation);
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

    /// <summary>
    /// Test-only seam: the real move runs, then the source file's text is normalized (the blank line after the
    /// namespace line is removed), an effect the move did not make. AppliedEdits is passed through untouched.
    /// </summary>
    private sealed class NormalizingMemberMoveEngine : MemberMoveEngine
    {
        public NormalizingMemberMoveEngine(IWorkspaceManager workspaceManager, ValidationEngine validationEngine)
            : base(workspaceManager, validationEngine)
        {
        }

        public MoveMemberResult? LastResult { get; private set; }

        public override async Task<MoveMemberResult> MoveMemberAsync(FilePathWrapper filePath, string className, string[] memberNames, string targetClassName, FilePathWrapper? targetFilePath = null, CancellationToken cancellationToken = default, bool autoResolveCallSites = true, Dictionary<string, string>? callSiteFixups = null, IReadOnlyDictionary<string, string>? fieldMap = null, MoveMemberOldMember oldMember = MoveMemberOldMember.remove, string? forwarderReceiver = null, bool createStaticTarget = false)
        {
            var result = await base.MoveMemberAsync(filePath, className, memberNames, targetClassName, targetFilePath, cancellationToken, autoResolveCallSites, callSiteFixups, fieldMap, oldMember, forwarderReceiver, createStaticTarget);
            var changes = new DocumentChangeSet(result.Changes);
            foreach (var key in changes.Keys.ToList())
            {
                if (System.IO.Path.GetFileName(key.ToString()) == FileName)
                {
                    changes[key] = StripBlankLineAfterNamespace(changes[key]);
                }
            }

            LastResult = result with { Changes = changes };
            return LastResult;
        }

        private static string StripBlankLineAfterNamespace(string text)
        {
            const string Marker = "namespace Example;" + Eol + Eol;
            var index = text.IndexOf(Marker, StringComparison.Ordinal);
            if (index < 0)
            {
                throw new InvalidOperationException("The engine text must keep the blank line after the namespace line");
            }

            return text.Substring(0, index) + "namespace Example;" + Eol + text.Substring(index + Marker.Length);
        }
    }

    /// <summary>
    /// Test-only seam: simulates a move that succeeds but leaves one unresolved call site, so the tool's ledger-open
    /// branch runs. The real move is untouched; only PendingLedgerEntries is added to its result.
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
}
