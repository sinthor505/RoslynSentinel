using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Data;

namespace RoslynSentinel.Engines.BuildTest;

/// <summary>Rules for rerunning failed tests alone: the filter that selects them and the merge of the rerun's rows.</summary>
public static class TestRerun
{
    private const string TearDownRerunDetail = "A fixture TearDown failed in the first run; the failed tests passing on rerun does not clear it.";

    /// <summary>The filter term that selects one failed row; null when no safe term exists.</summary>
    public static string? Term(TestCaseResult row)
    {
        var className = row.ClassName;
        if (string.IsNullOrEmpty(className))
        {
            return null;
        }

        // Over-selects by method or class: no argument or display text goes into the filter, so nothing needs escaping.
        var classBase = CutAt(className, '(', '<');
        if (classBase.Length == 0 || !classBase.All(c => char.IsLetterOrDigit(c) || c is '_' or '.' or '+'))
        {
            return null;
        }

        var name = row.TestName.StartsWith(className + ".", StringComparison.Ordinal) ? row.TestName[(className.Length + 1)..] : row.TestName;
        var methodBase = CutAt(name, '(');
        var useMethod = classBase.Length == className.Length && methodBase.Length > 0 && methodBase.All(c => char.IsLetterOrDigit(c) || c == '_');
        return useMethod ? $"FullyQualifiedName~{classBase}.{methodBase}" : $"FullyQualifiedName~{classBase}";
    }

    /// <summary>The rerun filter for a project: the distinct terms, ANDed with the first run's filter; null when there is no term.</summary>
    public static string? ComposeFilter(IEnumerable<TestCaseResult> failedRows, string? effectiveFilter)
    {
        var terms = string.Join('|', failedRows.Select(Term).OfType<string>().Distinct(StringComparer.Ordinal));
        if (terms.Length == 0)
        {
            return null;
        }

        return string.IsNullOrEmpty(effectiveFilter) ? terms : $"({effectiveFilter})&({terms})";
    }

    /// <summary>The class-qualified test name of a row.</summary>
    public static string QualifiedName(TestCaseResult row) =>
        string.IsNullOrEmpty(row.ClassName) || row.TestName.StartsWith(row.ClassName + ".", StringComparison.Ordinal)
            ? row.TestName
            : $"{row.ClassName}.{row.TestName}";

    /// <summary>Merges the rerun rows into the project's first result and adds the tests that passed to <paramref name="passedOnRerun"/>.</summary>
    public static TestRunResult Apply(
        string projectName,
        TestRunResult first,
        IReadOnlyList<TestCaseResult> rerunRows,
        List<RerunPass> passedOnRerun,
        out int unmatchedFailures)
    {
        unmatchedFailures = 0;

        // A project that errored or timed out has missing rows, so a passing rerun cannot complete it.
        if (first.Outcome != TestRunOutcome.TestsFailed)
        {
            unmatchedFailures = first.Results.Count(r => r.Outcome == TestOutcome.Failed);
            return first;
        }

        var firstCounts = first.Results.GroupBy(Key).ToDictionary(g => g.Key, g => g.Count());
        var rerunByKey = rerunRows.ToLookup(Key);
        var rows = new List<TestCaseResult>(first.Results.Count);
        var passed = 0;
        foreach (var row in first.Results)
        {
            if (row.Outcome != TestOutcome.Failed)
            {
                rows.Add(row);
                continue;
            }

            var key = Key(row);
            var again = rerunByKey[key].ToList();
            if (again.Count == 0)
            {
                unmatchedFailures++;
            }

            // A doubtful match keeps the failure: fewer rows than before, or any row that did not pass.
            if (again.Count < firstCounts[key] || !again.All(r => r.Outcome == TestOutcome.Passed))
            {
                rows.Add(row);
                continue;
            }

            passed++;
            passedOnRerun.Add(new RerunPass(projectName, QualifiedName(row), row.ErrorMessage is null ? null : FirstLine(row.ErrorMessage)));
            rows.Add(row with { Outcome = TestOutcome.Passed, ErrorMessage = null, ErrorStackTrace = null, Output = null });
        }

        if (passed == 0)
        {
            return first;
        }

        var remaining = rows.Where(r => r.Outcome == TestOutcome.Failed).ToList();
        var tearDowns = first.FailureSummary
            .Where(s => s.Signature.StartsWith(TestRunEngine.TearDownFailureSignaturePrefix, StringComparison.Ordinal))
            .ToList();
        var outcome = remaining.Count > 0 ? TestRunOutcome.TestsFailed
            : tearDowns.Count > 0 ? TestRunOutcome.RunError
            : TestRunOutcome.Passed;
        var testGroups = remaining
            .GroupBy(r => Signature(r.ErrorMessage))
            .Select(g => new GroupedCountSummary(Signature: g.Key, Count: g.Count(), ExampleRef: g.FirstInOrder().TestName))
            .OrderByDescending(g => g.Count)
            .ToList();

        return first with
        {
            Outcome = outcome,
            ExitCode = outcome == TestRunOutcome.Passed ? 0 : first.ExitCode,
            PassedCount = first.PassedCount + passed,
            FailedCount = first.FailedCount - passed,
            Results = rows,
            FailureSummary = TestRunEngine.PrependTearDownFailures(testGroups, tearDowns),
            Detail = outcome != TestRunOutcome.RunError ? first.Detail
                : first.Detail is null ? TearDownRerunDetail
                : $"{first.Detail} {TearDownRerunDetail}",
        };
    }

    private static (string Id, string Name) Key(TestCaseResult row) => (row.TestId ?? row.ClassName ?? string.Empty, row.TestName);

    private static string CutAt(string text, params char[] stops)
    {
        var index = text.IndexOfAny(stops);
        return index < 0 ? text : text[..index];
    }

    private static string FirstLine(string text) => text.Split('\n', 2)[0].TrimEnd('\r');

    // TODO: mirrors the private TestRunEngine.Signature; make that one internal and use it here.
    private static string Signature(string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(errorMessage))
        {
            return "(no message)";
        }

        var firstLine = FirstLine(errorMessage);
        return firstLine.Length > 120 ? firstLine[..120] : firstLine;
    }
}
