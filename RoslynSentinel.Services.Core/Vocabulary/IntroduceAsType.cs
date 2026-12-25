using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Core.Vocabulary;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IntroduceAsType
{
    @localVariable, @field, parameter, @constant
}
