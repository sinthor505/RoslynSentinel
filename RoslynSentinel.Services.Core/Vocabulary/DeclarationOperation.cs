using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Core.Vocabulary;

// Operations of a declaration edit: modifier, accessibility, attribute or baseType.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DeclarationOperation
{
    modifier, accessibility, attribute, baseType
}
