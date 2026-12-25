using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Core.Vocabulary;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SolutionItemsKind
{
    projects, files, dependencies, solutionItems,
    /// <summary>Aggregates projects, solutionItems, and every project's files and dependencies in one call. Ignores projectName.</summary>
    all
}
