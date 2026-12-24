using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Basic.WorkspaceManagement;

/// <summary>The situation a <see cref="DriftHint"/> reports.</summary>
public enum DriftHintKey
{
    /// <summary>The files listed for external drift can be read back.</summary>
    ListFiles,

    /// <summary>Every listed file can be removed from the drift list at once.</summary>
    AcknowledgeAll,

    /// <summary>A build result may not reflect files that changed outside this server.</summary>
    BuildMayBeStale,
}

/// <summary>An engine fact about external file drift.</summary>
/// <param name="Key">The situation.</param>
public sealed record DriftHint(DriftHintKey Key) : IEngineHint;
