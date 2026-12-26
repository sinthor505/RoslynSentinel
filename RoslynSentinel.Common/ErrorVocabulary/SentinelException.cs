using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorPolicy;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Common.ErrorVocabulary;

/// <summary>
/// Base for exceptions that name their own <see cref="FailureCode"/> at the throw site, where
/// the real cause is already known, instead of leaving the tool-layer catch block to guess it
/// from the exception's runtime type or message text. Stock BCL exception types (the previous
/// approach) don't work for this: many unrelated failures throw the same
/// <see cref="InvalidOperationException"/>, so a catch block matching on type alone can't tell
/// "solution not loaded" apart from "hunk anchor not found" apart from "member name ambiguous."
/// Each subclass below corresponds to a category actually observed across the engine layer (see
/// docs/TODO.md's error-wrapper entries) -> this is not a speculative taxonomy.
/// </summary>
public abstract class SentinelException : Exception, IOperationError
{
    public abstract string ErrorCode
    {
        get;
    }

    protected SentinelException(string message) : base(message)
    {
    }

    protected SentinelException(string message, Exception? innerException) : base(message, innerException)
    {
    }

    /// <summary>The cause category for this failure; subtypes may override. Defaults to the category implied by <see cref="ErrorCode"/>.</summary>
    public virtual ResultStatus Category => ResultStatusExtensions.FromErrorCode(ErrorCode);

    /// <summary>Caller-facing text for <c>errorData.detail</c>; null when there is none. Subtypes override.</summary>
    public virtual string? ErrorDataDetail => null;

    /// <summary>Wire-safe payload objects for the tool layer; null when there is none. Subtypes override.</summary>
    public virtual IReadOnlyList<object>? StructuredDetail
    {
        get; init;
    }

    private List<object>? _attachedDetail;

    /// <summary>
    /// Typed rows a layer that knows more attaches to the same exception without translating it; rendered after the exception's own
    /// <see cref="StructuredDetail"/> by <see cref="ToolErrorDetail.ToResultError"/>. Empty when nothing was attached.
    /// </summary>
    public IReadOnlyList<object> AttachedDetail => _attachedDetail ?? (IReadOnlyList<object>)Array.Empty<object>();

    /// <summary>Adds one row to <see cref="AttachedDetail"/>; the caller rethrows the same exception.</summary>
    public void AttachDetail(object item) => (_attachedDetail ??= new List<object>()).Add(item);

    /// <summary>The typed result of an operation that ran and failed, so no row or count is lost; null when there is none.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public virtual IHasFacts? CarriedResult => null;

    /// <summary>Facts the Services layer renders into sentences; a re-throw copies it when its area converts. Empty when the throw site reports none.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}

/// <summary>
/// No solution is loaded (<see cref="ISolutionProvider.LoadState"/> says whether one ever was) where
/// an operation requires one. Maps to <see cref="FailureCode.SolutionNotLoaded"/>.
/// </summary>
public sealed class SolutionNotLoadedException : PreconditionNotMetException
{
    public override string ErrorCode => FailureCode.SolutionNotLoaded;

    /// <summary>Carries the load hint by default; a throw site that knows more replaces <see cref="SentinelException.Facts"/>.</summary>
    public SolutionNotLoadedException(string? message = null)
        : base(message ?? SolutionNotLoadedMessage.Plain)
    {
        Facts = [new SolutionNotLoadedHint(SolutionNotLoadedHintKey.NotLoaded)];
    }
}

/// <summary>
/// A call to <see cref="ISolutionProvider.WaitForLoadAsync"/> or
/// <see cref="GetCurrentSolutionAsync"/> waited for the solution to load but exceeded the
/// timeout limit before it completed. The load is still running on the server and may succeed;
/// the caller should retry after a delay. Maps to <see cref="FailureCode.SolutionLoadTimeout"/>.
/// </summary>
public sealed class SolutionLoadTimeoutException : TimedOutException
{
    public override string ErrorCode => FailureCode.SolutionLoadTimeout;

    public SolutionLoadTimeoutException(string message) : base(message)
    {
    }
}

/// <summary>
/// A named file, symbol, type, member, project, or context snippet does not exist where the
/// caller said it would. Distinct from a confirmed "zero results" answer -> the lookup never ran
/// because its input didn't resolve. Maps to <see cref="FailureCode.NotFound"/>.
/// </summary>
public class NotFoundException : SentinelException
{
    public override string ErrorCode => FailureCode.NotFound;

    /// <summary>How the lookup ended up here, for the log; null when the throw site did not record it.</summary>
    public RoslynSentinel.Common.Resolution.ResolutionTrace? Trace
    {
        get; init;
    }

