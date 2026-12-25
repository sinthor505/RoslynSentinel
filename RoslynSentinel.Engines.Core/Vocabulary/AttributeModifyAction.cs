using System.Text.Json.Serialization;

namespace RoslynSentinel.Engines.Core.Vocabulary;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AttributeModifyAction
{
    add, replace, remove
}
