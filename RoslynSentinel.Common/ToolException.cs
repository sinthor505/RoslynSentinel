using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorPolicy;
using RoslynSentinel.Common.Snippets;

namespace RoslynSentinel.Common;

/// <summary>
/// Base for exceptions that name their own <see cref="ToolErrorCode"/> at the throw site, where
/// the real cause is already known, instead of leaving the tool-layer catch block to guess it
/// from the exception's runtime type or message text. Stock BCL exception types (the previous
/// approach) don't work for this: many unrelated failures throw the same
/// <see cref="InvalidOperationException"/>, so a catch block matching on type alone can't tell
/// "solution not loaded" apart from "hunk anchor not found" apart from "member name ambiguous."
/// Each subclass below corresponds to a category actually observed across the engine layer (see
/// docs/TODO.md's error-wrapper entries) -> this is not a speculative taxonomy.
/// </summary>
public abstract class ToolException : Exception, IOperationError
{
    public abstract string ErrorCode
    {
        get;
    }

    protected ToolException(string message) : base(message)
    {
    }

    /// <summary>The cause category for this failure; subtypes may override. Defaults to the category implied by <see cref="ErrorCode"/>.</summary>
    public virtual ResultStatus Category => ResultStatusExtensions.FromErrorCode(ErrorCode);

    /// <summary>Wire-safe payload objects for the tool layer; null when there is none. Subtypes override.</summary>
    public virtual IReadOnlyList<object>? StructuredDetail => null;

    /// <summary>Facts the Services layer renders into sentences; a re-throw copies it when its area converts. Empty when the throw site reports none.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}

/// <summary>
/// No solution is loaded (<see cref="ISolutionProvider.CurrentSolution"/> is null) where
/// an operation requires one. Maps to <see cref="ToolErrorCode.SolutionNotLoaded"/>.
/// </summary>
public sealed class SolutionNotLoadedException : ToolException
{
    public override string ErrorCode => ToolErrorCode.SolutionNotLoaded;

    public SolutionNotLoadedException(string? message = null)
        : base(message ?? SolutionNotLoadedMessage.Plain)
    {
    }
}

/// <summary>
/// A call to <see cref="ISolutionProvider.WaitForLoadAsync"/> or
/// <see cref="GetCurrentSolutionAsync"/> waited for the solution to load but exceeded the
/// timeout limit before it completed. The load is still running on the server and may succeed;
/// the caller should retry after a delay. Maps to <see cref="ToolErrorCode.SolutionLoadTimeout"/>.
/// </summary>
public sealed class SolutionLoadTimeoutException : ToolException
{
    public override string ErrorCode => ToolErrorCode.SolutionLoadTimeout;

    public SolutionLoadTimeoutException(string message) : base(message)
    {
    }
}

/// <summary>
/// A named file, symbol, type, member, project, or context snippet does not exist where the
/// caller said it would. Distinct from a confirmed "zero results" answer -> the lookup never ran
/// because its input didn't resolve. Maps to <see cref="ToolErrorCode.NotFound"/>.
/// </summary>
public sealed class ToolNotFoundException : ToolException
{
    public override string ErrorCode => ToolErrorCode.NotFound;

    /// <summary>How the lookup ended up here, for the log; null when the throw site did not record it.</summary>
    public RoslynSentinel.Common.Resolution.ResolutionTrace? Trace { get; init; }

    /// <summary>Builds a not-found error; <paramref name="candidates"/> carries same-named candidates for structured retry hints when the throw site has them.</summary>
    /// <param name="candidates">Candidates that made the lookup fail to pick one (for example same-named declarations); null when the throw site did not supply them.</param>
    public ToolNotFoundException(string message, string? missingTargetKind = null, string? missingTargetName = null, RoslynSentinel.Common.Snippets.SnippetFailureDetail? snippet = null, IReadOnlyList<AmbiguousCandidate>? candidates = null) : base(message)
    {
        MissingTargetKind = missingTargetKind;
        MissingTargetName = missingTargetName;
        Snippet = snippet;
        Candidates = candidates;
    }

