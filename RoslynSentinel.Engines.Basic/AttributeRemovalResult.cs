using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.EditApplication;

namespace RoslynSentinel.Engines.Basic;

/// <summary>One attribute that an edit removed: the caller's target name, the attribute's name and its source text.</summary>
public sealed record RemovedAttribute(string TargetName, string AttributeName, string Source);

/// <summary>
/// Outcome of <c>AttributeEditEngine.RemoveAttributeAsync</c> and <c>ApplyAttributeBatchAsync</c>: the file edit
/// plus one <see cref="RemovedAttribute"/> row per removed attribute, in edit order. <see cref="Removed"/> is empty when
/// nothing was removed. The service layer words the report.
/// </summary>
public sealed record AttributeRemovalResult(DocumentEditResult Edit, IReadOnlyList<RemovedAttribute> Removed) : IOperationResult
{
    /// <summary><see cref="IOperationResult.Status"/>: the status of <see cref="Edit"/>. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => Edit.Status;

    /// <summary><see cref="IOperationResult.Code"/>: the code of <see cref="Edit"/>. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => Edit.Code;

    /// <summary>The facts of <see cref="Edit"/>. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> Facts => Edit.Facts;
}
