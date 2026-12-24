using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Advanced.Migration;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;

#pragma warning disable CS8618

namespace RoslynSentinel.Tests.Asyncify;

/// <summary>
/// Cancellation of the batch loops: a batch cancelled before any write throws; one cancelled after a write returns
/// its result with <see cref="AsyncBatchEngine.CancelledStopReason"/>. Cancel points are synchronous, never timed.
/// </summary>
[TestFixture]
[Category("AsyncBatchEngine")]
public class AsyncBatchEngineCancellationTests
{
    private FakeWorkspaceManager _workspaceManager;
    private AsyncBatchEngine _batchEngine;
    private string _tempDir;

    private const string BridgeCandidateSource = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;

        public class TripService
        {
            [MigrationCandidate("AsyncBridgeCandidate", Score = 80, Reason = "calls-CommonSearch:80", FlaggedDate = "2026-06-01")]
            public int GetTrips(int companyId)
            {
                return companyId;
            }
        }

        internal sealed class MigrationCandidateAttribute : System.Attribute
        {
            public MigrationCandidateAttribute(string p) {}
            public int Score { get; set; }
            public string? Reason { get; set; }
            public string? FlaggedDate { get; set; }
        }
        """;

    private const string SecondBridgeCandidateSource = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;

        public class RegionService
        {
            [MigrationCandidate("AsyncBridgeCandidate", Score = 70, Reason = "calls-CommonSearch:70", FlaggedDate = "2026-06-01")]
            public int GetRegions(int companyId)
            {
                return companyId;
            }
        }
        """;

    private const string BridgeWrapperSource = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;

        public static class DataHelper
        {
            [Obsolete("Asyncify-bridge: call GetDataAsync instead.", false)]
            public static string GetData(int id) { return GetDataAsync(id).GetAwaiter().GetResult(); }

            public static async Task<string> GetDataAsync(int id, CancellationToken cancellationToken = default)
            { await Task.Delay(1, cancellationToken); return string.Empty; }

            [Obsolete("Asyncify-bridge: call GetNameAsync instead.", false)]
            public static string GetName(int id) { return GetNameAsync(id).GetAwaiter().GetResult(); }

