using System;
using System.Collections.Generic;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Core.Workspace;

// Wraps an IScopedOperationLedger with the single-agent opener check: records which agent opened the ledger and reports a conflict for writes from any other agent while it is open.
internal sealed class OpenerTrackingLedger : IScopedOperationLedger
{
    private readonly IScopedOperationLedger _inner;
    private readonly ILogger _logger;

    // Who opened the open scoped operation ledger, for the SingleAgent opener check; only meaningful while `_inner.OpenOperationName` is not null.
    private string? _ledgerOpenerAgentId;
    private string? _ledgerOpenerAgentType;
    private string? _ledgerOpenerTool;

    public OpenerTrackingLedger(IScopedOperationLedger inner, ILogger logger)
    {
        _inner = inner;
        _logger = logger;
    }

    // Single-agent opener check: while a ledger is open, only the agent that opened it may write.
    public string? OpenerConflict()
    {
        try
        {
            if (AgentOperatingModeOptions.Effective != AgentOperatingMode.SingleAgent)
            {
                return null;
            }

            if (_inner.OpenOperationName is null)
            {
                return null;
            }

            var ctx = OperationContext.Current;
            if (_ledgerOpenerAgentId is null || ctx?.AgentId is null)
            {
                return null;
            }

            if (string.Equals(_ledgerOpenerAgentId, ctx.AgentId, StringComparison.Ordinal))
            {
                return null;
            }

            var openerType = string.IsNullOrEmpty(_ledgerOpenerAgentType) ? string.Empty : $" ({_ledgerOpenerAgentType})";
            return $"The scoped operation ledger for '{_inner.OpenOperationName}' was opened by agent '{_ledgerOpenerAgentId}'" + openerType + $" via {_ledgerOpenerTool ?? "an unknown tool"}; only that agent may write until it resolves the unresolved call sites. Wait for it, or if you must edit now, stop and report to your dispatcher with a line starting MULTI-AGENT: and the opener named above.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Scoped ledger opener check failed; allowing the write");
            return null;
        }
    }

    public bool TryOpen(string operationName, IReadOnlyList<LedgerEntryBase> entries, out string? rejectionReason, string? openingChangeId = null)
    {
        if (AgentOperatingModeOptions.Effective == AgentOperatingMode.MultiAgent)
        {
            rejectionReason = "Multi-step edits through a scoped operation ledger are refused in MultiAgent mode, because another agent could be editing the same files. Resolve the unresolved call sites in one step, or restart the server with --operating-mode=single-agent.";
            return false;
        }

        var opened = _inner.TryOpen(operationName, entries, out rejectionReason, openingChangeId);
        if (opened)
        {
            var ctx = OperationContext.Current;
            _ledgerOpenerAgentId = ctx?.AgentId;
            _ledgerOpenerAgentType = ctx?.AgentType;
            _ledgerOpenerTool = ctx?.OperationName;
        }

        return opened;
    }

    public bool IsBlocked(FilePathWrapper filePath, out string? blockReason) => _inner.IsBlocked(filePath, out blockReason);
    public void RecordFix(IReadOnlyList<string> entryIds, string changeId) => _inner.RecordFix(entryIds, changeId);
    public void RecordUndo(string changeId) => _inner.RecordUndo(changeId);
    public bool TryRelease() => _inner.TryRelease();
    public IReadOnlyList<LedgerEntryBase> GetOpenEntries() => _inner.GetOpenEntries();
    public string? OpenOperationName => _inner.OpenOperationName;
    public string? OpeningChangeId => _inner.OpeningChangeId;
    public int ForceRelease() => _inner.ForceRelease();
}
