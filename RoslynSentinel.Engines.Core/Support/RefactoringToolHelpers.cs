using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.EditApplication;

namespace RoslynSentinel.Engines.Core.Support;

/// <summary>
/// Shared static helpers for the refactoring tool classes: file-content preview truncation, the
/// engine-result guards, and the error-code mapping they depend on. The guards return the success
/// payload of a no-write outcome or throw <see cref="EditRefusedException"/>; the envelope is the
/// tool layer's concern.
/// </summary>
public static class RefactoringToolHelpers
{
    public static string PreviewFileContent(string content)
    {
        var lines = content.Split('\n');
        if (lines.Length <= 20)
        {
            return content;
        }

        var head = lines.Take(10);
        var tail = lines.TakeLast(10);
        return string.Join("\n", head) + "\n// ... (truncated)\n" + string.Join("\n", tail);
    }

    /// <summary>
    /// Maps a document-edit outcome to the error code the agent sees. Shared so the
    /// <c>Member(replace)</c> path, which builds its own message, cannot drift from
    /// <see cref="CheckUpdatedText"/> on the code.
    /// </summary>
    public static string ErrorCodeFor(EditOutcome outcome) => outcome.ToErrorCode() ?? FailureCode.Exception;

    /// <summary>
    /// Maps a document-edit result to the error code the agent sees, derived from its Outcome.
    /// </summary>
    public static string ErrorCodeFor(DocumentEditResult result) => ErrorCodeFor(result.Outcome);

    /// <summary>
    /// Envelope-free form of the guard against staging an unintended empty-file overwrite. Null means
    /// <paramref name="updated"/> has text that is safe to use as the new file content.
    /// <see cref="EditOutcome.AlreadyInTargetState"/> and <see cref="EditOutcome.NoCandidatesFound"/> are successes without
    /// a write: the returned summary names no affected files, so the caller returns it as-is and never reads
    /// <c>UpdatedText</c> afterwards.
    /// </summary>
    /// <param name="recoveryHint">Optional guidance appended to the failure message only.</param>
    /// <param name="fact">Optional typed fact, set on the thrown refusal's Facts for a layer above to render as a hint. Null attaches none.</param>
    /// <exception cref="EditRefusedException">Every other outcome with empty text; the code follows the outcome.</exception>
    public static AppliedChangeSummary? CheckUpdatedText(DocumentEditResult updated, string operationName, FilePathWrapper filePath, string? recoveryHint = null, IEngineHint? fact = null)
    {
        if (updated.Outcome == EditOutcome.AlreadyInTargetState)
        {
            var description = AlreadyInStateMessage(operationName, $"'{filePath}'", SummarizeEngineMessage(updated.Message, MaxEngineGuidanceLength));
            return AppliedChangeSummary.From(lineChanges: [], findings: null, affectedFiles: [], description: description, dryRun: false) with { ExtraFacts = updated.Facts };
        }

        if (updated.Outcome == EditOutcome.NoCandidatesFound)
        {
            var nothingDone = $"{operationName}: nothing to do for '{filePath}' - no change was needed, nothing was written.";
            var detail = SummarizeEngineMessage(updated.Message, MaxEngineGuidanceLength);
            var nothingDoneText = string.IsNullOrEmpty(detail) ? nothingDone : nothingDone + " " + detail;
            return AppliedChangeSummary.From(lineChanges: [], findings: null, affectedFiles: [], description: nothingDoneText, dryRun: false);
        }

        if (!string.IsNullOrEmpty(updated.UpdatedText))
        {
            return null;
        }

        var error = new ResultError(ErrorCodeFor(updated),
            $"No change produced for '{filePath}' ({updated.Outcome}). {SummarizeEngineMessage(updated.Message, MaxEngineGuidanceLength)}{(string.IsNullOrEmpty(recoveryHint) ? string.Empty : " " + recoveryHint)}", StructuredDetail: ToolErrorDetail.ToStructuredDetail(updated.Candidates))
        {
            Facts = fact is null ? [] : [fact],
        };
        throw WriteRefusal.ToException(error);
    }

