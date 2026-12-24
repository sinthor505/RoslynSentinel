using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.BuildTest;

namespace RoslynSentinel.Tests.Tools.Basic.BuildRunTest;

// Outcome-to-code mapping of TestRunFailedException. Hand-built TestRunResult values; no process is started.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class TestRunFailedExceptionTests
{
    [TestCase(TestRunOutcome.TestsFailed, FailureCode.TestRunFailed)]
    [TestCase(TestRunOutcome.TimedOut, FailureCode.TestRunIncomplete)]
    [TestCase(TestRunOutcome.RunError, FailureCode.TestRunIncomplete)]
    [TestCase(TestRunOutcome.BuildFailed, FailureCode.BuildFailed)]
    public void ErrorCode_FollowsTheOutcome(TestRunOutcome outcome, string expectedCode)
    {
        var result = new TestRunResult(outcome, 1, 5, 3, 2, 0, [], [], null, null, TimeSpan.Zero);

        var exception = new TestRunFailedException(result);

        Assert.That(exception.ErrorCode, Is.EqualTo(expectedCode));
    }

    [Test]
    public void CodeFor_EveryOutcome_IsMapped()
    {
        foreach (var outcome in Enum.GetValues<TestRunOutcome>())
        {
            var expectNull = outcome is TestRunOutcome.Passed or TestRunOutcome.NoTestsMatched;

            Assert.That(TestRunFailedException.CodeFor(outcome) is null, Is.EqualTo(expectNull), outcome.ToString());
        }
    }
}
