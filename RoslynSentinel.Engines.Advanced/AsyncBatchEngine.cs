using System.Diagnostics;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced.Migration;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Lookup;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Snippets;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Advanced;

// ──────────────────────────────────────────────────────────────────────────────

/// <summary>
/// Describes a caller successfully uplifted to use the async overload during a
/// <c>run_uplift_batch</c> operation.
/// </summary>
/// <param name="FilePath">Absolute path of the modified source file.</param>
/// <param name="CallerMethod">Name of the original (now bridge-wrapper) caller method.</param>
/// <param name="CallerAsyncMethod">Name of the new async caller overload.</param>
public record UpliftCallerInfo(
    FilePathWrapper FilePath,
    string CallerMethod,
    string CallerAsyncMethod
)
{
    /// <summary>
    /// Full source text of the file immediately before this uplift was written to disk.
    /// Populated by RunUpliftBatchAsync to enable UndoChange via BeforeSource on
    /// OperationItemRecord. Null when pre-image capture fails or the file did not previously exist.
    /// </summary>
    public string? BeforeSource
    {
        get; init;
    }

    /// <summary>
    /// Exact text the write chokepoint wrote for the file (<c>ApplyChangesResult.PostImages</c>, after the EOL pre-pass);
    /// copied to <c>OperationItemRecord.AfterSource</c>. Null when the chokepoint recorded no written text (no-op write).
    /// </summary>
    public string? AfterSource
    {
        get; init;
    }

    /// <summary>
    /// Display text of the type that declares the caller (<c>ObsoleteCallerFinding.CallerType</c>); tells apart
    /// same-named callers in different classes. Null when the finder could not bind the containing type.
    /// </summary>
    public string? CallerType
    {
        get; init;
    }
}

/// <summary>
/// Describes a caller that could not be uplifted during a <c>run_uplift_batch</c> operation.
/// </summary>
/// <param name="FilePath">Absolute path of the source file.</param>
/// <param name="CallerMethod">Name of the caller method that was not uplifted.</param>
/// <param name="Reason">Human-readable reason for skipping.</param>
/// <param name="Diagnostics">Roslyn compiler diagnostics that caused the skip (may be empty).</param>
/// <param name="CallerType">Display text of the type that declares the caller; null when the finder could not bind it.</param>
/// <param name="Classification">
/// Typed failure class set by the producer that knows it (today only the caller-file-missing skip sets
/// <see cref="FailureReason.SymbolNotResolved"/>); null when the producer did not classify, in which case the consumer
/// falls back to reading <paramref name="Reason"/>. Not serialized: the wire shape of a skip is unchanged.
/// </param>
public record UpliftSkippedInfo(
    FilePathWrapper FilePath,
    string CallerMethod,
    string Reason,
    List<DiagnosticInfo> Diagnostics,
    bool NeedsManualReview = false,
    string? AttemptedSource = null,
    string? CallerType = null,
    [property: System.Text.Json.Serialization.JsonIgnore] FailureReason? Classification = null
)
{
    /// <summary>Typed facts copied from the exception behind this skip; empty when the skip did not come from one. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}

/// <summary>
/// Aggregate result of a <c>run_uplift_batch</c> call.
/// </summary>
/// <param name="Uplifted">Callers that were successfully bridged and written to disk.</param>
/// <param name="Skipped">
/// Callers that were skipped (pre-condition failure or compiler errors after transform).
/// Each skipped caller is flagged <c>[MigrationCandidate("NeedsManualReview")]</c> where possible.
/// </param>
/// <param name="RemainingCallers">
/// Number of callers of the bridged method still pending after this batch.
/// </param>
/// <param name="StopReason">
/// Why the batch ended:
/// <list type="bullet">
///   <item><c>batch_complete</c> -> all discovered callers were processed.</item>
///   <item><c>budget_exhausted</c> -> <c>maxCallers</c> limit reached before all callers processed.</item>
///   <item><c>no_callers</c> -> no callers of the bridged method found.</item>
///   <item><c>dry_run</c> -> dry-run mode; no files written.</item>
///   <item><c>cancelled</c> -> cancelled after at least one file was written, with callers left.</item>
/// </list>
/// </param>
public record UpliftBatchResult(
    List<UpliftCallerInfo> Uplifted,
    List<UpliftSkippedInfo> Skipped,
    int RemainingCallers,
    string StopReason
) : IOperationResult
{
    // A skip is not a failure: a run that skipped everything is an error only when it stopped short.
    // A no_callers or dry_run result with skips is an expected outcome, not a failure.
    /// <summary>True when nothing was uplifted, something was skipped, and the run did not end as no_callers or dry_run.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Skipped.Count > 0 && Uplifted.Count == 0 && StopReason != "no_callers" && StopReason != "dry_run";

    /// <summary>True when the batch wrote at least one file: an uplifted caller or a review flag. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool WroteFiles { get; init; }

    /// <summary>The distinct facts gathered from the skipped callers; empty when none carry any. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts => Skipped.SelectMany(s => s.Facts).Distinct().ToList();

    /// <summary>Failed when IsError; otherwise Success.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => IsError ? ResultStatus.Failed : ResultStatus.Success;

    /// <summary>FailureCode.Exception when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? FailureCode.Exception : null;

    /// <summary>"N of M failed" when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => IsError ? ResultStatusExtensions.FailureCountMessage(Uplifted.Count, Skipped.Count) : null;
}

// ──────────────────────────────────────────────────────────────────────────────
// UpliftBatchMulti types
// ──────────────────────────────────────────────────────────────────────────────

/// <summary>A single bridged-method target for <c>run_uplift_batch_multi</c>.</summary>
public class UpliftBatchMultiTarget
{
    /// <summary>Name of the Asyncify-bridge sync method whose callers should be uplifted.</summary>
    public string BridgedMethodName { get; set; } = "";
    /// <summary>Optional project name to restrict the caller scan. <c>null</c> = entire solution.</summary>
    public string? ProjectName
    {
        get; set;
    }
    /// <summary>Optional Roslyn documentation-comment ID. When set, only callers of this exact overload are uplifted.</summary>
    public string? SymbolId
    {
        get; set;
    }
}

/// <summary>Input for <c>run_uplift_batch_multi</c>.</summary>
public class UpliftBatchMultiInput
{
    /// <summary>List of bridged methods to uplift, each processed as a separate <c>run_uplift_batch</c> call.</summary>
    public List<UpliftBatchMultiTarget> Targets { get; set; } = new();
    /// <summary>Maximum callers to process per bridged method (forwarded to each inner batch). Default 10.</summary>
    public int MaxCallersPerMethod { get; set; } = 10;
    /// <summary>When <c>true</c>, reports what would happen without writing files. Default <c>false</c>.</summary>
    public bool DryRun { get; set; } = false;
    /// <summary>When <c>true</c> (default), propagates CT to other async callees in each uplifted method.</summary>
    public bool PropagateCancellationTokens { get; set; } = true;
}

/// <summary>Per-method result within <c>UpliftBatchMultiResult</c>.</summary>
public class UpliftBatchMultiMethodResult : IOperationResult
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Error is not null;

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, Code);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? FailureCode.Exception : null;

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => Error;

    public string BridgedMethodName { get; set; } = "";
    public string? ProjectName
    {
        get; set;
    }
    public UpliftBatchResult Result { get; set; } = new(new(), new(), 0, "");
    public string? Error
    {
        get; set;
    }

    /// <summary>Typed facts copied from the exception that failed this method; empty when none. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; set; } = [];
}

/// <summary>Aggregate result of <c>run_uplift_batch_multi</c>.</summary>
public class UpliftBatchMultiResult : IOperationResult
{
    public List<UpliftBatchMultiMethodResult> PerMethod { get; set; } = new();

    /// <summary>The distinct facts gathered from the failed methods and from each method's skipped callers; empty when none. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts => PerMethod.SelectMany(m => m.Facts.Concat(m.Result.Facts)).Distinct().ToList();

    /// <summary>True when every method failed (see <see cref="Status"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Status.IsErrorStatus();

    /// <summary>Success when no method failed, Failed when none succeeded, PartialSuccess when some of each.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFailureCount(PerMethod.Count(m => m.IsError), PerMethod.Count(m => !m.IsError));

    /// <summary>FailureCode.AllItemsFailed when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? FailureCode.AllItemsFailed : null;

    /// <summary>"N of M failed" when methods failed; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => ResultStatusExtensions.FailureCountMessage(PerMethod.Count(m => !m.IsError), PerMethod.Count(m => m.IsError));
    public int TotalUplifted
    {
        get; set;
    }
    public int TotalSkipped
    {
        get; set;
    }
    public int TotalRemainingCallers
    {
        get; set;
    }
    /// <summary>"batch_complete" | "dry_run" | "cancelled"</summary>
    public string StopReason { get; set; } = "";
}

// ──────────────────────────────────────────────────────────────────────────────
// PropagateCtResult types
// ──────────────────────────────────────────────────────────────────────────────

/// <summary>Describes a single call site that was rewritten to forward a CancellationToken.</summary>
public class CallSiteForward
{
    public string CalleeMethod { get; set; } = "";
    public string CalleeType { get; set; } = "";
    public int Line
    {
        get; set;
    }
    public string BeforeSnippet { get; set; } = "";
    public string AfterSnippet { get; set; } = "";
}

/// <summary>Describes a call site that was skipped during CancellationToken propagation.</summary>
public class CallSiteSkip
{
    public string CalleeMethod { get; set; } = "";
    public int Line
    {
        get; set;
    }
    /// <summary>
    /// One of: "AlreadyForwarded", "NoCancellationTokenOverload", "AmbiguousOverload",
    /// "NamedArgumentCollision", "CalleeNotAsync".
    /// </summary>
    public string Reason { get; set; } = "";
}

/// <summary>Result of a single-method CancellationToken propagation operation.</summary>
public class PropagateCtResult : IOperationResult
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Error is not null || !MethodFound;

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => !MethodFound && Error is null ? ResultStatus.NotFound : ResultStatusExtensions.FromFlag(IsError, Code);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => !IsError ? null : (!MethodFound && Error is null ? FailureCode.NotFound : FailureCode.Exception);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => Error ?? (MethodFound ? null : "Method not found");

    public string? ChangeId
    {
        get; set;
    }
    public string MethodName { get; set; } = "";
    public string TokenParameterName { get; set; } = "";
    public List<CallSiteForward> Forwarded { get; set; } = new();
    public List<CallSiteSkip> Skipped { get; set; } = new();
    public int ForwardedCount
    {
        get; set;
    }
    public int SkippedCount
    {
        get; set;
    }
    public bool MethodFound
    {
        get; set;
    }
    public string? Error
    {
        get; set;
    }
}

/// <summary>Result of a file-level CancellationToken propagation operation.</summary>
public class PropagateCtFileResult : IOperationResult
{
    public string? ChangeId
    {
        get; set;
    }
    public string FilePath { get; set; } = "";
    public List<PropagateCtResult> PerMethod { get; set; } = new();

    /// <summary>True when every method failed (see <see cref="Status"/>). A file with no methods is not an error.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Status.IsErrorStatus();

    /// <summary>Success when no method failed, Failed when none succeeded, PartialSuccess when some of each. A file with no methods is Success.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFailureCount(PerMethod.Count(m => m.IsError), PerMethod.Count(m => !m.IsError));

    /// <summary>FailureCode.AllItemsFailed when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? FailureCode.AllItemsFailed : null;

    /// <summary>"N of M failed" when methods failed; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => ResultStatusExtensions.FailureCountMessage(PerMethod.Count(m => !m.IsError), PerMethod.Count(m => m.IsError));
    public int TotalForwarded
    {
        get; set;
    }
    public int TotalSkipped
    {
        get; set;
    }
    public int MethodsProcessed
    {
        get; set;
    }
    public int MethodsSkipped
    {
        get; set;
    }
    /// <summary>
    /// Full source text of the file immediately before this operation was written to disk.
    /// Populated by PropagateCancellationTokenBatchAsync to enable UndoChange via
    /// BeforeSource on OperationItemRecord. Null when pre-image capture fails or the file
    /// did not previously exist.
    /// </summary>
    public string? BeforeSource
    {
        get; set;
    }
    /// <summary>
    /// Text the write stored for this file, copied to <c>OperationItemRecord.AfterSource</c>. Null on a dry run or a
    /// no-op write.
    /// </summary>
    public string? AfterSource
    {
        get; set;
    }
}

/// <summary>Specifies a file (with optional method filter) for batch CT propagation.</summary>
public class PropagateCtFileTarget
{
    public string FilePath { get; set; } = "";
    public string[]? MethodNames
    {
        get; set;
    }
}

