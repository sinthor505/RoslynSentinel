using System.Collections.Generic;
using System.Globalization;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="OtherAgentHint"/> into a sentence naming the other agent; it states facts and suggests no call.</summary>
public sealed class OtherAgentHintRenderer : FactRenderer<OtherAgentHint>
{
    /// <summary>One sample per key.</summary>
    protected override IReadOnlyList<OtherAgentHint> SampleFacts =>
    [
        new OtherAgentHint(OtherAgentHintKey.FileWriter, "agent-1", "implementer", "SampleTool", new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc), "sample", "Sample.cs"),
        new OtherAgentHint(OtherAgentHintKey.WriteLockHolder, "agent-1"),
        new OtherAgentHint(OtherAgentHintKey.LedgerOpener, "agent-1"),
        new OtherAgentHint(OtherAgentHintKey.EdgeGateHolder, "agent-1"),
    ];

    /// <summary>Renders one caveat; the file is named without its directory.</summary>
    /// <param name="fact">The other-agent fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(OtherAgentHint fact, RenderContext context)
    {
        var subject = fact.Key switch
        {
            OtherAgentHintKey.FileWriter => fact.Path is null ? "Another agent's write" : $"Another agent's write of {System.IO.Path.GetFileName(fact.Path)}",
            OtherAgentHintKey.WriteLockHolder => "Write lock holder",
            OtherAgentHintKey.LedgerOpener => "Scoped operation ledger opener",
            OtherAgentHintKey.EdgeGateHolder => "Edge-gate lease holder",
            _ => null,
        };
        if (subject is null)
        {
            return [];
        }

        var who = fact.AgentId is null ? "an unidentified agent" : $"agent '{fact.AgentId}'";
        var type = string.IsNullOrEmpty(fact.AgentType) ? string.Empty : $" ({fact.AgentType})";
        var tool = string.IsNullOrEmpty(fact.Tool) ? string.Empty : $" via {fact.Tool}";
        var time = fact.UtcTime is { } utc ? $" at {utc.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}Z" : string.Empty;
        var reason = string.IsNullOrEmpty(fact.Reason) ? string.Empty : $", reason \"{fact.Reason}\"";
        return [new ResponseHint(ResponseHintKind.Caveat, $"{subject}: {who}{type}{tool}{time}{reason}.")];
    }
}
