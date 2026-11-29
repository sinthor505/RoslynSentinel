using RoslynSentinel.Impl.Core.Hints;

namespace RoslynSentinel.Impl.Core.Hints;

/// <summary>One parameter of a tool's input schema, as read by <see cref="ToolSignatureCatalog"/>.</summary>
public sealed record ToolParameterSpec(string Name, bool Required, string JsonType, IReadOnlyList<string>? EnumValues);
