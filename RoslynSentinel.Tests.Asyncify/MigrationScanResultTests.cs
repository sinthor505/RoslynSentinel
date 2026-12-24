using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Advanced.Migration;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Snippets;
using RoslynSentinel.Services.Advanced.Asyncify;
using RoslynSentinel.Services.Basic.Docs;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;
using RoslynSentinel.Services.Advanced.Analysis;
using RoslynSentinel.Services.Advanced.Scan;
using RoslynSentinel.Tools.Core.Envelope;

#pragma warning disable CS8618

namespace RoslynSentinel.Tests.Asyncify;

/// <summary>
/// Tests for the migration-scan result-handling spec (v2):
///   T1  – summarize=true returns MigrationScanSummary with all 5 bucket keys.
///   T2  – paginated scan (inline, fits) sets TotalCandidates / NextOffset; the last page has no NextOffset.
///   T3  – ~9 KB result (~50-60 candidates) stays inline (threshold regression anchor).
///   T4  – genuinely large page is still returned inline by the tool (the result marshaller, not run here, offloads it).
///   T5  – get_large_result reads T4's file, paging works, TotalCandidates matches.
///   T6  – full absolute filePath gives the same records as filename-only input.
///   T7  – filePath matching nothing -> IsSuccess=false, ErrorCode="InvalidArgument".
///   T8  – get_async_migration_progress, no solution -> ErrorCode="SolutionNotLoaded".
///   T9  – get_async_migration_progress, forced exception -> ErrorCode="Exception", Detail non-empty.
/// </summary>
[TestFixture]
[Category("AsyncifyTools")] // sentinel:auto-category
// TODO: stays on AsyncifyTools: custom construction, a direct service call would skip ThrowIfOpen() (plan_tool_tests_codemod_retarget)
public class MigrationScanResultTests
{
    private IWorkspaceManager _workspaceManager;
    private AsyncOptimizationEngine _asyncOptimizationEngine;
    private AntiPatternEngine _antiPatternEngine;
    private DiffEngine _diffEngine;
    private QualityService _qualityTools;
    private AsyncifyTools _asyncifyTools;
    private ScanService _scanTools;
    private WorkspaceServiceSet _workspaceTools;
    private string _tempDir;

    // ── attribute stub included in every source snippet ──────────────────────
    private const string AttrStub = """
        internal sealed class MigrationCandidateAttribute : System.Attribute
        {
            public MigrationCandidateAttribute(string p) {}
            public int Score { get; set; }
            public string? Reason { get; set; }
            public string? FlaggedDate { get; set; }
        }
        """;

    [SetUp]
    public void SetUp()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _asyncOptimizationEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AsyncOptimizationEngine(_workspaceManager);
        _antiPatternEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AntiPatternEngine(_workspaceManager);
        _diffEngine = Support.Basic.TestEngines.DiffEngine();

        _qualityTools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Analysis.QualityService>(_workspaceManager);

        // The async-migration scan/progress tools moved from QualityTools to
        // AsyncifyTools during the Basic/Advanced server split.
        var validationEngine = Support.Basic.TestEngines.ValidationEngine(
            _workspaceManager, Support.Basic.TestEngines.DiffEngine(), NullLogger<ValidationEngine>.Instance);
        _asyncifyTools = new AsyncifyTools(new RoslynSentinel.Services.Advanced.Asyncify.AsyncifyService(
            _antiPatternEngine,
            _asyncOptimizationEngine,
            RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AsyncBatchEngine(
                _workspaceManager,
                _asyncOptimizationEngine,
                validationEngine,
                _antiPatternEngine,
                new MigrationLedger(),
                NullLogger<AsyncBatchEngine>.Instance),
            Support.Basic.TestEngines.MsToolAugmentEngine(_workspaceManager),
            _workspaceManager,
            validationEngine,
            new FailureRouter(ToolGraph.Empty),
            new MigrationLedger(),
            NullLogger<AsyncifyTools>.Instance), _workspaceManager, NullLogger<AsyncifyTools>.Instance);

        var config = Support.Basic.TestEngines.SentinelConfiguration();
        var symbolNavEngine = Support.Basic.TestEngines.SymbolNavigationEngine(_workspaceManager, NullLogger<SymbolNavigationEngine>.Instance);
        _scanTools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Scan.ScanService>(_workspaceManager);

        _workspaceTools = Support.Basic.WorkspaceServiceSetFactory.Create(_workspaceManager, Support.Basic.TestEngines.ValidationEngine(_workspaceManager, Support.Basic.TestEngines.DiffEngine(), NullLogger<ValidationEngine>.Instance), Support.Basic.TestEngines.DiffEngine(), Support.Basic.TestEngines.DiagnosticEngine(_workspaceManager), Support.Basic.TestEngines.StructuralRefinementEngine(_workspaceManager, config), config, NullLogger<WorkspaceTools>.Instance, Support.Basic.TestEngines.BuildEngine(_workspaceManager, Support.Basic.TestEngines.DiagnosticEngine(_workspaceManager)), symbolNavEngine, Support.Basic.TestEngines.TestRunEngine(_workspaceManager), Support.Basic.TestTools.WorkspaceReadNavigationService(_workspaceManager, NullLogger<WorkspaceReadNavigationService>.Instance));

