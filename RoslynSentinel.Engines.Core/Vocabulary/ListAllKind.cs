using System.Text.Json.Serialization;

namespace RoslynSentinel.Engines.Core.Vocabulary;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ListAllKind
{
    all, @namespace, @class, @interface, method, property, @struct, record, @enum,
    [JsonStringEnumMemberName("enum member")] enumMember,
    constructor, field, @event, indexer, @operator, conversion, destructor, @delegate,
}
