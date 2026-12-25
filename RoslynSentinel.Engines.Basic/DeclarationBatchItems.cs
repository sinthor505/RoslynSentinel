using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Engines.Basic;

// One entry of an AttributeEditEngine batch, already grouped by file. Index is the entry's position in the caller's
// batchEdits, so a failure can name it.
public sealed record ModifierBatchItem(
    int Index, string TargetName, string Modifier, AddRemoveAction Action,
    string? ContextSnippet = null, string? LineBefore = null, string? LineAfter = null);

public sealed record AttributeBatchItem(
    int Index, string TargetName, string ExistingAttribute, AttributeModifyAction Action, string? NewAttribute = null,
    string? ContextSnippet = null, string? LineBefore = null, string? LineAfter = null);

public sealed record BaseTypeBatchItem(
    int Index, string TypeName, string BaseTypeName, AddRemoveAction Action,
    string? ContextSnippet = null, string? LineBefore = null, string? LineAfter = null);
