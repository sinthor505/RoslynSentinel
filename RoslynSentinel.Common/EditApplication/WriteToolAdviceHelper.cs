using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Common.EditApplication;

/// <summary>
/// The kind of escape hatch <see cref="WriteToolAdviceHelper"/> selected for an edit that a
/// narrow tool refused.
/// </summary>
public enum WriteEscapeRoute
{
    /// <summary>
    /// Rewrite the whole file (WriteFile). Least surgical, so it is only ever named last and is
    /// never the primary route of oversize advice.
    /// </summary>
    WholeFileRewrite,

    /// <summary>Apply the edit as a diff (ApplyUnifiedDiff/ApplyDiff).</summary>
    UnifiedDiff,

    /// <summary>Use a structural Roslyn tool instead of a text edit.</summary>
    StructuredEdit,

    /// <summary>
    /// Break the edit into several smaller calls of the tool that refused it. Always reachable,
    /// so advice is never empty.
    /// </summary>
    SplitIntoSmallerEdits
}

/// <summary>
/// The shape of content that a narrow write tool refused, used to pick advice that fits it.
/// </summary>
public enum RejectedContentShape
{
    /// <summary>Unknown shape: the generic advice applies (today's behaviour).</summary>
    Unspecified,

    /// <summary>Exactly one member declaration.</summary>
    SingleMember,

    /// <summary>Two or more member declarations and no usings or type declarations.</summary>
    MultipleMembers,

    /// <summary>Has using directives and/or type or namespace declarations: a whole-file body.</summary>
    FileLevel
}

/// <summary>
/// Advice for a caller whose edit exceeded its tool's limits: the primary (first-named) route,
/// every tool the advice names (all verified present on this server's surface), and ready-made
/// phrasing.
/// </summary>
/// <param name="Route">The first, most preferred escape hatch the sentence names.</param>
/// <param name="ToolNames">
/// Tools the caller may be told to use, in the order the sentence names them. Never contains an
/// unregistered tool; the rejecting tool itself appears for the split-into-smaller-calls step.
/// </param>
/// <param name="Sentence">Ready-made phrasing for callers that just want a string.</param>
public sealed record WriteAdvice(
    WriteEscapeRoute Route,
    IReadOnlyList<string> ToolNames,
    string Sentence);