/// <summary>Input for <c>propagate_cancellation_token_batch</c>.</summary>
public class PropagateCtBatchInput
{
    public List<PropagateCtFileTarget> Targets { get; set; } = new();
    public bool DryRun { get; set; } = false;
    public int MaxFiles { get; set; } = 100;
    public bool FlagFailures { get; set; } = true;
}

/// <summary>Describes a file that failed during batch CT propagation.</summary>
public class PropagateCtFileFailure
{
    public string FilePath { get; set; } = "";
    public string Reason { get; set; } = "";
    public List<DiagnosticInfo> Diagnostics { get; set; } = new();
    public List<string> FlaggedMethods { get; set; } = new();

    /// <summary>Typed facts copied from the exception behind this failure; empty when none. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; set; } = [];
}

/// <summary>Aggregate result of <c>propagate_cancellation_token_batch</c>.</summary>
public class PropagateCtBatchResult : IOperationResult
{
    public List<PropagateCtFileResult> Applied { get; set; } = new();

    /// <summary>True when every file failed to propagate (see <see cref="Status"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Status.IsErrorStatus();

    /// <summary>Success when no file failed, Failed when none succeeded (Applied is empty), PartialSuccess when some of each (Failed.Count, Applied.Count).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFailureCount(Failed.Count, Applied.Count);

    /// <summary>FailureCode.AllItemsFailed when IsError; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? FailureCode.AllItemsFailed : null;

    /// <summary>"N of M failed" when files failed; null otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => ResultStatusExtensions.FailureCountMessage(Applied.Count, Failed.Count);
    public List<PropagateCtFileFailure> Failed { get; set; } = new();

    /// <summary>The distinct facts gathered from the failed files; empty when none carry any. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts => Failed.SelectMany(f => f.Facts).Distinct().ToList();
    public int TotalForwarded
    {
        get; set;
    }
    public int TotalSkipped
    {
        get; set;
    }
    public int RemainingFiles
    {
        get; set;
    }
    /// <summary>"batch_complete" | "budget_exhausted" | "dry_run" | "cancelled"</summary>
    public string StopReason { get; set; } = "";
}

// ──────────────────────────────────────────────────────────────────────────────
// Engine
// ──────────────────────────────────────────────────────────────────────────────

/// <summary>
/// Orchestrates batch async-migration operations using in-memory Roslyn compilation for
/// validation -> no MSBuild round-trips required.
/// <list type="bullet">
///   <item><see cref="RunBridgeBatchAsync"/> -> applies the Asyncify-bridge transform to a
///         batch of methods flagged with <c>[MigrationCandidate("AsyncBridgeCandidate")]</c>,
///         validates each in-memory, writes successes to disk, and flags failures for manual
///         review.</item>
///   <item><see cref="RunUpliftBatchAsync"/> -> finds callers of a previously bridged method,
///         bridges each caller, rewrites the caller's new async body to replace the obsolete
///         sync call with an awaited async call, validates in-memory, and writes successes to
///         disk.</item>
/// </list>
/// </summary>
public class AsyncBatchEngine
{
    /// <summary>The stop reason of a batch cancelled after it had written at least one file.</summary>
    public const string CancelledStopReason = "cancelled";

    private static bool WroteFiles(ApplyChangesResult result) =>
        result.SucceededFiles.Any(file => result.NoOpFiles?.Contains(file) != true);

    private readonly IWorkspaceManager _workspaceManager;
    private readonly AsyncOptimizationEngine _asyncOptimizationEngine;
    private readonly ValidationEngine _validationEngine;
    private readonly AntiPatternEngine _antiPatternEngine;
    private readonly MigrationLedger _ledger;
    private readonly ILogger<AsyncBatchEngine> _logger;

    /// <summary>
    /// Initialises a new <see cref="AsyncBatchEngine"/> with all required dependencies.
    /// </summary>
    public AsyncBatchEngine(
        IWorkspaceManager workspaceManager,
        AsyncOptimizationEngine asyncOptimizationEngine,
        ValidationEngine validationEngine,
        AntiPatternEngine antiPatternEngine,
        MigrationLedger ledger,
        ILogger<AsyncBatchEngine> logger)
    {
        _workspaceManager = workspaceManager;
        _asyncOptimizationEngine = asyncOptimizationEngine;
        _validationEngine = validationEngine;
        _antiPatternEngine = antiPatternEngine;
        _ledger = ledger;
        _logger = logger;
    }

