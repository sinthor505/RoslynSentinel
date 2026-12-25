using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Engines.BuildTest;

/// <summary>
/// Composes the `dotnet test --filter` expression for a RunTest <see cref="TestSuite"/>. The fast suite excludes the
/// fixtures that carry <c>[Category("OutOfProcess")]</c> (they start git, dotnet or powershell processes; measured
/// 2026-11-22 with scripts/Get-TestRunTimings.ps1 over 47 full runs: a median 79% of Tests.Tools.Basic test-seconds and
/// about 520 of its 628 serial seconds); the full suite passes the caller's filter through unchanged. The expression uses the NUnit
/// adapter's <c>TestCategory</c> property; the engine applies it only to projects that reference the NUnit adapter
/// (see <see cref="TestProjectDetector.UsesNUnitAdapter"/>), because another adapter rejects an unknown property.
/// </summary>
public static class TestSuiteFilter
{
    /// <summary>The category the fast suite excludes.</summary>
    public const string OutOfProcessCategory = "OutOfProcess";

    /// <summary>The filter term that excludes <see cref="OutOfProcessCategory"/> fixtures.</summary>
    public const string ExcludeOutOfProcess = "TestCategory!=" + OutOfProcessCategory;

    /// <summary>
    /// full: the filter unchanged (possibly null). fast: <see cref="ExcludeOutOfProcess"/> when no filter is given,
    /// otherwise <c>(filter)&amp;TestCategory!=OutOfProcess</c> so an alternation in the caller's filter keeps its meaning.
    /// An exact single-test filter (see <see cref="IsExactSingleTestFilter"/>) is returned unchanged on the fast suite too:
    /// naming one test is an explicit request to run it, even when it is an [Explicit] or OutOfProcess test.
    /// </summary>
    public static string? Compose(string? filter, TestSuite suite)
    {
        if (suite == TestSuite.full || IsExactSingleTestFilter(filter))
        {
            return filter;
        }

        return string.IsNullOrWhiteSpace(filter)
            ? ExcludeOutOfProcess
            : $"({filter.Trim()})&{ExcludeOutOfProcess}";
    }

    private const string ExactNamePrefix = "FullyQualifiedName=";

    /// <summary>
    /// True for a filter that is exactly one <c>FullyQualifiedName=&lt;name&gt;</c> clause: the trimmed filter starts with
    /// that prefix (ordinal, equals form only), has a non-empty name, and contains none of <c>| &amp; ~ ! ( )</c>, so no
    /// alternation, conjunction, contains form, negation or grouping. The <c>Name=</c> and <c>~</c> forms can match several
    /// tests and keep the OutOfProcess exclusion; a parameterized test name carries parentheses and so keeps it too
    /// (conservative: the exclusion is dropped only when the filter surely names one test).
    /// </summary>
    public static bool IsExactSingleTestFilter(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return false;
        }

        var trimmed = filter.Trim();
        return trimmed.StartsWith(ExactNamePrefix, StringComparison.Ordinal)
            && trimmed.Length > ExactNamePrefix.Length
            && trimmed.IndexOfAny(['|', '&', '~', '!', '(', ')']) < 0;
    }

    /// <summary>
    /// The zero-match fact: null unless the caller gave a filter and no test matched, on any suite. On the fast suite
    /// with a filter that is not an exact single-test filter the key is <see cref="TestRunHintKey.ZeroMatchFastSuite"/>
    /// (the fast suite also skips the OutOfProcess fixtures, which may hold the test), otherwise
    /// <see cref="TestRunHintKey.ZeroMatch"/>. It carries the filter, scope and scopeName; the renderer words it.
    /// <paramref name="scope"/> and <paramref name="scopeName"/> are optional trailing parameters.
    /// </summary>
    public static TestRunHint? ZeroMatchFact(TestSuite suite, string? filter, int totalCount, ScopeLevel scope = ScopeLevel.solution, string? scopeName = null)
    {
        if (string.IsNullOrWhiteSpace(filter) || totalCount != 0)
        {
            return null;
        }

        var key = suite == TestSuite.fast && !IsExactSingleTestFilter(filter)
            ? TestRunHintKey.ZeroMatchFastSuite
            : TestRunHintKey.ZeroMatch;
        return new TestRunHint(key, filter, scope, scopeName);
    }

    /// <summary>
    /// The all-skipped fact: null unless the fast suite ran a filter that matched tests, none passed or failed, and at
    /// least one was skipped. Key <see cref="TestRunHintKey.AllSkipped"/>, carrying the filter, scope and scopeName; the
    /// renderer words it.
    /// </summary>
    public static TestRunHint? AllSkippedFact(TestSuite suite, string? filter, int passedCount, int failedCount, int skippedCount, ScopeLevel scope = ScopeLevel.solution, string? scopeName = null)
    {
        if (suite != TestSuite.fast || string.IsNullOrWhiteSpace(filter) || IsExactSingleTestFilter(filter) || passedCount != 0 || failedCount != 0 || skippedCount == 0)
        {
            return null;
        }

        return new TestRunHint(TestRunHintKey.AllSkipped, filter, scope, scopeName);
    }
}
