using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Core.Vocabulary;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MemberAction
{
    addMember,
    addTopLevelType,
    remove,
    replace,
    view
}
