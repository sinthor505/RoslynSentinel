using RoslynSentinel.Common.OperationLedger;

namespace RoslynSentinel.Engines.Core.Workspace;

// DTO-EXEMPT: behavioural state holder (owns the attribution ledger and effect index), not a data carrier.
/// <summary>
/// Holds the edit attribution ledger and the edit effect index of one workspace manager. It holds no guard logic:
/// the guard methods stay in <c>PersistentWorkspaceManager</c> until P7.
/// </summary>
internal sealed class EditAttributionState : IEditAttributionState
{
    /// <summary>The single live attribution ledger of this state.</summary>
    public EditAttributionLedger EditAttributions { get; private set; } = new();

    /// <summary>The single live edit effect index of this state.</summary>
    public EditEffectIndex EditEffects { get; } = new();

    // Replaces the ledger so a test can make recording throw (same shape as PersistentWorkspaceManager.SetTestEditAttributionLedger).
    internal void SetLedger(EditAttributionLedger ledger)
    {
        EditAttributions = ledger;
    }
}
