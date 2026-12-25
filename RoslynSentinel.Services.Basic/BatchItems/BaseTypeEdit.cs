using RoslynSentinel.Common.Metadata;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Services.Basic.BatchItems;

/// <summary>One edit in a batch ModifyBaseType call.</summary>
public class BaseTypeEdit
{
    [BatchItemField("Path of the .cs file this edit applies to. Every item needs its own filePath.", Required = true)]
    public string FilePath { get; set; } = "";
    [BatchItemField("Name of the type whose base list changes.", Required = true)]
    public string TypeName { get; set; } = "";
    [BatchItemField("Base type or interface to add or remove.", Required = true)]
    public string BaseTypeName { get; set; } = "";
    [BatchItemField("Whether to add or remove the base type.", Required = true)]
    public AddRemoveAction Action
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
