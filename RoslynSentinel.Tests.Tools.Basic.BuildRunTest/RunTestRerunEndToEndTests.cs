using System.Globalization;
using System.Text.Json;

using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Tools.Basic.BuildRunTest;

/// <summary>
/// End to end for the rerun of failed tests in <see cref="TestRunEngine"/>: a generated NUnit project whose tests fail once
/// (a marker file records the first attempt) or always, run by the real engine through a fake workspace.
/// </summary>
// KNOWN FLAKE on full/parallel runs (spawns child processes through ChildProcessCapture): disregard a failure here when the change did not touch process spawning; re-run the class alone first.
[TestFixture]
[NonParallelizable]
[Category("OutOfProcess")] // starts dotnet processes and needs a package restore; excluded from RunTest suite "fast" (the default), run with suite "full"
public class RunTestRerunEndToEndTests
{
    private const string ProjectName = "RerunEndToEnd.Tests";
    private const string MarkerVariable = "RERUN_PROBE_MARKERS";
    private const string CountVariable = "RERUN_PROBE_COUNT";

    private GeneratedNUnitProject _project = null!;
    private FakeWorkspaceManager _workspaceManager = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _project = await GeneratedNUnitProject.CreateAsync(ProjectName, TestSource, CancellationToken.None);
        _workspaceManager = DiskProjectsWorkspace.Create(_project.SolutionPath, ProjectName);
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _workspaceManager?.Dispose();
        _project?.Dispose();
    }

    [Test]
    public async Task RunAsync_OneFlakyAndOneBrokenTest_PassesOnlyTheFlakyOneAndKeepsTheFirstRunFilesAsync()
    {
        var result = await RunAsync("FullyQualifiedName~MixedTests");

        Assert.That(result.Outcome, Is.EqualTo(TestRunOutcome.TestsFailed), result.Detail);
        Assert.That((result.TotalCount, result.PassedCount, result.FailedCount), Is.EqualTo((2, 1, 1)));
        Assert.That(result.RerunState, Is.EqualTo(RerunState.Completed), result.RerunNote);
        Assert.That(result.PassedOnRerun!.Select(p => p.TestName), Is.EqualTo(new[] { "RerunEndToEnd.Tests.MixedTests.FailsOnce" }));
        Assert.That(result.ProjectSummaries![0].FailedCount, Is.EqualTo(1));

        var runDirectory = RunDirectory(result);
        var firstRows = TestRunEngine.ParseTrx(Path.Combine(runDirectory, ProjectName + ".trx"));
        Assert.That(firstRows.Count(r => r.Outcome == TestOutcome.Failed), Is.EqualTo(2), "the first run's TRX is not overwritten");
        var rerunRows = TestRunEngine.ParseTrx(Path.Combine(runDirectory, "rerun", ProjectName + ".trx"));
        Assert.That(rerunRows, Has.Count.EqualTo(2));
        Assert.That(File.Exists(Path.Combine(runDirectory, ProjectName + ".console.log")), Is.True);
        Assert.That(File.Exists(Path.Combine(runDirectory, ProjectName + ".rerun.console.log")), Is.True);

        using var summary = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(runDirectory, "summary.json")));
        Assert.That(summary.RootElement.GetProperty("rerunState").GetString(), Is.EqualTo(nameof(RerunState.Completed)));
        var project = summary.RootElement.GetProperty("projects")[0];
        Assert.That(project.GetProperty("passed").GetInt32(), Is.EqualTo(1));
        Assert.That(project.GetProperty("failed").GetInt32(), Is.EqualTo(1));
        Assert.That(project.GetProperty("failures")[0].GetProperty("test").GetString(), Does.EndWith("AlwaysFails"));
        Assert.That(project.GetProperty("passedOnRerun")[0].GetProperty("test").GetString(), Does.EndWith("FailsOnce"));
    }

    [Test]
    public async Task RunAsync_OnlyFlakyTestCasesAndFixtureCases_EndsPassedWithExitCodeZeroAsync()
    {
        var result = await RunAsync("FullyQualifiedName~FlakyOnly");

        Assert.That(result.Outcome, Is.EqualTo(TestRunOutcome.Passed), result.RerunNote ?? result.Detail);
        Assert.That(result.ExitCode, Is.Zero);
        Assert.That((result.TotalCount, result.PassedCount, result.FailedCount), Is.EqualTo((4, 4, 0)));
        Assert.That(result.RerunState, Is.EqualTo(RerunState.Completed));
        Assert.That(result.PassedOnRerun, Has.Count.EqualTo(4));
        Assert.That(result.FailureSummary, Is.Empty);
    }

    [Test]
    public async Task RunAsync_AsManyFailuresAsTheLimit_RerunsThemAsync()
    {
        var result = await RunAsync("FullyQualifiedName~LimitTests", TestRunEngine.MaxFailuresForRerun);

        Assert.That(result.FailedCount, Is.EqualTo(TestRunEngine.MaxFailuresForRerun), result.Detail);
        Assert.That(result.RerunState, Is.EqualTo(RerunState.Completed), result.RerunNote);
        Assert.That(result.PassedOnRerun, Is.Null);
        Assert.That(File.Exists(Path.Combine(RunDirectory(result), "rerun", ProjectName + ".trx")), Is.True);
    }

    [Test]
    public async Task RunAsync_MoreFailuresThanTheLimit_DoesNotRerunAsync()
    {
        var result = await RunAsync("FullyQualifiedName~LimitTests", TestRunEngine.MaxFailuresForRerun + 1);

        Assert.That(result.FailedCount, Is.EqualTo(TestRunEngine.MaxFailuresForRerun + 1), result.Detail);
        Assert.That(result.RerunState, Is.EqualTo(RerunState.OverLimit));
        Assert.That(result.PassedOnRerun, Is.Null);
        Assert.That(Directory.Exists(Path.Combine(RunDirectory(result), "rerun")), Is.False);
    }

    private string RunDirectory(TestRunResult result)
    {
        Assert.That(result.RunFiles, Is.Not.Null);
        return Path.Combine(_project.DirectoryPath, result.RunFiles!.Directory);
    }

    // Each call gets its own marker directory, so a flaky test fails on its first attempt in every test of this fixture.
    private async Task<TestRunResult> RunAsync(string filter, int caseCount = 1)
    {
        var markers = Path.Combine(_project.DirectoryPath, "markers_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(markers);

        // A red run throws; the tests read its result, so both outcomes come back the same way.
        try
        {
            return await new TestRunEngine(_workspaceManager).RunAsync(
                ScopeLevel.project,
                ProjectName,
                filter,
                TestResultsFilter.failed,
                maxDetails: 50,
                timeoutSeconds: 240,
                environment: new Dictionary<string, string>
                {
                    [MarkerVariable] = markers,
                    [CountVariable] = caseCount.ToString(CultureInfo.InvariantCulture),
                },
                cancellationToken: TestContext.CurrentContext.CancellationToken);
        }
        catch (TestRunFailedException ex)
        {
            return ex.Result;
        }
    }

    private const string TestSource = """
        using System.Security.Cryptography;
        using System.Text;
        using NUnit.Framework;

        namespace RerunEndToEnd.Tests;

        internal static class Flaky
        {
            public static void FailOnce()
            {
                var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(TestContext.CurrentContext.Test.FullName)));
                var marker = Path.Combine(Environment.GetEnvironmentVariable("RERUN_PROBE_MARKERS")!, key);
                if (!File.Exists(marker))
                {
                    File.WriteAllText(marker, "attempted");
                    Assert.Fail("first attempt");
                }
            }
        }

        [TestFixture]
        public class MixedTests
        {
            [Test]
            public void FailsOnce() => Flaky.FailOnce();

            [Test]
            public void AlwaysFails() => Assert.Fail("always");
        }

        [TestFixture]
        public class FlakyOnlyCaseTests
        {
            [TestCase("a,b", 1)]
            [TestCase("(x|y)&!z=~", 2)]
            public void FailsOnce(string text, int number) => Flaky.FailOnce();
        }

        [TestFixture("x")]
        [TestFixture("y")]
        public class FlakyOnlyFixtureTests
        {
            public FlakyOnlyFixtureTests(string argument)
            {
            }

            [Test]
            public void FailsOnce() => Flaky.FailOnce();
        }

        [TestFixture]
        public class LimitTests
        {
            public static IEnumerable<int> Numbers() =>
                Enumerable.Range(1, int.Parse(Environment.GetEnvironmentVariable("RERUN_PROBE_COUNT") ?? "1"));

            [TestCaseSource(nameof(Numbers))]
            public void AlwaysFails(int number) => Assert.Fail("always");
        }
        """;
}