    /// <summary>Builds a not-found error; <paramref name="candidates"/> carries same-named candidates for structured retry hints when the throw site has them.</summary>
    /// <param name="candidates">Candidates that made the lookup fail to pick one (for example same-named declarations); null when the throw site did not supply them.</param>
    public NotFoundException(string message, string? missingTargetKind = null, string? missingTargetName = null, RoslynSentinel.Common.Snippets.SnippetFailureDetail? snippet = null, IReadOnlyList<AmbiguousCandidate>? candidates = null, Exception? innerException = null) : base(message, innerException)
    {
        MissingTargetKind = missingTargetKind;
        MissingTargetName = missingTargetName;
        Snippet = snippet;
        Candidates = candidates;
    }

    /// <summary>A copy of this error with <paramref name="extra"/> appended to its <see cref="SentinelException.Facts"/>; the message, kind, name, snippet, candidates and trace are kept.</summary>
    /// <param name="extra">The facts to append after the ones this error already carries.</param>
    public NotFoundException WithFacts(IEnumerable<IEngineHint> extra)
        => new(Message, MissingTargetKind, MissingTargetName, Snippet, Candidates, InnerException)
        {
            Trace = Trace,
            Facts = [.. Facts, .. extra],
        };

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

    /// <summary>Candidates (when set) followed by snippet detail (when set) as structured-detail objects; the value set at construction when neither is set, else null.</summary>
    public override IReadOnlyList<object>? StructuredDetail
    {
        get
        {
            var detail = ToolErrorDetail.ToStructuredDetail(Candidates)?.ToList() ?? new List<object>();
            if (Snippet is not null)
                detail.Add(Snippet);
            return detail.Count == 0 ? base.StructuredDetail : detail;
        }
    }
}

/// <summary>
/// The solution file exists but could not be loaded. Not a lookup miss: a path that does not exist is
/// <see cref="NotFoundException"/>. Maps to <see cref="FailureCode.LoadFailed"/>.
/// </summary>
public sealed class SolutionLoadFailedException : SentinelException
{
    public override string ErrorCode => FailureCode.LoadFailed;

    public SolutionLoadFailedException(string message, Exception? innerException = null) : base(message, innerException)
    {
    }
}

/// <summary>
/// A caller-supplied argument is well-formed at the schema level but cannot be honored given the
/// actual code it targets (e.g. a MoveMember callSiteFixups value of "new" against a type with no
/// zero-argument constructor). Thrown from the engine layer, where the semantic facts are known,
/// BEFORE any change set is built - so the refusal names the real cause instead of deferring it to
/// a less specific compile-gate rejection. Maps to <see cref="FailureCode.InvalidArgument"/>.
/// </summary>
public class InvalidArgumentException : SentinelException
{
    public override string ErrorCode => FailureCode.InvalidArgument;

    public InvalidArgumentException(string message, Exception? innerException = null) : base(message, innerException)
    {
    }
}

/// <summary>
/// An operation exceeded its time limit and was stopped. Distinct from <see cref="SolutionLoadTimeoutException"/>,
/// where the load keeps running. Maps to <see cref="FailureCode.TimedOut"/>.
/// </summary>
public class TimedOutException : SentinelException
{
    public override string ErrorCode => FailureCode.TimedOut;

    public TimedOutException(string message, Exception? innerException = null) : base(message, innerException)
    {
    }
}

/// <summary>
/// The scope holds no project to build or no test project to run. A named project or file that resolves to
/// nothing is <see cref="NotFoundException"/>. Maps to <see cref="FailureCode.NoProjects"/>.
/// </summary>
public sealed class NoProjectsException : PreconditionNotMetException
{
    public override string ErrorCode => FailureCode.NoProjects;

    public NoProjectsException(string message) : base(message)
    {
    }
}

/// <summary>
/// A caller-supplied name or snippet matches more than one candidate and needs a disambiguating
/// argument (contextSnippet, lineBefore/lineAfter, containingType, etc.) -> distinct from
/// <see cref="NotFoundException"/> because the content DOES exist, just not uniquely. Maps to
/// <see cref="FailureCode.Ambiguous"/>.
/// </summary>
public class AmbiguousTargetException : SentinelException
{
    public override string ErrorCode => FailureCode.Ambiguous;

    /// <summary>How the lookup ended up here, for the log; null when the throw site did not record it.</summary>
    public RoslynSentinel.Common.Resolution.ResolutionTrace? Trace
    {
        get; init;
    }

    public AmbiguousTargetException(string message, IReadOnlyList<AmbiguousCandidate>? candidates = null, RoslynSentinel.Common.Snippets.SnippetFailureDetail? snippet = null, Exception? innerException = null) : base(message, innerException)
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

    /// <summary>Candidates as objects with the snippet detail appended when set; the value set at construction when there is neither, else null.</summary>
    public override IReadOnlyList<object>? StructuredDetail
    {
        get
        {
            var detail = ToolErrorDetail.ToStructuredDetail(Candidates)?.ToList() ?? new List<object>();
            if (Snippet is not null)
                detail.Add(Snippet);
            return detail.Count == 0 ? base.StructuredDetail : detail;
        }
    }
}

/// <summary>
/// The target was found and the arguments are well-formed, but the requested change or query
/// CANNOT apply to it (e.g. asking a concrete, non-virtual method for its implementations). Distinct
/// from <see cref="NotFoundException"/> (fix the name) -> pick a different target. Maps to
/// <see cref="FailureCode.TargetIneligible"/>.
/// </summary>
public class TargetIneligibleException : SentinelException
{
    public override string ErrorCode => FailureCode.TargetIneligible;

