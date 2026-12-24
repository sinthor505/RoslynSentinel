using RoslynSentinel.Common;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;

using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Services.Basic.Snippets;

/// <summary>
/// Converging success payload for ReplaceSnippet/ReplaceSnippetBatch. Exactly one of
/// <see cref="ReplacementResult"/> or <see cref="ValidationReport"/> is set per response, keyed
/// by the tool's action parameter: apply -> ReplacementResult, validate -> ValidationReport.
/// <see cref="DiffContent"/> is set only when action=apply and returnDiff=true was requested.
/// This is a documented convention, not enforced by the type system - nothing prevents a future
/// code path from setting more than one field at once.
/// </summary>
public record ReplaceSnippetResult(
    ApplyChangesResult? ReplacementResult,
    DiagnosticReport? ValidationReport,
    string? DiffContent,
    string? ChangeId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null
) : IOtherDataResult, IHasResponseHints, IOperationSuccess
{
    /// <summary>The facts of the nested apply result and of its findings, which the renderer does not otherwise see one level down.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts =>
        [.. ReplacementResult?.Facts ?? [], .. (ReplacementResult?.OtherData ?? []).Select(item => item.Fact).OfType<IEngineHint>()];

    /// <summary>Advice for the caller, lifted onto the response envelope; never part of the payload.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<ResponseHint>? ResponseHints { get; init; }

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
