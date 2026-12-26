using System.Reflection;
using System.Text.Json.Serialization;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Common.ResultContract;

// ── ErrorData codes ───────────────────────────────────────────────────────────────
public static class FailureCode
{
    public const string SolutionNotLoaded = "SolutionNotLoaded";
    public const string SolutionLoadTimeout = "SolutionLoadTimeout";
    public const string InvalidArgument = "InvalidArgument";
    /// <summary>The build did not start; <see cref="BuildFailed"/> means the build ran and failed.</summary>
    public const string BuildNotRun = "BuildNotRun";
    /// <summary>The build or test run did not start: another one held this server's build gate for the whole bounded wait.</summary>
    public const string BuildGateBusy = "BuildGateBusy";
    public const string BuildFailed = "BuildFailed";
    /// <summary>The test run did not start; <see cref="TestRunFailed"/> means the run completed with failures (engine-level view).</summary>
    public const string TestRunNotRun = "TestRunNotRun";
    public const string TestRunFailed = "TestRunFailed";
    /// <summary>The test run started but at least one project did not complete (timeout, hang or no TRX); the response keeps the partial results.</summary>
    public const string TestRunIncomplete = "TestRunIncomplete";
    /// <summary>The scope holds no project to build, or no test project to run.</summary>
    public const string NoProjects = "NoProjects";
    public const string NotFound = "NotFound";
    /// <summary>
    /// The solution file exists but could not be loaded; the message names the load errors and the server log holds them in full.
    /// A path that does not exist is <see cref="NotFound"/>. Maps to <see cref="ResultStatus.Failed"/>.
    /// </summary>
    public const string LoadFailed = "LoadFailed";
    public const string Ambiguous = "Ambiguous";

    /// <summary>
    /// A contextSnippet/oldContent matched the file only at a looser whitespace tolerance than the call accepts
    /// (for example the snippet's indentation or line endings differ from the file's), so nothing was located or
    /// applied. The message lists each near-match as the file's own copy-ready lines plus the exact whitespace
    /// differences; resend the file's text as shown. Distinct from <see cref="NotFound"/> (nothing close exists:
    /// re-read the file) and <see cref="Ambiguous"/> (several accepted matches: pick one).
    /// </summary>
    public const string MatchedLooserThanRequested = "MatchedLooserThanRequested";

    public const string DiffApplyFailed = "DiffApplyFailed";
    public const string Exception = "Exception";
    public const string NotImplemented = "NotImplemented";
    public const string SessionHalted = "SessionHalted";

    /// <summary>
    /// Legacy code: a search that matches nothing is now a successful, empty result (isError false, empty payload, guidance in the payload's otherData). Kept for compatibility; no tool returns it.
    /// </summary>
    public const string NoMatches = "NoMatches";

    /// <summary>
    /// The request was refused as sent and nothing was changed. Returned by <c>ApplyDiff</c> when a
    /// <c>files</c>-format apply would remove more than its size threshold of a file's lines or active code
    /// lines, and by <c>McpServerControl</c> when <c>operation: StopServer</c> lacks its
    /// <c>confirmServerStop</c> value. There is no replay token: the message states what to send instead.
    /// </summary>
    public const string ConfirmationRequired = "ConfirmationRequired";

    /// <summary>
    /// MoveMember's changeset was rejected by the compile-gate because one or more call sites
    /// of a moved instance member could not be rewritten unambiguously, and the engine already
    /// explained exactly why (see MoveMemberResult.PendingLedgerEntries/SkippedCallSites). The
    /// caller should retry with callSiteFixups keyed by "FilePath:Line" using one of the named
    /// candidates (or "new"), rather than treating this as an opaque compiler-error failure.
    /// </summary>
    public const string UnresolvedCallSites = "UnresolvedCallSites";

    /// <summary>
    /// The proposed change set was well-formed and matched its target(s), but the write-path
    /// compile gate (ValidationEngine delta-compile) found it would introduce new compiler errors,
    /// so nothing was written. Distinct from <see cref="Exception"/> (an unexpected internal
    /// failure) -> this is an expected, recoverable rejection: fix the listed diagnostics and retry.
    /// </summary>
    public const string ValidationFailed = "ValidationFailed";

    /// <summary>
    /// The target was found and the arguments are well-formed, but the requested change CANNOT be
    /// made to it (e.g. the method is not an extension method, has no body, or has no parameters).
    /// Distinct from <see cref="NotFound"/> (fix the name) and <see cref="InvalidArgument"/> (fix the
    /// argument) -> pick a different target. A target that is already in the requested state is an
    /// idempotent no-op, not this error.
    /// </summary>
    public const string TargetIneligible = "TargetIneligible";