        // Create a temp dir so GetSolutionRoot() returns a valid path for file-write tests.
        _tempDir = Path.Combine(Path.GetTempPath(), "MigrationScanResultTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        // Point the workspace at a fake solution path inside the temp dir.
        _workspaceManager.SolutionPath = Path.Combine(_tempDir, "Test.sln");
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

    // ── helpers ───────────────────────────────────────────────────────────────

    // Deliberately NOT under _tempDir: every finding carries the document path, and T3 sits close under the 15 KB
    // inline threshold, so a long per-machine temp path (user name + guid) pushes it over. A short drive-root folder
    // keeps the payload size stable. The folder is never created; the scan reads the loaded solution, not the disk.
    private static readonly string DocumentRoot = Path.Combine(Path.GetPathRoot(Path.GetTempPath())!, "MigrationScanFixture");

    /// <summary>Absolute path of a fixture document (see <see cref="DocumentRoot"/>).</summary>
    private static string PathOf(string fileName) => Path.Combine(DocumentRoot, fileName);

    private void SetSource(string source, string fileName = "Service.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", Path.Combine(DocumentRoot, "TestProj.csproj"), [(fileName, source, PathOf(fileName))]);
        _workspaceManager.SetTestSolution(solution);
    }

    /// <summary>
    /// Adapts a plain <see cref="SentinelCallToolResult{object}"/> to a typed <see cref="SentinelCallToolResult{T}"/>.
    /// The migration-scan-result-handling spec (v2) this test file was written against expected
    /// scan tools to return a nested envelope (SuccessDetails = SentinelCallToolResult&lt;T&gt;). The shipped
    /// implementation flattens that: IsError/ErrorDetails live
    /// directly on the outer SentinelCallToolResult&lt;object&gt;, and SuccessDetails is the plain T. Rather than rewrite
    /// every assertion in this file against the outer result, wrap it back into the shape the
    /// tests already expect.
    /// </summary>
    private static SentinelCallToolResult<T> Wrap<T>(SentinelCallToolResult<object> raw) where T : class
    {
        return new SentinelCallToolResult<T>
        {
            IsError = raw.IsError,
            SuccessData = raw.SuccessData as T,
            ErrorData = raw.ErrorData,
        };
    }

