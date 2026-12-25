using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Core.Vocabulary;

// Added by AddTopLevelType (expected - used for diagnostics)
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InsertionMemberKind
{
    field, constructor, destructor, property, @event, method, nestedtype
}
