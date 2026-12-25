using System.Text.Json.Serialization;

namespace RoslynSentinel.Engines.Core.Vocabulary;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NamedArgumentsScope
{
    /// <summary>Every project in the loaded solution.</summary>
    solution,

    /// <summary>One project, selected by scopeName.</summary>
    project,

    /// <summary>One file, selected by scopeName.</summary>
    file
}
