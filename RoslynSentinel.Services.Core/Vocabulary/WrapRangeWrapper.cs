using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Core.Vocabulary;

/// <summary>
/// Which block a line range is wrapped in.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WrapRangeWrapper
{
    tryCatch,
    @using,
    region
}
