using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Core.Vocabulary;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FindUsagesSearchKind
{
    implementorsOf, attributeUsages, objectCreations, extensionsFor, typesWithAttribute, methodsByReturnType
}
