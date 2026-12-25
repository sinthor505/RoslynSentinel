using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Core.Vocabulary;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DocAction
{
    read, write, append, list, trailers, validate, close
}
