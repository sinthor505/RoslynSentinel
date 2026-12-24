using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.BuildTest;

/// <summary>
/// A test run that did not pass: tests failed, the build failed, or the run timed out or errored. Carries the
/// red <see cref="TestRunResult"/> so every row and count is kept. Use <see cref="CodeFor"/> for the code mapping.
/// </summary>
public sealed class TestRunFailedException : SentinelException
{
    public TestRunFailedException(TestRunResult result) : base(MessageFor(RequireRed(result)))
    {
        Result = result;
        Facts = result.Facts;
    }

    /// <summary>The red test run result this exception carries.</summary>
    public TestRunResult Result { get; }

    public override string ErrorCode => CodeFor(Result.Outcome)!;

    public override IHasFacts? CarriedResult => Result;

    /// <summary>The one outcome-to-code mapping: null means the outcome is not red (Passed or NoTestsMatched).</summary>
    public static string? CodeFor(TestRunOutcome outcome) => outcome switch
    {
        TestRunOutcome.TestsFailed => FailureCode.TestRunFailed,
        TestRunOutcome.TimedOut or TestRunOutcome.RunError => FailureCode.TestRunIncomplete,
        TestRunOutcome.BuildFailed => FailureCode.BuildFailed,
        _ => null,
    };

    private static TestRunResult RequireRed(TestRunResult result)
    {
        if (CodeFor(result.Outcome) is null)
            throw new ArgumentException("TestRunFailedException needs a red TestRunResult.", nameof(result));
        return result;
    }

    private static string MessageFor(TestRunResult result)
    {
        var head = result.Outcome switch
        {
            TestRunOutcome.TestsFailed => $"{result.FailedCount} of {result.TotalCount} tests failed.",
            TestRunOutcome.BuildFailed => "The build failed; no test ran.",
            _ => "The test run did not complete.",
        };
        return result.Detail is null ? head : $"{head} {result.Detail}";
    }
}
