using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Data;

namespace RoslynSentinel.Common.CallContext;

/// <summary>
/// Neutral ambient context of the current operation: the agent and session identity, the operation name and id,
/// and the write-gate and edit-effect state. It is read by Git, the engines, the services and Common, so it does
/// not depend on the server. <see cref="Current"/> is null when no host set one (engines, tests, other hosts).
/// The reference flows into awaits and <c>Task.Run</c> children, so a mutation such as <see cref="MarkGatePassed"/>
/// made deep in an operation is visible to later code in that operation without a slot assignment having to flow
/// back up. The MCP tool-call companion that derives from this class is ToolCallContext, which carries the delivery members.
/// </summary>
public class OperationContext
{
    private static readonly AsyncLocal<OperationContext?> Slot = new();

    private int _gatePassed;

    private int _hasEditEffectFact;

    private string? _missingTargetKind;

    // Edit effects recorded by this call's operations. Pending until the write chokepoint commits them with the write; committed ones
    // wait here (with the index that holds them) until the blob writer stamps them with the blob's change id.
    private readonly Lock _effectsLock = new();
    private readonly List<EditEffect> _pendingEffects = [];
    private readonly List<(EditEffectIndex Index, EditEffect Effect)> _committedUnstamped = [];

    private readonly Lock _changedFilesLock = new();
    private readonly List<ChangedFile> _changedFiles = [];

    /// <summary>Creates the context for one tool call.</summary>
    public OperationContext(string? agentId, string? agentType, string operationName, string? reason, long startSeq)
    {
        AgentId = agentId;
        AgentType = agentType;
        OperationName = operationName;
        Reason = reason;
        StartSeq = startSeq;
    }

    /// <summary>The context of the current tool call on this async flow, or null when no filter set one.</summary>
    public static OperationContext? Current => Slot.Value;

    /// <summary>Stores the context for the current async flow; null clears it.</summary>
    public static void Set(OperationContext? context) => Slot.Value = context;

    /// <summary>Agent id from the request, or null when the host does not supply one.</summary>
    public string? AgentId { get; }

    /// <summary>Agent type from the request, or null when the host does not supply one.</summary>
    public string? AgentType { get; }

    /// <summary>Name of the MCP tool being called.</summary>
    public string OperationName { get; }

    /// <summary>The caller's stated reason for the call, or null.</summary>
    public string? Reason { get; }

    /// <summary>Sequence number at call start.</summary>
    public long StartSeq { get; }

    /// <summary>
    /// The call id the response echoes as <c>toolCall.toolCallId</c>, once the echo filter has assigned it (see <see cref="AssignOperationId"/>);
    /// null before that, when the echo is switched off, or when the host runs no echo filter. Random (48 bits of a v4 GUID), so unique across
    /// calls and across server instances sharing a working tree.
    /// </summary>
    public string? OperationId { get; private set; }

    /// <summary>Records the call id the echo filter generated for this call; the first assignment wins.</summary>
    public void AssignOperationId(string operationId) => OperationId ??= operationId;

    /// <summary>Host session id from the request, or null when the host does not supply one.</summary>
    public string? SessionId { get; init; }

    /// <summary>The call's filePath argument, for the not-found notes (NotFoundEvidence); null when the tool has none.</summary>
    public string? TargetFilePath { get; init; }

    /// <summary>The name or snippet the call looks for in TargetFilePath, for the not-found notes; null for tools with no mapped term.</summary>
    public string? MissingTerm { get; init; }

    /// <summary>The type the call asks about, when its arguments determine one, so the edit effect note (<see cref="EditEffectEvidence"/>) skips effects on other types' members; null otherwise.</summary>
    public string? QueriedType { get; init; }

    /// <summary>Solution root at call start, for the not-found notes; null when no solution is loaded.</summary>
    public string? SolutionRoot { get; init; }

    /// <summary>
    /// Whether the workspace was current at call start: true = no reload failure was recorded, false = a reload failure is recorded (the
    /// workspace may not match disk), null = unknown (engines, tests, other hosts, or a manager that does not report it). Read by the
    /// file-not-found text to decide whether "the solution has no such file" is a settled fact. Side channel only; never serialized.
    /// </summary>
    public bool? WorkspaceCurrent { get; init; }

    /// <summary>
    /// The server's edit effect index, for the effect note on a not-found error (<see cref="EditEffectEvidence"/>). Set by the agent identity
    /// filter only for calls with a mapped term; null otherwise, and for engines, tests and other hosts. Carried here because the two readers
    /// (the result marshaller and the failure handler) are static and have no service access.
    /// </summary>
    public EditEffectIndex? EditEffects { get; init; }

    /// <summary>Reads the current in-memory solution when called, so the effect note can say where a renamed symbol is declared now; null when none was supplied. Called only on a not-found error.</summary>
    public Func<Microsoft.CodeAnalysis.Solution?>? CurrentSolution { get; init; }

    /// <summary>True once the write gate has passed for this call.</summary>
    public bool GatePassed => Volatile.Read(ref _gatePassed) != 0;

    /// <summary>The paths the write gate left out of its candidate solution; null when none or the gate has not passed.</summary>
    public IReadOnlyCollection<FilePathWrapper>? GateRemovePaths { get; private set; }

    /// <summary>
    /// Marks the write gate as passed for this call. Visible to every continuation that holds this instance.
    /// <paramref name="removePaths"/> are the paths the gate left out of its candidate solution, so a re-validation can do the same.
    /// </summary>
    public void MarkGatePassed(IReadOnlyCollection<FilePathWrapper>? removePaths = null)
    {
        GateRemovePaths = removePaths;
        Volatile.Write(ref _gatePassed, 1);
    }

