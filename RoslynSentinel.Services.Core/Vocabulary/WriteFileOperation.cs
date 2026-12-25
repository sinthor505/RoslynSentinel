using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Core.Vocabulary;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WriteFileOperation
{
    CreateFile, ReplaceFile,
    // Aliases of CreateFile / ReplaceFile: models that look for a plain "Create" or "Replace" on WriteFile get the same behavior.
    Create, Replace
}
