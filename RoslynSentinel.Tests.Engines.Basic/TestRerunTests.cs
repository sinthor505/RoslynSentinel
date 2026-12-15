using System.Xml.Linq;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Data;
using RoslynSentinel.Engines.BuildTest;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
public class TestRerunTests
{
    private static TestCaseResult Row(string testName, TestOutcome outcome = TestOutcome.Failed, string? className = "N.C", string? testId = null) =>
        new(testName, outcome, TimeSpan.Zero, outcome == TestOutcome.Failed ? "boom\r\nmore" : null, null, ClassName: className)
        {
            TestId = testId ?? testName,
        };

    private static TestRunResult FirstRun(params TestCaseResult[] rows) =>
        new(
            Outcome: TestRunOutcome.TestsFailed,
            ExitCode: 1,
            TotalCount: rows.Length,
            PassedCount: rows.Count(r => r.Outcome == TestOutcome.Passed),
            FailedCount: rows.Count(r => r.Outcome == TestOutcome.Failed),
            SkippedCount: 0,
            FailureSummary: [],
            Results: [.. rows],
            StdoutTail: null,
            StderrTail: null,
            Duration: TimeSpan.Zero);

    [TestCase("N.C", "Plain", "FullyQualifiedName~N.C.Plain")]
    [TestCase("N.C", "Cases(\"a,b\",1)", "FullyQualifiedName~N.C.Cases")]
    [TestCase("N.C", "N.C.Qualified(x: 1)", "FullyQualifiedName~N.C.Qualified")]
    [TestCase("N.C", "x / y z", "FullyQualifiedName~N.C")]
    [TestCase("N.C", "a.b=c", "FullyQualifiedName~N.C")]
    [TestCase("N.C", "(LF)", "FullyQualifiedName~N.C")]
    [TestCase("N.Fixture(UsingStatic)", "Plain", "FullyQualifiedName~N.Fixture")]
    [TestCase("N.Generic<T>", "Plain", "FullyQualifiedName~N.Generic")]
    [TestCase("N.Outer+Nested", "Plain", "FullyQualifiedName~N.Outer+Nested.Plain")]
    [TestCase("N.Bad Name", "Plain", null)]
    [TestCase(null, "Plain", null)]
    public void Term_PerNameShape(string? className, string testName, string? expected)
    {
        Assert.That(TestRerun.Term(Row(testName, className: className)), Is.EqualTo(expected));
    }

    [Test]
    public void ComposeFilter_DeduplicatesAndJoinsTerms()
    {
        var rows = new[] { Row("A(1)"), Row("A(2)"), Row("B") };

        Assert.That(TestRerun.ComposeFilter(rows, null), Is.EqualTo("FullyQualifiedName~N.C.A|FullyQualifiedName~N.C.B"));
    }

    [Test]
    public void ComposeFilter_AndsTheEffectiveFilter()
    {
        var filter = TestRerun.ComposeFilter([Row("A"), Row("B")], "TestCategory!=OutOfProcess");

        Assert.That(filter, Is.EqualTo("(TestCategory!=OutOfProcess)&(FullyQualifiedName~N.C.A|FullyQualifiedName~N.C.B)"));
    }

    [Test]
    public void ComposeFilter_NoTerms_IsNull()
    {
        Assert.That(TestRerun.ComposeFilter([Row("A", className: null)], "Name~X"), Is.Null);
    }

    [TestCase("N.C", "A", "N.C.A")]
    [TestCase("N.C", "N.C.A", "N.C.A")]
    [TestCase(null, "A", "A")]
    public void QualifiedName_AddsTheClassOnce(string? className, string testName, string expected)
    {
        Assert.That(TestRerun.QualifiedName(Row(testName, className: className)), Is.EqualTo(expected));
    }

