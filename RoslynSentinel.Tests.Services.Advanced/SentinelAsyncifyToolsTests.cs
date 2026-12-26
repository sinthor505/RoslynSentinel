using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Advanced.Migration;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Advanced.Asyncify;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Common.Data;

#pragma warning disable CS8618

namespace RoslynSentinel.Tests.Services.Advanced;

/// <summary>
/// Tests for AsyncifyService public methods:
///   T1  – ScanAsyncMigrationCandidatesTool, no solution -> SolutionNotLoaded
///   T2  – ScanAsyncMigrationCandidatesTool, loadList with [MigrationCandidate] -> finding returned
///   T3  – ScanAsyncMigrationCandidatesTool, summarize=true -> MigrationScanSummary with 5 bucket keys
///   T4  – ScanAsyncMigrationCandidatesTool, minScore above all scores -> empty list
///   T5  – GetAsyncMigrationProgressTool, no solution -> SolutionNotLoaded
///   T6  – GetAsyncMigrationProgressTool, solution with async methods -> report populated
///   T7  – FlagAsyncMigrationCandidates, no solution -> SolutionNotLoaded
///   T8  – BridgeAsyncMethodsTool, empty targets -> 0 attempted, success
///   T9  – FlagAsyncMigrationCandidates, scope=targets, DryRun=true -> succeeded
///   T10 – BridgeAsyncMethodsTool, DryRun=true -> all items attempted, none failed
///   T11 – AddCancellationTokenTool, DryRun=true -> returns without error
///   T12 – PropagateCancellationTokenTool, empty targets -> 0 attempted, success
///   T13 – ExtractEventHandlersTool, DryRun=true, missing ContextSnippet -> failed items
///   T14 – UpliftCallersTool, empty targets -> 0 attempted, SuggestedPropagateTargets empty
///   T15 – EventHandlersToAsyncTool, no solution -> SolutionNotLoaded
///   T17 – UpliftCallersTool, qualified static call -> qualifier preserved (Service.SyncMethodAsync not SyncMethodAsync)
///   T19 – AsyncifyTool macro, default params, Score=49 candidate -> Phase 2 skips it (below aligned threshold of 50)
///   T20 – AsyncifyTool macro, default params, Score=70 candidate with caller -> bridges AND uplifts (Phase 2 + 3)
/// </summary>
[TestFixture]
[Category("AsyncifyTools")] // sentinel:auto-category
public class AsyncifyToolsTests
{
    private IWorkspaceManager _workspaceManager;
    private AsyncifyService _asyncifyService;
    private string _tempDir;

    private const string AttrStub = """
        internal sealed class MigrationCandidateAttribute : System.Attribute
        {
            public MigrationCandidateAttribute(string p) {}
            public int Score { get; set; }
            public string? Reason { get; set; }
            public string? FlaggedDate { get; set; }
        }
        """;

    // loadList source adapted from Avaal3 RegionForm.cs -> WinForms deps stripped.
    private const string LoadListFlaggedSource = """
        public class RegionForm
        {
            private static object regionListBindingSource;

            [MigrationCandidate("AsyncBridge", Score = 50, Reason = "calls-CommonSearch:30 calls-obsolete-wrapper:20", FlaggedDate = "2026-05-28")]
            private void loadList()
            {
                regionListBindingSource = CommonSearch.search(TripRegion.listAllSQL);
            }

            private static class CommonSearch { public static object search(string sql) => sql; }
            private static class TripRegion { public static string listAllSQL = "SELECT * FROM TripRegion"; }
        }
        """ + "\n" + AttrStub;

    // loadList without attribute -> for flag_migration_candidates tests.
    private const string LoadListUnflaggedSource = """
        public class RegionForm
        {
            private static object regionListBindingSource;

            private void loadList()
            {
                regionListBindingSource = CommonSearch.search(TripRegion.listAllSQL);
            }

            private static class CommonSearch { public static object search(string sql) => sql; }
            private static class TripRegion { public static string listAllSQL = "SELECT * FROM TripRegion"; }
        }
        """;

    [SetUp]
    public void SetUp()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();

        _tempDir = Path.Combine(Path.GetTempPath(), "AsyncifyToolsTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);

        Wire();
    }

    // Points the current workspace manager at the temp directory and builds the engines and tools over it.
    private void Wire()
    {
        _workspaceManager.SolutionPath = Path.Combine(_tempDir, "Test.sln");

        var diffEngine = Support.Basic.TestEngines.DiffEngine();
        var validationEngine = Support.Basic.TestEngines.ValidationEngine(_workspaceManager, diffEngine, NullLogger<ValidationEngine>.Instance);
        var antiPatternEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AntiPatternEngine(_workspaceManager);
        var asyncOptEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AsyncOptimizationEngine(_workspaceManager);
        var asyncBatchEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AsyncBatchEngine(
            _workspaceManager,
            asyncOptEngine,
            validationEngine,
            antiPatternEngine,
            new MigrationLedger(),
            NullLogger<AsyncBatchEngine>.Instance);

        _asyncifyService = new AsyncifyService(
            antiPatternEngine,
            asyncOptEngine,
            asyncBatchEngine,
            Support.Basic.TestEngines.MsToolAugmentEngine(_workspaceManager),
            _workspaceManager,
            validationEngine,
            new MigrationLedger(),
            NullLogger<AsyncifyService>.Instance);
    }

