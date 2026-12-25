using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Core.Vocabulary;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NewTypeKind
{
    @class, record, @interface, @enum, @struct, staticClass
}
