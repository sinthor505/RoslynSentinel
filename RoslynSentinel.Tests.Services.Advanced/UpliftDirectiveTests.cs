using RoslynSentinel.Common;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Services.Advanced.Asyncify;

namespace RoslynSentinel.Tests.Services.Advanced;

/// <summary>
/// AsyncifyService.BuildUpliftDirective (spec section 6, T-R7): the directive text must not claim completion when the
/// outcome is NoProgress or PartialProgress.
/// </summary>
[TestFixture]
public class UpliftDirectiveTests
{
    // A closed breaker with no directive of its own, so only the outcome text is returned.
    private static readonly BreakerStatusReport ClosedBreaker = new(
        Open: false,
        Severity: "",
        Directive: "",
        DirectiveKind: DirectiveKind.Proceed,
        ConsecutiveFailureStreak: 0,
        TotalAttempts: 0,
        TotalFailures: 0,
        FailureRatePct: 0,
        WeightedRollbackScore: 0,
        StreakTripThreshold: 0,
        RollbackScoreTripThreshold: 0,
        RateTripThresholdPct: 0,
        RateMinAttempts: 0);

    [TestCase(OperationOutcome.PartialProgress)]
    [TestCase(OperationOutcome.NoProgress)]
    public void Directive_DoesNotClaimCompletion_WhenOutcomeIsPartialOrNoProgress(OperationOutcome outcome)
    {
        (int succeeded, int failed) = outcome == OperationOutcome.PartialProgress ? (1, 1) : (0, 2);

        OperationSummary result = OperationSummary.FromCounts(
            blobName: "", changeId: "",
            succeeded: succeeded, alreadySatisfied: 0, skipped: 0,
            failed: failed, blocked: 0, attempted: succeeded + failed,
            actionable: Array.Empty<ItemFailure>(), actionableTruncated: false,
            directive: AsyncifyService.BuildUpliftDirective(outcome, succeeded, 0, failed, 0, ClosedBreaker),
            breakerOpen: false);

        Assert.That(result.Outcome, Is.EqualTo(outcome));

        // "complete" is not negated: the PartialProgress directive legitimately says "could not be completed"
        // Simple substring guard: directive must not claim full completion
        Assert.That(result.Directive, Does.Not.Contain("successfully").IgnoreCase.And.Not.Contain("completed successfully").IgnoreCase);
    }
}