    // ──────────────────────────────────────────────────────────────────────────
    // RunBridgeBatchAsync
    // ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Converts a batch of methods flagged with <c>[MigrationCandidate("AsyncBridgeCandidate")]</c>
    /// to the Asyncify-bridge pattern.  For each candidate:
    /// <list type="number">
    ///   <item>Calls <c>ConvertToAsyncBridgeAsync</c> to generate the transformed source.</item>
    ///   <item>Validates the source with in-memory Roslyn compilation (no MSBuild needed).</item>
    ///   <item>On success: writes the file to disk and refreshes the workspace.</item>
    ///   <item>On error: flags the method with <c>[MigrationCandidate("NeedsManualReview")]</c>
    ///         and continues to the next candidate.</item>
    /// </list>
    /// </summary>
    /// <param name="projectName">
    /// Optional project name to restrict the candidate scan. <c>null</c> = entire solution.
    /// </param>
    /// <param name="maxBridges">
    /// Maximum number of candidates to process in this call. Candidates are ordered by ascending
    /// score (lowest score = easiest first). Default 10.
    /// </param>
    /// <param name="scoreThreshold">
    /// Only candidates with score ≤ this value are eligible. Default 60.
    /// Note: <see cref="flag_migration_candidates_in_project"/> uses minScore 50 by default,
    /// so no candidate is ever flagged with a score below 50. A threshold of 60 captures the
    /// simplest (lowest-scoring) batch first.
    /// </param>
    /// <param name="dryRun">
    /// When <c>true</c>, returns what would be done without writing any files. Default <c>false</c>.
    /// </param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>
    /// A <see cref="BridgeBatchResult"/> describing applied, skipped, remaining candidate count,
    /// and the reason the batch stopped.
    /// </returns>
    public async Task<BridgeBatchResult> RunBridgeBatchAsync(
        string? projectName = null,
        int maxBridges = 10,
        int scoreThreshold = 50,
        bool dryRun = false,
        bool propagateCancellationTokens = true,
        IProgress<EngineProgress>? progress = default,
        CancellationToken cancellationToken = default)
    {
        // 1. Discover eligible candidates.
        var candidates = await _asyncOptimizationEngine.FindMigrationCandidatesAsync(
            filePath: null,
            projectName: projectName,
            pattern: "AsyncBridgeCandidate",
            cancellationToken: cancellationToken);

        var scored = candidates
            .Where(c => c.Score >= scoreThreshold)
            .OrderByDescending(c => c.Score)  // highest score (highest impact) first
            .ToList();

        // Bound once, before any bridge edit shifts the files: the declaring type keeps same-named candidates in
        // different classes apart (dedupe and engine calls below); same-class overloads still collapse to one entry
        // and are reported ambiguous by the engine.
        var containingTypes = await ResolveCandidateContainingTypesAsync(scored, cancellationToken);
        var eligible = scored
            .DistinctBy(c => (c.FilePath, c.MethodName, containingTypes[c]))
            .ToList();

        _logger.LogDebug(
            "RunBridgeBatch: {Total} candidate(s) found, {Eligible} eligible (scoreThreshold≥{Threshold})",
            candidates.Count, eligible.Count, scoreThreshold);

        var applied = new List<BridgeAppliedInfo>();
        var skipped = new List<BridgeSkippedInfo>();

        if (eligible.Count == 0)
        {
            var allScores = candidates.Select(c => c.Score);
            return new BridgeBatchResult(applied, skipped, 0, "no_candidates")
            {
                MinCandidateScore = CandidateScoreAnalyzer.ComputeMax(allScores),
                AllCandidatesBuckets = candidates.Count > 0
                    ? CandidateScoreAnalyzer.ComputeBuckets(allScores)
                    : null,
            };
        }

        // 2. Process up to maxBridges candidates.
        int budget = Math.Min(eligible.Count, maxBridges);

        bool wrote = false;
        int i = 0;
        for (; i < budget; i++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                var candidate = eligible[i];
                var candidateType = containingTypes[candidate];

                _logger.LogInformation(
                    "RunBridgeBatch [{Index}/{Budget}]: bridging {Method} in {File}",
                    i + 1, budget, candidate.MethodName, candidate.FilePath);

                if (dryRun)
                {
                    // Report what would happen without touching the filesystem.
                    applied.Add(new BridgeAppliedInfo(
                        candidate.FilePath, candidate.MethodName, candidate.MethodName + "Async"));
                    continue;
                }

                // Step A: generate new source via bridge transform.
                string newSource;
                try
                {
                    var result = await _asyncOptimizationEngine.ConvertToAsyncBridgeAsync(
                        candidate.FilePath,
                        candidate.MethodName,
                        progress,
                        cancellationToken,
                        candidateType);
                    newSource = result.UpdatedText;
                }
                catch (Exception ex) when (ex is AsyncBridgePreconditionException { Kind: AsyncBridgePreconditionKind.OverloadExists })
                {
                    // The async overload already exists -> try adding CT to it instead of failing
                    var asyncMethodName = candidate.MethodName + "Async";
                    _logger.LogInformation(
                        "Async overload '{AsyncMethod}' already exists - attempting CT add fallback",
                        asyncMethodName);
                    bool fallbackHandled = false;
                    try
                    {
                        var ctResult = await _asyncOptimizationEngine.AddCancellationTokenToMethodAsync(
                            candidate.FilePath, asyncMethodName, progress, cancellationToken,
                            callerContainingType: candidateType);
                        if (ctResult.Outcome == EditOutcome.Modified)
                        {
                            var ctValidation = await _validationEngine.ValidateChangesAsync(
                                new DocumentChangeSet { { candidate.FilePath, ctResult.UpdatedText } },
                                cancellationToken);
                            if (!ctValidation.IsError)
                            {
                                string? beforeSource = File.Exists(candidate.FilePath)
                                    ? await File.ReadAllTextAsync(candidate.FilePath, cancellationToken) : null;
                                ApplyChangesResult ctApply;
                                try
                                {
                                    ctApply = await _workspaceManager.ApplyProposedChangesAsync(
                                        new DocumentChangeSet { { candidate.FilePath, ctResult.UpdatedText } }, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                                }
                                catch (Exception writeEx) when (writeEx is IWriteFailure)
                                {
                                    wrote |= writeEx is PartialWriteException;
                                    var failure = ((IWriteFailure)writeEx).Failure;
                                    _logger.LogWarning("CT-add write refused for '{AsyncMethod}' in {File}: {Summary}",
                                        asyncMethodName, candidate.FilePath, failure.Summary);
                                    _ledger.Record(candidate.FilePath, candidate.MethodName, "BridgeApplyFail", failure.Summary);
                                    skipped.Add(new BridgeSkippedInfo(
                                        candidate.FilePath, candidate.MethodName,
                                        $"Write refused while adding CancellationToken to '{asyncMethodName}': {failure.Summary}",
                                        new List<DiagnosticInfo>(), AttemptedSource: ctResult.UpdatedText)
                                    {
                                        Facts = failure.Facts
                                    });
                                    continue;
                                }
                                wrote |= WroteFiles(ctApply);
                                applied.Add(new BridgeAppliedInfo(candidate.FilePath, candidate.MethodName, asyncMethodName)
                                {
                                    BeforeSource = beforeSource,
                                    AfterSource = ctApply.WrittenTextFor(candidate.FilePath),
                                });
                                progress?.Report(new EngineProgress(i / budget, $"Added CT to existing async overload '{asyncMethodName}' in {candidate.FilePath}"));
                                fallbackHandled = true;
                            }
                            else
                            {
                                var (ctFlagOutcome, ctFlagWrote) = await FlagBridgeCandidateForReviewAsync(
                                    candidate.FilePath, candidate.MethodName, ctValidation.Diagnostics, "Bridge", progress, cancellationToken, callerContainingType: candidateType);
                                wrote |= ctFlagWrote;
                                skipped.Add(new BridgeSkippedInfo(
                                    candidate.FilePath, candidate.MethodName,
                                    $"CT-add validation failed for '{asyncMethodName}': {ctValidation.Diagnostics.Count} error(s){DiagSummary(ctValidation.Diagnostics)}; {ctFlagOutcome}",
                                    ctValidation.Diagnostics));
                                fallbackHandled = true;
                            }
                        }
                        else if (ctResult.Outcome == EditOutcome.AlreadyInTargetState)
                        {
                            // Async overload already has CT. Before giving up, check whether its body
                            // still calls [Obsolete("Asyncify-bridge: ...")] sync wrappers that need
                            // rewriting to await calls -> e.g. GetExpensesAsync body still calling
                            // CommonSearch.search(sql) instead of await CommonSearch.searchAsync(sql, cancellationToken).
                            var bodyRewrite = await _asyncOptimizationEngine.RewriteObsoleteCallsInAsyncMethodAsync(
                                candidate.FilePath, asyncMethodName,
                                sourceText: null,  // read from workspace (already on disk)
                                progress: progress,
                                cancellationToken: cancellationToken,
                                callerContainingType: candidateType);

                            if (bodyRewrite.Outcome == EditOutcome.Modified)
                            {
                                _logger.LogInformation(
                                    "RunBridgeBatch: rewriting bridge-call body of '{AsyncMethod}' in {File}",
                                    asyncMethodName, candidate.FilePath);
                                var bodyValidation = await _validationEngine.ValidateChangesAsync(
                                    new DocumentChangeSet { { candidate.FilePath, bodyRewrite.UpdatedText } },
                                    cancellationToken);
                                if (!bodyValidation.IsError)
                                {
                                    string? beforeSource = File.Exists(candidate.FilePath)
                                        ? await File.ReadAllTextAsync(candidate.FilePath, cancellationToken) : null;
                                    ApplyChangesResult bodyApply;
                                    try
                                    {
                                        bodyApply = await _workspaceManager.ApplyProposedChangesAsync(
                                            new DocumentChangeSet { { candidate.FilePath, bodyRewrite.UpdatedText } }, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                                    }
                                    catch (Exception writeEx) when (writeEx is IWriteFailure)
                                    {
                                        wrote |= writeEx is PartialWriteException;
                                        var failure = ((IWriteFailure)writeEx).Failure;
                                        _logger.LogWarning("Body-rewrite write refused for '{AsyncMethod}' in {File}: {Summary}",
                                            asyncMethodName, candidate.FilePath, failure.Summary);
                                        _ledger.Record(candidate.FilePath, candidate.MethodName, "BridgeApplyFail", failure.Summary);
                                        skipped.Add(new BridgeSkippedInfo(
                                            candidate.FilePath, candidate.MethodName,
                                            $"Write refused while rewriting bridge calls in '{asyncMethodName}': {failure.Summary}",
                                            new List<DiagnosticInfo>(), AttemptedSource: bodyRewrite.UpdatedText)
                                        {
                                            Facts = failure.Facts
                                        });
                                        continue;
                                    }
                                    wrote |= WroteFiles(bodyApply);
                                    applied.Add(new BridgeAppliedInfo(candidate.FilePath, candidate.MethodName, asyncMethodName)
                                    {
                                        BeforeSource = beforeSource,
                                        AfterSource = bodyApply.WrittenTextFor(candidate.FilePath),
                                    });
                                    progress?.Report(new EngineProgress(i / budget, $"Rewrote bridge calls in '{asyncMethodName}' body in {candidate.FilePath}"));
                                    fallbackHandled = true;
                                }
                                else
                                {
                                    _logger.LogWarning(
                                        "Body-rewrite validation failed for '{AsyncMethod}' ({Count} error(s)): {First}",
                                        asyncMethodName, bodyValidation.Diagnostics.Count,
                                        bodyValidation.Diagnostics.Count > 0
                                            ? $"[{bodyValidation.Diagnostics[0].Id}] {bodyValidation.Diagnostics[0].Message}" : "");
                                    var (bodyFlagOutcome, bodyFlagWrote) = await FlagBridgeCandidateForReviewAsync(
                                        candidate.FilePath, candidate.MethodName, bodyValidation.Diagnostics, "Bridge", progress, cancellationToken, callerContainingType: candidateType);
                                    wrote |= bodyFlagWrote;
                                    skipped.Add(new BridgeSkippedInfo(
                                        candidate.FilePath, candidate.MethodName,
                                        $"Body-rewrite validation failed for '{asyncMethodName}': {bodyValidation.Diagnostics.Count} error(s){DiagSummary(bodyValidation.Diagnostics)}; {bodyFlagOutcome}",
                                        bodyValidation.Diagnostics));
                                    fallbackHandled = true;
                                }
                            }
                            else
                            {
                                // Body is already correct (no sync bridge calls), or method not found.
                                // Strip the stale AsyncBridgeCandidate flag.
                                _logger.LogDebug(
                                    "RunBridgeBatch: stale-flag skip - '{Method}': '{AsyncMethod}' already has CancellationToken and body is correct (stripping flag)",
                                    candidate.MethodName, asyncMethodName);
                                _ledger.Record(candidate.FilePath, candidate.MethodName, "BridgeStaleSkip");

                                try
                                {
                                    var stripResult = await _asyncOptimizationEngine.RemoveMigrationCandidatesAsync(
                                        filePath: candidate.FilePath,
                                        pattern: "AsyncBridgeCandidate",
                                        methodName: candidate.MethodName,
                                        cancellationToken: cancellationToken,
                                        callerContainingType: candidateType);
                                    if (stripResult.Changes.Count > 0)
                                    {
                                        try
                                        {
                                            // TODO: the flag strip and NeedsManualReview writes of the batch methods put no pre-image in any operation record, so UndoChange cannot revert them.
                                            wrote |= WroteFiles(await _workspaceManager.ApplyProposedChangesAsync(stripResult.Changes, rollbackOnPartialFailure: true, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet));
                                        }
                                        catch (Exception writeEx) when (writeEx is IWriteFailure)
                                        {
                                            wrote |= writeEx is PartialWriteException;
                                            _logger.LogWarning("Stale AsyncBridgeCandidate strip refused for '{Method}' in {File}: {Summary}",
                                                candidate.MethodName, candidate.FilePath, ((IWriteFailure)writeEx).Failure.Summary);
                                        }
                                    }
                                }
                                catch (Exception stripEx) when (stripEx is not OperationCanceledException)
                                {
                                    _logger.LogWarning(stripEx,
                                        "Could not strip stale AsyncBridgeCandidate from '{Method}' - continuing",
                                        candidate.MethodName);
                                }
                                skipped.Add(new BridgeSkippedInfo(
                                    candidate.FilePath, candidate.MethodName,
                                    $"Async overload '{asyncMethodName}' already exists and already has CancellationToken",
                                    new List<DiagnosticInfo>()));
                                fallbackHandled = true;
                            }
                        }
                    }
                    catch (Exception ctEx) when (ctEx is not OperationCanceledException)
                    {
                        _logger.LogWarning(ctEx, "CT-add fallback failed for '{AsyncMethod}'", asyncMethodName);
                    }
                    if (!fallbackHandled)
                    {
                        skipped.Add(new BridgeSkippedInfo(
                            candidate.FilePath, candidate.MethodName,
                            $"Pre-condition: {ex.Message}", new List<DiagnosticInfo>())
                        {
                            Facts = FactsOf(ex),
                        });
                    }
                    continue;
                }
                catch (Exception ex) when (ex is InvalidOperationException or SentinelException)
                {
                    // Other pre-condition failure (abstract, already async, event handler, etc.)
                    // Flag NeedsManualReview so this method is excluded from future bridge batches.
                    // TODO: migration flags written into source keep the diagnosis and lose the next step (plan_shared_text_builders_typed_facts Q21)
                    _logger.LogWarning(
                        "ConvertToAsyncBridge pre-condition failed for {Method}: {Message}",
                        candidate.MethodName, ex.Message);
                    try
                    {
                        var flagResult = await _asyncOptimizationEngine.FlagMigrationCandidateAsync(
                            candidate.FilePath, candidate.MethodName, "NeedsManualReview",
                            score: 0,
                            reason: $"Bridge pre-condition: {ex.Message}",
                            progress: progress,
                            cancellationToken: cancellationToken);
                        try
                        {
                            wrote |= WroteFiles(await _workspaceManager.ApplyProposedChangesAsync(flagResult.Changes, rollbackOnPartialFailure: true, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet));
                        }
                        catch (Exception writeEx) when (writeEx is IWriteFailure)
                        {
                            wrote |= writeEx is PartialWriteException;
                            _logger.LogWarning("NeedsManualReview flag write refused for {Method} in {File}: {Summary}",
                                candidate.MethodName, candidate.FilePath, ((IWriteFailure)writeEx).Failure.Summary);
                        }
                    }
                    catch (Exception flagEx) when (flagEx is not OperationCanceledException)
                    {
                        _logger.LogWarning(flagEx,
                            "Could not flag {Method} as NeedsManualReview after pre-condition failure",
                            candidate.MethodName);
                    }
                    skipped.Add(new BridgeSkippedInfo(
                        candidate.FilePath, candidate.MethodName,
                        $"Pre-condition: {ex.Message}", new List<DiagnosticInfo>())
                    {
                        Facts = FactsOf(ex),
                    });
                    continue;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Unexpected error -> also flag NeedsManualReview to prevent infinite retries.
                    _logger.LogError(ex,
                        "Unexpected error in ConvertToAsyncBridge for {Method}", candidate.MethodName);
                    try
                    {
                        var flagResult = await _asyncOptimizationEngine.FlagMigrationCandidateAsync(
                            candidate.FilePath, candidate.MethodName, "NeedsManualReview",
                            score: 0,
                            reason: $"Unexpected bridge error: {ex.Message}",
                            progress: progress,
                            cancellationToken: cancellationToken);
                        try
                        {
                            wrote |= WroteFiles(await _workspaceManager.ApplyProposedChangesAsync(flagResult.Changes, rollbackOnPartialFailure: true, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet));
                        }
                        catch (Exception writeEx) when (writeEx is IWriteFailure)
                        {
                            wrote |= writeEx is PartialWriteException;
                            _logger.LogWarning("NeedsManualReview flag write refused for {Method} in {File}: {Summary}",
                                candidate.MethodName, candidate.FilePath, ((IWriteFailure)writeEx).Failure.Summary);
                        }
                    }
                    catch (Exception flagEx) when (flagEx is not OperationCanceledException)
                    {
                        _logger.LogWarning(flagEx,
                            "Could not flag {Method} as NeedsManualReview after unexpected error",
                            candidate.MethodName);
                    }
                    skipped.Add(new BridgeSkippedInfo(
                        candidate.FilePath, candidate.MethodName,
                        $"Unexpected error: {ex.Message}", new List<DiagnosticInfo>())
                    {
                        Facts = FactsOf(ex),
                    });
                    continue;
                }

                // Step B (optional): propagate CT in the new async overload.
                string sourceToValidate = newSource;
                {
                    var asyncMethodNameForProp = candidate.MethodName + "Async";
                    if (propagateCancellationTokens)
                    {
                        try
                        {
                            // Propagate CT in the new async overload only (methodName + "Async").
                            // We must parse the updated source in-memory since it hasn't been written yet.
                            var (propagatedSource, _) = await _asyncOptimizationEngine
                                .PropagateCancellationTokenInSourceAsync(
                                    newSource, candidate.FilePath, asyncMethodNameForProp, progress, cancellationToken, candidateType);
                            sourceToValidate = propagatedSource;
                        }
                        catch (Exception propEx) when (propEx is not OperationCanceledException)
                        {
                            _logger.LogWarning(propEx,
                                "CT propagation failed for '{Method}' - continuing with unpropagated source",
                                asyncMethodNameForProp);
                            // Fall through with original bridge source
                        }
                    }

                    // Step B2: rewrite any [Obsolete("Asyncify-bridge: ...")] sync calls in the new
                    // async method body to await calls, using the in-memory source for the semantic model.
                    try
                    {
                        var bodyRewrite = await _asyncOptimizationEngine.RewriteObsoleteCallsInAsyncMethodAsync(
                            candidate.FilePath, asyncMethodNameForProp,
                            sourceText: sourceToValidate,
                            progress: progress,
                            cancellationToken: cancellationToken,
                            callerContainingType: candidateType);
                        if (bodyRewrite.Outcome == EditOutcome.Modified)
                        {
                            sourceToValidate = bodyRewrite.UpdatedText;
                        }
                    }
                    catch (AmbiguousTargetException ambiguousAsync)
                    {
                        // Another class in the file already declares the same XAsync the bridge just added; nothing is written yet.
                        _logger.LogWarning(
                            "Bridge skipped for '{Method}': {Message}", candidate.MethodName, ambiguousAsync.Message);
                        skipped.Add(new BridgeSkippedInfo(
                            candidate.FilePath, candidate.MethodName,
                            AmbiguousCallerReason(ambiguousAsync), new List<DiagnosticInfo>())
                        {
                            Facts = ambiguousAsync.Facts,
                        });
                        continue;
                    }
                    catch (Exception rewriteEx) when (rewriteEx is not OperationCanceledException)
                    {
                        _logger.LogWarning(rewriteEx,
                            "Bridge body rewrite failed for '{Method}' - continuing with unrewritten source",
                            asyncMethodNameForProp);
                    }
                }

                // Step C: validate in-memory -> no MSBuild required.
                Debug.WriteLine($"Validating in-memory for {candidate.MethodName} in {candidate.FilePath}...");
                var validation = await _validationEngine.ValidateChangesAsync(
                    new DocumentChangeSet { { candidate.FilePath, sourceToValidate } },
                    cancellationToken);

                if (validation.IsError)
                {
                    _logger.LogWarning(
                        "In-memory validation failed for {Method} ({DiagCount} errors): {FirstDiag}",
                        candidate.MethodName, validation.Diagnostics.Count,
                        validation.Diagnostics.Count > 0 ? $"[{validation.Diagnostics[0].Id}] {validation.Diagnostics[0].Message}" : "");

                    // Flag the method for manual review -> best effort, do not abort batch on failure.
                    // The skip message below reports the real write outcome, never an assumed success.
                    // Only the structured RefusalCode is surfaced; the free-text Summary and exceptions stay in the log.
                    var flagOutcome = "skipped; the manual-review flag could not be written";
                    try
                    {
                        var flagResult = await _asyncOptimizationEngine.FlagMigrationCandidateAsync(
                            candidate.FilePath, candidate.MethodName, "NeedsManualReview",
                            score: 0,
                            reason: $"Bridge produced {validation.Diagnostics.Count} compiler error(s){DiagSummary(validation.Diagnostics)}",
                            progress: progress,
                            cancellationToken: cancellationToken);
                        try
                        {
                            wrote |= WroteFiles(await _workspaceManager.ApplyProposedChangesAsync(flagResult.Changes, rollbackOnPartialFailure: true, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet));
                            flagOutcome = "flagged NeedsManualReview";
                        }
                        catch (Exception writeEx) when (writeEx is IWriteFailure)
                        {
                            wrote |= writeEx is PartialWriteException;
                            var failure = ((IWriteFailure)writeEx).Failure;
                            _logger.LogWarning("NeedsManualReview flag write refused for {Method} in {File}: {Summary}",
                                candidate.MethodName, candidate.FilePath, failure.Summary);
                            flagOutcome = string.IsNullOrEmpty(failure.RefusalCode)
                                ? "skipped; the manual-review flag could not be written"
                                : $"skipped; the manual-review flag could not be written ({failure.RefusalCode})";
                        }
                    }
                    catch (Exception flagEx) when (flagEx is not OperationCanceledException)
                    {
                        _logger.LogWarning(flagEx,
                            "Could not flag {Method} as NeedsManualReview - continuing",
                            candidate.MethodName);
                    }

                    _ledger.Record(candidate.FilePath, candidate.MethodName, "BridgeValidationFail",
                        validation.Diagnostics.Count > 0 ? $"[{validation.Diagnostics[0].Id}] {validation.Diagnostics[0].Message}" : null);
                    skipped.Add(new BridgeSkippedInfo(
                        candidate.FilePath, candidate.MethodName,
                        $"Validation produced {validation.Diagnostics.Count} compiler error(s){DiagSummary(validation.Diagnostics)}; {flagOutcome}",
                        validation.Diagnostics,
                        AttemptedSource: sourceToValidate));
                    continue;
                }

                // Step D: write to disk and refresh workspace.
                string? bridgeBeforeSource = File.Exists(candidate.FilePath)
                    ? await File.ReadAllTextAsync(candidate.FilePath, cancellationToken)
                    : null;

                // The chokepoint can refuse the write (EOL-style change, open ledger entry, I/O failure);
                // recording such a bridge as applied would send the uplift and CT phases after a method
                // that does not exist in the workspace.
                ApplyChangesResult bridgeApply;
                try
                {
                    bridgeApply = await _workspaceManager.ApplyProposedChangesAsync(
                        new DocumentChangeSet { { candidate.FilePath, sourceToValidate } }, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                }
                catch (Exception writeEx) when (writeEx is IWriteFailure)
                {
                    wrote |= writeEx is PartialWriteException;
                    var failure = ((IWriteFailure)writeEx).Failure;
                    _logger.LogWarning(
                        "Bridge write refused for {Method} in {File}: {Summary}",
                        candidate.MethodName, candidate.FilePath, failure.Summary);
                    _ledger.Record(candidate.FilePath, candidate.MethodName, "BridgeApplyFail", failure.Summary);
                    skipped.Add(new BridgeSkippedInfo(
                        candidate.FilePath, candidate.MethodName,
                        $"Write refused: {failure.Summary}",
                        new List<DiagnosticInfo>(),
                        AttemptedSource: sourceToValidate)
                    {
                        Facts = failure.Facts
                    });
                    continue;
                }

                wrote |= WroteFiles(bridgeApply);
                applied.Add(new BridgeAppliedInfo(
                    candidate.FilePath, candidate.MethodName, candidate.MethodName + "Async")
                {
                    BeforeSource = bridgeBeforeSource,
                    AfterSource = bridgeApply.WrittenTextFor(candidate.FilePath),
                });

                _ledger.Record(candidate.FilePath, candidate.MethodName, "Bridge");
                progress?.Report(new EngineProgress((float)applied.Count / eligible.Count, $"{applied.Count} of {eligible.Count}. Bridged {candidate.MethodName} in {candidate.FilePath}"));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && wrote)
            {
                break;
            }
        }

        // Determine why the batch stopped.
        int totalProcessed = applied.Count + skipped.Count;
        string stopReason;
        if (dryRun)
        {
            stopReason = "dry_run";
        }
        else if (totalProcessed >= eligible.Count)
        {
            stopReason = "batch_complete";
        }
        else
        {
            stopReason = "budget_exhausted";
        }

        // Remaining = total eligible that were not applied this run.
        int remaining = eligible.Count - applied.Count;

        // Decided by the token: a cancel during an apply can surface as a failed write, not as an exception.
        if (cancellationToken.IsCancellationRequested && i < eligible.Count)
        {
            if (!wrote)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            stopReason = CancelledStopReason;
        }

        return new BridgeBatchResult(applied, skipped, remaining, stopReason);
    }

    /// <summary>
    /// Binds the declaring type of each flagged candidate (display text, the same as <c>ObsoleteCallerFinding.CallerType</c>)
    /// so the bridge batch can tell same-named candidates in different classes apart. A candidate is located by file, name
    /// and line in the current workspace text; one that cannot be located maps to null (name-only behavior, same-named
    /// candidates stay ambiguous). Keyed by reference: the findings are records, and two flags on one method are equal.
    /// </summary>
    private async Task<Dictionary<MigrationCandidateFinding, string?>> ResolveCandidateContainingTypesAsync(
        IReadOnlyList<MigrationCandidateFinding> candidates,
        CancellationToken cancellationToken)
    {
        var types = new Dictionary<MigrationCandidateFinding, string?>(ReferenceEqualityComparer.Instance);
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        foreach (var fileGroup in candidates.GroupBy(c => c.FilePath))
        {
            var document = solution.GetDocumentIdsWithFilePath(fileGroup.Key)
                                   .Select(solution.GetDocument)
                                   .FirstInOrderOrDefault();
            var root = document == null ? null : await document.GetSyntaxRootAsync(cancellationToken);
            SemanticModel? model = null;
            foreach (var candidate in fileGroup)
            {
                // The line decides among same-named methods, so this is a position match, not a name-keyed first pick.
                var method = root?.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Where(m => m.Identifier.Text == candidate.MethodName)
                    .FirstInOrderOrDefault(m => m.GetLocation().GetLineSpan().StartLinePosition.Line + 1 == candidate.Line);
                if (method == null)
                {
                    types[candidate] = null;
                    continue;
                }

                // One bare compilation per file: a source-declared type displays the same without references.
                model ??= CSharpCompilation.Create("ContainingTypeLookup", new[] { method.SyntaxTree }).GetSemanticModel(method.SyntaxTree);
                types[candidate] = AsyncOptimizationEngine.ContainingTypeDisplay(method, model);
            }
        }

        return types;
    }

    // ──────────────────────────────────────────────────────────────────────────
    // FindAllBridgeWrapperMethodsAsync
    // ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Scans the solution (or a specific project) for sync bridge-wrapper methods -> those marked
    /// <c>[Obsolete("Asyncify-bridge: call XAsync instead.", …)]</c> -> and returns their names.
    /// <para>
    /// Used to build a global uplift target list that covers methods bridged in prior runs whose
    /// <c>[AsyncBridgeCandidate]</c> flags were already stripped, making them invisible to the
    /// current bridge batch's uplift scope.
    /// </para>
    /// </summary>
    /// <param name="projectName">
    /// Optional project name (partial match). <c>null</c> = entire solution.
    /// </param>
    public async Task<IReadOnlyList<string>> FindAllBridgeWrapperMethodsAsync(
        string? projectName = null,
        IProgress<EngineProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var results = new List<string>();

        // Unknown project names throw NotFoundException; null or empty means every project.
        if (!string.IsNullOrEmpty(projectName) &&
            !solution.Projects.Any(p => p.Name.Contains(projectName, StringComparison.OrdinalIgnoreCase)))
        {
            throw ProjectLookup.NotFound(projectName, solution, "projectName");
        }

        foreach (var project in solution.Projects)
        {
            if (projectName != null &&
                !project.Name.Contains(projectName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var document in project.Documents)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                var root = await document.GetSyntaxRootAsync(cancellationToken);
                if (root == null)
                {
                    continue;
                }

                foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    foreach (var attrList in method.AttributeLists)
                    {
                        foreach (var attr in attrList.Attributes)
                        {
                            if (!attr.Name.ToString().EndsWith("Obsolete", StringComparison.Ordinal))
                            {
                                continue;
                            }

                            var firstArg = attr.ArgumentList?.Arguments.FirstOrDefault()?.ToString() ?? "";
                            if (firstArg.Contains("Asyncify-bridge:", StringComparison.Ordinal))
                            {
                                results.Add(method.Identifier.Text);
                                goto NextMethod;
                            }
                        }
                    }
                NextMethod:;
                }
            }
        }

        return results.Distinct(StringComparer.Ordinal).ToList();
    }

    // ──────────────────────────────────────────────────────────────────────────
    // RunUpliftBatchAsync
    // ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Uplifts callers of an Asyncify-bridge sync wrapper to use the async overload directly.
    /// For each caller:
    /// <list type="number">
    ///   <item>Applies <c>ConvertToAsyncBridgeAsync</c> to the caller, creating a
    ///         <c>callerAsync(CancellationToken)</c> overload with the original body.</item>
    ///   <item>Rewrites the <c>callerAsync</c> body to replace
    ///         <c>bridgedMethod(args)</c> -> <c>await bridgedMethodAsync(args, cancellationToken)</c>.</item>
    ///   <item>Validates the combined transform in-memory using Roslyn compilation.</item>
    ///   <item>On success: writes the file to disk and refreshes the workspace.</item>
    ///   <item>On error: flags the caller with <c>[MigrationCandidate("NeedsManualReview")]</c>
    ///         and continues.</item>
    /// </list>
    /// </summary>
    /// <param name="bridgedMethodName">
    /// Name of the already-bridged (Obsolete-annotated) sync method whose callers should be
    /// uplifted. For example, if the bridge is <c>search()</c>, pass <c>"search"</c>.
    /// </param>
    /// <param name="projectName">
    /// Optional project name to restrict the caller scan. <c>null</c> = entire solution.
    /// </param>
    /// <param name="maxCallers">Maximum number of caller methods to process. Default 10.</param>
    /// <param name="dryRun">
    /// When <c>true</c>, returns what would be done without writing any files. Default <c>false</c>.
    /// </param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>
    /// A <see cref="UpliftBatchResult"/> describing uplifted, skipped, remaining caller count,
    /// and the reason the batch stopped.
    /// </returns>
    public async Task<UpliftBatchResult> RunUpliftBatchAsync(
        string bridgedMethodName,
        string? projectName = null,
        int maxCallers = 10,
        bool dryRun = false,
        bool propagateCancellationTokens = true,
        string? symbolId = null,
        IProgress<EngineProgress>? progress = default,
        CancellationToken cancellationToken = default)
    {
        // 1. Find all call sites that invoke the Asyncify-bridge sync wrapper.
        //    Filter by the standard Obsolete message pattern so we only match the
        //    specific bridge and not unrelated [Obsolete] methods.
        var asyncMethodName = bridgedMethodName + "Async";
        var messageFilter = $"Asyncify-bridge: call {asyncMethodName} instead.";

        var callerFindings = await _antiPatternEngine.FindObsoleteCallersAsync(
            messagePattern: messageFilter,
            filePath: null,
            projectName: projectName,
            symbolId: symbolId,
            cancellationToken: cancellationToken);

        int totalFound = callerFindings.Count;

        var uplifted = new List<UpliftCallerInfo>();
        var skipped = new List<UpliftSkippedInfo>();

        if (totalFound == 0)
        {
            _logger.LogDebug(
                "RunUpliftBatch '{BridgedMethod}': no callers found",
                bridgedMethodName);
            return new UpliftBatchResult(uplifted, skipped, 0, "no_callers");
        }

        // 2. Deduplicate to unique (filePath, callerMethod, callerType) triples and take up to maxCallers. The type keeps
        //    same-named callers in different classes apart; "<unknown>" (the finder could not bind it) becomes null.
        var callerPairs = callerFindings
            .Select(c => (c.FilePath, c.CallerMethod, CallerType: c.CallerType == "<unknown>" ? null : c.CallerType))
            .Distinct()
            .Take(maxCallers)
            .ToList();

        _logger.LogDebug(
            "RunUpliftBatch '{BridgedMethod}': {TotalFound} caller(s) found, processing {ToProcess}",
            bridgedMethodName, totalFound, callerPairs.Count);

        if (dryRun)
        {
            foreach (var (fp, cm, ct) in callerPairs)
            {
                uplifted.Add(new UpliftCallerInfo(fp, cm, cm + "Async") { CallerType = ct });
            }
            int dryRemaining = Math.Max(0, totalFound - callerPairs.Count);
            return new UpliftBatchResult(uplifted, skipped, dryRemaining, "dry_run");
        }

        // 3. Process callers grouped by file, one caller at a time: transform, validate,
        //    write to disk. Write-through -> no speculative in-memory-only accumulation across
        //    callers, so the workspace and disk never diverge mid-batch. A later caller in the
        //    same file sees the previous caller's applied change via the workspace, because
        //    ApplyProposedChangesAsync refreshes CurrentSolution immediately after every write.
        var fileGroups = callerPairs
            .GroupBy(pair => pair.FilePath)
            .ToList();

        int callerIndex = 0;
        bool wrote = false;
        foreach (var fileGroup in fileGroups)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                var callerFilePath = fileGroup.Key;
                var callersInFile = fileGroup.ToList();

                // Confirm the file exists (workspace or disk) before attempting any transform.
                Solution? initialSol = await _workspaceManager.TryGetSolutionAsync(ReadSource.Committed, cancellationToken);
                bool hasInitialDoc = initialSol?.GetDocumentIdsWithFilePath(callerFilePath).Any() == true;
                if (!hasInitialDoc && !File.Exists(callerFilePath))
                {
                    foreach (var (_, cm, ct) in callersInFile)
                    {
                        skipped.Add(new UpliftSkippedInfo(callerFilePath, cm,
                            "Caller file not found on disk.", new List<DiagnosticInfo>(), CallerType: ct,
                            Classification: FailureReason.SymbolNotResolved));
                    }

                    callerIndex += callersInFile.Count;
                    continue;
                }

                _logger.LogDebug(
                    "RunUpliftBatch: file '{File}' - {Count} caller(s)",
                    callerFilePath, callersInFile.Count);

                foreach (var (_, callerMethodName, callerType) in callersInFile)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    _logger.LogInformation(
                        "RunUpliftBatch [{GI}/{GT}]: {Caller} in {File}",
                        callerIndex + 1, callerPairs.Count, callerMethodName, callerFilePath);
                    callerIndex++;

                    // Read current state -> picks up each preceding caller's applied write.
                    string currentSource;
                    {
                        Solution? sol = await _workspaceManager.TryGetSolutionAsync(ReadSource.Committed, cancellationToken);
                        var wsDoc = sol?.GetDocumentIdsWithFilePath(callerFilePath)
                            .Select(id => sol.GetDocument(id)).FirstInOrderOrDefault();
                        currentSource = wsDoc != null
                            ? (await wsDoc.GetTextAsync(cancellationToken)).ToString()
                            : await File.ReadAllTextAsync(callerFilePath, cancellationToken);
                    }

                    // TODO: the uplift adds no System or System.Threading(.Tasks) usings, so a caller file without them is skipped on CS0246.
                    var (transformed, asyncName, skip) = await TryTransformCallerAsync(
                        callerFilePath, callerMethodName, bridgedMethodName,
                        currentSource, propagateCancellationTokens, progress, cancellationToken, callerType);

                    if (skip != null) { skipped.Add(skip with { CallerType = callerType }); continue; }

                    // Idempotency.
                    if (transformed == currentSource)
                    {
                        _ledger.Record(callerFilePath, callerMethodName, "UpliftIdempotentSkip");
                        skipped.Add(new UpliftSkippedInfo(callerFilePath, callerMethodName,
                            "already uplifted - no change produced", new List<DiagnosticInfo>(), CallerType: callerType));
                        continue;
                    }

                    var validation = await _validationEngine.ValidateChangesAsync(
                        new DocumentChangeSet { { callerFilePath, transformed! } },
                        cancellationToken);

                    if (validation.IsError)
                    {
                        _logger.LogWarning(
                            "In-memory validation failed for uplifted {Method} ({DiagCount} errors): {First}",
                            callerMethodName, validation.Diagnostics.Count,
                            validation.Diagnostics.Count > 0
                                ? $"[{validation.Diagnostics[0].Id}] {validation.Diagnostics[0].Message}"
                                : "");

                        var (upliftFlagOutcome, upliftFlagWrote) = await FlagBridgeCandidateForReviewAsync(
                            callerFilePath, callerMethodName, validation.Diagnostics, "Uplift", progress, cancellationToken);
                        wrote |= upliftFlagWrote;

                        _ledger.Record(callerFilePath, callerMethodName, "UpliftValidationFail",
                            validation.Diagnostics.Count > 0 ? $"[{validation.Diagnostics[0].Id}] {validation.Diagnostics[0].Message}" : null);
                        skipped.Add(new UpliftSkippedInfo(callerFilePath, callerMethodName,
                            $"Validation produced {validation.Diagnostics.Count} compiler error(s){DiagSummary(validation.Diagnostics)}; {upliftFlagOutcome}",
                            validation.Diagnostics,
                            AttemptedSource: transformed,
                            CallerType: callerType));
                        continue;
                    }

                    string? beforeSource = File.Exists(callerFilePath)
                        ? await File.ReadAllTextAsync(callerFilePath, cancellationToken) : null;

                    ApplyChangesResult upliftApply;
                    try
                    {
                        upliftApply = await _workspaceManager.ApplyProposedChangesAsync(
                            new DocumentChangeSet { { callerFilePath, transformed! } },
                            cancellationToken: cancellationToken, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                    }
                    catch (Exception writeEx) when (writeEx is IWriteFailure)
                    {
                        wrote |= writeEx is PartialWriteException;
                        var failure = ((IWriteFailure)writeEx).Failure;
                        _logger.LogWarning("Uplift write refused for {Method} in {File}: {Summary}",
                            callerMethodName, callerFilePath, failure.Summary);
                        skipped.Add(new UpliftSkippedInfo(callerFilePath, callerMethodName,
                            string.IsNullOrEmpty(failure.RefusalCode)
                                ? "skipped; the uplifted caller could not be written"
                                : $"skipped; the uplifted caller could not be written ({failure.RefusalCode})",
                            new List<DiagnosticInfo>(), CallerType: callerType)
                        {
                            Facts = failure.Facts
                        });
                        continue;
                    }

                    wrote |= WroteFiles(upliftApply);
                    uplifted.Add(new UpliftCallerInfo(callerFilePath, callerMethodName, asyncName!)
                    {
                        BeforeSource = beforeSource,
                        AfterSource = upliftApply.WrittenTextFor(callerFilePath),
                        CallerType = callerType
                    });
                    _ledger.Record(callerFilePath, callerMethodName, "Uplift");
                    progress?.Report(new EngineProgress(
                        (float)uplifted.Count / callerPairs.Count,
                        $"{uplifted.Count} of {callerPairs.Count}. Uplifted {callerMethodName} in {callerFilePath}"));
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && wrote)
            {
                break;
            }
        }

        // Determine stop reason.
        int totalProcessed = uplifted.Count + skipped.Count;
        string stopReason = totalProcessed >= callerPairs.Count ? "batch_complete" : "budget_exhausted";

        // Remaining = original finder count minus number actually uplifted.
        int remaining = Math.Max(0, totalFound - uplifted.Count);

        // Decided by the token: a cancel during an apply can surface as a failed write, not as an exception.
        if (cancellationToken.IsCancellationRequested && totalProcessed < callerPairs.Count)
        {
            if (!wrote)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            stopReason = CancelledStopReason;
        }

        return new UpliftBatchResult(uplifted, skipped, remaining, stopReason) { WroteFiles = wrote };
    }

