using RoslynSentinel.Common.Metadata;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Services.Basic.BatchItems;

/// <summary>One edit in a batch ModifyModifier call.</summary>
public class ModifierEdit
{
    // Wire type is string, not FilePathWrapper -> see comment on HandlerExtractTarget.FilePath above.
    [BatchItemField("Path of the .cs file this edit applies to. Every item needs its own filePath.", Required = true)]
    public string FilePath { get; set; } = "";
    [BatchItemField("Name of the member to modify.", Required = true)]
    public string TargetName { get; set; } = "";
    // The enums stay non-nullable so the emitted item schema offers no null; HasModifier/HasAction tell an omitted field
    // from the enum's first value, which the batch refuses instead of applying silently.
    private NonAccessibilityModifier? _modifier;
    private AddRemoveAction? _action;

    [BatchItemField("Non-accessibility modifier to add or remove.", Required = true)]
    public NonAccessibilityModifier Modifier
    {
        get => _modifier.GetValueOrDefault();
        set => _modifier = value;
    }
    [BatchItemField("Whether to add or remove the modifier.", Required = true)]
    public AddRemoveAction Action
    {
        get => _action.GetValueOrDefault();
        set => _action = value;
    }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasModifier => _modifier.HasValue;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasAction => _action.HasValue;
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