    /// <summary>
    /// Builds a C# source file containing <paramref name="count"/> methods, each decorated
    /// with a <c>[MigrationCandidate]</c> attribute. When <paramref name="reason"/> is
    /// supplied it is written into the Reason named argument to pad the JSON output.
    /// </summary>
    private static string BuildManyFlaggedMethods(int count, string? reason = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("public class Svc {");
        for (int i = 0; i < count; i++)
        {
            if (reason != null)
            {
                sb.AppendLine($@"    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 75, Reason = ""{reason}"", FlaggedDate = ""2026-01-01"")]");
            }
            else
            {
                sb.AppendLine($@"    [MigrationCandidate(""AsyncBridgeCandidate"", FlaggedDate = ""2026-01-01"")]");
            }
            sb.AppendLine($"    public int Method{i}(int x) => x + {i};");
        }
        sb.AppendLine("}");
        sb.AppendLine(AttrStub);
        return sb.ToString();
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T1 – summarize=true -> MigrationScanSummary, all 5 bucket keys present
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(10000)]
    public async Task T1_Summarize_ReturnsMigrationScanSummary_AllBucketKeysPresent()
    {
        SetSource($@"
public class Svc
{{
    [MigrationCandidate(""AsyncBridgeCandidate"", Score = -5,  FlaggedDate = ""2026-01-01"")]
    public int MethodA(int x) => x;

    [MigrationCandidate(""HandlerExtract"", Score = 10,  FlaggedDate = ""2026-01-01"")]
    public int MethodB(int x) => x;

    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 30,  FlaggedDate = ""2026-01-01"")]
    public int MethodC(int x) => x;

    [MigrationCandidate(""HandlerExtract"", Score = 60,  FlaggedDate = ""2026-01-01"")]
    public int MethodD(int x) => x;

    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 80,  FlaggedDate = ""2026-01-01"")]
    public int MethodE(int x) => x;
}}
{AttrStub}");

        var rawResult = await TestCall.Run(() => _asyncifyTools.ScanAsyncMigrationCandidatesTool(reason: "test message", summarize: true));

        var result = Wrap<MigrationScanSummary>(rawResult);
        Assert.That(result, Is.Not.Null, "Should return SentinelCallToolResult<MigrationScanSummary> when summarize=true.");
        Assert.That(!result!.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Not.Null);

        var summary = result.SuccessData!;
        Assert.That(summary.TotalCandidates, Is.EqualTo(5));

        // All 5 score buckets must be present in the dictionary.
        var expectedBuckets = new[] { "<0", "0-25", "26-50", "51-75", "76plus" };
        foreach (var bucket in expectedBuckets)
        {
            Assert.That(summary.ByScoreBucket.ContainsKey(bucket), Is.True,
                $"Expected bucket key '{bucket}' to be present.");
        }

        // Verify bucket assignments (scores: -5, 10, 30, 60, 80).
        Assert.That(summary.ByScoreBucket["<0"], Is.EqualTo(1), "Score -5 -> bucket '<0'");
        Assert.That(summary.ByScoreBucket["0-25"], Is.EqualTo(1), "Score 10 -> bucket '0-25'");
        Assert.That(summary.ByScoreBucket["26-50"], Is.EqualTo(1), "Score 30 -> bucket '26-50'");
        Assert.That(summary.ByScoreBucket["51-75"], Is.EqualTo(1), "Score 60 -> bucket '51-75'");
        Assert.That(summary.ByScoreBucket["76plus"], Is.EqualTo(1), "Score 80 -> bucket '76plus'");

        // By-pattern counts.
        Assert.That(summary.ByPattern["AsyncBridgeCandidate"], Is.EqualTo(3));
        Assert.That(summary.ByPattern["HandlerExtract"], Is.EqualTo(2));

        // ByClass: all 5 methods are in the same class "Svc" in the same file.
        Assert.That(summary.ByClass, Is.Not.Null);
        Assert.That(summary.ByClass.Count, Is.EqualTo(1), "All methods are in the same class.");
        var classEntry = summary.ByClass[0];
        Assert.That(classEntry.ClassName, Is.EqualTo("Svc"));
        Assert.That(classEntry.ProjectName, Is.Not.Null.And.Not.Empty);
        Assert.That(classEntry.Count, Is.EqualTo(5));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T2 – paginated scan (page fits) -> SuccessDetails non-null, TotalCandidates and NextOffset set
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(10000)]
    public async Task T2_PaginatedScan_SmallResult_Inline_TotalCandidatesSet()
    {
        // 10 candidates -> request page of 3 starting at offset 2.
        SetSource(BuildManyFlaggedMethods(10));

        var rawResult = await TestCall.Run(() => _asyncifyTools.ScanAsyncMigrationCandidatesTool(reason: "test message", limit: 3, offset: 2));

        var result = Wrap<MigrationCandidatePageResult>(rawResult);
        Assert.That(result, Is.Not.Null);
        Assert.That(!result!.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Not.Null, "Inline SuccessDetails should be populated.");
        Assert.That(result.SuccessData!.Candidates.Count, Is.EqualTo(3), "Page should contain 3 items.");
        Assert.That(result.SuccessData.TotalCandidates, Is.EqualTo(10), "TotalCandidates should reflect all candidates.");
        Assert.That(result.SuccessData.NextOffset, Is.EqualTo(5), "More pages exist beyond offset 2 + limit 3 = 5 < 10.");

        var lastPage = Wrap<MigrationCandidatePageResult>(await TestCall.Run(() => _asyncifyTools.ScanAsyncMigrationCandidatesTool(reason: "test message", limit: 3, offset: 8)));
        Assert.That(lastPage.SuccessData, Is.Not.Null);
        Assert.That(lastPage.SuccessData!.Candidates.Count, Is.EqualTo(2));
        Assert.That(lastPage.SuccessData.TotalCandidates, Is.EqualTo(10));
        Assert.That(lastPage.SuccessData.NextOffset, Is.Null, "The last page has no next offset.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T3 – ~9 KB result (~50-60 candidates) -> stays inline (threshold regression anchor)
    //
    // The direct call bypasses the result marshaller, so the inline threshold itself is not exercised here (see the
    // ToolResultMarshaller tests); this keeps the default-limit page shape (50 of 55) as a regression anchor.
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(15000)]
    public async Task T3_NineKbResult_StaysInline_LargeResultNull()
    {
        // 55 candidates with the default limit of 50 -> page ≈ 50 × ~200 bytes ≈ 14 KB.
        // The server threshold is 15 KB KB. This must stay inline.
        // Sensitivity: the page is only just under the 15 KB inline threshold and every finding carries the
        // document path, so a longer DocumentRoot path, a longer finding message or a new finding field can push
        // it over and look like a threshold bug. See DocumentRoot above before changing the threshold.
        SetSource(BuildManyFlaggedMethods(55));

        var rawResult = await TestCall.Run(() => _asyncifyTools.ScanAsyncMigrationCandidatesTool(reason: "test message")); // default limit=50, offset=0

        var result = Wrap<MigrationCandidatePageResult>(rawResult);
        Assert.That(result, Is.Not.Null);
        Assert.That(!result!.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Not.Null);
        Assert.That(result.SuccessData!.Candidates.Count, Is.EqualTo(50), "Default limit of 50 should be applied.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T4 – large scan page -> inline SuccessData, TotalCandidates = full count, NextOffset set
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(60000)]
    public async Task T4_LargeScan_InlinePage_LargeResultNull_TotalCandidatesFull_NextOffsetSet()
    {
        // BuildTool ~500 methods, each with a 300-char Reason string.
        // Per finding JSON ≈ 850 bytes, so a 100-item page ≈ 85 KB, far above the 15 KB inline threshold.
        // The tool returns the requested page inline; the central result marshaller (not run by these
        // direct-call tests) is what offloads oversized output.
        var reason = new string('x', 300);
        SetSource(BuildManyFlaggedMethods(500, reason));

        var rawResult = await TestCall.Run(() => _asyncifyTools.ScanAsyncMigrationCandidatesTool(reason: "test message", limit: 100, offset: 0));

        var result = Wrap<MigrationCandidatePageResult>(rawResult);
        Assert.That(result, Is.Not.Null);
        Assert.That(!result!.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Not.Null, "The requested page must be returned inline.");
        Assert.That(result.SuccessData!.Candidates.Count, Is.EqualTo(100), "Page should contain the requested 100 items.");
        Assert.That(result.SuccessData.TotalCandidates, Is.EqualTo(500), "TotalCandidates should reflect the full post-filter count, not the page size.");
        Assert.That(result.SuccessData.NextOffset, Is.EqualTo(100), "More pages exist beyond offset 0 + limit 100 = 100 < 500.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T5 – inline offset/limit pages from the scan tool -> structured records, disjoint pages, TotalCandidates consistent
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(60000)]
    [Category("WorkspaceTools")] // sentinel:auto-category
    public async Task T5_LargeScan_PagesInline_DisjointPages_TotalCandidatesConsistent()
    {
        var reason = new string('x', 300);
        SetSource(BuildManyFlaggedMethods(500, reason));

        // ── page 1 (limit=10, offset=0) ───────────────────────────────────────
        var page1Result = Wrap<MigrationCandidatePageResult>(await TestCall.Run(() => _asyncifyTools.ScanAsyncMigrationCandidatesTool(reason: "test message", limit: 10, offset: 0)));
        Assert.That(!page1Result.IsError, Is.True);
        Assert.That(page1Result.SuccessData, Is.Not.Null);
        Assert.That(page1Result.SuccessData!.Candidates.Count, Is.EqualTo(10));
        Assert.That(page1Result.SuccessData.TotalCandidates, Is.EqualTo(500), "TotalCandidates must be the full post-filter count, not the page size.");
        Assert.That(page1Result.SuccessData.NextOffset, Is.EqualTo(10));

        // ── verify structured records (not preview text) ──────────────────────
        var first = page1Result.SuccessData!.Candidates[0];
        Assert.That(first.MethodName, Does.StartWith("Method"),
            "Findings must be deserialized as structured MigrationCandidateFinding records.");
        Assert.That(first.Pattern, Is.EqualTo("AsyncBridgeCandidate"));
        Assert.That(first.Score, Is.EqualTo(75));

        // ── page 2 (limit=10, offset=10) -> must be disjoint from page 1 and report the same total ──
        var page2Result = Wrap<MigrationCandidatePageResult>(await TestCall.Run(() => _asyncifyTools.ScanAsyncMigrationCandidatesTool(reason: "test message", limit: 10, offset: 10)));
        Assert.That(!page2Result.IsError, Is.True);
        Assert.That(page2Result.SuccessData!.TotalCandidates, Is.EqualTo(page1Result.SuccessData!.TotalCandidates),
            "TotalCandidates must be consistent across pages.");
        Assert.That(page2Result.SuccessData.NextOffset, Is.EqualTo(20));
        var page1Names = page1Result.SuccessData.Candidates.Select(f => f.MethodName).ToHashSet();
        var page2Names = page2Result.SuccessData.Candidates.Select(f => f.MethodName).ToHashSet();
        Assert.That(page1Names.Intersect(page2Names), Is.Empty,
            "Pages must not overlap.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T6 – full absolute filePath -> same records as filename-only input
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(10000)]
    public async Task T6_FullAbsoluteFilePath_SameRecordsAsFilenameSuffix()
    {
        // Give the document an absolute-style path so EndsWith matching is tested.
        const string AbsPath = @"C:\Projects\MyApp\Service.cs";
        var source = $@"
public class Svc
{{
    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 50, FlaggedDate = ""2026-01-01"")]
    public int DoWork(int x) => x;
}}
{AttrStub}";

        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", [(AbsPath, source)]);
        _workspaceManager.SetTestSolution(solution);

        // Query using only the filename (suffix match).
        var rawSuffix = await TestCall.Run(() => _asyncifyTools.ScanAsyncMigrationCandidatesTool(reason: "test message", filePath: "Service.cs"));
        var suffixResult = Wrap<MigrationCandidatePageResult>(rawSuffix);
        Assert.That(suffixResult?.IsError, Is.False, "Suffix-only filePath should succeed.");
        Assert.That(suffixResult!.SuccessData?.Candidates.Count, Is.EqualTo(1));

        // Query using the full absolute path -> should yield the same finding.
        var rawAbs = await TestCall.Run(() => _asyncifyTools.ScanAsyncMigrationCandidatesTool(reason: "test message", filePath: AbsPath));
        var absResult = Wrap<MigrationCandidatePageResult>(rawAbs);
        Assert.That(absResult?.IsError, Is.False, "Full absolute filePath should succeed.");
        Assert.That(absResult!.SuccessData?.Candidates.Count, Is.EqualTo(1));

        Assert.That(
            absResult.SuccessData!.Candidates[0].MethodName,
            Is.EqualTo(suffixResult.SuccessData!.Candidates[0].MethodName),
            "Both queries must return the same finding.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T7 – filePath matching nothing -> IsSuccess=false, ErrorCode="InvalidArgument"
    //
    // filePath only takes effect under scope=file -> the tool's own docstring says scope=solution
    // (the default) ignores filePath entirely, and FindMigrationCandidatesAsync confirms it:
    // called with scope=file it throws ToolInvalidArgumentException("filePath '...' matched no documents in
    // solution"), which the tool converts to InvalidArgument. The original test never set
    // scope=file, so it always hit the "filePath ignored" path and never actually exercised this.
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(10000)]
    public async Task T7_FilePathMatchesNothing_ReturnsInvalidArgument()
    {
        SetSource($@"
public class Svc
{{
    [MigrationCandidate(""AsyncBridgeCandidate"")]
    public int DoWork(int x) => x;
}}
{AttrStub}", "RealFile.cs");

        var rawResult = await TestCall.Run(() => _asyncifyTools.ScanAsyncMigrationCandidatesTool(
            reason: "test message", scope: ScopeLevel.file, filePath: PathOf("NonExistent.cs")));

        var result = Wrap<object>(rawResult);
        Assert.That(result, Is.Not.Null);
        Assert.That(!result!.IsError, Is.False);
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T8 – get_async_migration_progress, no solution -> ErrorCode="SolutionNotLoaded"
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(5000)]
    public async Task T8_GetAsyncMigrationProgress_NoSolution_ReturnsSolutionNotLoaded()
    {
        // Intentionally do NOT set a solution.
        var result = await TestCall.Run(() => _asyncifyTools.GetAsyncMigrationProgressTool(reason: "test message"));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.SolutionNotLoaded));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T9 - get_async_migration_progress, cancelled token -> OperationCanceledException propagates out of the tool to the server's failure filter, which maps it to Cancelled
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(5000)]
    public async Task T9_GetAsyncMigrationProgress_CancelledToken_PropagatesCancellation()
    {
        // Provide a minimal solution so the SolutionNotLoaded guard passes,
        // then pass a pre-cancelled token to force an OperationCanceledException inside the engine.
        using var manager = FakeWorkspaceManager.ReadWrite();
        manager.SolutionPath = Path.Combine(_tempDir, "Test.sln");
        manager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", Path.Combine(DocumentRoot, "TestProj.csproj"), [("Service.cs", @"public class Svc { public async System.Threading.Tasks.Task DoWork() {} }", PathOf("Service.cs"))]));
        var validationEngine = Support.Basic.TestEngines.ValidationEngine(manager, Support.Basic.TestEngines.DiffEngine(), NullLogger<ValidationEngine>.Instance);
        var asyncOptimizationEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AsyncOptimizationEngine(manager);
        var antiPatternEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AntiPatternEngine(manager);
        var asyncifyTools = new AsyncifyTools(new RoslynSentinel.Services.Advanced.Asyncify.AsyncifyService(
            antiPatternEngine,
            asyncOptimizationEngine,
            RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AsyncBatchEngine(
                manager,
                asyncOptimizationEngine,
                validationEngine,
                antiPatternEngine,
                new MigrationLedger(),
                NullLogger<AsyncBatchEngine>.Instance),
            Support.Basic.TestEngines.MsToolAugmentEngine(manager),
            manager,
            validationEngine,
            new FailureRouter(ToolGraph.Empty),
            new MigrationLedger(),
            NullLogger<AsyncifyTools>.Instance), manager, NullLogger<AsyncifyTools>.Instance);

        using var cts = new CancellationTokenSource();
        cts.Cancel(); // already cancelled

        await Assert.CatchAsync<OperationCanceledException>(async () => await asyncifyTools.GetAsyncMigrationProgressTool(reason: "test message",
            cancellationToken: cts.Token));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T10 – summarize=true, topN=5, minScore=70 -> TopCandidates ≤5, score≥70, counts populated
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(10000)]
    public async Task T10_Summarize_TopN_MinScore_PopulatesTopCandidates()
    {
        // 10 methods with scores spread across the range.
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("public class Svc {");
        for (int i = 0; i < 10; i++)
        {
            int score = (i + 1) * 10; // 10, 20, 30, 40, 50, 60, 70, 80, 90, 100
            sb.AppendLine($@"    [MigrationCandidate(""AsyncBridgeCandidate"", Score = {score}, FlaggedDate = ""2026-01-01"")]");
            sb.AppendLine($"    public int Method{i}(int x) => x;");
        }
        sb.AppendLine("}");
        sb.AppendLine(AttrStub);
        SetSource(sb.ToString());

        var rawResult = await TestCall.Run(() => _asyncifyTools.ScanAsyncMigrationCandidatesTool(reason: "test message", summarize: true, topN: 5, minScore: 70));
        var result = Wrap<MigrationScanSummary>(rawResult);

        Assert.That(result, Is.Not.Null);
        Assert.That(!result!.IsError, Is.True);
        var summary = result.SuccessData!;

        // Normal summary counts reflect post-minScore filter (B7).
        Assert.That(summary.TotalCandidates, Is.EqualTo(4)); // minScore=70: scores 70,80,90,100
        Assert.That(summary.ByPattern.ContainsKey("AsyncBridgeCandidate"), Is.True);

        // TopCandidates: at most 5 items, all with score >= 70.
        Assert.That(summary.TopCandidates, Is.Not.Null, "TopCandidates must be populated when topN is set.");
        Assert.That(summary.TopCandidates!.Count, Is.EqualTo(4));
        Assert.That(summary.TopCandidates.Select(c => c.Score).ToList(), Is.EqualTo(new[] { 100, 90, 80, 70 }));
        Assert.That(summary.TopCandidates.All(c => c.Score >= 70), Is.True,
            "All TopCandidates must satisfy minScore=70.");
        // Results should be in descending score order.
        var scores = summary.TopCandidates.Select(c => c.Score).ToList();
        Assert.That(scores, Is.EqualTo(scores.OrderByDescending(s => s).ToList()),
            "TopCandidates must be sorted descending by score.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T11 – summarize=true without topN/minScore -> TopCandidates == null
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(10000)]
    public async Task T11_Summarize_NoTopN_TopCandidatesNull()
    {
        SetSource($@"
public class Svc
{{
    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 80, FlaggedDate = ""2026-01-01"")]
    public int MethodA(int x) => x;
}}
{AttrStub}");

        var rawResult = await TestCall.Run(() => _asyncifyTools.ScanAsyncMigrationCandidatesTool(reason: "test message", summarize: true));
        var result = Wrap<MigrationScanSummary>(rawResult);

        Assert.That(result, Is.Not.Null);
        Assert.That(!result!.IsError, Is.True);
        Assert.That(result.SuccessData!.TopCandidates, Is.Null,
            "TopCandidates must be null when neither topN nor minScore is set.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T12 – get_workspace_health after load -> LoadedSolutionPath non-null, ends with .sln
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(10000)]
    [Category("WorkspaceHealthMiscImpl")] // sentinel:auto-category
    public async Task T12_GetWorkspaceHealth_AfterLoadSolution_LoadedSolutionPathNonNull()
    {
        // SolutionPath is set in SetUp -> a fake .sln path inside _tempDir.
        SetSource("public class Svc { }");

        var engine = Support.Basic.TestTools.WorkspaceHealthMiscService(_workspaceManager);
        var report = await engine.GetWorkspaceHealthAsync();

        Assert.That(report.HasLoadedSolution, Is.True, "Solution should be loaded.");
        Assert.That(report.LoadedSolutionPath, Is.Not.Null,
            "LoadedSolutionPath must be populated when a solution is loaded.");
        Assert.That(report.LoadedSolutionPath, Does.EndWith(".sln").Or.EndWith(".slnx"),
            "LoadedSolutionPath must point to a solution file.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T13 – get_async_migration_progress after load_solution -> no exception, report fields set
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(15000)]
    public async Task T13_GetAsyncMigrationProgress_AfterLoadSolution_NoException()
    {
        SetSource(@"
using System.Threading.Tasks;
public class Svc
{
    public async Task DoWork() { await Task.Delay(1); }
    public async Task<int> GetVal(System.Threading.CancellationToken ct) { return await Task.FromResult(1); }
}");

        var result = await TestCall.Run(() => _asyncifyTools.GetAsyncMigrationProgressTool(reason: "test message"));

        Assert.That(!result.IsError, Is.True, "Should succeed with a loaded solution.");
        Assert.That(result.ErrorData, Is.Null);
        Assert.That(result.SuccessData, Is.Not.Null);
        Assert.That(result.SuccessData!.TotalAsyncMethods, Is.EqualTo(2));
        Assert.That(result.SuccessData.WithCancellationToken, Is.EqualTo(1));
        Assert.That(result.SuccessData.WithoutCancellationToken, Is.EqualTo(1));
        Assert.That(result.SuccessData.CancellationTokenPct, Is.EqualTo(50));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T14 – get_async_migration_progress(projectName) -> scoped report, no exception
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(15000)]
    public async Task T14_GetAsyncMigrationProgress_ProjectNameScoped_NoException()
    {
        SetSource(@"
using System.Threading.Tasks;
public class Svc
{
    public async Task DoWork() { await Task.Delay(1); }
}");

        var result = await TestCall.Run(() => _asyncifyTools.GetAsyncMigrationProgressTool(reason: "test message", projectName: "TestProj"));

        Assert.That(!result.IsError, Is.True, "Scoped project query should succeed.");
        Assert.That(result.ErrorData, Is.Null);
        Assert.That(result.SuccessData, Is.Not.Null);
        Assert.That(result.SuccessData!.TotalAsyncMethods, Is.EqualTo(1));
        Assert.That(result.SuccessData.WithoutCancellationToken, Is.EqualTo(1));
    }

    [Test, CancelAfter(15000)]
    public async Task T14_GetAsyncMigrationProgress_UnknownProjectName_ThrowsNotFound()
    {
        SetSource("public class Svc { }");

        var ex = await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.NotFoundException>(
            () => _asyncifyTools.GetAsyncMigrationProgressTool(reason: "test message", projectName: "NoSuchProj"));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(RoslynSentinel.Common.NotFound.MissingTargetKinds.Project));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T15 – project_doc read with no solution loaded (only SolutionPath set) -> succeeds
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(5000)]
    [Category("DocReadResult")] // sentinel:auto-category
    [Category("DocumentationTools")] // sentinel:auto-category
    public void T15_ProjectDoc_Read_NoSolutionLoaded_Succeeds()
    {
        // SolutionPath is set in SetUp (_tempDir/Test.sln). CurrentSolution is null here.
        // Create docs/migration-state.yaml at the solution root.
        var docsDir = Path.Combine(_tempDir, "docs");
        Directory.CreateDirectory(docsDir);
        File.WriteAllText(Path.Combine(docsDir, "migration-state.yaml"), "state: ready\nphase: 1");

        var docTools = new DocumentationService(
            _workspaceManager,
            new SentinelHostOptions(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<DocumentationService>.Instance);

        var result = docTools.ProjectDocCore(reason: "Test message", action: DocAction.read, docType: DocType.state) as DocReadResult;

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Error, Is.Null,
            "Filesystem read should not return an error when SolutionPath is set but solution is not loaded.");
        Assert.That(result.Found, Is.True, "State file should be found.");
        Assert.That(result.Content, Does.Contain("ready"));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T16 – All MigrationCandidateFinding.Reason tokens match [\w\-]+:[0-9\-]+
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(10000)]
    public async Task T16_ScanAsyncMigrationCandidates_AllReasonTokensStructured()
    {
        // Set up methods with structured Reason strings (as produced by the scoring engine).
        SetSource($@"
public class Svc
{{
    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 55, Reason = ""blocking-calls:40 service-class:15"", FlaggedDate = ""2026-01-01"")]
    public int MethodA(int x) => x;

    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 75, Reason = ""blocking-calls:40 calls-CommonSearch:30 virtual-override-penalty:-20"", FlaggedDate = ""2026-01-01"")]
    public int MethodB(int x) => x;

    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 40, FlaggedDate = ""2026-01-01"")]
    public int MethodC(int x) => x;
}}
{AttrStub}");

        var rawResult = await TestCall.Run(() => _asyncifyTools.ScanAsyncMigrationCandidatesTool(reason: "test message"));
        var result = Wrap<MigrationCandidatePageResult>(rawResult);

        Assert.That(result, Is.Not.Null);
        Assert.That(!result!.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Not.Null);

        Assert.That(result.SuccessData!.Candidates.Count, Is.EqualTo(3));

        var tokenPattern = new System.Text.RegularExpressions.Regex(@"^[\w\-]+:[0-9\-]+$");
        foreach (var finding in result.SuccessData!.Candidates)
        {
            if (string.IsNullOrWhiteSpace(finding.Reason))
            {
                continue;
            }

            var tokens = finding.Reason.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var token in tokens)
            {
                Assert.That(tokenPattern.IsMatch(token), Is.True,
                    $"Reason token '{token}' in method '{finding.MethodName}' does not match key:integer format. Full reason: '{finding.Reason}'");
            }
        }
    }

    // T17 removed: it asserted that the `async_migrate` string-dispatch tool rejected an
    // unknown operation name. That dispatcher no longer exists -> the operations it routed to
    // are now separate tools (AsyncifyTool, PropagateCancellationTokenTool, …), so an invalid
    // operation name is a compile error rather than a runtime InvalidArgument.

    // ══════════════════════════════════════════════════════════════════════════
    // T18 – asyncify with no solution loaded -> ErrorCode="SolutionNotLoaded"
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(5000)]
    public async Task T18_Asyncify_NoSolution_ReturnsSolutionNotLoaded()
    {
        // Intentionally do NOT set a solution.
        var result = await TestCall.Run(() => _asyncifyTools.AsyncifyTool(reason: "test message"));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.SolutionNotLoaded));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T20 – summarize=true, minScore=80 -> TotalCandidates = filtered count
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(10000)]
    public async Task T20_Summarize_MinScore_TotalCandidatesReflectsFilteredCount()
    {
        // 5 methods: scores 50, 60, 70, 80, 90. minScore=80 -> only 80 and 90 qualify (count=2).
        SetSource($@"
public class Svc
{{
    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 50, FlaggedDate = ""2026-01-01"")]
    public int MethodA(int x) => x;

    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 60, FlaggedDate = ""2026-01-01"")]
    public int MethodB(int x) => x;

    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 70, FlaggedDate = ""2026-01-01"")]
    public int MethodC(int x) => x;

    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 80, FlaggedDate = ""2026-01-01"")]
    public int MethodD(int x) => x;

    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 90, FlaggedDate = ""2026-01-01"")]
    public int MethodE(int x) => x;
}}
{AttrStub}");

        var rawResult = await TestCall.Run(() => _asyncifyTools.ScanAsyncMigrationCandidatesTool(reason: "test message", summarize: true, minScore: 80));
        var result = Wrap<MigrationScanSummary>(rawResult);

        Assert.That(result, Is.Not.Null);
        Assert.That(!result!.IsError, Is.True);
        var summary = result.SuccessData!;

        // TotalCandidates must equal only the count of candidates with Score >= 80.
        Assert.That(summary.TotalCandidates, Is.EqualTo(2),
            "TotalCandidates must reflect the post-minScore filter, not the full candidate count.");

        // ByPattern counts must sum to TotalCandidates.
        var patternTotal = summary.ByPattern.Values.Sum();
        Assert.That(patternTotal, Is.EqualTo(summary.TotalCandidates),
            "Sum of ByPattern counts must equal TotalCandidates.");

        // Inline: the summary object itself is the successData (these direct calls bypass the result marshaller).
        Assert.That(result.SuccessData, Is.Not.Null, "summarize=true result must always be inline.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // T21 – summarize=false, minScore=85 -> all records have Score>=85, TotalCandidates=filtered count
    // ══════════════════════════════════════════════════════════════════════════

    [Test, CancelAfter(10000)]
    public async Task T21_Paged_MinScore_AllRecordsAboveThreshold_TotalCandidatesFiltered()
    {
        // 6 methods: scores 55, 60, 80, 85, 90, 95. minScore=85 -> 3 qualify (85, 90, 95).
        SetSource($@"
public class Svc
{{
    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 55, FlaggedDate = ""2026-01-01"")]
    public int MethodA(int x) => x;

    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 60, FlaggedDate = ""2026-01-01"")]
    public int MethodB(int x) => x;

    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 80, FlaggedDate = ""2026-01-01"")]
    public int MethodC(int x) => x;

    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 85, FlaggedDate = ""2026-01-01"")]
    public int MethodD(int x) => x;

    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 90, FlaggedDate = ""2026-01-01"")]
    public int MethodE(int x) => x;

    [MigrationCandidate(""AsyncBridgeCandidate"", Score = 95, FlaggedDate = ""2026-01-01"")]
    public int MethodF(int x) => x;
}}
{AttrStub}");

        var rawResult = await TestCall.Run(() => _asyncifyTools.ScanAsyncMigrationCandidatesTool(reason: "test message", minScore: 85, limit: 20));
        var result = Wrap<MigrationCandidatePageResult>(rawResult);

        Assert.That(result, Is.Not.Null);
        Assert.That(!result!.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Not.Null);

        // All returned candidates must satisfy minScore=85.
        Assert.That(result.SuccessData!.Candidates.Count, Is.EqualTo(3));
        Assert.That(result.SuccessData.Candidates.Select(c => c.MethodName), Is.EquivalentTo(new[] { "MethodD", "MethodE", "MethodF" }));
        Assert.That(result.SuccessData.Candidates.All(c => c.Score >= 85), Is.True,
            "All returned candidates must have Score >= 85.");

        // TotalCandidates must reflect the filtered count, not the total (6) candidates.
        Assert.That(result.SuccessData.TotalCandidates, Is.EqualTo(3),
            "TotalCandidates must equal the count of candidates with Score >= 85.");
        Assert.That(result.SuccessData.NextOffset, Is.Null);
    }
}
