using RoslynSentinel.Common;
using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Engines.Core.Navigation;

// Not an IOperationResult: GetTypeHierarchyAsync throws on a missing type, so a report is always a success.
public record TypeHierarchyReport : IOtherDataResult, RoslynSentinel.Common.Resolution.ISelectionResult
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<OtherDataItem>? OtherData
    {
        get; init;
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public RoslynSentinel.Common.Resolution.SelectionFact? Selection
    {
        get; init;
    }

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    public string TypeName { get; init; } = "";
    public string? BaseClass
    {
        get; init;
    }
    public List<string> BaseClassChain { get; init; } = new();
    public List<string> ImplementedInterfaces { get; init; } = new();
    public List<TypeHierarchyEntry> DerivedTypes { get; init; } = new();
    public List<TypeHierarchyEntry> ImplementingTypes { get; init; } = new();
    public bool IsInterface
    {
        get; init;
    }
    public bool IsAbstract
    {
        get; init;
    }
    public bool IsSealed
    {
        get; init;
    }
}