    public TargetIneligibleException(string message, Exception? innerException = null) : base(message, innerException)
    {
    }

    /// <summary>A refusal with no retry: <paramref name="reason"/> names the concrete cause and is carried in <see cref="SentinelException.Facts"/>.</summary>
    public TargetIneligibleException(string message, BlockReason reason, Exception? innerException = null) : base(message, innerException)
    {
        Facts = [reason];
    }
}

/// <summary>
/// The arguments are well-formed and any named target exists, but the operation needs server state that is not
/// present (for example no solution file path is known for the loaded workspace) -> nothing was read or changed.
/// Distinct from <see cref="NotFoundException"/> (a named target is missing) and
/// <see cref="TargetIneligibleException"/> (this target is the wrong kind). Carries no missing-target kind, so
/// <c>ErrorPolicyClassifier.MapKind</c> returns null for it. Maps to <see cref="FailureCode.PreconditionNotMet"/>.
/// </summary>
public class PreconditionNotMetException : SentinelException
{
    public override string ErrorCode => FailureCode.PreconditionNotMet;

    public PreconditionNotMetException(string message, Exception? innerException = null) : base(message, innerException)
    {
    }
}

/// <summary>
/// The requested operation has no real implementation behind it -> the engine method is a
/// deliberate stub (e.g. always returns an empty change set) rather than something that ran and
/// found nothing. Distinct from <see cref="NotFoundException"/>: the caller's names may be
/// perfectly valid, but the tool cannot act on them at all yet. Maps to
/// <see cref="FailureCode.NotImplemented"/>.
/// </summary>
public class OperationNotImplementedException : SentinelException
{
    public override string ErrorCode => FailureCode.NotImplemented;

    public OperationNotImplementedException(string message, Exception? innerException = null) : base(message, innerException)
    {
    }
}

/// <summary>
/// The request was checked and refused; nothing was written. The throw site names the failure code.
/// </summary>
public class EditRefusedException : SentinelException
{
    private readonly string _errorCode;

    public override string ErrorCode => _errorCode;

    public EditRefusedException(string errorCode, string message, Exception? innerException = null) : base(message, innerException)
    {
        _errorCode = errorCode;
    }

    /// <summary>Caller-facing text for <c>errorData.detail</c>; null when there is none.</summary>
    public string? Detail
    {
        get; init;
    }

    /// <summary>Non-fatal observations for <c>errorData.otherData</c>; null when there are none.</summary>
    public IReadOnlyList<OtherDataItem>? OtherData
    {
        get; init;
    }

    public override string? ErrorDataDetail => Detail;
}

/// <summary>
/// The operation may not run now (session halted, breaker open, gate busy). The throw site names the failure code.
/// </summary>
public class OperationBlockedException : SentinelException
{
    private readonly string _errorCode;

    public override string ErrorCode => _errorCode;

    public OperationBlockedException(string errorCode, string message, Exception? innerException = null) : base(message, innerException)
    {
        _errorCode = errorCode;
    }
}

/// <summary>
/// The session is halted. Only the unrecoverable breaker (see <see cref="IUnrecoverableBreaker"/>) trips this,
/// and it has no reset. External file drift no longer halts the session: per-file StaleRead and FoldPending
/// protection replaced that latch, and the drift-latch path in PersistentWorkspaceManager is dead (see the TODO there).
/// Maps to <see cref="FailureCode.SessionHalted"/>.
/// </summary>
public sealed class SessionHaltedException : OperationBlockedException
{
    public override string ErrorCode => FailureCode.SessionHalted;

    public SessionHaltedException(string message) : base(FailureCode.SessionHalted, message)
    {
    }
}

/// <summary>
/// A <c>fileGlob</c> argument used a construct <c>GlobToRegex</c> doesn't support, or used a
/// supported construct with malformed syntax (e.g. an unterminated <c>{</c> or <c>[</c>). Distinct
/// from a search that matches nothing (which is a successful, empty result): the glob itself is rejected
/// before it's ever matched against any file, rather than silently compiling to a pattern that matches nothing. Maps to
/// <see cref="FailureCode.InvalidArgument"/>.
/// </summary>
public sealed class GlobSyntaxException : InvalidArgumentException
{
    public GlobSyntaxException(string message) : base(message)
    {
    }
}

/// <summary>
/// A batch tool was refused at its start because the mutation breaker is open; the message is the breaker's directive.
/// Maps to <see cref="FailureCode.MutationBreakerOpen"/>.
/// </summary>
public sealed class MutationBreakerOpenException : OperationBlockedException
{
    public override string ErrorCode => FailureCode.MutationBreakerOpen;

    public MutationBreakerOpenException(string message) : base(FailureCode.MutationBreakerOpen, message)
    {
    }
}
