using System.Text.Json.Serialization;

namespace RoslynSentinel.Engines.Core.Navigation;

/// <summary>Type row of the nested get_file_outline shape: members nest under their declaring type. Container is the dotted chain of outer types; Namespace is set only when the file's types span several namespaces.</summary>
public sealed record OutlineTypeItem(string Kind, string Name, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Container, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Namespace, int StartLine, int EndLine, int MemberCount, List<OutlineItem> Members);
