using System.Text.Json;
using RoslynSentinel.Common;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Engines.BuildTest;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
public class TestRunFileStoreTests
{
    private static readonly DateTime StartedUtc = new DateTime(2026, 11, 20, 12, 30, 45, DateTimeKind.Utc);

    private string _tempRoot = null!;

    [SetUp]
    public void SetUp()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(_tempRoot);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private string Full(string relative) => Path.Combine(_tempRoot, relative);

    private static TestCaseResult Row(string name, TestOutcome outcome, string? message = null, string? stack = null, string? output = null) =>
        new(name, outcome, TimeSpan.FromSeconds(1), message, stack, output, ClassName: "Sample.Tests", ProjectName: "Sample");

    private static TestRunRecord Record(TestRunFileStore store) =>
        new(store.RunId, StartedUtc, "abc123", ToolScope.solution, null, TestSuite.full, "Name~A");

    [Test]
    public async Task ResultsFileHasOneRowPerLineFailedFirst()
    {
        var store = await TestRunFileStore.CreateAsync(_tempRoot, StartedUtc);
        var rows = store.AssignDetailFiles(
        [
            Row("Passes", TestOutcome.Passed, output: "first line\nsecond line"),
            Row("Fails", TestOutcome.Failed, "boom\nmore"),
        ]);

        var files = await store.WriteAsync(Record(store), rows);

        Assert.That(files, Is.Not.Null);
        var lines = await File.ReadAllLinesAsync(Full(files!.ResultsFile));
        Assert.That(lines, Has.Length.EqualTo(4));
        Assert.That(lines[0], Is.EqualTo("["));
        Assert.That(lines[3], Is.EqualTo("]"));
        using var failed = JsonDocument.Parse(lines[1].TrimEnd(','));
        using var passed = JsonDocument.Parse(lines[2]);
        Assert.Multiple(() =>
        {
            Assert.That(failed.RootElement.GetProperty("testName").GetString(), Is.EqualTo("Fails"));
            Assert.That(failed.RootElement.GetProperty("outcome").GetString(), Is.EqualTo(nameof(TestOutcome.Failed)));
            Assert.That(failed.RootElement.GetProperty("detailFile").GetString(), Is.EqualTo(rows[1].DetailFile));
            Assert.That(passed.RootElement.GetProperty("output").GetString(), Is.EqualTo("first line\nsecond line"));
            Assert.That(passed.RootElement.TryGetProperty("errorMessage", out _), Is.False);
            Assert.That(rows[0].DetailFile, Is.Null);
        });
    }

    [Test]
    public async Task FailureFileHoldsFullMessage()
    {
        var message = new string('m', 20000);
        var store = await TestRunFileStore.CreateAsync(_tempRoot, StartedUtc);
        var rows = store.AssignDetailFiles([Row("Fails", TestOutcome.Failed, message, "at Sample.Fails()", "printed")]);
        await store.WriteConsoleLogAsync("Sample", "out text", "err text");

        var files = await store.WriteAsync(Record(store), rows);

        Assert.That(files, Is.Not.Null);
        Assert.That(rows[0].DetailFile, Is.EqualTo(files!.FailureDirectory + "/001.txt"));
        var failure = await File.ReadAllTextAsync(Full(rows[0].DetailFile!));
        var log = await File.ReadAllTextAsync(Full(files.ConsoleLogs.Single()));
        Assert.Multiple(() =>
        {
            Assert.That(failure, Does.Contain(message));
            Assert.That(failure, Does.Contain("Sample.Tests"));
            Assert.That(failure, Does.Contain("at Sample.Fails()"));
            Assert.That(failure, Does.Contain("printed"));
            Assert.That(files.ConsoleLogs.Single(), Does.EndWith("/Sample.console.log"));
            Assert.That(log.IndexOf("out text", StringComparison.Ordinal), Is.GreaterThanOrEqualTo(0).And.LessThan(log.IndexOf("err text", StringComparison.Ordinal)));
        });
    }

    [Test]
    public async Task WritesGitIgnoreAndRunStamp()
    {
        var store = await TestRunFileStore.CreateAsync(_tempRoot, StartedUtc);

        var files = await store.WriteAsync(Record(store), []);

        Assert.That(files, Is.Not.Null);
        var testRuns = RuntimeStateRetention.TestRunsDirectory(_tempRoot);
        using var stamp = JsonDocument.Parse(await File.ReadAllTextAsync(Full(files!.Directory + "/run.json")));
        var gitIgnore = await File.ReadAllTextAsync(Path.Combine(testRuns, ".gitignore"));
        Assert.Multiple(() =>
        {
            Assert.That(store.RunId, Does.Match("^20261120T123045Z_[0-9a-f]{8}$"));
            Assert.That(files.Directory, Is.EqualTo(".roslynsentinel/testruns/" + store.RunId));
            Assert.That(Directory.Exists(Full(files.FailureDirectory)), Is.True);
            Assert.That(gitIgnore.Trim(), Is.EqualTo("*"));
            Assert.That(stamp.RootElement.GetProperty("runId").GetString(), Is.EqualTo(store.RunId));
            Assert.That(stamp.RootElement.GetProperty("commit").GetString(), Is.EqualTo("abc123"));
            Assert.That(stamp.RootElement.GetProperty("scope").GetString(), Is.EqualTo(nameof(ToolScope.solution)));
            Assert.That(stamp.RootElement.GetProperty("suite").GetString(), Is.EqualTo(nameof(TestSuite.full)));
            Assert.That(stamp.RootElement.TryGetProperty("scopeName", out _), Is.False);
        });
    }

    [Test]
    public async Task UnwritableRootReturnsCauseWithoutThrowing()
    {
        // A file where the solution root folder should be makes every directory creation fail.
        var notAFolder = Full("root.txt");
        await File.WriteAllTextAsync(notAFolder, "x");

        var store = await TestRunFileStore.CreateAsync(notAFolder, StartedUtc);
        await store.WriteConsoleLogAsync("Sample", "out", "err");
        var rows = store.AssignDetailFiles([Row("Fails", TestOutcome.Failed, "boom")]);
        var files = await store.WriteAsync(Record(store), rows);
        var rootless = await TestRunFileStore.CreateAsync(null, StartedUtc);

        Assert.Multiple(() =>
        {
            Assert.That(files, Is.Null);
            Assert.That(rows[0].DetailFile, Is.Null);
            Assert.That(store.FailureCause, Is.Not.Null.And.Not.Contains(_tempRoot));
            Assert.That(rootless.FailureCause, Is.Not.Null);
        });
    }
}
