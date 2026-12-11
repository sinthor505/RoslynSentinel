using System.Reflection;
using System.Text.Json.Serialization;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Common;

// ── Server build info ────────────────────────────────────────────────────────

/// <summary>
/// Identifies the running server build. Computed once from the entry assembly and reported by the
/// McpServerStatus tool (not stamped on every response, to save tokens) so a stale-server bug
/// (running binaries older than the latest source) can be checked for on demand.
/// </summary>
public static class ServerBuildInfo
{
    public static readonly string Version;
    public static readonly DateTime BuildTimeUtc;
    /// <summary>
    /// Full path to the running server's entry assembly (.dll) on disk. Lets a caller compare the
    /// binary's actual location against the repo/worktree path it's editing -> resolving both which
    /// server instance it's talking to (multi-instance ambiguity) and whether that instance is even
    /// in the right repo, without a watcher, restart, or new failure mode. Empty when the entry
    /// assembly has no on-disk location (e.g. single-file publish).
    /// </summary>
    /// 
    public static readonly string BinaryPath;
    /// <summary>
    /// Process ID of the running server. Lets a caller that has already compared <see cref="BinaryPath"/>
    /// across multiple running instances (multi-instance ambiguity, see <see cref="BinaryPath"/>'s remarks)
    /// kill the exact stale process by PID, rather than correlating binary path back to a live process by
    /// hand. Read from <see cref="Environment.ProcessId"/> -> a static property, no I/O, cannot fail.
    /// </summary>
    public static readonly int Pid;
    /// <summary>
    /// Git commit the running binary was built from: the hex run after '+' in the entry assembly's
    /// <c>AssemblyInformationalVersion</c> (the SDK appends it when <c>SourceRevisionId</c> is set at build time).
    /// Null for an unstamped build (plain local <c>dotnet build</c>).
    /// </summary>
    public static readonly string? BuildSha;

    static ServerBuildInfo()
    {
        var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        Version = assembly.GetName().Version?.ToString() ?? "Unknown";
        BuildTimeUtc = File.Exists(assembly.Location) ? File.GetLastWriteTimeUtc(assembly.Location) : default;
        BinaryPath = assembly.Location;
        Pid = Environment.ProcessId;
        BuildSha = ParseBuildSha(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
    }

    /// <summary>
    /// Extracts the commit sha from an informational version such as <c>1.0.0+abc1234</c> or
    /// <c>1.0.0+&lt;40 hex&gt;.dirty</c>: the leading run of hex digits after the first '+', accepted only when it is
    /// 7 to 40 characters long. Null when there is no '+' suffix or no such run.
    /// </summary>
    public static string? ParseBuildSha(string? informationalVersion)
    {
        var plus = informationalVersion?.IndexOf('+') ?? -1;
        if (plus < 0)
        {
            return null;
        }

        var metadata = informationalVersion!.AsSpan(plus + 1);
        var length = 0;
        while (length < metadata.Length && char.IsAsciiHexDigit(metadata[length]))
        {
            length++;
        }

        return length is >= 7 and <= 40 ? metadata[..length].ToString() : null;
    }
}

// ── ErrorData codes ───────────────────────────────────────────────────────────────
public static class ToolErrorCode
{
    public const string SolutionNotLoaded = "SolutionNotLoaded";
    public const string SolutionLoadTimeout = "SolutionLoadTimeout";
    public const string InvalidArgument = "InvalidArgument";
    /// <summary>The build did not start; <see cref="BuildFailed"/> means the build ran and failed.</summary>
    public const string BuildNotRun = "BuildNotRun";
    public const string BuildFailed = "BuildFailed";
    /// <summary>The test run did not start; <see cref="TestRunFailed"/> means the run completed with failures (engine-level view).</summary>
    public const string TestRunNotRun = "TestRunNotRun";
    public const string TestRunFailed = "TestRunFailed";
    /// <summary>The test run started but at least one project did not complete (timeout, hang or no TRX); the response keeps the partial results.</summary>
    public const string TestRunIncomplete = "TestRunIncomplete";
    /// <summary>The scope holds no project to build, or no test project to run.</summary>
    public const string NoProjects = "NoProjects";
    public const string NotFound = "NotFound";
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
    /// <see cref="SessionHalted"/> (the whole session is halted) and <see cref="Exception"/> (unexpected failure).
    /// </summary>
    public const string ScopedLedgerBlocked = "ScopedLedgerBlocked";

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