    /// <summary>
    /// The arguments are well-formed and the target (if any) exists, but the operation needs server state that is not
    /// present (for example no solution file path is known for the loaded workspace). Nothing was read or changed.
    /// Distinct from <see cref="NotFound"/> (a named target is missing), <see cref="TargetIneligible"/> (this target
    /// is the wrong kind) and <see cref="SolutionNotLoaded"/> (no workspace at all).
    /// </summary>
    public const string PreconditionNotMet = "PreconditionNotMet";

    /// <summary>
    /// A startup setting (a flag or an environment variable) is invalid, or a flag is unknown, so the server
    /// refuses the call. The typed problem list is in the error's structured detail. Nothing was read or changed.
    /// Maps to the same status as <see cref="PreconditionNotMet"/>.
    /// </summary>
    public const string ConfigurationInvalid = "ConfigurationInvalid";

    /// <summary>
    /// A Roslyn Features provider threw while computing actions or edits. Neither the target nor the caller's input
    /// was at fault, so this is not <see cref="TargetIneligible"/> or <see cref="InvalidArgument"/>. Nothing was written.
    /// Maps to <see cref="ResultStatus.Failed"/>.
    /// </summary>
    public const string ProviderFailed = "ProviderFailed";

    /// <summary>
    /// The write-path guardrail refused a change to an existing C# file because it would alter that
    /// file's line-ending style (CRLF to LF, or a single style to mixed). Nothing was written. This is
    /// the fingerprint of a whole-file re-serialize/normalize rather than a minimal edit; the message
    /// names each file and its before/after style. Distinct from <see cref="ValidationFailed"/>
    /// (compiler errors) and <see cref="Exception"/> (unexpected failure).
    /// </summary>
    public const string EolChangeRefused = "EolChangeRefused";

    /// <summary>
    /// The write-path tripwire refused a change because, for a file whose producing operation declared its text
    /// edits, the text about to be written is not exactly the file's pre-image plus those edits (see
    /// <c>CollateralChangeGuard</c>). Nothing was written. This is the fingerprint of a step that ran after the
    /// edits were built and rewrote more than the operation intended (for example a whole-file reformat); the
    /// message names each file and its first differing line. Distinct from <see cref="EolChangeRefused"/> (only a
    /// line-ending style changed), <see cref="ValidationFailed"/> (compiler errors) and <see cref="Exception"/>.
    /// </summary>
    public const string CollateralChangeRefused = "CollateralChangeRefused";

    /// <summary>
    /// The write-path refused a change because a scoped operation ledger is open (for example after MoveMember left
    /// unresolved call sites) and the target file is not one of the ledger's unresolved files. Nothing was written. The
    /// message carries ready-to-run ExternalFileDrift calls (LedgerList, then LedgerFix or LedgerRelease). Distinct from
    /// <see cref="SessionHalted"/> (the whole session is halted), <see cref="ScopedLedgerOwnedByOtherAgent"/> (the ledger
    /// was opened by a different agent) and <see cref="Exception"/> (unexpected failure).
    /// </summary>
    public const string ScopedLedgerBlocked = "ScopedLedgerBlocked";

    /// <summary>
    /// The write path refused a change because the scoped operation ledger was opened by a different agent. Nothing was
    /// written. The message names the opener. Distinct from <see cref="ScopedLedgerBlocked"/> (this agent's open ledger
    /// does not track the target).
    /// </summary>
    public const string ScopedLedgerOwnedByOtherAgent = "ScopedLedgerOwnedByOtherAgent";

    /// <summary>
    /// The write chokepoint refused a batch because a different agent wrote one of the target files after this call
    /// started (see EditAttributionLedger). Nothing was written. The message names the writer. Distinct from
    /// <see cref="ScopedLedgerBlocked"/> (an open scoped operation ledger) and <see cref="SessionHalted"/> (the whole
    /// session is halted).
    /// </summary>
    public const string ConcurrentEditRefused = "ConcurrentEditRefused";

    /// <summary>
    /// The write chokepoint refused a caller-authored write because the target file changed after this agent last
    /// read it (observed-content ledger). Nothing was written; the session is NOT halted. The message names the
    /// file(s) and says to re-read. Distinct from <see cref="SessionHalted"/> (latch) and
    /// <see cref="ConcurrentEditRefused"/> (another agent wrote during this call).
    /// </summary>
    public const string StaleRead = "StaleRead";

    /// <summary>
    /// The write chokepoint refused a batch because a target file's in-memory document differs from its disk text
    /// (an external change not yet folded in). Nothing was written; the session is NOT halted. Retry in a moment.
    /// Distinct from <see cref="StaleRead"/> (the caller's own observed content is stale).
    /// </summary>
    public const string FoldPending = "FoldPending";