    /// <summary>
    /// Outcome-based gate for tools that branch on an engine result before using its text (the
    /// <c>CodeTransformTools</c> family). Decides from <c>Outcome</c>, not from whether
    /// <c>UpdatedText</c> happens to be empty - an empty-text check reports an engine error as a no-op
    /// success and cannot tell "already in the requested state" from a failure.
    /// Engines report facts only (outcome, optional code, a short reason); every word of guidance the agent
    /// reads comes from the tool, passed in here. Gives:
    /// <list type="bullet">
    /// <item>null for <see cref="EditOutcome.Modified"/> with text (the caller continues with its success path);</item>
    /// <item>a success message, with no write, for <see cref="EditOutcome.AlreadyInTargetState"/>;</item>
    /// <item>for the "nothing to do" family (NoCandidatesFound, and Modified with no text) whatever
    /// <paramref name="noOp"/> says: the tool's own success message, or a thrown error carrying the engine's code
    /// (<see cref="DocumentEditResult.Code"/>) with the tool's own wording;</item>
    /// <item>a thrown error for every other outcome (an undefined or retired value),
    /// carrying the engine's code, the engine's reason reduced by <see cref="SummarizeEngineMessage"/>, and
    /// <paramref name="hint"/>. An unclassified outcome is therefore an error, never a silent success.</item>
    /// </list>
    /// </summary>
    /// <param name="result">The engine result.</param>
    /// <param name="operationName">The transform or kind name, used to prefix the message.</param>
    /// <param name="subject">What was targeted, already quoted, e.g. <c>method 'Foo' in 'C:\x.cs'</c>.</param>
    /// <param name="hint">The tool's guidance for the agent (what to verify or do next), appended to failures.</param>
    /// <param name="noOp">What this tool says when the engine found nothing to do.</param>
    /// <param name="fact">Optional typed fact, set on the thrown refusal's Facts for a layer above to render as a hint. Null attaches none.</param>
    /// <returns>The success message when nothing is to be written, or null to proceed.</returns>
    /// <exception cref="EditRefusedException">The outcome is an error.</exception>
    public static string? CheckEngineResult(DocumentEditResult result, string operationName, string subject, string hint, NoOpHandling noOp, IEngineHint? fact = null)
    {
        var hasText = !string.IsNullOrEmpty(result.UpdatedText);
        switch (result.Outcome)
        {
            case EditOutcome.Modified when hasText:
                return null;
            case EditOutcome.AlreadyInTargetState:
                return AlreadyInStateMessage(operationName, subject, result.Message);
            case EditOutcome.Modified:
            case EditOutcome.NoCandidatesFound:
                return CheckNothingToDo(result, hint, noOp, hasText, fact);
            default:
                throw EngineFailure(result, operationName, subject, hint, fact);
        }
    }

    private static string? CheckNothingToDo(DocumentEditResult result, string hint, NoOpHandling noOp, bool hasText, IEngineHint? fact)
    {
        if (noOp.ProceedWhenTextPresent && hasText)
        {
            return null;
        }

        if (noOp.IsSuccess)
        {
            return noOp.Message;
        }

        var reason = EngineReason(result);
        var lead = hint.Length > 0 ? $"{noOp.Message} {hint}" : noOp.Message;
        var message = reason.Length > 0 ? $"{lead} Engine detail: {reason}" : lead;
        // error-policy: records no missing-target kind on purpose. Nothing-to-do / engine-failure does not say a code target is absent (one outcome also covers "not eligible"); a real miss throws NotFoundException, which ToolErrorMapper.ToResultError records.
        throw WriteRefusal.ToException(new ResultError(result.Code ?? FailureCode.Exception, message.TrimEnd(), StructuredDetail: ToolErrorDetail.ToStructuredDetail(result.Candidates))
        {
            Facts = fact is null ? [] : [fact],
        });
    }

    private static EditRefusedException EngineFailure(DocumentEditResult result, string operationName, string subject, string hint, IEngineHint? fact)
    {
        var reason = EngineReason(result);
        var head = $"Failed for {subject} ({result.Outcome})";
        var detail = reason.Length > 0 ? $"{head}: {EndSentence(reason)}" : $"{head}.";
        // error-policy: records no missing-target kind on purpose; see CheckNothingToDo.
        return WriteRefusal.ToException(new ResultError(result.Code ?? FailureCode.Exception, $"{detail} {hint}".TrimEnd(), StructuredDetail: ToolErrorDetail.ToStructuredDetail(result.Candidates))
        {
            Facts = fact is null ? [] : [fact],
        });
    }