    /// <summary>The named method was not found.</summary>
    public const string MethodNotFound = "MethodNotFound";

    /// <summary>The named file was not found.</summary>
    public const string FileNotFound = "FileNotFound";

    /// <summary>No stored operation record exists to undo.</summary>
    public const string NoOperationBlobFound = "NoOperationBlobFound";

    /// <summary>The operation record has nothing reversible.</summary>
    public const string NoReversibleItems = "NoReversibleItems";

    /// <summary>The named syntax root was not found.</summary>
    public const string SyntaxRootNotFound = "SyntaxRootNotFound";

    /// <summary>Toolset control is not available on this server.</summary>
    public const string ToolsetsUnavailable = "ToolsetsUnavailable";
}

// ── Envelope ──────────────────────────────────────────────────────────────────

/// <summary>Non-generic view of a <see cref="SentinelCallToolResult{TSuccess, TError}"/>, so a caller holding the result as an object can add items to an error without reflection.</summary>
public interface IErrorItemsEnvelope
{
    /// <summary>True when the operation did not succeed.</summary>
    bool IsError { get; }

    /// <summary>The error code of a failure, or null on success.</summary>
    string? Code { get; }

    /// <summary>True when error data is present (a failure reported by the payload alone has none).</summary>
    bool HasErrorData { get; }

    /// <summary>True when success data is present (a failure may still carry it, e.g. Build).</summary>
    bool HasSuccessData { get; }

    /// <summary>
    /// A copy of this result, of the same runtime type, with <paramref name="items"/> appended to <c>errorData.otherData</c>.
    /// With no error data they go on a success payload that is an <see cref="IOtherDataResult"/>; otherwise they are dropped,
    /// with a warning on <paramref name="logger"/> when one is given.
    /// </summary>
    object WithAddedErrorItems(IReadOnlyList<OtherDataItem> items, Microsoft.Extensions.Logging.ILogger? logger = null);

    /// <summary>The success payload as an object, or null when there is none.</summary>
    object? UntypedSuccessData { get; }

    /// <summary>The resolution trace of a <see cref="ResultError"/>, or null.</summary>
    RoslynSentinel.Common.Resolution.ResolutionTrace? ErrorTrace { get; }

    /// <summary>A copy of this result, of the same runtime type, with <paramref name="extra"/> appended to its hints.</summary>
    object WithAddedHints(IReadOnlyList<ResponseHint> extra);

    /// <summary>A copy of this result whose error message is <paramref name="rewrite"/> applied to the current message.</summary>
    object WithErrorMessageRewritten(Func<string, string> rewrite);
}

/// <summary>
/// Typed envelope returned by Tool scan tools.
/// <see cref="SuccessData"/>, <see cref="ErrorData"/> or both are populated: a failure may carry its payload beside
/// the error, or report itself through the payload alone (then <see cref="ErrorCode"/> names the cause). A result with
/// neither is an error. A <c>largeResult</c> pointer is written onto the wire envelope by the result marshaller,
/// never carried on this type.
/// </summary>
/// <remarks>
/// Two generic parameters: <typeparamref name="TSuccess"/> for <see cref="SuccessData"/>,
/// <typeparamref name="TError"/> for <see cref="ErrorData"/> - most tools only need to vary the
/// success shape, so <see cref="SentinelCallToolResult{T}"/> (below) fixes TError to the shared
/// <see cref="ResultError"/> and is what nearly every tool method actually returns. A tool opts into
/// a structured, non-ResultError error shape by returning this base type directly instead.
/// </remarks>
public record SentinelCallToolResult<TSuccess, TError> : IOperationResult, IErrorItemsEnvelope, IDetachedPayloadSource
{
    // Fails closed: an envelope nobody marked successful is an error, so a construction site that forgets to
    // set a flag reports failure rather than success.
    private bool _isError = true;