    /// <summary>What kind of target was not found ("document", "class", "interface", "member", ...); null when the throw site did not say.</summary>
    public string? MissingTargetKind
    {
        get;
    }

    /// <summary>The name the caller supplied that did not resolve; null when the throw site did not supply it.</summary>
    public string? MissingTargetName
    {
        get;
    }

    /// <summary>Candidates that made the lookup fail to pick one, for structured retry hints; null when the throw site did not supply them.</summary>
    public IReadOnlyList<AmbiguousCandidate>? Candidates
    {
        get;
    }

    /// <summary>Set when the not-found cause is a snippet that did not match; null otherwise.</summary>
    public RoslynSentinel.Common.Snippets.SnippetFailureDetail? Snippet
    {
        get;
    }

    /// <summary>Candidates (when set) followed by snippet detail (when set) as structured-detail objects; null when neither is set.</summary>
    public override IReadOnlyList<object>? StructuredDetail
    {
        get
        {
            var detail = ToolErrorDetail.ToStructuredDetail(Candidates)?.ToList() ?? new List<object>();
            if (Snippet is not null)
                detail.Add(Snippet);
            return detail.Count == 0 ? null : detail;
        }
    }
}

/// <summary>
/// A caller-supplied argument is well-formed at the schema level but cannot be honored given the
/// actual code it targets (e.g. a MoveMember callSiteFixups value of "new" against a type with no
/// zero-argument constructor). Thrown from the engine layer, where the semantic facts are known,
/// BEFORE any change set is built - so the refusal names the real cause instead of deferring it to
/// a less specific compile-gate rejection. Maps to <see cref="ToolErrorCode.InvalidArgument"/>.
/// </summary>
public sealed class ToolInvalidArgumentException : ToolException
{
    public override string ErrorCode => ToolErrorCode.InvalidArgument;

    public ToolInvalidArgumentException(string message) : base(message)
    {
    }
}

/// <summary>
/// The build did not run: no projects in the solution, worktree mapping failed, build gate busy, or a competing
/// build. A build that ran and failed is a BuildResult with BuildOutcome.Failed, not this exception.
/// Maps to <see cref="ToolErrorCode.BuildNotRun"/>.
/// </summary>
public sealed class BuildNotRunException : ToolException
{
    public override string ErrorCode => ToolErrorCode.BuildNotRun;

    private readonly IReadOnlyList<object>? _structuredDetail;

    public BuildNotRunException(string message, IReadOnlyList<object>? structuredDetail = null) : base(message)
    {
        _structuredDetail = structuredDetail;
    }

    public override IReadOnlyList<object>? StructuredDetail => _structuredDetail;
}

/// <summary>
/// The test run did not start: gate busy or worktree mapping failed. A run that ran and had failing tests is a
/// TestRunResult, not this exception. Maps to <see cref="ToolErrorCode.TestRunNotRun"/>.
/// </summary>
public sealed class TestRunNotRunException : ToolException
{
    public override string ErrorCode => ToolErrorCode.TestRunNotRun;

    private readonly IReadOnlyList<object>? _structuredDetail;

    public TestRunNotRunException(string message, IReadOnlyList<object>? structuredDetail = null) : base(message)
    {
        _structuredDetail = structuredDetail;
    }

    public override IReadOnlyList<object>? StructuredDetail => _structuredDetail;
}

/// <summary>
/// An operation exceeded its time limit and was stopped. Distinct from <see cref="SolutionLoadTimeoutException"/>,
/// where the load keeps running. Maps to <see cref="ToolErrorCode.TimedOut"/>.
/// </summary>
public sealed class ToolTimedOutException : ToolException
{
    public override string ErrorCode => ToolErrorCode.TimedOut;

    public ToolTimedOutException(string message) : base(message)
    {
    }
}

/// <summary>
/// The scope holds no project to build or no test project to run. A named project or file that resolves to
/// nothing is <see cref="ToolNotFoundException"/>. Maps to <see cref="ToolErrorCode.NoProjects"/>.
/// </summary>
public sealed class NoProjectsException : ToolException
{
    public override string ErrorCode => ToolErrorCode.NoProjects;

