using System.Text.Json.Serialization;

using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>The file-scope result of MoveAllTypesToFiles: the change plus a short preview of every file it writes.</summary>
public sealed record MoveAllTypesPreview : IHasFacts
{
    /// <summary>The id of the applied change; null for a dry run.</summary>
    public string? ChangeId { get; init; }

    /// <summary>True when nothing was written.</summary>
    public bool DryRun { get; init; }

    /// <summary>The diff, when the caller asked for it.</summary>
    public string? Diff { get; init; }

    /// <summary>What the change does.</summary>
    public required string Description { get; init; }

    /// <summary>Names of the files the change writes.</summary>
    public required IReadOnlyList<string> AffectedFiles { get; init; }

    /// <summary>A short preview of each written file, keyed by file name.</summary>
    public required IReadOnlyDictionary<string, string> ContentPreviews { get; init; }

    /// <summary>Facts the next step is rendered from. Not serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}