    /// <summary>
    /// <see cref="IOperationResult.IsError"/>: true when the operation did not succeed. The one canonical success flag on
    /// the wire, same polarity and name as the MCP <c>CallToolResult.isError</c> the server sets from it.
    /// </summary>
    public bool IsError
    {
        // The payload outranks the flag: an IOperationResult payload knows its own outcome, so the flag only decides
        // for a plain payload. ErrorData outranks both, and a result with neither payload nor error is an error.
        get => ErrorData is not null || SuccessData switch
        {
            null => true,
            IOperationResult payload => payload.IsError,
            _ => _isError,
        };
        init => _isError = value;
    }

    /// <summary>
    /// <see cref="IOperationResult.Status"/>: <see cref="ResultStatus.Success"/> on success, otherwise the status for
    /// <see cref="Code"/> (<see cref="ResultStatus.Failed"/> when there is no code or it is unrecognized). Not serialized.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status
    {
        get
        {
            if (!IsError)
            {
                return ResultStatus.Success;
            }

            var status = ResultStatusExtensions.FromErrorCode(Code);
            return status == ResultStatus.Success ? ResultStatus.Failed : status;
        }
    }

    /// <summary>
    /// <see cref="IOperationResult.Code"/>: the <see cref="ResultError.ErrorCode"/> when <see cref="ErrorData"/> is a
    /// <see cref="ResultError"/>; for any other failure the payload's code, else <see cref="ToolErrorCode.UnknownError"/>;
    /// null on success. Not serialized (see <see cref="ErrorCode"/>).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => (ErrorData as ResultError)?.ErrorCode
        ?? (IsError ? (SuccessData as IOperationResult)?.Code ?? ToolErrorCode.UnknownError : null);

    /// <summary><see cref="Message"/>: the <see cref="ResultError.Message"/> when <see cref="ErrorData"/> is a <see cref="ResultError"/>, else null. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => (ErrorData as ResultError)?.Message;

    /// <summary>
    /// Inline payload. A plain passthrough - this record does not decide on its own whether a
    /// value is "too large," since doing that here would need an async disk write inside a
    /// property accessor, which isn't possible. Callers that might produce an oversized payload
    /// the result marshaller offloads oversized results centrally, so callers set this directly.
    /// </summary>
    public TSuccess? SuccessData
    {
        get; init;
    }

    /// <summary><see cref="IErrorItemsEnvelope.HasSuccessData"/>: true when <see cref="SuccessData"/> is present. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasSuccessData => SuccessData is not null;

    /// <summary>
    /// Server-side mark on a page the tool already cut to the inline budget, so the marshaller leaves it unchanged
    /// (see <see cref="PagingHints"/>, proposal_sequence_pager.md). Not serialized, like <see cref="Status"/>,
    /// <see cref="Code"/> and <see cref="Message"/>. Null on every other result.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public PagingHints? Paging { get; init; }

    private List<(string Name, object Payload)>? _detached;

    /// <summary>
    /// Payloads that belong in the result store, not in the wire text (proposal_side_stores_never_inline.md, slice 2), added by
    /// <see cref="Detach"/>. Not serialized, like <see cref="Paging"/>. In mode <c>on</c> the marshaller grafts each one into the tree
    /// at <c>successData.&lt;name&gt;</c>, stores the full tree as one Envelope and returns the text with that path moved out; in
    /// <c>off</c> and <c>passthrough</c> they are dropped. A <c>with</c> copy shares this list with the original.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<(string Name, object Payload)> Detached => _detached ?? [];

    /// <summary>
    /// Declares <paramref name="payload"/> (a list or a string) as stored, not inline, under <c>successData.&lt;name&gt;</c>.
    /// Throws <see cref="ArgumentException"/> for a bad name, a null payload, a dictionary or any other non-list, non-string value,
    /// or a name already detached on this result.
    /// </summary>
    public void Detach(string name, object payload)
    {
        DetachedPayloads.Validate(name, payload);
        if (_detached is not null && _detached.Exists(d => d.Name == name))
        {
            throw new ArgumentException($"A payload named '{name}' is already detached on this result.", nameof(name));
        }

        (_detached ??= []).Add((name, payload));
    }

