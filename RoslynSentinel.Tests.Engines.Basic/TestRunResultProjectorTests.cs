using System.Text;
using System.Text.Json;
using RoslynSentinel.Common;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Engines.Basic.Data;
using RoslynSentinel.Engines.BuildTest;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
public class TestRunResultProjectorTests
{
    private static TestCaseResult FailedRow(int index, string? message = "boom", string? stack = null, string? output = null)
        => new($"RoslynSentinel.Tests.SampleClass.Test{index}", TestOutcome.Failed, TimeSpan.FromMilliseconds(5), message, stack, output);

    private static TestCaseResult SkippedRow(int index)
        => new($"RoslynSentinel.Tests.SampleClass.Skipped{index}", TestOutcome.Skipped, TimeSpan.Zero, null, null);

    private static TestRunResult BuildResult(
        IEnumerable<TestCaseResult> rows,
        int totalCount = 0,
        int failedCount = 0,
        int skippedCount = 0,
        List<GroupedCountSummary>? failureSummary = null,
        string? stdout = null,
        string? stderr = null,
        bool runCompleted = true)
    {
        return new TestRunResult(
            Outcome: !runCompleted ? TestRunOutcome.RunError : failedCount == 0 ? TestRunOutcome.Passed : TestRunOutcome.TestsFailed,
            ExitCode: failedCount == 0 ? 0 : 1,
            TotalCount: totalCount,
            PassedCount: totalCount - failedCount - skippedCount,
            FailedCount: failedCount,
            SkippedCount: skippedCount,
            FailureSummary: failureSummary ?? new List<GroupedCountSummary>(),
            Results: rows.ToList(),
            StdoutTail: stdout,
            StderrTail: stderr,
            Duration: TimeSpan.FromSeconds(1));
    }

    [Test]
    public void Project_LongErrorMessage_IsCutToTheSharedBudgetEndingWithEllipsis()
    {
        var message = new string('x', TestRunResultProjector.SharedMessageBudget + 600);
        var result = BuildResult(new[] { FailedRow(0, message) }, totalCount: 1, failedCount: 1);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);

