using System.Xml.Linq;

using RoslynSentinel.Engines.BuildTest;

namespace RoslynSentinel.Tests.Tools.Basic.BuildRunTest;

/// <summary>
/// Probes what NUnit3TestAdapter does with the rerun filter terms of plan_concurrent_runtest_solution_scope, Specification (a):
/// whether a method or class term selects every name shape, whether it also runs [Explicit] tests, whether testId + testName are
/// stable between runs and what a test host crash prints. The terms are literals on purpose (the composer is not under test).
/// </summary>
// KNOWN FLAKE on full/parallel runs (spawns child processes): re-run the class alone first when the change did not touch process spawning.
[TestFixture]
[NonParallelizable]
[Category("OutOfProcess")] // starts dotnet processes and needs a package restore; run with suite "full"
public class RunTestRerunAdapterProbeTests
{
    private const string CrashVariable = "RERUN_PROBE_CRASH";
    private const string Shapes = "RerunProbe.Tests.ShapeTests";

    // Term -> the first-run failures (class name, start of testName) that Specification (a) gives this term.
    private static readonly (string Term, string ClassName, string NameStart)[] Expected =
    [
        ($"FullyQualifiedName~{Shapes}.Plain", Shapes, "Plain"),
        ($"FullyQualifiedName~{Shapes}.CommaArgument", Shapes, "CommaArgument("),
        ($"FullyQualifiedName~{Shapes}.SpecialArgument", Shapes, "SpecialArgument("),
        ($"FullyQualifiedName~{Shapes}", Shapes, "Overridden name"),
        ($"FullyQualifiedName~{Shapes}.SuffixedName", Shapes, "SuffixedName(LF)"),
        ($"FullyQualifiedName~{Shapes}", Shapes, "a.b=c"),
        ($"FullyQualifiedName~{Shapes}", Shapes, "x / y z"),
        ($"FullyQualifiedName~{Shapes}.Duplicate", Shapes, "Duplicate"),
        ($"FullyQualifiedName~{Shapes}.FromSource", Shapes, "FromSource("),
        ($"FullyQualifiedName~{Shapes}.MixedExplicit", Shapes, "MixedExplicit(1)"),
        ("FullyQualifiedName~RerunProbe.Tests.ArgumentFixtureTests", "RerunProbe.Tests.ArgumentFixtureTests(\"x\")", "InFixture"),
        ("FullyQualifiedName~RerunProbe.Tests.ArgumentFixtureTests", "RerunProbe.Tests.ArgumentFixtureTests(\"y\")", "InFixture"),
        ("FullyQualifiedName~RerunProbe.Tests.OuterTests+InnerTests.Nested", "RerunProbe.Tests.OuterTests+InnerTests", "Nested"),
    ];

    private GeneratedNUnitProject _project = null!;
    private List<TrxRow> _firstRun = null!;
    private readonly Dictionary<string, List<TrxRow>> _termRuns = new(StringComparer.Ordinal);
    private int _runNumber;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        var cancellationToken = TestContext.CurrentContext.CancellationToken;
        _project = await GeneratedNUnitProject.CreateAsync("RerunProbe.Tests", TestSource, cancellationToken);
        await _project.BuildAsync(cancellationToken);
        (_firstRun, _) = await RunAsync(filter: null);

