using System.Diagnostics;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.Utilities;

namespace RoslynSentinel.Server.Advanced.Response;

/// <summary>
/// The values one call's stamp stages record for the emit stage to write into the response text: the halt state, the
/// stale-workspace state and the server values. One per call, kept in the request context's items.
/// </summary>
public sealed class ResponseTransport
{
    private const string ItemsKey = "RoslynSentinel.ResponseTransport";

    /// <summary>The halt to stamp; null stamps nothing.</summary>
    public HaltInfo? Halt
    {
        get; set;
    }

    /// <summary>The stale-workspace reason; the stale stamp is written only with <see cref="StaleRecovery"/> set too.</summary>
    public string? StaleReason
    {
        get; set;
    }

    /// <summary>The stale-workspace recovery text.</summary>
    public string? StaleRecovery
    {
        get; set;
    }

    /// <summary>True when the server values below are to be appended to a JSON object body.</summary>
    public bool StampServerValues
    {
        get; set;
    }

    /// <summary>The workspace version to append; null omits it.</summary>
    public int? WorkspaceVersion
    {
        get; set;
    }

    /// <summary>The server binary staleness flag to append; null omits it.</summary>
    public bool? IsServerBinaryStale
    {
        get; set;
    }

    /// <summary>Takes the one-shot launch warning; called only for a stampable body.</summary>
    public Func<string?>? TakeLaunchWarning
    {
        get; set;
    }

    /// <summary>The transport of the call owning <paramref name="items"/>, created on first use.</summary>
    public static ResponseTransport From(IDictionary<string, object?> items)
    {
        if (items.TryGetValue(ItemsKey, out var value) && value is ResponseTransport existing)
        {
            return existing;
        }

        var created = new ResponseTransport();
        items[ItemsKey] = created;
        return created;
    }

    /// <summary>
    /// Writes the recorded values into <paramref name="result"/>: stale first, then halt (each inserts at the front, so
    /// halt ends up first), then the server values at the end. A failed write is logged and the others still run.
    /// </summary>
    public void Apply(CallToolResult result)
    {
        if (StaleReason is not null && StaleRecovery is not null)
        {
            try
            {
                WorkspaceStaleStamp.Stamp(result, StaleReason, StaleRecovery);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Workspace stale stamp failed: {ex}");
            }
        }

        if (Halt is not null)
        {
            try
            {
                HaltStamp.Stamp(result, Halt);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Halt stamp failed: {ex}");
            }
        }

        if (StampServerValues)
        {
            try
            {
                var block = result.Content.OfType<TextContentBlock>().FirstInOrderOrDefault();
                if (block is not null && TransportStamp.CanStamp(block.Text))
                {
                    block.Text = TransportStamp.Append(
                        block.Text, WorkspaceVersion, IsServerBinaryStale, TakeLaunchWarning?.Invoke());
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Transport stamp failed: {ex}");
            }
        }
    }
}