        Assert.That(projected.Results[0].ErrorMessage, Is.EqualTo(new string('x', TestRunResultProjector.SharedMessageBudget - 3) + "..."));
    }

    [Test]
    public void Project_ShortErrorMessage_IsUnchanged()
    {
        var result = BuildResult(new[] { FailedRow(0, "short failure") }, totalCount: 1, failedCount: 1);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);

        Assert.That(projected.Results[0].ErrorMessage, Is.EqualTo("short failure"));
    }

    [Test]
    public void Project_FirstTenRows_KeepStackTraceReducedToFirstTwoNonEmptyLines()
    {
        var stack = "  at A.First()\r\n\r\n   \r\n  at B.Second()\r\n  at C.Third()";
        var result = BuildResult(new[] { FailedRow(9, "boom", stack) }, totalCount: 1, failedCount: 1);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);

        Assert.That(projected.Results[0].ErrorStackTrace, Is.EqualTo("  at A.First()\n  at B.Second()"));
    }

    [Test]
    public void Project_FirstTenRows_CapStackTraceAt300Chars()
    {
        var longStack = new string('a', 200) + "\n" + new string('b', 200);
        var result = BuildResult(new[] { FailedRow(0, "boom", longStack) }, totalCount: 1, failedCount: 1);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);

        var stack = projected.Results[0].ErrorStackTrace;
        Assert.That(stack, Is.EqualTo(new string('a', 200) + "\n" + new string('b', 96) + "..."));
        Assert.That(stack, Has.Length.EqualTo(300));
    }

    [Test]
    public void Project_RowIndexTenAndAbove_DropStackTraceAndCutMessageTo150()
    {
        var rows = Enumerable.Range(0, 11)
            .Select(i => FailedRow(i, new string('x', 600), "  at A.First()\n  at B.Second()"))
            .ToArray();
        var result = BuildResult(rows, totalCount: 11, failedCount: 11);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);

        Assert.That(projected.Results[9].ErrorStackTrace, Is.Not.Null);
        Assert.That(projected.Results[10].ErrorStackTrace, Is.Null);
        Assert.That(projected.Results[10].ErrorMessage, Is.EqualTo(new string('x', 147) + "..."));
        Assert.That(projected.Results[10].ErrorMessage, Has.Length.EqualTo(150));
    }

    [Test]
    public void Project_IncludeOutputFalse_DropsRowOutput()
    {
        var result = BuildResult(new[] { FailedRow(0, "boom", null, "out-marker") }, totalCount: 1, failedCount: 1);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);

        Assert.That(projected.Results[0].Output, Is.Null);
    }

    [Test]
    public void Project_IncludeOutputTrue_KeepsRowOutput()
    {
        var result = BuildResult(new[] { FailedRow(0, "boom", null, "out-marker") }, totalCount: 1, failedCount: 1);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: true);

        Assert.That(projected.Results[0].Output, Is.EqualTo("out-marker"));
    }

    [Test]
    public void Project_CompletedRunWithTests_IncludeOutputFalse_DropsTails()
    {
        var result = BuildResult(new[] { FailedRow(0) }, totalCount: 1, failedCount: 1, stdout: "stdout-tail", stderr: "stderr-tail");

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);

        Assert.That(projected.StdoutTail, Is.Null);
        Assert.That(projected.StderrTail, Is.Null);
    }

    [Test]
    public void Project_CompletedRunWithTests_IncludeOutputTrue_KeepsTails()
    {
        var result = BuildResult(new[] { FailedRow(0) }, totalCount: 1, failedCount: 1, stdout: "stdout-tail", stderr: "stderr-tail");

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: true);

        Assert.That(projected.StdoutTail, Is.EqualTo("stdout-tail"));
        Assert.That(projected.StderrTail, Is.EqualTo("stderr-tail"));
    }

    [Test]
    public void Project_IncompleteRun_KeepsTailsEvenWithoutIncludeOutput()
    {
        var result = BuildResult(new[] { FailedRow(0) }, totalCount: 1, failedCount: 1, stdout: "stdout-tail", stderr: "stderr-tail", runCompleted: false);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);

        Assert.That(projected.StdoutTail, Is.EqualTo("stdout-tail"));
        Assert.That(projected.StderrTail, Is.EqualTo("stderr-tail"));
    }

    [Test]
    public void Project_ZeroTotalCount_KeepsTailsEvenWithoutIncludeOutput()
    {
        var result = BuildResult(Array.Empty<TestCaseResult>(), totalCount: 0, stdout: "stdout-tail", stderr: "stderr-tail");

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);

        Assert.That(projected.StdoutTail, Is.EqualTo("stdout-tail"));
        Assert.That(projected.StderrTail, Is.EqualTo("stderr-tail"));
    }

    [Test]
    public void Project_FailureSummaryWithFifteenGroups_IsCappedAtTen()
    {
        var groups = Enumerable.Range(0, 15)
            .Select(i => new GroupedCountSummary($"signature-{i}", 1, $"ref-{i}"))
            .ToList();
        var result = BuildResult(new[] { FailedRow(0) }, totalCount: 15, failedCount: 15, failureSummary: groups);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);

        Assert.That(projected.FailureSummary, Has.Count.EqualTo(10));
    }

    [Test]
    public void Project_FailedFilter_OmittedCountIsFailedCountMinusRows()
    {
        var rows = Enumerable.Range(0, 5).Select(i => FailedRow(i)).ToArray();
        var result = BuildResult(rows, totalCount: 30, failedCount: 20);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);

        Assert.That(projected.OmittedResultCount, Is.EqualTo(15));
    }

    [Test]
    public void Project_SkippedFilter_OmittedCountUsesSkippedCount()
    {
        var rows = new[] { SkippedRow(0), SkippedRow(1) };
        var result = BuildResult(rows, totalCount: 30, failedCount: 20, skippedCount: 7);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.skipped, includeOutput: false);

        Assert.That(projected.OmittedResultCount, Is.EqualTo(5));
    }

    [Test]
    public void Project_AllFilter_OmittedCountUsesTotalCount()
    {
        var rows = Enumerable.Range(0, 5).Select(i => FailedRow(i)).ToArray();
        var result = BuildResult(rows, totalCount: 30, failedCount: 20);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.all, includeOutput: false);

        Assert.That(projected.OmittedResultCount, Is.EqualTo(25));
    }

    [Test]
    public void Project_OmittedCount_IsNeverNegative()
    {
        var rows = Enumerable.Range(0, 5).Select(i => FailedRow(i)).ToArray();
        var result = BuildResult(rows, totalCount: 5, failedCount: 2);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);

        Assert.That(projected.OmittedResultCount, Is.EqualTo(0));
    }

    [Test]
    public void Project_FourteenFailedRowsWithLargePayloads_SerializesUnder15KB()
    {
        var message = new string('m', 600);
        var stack = string.Join("\n", Enumerable.Repeat("   at Some.Namespace.SomeClass.SomeMethod() in C:\\repo\\src\\File.cs:line 42", 20));
        var output = new string('o', 2000);
        var rows = Enumerable.Range(0, 14).Select(i => FailedRow(i, message, stack, output)).ToArray();
        var stdoutLines = string.Join("\n", Enumerable.Repeat(new string('s', 80), 40));
        var result = BuildResult(rows, totalCount: 14, failedCount: 14, stdout: stdoutLines);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);
        var json = JsonSerializer.Serialize(projected, SharedJsonOptions.Compact);

        Assert.That(Encoding.UTF8.GetByteCount(json), Is.LessThan(15360));
    }

    [Test]
    public void Project_LeavesTheUnprojectedInputRowsIntact()
    {
        // The projection is a copy that only goes inline; projecting must not mutate or share the input rows,
        // which hold the full message, stack and output.
        var longMessage = new string('m', TestRunResultProjector.SharedMessageBudget + 600);
        var longStack = string.Join("\n", Enumerable.Range(1, 8).Select(i => $"   at Some.Type.Method{i}()"));
        var result = BuildResult(new[] { FailedRow(0, longMessage, longStack, "captured output") }, totalCount: 1, failedCount: 1);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);

        Assert.That(projected.Results[0].ErrorMessage, Has.Length.EqualTo(TestRunResultProjector.SharedMessageBudget));
        Assert.That(projected.Results[0].Output, Is.Null);
        Assert.That(result.Results[0].ErrorMessage, Is.EqualTo(longMessage), "the input row keeps its full message.");
        Assert.That(result.Results[0].ErrorStackTrace, Is.EqualTo(longStack), "the input row keeps its full stack trace.");
        Assert.That(result.Results[0].Output, Is.EqualTo("captured output"));
    }

    [Test]
    public void ThreeLongFailuresShareTheBudget()
    {
        var message = new string('x', TestRunResultProjector.SharedMessageBudget);
        var rows = Enumerable.Range(0, 3).Select(i => FailedRow(i, message)).ToArray();
        var result = BuildResult(rows, totalCount: 3, failedCount: 3);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);

        var share = TestRunResultProjector.SharedMessageBudget / 3;
        Assert.That(projected.Results.Select(row => row.ErrorMessage!.Length), Is.All.EqualTo(share));
    }

    [Test]
    public void ManyFailuresKeepAtLeast300()
    {
        var message = new string('x', TestRunResultProjector.SharedMessageBudget);
        var rows = Enumerable.Range(0, 25).Select(i => FailedRow(i, message)).ToArray();
        var result = BuildResult(rows, totalCount: 25, failedCount: 25);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);

        var share = Math.Max(300, TestRunResultProjector.SharedMessageBudget / 10);
        Assert.That(projected.Results.Take(10).Select(row => row.ErrorMessage!.Length), Is.All.EqualTo(share));
        Assert.That(projected.Results.Skip(10).Select(row => row.ErrorMessage!.Length), Is.All.EqualTo(150));
    }

    [Test]
    public void PassedRowsHaveNoOutput()
    {
        var longOutput = new string('o', TestRunResultProjector.MaxInlineOutputChars) + "end";
        var passed = new TestCaseResult("RoslynSentinel.Tests.SampleClass.Passed", TestOutcome.Passed, TimeSpan.Zero, null, null, "passed-output");
        var skipped = SkippedRow(1) with { Output = "skipped-output" };
        var result = BuildResult(new[] { passed, skipped, FailedRow(2, output: longOutput) }, totalCount: 3, failedCount: 1, skippedCount: 1);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.all, includeOutput: true);

        Assert.That(projected.Results[0].Output, Is.Null);
        Assert.That(projected.Results[1].Output, Is.Null);
        Assert.That(projected.Results[2].Output, Does.EndWith(longOutput[^TestRunResultProjector.MaxInlineOutputChars..]));
        Assert.That(projected.Results[2].Output, Has.Length.EqualTo("[truncated] ".Length + TestRunResultProjector.MaxInlineOutputChars));
    }

    [Test]
    public void TailsDroppedWhenRunFilesExist()
    {
        var files = new TestRunFiles("runs/1", "runs/1/results.json", "runs/1/failures", new List<string>());
        var incomplete = BuildResult(new[] { FailedRow(0) }, totalCount: 1, failedCount: 1, stdout: "stdout-tail", stderr: "stderr-tail", runCompleted: false) with { RunFiles = files };
        var empty = BuildResult(Array.Empty<TestCaseResult>(), stdout: "stdout-tail", stderr: "stderr-tail") with { RunFiles = files };

        foreach (var result in new[] { incomplete, empty })
        {
            var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);

            Assert.That(projected.StdoutTail, Is.Null);
            Assert.That(projected.StderrTail, Is.Null);
        }
    }

    [Test]
    public void TailsKeptWhenRunFilesMissing()
    {
        var incomplete = BuildResult(new[] { FailedRow(0) }, totalCount: 1, failedCount: 1, stdout: "stdout-tail", stderr: "stderr-tail", runCompleted: false);
        var empty = BuildResult(Array.Empty<TestCaseResult>(), stdout: "stdout-tail", stderr: "stderr-tail");

        foreach (var result in new[] { incomplete, empty })
        {
            var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);

            Assert.That(projected.StdoutTail, Is.EqualTo("stdout-tail"));
            Assert.That(projected.StderrTail, Is.EqualTo("stderr-tail"));
        }
    }

    [Test]
    public void ThreeTwentyThousandCharFailuresStayInline()
    {
        var message = new string('m', 20000);
        var stack = string.Join("\n", Enumerable.Repeat("   at Some.Namespace.SomeClass.SomeMethod()", 200));
        var output = new string('o', 20000);
        var rows = Enumerable.Range(0, 3).Select(i => FailedRow(i, message, stack, output)).ToArray();
        var result = BuildResult(rows, totalCount: 3, failedCount: 3);

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: true);
        var json = JsonSerializer.Serialize(projected, SharedJsonOptions.Compact);

        Assert.That(json, Has.Length.LessThan(LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)));
    }

    [Test]
    public void Project_PassedOnRerun_FirstRunMessageIsCutTo150()
    {
        var result = BuildResult(Array.Empty<TestCaseResult>(), totalCount: 1) with
        {
            PassedOnRerun = [new RerunPass("Some.Tests", "Ns.Cls.Flaky", new string('x', 500))],
        };

        var projected = TestRunResultProjector.Project(result, TestResultsFilter.failed, includeOutput: false);

        Assert.That(projected.PassedOnRerun![0].FirstRunMessage, Has.Length.EqualTo(150));
    }
}