    /// <summary>
    /// Another session holds the cross-process write lock, so the write was not attempted. Nothing was written; the
    /// session is NOT halted. Retry in a moment. Distinct from <see cref="FoldPending"/> (an in-memory fold pending).
    /// </summary>
    public const string WriteLockBusy = "WriteLockBusy";

    /// <summary>
    /// The operating system refused to write or delete a file. Distinct from <see cref="Exception"/> (an unexpected
    /// server fault) and <see cref="ValidationFailed"/> (the compile gate rejected the change).
    /// </summary>
    public const string WriteFailed = "WriteFailed";

    /// <summary>
    /// The write chokepoint refused a batch because one of its write checks itself threw, so the write could not be
    /// verified. Nothing was written; the session is NOT halted. The message names the check and the exception. Distinct
    /// from <see cref="ConcurrentEditRefused"/> and <see cref="ValidationFailed"/> (the check ran and said no),
    /// <see cref="WriteFailed"/> (the operating system refused the write) and <see cref="Exception"/> (no specific code).
    /// </summary>
    public const string WriteGuardFailed = "WriteGuardFailed";

    /// <summary>
    /// The write was refused because the last solution reload failed, so the loaded workspace may be out of sync with
    /// disk. Nothing was written; the session is NOT halted. Fix the cause (for example a broken .csproj or .sln; edits
    /// to .csproj, .sln, .slnx, .props and .targets files stay allowed), then call LoadSolution with forceReload true,
    /// and retry. Distinct from <see cref="FoldPending"/> (an in-memory fold pending, retry in a moment) and
    /// <see cref="StaleRead"/> (the caller's own observed content is stale).
    /// </summary>
    public const string WorkspaceStale = "WorkspaceStale";

    /// <summary>
    /// The operation was cancelled before it finished.
    /// </summary>
    public const string Cancelled = "Cancelled";

    /// <summary>
    /// The operation exceeded its time limit. Distinct from <see cref="SolutionLoadTimeout"/>, which is specific to the solution load.
    /// </summary>
    public const string TimedOut = "TimedOut";

    /// <summary>
    /// The tool was called too many times within the last 60 seconds, which usually means a retry loop. Nothing was
    /// done. Do not repeat the same call: work out what is failing and fix the cause, or use a batch tool for
    /// legitimate high-volume work. Distinct from <see cref="TimedOut"/> and <see cref="WriteLockBusy"/>, which are
    /// transient and safe to retry.
    /// </summary>
    public const string RateLimited = "RateLimited";

    /// <summary>
    /// Browsing calls are required after repeated zero-match text searches.
    /// </summary>
    public const string OrientationRequired = "OrientationRequired";

    /// <summary>A failure that carries no specific code.</summary>
    public const string UnknownError = "UnknownError";

    /// <summary>A sub-agent run did not converge.</summary>
    public const string NotConverged = "NotConverged";

    /// <summary>A batch was refused because the mutation circuit breaker is open.</summary>
    public const string MutationBreakerOpen = "MutationBreakerOpen";

    /// <summary>Every item of a batch failed; nothing succeeded.</summary>
    public const string AllItemsFailed = "AllItemsFailed";

    /// <summary>Toolset control is not available on this server.</summary>
    public const string ToolsetsUnavailable = "ToolsetsUnavailable";
}

// ── ErrorData detail ─────────────────────────────────────────────────────────────

/// <summary>Structured error returned inside <c>SentinelCallToolResult{T}</c>.</summary>
public record ResultError(
    string ErrorCode,
    string Message,
    string? Detail = null,
    IReadOnlyList<object>? StructuredDetail = null
) : IOperationError
{
    /// <summary>The cause category, derived from <see cref="ErrorCode"/>. Not serialized.</summary>
    [JsonIgnore]
    public ResultStatus Category => ResultStatusExtensions.FromErrorCode(ErrorCode);

    private readonly IReadOnlyList<OtherDataItem>? _otherData;

    /// <summary>Non-fatal observations for this error, serialized as <c>errorData.otherData</c>. An empty list is stored as null, so it is omitted.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<OtherDataItem>? OtherData
    {
        get => _otherData;
        init => _otherData = value is { Count: > 0 } ? value : null;
    }

    /// <summary>Typed facts a layer above turns into hints. Not serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];

    /// <summary>How the failed lookup was resolved, for the log. Not serialized.</summary>
    [JsonIgnore]
    public RoslynSentinel.Common.Resolution.ResolutionTrace? Trace { get; init; }
}

