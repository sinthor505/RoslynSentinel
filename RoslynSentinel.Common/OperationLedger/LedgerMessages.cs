using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Common.OperationLedger;

/// <summary>
/// Ready-to-run ExternalFileDrift calls (operations LedgerList, LedgerFix, LedgerRelease) that resolve an open scoped
/// operation ledger. Built through <see cref="ToolCallHint"/> so the operation and parameter names are checked against
/// the tool catalog (ToolHintRatchetTests).
/// </summary>
public static class LedgerMessages
{
    public static string ListCall() => ToolCallHint.Call("ExternalFileDrift", ("operation", "LedgerList"));

    public static string FixCall(string entryId) => ToolCallHint.Call("ExternalFileDrift", ("operation", "LedgerFix"), ("entryIds", entryId));

    public static string ReleaseCall() => ToolCallHint.Call("ExternalFileDrift", ("operation", "LedgerRelease"));
}
