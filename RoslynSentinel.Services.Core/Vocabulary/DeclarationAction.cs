using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Core.Vocabulary;

// The action of a declaration edit: add/remove for modifier, attribute and baseType; replace for attribute only.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DeclarationAction
{
    add, remove, replace
}
