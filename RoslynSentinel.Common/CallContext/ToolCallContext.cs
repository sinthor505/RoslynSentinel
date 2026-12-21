using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.Envelope;

namespace RoslynSentinel.Common.CallContext;

/// <summary>
/// The per-call companion of <see cref="OperationContext"/> for MCP tool calls, where the operation name is the tool
/// name. Set by the request filter through <see cref="OperationContext.Set"/>. It carries the delivery state of the call:
/// the argument snapshot, the wire shape, the last envelope and the detached payloads.
/// </summary>
public sealed class ToolCallContext : OperationContext, IDetachedPayloadSource
{
    private readonly Lock _detachedLock = new();
    private readonly List<(string Name, object Payload)> _detached = [];

    /// <summary>Creates the context for one tool call; the parameters are those of the base constructor.</summary>
    public ToolCallContext(string? agentId, string? agentType, string operationName, string? reason, long startSeq)
        : base(agentId, agentType, operationName, reason, startSeq)
    {
    }

    /// <summary>The tool-call context of the current async flow, or null when none is set or the current one is not a tool call.</summary>
    public static new ToolCallContext? Current => OperationContext.Current as ToolCallContext;

    /// <summary>Snapshot of the call's arguments without the identity keys, for rendering retry calls; null when the request had none.</summary>
    public IReadOnlyDictionary<string, System.Text.Json.JsonElement>? Arguments { get; init; }

    /// <summary>The wire shape of this call's response, set by the host; null when none was, and then the startup setting applies (see <see cref="WirePaths.Current"/>).</summary>
    public WireShapeKind? WireShape { get; init; }

    /// <summary>The last envelope serialized for this call, set by EnvelopeWire; read by the response stages of a later plan.</summary>
    public IErrorItemsEnvelope? Response { get; set; }

    /// <summary>
    /// A snapshot of the payloads detached explicitly during this call (see <see cref="Detach"/>), for code that cannot reach the result
    /// object. The marshaller reads it from <see cref="Current"/>; in mode <c>on</c> it handles them like
    /// <c>SentinelCallToolResult.Detached</c>, in <c>off</c> and <c>passthrough</c> they are dropped.
    /// </summary>
    public IReadOnlyList<(string Name, object Payload)> Detached
    {
        get
        {
            lock (_detachedLock)
            {
                return _detached.Count == 0 ? [] : _detached.ToArray();
            }
        }
    }

    /// <summary>
    /// Declares <paramref name="payload"/> (a list or a string) as stored, not inline, under <c>successData.&lt;name&gt;</c> of this
    /// call's result. Safe from concurrent continuations of the call. Throws <see cref="ArgumentException"/> for a bad name or payload
    /// or a name already detached in this call (including <c>changedFiles</c> once changed files were recorded). Use <see cref="DetachCurrent"/> where the context may be absent.
    /// </summary>
    public void Detach(string name, object payload)
    {
        DetachedPayloads.Validate(name, payload);
        lock (_detachedLock)
        {
            if (_detached.Exists(d => d.Name == name))
            {
                throw new ArgumentException($"A payload named '{name}' is already detached in this call.", nameof(name));
            }

            if (name == ChangedFile.PayloadName && ChangedFiles.Count > 0)
            {
                throw new ArgumentException($"A payload named '{name}' is already detached in this call.", nameof(name));
            }

            _detached.Add((name, payload));
        }
    }

    /// <summary>
    /// Records the changed files of an apply (see the base). Throws <see cref="ArgumentException"/> when a payload
    /// named <c>changedFiles</c> was already detached explicitly in this call.
    /// </summary>
    public override void RecordChangedFiles(IReadOnlyCollection<ChangedFile> files)
    {
        if (files.Count == 0)
        {
            return;
        }

        // The detached lock stays held across the base call so this check and Detach's ChangedFiles check are atomic with each other.
        lock (_detachedLock)
        {
            if (_detached.Exists(d => d.Name == ChangedFile.PayloadName))
            {
                throw new ArgumentException($"A payload named '{ChangedFile.PayloadName}' is already detached in this call.", nameof(files));
            }

            base.RecordChangedFiles(files);
        }
    }

    /// <summary>
    /// <see cref="Detach"/> on <see cref="Current"/>; a no-op (no validation, no throw) when no filter set a context, as when an
    /// engine or test calls the code directly.
    /// </summary>
    public static void DetachCurrent(string name, object payload) => Current?.Detach(name, payload);
}
