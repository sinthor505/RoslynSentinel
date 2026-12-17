using System.Text.Json.Serialization;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Engines.Core.Navigation;

/// <summary>Success data of an interface coverage check (SyncInterface verify).</summary>
public sealed record InterfaceCoverageResult(
    [property: ResultRecords] List<InterfaceImplementorCoverage> Implementors) : IOperationResult, IOtherDataResult, ISelectionResult
{
    /// <summary><see cref="IOperationResult.Status"/>: always Success for this result. Not serialized.</summary>
    [JsonIgnore]
    public ResultStatus Status => ResultStatus.Success;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<OtherDataItem>? OtherData { get; init; }

    [JsonIgnore]
    public SelectionFact? Selection { get; init; }

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