    // For tests that depend on disk bytes, read-only files or operation-blob contents. Call before SetSource.
    private void UseRealManager()
    {
        _workspaceManager.Dispose();
        _workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        Wire();
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager.Dispose();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    /// <summary>Absolute path of a fixture file inside this test's own temp directory.</summary>
    private string PathOf(string fileName) => Path.Combine(_tempDir, fileName);

    // The fixture file is written to disk under the per-test temp directory: ApplyProposedChangesAsync reads the
    // pre-image from disk, so a bare relative name resolved against the test process's working directory (the shared
    // bin folder) and compared every write against whatever an earlier run had left there.
    private void SetSource(string source, string fileName = "RegionForm.cs")
    {
        var path = PathOf(fileName);
        File.WriteAllText(path, source);
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", Path.Combine(_tempDir, "TestProj.csproj"), [(fileName, source, path)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T1 – ScanAsyncMigrationCandidatesTool, no solution -> SolutionNotLoaded
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(5000)]
    public async Task T1_ScanAsyncMigrationCandidates_NoSolution_ReturnsSolutionNotLoaded()
    {
        var result = await ServiceError.ExpectAsync(() => _asyncifyService.ScanAsyncMigrationCandidatesTool(reason: "test message"));

        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.SolutionNotLoaded));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T2 – ScanAsyncMigrationCandidatesTool, loadList with [MigrationCandidate] -> finding returned
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(10000)]
    public async Task T2_ScanAsyncMigrationCandidates_LoadListWithAttribute_FindsCandidate()
    {
        SetSource(LoadListFlaggedSource);

        var result = await _asyncifyService.ScanAsyncMigrationCandidatesTool(reason: "test message");

        Assert.That(ServiceError.IsError(result), Is.False);
        var page = result as MigrationCandidatePageResult;
        Assert.That(page, Is.Not.Null, "SuccessDetails should be MigrationCandidatePageResult for summarize=false.");
        var findings = page!.Candidates;
        Assert.That(findings.Any(f => f.MethodName == "loadList"), Is.True,
            "loadList should be found as a migration candidate.");
        var finding = findings!.First(f => f.MethodName == "loadList");
        Assert.That(finding.ClassName, Is.EqualTo("RegionForm"));
        Assert.That(finding.Pattern, Does.Contain("AsyncBridge"));
        Assert.That(finding.Score, Is.EqualTo(50));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T3 – ScanAsyncMigrationCandidatesTool, summarize=true -> MigrationScanSummary, 5 bucket keys
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(10000)]
    public async Task T3_ScanAsyncMigrationCandidates_Summarize_ReturnsMigrationScanSummary()
    {
        SetSource(LoadListFlaggedSource);

        var result = await _asyncifyService.ScanAsyncMigrationCandidatesTool(reason: "test message", summarize: true);

        Assert.That(ServiceError.IsError(result), Is.False);
        var summary = result as MigrationScanSummary;
        Assert.That(summary, Is.Not.Null, "SuccessDetails should be MigrationScanSummary for summarize=true.");
        Assert.That(summary!.TotalCandidates, Is.EqualTo(1));

        var expectedBuckets = new[] { "<0", "0-25", "26-50", "51-75", "76plus" };
        foreach (var bucket in expectedBuckets)
        {
            Assert.That(summary.ByScoreBucket.ContainsKey(bucket), Is.True, $"Bucket key '{bucket}' must be present.");
        }

        Assert.That(summary.ByClass, Is.Not.Null);
        Assert.That(summary.ByClass.Count, Is.EqualTo(1));
        Assert.That(summary.ByClass[0].ClassName, Is.EqualTo("RegionForm"));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T4 – ScanAsyncMigrationCandidatesTool, minScore above all -> empty list
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(10000)]
    public async Task T4_ScanAsyncMigrationCandidates_MinScoreAboveAll_ReturnsEmptyList()
    {
        SetSource(LoadListFlaggedSource);

        var result = await _asyncifyService.ScanAsyncMigrationCandidatesTool(reason: "test message", minScore: 100);

        Assert.That(ServiceError.IsError(result), Is.False);
        var page = result as MigrationCandidatePageResult;
        Assert.That(page, Is.Not.Null);
        Assert.That(page!.Candidates.Count, Is.Zero,
            "minScore=100 should filter out loadList which has Score=50.");
        Assert.That(page.TotalCandidates, Is.Zero);
        Assert.That(page.NextOffset, Is.Null);
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T5 – GetAsyncMigrationProgressTool, no solution -> SolutionNotLoaded
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(5000)]
    public async Task T5_GetAsyncMigrationProgress_NoSolution_ReturnsSolutionNotLoaded()
    {
        var result = await ServiceError.ExpectAsync(() => _asyncifyService.GetAsyncMigrationProgressTool(reason: "test message"));

        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.SolutionNotLoaded));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T6 – GetAsyncMigrationProgressTool, solution with async methods -> report populated
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(15000)]
    public async Task T6_GetAsyncMigrationProgress_WithAsyncMethods_ReturnsReport()
    {
        SetSource(@"
using System.Threading.Tasks;
public class Svc
{
    public async Task DoWorkAsync() { await Task.Delay(1); }
    public async Task<int> GetValueAsync(System.Threading.CancellationToken ct) { return await Task.FromResult(1); }
}", "Svc.cs");

        var result = await _asyncifyService.GetAsyncMigrationProgressTool(reason: "test message");

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(result, Is.Not.Null);
        Assert.That(result.TotalAsyncMethods, Is.EqualTo(2));
        Assert.That(result.WithCancellationToken, Is.EqualTo(1));
        Assert.That(result.WithoutCancellationToken, Is.EqualTo(1));
        Assert.That(result.CancellationTokenPct, Is.EqualTo(50));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T7 – FlagAsyncMigrationCandidates, no solution -> SolutionNotLoaded
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(5000)]
    public async Task T7_FlagAsyncMigrationCandidates_NoSolution_ReturnsSolutionNotLoaded()
    {
        var error = await ServiceError.ExpectAsync(() => _asyncifyService.FlagAsyncMigrationCandidates(
            scope: "targets",
            flagTargets: []));

        Assert.That(error, Is.Not.Null);
        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.SolutionNotLoaded));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T8 – BridgeAsyncMethodsTool, empty targets -> 0 attempted, success
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(5000)]
    public async Task T8_BridgeAsyncMethods_EmptyTargets_ZeroAttempted()
    {
        SetSource("public class C { public void M() {} }", "C.cs");

        var result = await _asyncifyService.BridgeAsyncMethodsTool(reason: "test message", targets: []);

        Assert.That(result.IsError, Is.False);
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Summary.Attempted, Is.Zero);
        Assert.That(result.SuggestedUpliftTargets, Is.Empty);
    }

    [Test, CancelAfter(10000)]
    public async Task BatchTools_BreakerOpen_ThrowMutationBreakerOpenBeforeAnyWork()
    {
        SetSource("public class C { public void M() {} }", "C.cs");
        for (var i = 0; i < 8; i++)
        {
            _workspaceManager.Breakers.Manual.RecordBatchOutcome(0, 1, 0, 0);
        }

        var calls = new (string Name, Func<Task> Call)[]
        {
            ("FlagAsyncMigrationCandidates", async () => await _asyncifyService.FlagAsyncMigrationCandidates()),
            ("BridgeAsyncMethods", async () => await _asyncifyService.BridgeAsyncMethodsTool(reason: "test message", targets: [])),
            ("UpliftCallers", async () => await _asyncifyService.UpliftCallersTool(reason: "test message", targets: [])),
            ("PropagateCancellationToken", async () => await _asyncifyService.PropagateCancellationTokenTool(reason: "test message", targets: [])),
            ("AddCancellationToken", async () => await _asyncifyService.AddCancellationTokenTool(reason: "test message", targets: [])),
            ("ExtractEventHandlers", async () => await _asyncifyService.ExtractEventHandlersTool(reason: "test message", targets: [])),
            ("EventHandlersToAsync", async () => await _asyncifyService.EventHandlersToAsyncTool(reason: "test message")),
            ("Asyncify", async () => await _asyncifyService.AsyncifyTool(reason: "test message")),
            ("AsyncifyLoop", async () => await _asyncifyService.AsyncifyLoopTool(reason: "test message")),
        };

        foreach (var (name, call) in calls)
        {
            var refused = await Assert.ThrowsAsync<MutationBreakerOpenException>(async () => await call(), name);
            Assert.That(refused!.ErrorCode, Is.EqualTo(FailureCode.MutationBreakerOpen), name);
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T9 – FlagAsyncMigrationCandidates, scope=targets, DryRun=true -> succeeded
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(10000)]
    public async Task T9_FlagAsyncMigrationCandidates_DryRunTargets_Succeeds()
    {
        SetSource(LoadListUnflaggedSource);

        var result = await _asyncifyService.FlagAsyncMigrationCandidates(
            scope: "targets",
            flagTargets:
            [
                new FlagCandidateTarget
                {
                    FilePath = PathOf("RegionForm.cs"),
                    MethodName = "loadList",
                    Pattern = "AsyncBridgeCandidate",
                    Score = 50,
                    Reason = "calls-CommonSearch:30 calls-obsolete-wrapper:20",
                }
            ],
            dryRun: true);

        Assert.That(!result.IsError, Is.True);
        Assert.That(result, Is.Not.Null);
        Assert.That(result.BreakerOpen, Is.False);
        Assert.That(result.Succeeded, Is.EqualTo(1),
            "loadList should be flagged (DryRun=true - changes computed but not written).");
        Assert.That(result.Failed, Is.Zero);
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T10 – BridgeAsyncMethodsTool, DryRun=true -> all items attempted, none failed
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(10000)]
    public async Task T10_BridgeAsyncMethods_DryRun_AllItemsAttempted()
    {
        SetSource(LoadListUnflaggedSource);

        var result = await _asyncifyService.BridgeAsyncMethodsTool(
            reason: "test message",
            targets: [new BatchTarget { FilePath = PathOf("RegionForm.cs"), MethodNames = ["loadList"] }],
            dryRun: true);

        Assert.That(result.IsError, Is.False);
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Summary.Attempted, Is.EqualTo(1));
        Assert.That(result.Summary.Failed, Is.Zero);
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T11 – AddCancellationTokenTool, DryRun=true -> returns without error
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(10000)]
    public async Task T11_AddCancellationToken_DryRun_ReturnsWithoutError()
    {
        SetSource(@"
using System.Threading.Tasks;
public class Svc
{
    public async Task DoWorkAsync() { await Task.Delay(1); }
}", "Svc.cs");

        var result = await _asyncifyService.AddCancellationTokenTool(
            reason: "test message",
            targets: [new BatchTarget { FilePath = PathOf("Svc.cs") }],
            dryRun: true);

        Assert.That(result.IsError, Is.False);
        Assert.That(result, Is.Not.Null);
        Assert.That(result.BreakerOpen, Is.False);
        Assert.That(result.Attempted, Is.EqualTo(1));
        Assert.That(result.Succeeded, Is.EqualTo(1));
        Assert.That(result.Failed, Is.EqualTo(0));
        Assert.That(result.Skipped, Is.EqualTo(0));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T12 – PropagateCancellationTokenTool, empty targets -> 0 attempted, success
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(10000)]
    public async Task T12_PropagateCancellationToken_EmptyTargets_ZeroAttempted()
    {
        SetSource("public class C { public void M() {} }", "C.cs");

        var result = await _asyncifyService.PropagateCancellationTokenTool(
            reason: "test message",
            targets: [],
            dryRun: true);

        Assert.That(result.IsError, Is.False);
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Attempted, Is.Zero);
        Assert.That(result.BreakerOpen, Is.False);
    }

    // Route 19: PropagateCancellationTokenCore copies the batch Facts onto the BatchResultSummary that reaches the wire.
    // The target file is in neither the solution nor on disk, so the dry-run loop records it with its FileNotFoundHint.
    [Test, CancelAfter(10000)]
    public async Task PropagateCancellationTokenTool_MissingFile_KeepsFacts()
    {
        SetSource("public class C { public void M() {} }", "C.cs");

        var result = await _asyncifyService.PropagateCancellationTokenTool(
            reason: "test message",
            targets: [new BatchTarget { FilePath = Path.Combine(_tempDir, "NoSuchFile.cs") }],
            dryRun: true);

        // The single target failed, so the envelope is an error; its payload (the summary) still carries the facts.
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Facts.OfType<FileNotFoundHint>().Select(h => h.Key),
            Does.Contain(FileNotFoundHintKey.NoSimilarName));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T13 – ExtractEventHandlersTool, DryRun=true, missing ContextSnippet -> failed items
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(10000)]
    public async Task T13_ExtractEventHandlers_MissingContextSnippet_ReturnsFailed()
    {
        SetSource(LoadListUnflaggedSource);

        var result = await _asyncifyService.ExtractEventHandlersTool(
            reason: "test message",
            targets:
            [
                new HandlerExtractTarget
                {
                    FilePath = PathOf("RegionForm.cs"),
                    NewMethodName = "DoSearch",
                    ContextSnippet = "",   // intentionally empty -> validation failure
                }
            ],
            dryRun: true);

        Assert.That(ServiceError.IsError(result), Is.True);
        Assert.That(result.Code, Is.EqualTo(FailureCode.AllItemsFailed));
        Assert.That(result.Failed, Is.EqualTo(1),
            "An empty ContextSnippet should produce one failed item.");
        Assert.That(result.Failures, Is.Not.Empty);
        Assert.That(result.Failures[0].Reason, Does.Contain("ContextSnippet"));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T14 – UpliftCallersTool, empty targets -> 0 attempted, SuggestedPropagateTargets empty
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(5000)]
    public async Task T14_UpliftCallers_EmptyTargets_ZeroAttempted()
    {
        SetSource("public class C { public void M() {} }", "C.cs");

        var result = await _asyncifyService.UpliftCallersTool(reason: "test message", targets: []);

        Assert.That(result.IsError, Is.False);
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Summary.Attempted, Is.Zero);
        Assert.That(result.SuggestedPropagateTargets, Is.Empty);
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T15 – EventHandlersToAsyncTool, no solution -> SolutionNotLoaded
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(5000)]
    public async Task T15_EventHandlersToAsync_NoSolution_ReturnsSolutionNotLoaded()
    {
        var result = await ServiceError.ExpectAsync(() => _asyncifyService.EventHandlersToAsyncTool(reason: "test message"));

        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.SolutionNotLoaded));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T16 – AsyncifyTool with maxIterations/maxRuntimeSeconds params, no solution -> SolutionNotLoaded
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(5000)]
    public async Task T16_Asyncify_WithLimitParams_NoSolution_ReturnsSolutionNotLoaded()
    {
        var result = await ServiceError.ExpectAsync(() => _asyncifyService.AsyncifyTool(reason: "test message", maxRuntimeSeconds: 30, maxIterations: 10));

        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.SolutionNotLoaded));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T17 – UpliftCallersTool, qualified static call -> type qualifier preserved
    // Regression: callers using FooType.BridgedMethod(args) were incorrectly
    // rewritten to BridgedMethodAsync(args) (qualifier stripped).
    // ══════════════════════════════════════════════════════════════════════════

    private const string QualifiedStaticCallSource = @"