/// <summary>
/// Answers "which write tool may I tell the agent to use?" from what this server can currently serve,
/// and owns the phrasing that names them.
/// </summary>
/// <remarks>
/// <para>
/// Exists because error messages that name a gated-off tool are worse than no advice at all: they
/// send the agent looking for a tool it cannot call. Run 20260910-013550-398 livelocked for 24
/// turns on a <c>ReplaceSnippet</c> size error whose text directed it to
/// <c>WriteFile(operation=ReplaceFile)</c> -> a tool the run had deliberately gated off (see
/// docs/current/project_wholefilewrite_gating_overnight_result_2026_09_08.md, where gating it off
/// scored 26/26 against a 47% baseline, so it stays gated).
/// </para>
/// <para>
/// This owns the phrasing rather than just exposing an <c>IsExposed</c> predicate: a bare predicate
/// leaves every call site to hardcode its own sentence, which is the same footgun one level down
/// and is exactly how the run-398 message came to name a tool that wasn't there.
/// </para>
/// <para>
/// Whether a tool is callable is not decided here: the server passes
/// <see cref="ActiveToolSurface.IsCallable"/>, the one callability rule, so advice follows runtime
/// enable and disable.
/// </para>
/// <para>
/// Basic-only by design. Every tool this can name lives in Basic: the gated whole-file-write
/// tools in <c>WholeFileWriteTools</c> and the structural tools in <c>RefactoringStructuralTools</c>;
/// Advanced has no whole-file-write tools at all. (Distinguish those from <em>mutating</em>
/// tools generally, a much larger set spanning both projects -> Advanced's mutators are semantic refactorings, not escape hatches for
/// an oversized text edit, so they never appear here.)
/// </para>
/// </remarks>
public sealed class WriteToolAdviceHelper
{
    // Every tool AdviseForOversizedEdit may name; only WithAllToolsExposed reads it.
    private static readonly IReadOnlySet<string> EscapeHatchToolNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "WriteFile", "DeleteFile", "ApplyDiff", "ApplyUnifiedDiff", "Member", "RenameSymbol", "ChangeSignature", "ExtractMethod",
    };

    private readonly Func<string, bool> _isCallable;

    /// <param name="isCallable">
    /// True when a tool of that name can be called now. Read on each use, never cached. The server passes
    /// <see cref="ActiveToolSurface.IsCallable"/>.
    /// </param>
    public WriteToolAdviceHelper(Func<string, bool> isCallable)
    {
        _isCallable = isCallable;
    }

    /// <summary>
    /// A helper that considers every escape-hatch tool exposed. For test fixtures that construct a
    /// tool class directly and aren't exercising gating -> they get the full-surface advice, which
    /// is what an ungated server would produce. Does not depend on any tool assembly being loaded.
    /// Tests that <em>are</em> about gating should pass their own predicate to the constructor instead.
    /// </summary>
    public static WriteToolAdviceHelper WithAllToolsExposed() => new(EscapeHatchToolNames.Contains);

    /// <summary>True when <paramref name="toolName"/> is callable on this server right now.</summary>
    public bool IsExposed(string toolName) => _isCallable(toolName);

    /// <summary>
    /// Picks the best available way to land an edit that was rejected for being too large, in
    /// preference order: whole-file rewrite, then unified diff, then a structural Roslyn tool, then
    /// splitting the edit up. The last is always reachable, so this never returns "no options".
    /// </summary>
    /// <param name="rejectingToolName">
    /// The tool that refused the edit, named in the <see cref="WriteEscapeRoute.SplitIntoSmallerEdits"/>
    /// phrasing so the advice reads as "call this again, smaller" rather than something abstract.
    /// </param>
    /// <param name="contentShape">
    /// The shape of the rejected content, from <see cref="RejectedContentShape"/>. Unspecified keeps
    /// the generic advice. MultipleMembers and FileLevel steer toward addMember for new declarations,
    /// replace takes one existing member plus any declarations added after it.
    /// </param>
    public WriteAdvice AdviseForOversizedEdit(string rejectingToolName, RejectedContentShape contentShape = RejectedContentShape.Unspecified)
    {
        var clauses = new List<string>();
        var toolNames = new List<string>();
        WriteEscapeRoute? primaryRoute = null;

        // 1. Structural, Member first and by name: the common oversize case is replacing a whole
        // method/property/constructor body, which Member does with no size limit. addMember takes one or more declarations per call and replace takes one existing member plus any declarations added after it,
        // so the advice follows the rejected content's shape.
        if (IsExposed("Member"))
        {
            toolNames.Add("Member");
            primaryRoute = WriteEscapeRoute.StructuredEdit;
            switch (contentShape)
            {
                case RejectedContentShape.MultipleMembers:
                    clauses.Add($"The new content holds several members. Put them in ONE Member call: {ToolCallHint.Call("Member", ("operation", "addMember"))} adds all new declarations (newMemberSource holds all of them), and {ToolCallHint.Call("Member", ("operation", "replace"))} replaces the one member named by memberName and adds any further declarations after it; to replace several existing members, use one replace call per member. None of the Member calls has a size limit.");
                    break;
                case RejectedContentShape.FileLevel:
                    clauses.Add($"The new content holds usings or whole type declarations. Change the using lines with a small {rejectingToolName} call, then add all the new members in one {ToolCallHint.Call("Member", ("operation", "addMember"))} call (or use {ToolCallHint.Call("Member", ("operation", "replace"))} for an existing member, with any further new members after it in the same newMemberSource) - Member has no size limit.");
                    break;
                case RejectedContentShape.Unspecified:
                case RejectedContentShape.SingleMember:
                default:
                    clauses.Add($"If you are replacing a whole method/property/constructor, use {ToolCallHint.Call("Member", ("operation", "replace"))} - it has no size limit.");
                    break;
            }
        }

        var otherStructuralTools = new[] { "RenameSymbol", "ChangeSignature", "ExtractMethod" }
            .Where(IsExposed).ToArray();
        if (otherStructuralTools.Length > 0)
        {
            clauses.Add($"For a rename, signature change or extraction, use {string.Join("/", otherStructuralTools)}.");
            toolNames.AddRange(otherStructuralTools);
            primaryRoute ??= WriteEscapeRoute.StructuredEdit;
        }

        // 2. Diff, for several scattered changes in one file.
        var diffTools = new[] { "ApplyDiff", "ApplyUnifiedDiff" }.Where(IsExposed).ToArray();
        if (diffTools.Length > 0)
        {
            clauses.Add($"For several scattered changes in one file, use {string.Join(" or ", diffTools)}.");
            toolNames.AddRange(diffTools);
            primaryRoute ??= WriteEscapeRoute.UnifiedDiff;
        }

        // 3. Split into smaller calls of the rejecting tool - always reachable, since the agent just
        // called it.
        clauses.Add(clauses.Count > 0
            ? $"Otherwise split the edit into several smaller {rejectingToolName} calls, one per contiguous region."
            : $"Split the edit into several smaller {rejectingToolName} calls, one per contiguous region.");
        toolNames.Add(rejectingToolName);
        primaryRoute ??= WriteEscapeRoute.SplitIntoSmallerEdits;

        // 4. Whole-file rewrite, last and explicitly conditional: it is the least surgical option.
        if (IsExposed("WriteFile"))
        {
            clauses.Add($"Only if you are genuinely rewriting most of the file, use {ToolCallHint.Call("WriteFile", ("operation", "ReplaceFile"))}.");
            toolNames.Add("WriteFile");
        }
        else if (primaryRoute == WriteEscapeRoute.SplitIntoSmallerEdits)
        {
            clauses.Add("No whole-file write tool is available on this server.");
        }

        return new WriteAdvice(primaryRoute.Value, toolNames, string.Join(" ", clauses));
    }
}
