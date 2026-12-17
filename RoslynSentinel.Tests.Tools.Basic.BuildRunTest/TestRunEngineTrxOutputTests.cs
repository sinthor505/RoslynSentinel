using System.Xml.Linq;
using RoslynSentinel.Engines.BuildTest;

namespace RoslynSentinel.Tests.Tools.Basic.BuildRunTest;

[TestFixture]
public class TestRunEngineTrxOutputTests
{
    private static string BuildTrxWithTest(
        string testName,
        string outcome,
        string? stdOut = null,
        string? errorMessage = null,
        string? errorStackTrace = null)
    {
        var ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        var output = new XElement(XName.Get("Output", ns));
        if (stdOut != null)
        {
            output.Add(new XElement(XName.Get("StdOut", ns), stdOut));
        }
        if (errorMessage != null || errorStackTrace != null)
        {
            var errorInfo = new XElement(XName.Get("ErrorInfo", ns));
            if (errorMessage != null)
            {
                errorInfo.Add(new XElement(XName.Get("Message", ns), errorMessage));
            }
            if (errorStackTrace != null)
            {
                errorInfo.Add(new XElement(XName.Get("StackTrace", ns), errorStackTrace));
            }
            output.Add(errorInfo);
        }

        var testResult = new XElement(
            XName.Get("UnitTestResult", ns),
            new XAttribute("testName", testName),
            new XAttribute("outcome", outcome),
            new XAttribute("duration", "00:00:01"),
            output);

        var doc = new XDocument(
            new XElement(
                XName.Get("TestRun", ns),
                new XElement(XName.Get("Results", ns), testResult)));

        return doc.ToString();
    }

    [Test]
    public void ParseTrx_FailedTestWithStdOut_CarriesOutput()
    {
        var trxContent = BuildTrxWithTest("TestA", "Failed", stdOut: "test output\nmarker-123");
        var trxPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("n") + ".trx");

