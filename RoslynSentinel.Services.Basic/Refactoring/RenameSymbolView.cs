using System.Text.Json.Serialization;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Services.Basic.Refactoring;

// RenameSymbol's SuccessData. The JSON names are pinned on the properties so the shape does not depend on the serializer's
// naming policy; declaration order is the wire order.
public sealed record RenameSymbolView(
    [property: JsonPropertyName("changeId")] string? ChangeId,
    [property: JsonPropertyName("dryRun")] bool DryRun,
    [property: JsonPropertyName("diff")] string? Diff,
    [property: JsonPropertyName("oldName")] string OldName,
    [property: JsonPropertyName("newName")] string NewName,
    [property: JsonPropertyName("filesChanged")] int FilesChanged,
    [property: JsonPropertyName("updatedHandle")] SymbolHandle? UpdatedHandle,
    [property: JsonPropertyName("residualMentions")] ResidualMentionsView? ResidualMentions,
    [property: JsonPropertyName("docCommentIdNote")] string? DocCommentIdNote,
    [property: JsonPropertyName("fileRenamed")] RenameSymbolFileRenamed? FileRenamed,
    [property: JsonPropertyName("fileRenameNote")] string? FileRenameNote,
    [property: JsonPropertyName("callSites")] IReadOnlyList<RewrittenFileSites>? CallSites,
    [property: JsonPropertyName("counterparts")] IReadOnlyList<ParameterCounterpart>? Counterparts,
    [property: JsonPropertyName(WireKeys.OtherData), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult, IHasResponseHints, IHasFacts
{
    /// <summary>The stored residual-mention rows, one fact per bucket. Not serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts => ResidualMentions?.Facts ?? [];

    /// <summary>Advice for the caller, lifted onto the response envelope; never part of the payload.</summary>
    [JsonIgnore]
    public IReadOnlyList<ResponseHint>? ResponseHints
    {
        get; init;
    }

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