    /// <summary>The typed facts an exception carries (a <see cref="SentinelException"/> does); empty for any other exception.</summary>
    private static IReadOnlyList<IEngineHint> FactsOf(Exception ex) => (ex as IHasFacts)?.Facts ?? [];

    /// <summary>
    /// Per-item skip reason for a same-named method the batch cannot tell apart: the lookup's candidate list (file:line each)
    /// without its tool-parameter hint, which does not apply to a batch that matches callers by name.
    /// </summary>
    private static string AmbiguousCallerReason(AmbiguousTargetException ex)
    {
        return RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.DescribeAmbiguityWithLocations(ex) + " The batch matches callers by name (and containing type when known) and did not pick one; uplift each by hand or rename one of them, then re-run.";
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Body rewriter helpers
    // ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Parses <paramref name="source"/>, locates the method named
    /// <paramref name="callerAsyncMethodName"/>, and rewrites every call to
    /// <paramref name="bridgedMethodName"/> inside that method's body as
    /// <c>await bridgedMethodNameAsync(args, cancellationToken)</c>.
    /// Returns the transformed full-file source (or the original if the method is not found).
    /// <paramref name="baseDocument"/> is the workspace document of the file; <paramref name="source"/> (the
    /// not-yet-written bridge output) is overlaid on it so the rewritten calls are formatted with the document's
    /// options and line ending, and every line the rewrite does not touch keeps its text.
    /// </summary>
    private static async Task<string> RewriteCallerAsyncBodyAsync(
        Document baseDocument,
        string source,
        string callerAsyncMethodName,
        string bridgedMethodName,
        string eol,
        CancellationToken cancellationToken,
        string? callerContainingType = null)
    {
        var preImage = baseDocument.WithText(SourceText.From(source));
        var root = await preImage.GetSyntaxRootAsync(cancellationToken)
            ?? throw new InvalidOperationException("Could not get a syntax root for the bridged caller source.");

        // Locate the callerAsync method to scope the rewrite. The bridge adds one XAsync to the caller's class, so a
        // second XAsync elsewhere in the file (another class) is told apart by callerContainingType; one that still matches
        // twice (or has no type to go by) is Ambiguous (AmbiguousTargetException), never a first pick.
        var callerAsyncMatches = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.Text == callerAsyncMethodName)
            .ToList();
        var callerAsyncMethod = NameTargetLookup.RequireSinglePreferringInterfacePair(
            AsyncOptimizationEngine.NarrowByContainingType(callerAsyncMatches, callerContainingType), "Method", callerAsyncMethodName);

        if (callerAsyncMethod == null)
        {
            // Nothing to rewrite -> the method was not found (should not normally happen).
            return source;
        }

        // Determine the cancellation-token expression to inject.
        // Use the existing CT param name so the argument binds to a variable already in scope.
        // Fall back to CancellationToken.None for methods that have no CT parameter (e.g. event
        // handlers whose signature is fixed by the delegate contract, or older async helpers).
        var ctParam = callerAsyncMethod.ParameterList.Parameters
            .AnyOneOrDefault(p => (p.Type?.ToString() ?? "").Contains("CancellationToken"));
        var ctExpression = ctParam?.Identifier.Text ?? "CancellationToken.None";

        // Apply the rewriter scoped to only this method's subtree.
        var rewriter = new BridgeCallRewriter(bridgedMethodName, ctExpression);
        var newMethod = (MethodDeclarationSyntax)rewriter.Visit(callerAsyncMethod)!;
        // Any delegate/lambda that now contains await must itself be marked async.
        newMethod = (MethodDeclarationSyntax)new AsyncOptimizationEngine.AsyncifyAnonymousFunctionsRewriter().Visit(newMethod)!;
        var newRoot = root.ReplaceNode(callerAsyncMethod, newMethod);

        return await RoslynFormattingHelper.FormatAnnotatedTextAsync(preImage, newRoot, eol, cancellationToken);
    }

