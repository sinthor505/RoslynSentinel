using RoslynSentinel.Common.Metadata;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Services.Basic.BatchItems;

/// <summary>One edit in a batch ModifyAttribute call.</summary>
public class AttributeEdit
{
    // Wire type is string, not FilePathWrapper -> see comment on HandlerExtractTarget.FilePath above.
    [BatchItemField("Path of the .cs file this edit applies to. Every item needs its own filePath.", Required = true)]
    public string FilePath { get; set; } = "";
    [BatchItemField("Name of the type or member that carries the attribute.", Required = true)]
    public string TargetName { get; set; } = "";
    [BatchItemField("Existing attribute to modify, by name. Alias: attribute.")]
    public string ExistingAttribute { get; set; } = "";
    /// <summary>Alias for <see cref="ExistingAttribute"/> (supply one or the other; both with different values is rejected). The attribute to add/replace/remove.</summary>
    [BatchItemField("Alias for existingAttribute: the attribute to add, replace or remove.")]
    public string? Attribute
    {
        get; set;
    }
    [BatchItemField("Whether to add, replace or remove the attribute.", Required = true)]
    public AttributeModifyAction Action
    {
        get; set;
    }
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: required for Action=replace, unused for add/remove ->
    // same rule as ModifyAttribute's own newAttribute parameter.
    [BatchItemField("Required when action is replace.")]
    public string? NewAttribute
    {
        get; set;
    }
    [BatchItemField("Optional verbatim source line used to disambiguate the target.")]
    public string? ContextSnippet
    {
        get; set;
    }
    [BatchItemField("Optional line immediately before the target, for disambiguation.")]
    public string? LineBefore
    {
        get; set;
    }
    [BatchItemField("Optional line immediately after the target, for disambiguation.")]
    public string? LineAfter
    {
        get; set;
    }
}
