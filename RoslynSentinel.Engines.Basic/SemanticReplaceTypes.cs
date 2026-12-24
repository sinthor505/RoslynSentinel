using RoslynSentinel.Engines.Core.EditApplication;

namespace RoslynSentinel.Engines.Basic;

/// <summary>Classifies a reference to a symbol by its syntactic role.</summary>
public enum SemanticReplaceRole
{
    /// <summary>Left side of an assignment with a literal value (true/false).</summary>
    WriteLiteral,

    /// <summary>Left side of an assignment with a non-literal expression.</summary>
    WriteExpression,

    /// <summary>Reference used as a value in a read context.</summary>
    Read,

    /// <summary>Reference used in a negated context (inside a ! prefix operator).</summary>
    NegatedRead,

    /// <summary>Reference inside nameof(...).</summary>
    NameOf,

    /// <summary>Initializer in a field or property declaration.</summary>
    DeclarationInitializer,

    /// <summary>Reference in an unsupported syntactic context.</summary>
    Unsupported,

    /// <summary>Object-creation expression rewritten into a factory call (replaceConstruction). Skipped creation sites use Unsupported with an UnsupportedReason.</summary>
    Construction,

    /// <summary>Postfix null-forgiving operator (!) deleted from a use of a non-nullable member (removeNullForgiving).</summary>
    NullForgiving,

    /// <summary>Static method call rewritten into a call of another static method (replaceInvocation). Skipped sites use Unsupported with an UnsupportedReason.</summary>
    Invocation
}

/// <summary>
/// Why an inverted bool member can still start with the wrong value: the old member started as false in this case, and its
/// replacement does too, so the negated reads see true (invertBoolean).
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum DefaultValueGap
{
    /// <summary>Instance member of a struct: default(S), array elements and a new S() that runs no declared constructor skip the initializer.</summary>
    StructDefaultInstance,

    /// <summary>Instance member of a struct that cannot take an initializer (no declared constructor, or C# below 10); the declaration was not changed.</summary>
    StructWithoutConstructor,

    /// <summary>[ThreadStatic] field: an initializer runs on one thread only; a missing one was not added.</summary>
    ThreadStatic,

    /// <summary>The declaration cannot carry an initializer (ref field, extern property); the declaration was not changed.</summary>
    InitializerNotAllowed
}

/// <summary>Describes one reference site that will be or was rewritten by a semantic find-replace operation.</summary>
/// <param name="DefaultValueGap">Set only on an invertBoolean declaration site whose default value is not fully preserved.</param>
/// <param name="RecursionReview">Set only on a replaceInvocation site rewritten inside the target's own type; the written code carries a TODO there.</param>
public record SemanticReplaceSite(
    string FilePath,
    int Line,
    SemanticReplaceRole Role,
    string Before,
    string After,
    string? UnsupportedReason,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    DefaultValueGap? DefaultValueGap = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool RecursionReview = false
);
/// <summary>
/// One text edit produced while collecting sites: replace <paramref name="Span"/> (offsets in the ORIGINAL text of the
/// file) with <paramref name="NewText"/>. A zero-length span is a pure insertion at that position.
/// </summary>
/// <remarks>
/// Apply order for one file is "start descending, then end descending" (see <see cref="ApplicationOrder"/>), so earlier
/// edits never shift the spans of later ones. The end-descending tie-break matters only for a zero-length insertion that
/// shares a start with a non-empty edit: the non-empty edit is applied first, then the insertion lands in front of its text.
/// An insertion at the END of another edit's span has the larger start, so it is applied first and lands after that edit's text.
/// </remarks>
public sealed record ReferenceEdit(string FilePath, Microsoft.CodeAnalysis.Text.TextSpan Span, string NewText)
{
    /// <summary>Total order for applying edits: file path (ordinal) ascending, then span start descending, then span end descending.</summary>
    public static int ApplicationOrder(ReferenceEdit left, ReferenceEdit right)
    {
        var byFile = string.CompareOrdinal(left.FilePath, right.FilePath);
        if (byFile != 0)
        {
            return byFile;
        }

        var byStart = right.Span.Start.CompareTo(left.Span.Start);
        return byStart != 0 ? byStart : right.Span.End.CompareTo(left.Span.End);
    }
}

/// <summary>The sites found for a semantic find-replace and the text edits that carry them out. A refusal throws.</summary>
/// <param name="Sites">Sites ordered by file then line.</param>
/// <param name="Edits">Edits in application order (see <see cref="ReferenceEdit.ApplicationOrder"/>).</param>
public sealed record SemanticReplaceSites(List<SemanticReplaceSite> Sites, List<ReferenceEdit> Edits);

/// <summary>Result of a semantic find-replace operation: sites found and file changes. A refusal throws.</summary>
public sealed record SemanticReplaceOutcome(List<SemanticReplaceSite> Sites, DocumentChangeSet Changes) : IOperationResult
{
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatus.Success;

    /// <summary>No error code: failures are thrown, never returned.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => null;
}
