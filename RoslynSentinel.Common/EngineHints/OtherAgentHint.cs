using RoslynSentinel.Common.OperationLedger;

namespace RoslynSentinel.Common.EngineHints;

/// <summary>What the other agent named by an <see cref="OtherAgentHint"/> is to the refused call.</summary>
public enum OtherAgentHintKey
{
    /// <summary>No role; not used by a fact.</summary>
    None = 0,

    /// <summary>The agent that wrote a file the call targets, or wrote while the call was running.</summary>
    FileWriter,

    /// <summary>The holder of the cross-process write lock.</summary>
    WriteLockHolder,

    /// <summary>The agent that opened the open scoped operation ledger.</summary>
    LedgerOpener,

    /// <summary>The holder of the in-process edge-gate lease.</summary>
    EdgeGateHolder
}

/// <summary>
/// Names the other agent behind a refused write. A part that is not known is null. <paramref name="Tool"/> is the recorded
/// name of the tool that agent called (data, not advice); <paramref name="UtcTime"/> is when it wrote, took the lock or opened
/// the ledger; <paramref name="Path"/> is the file it wrote, set only when one file is known.
/// </summary>
public sealed record OtherAgentHint(
    OtherAgentHintKey Key,
    string? AgentId,
    string? AgentType = null,
    string? Tool = null,
    DateTime? UtcTime = null,
    string? Reason = null,
    string? Path = null) : IEngineHint
{
    /// <summary>The <see cref="OtherAgentHintKey.FileWriter"/> fact of one edit attribution ledger entry.</summary>
    public static OtherAgentHint FromWrite(EditAttribution write, string? path) =>
        new(OtherAgentHintKey.FileWriter, write.AgentId, write.AgentType, write.Tool, write.UtcTime, write.Reason, path);
}
