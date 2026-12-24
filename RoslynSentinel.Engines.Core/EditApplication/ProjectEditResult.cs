using System.Text.Json.Serialization;
using RoslynSentinel.Common;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.EditApplication;

/// <summary>
/// Result of a project- or folder-level edit (create project, split project, namespace-folder preview).
/// Carries no single-file text: those operations describe their changes through the outcome and message.
/// Single-file edits are described by <see cref="DocumentEditResult"/> instead.
/// </summary>
public sealed record ProjectEditResult : IOperationResult
{
    public required EditOutcome Outcome
    {
        get; init;
    }

    public FilePathWrapper? FilePath
    {
        get; init;
    }

    public string? Message
    {
        get; init;
    }

    /// <summary>Typed facts a layer above turns into hints; not serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<RoslynSentinel.Common.EngineHints.IEngineHint> Facts { get; init; } = [];

    /// <summary><see cref="IOperationResult.Status"/>: the canonical status of <see cref="Outcome"/>. Not serialized.</summary>
    [JsonIgnore]
    public ResultStatus Status => Outcome.ToResultStatus();

    /// <summary><see cref="IOperationResult.IsError"/>: computed from <see cref="Status"/> so it cannot disagree with <see cref="Outcome"/>. Not serialized.</summary>
    [JsonIgnore]
    public bool IsError => Status.IsErrorStatus();

    /// <summary><see cref="Code"/>: the <see cref="FailureCode"/> for <see cref="Outcome"/>; null when not an error. Not serialized.</summary>
    [JsonIgnore]
    public string? Code => Outcome.ToErrorCode();

    private static readonly System.Text.Json.JsonSerializerOptions _jsonOptions = new System.Text.Json.JsonSerializerOptions()
    {
        WriteIndented = true
    };

    public string ToJsonSummary()
    {
        return System.Text.Json.JsonSerializer.Serialize(this, _jsonOptions);
    }
}
