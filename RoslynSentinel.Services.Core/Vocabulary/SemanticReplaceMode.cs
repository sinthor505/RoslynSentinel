using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Core.Vocabulary;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SemanticReplaceMode
{
    /// <summary>List the sites (before/after text) without writing anything.</summary>
    preview,

    /// <summary>Apply the changes to the source files.</summary>
    apply
}