    private static string EndSentence(string text) => text.EndsWith('.') || text.EndsWith('!') || text.EndsWith('?') ? text : text + ".";

    private const int MaxEngineReasonLength = 200;

    // Single-line engine guidance (recovery instructions) must survive intact; the first-line rule, not the cap, is what stops source dumps.
    private const int MaxEngineGuidanceLength = 1000;

    private static readonly System.Text.RegularExpressions.Regex CommentMarkerPrefix = new(
        @"^//+\s*(?:(?:ErrorDetails|Error|Info|Warning)\b\s*:?\s*)?",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static readonly System.Text.RegularExpressions.Regex DiagnosticComment = new(
        @"^//\s*(?:ErrorDetails|Error|Warning)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Reduces whatever an engine put in <c>Message</c> to one short reason line that is safe to show an agent.
    /// Engines sometimes put a whole source file in <c>Message</c> (a "// ERROR: ..." line followed by the file)
    /// or a raw exception message, so only the first non-blank line is kept, a leading comment marker
    /// ("// ErrorDetails:", "// ERROR:", "// Info:", "// WARNING:") is stripped, and the result is capped at
    /// <paramref name="maxLength"/> characters. Never returns more than one line, never the source that follows it.
    /// </summary>
    public static string SummarizeEngineMessage(string? message, int maxLength = MaxEngineReasonLength)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return string.Empty;
        }

        var firstLine = message.Split('\n').Select(l => l.Trim()).FirstInOrderOrDefault(l => l.Length > 0) ?? string.Empty;
        var line = CommentMarkerPrefix.Replace(firstLine, string.Empty).Trim();
        return line.Length > maxLength ? line[..Math.Max(0, maxLength - 3)].TrimEnd() + "..." : line;
    }

    // The engine's reason: its Message, or - for the engines that report the reason as a "// WARNING: ..." first
    // line of UpdatedText instead (OptimizeToValueTask) - that line. A plain source file in UpdatedText never matches.
    // Keep this UpdatedText read until OptimizeToValueTask moves its reason to Message; dropping it first loses the reason.
    private static string EngineReason(DocumentEditResult result)
    {
        var reason = SummarizeEngineMessage(result.Message);
        if (reason.Length > 0)
        {
            return reason;
        }

        var text = result.UpdatedText?.TrimStart();
        return !string.IsNullOrEmpty(text) && DiagnosticComment.IsMatch(text) ? SummarizeEngineMessage(text) : string.Empty;
    }

    private static string AlreadyInStateMessage(string operationName, string subject, string? engineMessage)
    {
        var message = $"{operationName}: {subject} is already in the requested state - nothing to change, nothing was written.";
        return string.IsNullOrWhiteSpace(engineMessage) ? message : $"{message} {engineMessage}";
    }
}

/// <summary>
/// What a tool says when its engine reports "nothing to do / not found / not eligible" (see
/// <see cref="RefactoringToolHelpers.CheckEngineResult(DocumentEditResult, string, string, string, NoOpHandling)"/>).
/// The wording is the tool's, never the engine's.
/// </summary>
/// <param name="Message">For a success: the whole message returned. For an error: the lead sentence; the guard appends the hint and a sanitised engine detail.</param>
/// <param name="IsSuccess">True when "nothing to do" is a successful result (nothing written).</param>
/// <param name="ProceedWhenTextPresent">True to keep the pre-guard behaviour of treating a non-empty <c>UpdatedText</c> as a result to use, whatever the outcome.</param>
public sealed record NoOpHandling(string Message, bool IsSuccess, bool ProceedWhenTextPresent)
{
    /// <summary>"Nothing to do" is a success returning <paramref name="message"/>; a non-empty <c>UpdatedText</c> still proceeds.</summary>
    public static NoOpHandling Success(string message) => new(message, true, true);

    /// <summary>"Nothing to do" is an error opening with <paramref name="lead"/>; <c>UpdatedText</c> is ignored (an engine may stuff a reason or the unchanged file into it).</summary>
    public static NoOpHandling Error(string lead) => new(lead, false, false);

    /// <summary>"Nothing to do" is an error opening with <paramref name="lead"/> unless <c>UpdatedText</c> is non-empty, which proceeds.</summary>
    public static NoOpHandling ErrorUnlessText(string lead) => new(lead, false, true);
}
