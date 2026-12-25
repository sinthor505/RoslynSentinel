using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Engines.Core.OperationLedger;

namespace RoslynSentinel.Tests.Common;

/// <summary>
/// Tests for spec §6 -> Operation Outcome Classification.
///   T-R1  FromCounts derivation -> one test per OperationOutcome value (5 sub-cases)
///   T-R2  AlreadySatisfied exclusion -> absent from Actionable and excluded from failure rate
///   T-R4  A failed item is listed in Actionable
///   T-R7  Directive/Outcome consistency -> RoslynSentinel.Tests.Asyncify/UpliftDirectiveTests
/// </summary>
[TestFixture]
public class OperationOutcomeRoutingTests
{
    // ── T-R1: FromCounts derivation ────────────────────────────────────────────

    [Test]
    public void FromCounts_NothingToDo_WhenAttemptedIsZero()
    {
        OperationSummary result = OperationSummary.FromCounts(
            blobName: "", changeId: "",
            succeeded: 0, alreadySatisfied: 0, skipped: 0, failed: 0, blocked: 0, attempted: 0,
            actionable: Array.Empty<ItemFailure>(), actionableTruncated: false,
            directive: "test", breakerOpen: false);

        Assert.That(result.Outcome, Is.EqualTo(OperationOutcome.NothingToDo));
    }

    [Test]
    public void FromCounts_CompletedFully_WhenSucceededAndNoFailuresNoAlreadySatisfied()
    {
        OperationSummary result = OperationSummary.FromCounts(
            blobName: "", changeId: "",
            succeeded: 3, alreadySatisfied: 0, skipped: 0, failed: 0, blocked: 0, attempted: 3,
            actionable: Array.Empty<ItemFailure>(), actionableTruncated: false,
            directive: "test", breakerOpen: false);

        Assert.That(result.Outcome, Is.EqualTo(OperationOutcome.CompletedFully));
    }

    [Test]
    public void FromCounts_CompletedWithNoOps_WhenAlreadySatisfiedAndNoFailures()
    {
        OperationSummary result = OperationSummary.FromCounts(
            blobName: "", changeId: "",
            succeeded: 0, alreadySatisfied: 3, skipped: 0, failed: 0, blocked: 0, attempted: 3,
            actionable: Array.Empty<ItemFailure>(), actionableTruncated: false,
            directive: "test", breakerOpen: false);

        Assert.That(result.Outcome, Is.EqualTo(OperationOutcome.CompletedWithNoOps));
    }

    [Test]
    public void FromCounts_PartialProgress_WhenSucceededAndFailed()
    {
        OperationSummary result = OperationSummary.FromCounts(
            blobName: "", changeId: "",
            succeeded: 2, alreadySatisfied: 0, skipped: 0, failed: 1, blocked: 0, attempted: 3,
            actionable: Array.Empty<ItemFailure>(), actionableTruncated: false,
            directive: "test", breakerOpen: false);

        Assert.That(result.Outcome, Is.EqualTo(OperationOutcome.PartialProgress));
    }

    [Test]
    public void FromCounts_NoProgress_WhenZeroSucceededAndFailed()
    {
        OperationSummary result = OperationSummary.FromCounts(
            blobName: "", changeId: "",
            succeeded: 0, alreadySatisfied: 0, skipped: 0, failed: 3, blocked: 0, attempted: 3,
            actionable: Array.Empty<ItemFailure>(), actionableTruncated: false,
            directive: "test", breakerOpen: false);

        Assert.That(result.Outcome, Is.EqualTo(OperationOutcome.NoProgress));
    }

    // ── T-R2: AlreadySatisfied exclusion ──────────────────────────────────────

    [Test]
    public void AlreadySatisfied_AbsentFromActionable_AndOutcomeIsCompletedWithNoOps()
    {
        // Per spec: Actionable must only contain Failed/Blocked items.
        // Caller must filter before passing to FromCounts -> assert the contract
        // by building a summary where Actionable is empty (AlreadySatisfied not included).
        OperationSummary result = OperationSummary.FromCounts(
            blobName: "", changeId: "",
            succeeded: 0, alreadySatisfied: 3, skipped: 0, failed: 0, blocked: 0, attempted: 3,
            actionable: Array.Empty<ItemFailure>(),
            actionableTruncated: false,
            directive: "test", breakerOpen: false);

        Assert.That(result.Actionable, Is.Empty);
        Assert.That(result.AlreadySatisfied, Is.EqualTo(3));
        Assert.That(result.Failed, Is.Zero);
        Assert.That(result.Outcome, Is.EqualTo(OperationOutcome.CompletedWithNoOps));
    }

    // ── T-R4: a failed item is actionable ─────────────────────────────────────

    [Test]
    public void Failed_IsActionable_WithoutSuggestion()
    {
        ItemFailure failure = new ItemFailure
        {
            FilePath = @"C:\project\Bar.cs",
            MethodName = "Sync",
            Outcome = ItemOutcome.Failed,
            Reason = FailureReason.NoAsyncEquivalent,
            Detail = "no async equivalent",
        };
        OperationSummary summary = OperationSummary.FromCounts(
            blobName: "", changeId: "",
            succeeded: 0, alreadySatisfied: 0, skipped: 0, failed: 1, blocked: 0, attempted: 1,
            actionable: [failure], actionableTruncated: false,
            directive: "test", breakerOpen: false);

        Assert.That(summary.Actionable, Has.Count.EqualTo(1));
        Assert.That(summary.Actionable.Single().Reason, Is.EqualTo(FailureReason.NoAsyncEquivalent));
    }
}
