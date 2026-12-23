using NUnit.Framework;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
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

    [Test]
    public void FindForeignWritesSince_ReturnsOnlyOtherAgentsAfterStartSeq()
    {
        var state = new EditAttributionState();
        var agentA = new OperationContext("agent-a", null, "Member", null, 0);
        var agentB = new OperationContext("agent-b", null, "Member", null, 0);
        var anonymous = new OperationContext(null, null, "Member", null, 0);
        state.EditAttributions.Append("own.cs", agentA, EditAttributionOp.Write, "h1");
        state.EditAttributions.Append("foreign-early.cs", agentB, EditAttributionOp.Write, "h2");
        var startSeq = state.EditAttributions.CurrentSeq;
        state.EditAttributions.Append("foreign-late.cs", agentB, EditAttributionOp.Write, "h3");
        state.EditAttributions.Append("anonymous.cs", anonymous, EditAttributionOp.Write, "h4");
        state.EditAttributions.Append("foreign-late-second.cs", agentB, EditAttributionOp.Create, "h5");

        var hits = state.FindForeignWritesSince(
            ["foreign-late-second.cs", "own.cs", "foreign-early.cs", "unknown.cs", "anonymous.cs", "foreign-late.cs"],
            "agent-a",
            startSeq);

        Assert.That(hits.Select(h => h.Path), Is.EqualTo(new[] { "foreign-late-second.cs", "foreign-late.cs" }));
        Assert.That(hits.Select(h => h.Writer.AgentId), Is.All.EqualTo("agent-b"));
        Assert.That(hits[0].Writer.Op, Is.EqualTo(EditAttributionOp.Create));
        Assert.That(state.FindForeignWritesSince(["foreign-late.cs"], "agent-b", startSeq), Is.Empty);
    }

    [Test]
    public void RecordAttributions_SkipsNoOpAndLabelsCreateWriteDelete()
    {
        var state = new EditAttributionState();
        var context = new OperationContext("agent-a", null, "Member", null, 0);
        var write = new DiskWriteResult();
        write.Succeeded.AddRange(["new.cs", "existing.cs", "gone.cs", "noop.cs"]);
        write.NoOp.Add("noop.cs");
        var preImages = new Dictionary<string, string?>
        {
            ["new.cs"] = null,
            ["existing.cs"] = "old text",
            ["gone.cs"] = "old text",
            ["noop.cs"] = "same text",
        };

        state.RecordAttributions(write, [(FilePathWrapper)"gone.cs"], preImages, context, path => "hash:" + path);

        var created = state.EditAttributions.GetHistory("new.cs");
        var written = state.EditAttributions.GetHistory("existing.cs");
        var deleted = state.EditAttributions.GetHistory("gone.cs");
        Assert.That(created.Select(e => (e.Op, e.HashAfter)), Is.EqualTo(new[] { (EditAttributionOp.Create, (string?)"hash:new.cs") }));
        Assert.That(written.Select(e => (e.Op, e.HashAfter)), Is.EqualTo(new[] { (EditAttributionOp.Write, (string?)"hash:existing.cs") }));
        Assert.That(deleted.Select(e => (e.Op, e.HashAfter)), Is.EqualTo(new[] { (EditAttributionOp.Delete, (string?)null) }));
        Assert.That(state.EditAttributions.GetHistory("noop.cs"), Is.Empty);
        Assert.That(state.EditAttributions.CurrentSeq, Is.EqualTo(3));
    }

    [Test]
    public void CommitEffects_DropsPendingEffectsWhenNothingWasWritten()
    {
        var state = new EditAttributionState();
        var context = new OperationContext("agent-a", null, "RenameSymbol", null, 0);
        context.RecordEffect(EditEffectKind.Renamed, "Old", null, "Old", "New", null, null);
        var noOpOnly = new DiskWriteResult();
        noOpOnly.Succeeded.Add("same.cs");
        noOpOnly.NoOp.Add("same.cs");

        state.CommitEffects(noOpOnly, context);

        Assert.That(state.EditEffects.Count, Is.EqualTo(0));
        Assert.That(context.TakePendingEffects(), Is.Empty);

        context.RecordEffect(EditEffectKind.Renamed, "Old", null, "Old", "New", null, null);
        var failed = new DiskWriteResult();
        failed.Succeeded.Add("changed.cs");
        failed.Failed[(FilePathWrapper)"broken.cs"] = "locked";

        state.CommitEffects(failed, context);

        Assert.That(state.EditEffects.Count, Is.EqualTo(0));
        Assert.That(context.TakePendingEffects(), Is.Empty);

        context.RecordEffect(EditEffectKind.Renamed, "Old", null, "Old", "New", null, null);
        var standing = new DiskWriteResult();
        standing.Succeeded.Add("changed.cs");

        state.CommitEffects(standing, context);

        Assert.That(state.EditEffects.Count, Is.EqualTo(1));
        Assert.That(context.TakePendingEffects(), Is.Empty);
    }
}