    public NoProjectsException(string message) : base(message)
    {
    }
}

/// <summary>
/// A caller-supplied name or snippet matches more than one candidate and needs a disambiguating
/// argument (contextSnippet, lineBefore/lineAfter, containingType, etc.) -> distinct from
/// <see cref="ToolNotFoundException"/> because the content DOES exist, just not uniquely. Maps to
/// <see cref="ToolErrorCode.Ambiguous"/>.
/// </summary>
public sealed class ToolAmbiguousMatchException : ToolException
{
    public override string ErrorCode => ToolErrorCode.Ambiguous;

    /// <summary>How the lookup ended up here, for the log; null when the throw site did not record it.</summary>
    public RoslynSentinel.Common.Resolution.ResolutionTrace? Trace { get; init; }

    public ToolAmbiguousMatchException(string message, IReadOnlyList<AmbiguousCandidate>? candidates = null, RoslynSentinel.Common.Snippets.SnippetFailureDetail? snippet = null) : base(message)
    {
        Candidates = candidates;
        Snippet = snippet;
    }

    /// <summary>Candidates that made the lookup ambiguous, for structured retry hints; null when the throw site did not supply them.</summary>
    public IReadOnlyList<AmbiguousCandidate>? Candidates
    {
        get;
    }

    /// <summary>Set when the ambiguity came from a snippet match; null otherwise.</summary>
    public RoslynSentinel.Common.Snippets.SnippetFailureDetail? Snippet
    {
        get;
    }

    /// <summary>Candidates as objects with the snippet detail appended when set; null when there is neither.</summary>
    public override IReadOnlyList<object>? StructuredDetail
    {
        get
        {
            var detail = ToolErrorDetail.ToStructuredDetail(Candidates)?.ToList() ?? new List<object>();
            if (Snippet is not null)
                detail.Add(Snippet);
            return detail.Count == 0 ? null : detail;
        }
    }
}

/// <summary>
/// The target was found and the arguments are well-formed, but the requested change or query
/// CANNOT apply to it (e.g. asking a concrete, non-virtual method for its implementations). Distinct
/// from <see cref="ToolNotFoundException"/> (fix the name) -> pick a different target. Maps to
/// <see cref="ToolErrorCode.TargetIneligible"/>.
/// </summary>
public sealed class ToolTargetIneligibleException : ToolException
{
    public override string ErrorCode => ToolErrorCode.TargetIneligible;

    public ToolTargetIneligibleException(string message) : base(message)
    {
    }
}

/// <summary>
/// The arguments are well-formed and any named target exists, but the operation needs server state that is not
/// present (for example no solution file path is known for the loaded workspace) -> nothing was read or changed.
/// Distinct from <see cref="ToolNotFoundException"/> (a named target is missing) and
/// <see cref="ToolTargetIneligibleException"/> (this target is the wrong kind). Carries no missing-target kind, so
/// <see cref="ErrorPolicyClassifier.MapKind"/> returns null for it. Maps to <see cref="ToolErrorCode.PreconditionNotMet"/>.
/// </summary>
public sealed class ToolPreconditionException : ToolException
{
    public override string ErrorCode => ToolErrorCode.PreconditionNotMet;

    public ToolPreconditionException(string message) : base(message)
    {
    }
}

/// <summary>
/// A unified diff's hunk could not be applied -> its declared position and content didn't match
/// the file even after <see cref="DiffEngine"/>'s re-anchoring search. The remediation (regenerate
/// the diff against current content) is specific enough to warrant its own code rather than
/// folding into <see cref="ToolErrorCode.NotFound"/>. Maps to <see cref="ToolErrorCode.DiffApplyFailed"/>.
/// </summary>
public sealed class DiffApplyException : ToolException
{
    public override string ErrorCode => ToolErrorCode.DiffApplyFailed;

    public DiffApplyException(string message, IReadOnlyList<DiffHunkFailure>? failedHunks = null) : base(message)
    {
        FailedHunks = failedHunks;
    }

    /// <summary>Hunks that could not be applied, for structured retry hints; null when the throw site did not supply them.</summary>
    public IReadOnlyList<DiffHunkFailure>? FailedHunks
    {
        get;
    }

