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

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Error is not null;

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, Code);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? ToolErrorCode.Exception : null;

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => Error;

    // TODO: Error is never set since GetTypeHierarchyAsync throws on a missing type; drop it with the IOperationResult members.
    public string? Error
    {
        get; init;
    }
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