        foreach (var term in Expected.Select(e => e.Term).Distinct(StringComparer.Ordinal))
        {
            foreach (var filter in new[] { term, $"({TestSuiteFilter.ExcludeOutOfProcess})&({term})" })
            {
                (_termRuns[filter], _) = await RunAsync(filter);
            }
        }
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _project?.Dispose();
    }

    [Test]
    public void FirstRun_EveryFailure_HasAHandWrittenTerm()
    {
        var failed = _firstRun.Where(r => r.Outcome == "Failed").ToList();

        var unassigned = failed.Where(r => !Expected.Any(e => Matches(r, e.ClassName, e.NameStart))).Select(Describe);
        var missingShapes = Expected.Where(e => !failed.Any(r => Matches(r, e.ClassName, e.NameStart))).Select(e => e.NameStart);

        Assert.That(unassigned, Is.Empty);
        Assert.That(missingShapes, Is.Empty, "first run: " + string.Join("; ", _firstRun.Select(Describe)));
    }

    [Test]
    public void TermFilter_AloneAndComposed_ExecutesEveryFirstRunFailure()
    {
        var misses = new List<string>();
        foreach (var (filter, rows) in _termRuns)
        {
            foreach (var expected in Expected.Where(e => filter.EndsWith(e.Term, StringComparison.Ordinal) || filter.EndsWith($"({e.Term})", StringComparison.Ordinal)))
            {
                misses.AddRange(_firstRun
                    .Where(r => r.Outcome == "Failed" && Matches(r, expected.ClassName, expected.NameStart))
                    .Where(r => !rows.Any(x => x.Outcome == "Failed" && x.ClassName == r.ClassName && x.TestName == r.TestName))
                    .Select(r => $"{filter} -> {Describe(r)}"));
            }
        }

        Assert.That(misses, Is.Empty, "FILTER-MISS");
    }

    [Test]
    public void TermFilter_DoesNotExecuteExplicitTests()
    {
        var executed = _termRuns
            .SelectMany(run => run.Value.Where(IsExplicitAndExecuted).Select(r => $"{run.Key} -> {Describe(r)}"))
            .ToList();

        Assert.That(_firstRun.Where(IsExplicitAndExecuted), Is.Empty);
        Assert.That(executed, Is.Empty, "EXPLICIT-RUN");
    }

    [Test]
    public void TermFilter_KeepsTestIdAndTestName()
    {
        var changed = new List<string>();
        foreach (var rows in _termRuns.Values)
        {
            foreach (var row in rows.Where(r => r.Outcome == "Failed"))
            {
                if (!_firstRun.Any(f => f.TestId == row.TestId && f.TestName == row.TestName && f.ClassName == row.ClassName))
                {
                    changed.Add(Describe(row));
                }
            }
        }

        Assert.That(_termRuns.Values.SelectMany(r => r), Is.Not.Empty);
        Assert.That(changed, Is.Empty, "ID-UNSTABLE");
    }

    [Test]
    public async Task HostCrash_AfterAFailure_KeepsTheFailedRowAndPrintsTheAbortText()
    {
        var (rows, output) = await RunAsync(
            "FullyQualifiedName~RerunProbe.Tests.CrashTests",
            new Dictionary<string, string?> { [CrashVariable] = "1" });

        // CRASH-IS-RUNERROR when the testhost had time to report: the marker names the crashing test, so the engine classifies
        // RunError. A crash right after a result can lose that result and name the earlier test, and a crash in the only test
        // printed no marker at all (both observed 2026-12-14). The abort text was printed every time.
        // TODO: TestRunEngine reports a FailFast crash as "per-test hang timeout" and can name the test before the crashing one.
        Assert.That(rows.Count(r => r.Outcome == "Failed"), Is.EqualTo(1), output);
        Assert.That(TestRunEngine.ParseHungTestName(output), Is.EqualTo("RerunProbe.Tests.CrashTests.CrashesOnRequest"), output);
        Assert.That(output, Does.Contain("The active test run was aborted"));
        Assert.That(output, Does.Contain("Test Run Aborted."));
    }

    private static bool Matches(TrxRow row, string className, string nameStart)
    {
        var name = row.TestName.StartsWith(row.ClassName + ".", StringComparison.Ordinal)
            ? row.TestName[(row.ClassName.Length + 1)..]
            : row.TestName;
        return row.ClassName == className && name.StartsWith(nameStart, StringComparison.Ordinal);
    }

    private static bool IsExplicitAndExecuted(TrxRow row)
    {
        return row.Outcome is "Passed" or "Failed"
            && (row.TestName.Contains("ExplicitTest", StringComparison.Ordinal) || row.TestName.Contains("MixedExplicit(2)", StringComparison.Ordinal));
    }

    private static string Describe(TrxRow row)
    {
        return $"[{row.ClassName}] [{row.TestName}] {row.Outcome}";
    }

    private async Task<(List<TrxRow> Rows, string Output)> RunAsync(string? filter, IReadOnlyDictionary<string, string?>? environment = null)
    {
        var trxPath = Path.Combine(_project.DirectoryPath, $"run{++_runNumber}.trx");
        List<string> arguments = ["test", _project.ProjectPath, "--no-build", "--nologo", "--logger", $"trx;LogFileName={trxPath}"];
        arguments.AddRange(TestRunEngine.BlameHangArguments(240));
        if (filter is not null)
        {
            arguments.Add("--filter");
            arguments.Add(filter);
        }

        var capture = await _project.RunDotnetAsync(arguments, TestContext.CurrentContext.CancellationToken, environment);
        var output = capture.StdOut + capture.StdErr;
        var rows = File.Exists(trxPath) ? ReadTrx(trxPath) : [];
        TestContext.Out.WriteLine($"filter={filter ?? "(none)"} exit={capture.ExitCode} rows={rows.Count}");
        return (rows, output);
    }

    private static List<TrxRow> ReadTrx(string path)
    {
        var document = XDocument.Load(path);
        XNamespace ns = document.Root!.Name.Namespace;
        var classNames = document.Descendants(ns + "UnitTest").ToDictionary(
            u => (string)u.Attribute("id")!,
            u => (string)u.Element(ns + "TestMethod")!.Attribute("className")!,
            StringComparer.Ordinal);

        return document.Descendants(ns + "UnitTestResult")
            .Select(r => new TrxRow(
                (string)r.Attribute("testId")!,
                classNames[(string)r.Attribute("testId")!],
                (string)r.Attribute("testName")!,
                (string)r.Attribute("outcome")!))
            .ToList();
    }

    // DTO-EXEMPT: test-local row of the probe's own TRX reader.
    private sealed record TrxRow(string TestId, string ClassName, string TestName, string Outcome);

    private const string TestSource = """
        using System.Collections.Generic;
        using NUnit.Framework;

        namespace RerunProbe.Tests;

        [TestFixture]
        public class ShapeTests
        {
            [Test]
            public void Plain() => Assert.Fail();

            [TestCase("a,b", 1)]
            public void CommaArgument(string text, int number) => Assert.Fail();

            [TestCase("\\ ( ) & | = ! ~ ; \" %", 1)]
            public void SpecialArgument(string text, int number) => Assert.Fail();

            [TestCase(1, TestName = "Overridden name")]
            public void Overridden(int number) => Assert.Fail();

            private static IEnumerable<TestCaseData> Suffixed()
            {
                yield return new TestCaseData(1).SetName("{m}(LF)");
            }

            [TestCaseSource(nameof(Suffixed))]
            public void SuffixedName(int number) => Assert.Fail();

            private static IEnumerable<TestCaseData> Dotted()
            {
                yield return new TestCaseData(1).SetName("a.b=c");
                yield return new TestCaseData(2).SetName("x / y z");
            }

            [TestCaseSource(nameof(Dotted))]
            public void Renamed(int number) => Assert.Fail();

            [TestCase(1, TestName = "Duplicate")]
            [TestCase(2, TestName = "Duplicate")]
            public void Twins(int number) => Assert.Fail();

            private static readonly int[] Numbers = [7];

            [TestCaseSource(nameof(Numbers))]
            public void FromSource(int number) => Assert.Fail();

            [TestCase(1)]
            [TestCase(2, Explicit = true)]
            public void MixedExplicit(int number) => Assert.Fail();

            [Test]
            [Explicit]
            public void ExplicitTest() => Assert.Fail();
        }

        [TestFixture("x")]
        [TestFixture("y")]
        public class ArgumentFixtureTests
        {
            public ArgumentFixtureTests(string value)
            {
            }

            [Test]
            public void InFixture() => Assert.Fail();
        }

        public class OuterTests
        {
            [TestFixture]
            public class InnerTests
            {
                [Test]
                public void Nested() => Assert.Fail();
            }
        }

        [TestFixture]
        public class CrashTests
        {
            [Test]
            [Order(1)]
            public void FailsOnRequestBeforeTheCrash()
            {
                if (System.Environment.GetEnvironmentVariable("RERUN_PROBE_CRASH") == "1")
                {
                    Assert.Fail();
                }
            }

            [Test]
            [Order(2)]
            public void CrashesOnRequest()
            {
                if (System.Environment.GetEnvironmentVariable("RERUN_PROBE_CRASH") == "1")
                {
                    // Lets the testhost report the earlier result and this test's start before the process dies.
                    System.Threading.Thread.Sleep(5000);
                    System.Environment.FailFast("probe crash");
                }
            }
        }
        """;
}
