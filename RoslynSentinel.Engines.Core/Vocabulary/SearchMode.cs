using System.Text.Json.Serialization;

namespace RoslynSentinel.Engines.Core.Vocabulary;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SearchMode
{
    text, symbol, references, callers, implementations, attribute, all, @namespace, @class, @interface, method, property, @struct, record, @enum,
    [JsonStringEnumMemberName("enum member")] enumMember,
    constructor, field,
}
