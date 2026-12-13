using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.Basic.Data;

public record TypeHierarchyReport : IOperationResult, IOtherDataResult, RoslynSentinel.Common.Resolution.ISelectionResult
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

    // Always Success: GetTypeHierarchyAsync throws on a missing type.
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatus.Success;

    // Declared, not inherited: OperationResultCodeSweepTests requires every implementer outside its allowlist to declare one.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => null;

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