using System;
using System.Threading;
using System.Threading.Tasks;

public class CallerClass
{
    public void DoWork()
    {
        Service.SyncMethod(""arg"");
    }
}

public static class Service
{
    [Obsolete(""Asyncify-bridge: call SyncMethodAsync instead."", false)]
    public static void SyncMethod(string arg)
    {
        SyncMethodAsync(arg).GetAwaiter().GetResult();
    }

    public static async Task SyncMethodAsync(string arg, CancellationToken cancellationToken = default)
    {
        await Task.Delay(1, cancellationToken);
    }
}
";

    private const string ChainedCallSource = @"
using System;
using System.Threading;
using System.Threading.Tasks;
public class CallerClass
{
    public string LoadTrimmed() { return DataHelper.GetData().Trim(); }
}
public static class DataHelper
{
    [Obsolete(""Asyncify-bridge: call GetDataAsync instead."", false)]
    public static string GetData() { return GetDataAsync().GetAwaiter().GetResult(); }
    public static async Task<string> GetDataAsync(CancellationToken cancellationToken = default)
    { await Task.Delay(1, cancellationToken); return string.Empty; }
}
";

    [Test, CancelAfter(30000)]
    public async Task T18_UpliftCallers_ChainedMemberAccess_AwaitIsParenthesised()
    {
        SetSource(ChainedCallSource, "Chained.cs");

        var result = await _asyncifyService.UpliftCallersTool(
            reason: "test message",
            targets: [new UpliftTarget { BridgedMethodName = "GetData" }],
            maxCallersPerMethod: 5,
            dryRun: false,
            propagateCancellationTokens: false);

        Assert.That(result.IsError, Is.False);

        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var doc = solution?.Projects.SelectMany(p => p.Documents)
            .FirstOrDefault(d => string.Equals(d.FilePath, PathOf("Chained.cs"), StringComparison.OrdinalIgnoreCase));
        Assert.That(doc, Is.Not.Null);
        var text = (await doc!.GetTextAsync()).ToString();

        // The await must be wrapped in parens so the member access binds to the awaited value:
        //   (await GetDataAsync(cancellationToken)).Trim()
        // not:
        //   await GetDataAsync(cancellationToken).Trim()
        Assert.That(text, Does.Contain("(await "),
            "chained await must be parenthesised: `(await GetDataAsync(...)).Member`.");
        Assert.That(text, Does.Not.Contain("await DataHelper.GetDataAsync(cancellationToken)."),
            "bare `await GetDataAsync(cancellationToken).Member` must not appear - parens required.");
        Assert.That(text, Does.Not.Contain("await GetDataAsync(cancellationToken)."),
            "bare `await GetDataAsync(cancellationToken).Member` must not appear - parens required.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T19 – AsyncifyTool macro, default params, Score=49 candidate -> Phase 2 skips it
    // Verifies the lower boundary: a candidate one point below DefaultScoreThreshold=50
    // is found by Phase 2 but excluded, so Phase 3 (uplift) is never entered.
    // ══════════════════════════════════════════════════════════════════════════

    // Score=49 -> one point below the aligned DefaultScoreThreshold=50.
    private const string LoadListLowScoreSource = """
        public class RegionForm
        {
            private static object regionListBindingSource;

            [MigrationCandidate("AsyncBridgeCandidate", Score = 49, Reason = "calls-CommonSearch:30 static:5 service-class:14", FlaggedDate = "2026-05-28")]
            private void loadList()
            {
                regionListBindingSource = CommonSearch.search(TripRegion.listAllSQL);
            }

            private static class CommonSearch { public static object search(string sql) => sql; }
            private static class TripRegion { public static string listAllSQL = "SELECT * FROM TripRegion"; }
        }
        """ + "\n" + AttrStub;

    [Test, CancelAfter(15000)]
    public async Task T19_Asyncify_DefaultParams_Score49BelowThreshold_NoUplift()
    {
        // loadList has Score=49, one below DefaultScoreThreshold=50 -> must not be bridged.
        SetSource(LoadListLowScoreSource);

        var result = await _asyncifyService.AsyncifyTool(reason: "test message");

        Assert.That(result.IsError, Is.False);
        Assert.That(result, Is.Not.Null);

        Assert.That(result.Succeeded, Is.Zero,
            "loadList (Score=49) is below scoreThreshold=50 and must not be bridged.");

        Assert.That(result.MinCandidateScore, Is.EqualTo(49),
            "Phase 2 saw the Score=49 candidate but excluded it - MinCandidateScore should be 49.");

        Assert.That(result.Directive, Does.Contain("scoreThreshold").And.Contain("49"),
            "Directive must cite both the scoreThreshold and the candidate's score of 49.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T20 – AsyncifyTool macro, default params, Score=70 candidate with a caller ->
    //        Phase 2 bridges, Phase 3 uplifts the caller
    // Confirms the full pipeline runs when the candidate score meets the threshold.
    // ══════════════════════════════════════════════════════════════════════════

    private const string LoadListHighScoreWithCallerSource = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;

        public class RegionForm
        {
            private static object regionListBindingSource;

            [MigrationCandidate("AsyncBridgeCandidate", Score = 70, Reason = "calls-CommonSearch:70", FlaggedDate = "2026-06-01")]
            public void loadList()
            {
                regionListBindingSource = CommonSearch.search(TripRegion.listAllSQL);
            }

            private static class CommonSearch { public static object search(string sql) => sql; }
            private static class TripRegion { public static string listAllSQL = "SELECT * FROM TripRegion"; }
        }

        public class CallerClass
        {
            private RegionForm _form = new RegionForm();
            public void DoWork() { _form.loadList(); }
        }
        """ + "\n" + AttrStub;

    [Test, CancelAfter(60000)]
    public async Task T20_Asyncify_DefaultParams_Score70WithCaller_BridgesAndUpliftsCallers()
    {
        SetSource(LoadListHighScoreWithCallerSource);

        var result = await _asyncifyService.AsyncifyTool(reason: "test message");

        Assert.That(result.IsError, Is.False);
        Assert.That(result, Is.Not.Null);

        // Phase 2 bridges loadList (Score=70 ≥ scoreThreshold=60).
        // Phase 3 uplifts CallerClass.DoWork -> the caller of the bridge wrapper.
        Assert.That(result.Succeeded, Is.GreaterThanOrEqualTo(2),
            "Expected ≥ 2 successes: Phase 2 bridge (loadList) + Phase 3 uplift (DoWork). " +
            $"Directive: {result.Directive}");

        // Verify the workspace reflects both the bridge and the uplift.
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var doc = solution?.Projects
            .SelectMany(p => p.Documents)
            .FirstOrDefault(d => string.Equals(d.FilePath, PathOf("RegionForm.cs"), StringComparison.OrdinalIgnoreCase));

        Assert.That(doc, Is.Not.Null, "RegionForm.cs must be present in the workspace.");
        var updatedSource = (await doc!.GetTextAsync()).ToString();

        Assert.That(updatedSource, Does.Contain("loadListAsync"),
            "Phase 2 bridge must produce loadListAsync.");
        Assert.That(updatedSource, Does.Contain("DoWorkAsync"),
            "Phase 3 uplift must produce DoWorkAsync as the async version of DoWork.");
    }

    // Phase 3b: an AsyncHandlerCandidate flag on an already-async handler is stripped, but the strip write is refused
    // because the file is read-only. The per-item Reason is not on the AsyncifyTool result; it is written to the
    // operation blob, so the assertion reads the blob JSON.
    [Test, CancelAfter(60000)]
    public async Task T22_Asyncify_HandlerConvert_StaleFlagStripWriteRefused_ReasonCarriesCleanupNote()
    {
        UseRealManager();
        var source = """
            using System;
            using System.Threading.Tasks;

            public class RegionForm
            {
                [MigrationCandidate("AsyncHandlerCandidate", Score = 70, Reason = "stale flag on async handler", FlaggedDate = "2026-06-01")]
                public async void OnClick(object s, EventArgs e)
                {
                    await Task.Delay(0);
                }
            }
            """ + "\n" + AttrStub;

        SetSource(source);
        var path = PathOf("RegionForm.cs");
        File.SetAttributes(path, FileAttributes.ReadOnly);

        try
        {
            var result = await _asyncifyService.AsyncifyTool(reason: "test message");

            Assert.That(result.IsError, Is.False);
            Assert.That(result, Is.Not.Null);
            Assert.That(result.PhaseBreakdown!.Handler.Skipped, Is.EqualTo(1),
                "The handler phase must reach the stale-flag branch for OnClick.");

            var blobPath = OperationBlobWriter.FindBlobPath(result.ChangeId, _tempDir);
            Assert.That(blobPath, Is.Not.Null.And.Not.Empty, "The operation blob for the run must be written under the temp solution root.");

            var blobText = File.ReadAllText(blobPath!);
            Assert.That(blobText, Does.Contain("stale-flag: already async - the stale flag was not removed (cleanup write refused: "),
                "The skipped OnClick item must carry the cleanup-refusal note.");
            Assert.That(blobText, Does.Not.Contain("already async - stripped"),
                "A refused cleanup write must not report the stale flag as stripped.");
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    // Phase 3b: a non-void handler flagged AsyncHandlerCandidate makes ConvertEventHandlerCallerToAsyncVoidAsync
    // throw (only void methods convert to async void), so the item must count as Failed with a FailureDetail.
    [Test, CancelAfter(60000)]
    public async Task T23_Asyncify_HandlerConvert_NonVoidHandler_CountsAsFailedWithFailureDetail()
    {
        var source = """
            using System;
            using System.Threading.Tasks;

            public class RegionForm
            {
                [MigrationCandidate("AsyncHandlerCandidate", Score = 70, Reason = "non-void handler", FlaggedDate = "2026-06-01")]
                public int OnClick(object s, EventArgs e)
                {
                    return 1;
                }
            }
            """ + "\n" + AttrStub;

        SetSource(source);

        var result = await _asyncifyService.AsyncifyTool(reason: "test message");

        Assert.That(ServiceError.IsError(result), Is.True);
        Assert.That(result.Code, Is.EqualTo(FailureCode.AllItemsFailed));
        Assert.That(result.PhaseBreakdown!.Handler.Failed, Is.EqualTo(1),
            "The non-void OnClick handler must count as a failed Handler item.");
        Assert.That(result.Failures, Has.Count.EqualTo(1),
            "The failure must be reported as a FailureDetail on the result.");

        var failure = result.Failures[0];
        Assert.That(failure.MethodName, Is.EqualTo("OnClick"));
        Assert.That(failure.Outcome, Is.EqualTo(ItemRecordOutcome.Failed));
        Assert.That(failure.Reason, Is.Not.Null.And.Not.Empty);
    }

    // Phase 3b: a convertible handler (its sync bridge call gets an async sibling) whose in-place write is refused
    // because the file is read-only. The conversion succeeds; only the write fails, so the item must be Failed.
    [Test, CancelAfter(60000)]
    public async Task T24_Asyncify_HandlerConvert_WriteRefused_IsFailedNotSucceeded()
    {
        UseRealManager();
        var source = """
            using System;
            using System.Threading.Tasks;

            public class RegionForm
            {
                [MigrationCandidate("AsyncHandlerCandidate", Score = 70, Reason = "blocking handler", FlaggedDate = "2026-06-01")]
                public void OnClick(object s, EventArgs e)
                {
                    LoadTrips();
                }

                [System.Obsolete("Asyncify-bridge: call LoadTripsAsync instead.")]
                public void LoadTrips() { }

                public Task LoadTripsAsync() => Task.CompletedTask;
            }
            """ + "\n" + AttrStub;

        SetSource(source);
        var path = PathOf("RegionForm.cs");
        File.SetAttributes(path, FileAttributes.ReadOnly);

        try
        {
            var result = await _asyncifyService.AsyncifyTool(reason: "test message");

            Assert.That(ServiceError.IsError(result), Is.True);
            Assert.That(result.Code, Is.EqualTo(FailureCode.AllItemsFailed));
            Assert.That(result.PhaseBreakdown!.Handler.Succeeded, Is.EqualTo(0),
                "A refused write must not count the OnClick handler as Succeeded.");
            Assert.That(result.PhaseBreakdown.Handler.Failed, Is.EqualTo(1),
                "A refused write must count the OnClick handler as Failed.");
            Assert.That(result.Failures, Has.Count.EqualTo(1),
                "The refused write must surface as one FailureDetail.");

            var reason = result.Failures[0].Reason;
            TestContext.Out.WriteLine($"T24 Failure Reason: {reason}");
            Assert.That(reason, Is.Not.Null.And.Not.Empty,
                $"The FailureDetail Reason must name the cause. Reason was: {reason}");
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    // Phase 3a: a HandlerToAsyncCandidate-flagged handler whose bridge write is refused because the file is
    // read-only (no ValidationResult). The conversion succeeds; only the write fails, so the item must be Failed
    // and the file on disk must be unchanged.
    [Test, CancelAfter(60000)]
    public async Task T26_Asyncify_HandlerToAsyncBridge_WriteRefused_IsFailedNotSucceeded()
    {
        var source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            public class TripService
            {
                [MigrationCandidate("HandlerToAsyncCandidate", Score = 70, Reason = "extracted handler body", FlaggedDate = "2026-06-01")]
                public int GetTrips(int companyId)
                {
                    return companyId;
                }
            }
            """ + "\n" + AttrStub;

        SetSource(source, "TripService.cs");
        var path = PathOf("TripService.cs");
        var before = await _workspaceManager.ReadCommittedTextAsync(path);
        Assert.That(before, Is.Not.Null, "The fixture document must be in the workspace.");

        var ledger = _workspaceManager.OperationLedger;
        var otherFilePath = _workspaceManager.ResolveFromWire(PathOf("Other.cs")).Absolute;
        var opened = ledger.TryOpen(
            "Asyncify_Test",
            [
                new CallSiteLedgerEntry
                {
                    EntryId = "entry-1",
                    FilePath = otherFilePath,
                    Line = 1,
                    BrokenExpression = "x.Foo()",
                    OldStaticType = "ClassA",
                    Status = CallSiteStatus.Ambiguous,
                },
            ],
            out var rejection);
        Assert.That(opened, Is.True, rejection);

        var result = await _asyncifyService.AsyncifyTool(reason: "test message");

        Assert.That(ServiceError.IsError(result), Is.True);
        Assert.That(result.Code, Is.EqualTo(FailureCode.AllItemsFailed));
        Assert.That(result.PhaseBreakdown!.HandlerToAsync.Succeeded, Is.EqualTo(0),
            "A refused write must not count the GetTrips handler as Succeeded in Phase 3a.");
        Assert.That(result.PhaseBreakdown.HandlerToAsync.Failed, Is.EqualTo(1),
            "A refused write must count the GetTrips handler as Failed in Phase 3a.");
        Assert.That(result.Failures, Has.Count.EqualTo(1),
            "The refused write must surface as one FailureDetail. Reasons: " + string.Join(" | ", result.Failures.Select(f => $"{f.FilePath}: {f.Reason}")));

        var reason = result.Failures[0].Reason;
        TestContext.Out.WriteLine($"T26 Failure Reason: {reason}");
        Assert.That(reason, Is.Not.Null.And.Not.Empty,
            $"The FailureDetail Reason must name the cause. Reason was: {reason}");
        Assert.That(reason, Does.Contain("Write refused"),
            $"The Reason must come from the Phase 3a write-refused branch. Reason was: {reason}");
        Assert.That((await _workspaceManager.ReadCommittedTextAsync(path)), Is.EqualTo(before),
            "A refused write must leave the committed text unchanged.");
    }

    // Phase 3b: the same convertible handler as T24, but the write is refused by an open scoped operation ledger
    // (ScopedLedgerBlocked) because RegionForm.cs is not tracked by the ledger. The refusal returns IsError with a
    // null ValidationResult, so the item must be Failed, not Succeeded.
    [Test, CancelAfter(60000)]
    public async Task T25_Asyncify_HandlerConvert_LedgerRefusedWrite_IsFailedNotSucceeded()
    {
        var source = """
            using System;
            using System.Threading.Tasks;

            public class RegionForm
            {
                [MigrationCandidate("AsyncHandlerCandidate", Score = 70, Reason = "blocking handler", FlaggedDate = "2026-06-01")]
                public void OnClick(object s, EventArgs e)
                {
                    LoadTrips();
                }

                [System.Obsolete("Asyncify-bridge: call LoadTripsAsync instead.")]
                public void LoadTrips() { }

                public Task LoadTripsAsync() => Task.CompletedTask;
            }
            """ + "\n" + AttrStub;

        SetSource(source);

        var ledger = _workspaceManager.OperationLedger;
        var otherFilePath = _workspaceManager.ResolveFromWire(PathOf("Other.cs")).Absolute;
        var opened = ledger.TryOpen(
            "Asyncify_Test",
            [
                new CallSiteLedgerEntry
                {
                    EntryId = "entry-1",
                    FilePath = otherFilePath,
                    Line = 1,
                    BrokenExpression = "x.Foo()",
                    OldStaticType = "ClassA",
                    Status = CallSiteStatus.Ambiguous,
                },
            ],
            out var rejection);
        Assert.That(opened, Is.True, rejection);

        var result = await _asyncifyService.AsyncifyTool(reason: "test message");

        Assert.That(ServiceError.IsError(result), Is.True);
        Assert.That(result.Code, Is.EqualTo(FailureCode.AllItemsFailed));
        Assert.That(result.PhaseBreakdown!.Handler.Succeeded, Is.EqualTo(0),
            "A ledger-refused write must not count the OnClick handler as Succeeded.");
        Assert.That(result.PhaseBreakdown.Handler.Failed, Is.EqualTo(1),
            "A ledger-refused write must count the OnClick handler as Failed.");
        Assert.That(result.Failures, Has.Count.EqualTo(1),
            "The ledger-refused write must surface as one FailureDetail.");

        var reason = result.Failures[0].Reason;
        TestContext.Out.WriteLine($"T25 Failure Reason: {reason}");
        Assert.That(reason, Is.Not.Null.And.Not.Empty,
            $"The FailureDetail Reason must name the cause. Reason was: {reason}");
    }

    // Flag-phase fixture: both methods score 55 ("blocking-calls:40 service-class:15"), above the default minScore of 50,
    // and no method name collides with an async overload, so only the refused write can make an item Failed.
    private const string FlagPhaseSource = """
        using System.Threading.Tasks;

        public class OrderService
        {
            public int LoadOne(Task<int> t) { return t.Result; }

            public int LoadTwo(Task<int> t)
            {
                return t.Result;
            }
        }
        """;

    private static FlagCandidateTarget LoadOneTarget(string filePath) => new FlagCandidateTarget
    {
        FilePath = filePath,
        MethodName = "LoadOne",
        Pattern = "AsyncBridgeCandidate",
        Score = 55,
        Reason = "blocking-calls:40 service-class:15",
    };

    // Opens a scoped operation ledger that tracks only Other.cs, so every write to the fixture files is refused
    // (ScopedLedgerBlocked: IsError with a null ValidationResult).
    private void OpenLedgerThatRefusesFixtureWrites()
    {
        var ledger = _workspaceManager.OperationLedger;
        var otherFilePath = _workspaceManager.ResolveFromWire(PathOf("Other.cs")).Absolute;
        var opened = ledger.TryOpen(
            "Asyncify_Test",
            [
                new CallSiteLedgerEntry
                {
                    EntryId = "entry-1",
                    FilePath = otherFilePath,
                    Line = 1,
                    BrokenExpression = "x.Foo()",
                    OldStaticType = "ClassA",
                    Status = CallSiteStatus.Ambiguous,
                },
            ],
            out var rejection);
        Assert.That(opened, Is.True, rejection);
    }

    // Standalone FlagAsyncMigrationCandidates, scope=project (applyResult1126): the flag write is refused, so no
    // flagged method may be Succeeded and each must be Failed with the refusal in its FailureDetail.
    [Test, CancelAfter(60000)]
    public async Task T27_FlagAsyncMigrationCandidates_ProjectScope_WriteRefused_IsFailedNotSucceeded()
    {
        SetSource(FlagPhaseSource, "OrderService.cs");
        var before = await _workspaceManager.ReadCommittedTextAsync(PathOf("OrderService.cs"));
        Assert.That(before, Is.Not.Null, "The fixture document must be in the workspace.");
        OpenLedgerThatRefusesFixtureWrites();

        var result = await _asyncifyService.FlagAsyncMigrationCandidates(scope: "project", projectName: "TestProj");

        Assert.That(result.IsError, Is.True, result.Directive);
        Assert.That(result.Code, Is.EqualTo(FailureCode.AllItemsFailed));
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Succeeded, Is.EqualTo(0),
            "A refused write must not count the flagged methods as Succeeded.");
        Assert.That(result.Failed, Is.EqualTo(2),
            "Both flagged methods (LoadOne, LoadTwo) must be counted Failed when the write is refused.");
        Assert.That(result.Failures, Has.Count.EqualTo(2));
        Assert.That(result.Failures.Select(f => f.Reason), Has.All.Contain("Write refused"),
            "The Reason must come from the write-refused branch. Reasons: " + string.Join(" | ", result.Failures.Select(f => f.Reason)));
        Assert.That((await _workspaceManager.ReadCommittedTextAsync(PathOf("OrderService.cs"))), Is.EqualTo(before),
            "A refused write must leave the committed text unchanged.");
    }

    // Standalone FlagAsyncMigrationCandidates, scope=targets (applyResult1223): the item is recorded Succeeded before the
    // write, then the refused write must flip it to Failed and move the counter.
    [Test, CancelAfter(60000)]
    public async Task T28_FlagAsyncMigrationCandidates_TargetsScope_WriteRefused_IsFailedNotSucceeded()
    {
        SetSource(FlagPhaseSource, "OrderService.cs");
        var before = await _workspaceManager.ReadCommittedTextAsync(PathOf("OrderService.cs"));
        Assert.That(before, Is.Not.Null, "The fixture document must be in the workspace.");
        OpenLedgerThatRefusesFixtureWrites();

        var result = await _asyncifyService.FlagAsyncMigrationCandidates(
            scope: "targets",
            flagTargets: [LoadOneTarget(PathOf("OrderService.cs"))]);

        Assert.That(result.IsError, Is.True, result.Directive);
        Assert.That(result.Code, Is.EqualTo(FailureCode.AllItemsFailed));
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Succeeded, Is.EqualTo(0),
            "A refused write must not leave the flagged method counted as Succeeded.");
        Assert.That(result.Failed, Is.EqualTo(1));
        Assert.That(result.Failures, Has.Count.EqualTo(1));
        Assert.That(result.Failures[0].Reason, Does.Contain("Write refused"),
            "Reason was: " + result.Failures[0].Reason);
        Assert.That((await _workspaceManager.ReadCommittedTextAsync(PathOf("OrderService.cs"))), Is.EqualTo(before),
            "A refused write must leave the committed text unchanged.");
    }

    // Asyncify macro Phase 1 with discovery (applyResult1317): the flag write is refused, so PhaseBreakdown.Flag must
    // report the two discovered methods as Failed, not Succeeded.
    [Test, CancelAfter(60000)]
    public async Task T29_Asyncify_FlagPhaseDiscovery_WriteRefused_IsFailedNotSucceeded()
    {
        SetSource(FlagPhaseSource, "OrderService.cs");
        var before = await _workspaceManager.ReadCommittedTextAsync(PathOf("OrderService.cs"));
        Assert.That(before, Is.Not.Null, "The fixture document must be in the workspace.");
        OpenLedgerThatRefusesFixtureWrites();

        var result = await _asyncifyService.AsyncifyTool(reason: "test message");

        Assert.That(ServiceError.IsError(result), Is.True);
        Assert.That(result.Code, Is.EqualTo(FailureCode.AllItemsFailed));
        Assert.That(result.PhaseBreakdown!.Flag.Succeeded, Is.EqualTo(0),
            "A refused write must not count the discovered methods as Succeeded in Phase 1.");
        Assert.That(result.PhaseBreakdown.Flag.Failed, Is.EqualTo(2),
            "A refused write must count both discovered methods as Failed in Phase 1.");
        Assert.That(result.Failures.Select(f => f.Reason), Has.Some.Contain("Write refused"),
            "Reasons: " + string.Join(" | ", result.Failures.Select(f => f.Reason)));
        Assert.That((await _workspaceManager.ReadCommittedTextAsync(PathOf("OrderService.cs"))), Is.EqualTo(before),
            "A refused write must leave the committed text unchanged.");
    }

    // Asyncify macro Phase 1 with explicit methodTargets (applyResult1421): same expectation as T29 for one target.
    [Test, CancelAfter(60000)]
    public async Task T30_Asyncify_FlagPhaseExplicitTargets_WriteRefused_IsFailedNotSucceeded()
    {
        SetSource(FlagPhaseSource, "OrderService.cs");
        var before = await _workspaceManager.ReadCommittedTextAsync(PathOf("OrderService.cs"));
        Assert.That(before, Is.Not.Null, "The fixture document must be in the workspace.");
        OpenLedgerThatRefusesFixtureWrites();

        var result = await _asyncifyService.AsyncifyTool(
            reason: "test message",
            methodTargets: [LoadOneTarget(PathOf("OrderService.cs"))]);

        Assert.That(ServiceError.IsError(result), Is.True);
        Assert.That(result.Code, Is.EqualTo(FailureCode.AllItemsFailed));
        Assert.That(result.PhaseBreakdown!.Flag.Succeeded, Is.EqualTo(0),
            "A refused write must not count the explicit target as Succeeded in Phase 1.");
        Assert.That(result.PhaseBreakdown.Flag.Failed, Is.EqualTo(1),
            "A refused write must count the explicit target as Failed in Phase 1.");
        Assert.That(result.Failures.Select(f => f.Reason), Has.Some.Contain("Write refused"),
            "Reasons: " + string.Join(" | ", result.Failures.Select(f => f.Reason)));
        Assert.That((await _workspaceManager.ReadCommittedTextAsync(PathOf("OrderService.cs"))), Is.EqualTo(before),
            "A refused write must leave the committed text unchanged.");
    }

    [Test, CancelAfter(30000)]
    public async Task T17_UpliftCallers_QualifiedStaticCall_PreservesTypeQualifier()
    {
        SetSource(QualifiedStaticCallSource, "QualifiedCall.cs");

        var result = await _asyncifyService.UpliftCallersTool(
            reason: "test message",
            targets: [new UpliftTarget { BridgedMethodName = "SyncMethod" }],
            maxCallersPerMethod: 5,
            dryRun: false,
            propagateCancellationTokens: true);

        Assert.That(result.IsError, Is.False);
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Summary.Succeeded, Is.EqualTo(1),
            "DoWork should be uplifted as the caller of SyncMethod.");

        // Read back the updated document from the in-memory workspace.
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var doc = solution?.Projects
            .SelectMany(p => p.Documents)
            .FirstOrDefault(d => string.Equals(d.FilePath, PathOf("QualifiedCall.cs"), StringComparison.OrdinalIgnoreCase));

        Assert.That(doc, Is.Not.Null, "QualifiedCall.cs document must exist in workspace after uplift.");
        var sourceText = await doc!.GetTextAsync();
        var updatedSource = sourceText.ToString();

        // The qualifier 'Service.' must be preserved in the rewritten async body.
        Assert.That(updatedSource, Does.Contain("Service.SyncMethodAsync"),
            "Qualified call 'Service.SyncMethod' must be rewritten as 'Service.SyncMethodAsync', not plain 'SyncMethodAsync'.");

        // Confirm the unqualified form is absent from the DoWorkAsync body.
        // (The bridge body 'DoWorkAsync().GetAwaiter().GetResult()' is unqualified, but that is
        //  the caller-bridge call, not the rewritten callee call -> so we check the specific pattern.)
        Assert.That(updatedSource, Does.Not.Contain("await SyncMethodAsync("),
            "Unqualified 'await SyncMethodAsync(' must not appear; the qualifier 'Service.' must be kept.");
    }

    // ----------------------------------------------------------------------------------------------
    // T21 - UpliftCallers byte-exact output per line-ending style. Covers both body-rewrite sites:
    //   CallerClass.Load (sync caller -> ConvertToAsyncBridgeAsync + RewriteCallerAsyncBodyAsync) and
    //   AsyncCaller.RunAsync (already async -> SemanticBridgeCallRewriteAsync).
    // Untouched members keep their text and line terminator ("mixed": the one-line Untouched()
    // keeps its LF in a CRLF file); every changed line takes the file's dominant line ending.
    // ----------------------------------------------------------------------------------------------
    private const string UpliftPinSource = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;

        public class CallerClass
        {
            // Loads data.
            public string Load(int id)
            {
                var raw = DataHelper.GetData(id);
                return DataHelper.GetData(id).Trim() + raw;
            }

            public void Untouched() { var x = 1; }
        }

        public class AsyncCaller
        {
            public async Task RunAsync(CancellationToken ct)
            {
                await Task.Yield();
                var s = DataHelper.GetData(1);
            }
        }

        public static class DataHelper
        {
            [Obsolete("Asyncify-bridge: call GetDataAsync instead.", false)]
            public static string GetData(int id) { return GetDataAsync(id).GetAwaiter().GetResult(); }

            public static async Task<string> GetDataAsync(int id, CancellationToken cancellationToken = default)
            { await Task.Delay(1, cancellationToken); return string.Empty; }
        }

        """;

    private const string UpliftPinExpected = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;

        public class CallerClass
        {
            // Loads data.
            [Obsolete("Asyncify-bridge: call LoadAsync instead.", false)]
            public string Load(int id)
            {
                // Asyncify-bridge: synchronous wrapper over LoadAsync.
                return LoadAsync(id).GetAwaiter().GetResult();
            }

            public async Task<string> LoadAsync(int id, CancellationToken cancellationToken = default)
            {
                var raw = await DataHelper.GetDataAsync(id, cancellationToken);
                return (await DataHelper.GetDataAsync(id, cancellationToken)).Trim() + raw;
            }

            public void Untouched() { var x = 1; }
        }

        public class AsyncCaller
        {
            public async Task RunAsync(CancellationToken ct)
            {
                await Task.Yield();
                var s = await DataHelper.GetDataAsync(1, ct);
            }
        }

        public static class DataHelper
        {
            [Obsolete("Asyncify-bridge: call GetDataAsync instead.", false)]
            public static string GetData(int id) { return GetDataAsync(id).GetAwaiter().GetResult(); }

            public static async Task<string> GetDataAsync(int id, CancellationToken cancellationToken = default)
            { await Task.Delay(1, cancellationToken); return string.Empty; }
        }

        """;

    // "mixed" = CRLF file whose one-line Untouched() member ends in a stray LF.
    private static string WithLineEndings(string template, string style)
    {
        var lf = template.Replace("\r\n", "\n");
        if (style == "mixed")
        {
            return lf.Replace("\n", "\r\n").Replace("{ var x = 1; }\r\n", "{ var x = 1; }\n");
        }

        return lf.Replace("\n", style);
    }

    [TestCase("\n", TestName = "T21_UpliftCallers_ByteExact_LF")]
    [TestCase("\r\n", TestName = "T21_UpliftCallers_ByteExact_CRLF")]
    [TestCase("mixed", TestName = "T21_UpliftCallers_ByteExact_Mixed")]
    [CancelAfter(30000)]
    public async Task T21_UpliftCallers_ByteExact(string style)
    {
        UseRealManager();
        SetSource(WithLineEndings(UpliftPinSource, style), "UpliftPin.cs");

        var result = await _asyncifyService.UpliftCallersTool(
            reason: "test message",
            targets: [new UpliftTarget { BridgedMethodName = "GetData" }],
            maxCallersPerMethod: 5,
            dryRun: false,
            propagateCancellationTokens: true);

        Assert.That(result.IsError, Is.False);
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var doc = solution.Projects.SelectMany(p => p.Documents)
            .First(d => string.Equals(d.FilePath, PathOf("UpliftPin.cs"), StringComparison.OrdinalIgnoreCase));
        var actual = (await doc.GetTextAsync()).ToString();
        var expected = WithLineEndings(UpliftPinExpected, style == "mixed" ? "\r\n" : style); // mixed pre-image is converted uniformly to the resolver target (CRLF)

        if (actual != expected)
        {
            TestContext.Out.WriteLine("ACTUAL:");
            TestContext.Out.WriteLine(actual.Replace("\r", "<CR>").Replace("\n", "<LF>\n"));
        }

        Assert.That(actual, Is.EqualTo(expected).NoClip);
        Assert.That(File.ReadAllText(PathOf("UpliftPin.cs")), Is.EqualTo(expected).NoClip, "disk and workspace must agree");
    }

    // Items read back the way UndoChange / GetOperationDetail do: each element deserialised to OperationItemRecord.
    private List<OperationItemRecord> ReadBlobItems(string changeId)
    {
        var blobPath = OperationBlobWriter.FindBlobPath(changeId, _tempDir);
        Assert.That(blobPath, Is.Not.Null.And.Not.Empty, "The operation blob must be written under the temp solution root.");
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(blobPath!));
        return doc.RootElement.GetProperty("items").EnumerateArray()
            .Select(e => System.Text.Json.JsonSerializer.Deserialize<OperationItemRecord>(e.GetRawText())!)
            .ToList();
    }

    // Punchlist #21: the self-building blob items take AfterSource from the text the write chokepoint wrote (after its EOL
    // pre-pass), not from the proposed text. "mixed" makes the pre-pass observable: the proposed text is not what lands on disk.
    // Both callers are in one file, so the last uplifted item's AfterSource is the final disk text.
    [TestCase("\n", TestName = "T31_UpliftCallers_BlobAfterSourceEqualsDiskText_LF")]
    [TestCase("\r\n", TestName = "T31_UpliftCallers_BlobAfterSourceEqualsDiskText_CRLF")]
    [TestCase("mixed", TestName = "T31_UpliftCallers_BlobAfterSourceEqualsDiskText_Mixed")]
    [CancelAfter(30000)]
    public async Task T31_UpliftCallers_BlobAfterSourceEqualsDiskText(string style)
    {
        UseRealManager();
        SetSource(WithLineEndings(UpliftPinSource, style), "UpliftPin.cs");

        var result = await _asyncifyService.UpliftCallersTool(
            reason: "test message",
            targets: [new UpliftTarget { BridgedMethodName = "GetData" }],
            maxCallersPerMethod: 5,
            dryRun: false,
            propagateCancellationTokens: true);

        Assert.That(result.IsError, Is.False);
        var items = ReadBlobItems(result.Summary.ChangeId).Where(i => i.Outcome == ItemRecordOutcome.Succeeded).ToList();
        Assert.That(items, Is.Not.Empty, "At least one caller must have been uplifted.");
        Assert.That(items.Select(i => i.AfterSource), Has.All.Not.Null, "Every written item records the chokepoint's written text.");
        Assert.That(items.Last().AfterSource, Is.EqualTo(File.ReadAllText(PathOf("UpliftPin.cs"))).NoClip,
            "The last write's AfterSource must equal the text now on disk.");
    }

    // Standalone FlagAsyncMigrationCandidates, scope=project (applyResult1126 site).
    [Test, CancelAfter(60000)]
    public async Task T32_FlagAsyncMigrationCandidates_ProjectScope_BlobAfterSourceEqualsDiskText()
    {
        UseRealManager();
        SetSource(FlagPhaseSource, "OrderService.cs");
        var before = File.ReadAllText(PathOf("OrderService.cs"));

        var result = await _asyncifyService.FlagAsyncMigrationCandidates(scope: "project", projectName: "TestProj");

        Assert.That(!result.IsError, Is.True, result.Directive);
        Assert.That(result.Succeeded, Is.EqualTo(2));
        var items = ReadBlobItems(result.ChangeId).Where(i => i.Outcome == ItemRecordOutcome.Succeeded).ToList();
        var disk = File.ReadAllText(PathOf("OrderService.cs"));
        Assert.That(disk, Is.Not.EqualTo(before), "The flag write must have changed the file.");
        Assert.That(items, Has.Count.EqualTo(2));
        Assert.That(items.Select(i => i.AfterSource), Has.All.EqualTo(disk).NoClip);
        Assert.That(items.Select(i => i.BeforeSource), Has.All.EqualTo(before).NoClip);
    }

    // Standalone FlagAsyncMigrationCandidates, scope=targets (applyResult1223 backfill loop).
    [Test, CancelAfter(60000)]
    public async Task T33_FlagAsyncMigrationCandidates_TargetsScope_BlobAfterSourceEqualsDiskText()
    {
        UseRealManager();
        SetSource(FlagPhaseSource, "OrderService.cs");

        var result = await _asyncifyService.FlagAsyncMigrationCandidates(
            scope: "targets",
            flagTargets: [LoadOneTarget(PathOf("OrderService.cs"))]);

        Assert.That(!result.IsError, Is.True, result.Directive);
        Assert.That(result.Succeeded, Is.EqualTo(1));
        var item = ReadBlobItems(result.ChangeId).Single(i => i.Outcome == ItemRecordOutcome.Succeeded);
        Assert.That(item.AfterSource, Is.EqualTo(File.ReadAllText(PathOf("OrderService.cs"))).NoClip);
    }

    // A refused write wrote nothing: its blob items are Failed and carry no AfterSource.
    [Test, CancelAfter(60000)]
    public async Task T34_FlagAsyncMigrationCandidates_WriteRefused_BlobItemsHaveNoAfterSource()
    {
        UseRealManager();
        SetSource(FlagPhaseSource, "OrderService.cs");
        OpenLedgerThatRefusesFixtureWrites();

        var result = await _asyncifyService.FlagAsyncMigrationCandidates(scope: "project", projectName: "TestProj");

        Assert.That(result.IsError, Is.True, result.Directive);
        Assert.That(result.Code, Is.EqualTo(FailureCode.AllItemsFailed));
        var items = ReadBlobItems(result.ChangeId);
        Assert.That(items, Is.Not.Empty);
        Assert.That(items.Select(i => i.Outcome), Has.All.EqualTo(ItemRecordOutcome.Failed));
        Assert.That(items.Select(i => i.AfterSource), Has.All.Null);
    }

    // Asyncify macro (bridge + uplift phases, engine-built Applied/Uplifted infos): the bridge and the uplift both rewrite
    // RegionForm.cs, so the last written item's AfterSource is the final disk text and every written item has one.
    [Test, CancelAfter(60000)]
    public async Task T35_Asyncify_BridgeAndUpliftPhases_BlobAfterSourceEqualsDiskText()
    {
        UseRealManager();
        SetSource(LoadListHighScoreWithCallerSource);

        var result = await _asyncifyService.AsyncifyTool(reason: "test message");

        Assert.That(result.IsError, Is.False);
        var written = ReadBlobItems(result.ChangeId)
            .Where(i => i.Outcome == ItemRecordOutcome.Succeeded
                && ((i.Reason ?? "").StartsWith("phase:bridge", StringComparison.Ordinal)
                    || (i.Reason ?? "").StartsWith("phase:uplift", StringComparison.Ordinal)))
            .ToList();
        Assert.That(written, Has.Count.GreaterThanOrEqualTo(2), "Bridge (loadList) and uplift (DoWork) must both be recorded.");
        Assert.That(written.Select(i => i.AfterSource), Has.All.Not.Null);
        Assert.That(written.Last().AfterSource, Is.EqualTo(File.ReadAllText(PathOf("RegionForm.cs"))).NoClip);
    }

    // Bridge and uplift items must each carry the file's FIRST (pre-operation) BeforeSource: UndoChange restores one
    // text per file and the last item for a file wins, so every item of a multi-item file shares the first BeforeSource.
    [Test, CancelAfter(60000)]
    public async Task T36_Asyncify_BridgeAndUpliftPhases_FirstBlobItemPerFileCarriesThePreOperationBeforeSource()
    {
        UseRealManager();
        SetSource(LoadListHighScoreWithCallerSource);
        var preOperationRegionForm = File.ReadAllText(PathOf("RegionForm.cs"));

        var result = await _asyncifyService.AsyncifyTool(reason: "test message");

        Assert.That(result.IsError, Is.False);
        var succeeded = ReadBlobItems(result.ChangeId)
            .Where(i => i.Outcome == ItemRecordOutcome.Succeeded)
            .ToList();
        var written = succeeded
            .Where(i => (i.Reason ?? "").StartsWith("phase:bridge", StringComparison.Ordinal)
                || (i.Reason ?? "").StartsWith("phase:uplift", StringComparison.Ordinal))
            .ToList();
        Assert.That(written, Has.Count.GreaterThanOrEqualTo(2), "Bridge (loadList) and uplift (DoWork) must both be recorded.");
        Assert.That(written.Select(i => i.BeforeSource), Has.All.Not.Null);

        var regionFormItems = succeeded.Where(i => Path.GetFileName(i.FilePath) == "RegionForm.cs").ToList();
        Assert.That(regionFormItems, Has.Count.GreaterThanOrEqualTo(2), "The bridge and the uplift both rewrite RegionForm.cs.");
        Assert.That(regionFormItems[0].BeforeSource, Is.EqualTo(preOperationRegionForm).NoClip, "the first item recorded for a file holds its pre-operation text");
    }

    [Test, CancelAfter(60000)]
    public async Task ClearAsyncMigrationCandidateFlags_DiskWriteFails_ReportsWriteFailed()
    {
        UseRealManager();
        SetSource(LoadListFlaggedSource);
        var path = PathOf("RegionForm.cs");
        File.SetAttributes(path, FileAttributes.ReadOnly);

        try
        {
            var result = await ServiceError.ExpectAsync(() => _asyncifyService.ClearAsyncMigrationCandidateFlagsTool(reason: "test message"));

            Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.WriteFailed), result.ToString());
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    // AddCancellationToken records its items as Succeeded before the one batched write. When that disk write fails they
    // must turn Failed, without compiler diagnostics (it is not a compile failure). The second run over the writable
    // file proves the read-only attribute was the only obstacle.
    [Test, CancelAfter(60000)]
    public async Task AddCancellationToken_DiskWriteFails_ItemIsFailedNotSucceeded()
    {
        UseRealManager();
        var source = """
            using System.Threading;
            using System.Threading.Tasks;

            public class Svc
            {
                public async Task DoWorkAsync() { await Task.Delay(1); }
            }
            """.Replace("\r\n", "\n");
        SetSource(source, "Svc.cs");
        var path = PathOf("Svc.cs");
        File.SetAttributes(path, FileAttributes.ReadOnly);

        try
        {
            var data = await _asyncifyService.AddCancellationTokenTool(
                reason: "test message", targets: [new BatchTarget { FilePath = path }], dryRun: false);

            Assert.That(ServiceError.IsError(data), Is.True);
            Assert.That(data.Code, Is.EqualTo(FailureCode.AllItemsFailed));
            Assert.That(data.Failures, Has.Count.EqualTo(1));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(data.Succeeded, Is.Zero, "A failed write must claim no success.");
                Assert.That(data.Failed, Is.EqualTo(1));
                Assert.That(data.Failures[0].Outcome, Is.EqualTo(ItemRecordOutcome.Failed));
                Assert.That(data.Failures[0].CompilerDiagnostics, Is.Null, "A write failure is not a compile failure.");
                Assert.That(ReadBlobItems(data.ChangeId).Select(i => i.Outcome), Is.EqualTo(new[] { ItemRecordOutcome.Failed }));
                Assert.That(File.ReadAllText(path), Is.EqualTo(source));
            }
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }

        var retry = await _asyncifyService.AddCancellationTokenTool(
            reason: "test message", targets: [new BatchTarget { FilePath = path }], dryRun: false);

        Assert.That(retry.IsError, Is.False);
        Assert.That(retry.Succeeded, Is.EqualTo(1));
    }

    [Test, CancelAfter(60000)]
    public async Task ClearAsyncMigrationCandidateFlags_ScopeFile_RemovesTheFlagsInThatFile()
    {
        UseRealManager();
        SetSource(LoadListFlaggedSource);
        var path = PathOf("RegionForm.cs");

        var result = await _asyncifyService.ClearAsyncMigrationCandidateFlagsTool(reason: "test message", scope: ScopeLevel.file, filePath: path);

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Succeeded, Is.GreaterThan(0));
        Assert.That(File.ReadAllText(path), Does.Not.Contain("[MigrationCandidate"));
    }

    [Test, CancelAfter(60000)]
    public async Task ClearAsyncMigrationCandidateFlags_ScopeFileWithoutFilePath_IsInvalidArgument()
    {
        UseRealManager();
        SetSource(LoadListFlaggedSource);

        var result = await ServiceError.ExpectAsync(() => _asyncifyService.ClearAsyncMigrationCandidateFlagsTool(reason: "test message", scope: ScopeLevel.file));

        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument), result.ToString());
    }

    [Test, CancelAfter(60000)]
    public async Task PropagateCt_CancelledAfterFirstWrite_KeepsOperationRecord()
    {
        UseRealManager();
        var files = new[] { "First", "Second" }.Select(name =>
        {
            var source = $$"""
                using System.Threading;
                using System.Threading.Tasks;

                public class {{name}}
                {
                    public async Task RunAsync(CancellationToken cancellationToken)
                    {
                        await SaveAsync();
                    }

                    private Task SaveAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
                }
                """;
            File.WriteAllText(PathOf(name + ".cs"), source);
            return (name + ".cs", source, PathOf(name + ".cs"));
        }).ToArray();
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", PathOf("TestProj.csproj"), [.. files]));
        using var cts = new CancellationTokenSource();

        var summary = await _asyncifyService.PropagateCancellationTokenTool(
            reason: "test message",
            targets: [new BatchTarget { FilePath = PathOf("First.cs") }, new BatchTarget { FilePath = PathOf("Second.cs") }],
            progress: new CancelOnReport(cts),
            cancellationToken: cts.Token);

        Assert.That(cts.IsCancellationRequested, Is.True);
        Assert.That(summary.Succeeded, Is.EqualTo(1));
        var item = ReadBlobItems(summary.ChangeId).Single(i => i.Outcome == ItemRecordOutcome.Succeeded);
        Assert.That(Path.GetFileName((string)item.FilePath), Is.EqualTo("First.cs"));
        Assert.That(_workspaceManager.Breakers.Unrecoverable.IsTripped(), Is.False);
        Assert.That(_workspaceManager.Breakers.Manual.IsTripped(), Is.False);
    }

    // The propagate record must carry the pre-image: without it UndoChange refuses this change, and the record then
    // counts as a newer writer that blocks undoing the earlier change to the same file.
    [Test, CancelAfter(60000)]
    public async Task PropagateCt_UndoChange_RestoresFile_AndTheEarlierChangeCanThenBeUndone()
    {
        UseRealManager();
        var source = """
        using System.Threading;
        using System.Threading.Tasks;

        public class Svc
        {
            public async Task RunAsync(CancellationToken cancellationToken)
            {
                await SaveAsync();
            }

            public async Task OtherAsync()
            {
                await Task.CompletedTask;
            }

            private Task SaveAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        }
        """;
        SetSource(source, "Svc.cs");
        var path = PathOf("Svc.cs");

        // The earlier change targets another method: adding a token to RunAsync would also forward it to SaveAsync,
        // leaving the propagation nothing to write and so nothing to undo.
        var earlier = await _asyncifyService.AddCancellationTokenTool(
            reason: "test message", targets: [new BatchTarget { FilePath = path, MethodNames = ["OtherAsync"] }], dryRun: false);
        Assert.That(earlier.Succeeded, Is.EqualTo(1));
        var afterEarlier = File.ReadAllText(path);
        Assert.That(afterEarlier, Does.Not.Contain("SaveAsync(cancellationToken)"), "The propagation must have something left to forward.");

        var propagated = await _asyncifyService.PropagateCancellationTokenTool(
            reason: "test message", targets: [new BatchTarget { FilePath = path }]);
        Assert.That(propagated.Succeeded, Is.EqualTo(1));
        Assert.That(File.ReadAllText(path), Does.Contain("SaveAsync(cancellationToken)"), "The propagation must have written the file.");

        await UndoAsync(propagated.ChangeId);
        Assert.That(File.ReadAllText(path), Is.EqualTo(afterEarlier));

        await UndoAsync(earlier.ChangeId);
        Assert.That(File.ReadAllText(path), Is.EqualTo(source));
    }

    // Two targets naming one file are two writes, so two record items with different written texts.
    [Test, CancelAfter(60000)]
    public async Task PropagateCt_TwoWritesToOneFile_UndoChangeRestoresTheOriginal()
    {
        UseRealManager();
        var source = """
        using System.Threading;
        using System.Threading.Tasks;

        public class Svc
        {
            public async Task RunAsync(CancellationToken cancellationToken)
            {
                await SaveAsync();
            }

            public async Task RunOtherAsync(CancellationToken cancellationToken)
            {
                await LoadAsync();
            }

            private Task SaveAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

            private Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        }
        """;
        SetSource(source, "Svc.cs");
        var path = PathOf("Svc.cs");

        var propagated = await _asyncifyService.PropagateCancellationTokenTool(
            reason: "test message",
            targets:
            [
                new BatchTarget { FilePath = path, MethodNames = ["RunAsync"] },
            new BatchTarget { FilePath = path, MethodNames = ["RunOtherAsync"] },
            ]);

        Assert.That(propagated.Succeeded, Is.EqualTo(2));
        Assert.That(File.ReadAllText(path), Does.Contain("SaveAsync(cancellationToken)").And.Contain("LoadAsync(cancellationToken)"));

        await UndoAsync(propagated.ChangeId);
        Assert.That(File.ReadAllText(path), Is.EqualTo(source));
    }

    [Test, CancelAfter(60000)]
    public async Task ClearAsyncMigrationCandidateFlags_UndoChange_RestoresTheFlags()
    {
        UseRealManager();
        SetSource(LoadListFlaggedSource);
        var path = PathOf("RegionForm.cs");

        var result = await _asyncifyService.ClearAsyncMigrationCandidateFlagsTool(reason: "test message");
        Assert.That(File.ReadAllText(path), Does.Not.Contain("[MigrationCandidate"));

        await UndoAsync(result.ChangeId);
        Assert.That(File.ReadAllText(path), Is.EqualTo(LoadListFlaggedSource));
    }

    [Test, CancelAfter(60000)]
    public async Task PropagateCt_NothingToForward_IsSkipped_AndUndoChangeIsNotRefused()
    {
        UseRealManager();
        var source = """
        using System.Threading;
        using System.Threading.Tasks;

        public class Svc
        {
            public async Task RunAsync(CancellationToken cancellationToken)
            {
                await Task.CompletedTask;
            }
        }
        """;
        SetSource(source, "Svc.cs");
        var path = PathOf("Svc.cs");

        var propagated = await _asyncifyService.PropagateCancellationTokenTool(
            reason: "test message", targets: [new BatchTarget { FilePath = path }]);

        Assert.That(propagated.Succeeded, Is.Zero);
        Assert.That(propagated.Skipped, Is.EqualTo(1));
        await UndoAsync(propagated.ChangeId);
        Assert.That(File.ReadAllText(path), Is.EqualTo(source));
    }

    // Phase 3b rewrites the migration flags of a handler it cannot convert; those writes are undoable too.
    [Test, CancelAfter(60000)]
    public async Task Asyncify_HandlerConvert_FlagWrites_UndoChangeRestoresTheFile()
    {
        UseRealManager();
        var source = """
            using System;
            using System.Threading.Tasks;

            public class RegionForm
            {
                [MigrationCandidate("AsyncHandlerCandidate", Score = 70, Reason = "non-void handler", FlaggedDate = "2026-06-01")]
                public int OnClick(object s, EventArgs e)
                {
                    return 1;
                }
            }
            """ + "\n" + AttrStub;
        SetSource(source);
        var path = PathOf("RegionForm.cs");

        var result = await _asyncifyService.AsyncifyTool(reason: "test message");

        Assert.That(File.ReadAllText(path), Does.Contain("\"NeedsManualReview\""), "The handler phase must have rewritten the flag.");
        await UndoAsync(result.ChangeId);
        Assert.That(File.ReadAllText(path), Is.EqualTo(source));
    }

    private async Task UndoAsync(string changeId)
    {
        var edit = Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.FileEdits.WorkspaceFileEditService>(_workspaceManager);
        var undo = await edit.UndoChange(new RoslynSentinel.Common.CallContext.ToolCallReason("undo the recorded change"), changeId);
        Assert.That(ServiceError.IsError(undo), Is.False);
    }

    [Test, CancelAfter(60000)]
    public async Task Asyncify_ClientCancelAfterWrites_ReturnsSummary()
    {
        SetSource(LoadListHighScoreWithCallerSource);
        using var cts = new CancellationTokenSource();
        var fake = (FakeWorkspaceManager)_workspaceManager;
        // The uplift phase follows the bridge write; the cancel is thrown from its first solution read.
        fake.OnSolutionRead = () =>
        {
            if (Environment.StackTrace.Contains("RunUpliftPhaseAsync"))
            {
                cts.Cancel();
                throw new OperationCanceledException(cts.Token);
            }
        };

        var summary = await _asyncifyService.AsyncifyTool(reason: "test message", cancellationToken: cts.Token);

        Assert.That(cts.IsCancellationRequested, Is.True, "The cancel point in the uplift phase was not reached.");
        Assert.That(summary.Succeeded, Is.GreaterThanOrEqualTo(1));
    }

    private sealed class CancelOnReport(CancellationTokenSource cts) : IProgress<EngineProgress>
    {
        public void Report(EngineProgress value) => cts.Cancel();
    }
}