        try
        {
            File.WriteAllText(trxPath, trxContent);
            var results = TestRunEngine.ParseTrx(trxPath);

            Assert.That(results, Has.Count.EqualTo(1));
            Assert.That(results[0].Outcome, Is.EqualTo(TestOutcome.Failed));
            Assert.That(results[0].Output, Is.Not.Null.And.Contains("marker-123"));
        }
        finally
        {
            File.Delete(trxPath);
        }
    }

    [Test]
    public void ParseTrx_KeepsOutputOfPassedRows()
    {
        var trxContent = BuildTrxWithTest("TestB", "Passed", stdOut: "some output");
        var trxPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("n") + ".trx");

        try
        {
            File.WriteAllText(trxPath, trxContent);
            var results = TestRunEngine.ParseTrx(trxPath);

            Assert.That(results, Has.Count.EqualTo(1));
            Assert.That(results[0].Outcome, Is.EqualTo(TestOutcome.Passed));
            Assert.That(results[0].Output, Is.EqualTo("some output"));
        }
        finally
        {
            File.Delete(trxPath);
        }
    }

    [Test]
    public void ParseTrx_FailedTestWithoutStdOut_OutputIsNull()
    {
        var trxContent = BuildTrxWithTest("TestC", "Failed", stdOut: null, errorMessage: "boom");
        var trxPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("n") + ".trx");

        try
        {
            File.WriteAllText(trxPath, trxContent);
            var results = TestRunEngine.ParseTrx(trxPath);

            Assert.That(results, Has.Count.EqualTo(1));
            Assert.That(results[0].Outcome, Is.EqualTo(TestOutcome.Failed));
            Assert.That(results[0].Output, Is.Null);
            Assert.That(results[0].ErrorMessage, Is.EqualTo("boom"));
        }
        finally
        {
            File.Delete(trxPath);
        }
    }

    [Test]
    public void ParseTrx_FailedTestWithWhitespaceOnlyStdOut_OutputIsNull()
    {
        var trxContent = BuildTrxWithTest("TestD", "Failed", stdOut: "   \n\t  ");
        var trxPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("n") + ".trx");

        try
        {
            File.WriteAllText(trxPath, trxContent);
            var results = TestRunEngine.ParseTrx(trxPath);

            Assert.That(results, Has.Count.EqualTo(1));
            Assert.That(results[0].Outcome, Is.EqualTo(TestOutcome.Failed));
            Assert.That(results[0].Output, Is.Null);
        }
        finally
        {
            File.Delete(trxPath);
        }
    }

    [Test]
    public void ParseTrx_FailedTestWithLargeStdOut_IsKeptUncapped()
    {
        var largeOutput = new string('x', 5000);
        var trxContent = BuildTrxWithTest("TestE", "Failed", stdOut: largeOutput);
        var trxPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("n") + ".trx");

        try
        {
            File.WriteAllText(trxPath, trxContent);
            var results = TestRunEngine.ParseTrx(trxPath);

            Assert.That(results, Has.Count.EqualTo(1));
            Assert.That(results[0].Outcome, Is.EqualTo(TestOutcome.Failed));
            Assert.That(results[0].Output, Is.EqualTo(largeOutput));
        }
        finally
        {
            File.Delete(trxPath);
        }
    }

    [Test]
    public void ParseTrx_ReadsClassName()
    {
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        var doc = new XDocument(
            new XElement(
                ns + "TestRun",
                new XElement(
                    ns + "Results",
                    new XElement(ns + "UnitTestResult", new XAttribute("testId", "id-1"), new XAttribute("testName", "Defined"), new XAttribute("outcome", "Passed")),
                    new XElement(ns + "UnitTestResult", new XAttribute("testId", "id-2"), new XAttribute("testName", "Undefined"), new XAttribute("outcome", "Passed"))),
                new XElement(
                    ns + "TestDefinitions",
                    new XElement(
                        ns + "UnitTest",
                        new XAttribute("id", "id-1"),
                        new XElement(ns + "TestMethod", new XAttribute("className", "Some.Namespace.SomeTests"), new XAttribute("name", "Defined"))))));
        var trxPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("n") + ".trx");

        try
        {
            File.WriteAllText(trxPath, doc.ToString());
            var results = TestRunEngine.ParseTrx(trxPath);

            Assert.That(results.Select(r => r.ClassName), Is.EqualTo(new[] { "Some.Namespace.SomeTests", null }));
        }
        finally
        {
            File.Delete(trxPath);
        }
    }

    [Test]
    public void OrderProjectSummaries_IncompleteThenFailed()
    {
        static ProjectTestSummary Summary(string name, TestRunOutcome outcome) => new(name, outcome, 0, 0, 0, 0, null);

        var ordered = TestRunEngine.OrderProjectSummaries(
        [
            Summary("Passed", TestRunOutcome.Passed),
        Summary("Failed", TestRunOutcome.TestsFailed),
        Summary("RunError", TestRunOutcome.RunError),
        Summary("NoMatch", TestRunOutcome.NoTestsMatched),
        Summary("TimedOut", TestRunOutcome.TimedOut),
    ]);

        Assert.That(ordered.Select(s => s.ProjectName), Is.EqualTo(new[] { "RunError", "TimedOut", "Failed", "Passed", "NoMatch" }));
    }

    [Test]
    public void ParseTrx_ErrorMessageAndStackTraceStillPopulated_AlongsideOutput()
    {
        var trxContent = BuildTrxWithTest(
            "TestF",
            "Failed",
            stdOut: "captured output",
            errorMessage: "AssertionError",
            errorStackTrace: "at MyTest()");
        var trxPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("n") + ".trx");

        try
        {
            File.WriteAllText(trxPath, trxContent);
            var results = TestRunEngine.ParseTrx(trxPath);

            Assert.That(results, Has.Count.EqualTo(1));
            Assert.That(results[0].Output, Is.Not.Null.And.Contains("captured output"));
            Assert.That(results[0].ErrorMessage, Is.EqualTo("AssertionError"));
            Assert.That(results[0].ErrorStackTrace, Is.EqualTo("at MyTest()"));
        }
        finally
        {
            File.Delete(trxPath);
        }
    }
}
