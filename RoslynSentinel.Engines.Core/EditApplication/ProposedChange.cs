using System.Text.Json.Serialization;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.EditApplication;

/// <summary>
/// The change an engine proposes and has not written. <see cref="EditOutcome.AlreadyInTargetState"/> with an empty
/// <see cref="Changes"/> set means there was nothing to change.
/// </summary>
public record ProposedChange : IOperationSuccess
{
    public required EditOutcome Outcome { get; init; }

    public required DocumentChangeSet Changes { get; init; }

    [JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}
