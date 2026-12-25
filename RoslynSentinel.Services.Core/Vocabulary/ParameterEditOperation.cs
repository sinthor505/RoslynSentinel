using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Core.Vocabulary;

// Which kind of parameter list a parameter edit changes: a method's or a constructor's.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ParameterEditOperation
{
    method, constructor
}