    // ──────────────────────────────────────────────────────────────────────────
    // TryTransformCallerAsync
    // ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Runs uplift steps A-C (bridge, body-rewrite, CT-propagate) for one caller against
    /// <paramref name="preCheckSource"/>. Does NOT validate or write to disk.
    /// </summary>
    /// <returns>
    /// <c>(transformedSource, asyncName, null)</c> on success;
    /// <c>(null, null, skipInfo)</c> when the caller must be skipped.
    /// </returns>
    private async Task<(string? transformed, string? asyncName, UpliftSkippedInfo? skip)>
        TryTransformCallerAsync(
            string callerFilePath,
            string callerMethodName,
            string bridgedMethodName,
            string preCheckSource,
            bool propagateCancellationTokens,
            IProgress<EngineProgress>? progress,
            CancellationToken cancellationToken = default,
            string? callerContainingType = null)
    {
        // Pre-check: analyse the current in-memory source to determine the caller's async state.
        var preCheckTree = CSharpSyntaxTree.ParseText(preCheckSource, cancellationToken: cancellationToken);
        var preCheckRoot = preCheckTree.GetRoot(cancellationToken: cancellationToken);
        var preCheckMethods = preCheckRoot.DescendantNodes().OfType<MethodDeclarationSyntax>().ToList();
        // The batch carries the caller's name and, when the finder could bind it, its containing type (FindObsoleteCallers
        // pairs are deduplicated to file + name + type). The type tells same-named callers in different classes apart; two
        // methods that still match (same-class overloads), no match, or an unknown type are reported per item, never first-picked.
        MethodDeclarationSyntax? callerMethodNode;
        try
        {
            callerMethodNode = NameTargetLookup.RequireSinglePreferringInterfacePair(
                AsyncOptimizationEngine.NarrowByContainingType(
                    preCheckMethods.Where(m => m.Identifier.Text == callerMethodName).ToList(), callerContainingType),
                "Caller method", callerMethodName);
        }
        catch (AmbiguousTargetException ambiguousCaller)
        {
            return (null, null, new UpliftSkippedInfo(
                callerFilePath, callerMethodName, AmbiguousCallerReason(ambiguousCaller), new List<DiagnosticInfo>())
            {
                Facts = ambiguousCaller.Facts,
            });
        }

        // Non-method contexts (constructor, accessor, lambda) cannot be automatically uplifted.
        if (callerMethodNode == null && (callerMethodName.Contains('(') || callerMethodName.StartsWith('<')))
        {
            _logger.LogInformation(
                "TryTransformCaller: '{Method}' in {File} is not a regular method - flagging for manual review",
                callerMethodName, callerFilePath);
            return (null, null, new UpliftSkippedInfo(
                callerFilePath, callerMethodName,
                $"Not a regular method - manual uplift required: replace the sync bridge call in '{callerMethodName}'.",
                new List<DiagnosticInfo>(), NeedsManualReview: true));
        }

        bool callerIsAsync = callerMethodNode?.Modifiers.Any(m => m.IsKind(SyntaxKind.AsyncKeyword)) == true;
        // Class-scoped like ConvertToAsyncBridgeAsync's OverloadExists check: an XAsync in another class is not this caller's overload.
        var asyncOverloadName = callerMethodName + "Async";
        var asyncOverloadMatches = AsyncOptimizationEngine.NarrowByContainingType(
            preCheckMethods.Where(m => m.Identifier.Text == asyncOverloadName).ToList(), callerContainingType);
        bool asyncOverloadExists = callerMethodNode != null
            ? asyncOverloadMatches.Any(m => m.Parent == callerMethodNode.Parent)
            : asyncOverloadMatches.Count > 0;

        // ── Step A: bridge ──────────────────────────────────────────────────────
        string bridgedCallerSource;
        bool isEventHandlerInPlace = false;
        string? callerAsyncNameOverride = null;
        bool useSemanticRewrite = false;
        string? semanticCtExpression = null;

        if (callerIsAsync)
        {
            _logger.LogInformation(
                "TryTransformCaller: '{Method}' is already async - rewriting body in-place (semantic)",
                callerMethodName);
            bridgedCallerSource = preCheckSource;
            callerAsyncNameOverride = callerMethodName;
            bool callerReturnsVoid = callerMethodNode?.ReturnType.ToString() == "void";
            var callerCtParam = callerMethodNode?.ParameterList.Parameters
                .AnyOneOrDefault(p => (p.Type?.ToString() ?? "").Contains("CancellationToken"));
            semanticCtExpression = callerReturnsVoid ? null
                : (callerCtParam?.Identifier.Text ?? "CancellationToken.None");
            useSemanticRewrite = true;
        }
        else if (asyncOverloadExists)
        {
            _logger.LogInformation(
                "TryTransformCaller: '{Method}' has existing async overload - rewriting body directly (semantic)",
                callerMethodName);
            bridgedCallerSource = preCheckSource;
            MethodDeclarationSyntax? asyncOverloadNode;
            try
            {
                asyncOverloadNode = NameTargetLookup.RequireSinglePreferringInterfacePair(asyncOverloadMatches, "Async overload", asyncOverloadName);
            }
            catch (AmbiguousTargetException ambiguousOverload)
            {
                return (null, null, new UpliftSkippedInfo(
                    callerFilePath, callerMethodName, AmbiguousCallerReason(ambiguousOverload), new List<DiagnosticInfo>())
                {
                    Facts = ambiguousOverload.Facts,
                });
            }

            var asyncCtParam = asyncOverloadNode?.ParameterList.Parameters
                .AnyOneOrDefault(p => (p.Type?.ToString() ?? "").Contains("CancellationToken"));
            semanticCtExpression = asyncCtParam?.Identifier.Text ?? "CancellationToken.None";
            useSemanticRewrite = true;
        }
        else
        {
            // Normal path: ConvertToAsyncBridgeAsync reads from the workspace, which the batch
            // orchestrator keeps in sync with disk by writing each caller's change before
            // moving to the next (see RunUpliftBatchAsync).
            try
            {
                var result = await _asyncOptimizationEngine.ConvertToAsyncBridgeAsync(
                    callerFilePath, callerMethodName, progress, cancellationToken, callerContainingType);
                bridgedCallerSource = result.UpdatedText
                    ?? throw new InvalidOperationException("ConvertToAsyncBridgeAsync returned null source.");
            }
            catch (Exception ex) when (ex is AsyncBridgePreconditionException { Kind: AsyncBridgePreconditionKind.EventHandler })
            {
                _logger.LogInformation(
                    "TryTransformCaller: '{Method}' is an event handler - attempting in-place async void conversion",
                    callerMethodName);
                try
                {
                    var inPlace = await _asyncOptimizationEngine.ConvertEventHandlerCallerToAsyncVoidAsync(
                        callerFilePath, callerMethodName, cancellationToken: cancellationToken,
                        callerContainingType: callerContainingType);
                    bridgedCallerSource = inPlace.UpdatedText
                        ?? throw new InvalidOperationException("In-place async void conversion returned null source.");
                    isEventHandlerInPlace = true;
                }
                catch (Exception inPlaceEx) when (inPlaceEx is not OperationCanceledException)
                {
                    _logger.LogWarning(
                        "In-place async void conversion failed for '{Method}': {Message}",
                        callerMethodName, inPlaceEx.Message);
                    return (null, null, new UpliftSkippedInfo(
                        callerFilePath, callerMethodName,
                        $"Event handler in-place: {inPlaceEx.Message}", new List<DiagnosticInfo>())
                    {
                        Facts = FactsOf(inPlaceEx),
                    });
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or SentinelException)
            {
                _logger.LogWarning(
                    "Bridge pre-condition failed for caller {Method}: {Message}",
                    callerMethodName, ex.Message);
                return (null, null, new UpliftSkippedInfo(
                    callerFilePath, callerMethodName,
                    $"Bridge pre-condition: {ex.Message}", new List<DiagnosticInfo>())
                {
                    Facts = FactsOf(ex),
                });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Unexpected error bridging caller {Method}", callerMethodName);
                return (null, null, new UpliftSkippedInfo(
                    callerFilePath, callerMethodName,
                    $"Unexpected bridge error: {ex.Message}", new List<DiagnosticInfo>())
                {
                    Facts = FactsOf(ex),
                });
            }
        }

        // ── Step B: body rewrite ────────────────────────────────────────────────
        // SemanticBridgeCallRewriteAsync reads from the workspace, which the batch
        // orchestrator keeps in sync, so it always sees the accumulated state.
        string rewrittenSource;
        if (isEventHandlerInPlace)
        {
            rewrittenSource = bridgedCallerSource;
        }
        else if (useSemanticRewrite)
        {
            var rewriteTarget = callerAsyncNameOverride ?? (callerMethodName + "Async");
            try
            {
                var semanticResult = await SemanticBridgeCallRewriteAsync(
                    callerFilePath, rewriteTarget, bridgedMethodName, semanticCtExpression, progress, cancellationToken,
                    callerContainingType);
                if (semanticResult == null)
                {
                    return (null, null, new UpliftSkippedInfo(
                        callerFilePath, callerMethodName,
                        "Document not found in workspace for semantic body rewrite.", new List<DiagnosticInfo>()));
                }

                rewrittenSource = semanticResult;
            }
            catch (AmbiguousTargetException ambiguousTarget)
            {
                _logger.LogWarning(
                    "Semantic body rewrite skipped for {Method}: {Message}", rewriteTarget, ambiguousTarget.Message);
                return (null, null, new UpliftSkippedInfo(
                    callerFilePath, callerMethodName, AmbiguousCallerReason(ambiguousTarget), new List<DiagnosticInfo>())
                {
                    Facts = ambiguousTarget.Facts,
                });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(
                    "Semantic body rewrite failed for {Method}: {Message}", rewriteTarget, ex.Message);
                return (null, null, new UpliftSkippedInfo(
                    callerFilePath, callerMethodName,
                    $"Semantic body rewrite failed: {ex.Message}", new List<DiagnosticInfo>())
                {
                    Facts = FactsOf(ex),
                });
            }
        }
        else
        {
            var rewriteTarget = callerAsyncNameOverride ?? (callerMethodName + "Async");
            try
            {
                var callerSolution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
                var callerDocument = callerSolution.GetDocumentIdsWithFilePath(callerFilePath)
                                                   .Select(callerSolution.GetDocument)
                                                   .AnyOneOrDefault();
                if (callerDocument == null)
                {
                    return (null, null, new UpliftSkippedInfo(
                        callerFilePath, callerMethodName,
                        "Document not found in workspace for body rewrite.", new List<DiagnosticInfo>()));
                }

                rewrittenSource = await RewriteCallerAsyncBodyAsync(
                    callerDocument, bridgedCallerSource, rewriteTarget, bridgedMethodName,
                    await _workspaceManager.ResolveEolAsync(callerDocument, cancellationToken), cancellationToken,
                    callerContainingType);
            }
            catch (AmbiguousTargetException ambiguousTarget)
            {
                // Another class in the file already declares the same XAsync the bridge just added.
                _logger.LogWarning(
                    "Body rewrite skipped for {Method}: {Message}", rewriteTarget, ambiguousTarget.Message);
                return (null, null, new UpliftSkippedInfo(
                    callerFilePath, callerMethodName, AmbiguousCallerReason(ambiguousTarget), new List<DiagnosticInfo>())
                {
                    Facts = ambiguousTarget.Facts,
                });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(
                    "Body rewrite failed for {Method}: {Message}", rewriteTarget, ex.Message);
                return (null, null, new UpliftSkippedInfo(
                    callerFilePath, callerMethodName,
                    $"Body rewrite failed: {ex.Message}", new List<DiagnosticInfo>())
                {
                    Facts = FactsOf(ex),
                });
            }
        }

        // ── Step C: CT propagation ──────────────────────────────────────────────
        // PropagateCancellationTokenInSourceAsync is pure source-in/source-out -> no workspace read.
        bool skipCtPropagation = isEventHandlerInPlace || semanticCtExpression == null;
        string sourceResult = rewrittenSource;
        if (propagateCancellationTokens && !skipCtPropagation)
        {
            try
            {
                var callerAsyncName = callerAsyncNameOverride ?? (callerMethodName + "Async");
                var (propagated, _) = await _asyncOptimizationEngine
                    .PropagateCancellationTokenInSourceAsync(
                        rewrittenSource, callerFilePath, callerAsyncName, progress, cancellationToken, callerContainingType);
                sourceResult = propagated;
            }
            catch (Exception propEx) when (propEx is not OperationCanceledException)
            {
                _logger.LogWarning(propEx,
                    "CT propagation failed for '{Method}' - using unrewritten source",
                    callerAsyncNameOverride ?? (callerMethodName + "Async"));
            }
        }

        string resolvedAsyncName = isEventHandlerInPlace
            ? callerMethodName
            : (callerAsyncNameOverride ?? (callerMethodName + "Async"));
        return (sourceResult, resolvedAsyncName, null);
    }

    // SemanticBridgeCallRewriteAsync
    // ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Semantically rewrites calls to the specific Asyncify-bridge sync wrapper inside
    /// <paramref name="targetMethodName"/> to <c>await bridgedMethodAsync(args[, ct])</c>.
    /// Uses the workspace semantic model to confirm each call resolves to the bridged method
    /// (identified by its <c>[Obsolete("Asyncify-bridge:")]</c> attribute) so that
    /// same-named methods on unrelated types are never rewritten.
    /// </summary>
    /// <param name="cancellationTokenExpression">
    /// Expression to inject as the final CT argument. <c>null</c> omits CT entirely ->
    /// used for <c>async void</c> event handlers whose signatures cannot carry a CT parameter.
    /// </param>
    /// <returns>Rewritten source, or <c>null</c> when the document is not in the workspace.</returns>
    private async Task<string?> SemanticBridgeCallRewriteAsync(
        string filePath,
        string targetMethodName,
        string bridgedMethodName,
        string? cancellationTokenExpression,
        IProgress<EngineProgress>? progress = null,
        CancellationToken cancellationToken = default,
        string? callerContainingType = null)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = solution.GetDocumentIdsWithFilePath(filePath)
                               .Select(solution.GetDocument)
                               .AnyOneOrDefault();
        if (document == null)
        {
            return null;
        }

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (root == null || semanticModel == null)
        {
            return null;
        }

        // Same narrowing as TryTransformCallerAsync used on this workspace text just before the call: callerContainingType
        // tells same-named methods in different classes apart, and a name that still matches twice throws
        // AmbiguousTargetException (reported per item by the caller) instead of picking the first.
        var targetMatches = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.Text == targetMethodName)
            .ToList();
        var targetMethod = NameTargetLookup.RequireSinglePreferringInterfacePair(
            AsyncOptimizationEngine.NarrowByContainingType(targetMatches, callerContainingType, semanticModel),
            "Method", targetMethodName);
        if (targetMethod == null)
        {
            return null;
        }