    /// <summary>Error details. Null on success, and on a failure that only the payload reports.</summary>
    public TError? ErrorData
    {
        get; init;
    }

    /// <summary><see cref="IErrorItemsEnvelope.HasErrorData"/>: true when <see cref="ErrorData"/> is present. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasErrorData => ErrorData is not null;

    /// <summary>
    /// <see cref="Code"/> on the wire, only for a failure with no <see cref="ErrorData"/>, so the code is never sent
    /// twice. Omitted from JSON when null.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorCode => ErrorData is null ? Code : null;

    /// <summary>
    /// Typed advice for the caller, kept apart from SuccessData; null when none; serialized inline, never paged or stored;
    /// text must not embed absolute paths (WirePathRewriter leaves the <c>text</c> key verbatim).
    /// </summary>
    public IReadOnlyList<ResponseHint>? Hints { get; init; }

    /// <inheritdoc />
    public object WithAddedErrorItems(IReadOnlyList<OtherDataItem> items, Microsoft.Extensions.Logging.ILogger? logger = null)
    {
        // TODO: a caller that passes no logger (WorkspaceReadNavigationTools.DispatchSearch) still drops items silently.
        if (items.Count == 0)
        {
            return this;
        }

        if (ErrorData is ResultError error)
        {
            return this with { ErrorData = (TError)(object)(error with { OtherData = OtherDataItem.Merge(error.OtherData?.ToList(), items) }) };
        }

        if (ErrorData is null && SuccessData is IOtherDataResult payload)
        {
            return this with { SuccessData = (TSuccess)payload.WithOtherData(items) };
        }

        if (logger is not null)
        {
            Microsoft.Extensions.Logging.LoggerExtensions.LogWarning(
                logger,
                "Dropped {Count} otherData item(s) from {Sources}: the result payload {PayloadType} cannot carry them.",
                items.Count,
                string.Join(", ", items.Select(i => i.Source).Distinct()),
                ((object?)ErrorData ?? SuccessData)?.GetType().Name ?? "(none)");
        }

        return this;
    }

    /// <summary><see cref="IErrorItemsEnvelope.UntypedSuccessData"/>. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public object? UntypedSuccessData => SuccessData;

    /// <summary><see cref="IErrorItemsEnvelope.ErrorTrace"/>. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public RoslynSentinel.Common.Resolution.ResolutionTrace? ErrorTrace => (ErrorData as ResultError)?.Trace;

    /// <inheritdoc />
    public object WithAddedHints(IReadOnlyList<ResponseHint> extra) => this with { Hints = [.. Hints ?? [], .. extra] };

    /// <inheritdoc />
    public object WithErrorMessageRewritten(Func<string, string> rewrite) =>
        ErrorData is ResultError re ? this with { ErrorData = (TError)(object)(re with { Message = rewrite(re.Message) }) } : this;

    /// <summary>The facts of <see cref="SuccessData"/> when it has any, else the facts of <see cref="ErrorData"/>. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts =>
        (SuccessData as IHasFacts)?.Facts is { Count: > 0 } successFacts ? successFacts : (ErrorData as IHasFacts)?.Facts ?? [];

    /// <summary>True when there are additional pages beyond the current offset+limit window. Omitted from JSON when false.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasMoreData
    {
        get; init;
    }

    /// <summary>
    /// Offset to pass as <c>offset</c> on the next call to continue past this page. Null when no
    /// further rows remain or the tool does not page. Omitted from JSON when null.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? NextOffset
    {
        get; init;
    }
}

/// <summary>
/// The envelope shape nearly every tool method returns: <see cref="SentinelCallToolResult{TSuccess, TError}.ErrorData"/>
/// fixed to the shared <see cref="ResultError"/> shape, only the success payload varies by <typeparamref name="T"/>.
/// See <see cref="SentinelCallToolResult{TSuccess, TError}"/> for the two-parameter base a tool can
/// return directly instead, when its error shape needs to be more than a flat code/message/detail.
/// </summary>
public record SentinelCallToolResult<T> : SentinelCallToolResult<T, ResultError>
{
    /// <summary>Builds a successful result carrying <paramref name="data"/>.</summary>
    public static SentinelCallToolResult<T> Ok(T data) => new() { IsError = false, SuccessData = data };