            public static async Task<string> GetNameAsync(int id, CancellationToken cancellationToken = default)
            { await Task.Delay(1, cancellationToken); return string.Empty; }
        }
        """;

    [SetUp]
    public void SetUp()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _tempDir = Path.Combine(Path.GetTempPath(), "AsyncBatchEngineCancellationTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _workspaceManager.SolutionPath = Path.Combine(_tempDir, "Test.sln");

        var validationEngine = Support.Basic.TestEngines.ValidationEngine(
            _workspaceManager, Support.Basic.TestEngines.DiffEngine(), NullLogger<ValidationEngine>.Instance);
        _batchEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AsyncBatchEngine(
            _workspaceManager,
            RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AsyncOptimizationEngine(_workspaceManager),
            validationEngine,
            RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AntiPatternEngine(_workspaceManager),
            new MigrationLedger(),
            NullLogger<AsyncBatchEngine>.Instance);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager.Dispose();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Test, CancelAfter(60000)]
    public async Task RunBridgeBatch_CancelledAfterFirstBridge_ReturnsCancelled()
    {
        SetSources(("TripService.cs", BridgeCandidateSource), ("RegionService.cs", SecondBridgeCandidateSource));
        using var cts = new CancellationTokenSource();

        var result = await _batchEngine.RunBridgeBatchAsync(progress: CancelAfterFirstWrite(cts), cancellationToken: cts.Token);

        Assert.That(result.StopReason, Is.EqualTo(AsyncBatchEngine.CancelledStopReason));
        Assert.That(result.Applied, Has.Count.EqualTo(1));
        Assert.That(result.Skipped, Is.Empty);
        Assert.That(await TextOf("RegionService.cs"), Does.Not.Contain("NeedsManualReview"));
    }

    [Test, CancelAfter(60000)]
    public async Task PropagateCtBatch_DryRunCancelled_Throws()
    {
        SetSources(("First.cs", PropagateSource("First")));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.CatchAsync<OperationCanceledException>(() => _batchEngine.PropagateCancellationTokenBatchAsync(
            PropagateInput(dryRun: true, "First.cs"), cancellationToken: cts.Token));
    }

    [Test, CancelAfter(60000)]
    public async Task PropagateCtBatch_CancelledAfterFirstWrite_ReturnsCancelled()
    {
        SetSources(("First.cs", PropagateSource("First")), ("Second.cs", PropagateSource("Second")));
        using var cts = new CancellationTokenSource();

        var result = await _batchEngine.PropagateCancellationTokenBatchAsync(
            PropagateInput(dryRun: false, "First.cs", "Second.cs"), CancelAfterFirstWrite(cts), cts.Token);

        Assert.That(result.StopReason, Is.EqualTo(AsyncBatchEngine.CancelledStopReason));
        Assert.That(result.RemainingFiles, Is.EqualTo(1));
        Assert.That(result.Failed, Is.Empty);
        Assert.That(await TextOf("First.cs"), Is.Not.EqualTo(PropagateSource("First")));
        Assert.That(await TextOf("Second.cs"), Is.EqualTo(PropagateSource("Second")));
    }

    [Test, CancelAfter(60000)]
    public async Task RunUpliftBatch_CancelledAfterFirstUplift_ReturnsCancelled()
    {
        SetSources(("DataHelper.cs", BridgeWrapperSource),
            ("CallerA.cs", CallerSource("CallerA", "GetData")),
            ("CallerB.cs", CallerSource("CallerB", "GetData")));
        using var cts = new CancellationTokenSource();

        var result = await _batchEngine.RunUpliftBatchAsync("GetData", progress: CancelAfterFirstWrite(cts), cancellationToken: cts.Token);

        Assert.That(result.StopReason, Is.EqualTo(AsyncBatchEngine.CancelledStopReason));
        Assert.That(result.Uplifted, Has.Count.EqualTo(1));
        Assert.That(result.Skipped, Is.Empty);
    }

    [Test, CancelAfter(60000)]
    public async Task RunUpliftBatch_CancelledBeforeAnyWrite_Throws()
    {
        SetSources(("DataHelper.cs", BridgeWrapperSource), ("CallerA.cs", CallerSource("CallerA", "GetData")));
        using var cts = new CancellationTokenSource();
        _workspaceManager.OnSolutionRead = () =>
        {
            if (Environment.StackTrace.Contains("TryTransformCallerAsync"))
            {
                cts.Cancel();
                throw new OperationCanceledException(cts.Token);
            }
        };

        await Assert.CatchAsync<OperationCanceledException>(() =>
            _batchEngine.RunUpliftBatchAsync("GetData", cancellationToken: cts.Token));

        Assert.That(cts.IsCancellationRequested, Is.True, "The cancel point inside the caller transform was not reached.");
        Assert.That(_workspaceManager.WorkspaceVersion, Is.Zero);
    }

    [Test, CancelAfter(60000)]
    public async Task RunUpliftBatchMulti_CancelledAfterFirstUplift_ReturnsCancelled()
    {
        SetSources(("DataHelper.cs", BridgeWrapperSource),
            ("CallerA.cs", CallerSource("CallerA", "GetData")),
            ("CallerB.cs", CallerSource("CallerB", "GetName")));
        using var cts = new CancellationTokenSource();
        var input = new UpliftBatchMultiInput
        {
            Targets =
            [
                new UpliftBatchMultiTarget { BridgedMethodName = "GetData" },
                new UpliftBatchMultiTarget { BridgedMethodName = "GetName" },
            ],
            MaxCallersPerMethod = 5,
        };

        var result = await _batchEngine.RunUpliftBatchMultiAsync(input, CancelAfterFirstWrite(cts), cts.Token);

        Assert.That(result.StopReason, Is.EqualTo(AsyncBatchEngine.CancelledStopReason));
        Assert.That(result.TotalUplifted, Is.EqualTo(1));
        Assert.That(result.PerMethod, Has.Count.EqualTo(1));
    }

    // The uplift adds no usings: without these the async overload does not compile and the caller is skipped.
    private static string CallerSource(string className, string bridgedMethodName) => $$"""
        using System;
        using System.Threading;
        using System.Threading.Tasks;

        public class {{className}}
        {
            public string Load(int id)
            {
                return DataHelper.{{bridgedMethodName}}(id);
            }
        }
        """;

    private static string PropagateSource(string className) => $$"""
        using System.Threading;
        using System.Threading.Tasks;

        public class {{className}}
        {
            public async Task RunAsync(CancellationToken cancellationToken)
            {
                await SaveAsync();
            }

            private Task SaveAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        }
        """;

    private PropagateCtBatchInput PropagateInput(bool dryRun, params string[] fileNames) => new()
    {
        Targets = fileNames.Select(name => new PropagateCtFileTarget { FilePath = Path.Combine(_tempDir, name) }).ToList(),
        DryRun = dryRun,
        MaxFiles = fileNames.Length,
    };

    private void SetSources(params (string FileName, string Source)[] files)
    {
        var documents = files.Select(file =>
        {
            var path = Path.Combine(_tempDir, file.FileName);
            File.WriteAllText(path, file.Source);
            return (file.FileName, file.Source, path);
        }).ToArray();
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", Path.Combine(_tempDir, "TestProj.csproj"), [.. documents]));
    }

    private async Task<string> TextOf(string fileName) =>
        (await _workspaceManager.ReadCommittedTextAsync(Path.Combine(_tempDir, fileName)))!;

    // Cancels at the first progress report that follows a write; engines also report before writing.
    private IProgress<EngineProgress> CancelAfterFirstWrite(CancellationTokenSource cts) => new SynchronousProgress(() =>
    {
        if (_workspaceManager.WorkspaceVersion > 0)
        {
            cts.Cancel();
        }
    });

    private sealed class SynchronousProgress(Action onReport) : IProgress<EngineProgress>
    {
        public void Report(EngineProgress value) => onReport();
    }
}
