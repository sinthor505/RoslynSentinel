using System.Text.Json.Serialization;

namespace RoslynSentinel.Engines.Core.Navigation;

/// <summary>Structural outline entry returned by get_file_outline.</summary>
/// <remarks>Signature and ContextSnippet are null unless requested; null Container, Signature and ContextSnippet are omitted from the wire.</remarks>
public record OutlineItem(string Kind, string Name, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Container, int StartLine, int EndLine, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Signature = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ContextSnippet = null);