    [Test]
    public void Apply_PassedOnRerun_TurnsTheRunGreen()
    {
        var first = FirstRun(Row("A"), Row("B", TestOutcome.Passed));
        var passedOnRerun = new List<RerunPass>();

        var result = TestRerun.Apply("P", first, [Row("A", TestOutcome.Passed)], passedOnRerun, out var unmatched);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(TestRunOutcome.Passed));
            Assert.That(result.ExitCode, Is.Zero);
            Assert.That((result.TotalCount, result.PassedCount, result.FailedCount), Is.EqualTo((2, 2, 0)));
            Assert.That(result.Results[0].Outcome, Is.EqualTo(TestOutcome.Passed));
            Assert.That(result.Results[0].ErrorMessage, Is.Null);
            Assert.That(result.FailureSummary, Is.Empty);
            Assert.That(passedOnRerun, Is.EqualTo(new[] { new RerunPass("P", "N.C.A", "boom") }));
            Assert.That(unmatched, Is.Zero);
        });
    }

    [Test]
    public void Apply_OneOfTwoPasses_StaysTestsFailed()
    {
        var first = FirstRun(Row("A"), Row("B"));
        var passedOnRerun = new List<RerunPass>();

        var result = TestRerun.Apply("P", first, [Row("A", TestOutcome.Passed), Row("B")], passedOnRerun, out var unmatched);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(TestRunOutcome.TestsFailed));
            Assert.That(result.ExitCode, Is.EqualTo(1));
            Assert.That((result.PassedCount, result.FailedCount), Is.EqualTo((1, 1)));
            Assert.That(result.FailureSummary.Sum(g => g.Count), Is.EqualTo(1));
            Assert.That(passedOnRerun, Has.Count.EqualTo(1));
            Assert.That(unmatched, Is.Zero);
        });
    }

    [TestCase(TestOutcome.Failed)]
    [TestCase(TestOutcome.Skipped)]
    [TestCase(TestOutcome.NotExecuted)]
    public void Apply_RerunDidNotPass_KeepsTheFailure(TestOutcome rerunOutcome)
    {
        var passedOnRerun = new List<RerunPass>();

        var result = TestRerun.Apply("P", FirstRun(Row("A")), [Row("A", rerunOutcome)], passedOnRerun, out var unmatched);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(TestRunOutcome.TestsFailed));
            Assert.That(result.FailedCount, Is.EqualTo(1));
            Assert.That(passedOnRerun, Is.Empty);
            Assert.That(unmatched, Is.Zero);
        });
    }

    [Test]
    public void Apply_NoRerunRow_KeepsTheFailureAndCountsItUnmatched()
    {
        var passedOnRerun = new List<RerunPass>();

        var result = TestRerun.Apply("P", FirstRun(Row("A")), [Row("Other", TestOutcome.Passed)], passedOnRerun, out var unmatched);

        Assert.Multiple(() =>
        {
            Assert.That(result.FailedCount, Is.EqualTo(1));
            Assert.That(passedOnRerun, Is.Empty);
            Assert.That(unmatched, Is.EqualTo(1));
        });
    }

    [TestCase(1, TestOutcome.Passed)]
    [TestCase(2, TestOutcome.Failed)]
    public void Apply_DuplicateKeysWithOneDoubtfulRow_KeepsTheFailure(int rerunRowCount, TestOutcome lastOutcome)
    {
        var first = FirstRun(Row("A"), Row("A", TestOutcome.Passed));
        var rerun = Enumerable.Range(0, rerunRowCount)
            .Select(i => Row("A", i == rerunRowCount - 1 ? lastOutcome : TestOutcome.Passed))
            .ToList();
        var passedOnRerun = new List<RerunPass>();

        var result = TestRerun.Apply("P", first, rerun, passedOnRerun, out _);

        // With one row the count is short; with two, the last one failed.
        Assert.That(result.FailedCount, Is.EqualTo(1));
    }

    [Test]
    public void Apply_TearDownEntry_IsRunError()
    {
        var tearDown = new GroupedCountSummary(Signature: TestRunEngine.TearDownFailureSignaturePrefix + "N.Setup: x", Count: 1, ExampleRef: "N.Setup");
        var first = FirstRun(Row("A")) with { FailureSummary = [tearDown] };

        var result = TestRerun.Apply("P", first, [Row("A", TestOutcome.Passed)], [], out _);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(TestRunOutcome.RunError));
            Assert.That(result.ExitCode, Is.EqualTo(1));
            Assert.That(result.FailedCount, Is.Zero);
            Assert.That(result.FailureSummary, Is.EqualTo(new[] { tearDown }));
            Assert.That(result.Detail, Is.Not.Null);
        });
    }

    [Test]
    public void Apply_FirstRunErrored_IsUnchanged()
    {
        var first = FirstRun(Row("A")) with { Outcome = TestRunOutcome.RunError };

        var result = TestRerun.Apply("P", first, [Row("A", TestOutcome.Passed)], [], out var unmatched);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.SameAs(first));
            Assert.That(unmatched, Is.EqualTo(1));
        });
    }

    [Test]
    public void ParseTrx_SetsClassNameAndTestId()
    {
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        var doc = new XDocument(
            new XElement(
                ns + "TestRun",
                new XElement(
                    ns + "Results",
                    new XElement(ns + "UnitTestResult", new XAttribute("testId", "id-1"), new XAttribute("testName", "A"), new XAttribute("outcome", "Passed"))),
                new XElement(
                    ns + "TestDefinitions",
                    new XElement(
                        ns + "UnitTest",
                        new XAttribute("id", "id-1"),
                        new XElement(ns + "TestMethod", new XAttribute("className", "N.C"), new XAttribute("name", "A"))))));
        var trxPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("n") + ".trx");

        try
        {
            File.WriteAllText(trxPath, doc.ToString());
            var row = TestRunEngine.ParseTrx(trxPath).Single();

            Assert.That((row.ClassName, row.TestId), Is.EqualTo(("N.C", "id-1")));
        }
        finally
        {
            File.Delete(trxPath);
        }
    }
}