    /// <summary>Failed hunks as objects; null when there are none.</summary>
    public override IReadOnlyList<object>? StructuredDetail => FailedHunks is { Count: > 0 } hunks ? hunks.Cast<object>().ToList() : null;
}

/// <summary>
/// The requested operation has no real implementation behind it -> the engine method is a
/// deliberate stub (e.g. always returns an empty change set) rather than something that ran and
/// found nothing. Distinct from <see cref="ToolNotFoundException"/>: the caller's names may be
/// perfectly valid, but the tool cannot act on them at all yet. Maps to
/// <see cref="ToolErrorCode.NotImplemented"/>.
/// </summary>
public sealed class ToolNotImplementedException : ToolException
{
    public override string ErrorCode => ToolErrorCode.NotImplemented;

    public ToolNotImplementedException(string message) : base(message)
    {
    }
}

/// <summary>
/// The session is halted. Only the unrecoverable breaker (see <see cref="IUnrecoverableBreaker"/>) trips this,
/// and it has no reset. External file drift no longer halts the session: per-file StaleRead and FoldPending
/// protection replaced that latch, and the drift-latch path in PersistentWorkspaceManager is dead (see the TODO there).
/// Maps to <see cref="ToolErrorCode.SessionHalted"/>.
/// </summary>
public sealed class SessionHaltedException : ToolException
{
    public override string ErrorCode => ToolErrorCode.SessionHalted;

    public SessionHaltedException(string message) : base(message)
    {
    }
}

/// <summary>
/// A <c>fileGlob</c> argument used a construct <c>GlobToRegex</c> doesn't support, or used a
/// supported construct with malformed syntax (e.g. an unterminated <c>{</c> or <c>[</c>). Distinct
/// from a search that matches nothing (which is a successful, empty result): the glob itself is rejected
/// before it's ever matched against any file, rather than silently compiling to a pattern that matches nothing. Maps to
/// <see cref="ToolErrorCode.InvalidArgument"/>.
/// </summary>
public sealed class GlobSyntaxException : ToolException
{
    public override string ErrorCode => ToolErrorCode.InvalidArgument;

    public GlobSyntaxException(string message) : base(message)
    {
    }
}

/// <summary>
/// A batch tool was refused at its start because the mutation breaker is open; the message is the breaker's directive.
/// Maps to <see cref="ToolErrorCode.MutationBreakerOpen"/>.
/// </summary>
public sealed class MutationBreakerOpenException : ToolException
{
    public override string ErrorCode => ToolErrorCode.MutationBreakerOpen;

    public MutationBreakerOpenException(string message) : base(message)
    {
    }
}

// TODO: area exceptions (BatchEditFailure, DiffApplyException, ToolBatchEditException) take their area namespaces in their area plans (D-Q3)
/// <summary>One edit of a batch that failed (rejected batch) or had no effect (reported on a successful batch): its position in the batch, the target it named, and the failure.</summary>
public sealed record BatchEditFailure(int Index, string Target, string ErrorCode, string Message);

/// <summary>
/// A batch of edits was rejected because one or more of its edits failed. Carries each failed edit in
/// <see cref="Failures"/>. Maps to the shared failure code when every failed edit has the same one, otherwise
/// <see cref="ToolErrorCode.InvalidArgument"/>.
/// </summary>
public sealed class ToolBatchEditException : ToolException
{
    public override string ErrorCode
        => Failures.Count > 0 && Failures.Select(f => f.ErrorCode).Distinct().Count() == 1
            ? Failures[0].ErrorCode
            : ToolErrorCode.InvalidArgument;

    public ToolBatchEditException(string message, IReadOnlyList<BatchEditFailure> failures) : base(message)
    {
        Failures = failures;
    }

    /// <summary>The failed edits, in batch order.</summary>
    public IReadOnlyList<BatchEditFailure> Failures
    {
        get;
    }

    /// <summary>The failed edits as objects; null when there are none.</summary>
    public override IReadOnlyList<object>? StructuredDetail => Failures.Count == 0 ? null : Failures.Cast<object>().ToList();
}