        var asyncMethodName = bridgedMethodName + "Async";
        const string BridgeCallAnnotation = "AsyncifyBridgeCallSemantic";

        // Identify only the invocations that resolve to the specific [Obsolete("Asyncify-bridge:")] sync wrapper.
        var bridgeCallNodes = new Dictionary<InvocationExpressionSyntax, bool>(ReferenceEqualityComparer.Instance);
        foreach (var inv in targetMethod.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var sym = semanticModel.GetSymbolInfo(inv, cancellationToken).Symbol as IMethodSymbol;
            if (sym == null || sym.Name != bridgedMethodName)
            {
                continue;
            }

            var obsoleteMsg = sym.GetAttributes()
                .ExactlyOneOrDefault(a => a.AttributeClass?.Name is "ObsoleteAttribute")
                ?.ConstructorArguments.FirstInOrderOrDefault().Value as string;
            if (obsoleteMsg != null && obsoleteMsg.StartsWith("Asyncify-bridge:", StringComparison.Ordinal))
            {
                bridgeCallNodes[inv] = true;
            }
        }

        if (bridgeCallNodes.Count == 0)
        {
            return root.ToFullString();
        }

        // Annotate the confirmed bridge-call nodes before any structural rewrites.
        var annotatedRoot = root.ReplaceNodes(
            bridgeCallNodes.Keys,
            (original, _) => original.WithAdditionalAnnotations(new SyntaxAnnotation(BridgeCallAnnotation)));