    /// <summary>Builds a failed result carrying <paramref name="error"/>.</summary>
    public static SentinelCallToolResult<T> Fail(ResultError error) => new() { IsError = true, ErrorData = error };
}

// ── ErrorData detail ─────────────────────────────────────────────────────────────

/// <summary>Structured error returned inside <see cref="SentinelCallToolResult{T}"/>.</summary>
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

// ── Large-result descriptor ───────────────────────────────────────────────────

/// <summary>
/// Metadata for a large result written to <c>.roslynsentinel/largeresults/largeresult_*.json</c>.
/// </summary>
public record LargeResultInfo
{
    public string ResultType
    {
        get; init;
    }
    public bool WrittenToFile
    {
        get; init;
    }
    public string ResultId
    {
        get; init;
    }
    public long SizeBytes
    {
        get; init;
    }
    public int TotalRecords
    {
        get; init;
    }
    public string? Message
    {
        get; init;
    }

    /// <summary>
    /// The cuts <see cref="ResultPager"/> made to fit this result inline, one per node (path, returned, total, unit,
    /// inferred). Authoritative for what was omitted; <see cref="TotalRecords"/> stays only for older readers. Null - and so
    /// omitted from the JSON - for every result type that is not an <c>Envelope</c>.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<OmittedPart>? Omitted
    {
        get; init;
    }

    /// <summary>
    /// Sequence-paged results (proposal_sequence_pager.md): the number of units of the sequence on this response's page
    /// (records, or lines for a text sequence); <see cref="TotalRecords"/> is then the sequence total. Null - and so
    /// omitted from the JSON - for every other result.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? Returned
    {
        get; init;
    }

    /// <summary>
    /// Sequence-paged results: the <c>offset</c> to pass to <c>GetLargeResult</c> for the next page. Null - and so omitted
    /// from the JSON - when there is no next page or the result is not sequence-paged.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? NextOffset
    {
        get; init;
    }

    /// <summary>
    /// Length of the full result's wire text in characters, the unit the inline budget is measured in (<see cref="SizeBytes"/>
    /// is the UTF-8 byte count of the same text). Null, so omitted, when the writer did not measure chars.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? SizeChars
    {
        get; init;
    }

    public LargeResultInfo(
    string resultType,
    bool writtenToFile,
    string resultId,
    long sizeBytes,
    int totalRecords,
    string? message = null
)
    {
        this.ResultType = resultType ?? throw new ArgumentNullException(nameof(resultType));
        this.WrittenToFile = writtenToFile;
        this.ResultId = resultId ?? throw new ArgumentNullException(nameof(resultId));
        this.SizeBytes = sizeBytes == 0 ? throw new ArgumentOutOfRangeException(nameof(sizeBytes)) : sizeBytes;
        this.TotalRecords = totalRecords < 0 ? throw new ArgumentOutOfRangeException(nameof(totalRecords)) : totalRecords;
        this.Message = message;
    }
}

// ── Tool options (describe_advanced_tool_options return type) ─────────────────────────

/// <summary>
/// Return type for <c>describe_advanced_tool_options</c>. Contains the reference enumeration
/// (valid values, field tables, transform catalogues) that was removed from tool
/// descriptions to reduce per-session schema token cost.
/// </summary>
public sealed class ToolOptionsResult
{
    /// <summary>Human-readable reference table (operation×field lists, transform names, etc.).</summary>
    public string? Description
    {
        get; set;
    }

    /// <summary>Machine-readable map of option key -> field-list or value list.</summary>
    public Dictionary<string, object>? StructuredOptions
    {
        get; set;
    }

    /// <summary>True when the requested tool has an options table; false when the tool name is not in the covered set.</summary>
    public bool HasOptionsTable
    {
        get; set;
    }

    /// <summary>The tool names that have an options table. Set only when <see cref="HasOptionsTable"/> is false.</summary>
    public IReadOnlyList<string>? CoveredTools
    {
        get; set;
    }
}

