using NUnit.Framework;

using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests.Common;

// EditAttributionState contract: SetLedger replaces the attribution ledger, and both provider interfaces read the live
// instances through the state. A replaced ledger is seen through IEditAttributionLedgerProvider, while the edit effect
// index stays the same instance.
[TestFixture]
public class EditAttributionStateTests
{
    [Test]
    public void SetLedger_ReplacesLedgerSeenThroughInterface()
    {
        var state = new EditAttributionState();
        IEditAttributionLedgerProvider ledgerProvider = state;
        IEditEffectIndexProvider effectProvider = state;
        var effectsBefore = effectProvider.EditEffects;

        var replacement = new EditAttributionLedger();
        state.SetLedger(replacement);

        Assert.That(ledgerProvider.EditAttributions, Is.SameAs(replacement));
        Assert.That(effectProvider.EditEffects, Is.SameAs(effectsBefore));
    }
}