    /// <summary>When the chokepoint last wrote files in this call, taken inside the write lock; null until then. Names the operation blob, so blob order follows write order rather than the order the blobs were written.</summary>
    public DateTime? LastWriteUtc { get; private set; }

    /// <summary>Records the time of a chokepoint write for this call.</summary>
    public void MarkWritten(DateTime utc)
    {
        LastWriteUtc = utc;
    }

    /// <summary>
    /// The kind of target (for example "document" or "method") that a not-found error in this call named, recorded by
    /// <c>ToolErrorMapper.ToResultError</c> and read by the error-policy filter after the call returns. Side channel
    /// only: never serialized, never on the wire.
    /// </summary>
    public string? MissingTargetKind => Volatile.Read(ref _missingTargetKind);

    /// <summary>Records the missing-target kind for this call; null or whitespace is ignored, and the last write wins.</summary>
    public void RecordMissingTarget(string? kind)
    {
        if (string.IsNullOrWhiteSpace(kind))
            return;
        Volatile.Write(ref _missingTargetKind, kind);
    }

    /// <summary>
    /// True when NotFoundEvidence has attached an EditEffect finding to this call's not-found error (an earlier in-session rename, move,
    /// removal or delete explains the miss). The error-policy filter then appends nothing, because a "the task named it, stop" rule is
    /// wrong when the target was changed this session. Settable by the not-found evidence code; side channel only, never serialized.
    /// </summary>
    public bool HasEditEffectFact
    {
        get => Volatile.Read(ref _hasEditEffectFact) != 0; set => Volatile.Write(ref _hasEditEffectFact, value ? 1 : 0);
    }

    /// <summary>
    /// Records that this call's operation did something to a symbol or file. The effect stays pending until the write chokepoint
    /// commits it with the write (a refused, failed or rolled-back write drops it). Stamps the call id, tool, session, agent, server
    /// instance and time itself. Emitters call this as <c>ToolCallContext.Current?.RecordEffect(...)</c>, so with no context
    /// (engines, tests, other hosts) nothing is recorded. Safe from concurrent continuations of the call.
    /// </summary>
    public void RecordEffect(EditEffectKind kind, string symbolDisplay, string? symbolDocId, string simpleName, string? newName, string? newContainer, string? newFilePath)
    {
        var effect = new EditEffect(
            kind, symbolDisplay, symbolDocId, simpleName, newName, newContainer, newFilePath,
            OperationId, OperationName, ChangeId: null, SessionId, ServerInstanceIdentity.Id, AgentId, DateTime.UtcNow);
        lock (_effectsLock)
        {
            _pendingEffects.Add(effect);
        }
    }

    /// <summary>Returns the effects recorded and not yet committed or dropped, oldest first, and clears them.</summary>
    public IReadOnlyList<EditEffect> TakePendingEffects()
    {
        lock (_effectsLock)
        {
            if (_pendingEffects.Count == 0)
            {
                return [];
            }

            var taken = _pendingEffects.ToArray();
            _pendingEffects.Clear();
            return taken;
        }
    }

    /// <summary>
    /// Called by the write chokepoint, inside the write lock, once a write stands: appends the pending effects to
    /// <paramref name="index"/> and keeps them here until <see cref="StampCommittedEffects"/> gives them the blob's change id.
    /// Returns how many were committed. Pending effects are cleared either way.
    /// </summary>
    public int CommitPendingEffects(EditEffectIndex index)
    {
        var taken = TakePendingEffects();
        if (taken.Count == 0)
        {
            return 0;
        }

        index.Append(taken);
        lock (_effectsLock)
        {
            foreach (var effect in taken)
            {
                _committedUnstamped.Add((index, effect));
            }
        }

        return taken.Count;
    }

    /// <summary>
    /// Called by the operation blob writer: gives the effects committed since the last blob this change id, replaces them in their
    /// index by the stamped copies, and returns the stamped copies for the blob. Empty when this call committed none.
    /// </summary>
    public IReadOnlyList<EditEffect> StampCommittedEffects(string changeId)
    {
        List<(EditEffectIndex Index, EditEffect Effect)> batch;
        lock (_effectsLock)
        {
            if (_committedUnstamped.Count == 0)
            {
                return [];
            }

            batch = [.. _committedUnstamped];
            _committedUnstamped.Clear();
        }

        var stamped = new List<EditEffect>(batch.Count);
        foreach (var group in batch.GroupBy(b => b.Index))
        {
            stamped.AddRange(group.Key.AssignChangeId([.. group.Select(b => b.Effect)], changeId));
        }

        return stamped;
    }

    /// <summary>
    /// A snapshot of the changed-file rows recorded in this call (see <see cref="RecordChangedFiles"/>); empty when none were recorded.
    /// </summary>
    public IReadOnlyList<ChangedFile> ChangedFiles
    {
        get
        {
            lock (_changedFilesLock)
            {
                return _changedFiles.Count == 0 ? [] : _changedFiles.ToArray();
            }
        }
    }

    /// <summary>
    /// Records the changed files of an apply, appended across batches of the same call. The result marshaller delivers them as
    /// <c>successData.changedFiles</c>. An empty collection records nothing. ToolCallContext overrides this to refuse after an
    /// explicit detach of that name.
    /// </summary>
    public virtual void RecordChangedFiles(IReadOnlyCollection<ChangedFile> files)
    {
        if (files.Count == 0)
        {
            return;
        }

        lock (_changedFilesLock)
        {
            _changedFiles.AddRange(files);
        }
    }
}