        // The annotations only add markers, never text, so targetMethod's span finds the same method in the annotated tree.
        var annotatedMethod = (MethodDeclarationSyntax)annotatedRoot.FindNode(targetMethod.Span);

        var rewrittenMethod = annotatedMethod.ReplaceNodes(
            annotatedMethod.DescendantNodes()
                           .OfType<InvocationExpressionSyntax>()
                           .Where(inv => inv.HasAnnotations(BridgeCallAnnotation))
                           .ToList(),
            (original, _) =>
            {
                ExpressionSyntax? newExpr = original.Expression switch
                {
                    IdentifierNameSyntax id =>
                        SyntaxFactory.IdentifierName(asyncMethodName).WithTriviaFrom(id),
                    MemberAccessExpressionSyntax ma =>
                        ma.WithName(SyntaxFactory.IdentifierName(asyncMethodName).WithTriviaFrom(ma.Name)),
                    _ => null,
                };
                if (newExpr == null)
                {
                    return original;
                }

                var renamedCall = original.WithExpression(newExpr);

                if (cancellationTokenExpression != null)
                {
                    var ctArg = SyntaxFactory.Argument(SyntaxFactory.ParseExpression(cancellationTokenExpression));
                    renamedCall = renamedCall.WithArgumentList(renamedCall.ArgumentList.AddArguments(ctArg));
                }

                bool needsParens = original.Parent is MemberAccessExpressionSyntax
                                || original.Parent is ElementAccessExpressionSyntax
                                || original.Parent is ConditionalAccessExpressionSyntax;

                var awaitedCall = renamedCall.WithoutLeadingTrivia();
                ExpressionSyntax awaitExpr = SyntaxFactory.AwaitExpression(
                    SyntaxFactory.Token(SyntaxKind.AwaitKeyword).WithTrailingTrivia(SyntaxFactory.Space),
                    awaitedCall);

                return (needsParens
                    ? (ExpressionSyntax)SyntaxFactory.ParenthesizedExpression(awaitExpr)
                    : awaitExpr)
                    .WithLeadingTrivia(original.GetLeadingTrivia())
                    // The appended CT argument has no trivia: the formatter spaces the argument list.
                    .WithAdditionalAnnotations(Formatter.Annotation);
            });

        var newRoot = (SyntaxNode)annotatedRoot.ReplaceNode(annotatedMethod, rewrittenMethod);
        newRoot = new AsyncOptimizationEngine.AsyncifyAnonymousFunctionsRewriter().Visit(newRoot)!;

