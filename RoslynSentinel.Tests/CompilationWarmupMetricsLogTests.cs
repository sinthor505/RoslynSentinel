using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.CompilationWarmup;

namespace RoslynSentinel.Tests;

[TestFixture]
public class CompilationWarmupMetricsLogTests
{
    private static readonly string Header = "utc,trigger,depth,state,startedUtc,projectsCompiled,treesBound,compilationsMs,modelsMs,workspaceVersion,pid,serverVersion";
    private static readonly TimeSpan WaitBound = TimeSpan.FromSeconds(5);
    private static readonly string SolutionRoot = Path.Combine(Path.GetTempPath(), "CompilationWarmupMetricsLogTests");
    private static readonly DateTime StartedUtc = new(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc);

    private string _root = null!;
    private string _dir = null!;
    private string _path = null!;

    [SetUp]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), "CompilationWarmupMetricsLogTests", Guid.NewGuid().ToString("N"));
        _dir = Path.Combine(_root, "metrics");
        _path = Path.Combine(_dir, "warmup-passes.csv");
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Test]
    public void Append_WritesHeaderAndOneRow()
    {
        var log = new CompilationWarmupMetricsLog(_dir);

        Assert.That(log.Append(null, CompletedSnapshot()), Is.True);

        var lines = ReadLines();
        Assert.That(lines, Has.Length.EqualTo(2));
        Assert.That(lines[0], Is.EqualTo(Header));
        var fields = lines[1].Split(',');
        Assert.That(fields, Has.Length.EqualTo(12));
        Assert.That(fields[1], Is.EqualTo("Load"));
        Assert.That(fields[2], Is.EqualTo("Models"));
        Assert.That(fields[3], Is.EqualTo("Completed"));
        Assert.That(fields[4], Is.EqualTo("2026-11-30T10:00:00.0000000Z"));
        Assert.That(fields[5..9], Is.EqualTo(new[] { "3", "6", "120", "340" }));
        Assert.That(fields[9], Is.EqualTo("7"));
        Assert.That(fields[10], Is.EqualTo(Environment.ProcessId.ToString()));
    }

    [Test]
    public void SecondAppend_AddsRowWithoutSecondHeader()
    {
        var log = new CompilationWarmupMetricsLog(_dir);
        log.Append(null, CompletedSnapshot());
        log.Append(null, new CompilationWarmupSnapshot(CompilationWarmupState.Cancelled, CompilationWarmupTrigger.Reload, CompilationWarmupDepth.Compilations, StartedUtc, 2, null));

        var lines = ReadLines();
        Assert.That(lines, Has.Length.EqualTo(3));
        Assert.That(lines.Count(line => line == Header), Is.EqualTo(1));
        Assert.That(lines[2].Split(',')[3], Is.EqualTo("Cancelled"));
    }

    [Test]
    public void NullTriggerAndResult_WriteEmptyFieldsAndKeepColumnCount()
    {
        var log = new CompilationWarmupMetricsLog(_dir);

        log.Append(null, new CompilationWarmupSnapshot(CompilationWarmupState.NotRun, null, CompilationWarmupDepth.Off, null, 0, null));

        var lines = ReadLines();
        Assert.That(lines, Has.Length.EqualTo(2));
        var expectedColumns = lines[0].Split(',').Length;
        foreach (var line in lines)
        {
            Assert.That(line.Split(',').Length, Is.EqualTo(expectedColumns));
        }

        var fields = lines[1].Split(',');
        Assert.That(fields[1], Is.Empty);
        Assert.That(fields[4], Is.Empty);
        Assert.That(fields[5..9], Is.All.Empty);
    }

    [Test]
    public void UnwritableTarget_ReturnsFalseWithoutThrowing()
    {
        Directory.CreateDirectory(_root);
        var blocker = Path.Combine(_root, "blocker");
        File.WriteAllText(blocker, "not a directory");
        var log = new CompilationWarmupMetricsLog(Path.Combine(blocker, "metrics"));

        Assert.That(log.Append(null, CompletedSnapshot()), Is.False);
    }

    [Test]
    public void HeldThenReleased_RetriesAndWritesRow()
    {
        Directory.CreateDirectory(_dir);
        var hold = new FileStream(_path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var sleepCount = 0;
        var log = new CompilationWarmupMetricsLog(_dir, _ =>
        {
            sleepCount++;
            if (sleepCount == 2)
            {
                hold.Dispose();
            }
        });

        try
        {
            Assert.That(log.Append(null, CompletedSnapshot()), Is.True);
        }
        finally
        {
            hold.Dispose();
        }

        Assert.That(sleepCount, Is.EqualTo(2));
        Assert.That(ReadLines(), Has.Length.EqualTo(2));
    }

    [Test]
    public void HeldForAllAttempts_ReturnsFalseAfterFourSleeps()
    {
        Directory.CreateDirectory(_dir);
        using var hold = new FileStream(_path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var sleepCount = 0;
        var log = new CompilationWarmupMetricsLog(_dir, _ => sleepCount++);

        Assert.That(log.Append(null, CompletedSnapshot()), Is.False);
        Assert.That(sleepCount, Is.EqualTo(4));
    }

    [Test]
    public async Task Coordinator_AppendsCompletedRowForFinishedPass()
    {
        var log = new CompilationWarmupMetricsLog(_dir);
        var coordinator = new CompilationWarmupCoordinator(new FakePass(), new CompilationWarmupSettings(CompilationWarmupDepth.Models, false, 0), NullLogger<CompilationWarmupCoordinator>.Instance, log);
        try
        {
            coordinator.OnSolutionLoaded(NewSolution(), 1);

            var lines = await WaitForRowsAsync(2);
            Assert.That(lines[1].Split(',')[3], Is.EqualTo("Completed"));
        }
        finally
        {
            coordinator.OnManagerDisposed();
        }
    }

    private static CompilationWarmupSnapshot CompletedSnapshot() => new(
        CompilationWarmupState.Completed,
        CompilationWarmupTrigger.Load,
        CompilationWarmupDepth.Models,
        StartedUtc,
        7,
        new CompilationWarmupResult(3, 6, 120, 340));

    private static Solution NewSolution() => TestSolutionBuilder.CreateSolution(
        SolutionRoot,
        new TestProjectSpec("Proj", [], [new TestSourceFile("A.cs", "public class A { }")]));

    private string ReadText()
    {
        if (!File.Exists(_path))
        {
            return string.Empty;
        }

        // The writer may still hold its write handle; File.ReadAllText would refuse to share with it.
        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private string[] ReadLines() => SplitLines(ReadText());

    private static string[] SplitLines(string text) => text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

    // Polls the file until the expected number of complete rows is present; the coordinator exposes no write signal.
    private async Task<string[]> WaitForRowsAsync(int rows)
    {
        var deadline = DateTime.UtcNow + WaitBound;
        string text;
        while (!(text = ReadText()).EndsWith("\r\n", StringComparison.Ordinal) || SplitLines(text).Length < rows)
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Metrics log did not reach {rows} rows within {WaitBound}.");
            }

            await Task.Delay(5);
        }

        return SplitLines(text);
    }

    /// <summary>Pass seam that returns a fixed result at once.</summary>
    private sealed class FakePass : ICompilationWarmupPass
    {
        public Task<CompilationWarmupResult> RunAsync(Solution solution, CompilationWarmupDepth depth, Action<CompilationWarmupState> onStageStarted, CancellationToken cancellationToken)
            => Task.FromResult(new CompilationWarmupResult(3, 6, 120, 340));
    }
}