        return await RoslynFormattingHelper.FormatAnnotatedTextAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
    }

    // ──────────────────────────────────────────────────────────────────────────
    // BridgeCallRewriter -> inner CSharpSyntaxRewriter
    // ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A <see cref="CSharpSyntaxRewriter"/> that rewrites calls to a specific sync bridge method
    /// as awaited calls to its async counterpart:
    /// <code>bridgedMethod(args) -> await bridgedMethodAsync(args, cancellationToken)</code>
    /// Handles both unqualified calls (<c>method()</c>) and member-access calls
    /// (<c>this.method()</c> or <c>obj.method()</c>). Skips invocations that are already wrapped
    /// in an <c>await</c> expression to prevent double-wrapping.
    /// </summary>
    private sealed class BridgeCallRewriter : CSharpSyntaxRewriter
    {
        private readonly string _bridgedMethodName;
        private readonly string _asyncMethodName;
        private readonly string _cancellationTokenExpression;

        /// <summary>
        /// Initialises the rewriter for the given bridged sync method name.
        /// </summary>
        /// <param name="bridgedMethodName">
        /// The name of the sync bridge method to replace (e.g. <c>"search"</c>).
        /// The async overload name is derived by appending <c>"Async"</c>.
        /// </param>
        /// <param name="cancellationTokenExpression">
        /// Expression to inject as the final CT argument (e.g. <c>"cancellationToken"</c>,
        /// <c>"ct"</c>, or <c>"CancellationToken.None"</c> for event handlers and other
        /// methods whose signature cannot carry a CT parameter).
        /// </param>
        public BridgeCallRewriter(string bridgedMethodName, string cancellationTokenExpression = "cancellationToken")
        {
            _bridgedMethodName = bridgedMethodName;
            _asyncMethodName = bridgedMethodName + "Async";
            _cancellationTokenExpression = cancellationTokenExpression;
        }

        /// <inheritdoc/>
        public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            // Let the base visitor recurse into children first so nested calls are handled.
            var visited = (InvocationExpressionSyntax)base.VisitInvocationExpression(node)!;

            // Determine whether this invocation targets the bridged method.
            string? calledName;
            ExpressionSyntax newExpression;

            switch (visited.Expression)
            {
                // Unqualified call: search(args)
                case IdentifierNameSyntax id when id.Identifier.Text == _bridgedMethodName:
                    calledName = id.Identifier.Text;
                    newExpression = SyntaxFactory.IdentifierName(_asyncMethodName)
                                                 .WithTriviaFrom(id);
                    break;

                // Member-access call: this.search(args) or obj.search(args)
                case MemberAccessExpressionSyntax ma when ma.Name.Identifier.Text == _bridgedMethodName:
                    calledName = ma.Name.Identifier.Text;
                    newExpression = ma.WithName(
                        SyntaxFactory.IdentifierName(_asyncMethodName)
                                     .WithTriviaFrom(ma.Name));
                    break;

                default:
                    // Not targeting the bridged method -> leave unchanged.
                    return visited;
            }

            _ = calledName; // suppress unused-variable warning

            // Use node.Parent (original, tree-rooted) for parent context -> visited may be detached.

            // If the invocation is already the direct operand of an await expression,
            // only rename the method -> don't add another await or another cancellationToken arg.
            if (node.Parent is AwaitExpressionSyntax)
            {
                return visited.WithExpression(newExpression);
            }

            // Append the cancellation-token expression as the final positional argument.
            // Expression is either an identifier (e.g. "cancellationToken") or a member access
            // (e.g. "CancellationToken.None") -> ParseExpression handles both forms.
            var ctArg = SyntaxFactory.Argument(SyntaxFactory.ParseExpression(_cancellationTokenExpression));
            var newArgList = visited.ArgumentList.AddArguments(ctArg);

            var rewrittenCall = visited
                .WithExpression(newExpression)
                .WithArgumentList(newArgList)
                .WithoutLeadingTrivia();

            // When the bridge call is chained -> Foo().Rows, Foo().AsDataView(), Foo()[i] -> the
            // await must be parenthesised so that member/element access binds to the awaited value,
            // not to the Task:  Foo().Rows -> (await FooAsync(cancellationToken)).Rows
            // Without parens, `await FooAsync(cancellationToken).Rows` is parsed as `await (FooAsync(cancellationToken).Rows)`,
            // which fails to compile because Task<T> has no such member.
            bool needsParens = node.Parent is MemberAccessExpressionSyntax
                            || node.Parent is ElementAccessExpressionSyntax
                            || node.Parent is ConditionalAccessExpressionSyntax;

            var awaitExpr = SyntaxFactory.AwaitExpression(
                    SyntaxFactory.Token(SyntaxKind.AwaitKeyword)
                                 .WithTrailingTrivia(SyntaxFactory.Space),
                    rewrittenCall);

            // The appended CT argument has no trivia: the formatter annotation lets the caller space the argument list.
            return needsParens
                ? (SyntaxNode)SyntaxFactory.ParenthesizedExpression(awaitExpr)
                    .WithLeadingTrivia(visited.GetLeadingTrivia())
                    .WithAdditionalAnnotations(Formatter.Annotation)
                : awaitExpr.WithLeadingTrivia(visited.GetLeadingTrivia()).WithAdditionalAnnotations(Formatter.Annotation);
        }
    }

    // ──────────────────────────────────────────────────────────────────────────
    // PropagateCancellationTokenBatchAsync
    // ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Propagates CancellationToken parameters to async callees across a batch of files.
    /// For each file in <paramref name="input"/>:
    /// <list type="number">
    ///   <item>Calls <see cref="AsyncOptimizationEngine.PropagateCancellationTokenInFileAsync"/>
    ///         to compute the updated source.</item>
    ///   <item>Validates the result with in-memory Roslyn compilation.</item>
    ///   <item>On success: writes to disk and refreshes the workspace.</item>
    ///   <item>On error: if <c>FlagFailures=true</c>, flags each modified method with
    ///         <c>[MigrationCandidate("NeedsManualReview")]</c> and continues.</item>
    /// </list>
    /// </summary>
    public async Task<PropagateCtBatchResult> PropagateCancellationTokenBatchAsync(
        PropagateCtBatchInput input,
        IProgress<EngineProgress>? progress = default,
        CancellationToken cancellationToken = default)
    {
        var batchResult = new PropagateCtBatchResult();

        if (input.DryRun)
        {
            // Dry-run: compute results without writing
            int processed = 0;
            foreach (var target in input.Targets)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                if (processed >= input.MaxFiles)
                {
                    break;
                }

                try
                {
                    var (_, fileResult) = await _asyncOptimizationEngine
                        .PropagateCancellationTokenInFileAsync(
                            target.FilePath, target.MethodNames, progress: progress, cancellationToken: cancellationToken);
                    fileResult.FilePath = target.FilePath;
                    batchResult.Applied.Add(fileResult);
                    batchResult.TotalForwarded += fileResult.TotalForwarded;
                    batchResult.TotalSkipped += fileResult.TotalSkipped;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    batchResult.Failed.Add(new PropagateCtFileFailure
                    {
                        FilePath = target.FilePath,
                        Reason = ex.Message,
                        Facts = FactsOf(ex)
                    });
                }
                processed++;
            }
            // A dry run writes nothing, so a cancel that cut it short has nothing to report.
            if (processed < input.Targets.Count)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            batchResult.RemainingFiles = Math.Max(0, input.Targets.Count - processed);
            batchResult.StopReason = "dry_run";
            return batchResult;
        }

        int filesProcessed = 0;
        bool wrote = false;
        foreach (var target in input.Targets)
        {
            if (filesProcessed >= input.MaxFiles)
            {
                batchResult.RemainingFiles = input.Targets.Count - filesProcessed;
                batchResult.StopReason = "budget_exhausted";
                break;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                string updatedSource;
                PropagateCtFileResult fileResult;
                try
                {
                    (updatedSource, fileResult) = await _asyncOptimizationEngine
                        .PropagateCancellationTokenInFileAsync(
                            target.FilePath, target.MethodNames, progress: progress, cancellationToken: cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "PropagateCancellationToken failed for file '{File}'", target.FilePath);
                    batchResult.Failed.Add(new PropagateCtFileFailure
                    {
                        FilePath = target.FilePath,
                        Reason = ex.Message,
                        Facts = FactsOf(ex)
                    });
                    filesProcessed++;
                    continue;
                }

                fileResult.FilePath = target.FilePath;

                // If nothing was forwarded, skip validation/write
                if (fileResult.TotalForwarded == 0)
                {
                    batchResult.Applied.Add(fileResult);
                    batchResult.TotalSkipped += fileResult.TotalSkipped;
                    filesProcessed++;
                    continue;
                }

                // Validate
                var validation = await _validationEngine.ValidateChangesAsync(
                    new DocumentChangeSet { { target.FilePath, updatedSource } },
                    cancellationToken: cancellationToken);

                if (validation.IsError)
                {
                    var diagMessages = validation.Diagnostics
                        .Select(d => $"[{d.Id}] {d.Message} ({d.FilePath}:{d.StartLine})")
                        .ToList();

                    _logger.LogWarning(
                        "PropagateCtBatch validation failed for '{File}' ({N} errors): {First}",
                        target.FilePath, validation.Diagnostics.Count,
                        diagMessages.FirstInOrderOrDefault() ?? "");

                    var failure = new PropagateCtFileFailure
                    {
                        FilePath = target.FilePath,
                        Reason = $"Validation produced {validation.Diagnostics.Count} compiler error(s)",
                        Diagnostics = validation.Diagnostics.ToList()
                    };

                    // Flag each modified method if requested
                    if (input.FlagFailures)
                    {
                        foreach (var perMethod in fileResult.PerMethod.Where(m => m.ForwardedCount > 0))
                        {
                            try
                            {
                                var flagResult = await _asyncOptimizationEngine.FlagMigrationCandidateAsync(
                                    target.FilePath, perMethod.MethodName, "CancellationTokenForwardCandidate",
                                    score: 90,
                                    reason: $"PropagateCtBatch produced {validation.Diagnostics.Count} compiler error(s)",
                                    cancellationToken: cancellationToken);
                                try
                                {
                                    wrote |= WroteFiles(await _workspaceManager.ApplyProposedChangesAsync(flagResult.Changes, rollbackOnPartialFailure: true, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet));
                                }
                                catch (Exception writeEx) when (writeEx is IWriteFailure)
                                {
                                    wrote |= writeEx is PartialWriteException;
                                    _logger.LogWarning("NeedsManualReview flag write refused for {Method} in {File}: {Summary}",
                                        perMethod.MethodName, target.FilePath, ((IWriteFailure)writeEx).Failure.Summary);
                                    continue;
                                }

                                failure.FlaggedMethods.Add(perMethod.MethodName);
                            }
                            catch (Exception flagEx) when (flagEx is not OperationCanceledException)
                            {
                                _logger.LogWarning(flagEx,
                                    "Could not flag method {Method} as NeedsManualReview", perMethod.MethodName);
                            }
                        }
                    }

                    batchResult.Failed.Add(failure);
                    filesProcessed++;
                    continue;
                }

                // Write to disk
                string? ctBeforeSource = File.Exists(target.FilePath)
                    ? await File.ReadAllTextAsync(target.FilePath, cancellationToken)
                    : null;

                try
                {
                    var applied = await _workspaceManager.ApplyProposedChangesAsync(
                        new DocumentChangeSet { { target.FilePath, updatedSource } },
                        cancellationToken: cancellationToken, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                    wrote |= WroteFiles(applied);
                    fileResult.AfterSource = applied.WrittenTextFor(target.FilePath);
                }
                catch (Exception writeEx) when (writeEx is IWriteFailure)
                {
                    wrote |= writeEx is PartialWriteException;
                    var failure = ((IWriteFailure)writeEx).Failure;
                    _logger.LogWarning("PropagateCtBatch write refused for '{File}': {Summary}",
                        target.FilePath, failure.Summary);
                    batchResult.Failed.Add(new PropagateCtFileFailure
                    {
                        FilePath = target.FilePath,
                        Reason = string.IsNullOrEmpty(failure.RefusalCode)
                            ? "The updated file could not be written"
                            : $"The updated file could not be written ({failure.RefusalCode})",
                        Facts = failure.Facts
                    });
                    filesProcessed++;
                    continue;
                }

                fileResult.BeforeSource = ctBeforeSource;
                batchResult.Applied.Add(fileResult);
                batchResult.TotalForwarded += fileResult.TotalForwarded;
                _ledger.Record(target.FilePath, "(ct-propagate)", "CtPropagated");
                batchResult.TotalSkipped += fileResult.TotalSkipped;
                filesProcessed++;

                progress?.Report(new EngineProgress(
                    (float)filesProcessed / input.Targets.Count,
                    $"{filesProcessed} of {input.Targets.Count}. Processed {target.FilePath} with {fileResult.TotalForwarded} forwarded and {fileResult.TotalSkipped} skipped methods."));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && wrote)
            {
                break;
            }
        }

        // Decided by the token: a cancel during an apply can surface as a failed write, not as an exception.
        if (cancellationToken.IsCancellationRequested && filesProcessed < input.Targets.Count)
        {
            if (!wrote)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            batchResult.RemainingFiles = input.Targets.Count - filesProcessed;
            batchResult.StopReason = CancelledStopReason;
        }
        else if (string.IsNullOrEmpty(batchResult.StopReason))
        {
            batchResult.StopReason = filesProcessed >= input.Targets.Count
                ? "batch_complete"
                : "budget_exhausted";
        }

        return batchResult;
    }

    // RunUpliftBatchMultiAsync
    // ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Runs <see cref="RunUpliftBatchAsync"/> for each bridged method in <paramref name="input"/>,
    /// collecting per-method and aggregate results. Failed methods do not block subsequent ones.
    /// </summary>
    public async Task<UpliftBatchMultiResult> RunUpliftBatchMultiAsync(
        UpliftBatchMultiInput input,
        IProgress<EngineProgress>? progress = default,
        CancellationToken cancellationToken = default)
    {
        var result = new UpliftBatchMultiResult();
        bool wrote = false;
        bool cancelled = false;
        int targetsProcessed = 0;

        foreach (var target in input.Targets)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                var methodResult = new UpliftBatchMultiMethodResult
                {
                    BridgedMethodName = target.BridgedMethodName,
                    ProjectName = target.ProjectName,
                };

                try
                {
                    _logger.LogInformation(
                        "RunUpliftBatchMulti: processing '{Method}' (project: {Project})",
                        target.BridgedMethodName, target.ProjectName ?? "all");

                    methodResult.Result = await RunUpliftBatchAsync(
                        target.BridgedMethodName,
                        target.ProjectName,
                        input.MaxCallersPerMethod,
                        input.DryRun,
                        input.PropagateCancellationTokens,
                        symbolId: target.SymbolId,
                        progress: progress,
                        cancellationToken: cancellationToken);

                    wrote |= methodResult.Result.WroteFiles;
                    cancelled = methodResult.Result.StopReason == CancelledStopReason;
                    result.TotalUplifted += methodResult.Result.Uplifted.Count;
                    result.TotalSkipped += methodResult.Result.Skipped.Count;
                    result.TotalRemainingCallers += methodResult.Result.RemainingCallers;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex,
                        "RunUpliftBatchMulti: error processing '{Method}'", target.BridgedMethodName);
                    methodResult.Error = ex.Message;
                    methodResult.Facts = FactsOf(ex);
                }

                result.PerMethod.Add(methodResult);
                targetsProcessed++;

                // With no caller seen yet the fraction is the share of targets processed, not 0/0.
                int handledCallers = result.TotalUplifted + result.TotalSkipped;
                int knownCallers = handledCallers + result.TotalRemainingCallers;
                progress?.Report(new EngineProgress(
                    knownCallers == 0 ? (float)targetsProcessed / input.Targets.Count : (float)handledCallers / knownCallers,
                    $"Completed processing '{target.BridgedMethodName}'. Total uplifted so far: {result.TotalUplifted}, skipped: {result.TotalSkipped}, remaining callers: {result.TotalRemainingCallers}."));

                if (cancelled)
                {
                    break;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && wrote)
            {
                break;
            }
        }

        result.StopReason = input.DryRun ? "dry_run" : "batch_complete";

        if (cancellationToken.IsCancellationRequested && (cancelled || targetsProcessed < input.Targets.Count))
        {
            if (!wrote)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            result.StopReason = CancelledStopReason;
        }

        return result;
    }

    /// <summary>
    /// Formats the first <paramref name="n"/> diagnostics into a compact inline summary for
    /// inclusion in Reason strings -> e.g. " -> [CS7036] No arg for 'cancellationToken' (+1 more)".
    /// Returns an empty string when <paramref name="diags"/> is empty.
    /// </summary>
    private static string DiagSummary(List<DiagnosticInfo> diags, int n = 2)
    {
        if (diags.Count == 0)
        {
            return "";
        }

        var top = string.Join("; ", diags.Take(n).Select(d => $"[{d.Id}] {d.Message}"));
        return diags.Count > n ? $" - {top} (+{diags.Count - n} more)" : $" - {top}";
    }

    /// <summary>
    /// Best-effort NeedsManualReview flag write for a bridge or uplift candidate whose validation failed.
    /// The producer label ("Bridge" or "Uplift") prefixes the flag reason.
    /// Returns the outcome phrase for the skip message: "flagged NeedsManualReview" only when the flag
    /// write was applied, otherwise a "skipped; ..." phrase. Never throws; the batch continues either way.
    /// </summary>
    private async Task<(string Outcome, bool Wrote)> FlagBridgeCandidateForReviewAsync(
        FilePathWrapper filePath,
        string methodName,
        List<DiagnosticInfo> diagnostics,
        string producer,
        IProgress<EngineProgress>? progress,
        CancellationToken cancellationToken,
        string? callerContainingType = null)
    {
        var flagOutcome = "skipped; the manual-review flag could not be written";
        var wrote = false;
        try
        {
            var flagResult = await _asyncOptimizationEngine.FlagMigrationCandidateAsync(
                filePath, methodName, "NeedsManualReview",
                score: 0,
                reason: $"{producer} produced {diagnostics.Count} compiler error(s){DiagSummary(diagnostics)}",
                callerContainingType: callerContainingType,
                progress: progress,
                cancellationToken: cancellationToken);
            try
            {
                wrote = WroteFiles(await _workspaceManager.ApplyProposedChangesAsync(flagResult.Changes, rollbackOnPartialFailure: true, cancellationToken: cancellationToken, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet));
                flagOutcome = "flagged NeedsManualReview";
            }
            catch (Exception writeEx) when (writeEx is IWriteFailure)
            {
                wrote = writeEx is PartialWriteException;
                var failure = ((IWriteFailure)writeEx).Failure;
                _logger.LogWarning("NeedsManualReview flag write refused for {Method} in {File}: {Summary}",
                    methodName, filePath, failure.Summary);
                flagOutcome = string.IsNullOrEmpty(failure.RefusalCode)
                    ? "skipped; the manual-review flag could not be written"
                    : $"skipped; the manual-review flag could not be written ({failure.RefusalCode})";
            }
        }
        catch (Exception flagEx) when (flagEx is not OperationCanceledException)
        {
            _logger.LogWarning(flagEx, "Could not flag {Method} as NeedsManualReview - continuing", methodName);
        }

        return (flagOutcome, wrote);
    }
}

