using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Advanced.Migration;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;

#pragma warning disable CS8618

namespace RoslynSentinel.Tests.Asyncify;

/// <summary>
/// RunBridgeBatchAsync, validation-failure skip: the skip message must report the real outcome of the
/// NeedsManualReview flag write, never claim a flag that was refused.
/// </summary>
[TestFixture]
[Category("AsyncBatchEngine")]
public class AsyncBatchEngineFlagOutcomeTests
{
    private IWorkspaceManager _workspaceManager;
    private AsyncBatchEngine _batchEngine;
    private string _tempDir;

    private const string AttrStub = """
        internal sealed class MigrationCandidateAttribute : System.Attribute
        {
            public MigrationCandidateAttribute(string p) {}
            public int Score { get; set; }
            public string? Reason { get; set; }
            public string? FlaggedDate { get; set; }
        }
        """;

    // No using directives: the bridge adds Task<>, CancellationToken and [Obsolete] references that cannot bind,
    // so in-memory validation fails and the batch takes the "flag NeedsManualReview" path.
    private const string BrokenBridgeSource = """
        public class TripService
        {
            [MigrationCandidate("AsyncBridgeCandidate", Score = 70, Reason = "calls-CommonSearch:70", FlaggedDate = "2026-06-01")]
            public int GetTrips(int companyId)
            {
                return companyId;
            }
        }
        """ + "\n" + AttrStub;

    [SetUp]
    public void SetUp()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _tempDir = Path.Combine(Path.GetTempPath(), "AsyncBatchEngineFlagOutcomeTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        Wire();
    }

    private void Wire()
    {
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

    // The write-refused tests need the real disk write (a read-only target) and its rollback, which the fake does not do.
    private void UseRealManager()
    {
        _workspaceManager.Dispose();
        _workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        Wire();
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

    // The workspace document holds workspaceText; the file on disk holds diskText. When their line-ending styles
    // differ, the write chokepoint's EOL guard refuses any proposed change built from the workspace text.
    private void SetSource(string workspaceText, string diskText)
    {
        var path = Path.Combine(_tempDir, "TripService.cs");
        File.WriteAllText(path, diskText);
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", Path.Combine(_tempDir, "TestProj.csproj"), [("TripService.cs", workspaceText, path)]);
        _workspaceManager.SetTestSolution(solution);
    }

    [Test, CancelAfter(60000)]
    public async Task RunBridgeBatch_ValidationFails_FlagWriteRefused_MessageDoesNotClaimFlag()
    {
        UseRealManager();
        var lf = BrokenBridgeSource.Replace("\r\n", "\n");
        SetSource(workspaceText: lf.Replace("\n", "\r\n"), diskText: lf);

        // A read-only target makes the disk write fail, so the write chokepoint rolls back and the flag is refused.
        var path = Path.Combine(_tempDir, "TripService.cs");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            var result = await _batchEngine.RunBridgeBatchAsync(maxBridges: 1);

            Assert.That(result.Applied, Is.Empty, "A bridge that fails validation must not be applied.");
            Assert.That(result.Skipped, Has.Count.EqualTo(1));
            var message = result.Skipped[0].Reason;
            Assert.That(message, Does.StartWith("Validation produced"));
            Assert.That(message, Does.Not.Contain("flagged NeedsManualReview"),
                "The flag write was refused, so the message must not claim the flag was written.");
            Assert.That(message, Does.Contain("flag could not be written"));
            Assert.That(File.ReadAllText(path), Does.Not.Contain("NeedsManualReview"),
                "The read-only write was refused, so the file on disk must not carry the NeedsManualReview flag.");
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    [Test, CancelAfter(60000)]
    public async Task RunBridgeBatch_ValidationFails_FlagWriteSucceeds_MessageReportsFlag()
    {
        var lf = BrokenBridgeSource.Replace("\r\n", "\n");
        SetSource(workspaceText: lf, diskText: lf);

        var result = await _batchEngine.RunBridgeBatchAsync(maxBridges: 1);

        Assert.That(result.Applied, Is.Empty, "A bridge that fails validation must not be applied.");
        Assert.That(result.Skipped, Has.Count.EqualTo(1));
        var message = result.Skipped[0].Reason;
        Assert.That(message, Does.StartWith("Validation produced"));
        Assert.That(message, Does.EndWith("; flagged NeedsManualReview"));
        Assert.That((await _workspaceManager.ReadCommittedTextAsync(Path.Combine(_tempDir, "TripService.cs")))!, Does.Contain("NeedsManualReview"),
            "The flag write succeeded, so the file on disk must carry the NeedsManualReview flag.");
    }

    // RunBridgeBatchAsync CT-add fallback: the async overload exists without a CancellationToken, so the batch
    // adds one. System.Threading is not imported, so the CT-add result fails in-memory validation and the
    // skip message must report the flag only because the NeedsManualReview write really reached disk.
    [Test, CancelAfter(60000)]
    public async Task RunBridgeBatch_CtAddValidationFails_FlagOnDisk_MessageReportsFlag()
    {
        var source = """
            using System.Threading.Tasks;

            public class TripService
            {
                [MigrationCandidate("AsyncBridgeCandidate", Score = 70, Reason = "calls-CommonSearch:70", FlaggedDate = "2026-06-01")]
                public int GetTrips(int companyId)
                {
                    return companyId;
                }

                public Task<int> GetTripsAsync(int companyId)
                {
                    return Task.FromResult(companyId);
                }
            }

            internal sealed class MigrationCandidateAttribute : System.Attribute
            {
                public MigrationCandidateAttribute(string p) {}
                public int Score { get; set; }
                public string? Reason { get; set; }
                public string? FlaggedDate { get; set; }
            }
            """.Replace("\r\n", "\n");

        SetSource(workspaceText: source, diskText: source);
        var path = Path.Combine(_tempDir, "TripService.cs");

        var result = await _batchEngine.RunBridgeBatchAsync(maxBridges: 1);

        Assert.That(result.Applied, Is.Empty, "A CT-add that fails validation must not be applied.");
        Assert.That(result.Skipped, Has.Count.EqualTo(1));
        var message = result.Skipped[0].Reason;
        Assert.That(message, Does.StartWith("CT-add validation failed"));
        Assert.That(message, Does.EndWith("; flagged NeedsManualReview"),
            "The flag write succeeded, so the skip message must report it.");
        Assert.That((await _workspaceManager.ReadCommittedTextAsync(path))!, Does.Contain("NeedsManualReview"),
            "The message claims the flag was written, so the file on disk must carry NeedsManualReview.");
    }

    // CT-add validation fails in memory, then the NeedsManualReview flag write is refused because the candidate
    // file is read-only. The skip message must not claim the flag was written.
    [Test, CancelAfter(60000)]
    public async Task RunBridgeBatch_CtAddValidationFails_FlagWriteRefused_MessageDoesNotClaimFlagged()
    {
        UseRealManager();
        var source = """
            using System.Threading.Tasks;

            public class TripService
            {
                [MigrationCandidate("AsyncBridgeCandidate", Score = 70, Reason = "calls-CommonSearch:70", FlaggedDate = "2026-06-01")]
                public int GetTrips(int companyId)
                {
                    return companyId;
                }

                public Task<int> GetTripsAsync(int companyId)
                {
                    return Task.FromResult(companyId);
                }
            }

            internal sealed class MigrationCandidateAttribute : System.Attribute
            {
                public MigrationCandidateAttribute(string p) {}
                public int Score { get; set; }
                public string? Reason { get; set; }
                public string? FlaggedDate { get; set; }
            }
            """.Replace("\r\n", "\n");

        SetSource(workspaceText: source, diskText: source);
        var path = Path.Combine(_tempDir, "TripService.cs");
        File.SetAttributes(path, FileAttributes.ReadOnly);

        try
        {
            var result = await _batchEngine.RunBridgeBatchAsync(maxBridges: 1);

            Assert.That(result.Applied, Is.Empty, "A CT-add that fails validation must not be applied.");
            Assert.That(result.Skipped, Has.Count.EqualTo(1));
            var message = result.Skipped[0].Reason;
            Assert.That(message, Does.StartWith("CT-add validation failed"));
            Assert.That(message, Does.Contain("skipped; the manual-review flag could not be written"));
            Assert.That(message, Does.Not.Contain("flagged NeedsManualReview"),
                "The flag write was refused, so the message must not claim the flag was written.");
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    // Body-rewrite fallback: the async overload already takes a CancellationToken, but its body still calls a sync
    // [Obsolete("Asyncify-bridge: ...")] wrapper with no XAsync sibling. The rewrite emits an awaited LoadTripsAsync
    // that does not exist, so in-memory validation fails and the skip message must report the flag only because the
    // NeedsManualReview write really reached disk.
    [Test, CancelAfter(60000)]
    public async Task RunBridgeBatch_BodyRewriteValidationFails_FlagOnDisk_MessageReportsFlag()
    {
        var source = """
            using System.Threading;
            using System.Threading.Tasks;

            public class TripService
            {
                [MigrationCandidate("AsyncBridgeCandidate", Score = 70, Reason = "calls-CommonSearch:70", FlaggedDate = "2026-06-01")]
                public int GetTrips(int companyId)
                {
                    return companyId;
                }

                public async Task<int> GetTripsAsync(int companyId, CancellationToken cancellationToken)
                {
                    return LoadTrips(companyId);
                }

                [System.Obsolete("Asyncify-bridge: call LoadTripsAsync instead.")]
                public int LoadTrips(int companyId)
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
            """.Replace("\r\n", "\n");

        SetSource(workspaceText: source, diskText: source);
        var path = Path.Combine(_tempDir, "TripService.cs");

        var result = await _batchEngine.RunBridgeBatchAsync(maxBridges: 1);

        Assert.That(result.Applied, Is.Empty, "A body rewrite that fails validation must not be applied.");
        Assert.That(result.Skipped, Has.Count.EqualTo(1));
        var message = result.Skipped[0].Reason;
        Assert.That(message, Does.StartWith("Body-rewrite validation failed"));
        Assert.That(message, Does.EndWith("; flagged NeedsManualReview"),
            "The flag write succeeded, so the skip message must report it.");
        Assert.That((await _workspaceManager.ReadCommittedTextAsync(path))!, Does.Contain("NeedsManualReview"),
            "The message claims the flag was written, so the file on disk must carry NeedsManualReview.");
    }

    // Body-rewrite fallback with the NeedsManualReview flag write refused because the candidate file is read-only.
    // The skip message must not claim the flag was written.
    [Test, CancelAfter(60000)]
    public async Task RunBridgeBatch_BodyRewriteValidationFails_FlagWriteRefused_MessageDoesNotClaimFlagged()
    {
        UseRealManager();
        var source = """
            using System.Threading;
            using System.Threading.Tasks;

            public class TripService
            {
                [MigrationCandidate("AsyncBridgeCandidate", Score = 70, Reason = "calls-CommonSearch:70", FlaggedDate = "2026-06-01")]
                public int GetTrips(int companyId)
                {
                    return companyId;
                }

                public async Task<int> GetTripsAsync(int companyId, CancellationToken cancellationToken)
                {
                    return LoadTrips(companyId);
                }

                [System.Obsolete("Asyncify-bridge: call LoadTripsAsync instead.")]
                public int LoadTrips(int companyId)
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
            """.Replace("\r\n", "\n");

        SetSource(workspaceText: source, diskText: source);
        var path = Path.Combine(_tempDir, "TripService.cs");
        File.SetAttributes(path, FileAttributes.ReadOnly);

        try
        {
            var result = await _batchEngine.RunBridgeBatchAsync(maxBridges: 1);

            Assert.That(result.Applied, Is.Empty, "A body rewrite that fails validation must not be applied.");
            Assert.That(result.Skipped, Has.Count.EqualTo(1));
            var message = result.Skipped[0].Reason;
            Assert.That(message, Does.StartWith("Body-rewrite validation failed"));
            Assert.That(message, Does.Contain("flag could not be written"));
            Assert.That(message, Does.Not.Contain("flagged NeedsManualReview"),
                "The flag write was refused, so the message must not claim the flag was written.");
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    // RunBridgeBatchAsync: the bridge validates, but the disk write fails because the file is read-only. The skip is
    // told apart from a precondition skip (no AttemptedSource) and a validation skip (has Diagnostics) by its fields.
    // The second run over the writable file proves the read-only attribute was the only obstacle.
    // TODO: SIGNAL-GAP: BridgeSkippedInfo has no outcome or cause enum that names a write failure.
    [Test, CancelAfter(60000)]
    public async Task RunBridgeBatch_DiskWriteFails_SkippedAsWriteFailureNotPrecondition()
    {
        UseRealManager();
        var source = ("""
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            public class TripService
            {
                [MigrationCandidate("AsyncBridgeCandidate", Score = 70, Reason = "calls-CommonSearch:70", FlaggedDate = "2026-06-01")]
                public int GetTrips(int companyId)
                {
                    return companyId;
                }
            }

            """ + "\n" + AttrStub).Replace("\r\n", "\n");

        SetSource(workspaceText: source, diskText: source);
        var path = Path.Combine(_tempDir, "TripService.cs");
        File.SetAttributes(path, FileAttributes.ReadOnly);

        try
        {
            var result = await _batchEngine.RunBridgeBatchAsync(maxBridges: 1);

            Assert.That(result.Applied, Is.Empty, "A failed write must not be reported as applied.");
            Assert.That(result.Skipped, Has.Count.EqualTo(1));
            var skip = result.Skipped[0];
            using (Assert.EnterMultipleScope())
            {
                Assert.That(skip.MethodName, Is.EqualTo("GetTrips"));
                Assert.That(skip.AttemptedSource, Does.Contain("GetTripsAsync"), "Only a skip after the transform carries the source.");
                Assert.That(skip.Diagnostics, Is.Empty, "A write failure is not a compile failure.");
                Assert.That(File.ReadAllText(path), Is.EqualTo(source));
            }
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }

        var retry = await _batchEngine.RunBridgeBatchAsync(maxBridges: 1);

        Assert.That(retry.Applied, Has.Count.EqualTo(1), "The same bridge must apply once the file is writable.");
    }

    // PropagateCancellationTokenBatchAsync: the forwarded source validates in memory, but the write to disk is
    // refused because the file is read-only. The file must be reported as Failed, never as Applied.
    [Test, CancelAfter(60000)]
    public async Task PropagateCtBatch_WriteRefused_FileReportedFailedNotApplied()
    {
        UseRealManager();
        var source = """
            using System.Threading;
            using System.Threading.Tasks;

            public class TripService
            {
                public async Task RunAsync(CancellationToken cancellationToken)
                {
                    await WorkAsync();
                }

                public Task WorkAsync() => Task.CompletedTask;

                public Task WorkAsync(CancellationToken cancellationToken) => Task.CompletedTask;
            }
            """.Replace("\r\n", "\n");

        SetSource(workspaceText: source, diskText: source);
        var path = Path.Combine(_tempDir, "TripService.cs");
        File.SetAttributes(path, FileAttributes.ReadOnly);

        try
        {
            var input = new PropagateCtBatchInput
            {
                Targets = [new PropagateCtFileTarget { FilePath = path }],
                FlagFailures = false,
            };

            var result = await _batchEngine.PropagateCancellationTokenBatchAsync(input);

            Assert.That(result.Applied, Is.Empty, "A refused write must not be reported as applied.");
            Assert.That(result.TotalForwarded, Is.EqualTo(0), "A refused write must not count its forwarded call sites.");
            Assert.That(result.Failed, Has.Count.EqualTo(1));
            Assert.That(result.Failed[0].Reason, Does.StartWith("The updated file could not be written"));
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    // Route 18: PropagateCancellationTokenBatchAsync, a target file that is in neither the solution nor on disk. The
    // RequireDocument miss carries its FileNotFoundHint through the catch onto the batch result.
    [Test, CancelAfter(60000)]
    public async Task PropagateCtBatch_MissingFile_KeepsFacts()
    {
        var source = "public class TripService { public void Run() {} }";
        SetSource(workspaceText: source, diskText: source);

        var input = new PropagateCtBatchInput
        {
            Targets = [new PropagateCtFileTarget { FilePath = Path.Combine(_tempDir, "NoSuchFile.cs") }],
            FlagFailures = false,
        };

        var result = await _batchEngine.PropagateCancellationTokenBatchAsync(input);

        Assert.That(result.Failed, Has.Count.EqualTo(1));
        Assert.That(result.Facts.OfType<FileNotFoundHint>().Select(h => h.Key),
            Does.Contain(FileNotFoundHintKey.NoSimilarName));
    }

    // RunUpliftBatchAsync: the uplifted caller validates in memory, but the write to disk is refused because the
    // file is read-only. The caller must be reported as skipped with the write-refused reason, never as uplifted.
    [Test, CancelAfter(60000)]
    public async Task RunUpliftBatch_WriteRefused_CallerSkippedNotUplifted()
    {
        UseRealManager();
        var source = """
            using System.Threading;
            using System.Threading.Tasks;

            public class TripService
            {
                [System.Obsolete("Asyncify-bridge: call LoadTripsAsync instead.")]
                public int LoadTrips(int companyId)
                {
                    return companyId;
                }

                public Task<int> LoadTripsAsync(int companyId, CancellationToken cancellationToken)
                {
                    return Task.FromResult(companyId);
                }

                public async Task<int> CallerAsync(CancellationToken cancellationToken)
                {
                    return LoadTrips(1);
                }
            }
            """.Replace("\r\n", "\n");

        SetSource(workspaceText: source, diskText: source);
        var path = Path.Combine(_tempDir, "TripService.cs");
        File.SetAttributes(path, FileAttributes.ReadOnly);

        try
        {
            var result = await _batchEngine.RunUpliftBatchAsync("LoadTrips", maxCallers: 1);

            Assert.That(result.Uplifted, Is.Empty, "A refused write must not be reported as uplifted.");
            Assert.That(result.Skipped, Has.Count.EqualTo(1));
            Assert.That(result.Skipped[0].Reason, Does.StartWith("skipped; the uplifted caller could not be written"),
                "Only the write-refused branch produces this reason; anything else means the branch was not reached.");
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    // Records formatted warning messages so a test can prove a specific log-and-continue branch ran.
    private sealed class WarningCapturingLogger : Microsoft.Extensions.Logging.ILogger<AsyncBatchEngine>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == Microsoft.Extensions.Logging.LogLevel.Warning)
            {
                Warnings.Add(formatter(state, exception));
            }
        }
    }

    // PropagateCancellationTokenBatchAsync with FlagFailures: the forwarded source fails validation (the file has a
    // pre-existing compile error), so the NeedsManualReview flag path runs; the flag write is refused because the
    // file is read-only. The method must not be listed in FlaggedMethods and a warning must be logged.
    [Test, CancelAfter(60000)]
    public async Task PropagateCtBatch_ValidationFails_FlagWriteRefused_MethodNotListedAsFlagged()
    {
        UseRealManager();
        var source = """
            using System.Threading;
            using System.Threading.Tasks;

            public class TripService
            {
                public async Task RunAsync(CancellationToken cancellationToken)
                {
                    var value = await WorkAsync();
                }

                public Task<int> WorkAsync() => Task.FromResult(1);

                public Task WorkAsync(CancellationToken cancellationToken) => Task.CompletedTask;
            }
            """.Replace("\r\n", "\n");

        SetSource(workspaceText: source, diskText: source);
        var path = Path.Combine(_tempDir, "TripService.cs");
        File.SetAttributes(path, FileAttributes.ReadOnly);

        var logger = new WarningCapturingLogger();
        var validationEngine = Support.Basic.TestEngines.ValidationEngine(
            _workspaceManager, Support.Basic.TestEngines.DiffEngine(), NullLogger<ValidationEngine>.Instance);
        var batchEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AsyncBatchEngine(
            _workspaceManager,
            RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AsyncOptimizationEngine(_workspaceManager),
            validationEngine,
            RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AntiPatternEngine(_workspaceManager),
            new MigrationLedger(),
            logger);

        try
        {
            var input = new PropagateCtBatchInput
            {
                Targets = [new PropagateCtFileTarget { FilePath = path }],
                FlagFailures = true,
            };

            var result = await batchEngine.PropagateCancellationTokenBatchAsync(input);

            Assert.That(result.Applied, Is.Empty, "A forwarded source that fails validation must not be applied.");
            Assert.That(result.Failed, Has.Count.EqualTo(1));
            Assert.That(result.Failed[0].Reason, Does.StartWith("Validation produced"));
            Assert.That(logger.Warnings, Has.Some.Contains("NeedsManualReview flag write refused"),
                "The flag path must have run and logged the refused write.");
            Assert.That(result.Failed[0].FlaggedMethods, Is.Empty,
                "The flag write was refused, so the method must not be listed as flagged.");
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    // RunUpliftBatchAsync: the uplifted caller fails in-memory validation (no usings, so Task and CancellationToken
    // cannot bind) and the flag write to the read-only file is refused. The skip reason must not claim the flag.
    [Test, CancelAfter(60000)]
    public async Task RunUpliftBatch_ValidationFails_FlagWriteRefused_MessageDoesNotClaimFlagged()
    {
        UseRealManager();
        var source = """
            public class TripService
            {
                [System.Obsolete("Asyncify-bridge: call LoadTripsAsync instead.")]
                public int LoadTrips(int companyId)
                {
                    return companyId;
                }

                public async Task<int> CallerAsync(CancellationToken cancellationToken)
                {
                    return LoadTrips(1);
                }
            }

            """ + "\n" + AttrStub;
        var lf = source.Replace("\r\n", "\n");
        SetSource(workspaceText: lf, diskText: lf);
        var path = Path.Combine(_tempDir, "TripService.cs");
        File.SetAttributes(path, FileAttributes.ReadOnly);

        try
        {
            var result = await _batchEngine.RunUpliftBatchAsync("LoadTrips", maxCallers: 1);

            Assert.That(result.Uplifted, Is.Empty, "A caller that fails validation must not be reported as uplifted.");
            Assert.That(result.Skipped, Has.Count.EqualTo(1));
            var message = result.Skipped[0].Reason;
            Assert.That(message, Does.StartWith("Validation produced"));
            Assert.That(message, Does.Contain("flag could not be written"));
            Assert.That(message, Does.Not.Contain("flagged NeedsManualReview"),
                "The flag write was refused, so the message must not claim the flag was written.");
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    // Same broken uplift as the read-only case, but the file is writable: the NeedsManualReview flag lands on disk
    // and the skip reason reports it.
    [Test, CancelAfter(60000)]
    public async Task RunUpliftBatch_ValidationFails_FlagWriteSucceeds_MessageReportsFlag()
    {
        var source = """
            public class TripService
            {
                [System.Obsolete("Asyncify-bridge: call LoadTripsAsync instead.")]
                public int LoadTrips(int companyId)
                {
                    return companyId;
                }

                public async Task<int> CallerAsync(CancellationToken cancellationToken)
                {
                    return LoadTrips(1);
                }
            }

            """ + "\n" + AttrStub;
        var lf = source.Replace("\r\n", "\n");
        SetSource(workspaceText: lf, diskText: lf);

        var result = await _batchEngine.RunUpliftBatchAsync("LoadTrips", maxCallers: 1);

        Assert.That(result.Uplifted, Is.Empty, "A caller that fails validation must not be reported as uplifted.");
        Assert.That(result.Skipped, Has.Count.EqualTo(1));
        var message = result.Skipped[0].Reason;
        Assert.That(message, Does.StartWith("Validation produced"));
        Assert.That(message, Does.EndWith("; flagged NeedsManualReview"));
        Assert.That((await _workspaceManager.ReadCommittedTextAsync(Path.Combine(_tempDir, "TripService.cs")))!, Does.Contain("NeedsManualReview"),
            "The flag write succeeded, so the file on disk must carry the NeedsManualReview flag.");
    }

    // RunUpliftBatchAsync on a source with two same-named candidates: the one caller is skipped with a reason that names
    // both candidates, nothing is uplifted, and the file on disk is untouched (never an edit of the first candidate).
    private async Task AssertUpliftSkippedAsAmbiguousAsync(string source, string reasonMustName)
    {
        var lf = source.Replace("\r\n", "\n");
        SetSource(workspaceText: lf, diskText: lf);

        var result = await _batchEngine.RunUpliftBatchAsync("LoadTrips", maxCallers: 5);

        Assert.That(result.Uplifted, Is.Empty, "An ambiguous caller must not be uplifted.");
        Assert.That(result.Skipped, Has.Count.EqualTo(1));
        var reason = result.Skipped[0].Reason;
        Assert.That(reason, Does.Contain("matches 2 declarations"), reason);
        Assert.That(reason, Does.Contain(reasonMustName), reason);
        Assert.That(reason, Does.Not.Contain("contextSnippet"), "The batch has no contextSnippet parameter to suggest.");
        Assert.That((await _workspaceManager.ReadCommittedTextAsync(Path.Combine(_tempDir, "TripService.cs")))!, Is.EqualTo(lf), "The file must stay untouched.");
        Assert.That(_workspaceManager.WorkspaceVersion, Is.EqualTo(0), "Nothing may be applied.");
    }

    // TryTransformCallerAsync caller pick: class A and class B both declare Run() and both call the bridge. The batch
    // knows the caller only by name, so it must report Run as ambiguous instead of uplifting the first one.
    [Test, CancelAfter(60000)]
    public async Task RunUpliftBatch_TwoSameNamedCallersInDifferentClasses_BothUplifted()
    {
        var source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            public class TripService
            {
                [System.Obsolete("Asyncify-bridge: call LoadTripsAsync instead.")]
                public int LoadTrips(int companyId)
                {
                    return companyId;
                }

                public Task<int> LoadTripsAsync(int companyId, CancellationToken cancellationToken)
                {
                    return Task.FromResult(companyId);
                }
            }

            public class FirstCaller
            {
                public int Run(TripService service)
                {
                    return service.LoadTrips(1);
                }
            }

            public class SecondCaller
            {
                public int Run(TripService service)
                {
                    return service.LoadTrips(2);
                }
            }
            """;
        var lf = source.Replace("\r\n", "\n");
        SetSource(workspaceText: lf, diskText: lf);

        var result = await _batchEngine.RunUpliftBatchAsync("LoadTrips", maxCallers: 5);

        Assert.That(result.Skipped, Is.Empty, string.Join("; ", result.Skipped.Select(s => s.Reason)));
        Assert.That(result.Uplifted, Has.Count.EqualTo(2));
        Assert.That(result.Uplifted.Select(u => u.CallerType), Is.EquivalentTo(new[] { "FirstCaller", "SecondCaller" }));
        Assert.That(result.Uplifted.Select(u => u.CallerAsyncMethod), Is.All.EqualTo("RunAsync"));

        var onDisk = (await _workspaceManager.ReadCommittedTextAsync(Path.Combine(_tempDir, "TripService.cs")))!.Replace("\r\n", "\n");
        Assert.That(System.Text.RegularExpressions.Regex.Count(onDisk, @"async Task<int> RunAsync\("), Is.EqualTo(2),
            "Each caller class must gain its own RunAsync overload.");
        Assert.That(onDisk, Does.Contain("await service.LoadTripsAsync(1, cancellationToken)"));
        Assert.That(onDisk, Does.Contain("await service.LoadTripsAsync(2, cancellationToken)"));
    }

    // TryTransformCallerAsync async-overload pick: the caller's class already has RunAsync and another class declares
    // a RunAsync too, so the overload to rewrite is ambiguous (and must not be the first RunAsync in the file).
    [Test, CancelAfter(60000)]
    public async Task RunUpliftBatch_AsyncOverloadInTwoClasses_ResolvesCallersOwnOverload()
    {
        var source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            public class TripService
            {
                [System.Obsolete("Asyncify-bridge: call LoadTripsAsync instead.")]
                public int LoadTrips(int companyId)
                {
                    return companyId;
                }

                public Task<int> LoadTripsAsync(int companyId, CancellationToken cancellationToken)
                {
                    return Task.FromResult(companyId);
                }
            }

            public class OtherService
            {
                public Task<int> RunAsync(CancellationToken cancellationToken)
                {
                    return Task.FromResult(0);
                }
            }

            public class Caller
            {
                public int Run(TripService service)
                {
                    return service.LoadTrips(1);
                }

                public Task<int> RunAsync(CancellationToken cancellationToken)
                {
                    return Task.FromResult(1);
                }
            }
            """;
        var lf = source.Replace("\r\n", "\n");
        SetSource(workspaceText: lf, diskText: lf);

        var result = await _batchEngine.RunUpliftBatchAsync("LoadTrips", maxCallers: 5);

        Assert.That(result.Uplifted, Is.Empty);
        Assert.That(result.Skipped, Has.Count.EqualTo(1));
        Assert.That(result.Skipped[0].Reason, Does.Contain("already uplifted"), result.Skipped[0].Reason);
        Assert.That(result.Skipped[0].Reason, Does.Not.Contain("matches 2 declarations"), result.Skipped[0].Reason);
        Assert.That(result.Skipped[0].CallerType, Is.EqualTo("Caller"));
        Assert.That((await _workspaceManager.ReadCommittedTextAsync(Path.Combine(_tempDir, "TripService.cs")))!, Is.EqualTo(lf), "The file must stay untouched.");
        Assert.That(_workspaceManager.WorkspaceVersion, Is.EqualTo(0), "Nothing may be applied.");
    }

    // RewriteCallerAsyncBodyAsync pick: the caller's class has no RunAsync, so the bridge adds one, but another class
    // (listed first) already declares RunAsync. The body rewrite must report both, not rewrite the other class's method.
    [Test, CancelAfter(60000)]
    public async Task RunUpliftBatch_BridgeAddedAsyncCollidesWithOtherClass_RewritesTheCallersOwn()
    {
        var source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            public class TripService
            {
                [System.Obsolete("Asyncify-bridge: call LoadTripsAsync instead.")]
                public int LoadTrips(int companyId)
                {
                    return companyId;
                }

                public Task<int> LoadTripsAsync(int companyId, CancellationToken cancellationToken)
                {
                    return Task.FromResult(companyId);
                }
            }

            public class OtherService
            {
                public Task<int> RunAsync(CancellationToken cancellationToken)
                {
                    return Task.FromResult(0);
                }
            }

            public class Caller
            {
                public int Run(TripService service)
                {
                    return service.LoadTrips(1);
                }
            }
            """;
        var lf = source.Replace("\r\n", "\n");
        SetSource(workspaceText: lf, diskText: lf);

        var result = await _batchEngine.RunUpliftBatchAsync("LoadTrips", maxCallers: 5);

        Assert.That(result.Skipped, Is.Empty, string.Join("; ", result.Skipped.Select(s => s.Reason)));
        Assert.That(result.Uplifted, Has.Count.EqualTo(1));
        Assert.That(result.Uplifted[0].CallerType, Is.EqualTo("Caller"));

        var onDisk = (await _workspaceManager.ReadCommittedTextAsync(Path.Combine(_tempDir, "TripService.cs")))!.Replace("\r\n", "\n");
        Assert.That(onDisk, Does.Contain("""
            public class OtherService
            {
                public Task<int> RunAsync(CancellationToken cancellationToken)
                {
                    return Task.FromResult(0);
                }
            }
            """.Replace("\r\n", "\n")), "The other class's RunAsync must be untouched.");
        Assert.That(onDisk, Does.Contain("await service.LoadTripsAsync(1, cancellationToken)"));
    }

    // Same-class overloads are still ambiguous: two Run overloads in one class both call the bridge, the containing type
    // cannot tell them apart, so the one caller is skipped with both candidates named and nothing is written.
    [Test, CancelAfter(60000)]
    public async Task RunUpliftBatch_SameClassOverloads_SkippedAsAmbiguous()
    {
        await AssertUpliftSkippedAsAmbiguousAsync("""
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            public class TripService
            {
                [System.Obsolete("Asyncify-bridge: call LoadTripsAsync instead.")]
                public int LoadTrips(int companyId)
                {
                    return companyId;
                }

                public Task<int> LoadTripsAsync(int companyId, CancellationToken cancellationToken)
                {
                    return Task.FromResult(companyId);
                }
            }

            public class Caller
            {
                public int Run(TripService service)
                {
                    return service.LoadTrips(1);
                }

                public int Run(TripService service, int companyId)
                {
                    return service.LoadTrips(companyId);
                }
            }
            """, reasonMustName: "Caller method 'Run'");
    }

    // RewriteObsoleteCallsInAsyncMethodAsync via RunBridgeBatchAsync: the bridge adds GetTripsAsync to TripService while
    // OtherService (listed first) already declares one. The batch must skip the candidate with both named, not rewrite
    // the first GetTripsAsync in the file or write anything.
    [Test, CancelAfter(60000)]
    public async Task RunBridgeBatch_NewAsyncCollidesWithOtherClass_BridgesTheCandidatesOwn()
    {
        var source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            public class OtherService
            {
                public Task<int> GetTripsAsync(CancellationToken cancellationToken)
                {
                    return Task.FromResult(0);
                }
            }

            public class TripService
            {
                [MigrationCandidate("AsyncBridgeCandidate", Score = 70, Reason = "calls-CommonSearch:70", FlaggedDate = "2026-06-01")]
                public int GetTrips(int companyId)
                {
                    return companyId;
                }
            }

            """ + "\n" + AttrStub;
        var lf = source.Replace("\r\n", "\n");
        SetSource(workspaceText: lf, diskText: lf);

        var result = await _batchEngine.RunBridgeBatchAsync(maxBridges: 1);

        Assert.That(result.Skipped, Is.Empty, string.Join("; ", result.Skipped.Select(s => s.Reason)));
        Assert.That(result.Applied, Has.Count.EqualTo(1));
        var onDisk = (await _workspaceManager.ReadCommittedTextAsync(Path.Combine(_tempDir, "TripService.cs")))!.Replace("\r\n", "\n");
        Assert.That(onDisk, Does.Contain("""
            public class OtherService
            {
                public Task<int> GetTripsAsync(CancellationToken cancellationToken)
                {
                    return Task.FromResult(0);
                }
            }
            """.Replace("\r\n", "\n")), "The other class's GetTripsAsync must be untouched.");
        Assert.That(System.Text.RegularExpressions.Regex.Count(onDisk, @"Task<int> GetTripsAsync\("), Is.EqualTo(2),
            "TripService must gain its own GetTripsAsync.");
    }

    // RunBridgeBatchAsync dedupes candidates on file + name + containing type: two classes in one file each flag a
    // GetTrips, and both are bridged (the old file + name key dropped the second one).
    [Test, CancelAfter(60000)]
    public async Task RunBridgeBatch_TwoSameNamedCandidatesInDifferentClasses_BothBridged()
    {
        var source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            public class FirstService
            {
                [MigrationCandidate("AsyncBridgeCandidate", Score = 70, Reason = "calls-CommonSearch:70", FlaggedDate = "2026-06-01")]
                public int GetTrips(int companyId)
                {
                    return companyId;
                }
            }

            public class SecondService
            {
                [MigrationCandidate("AsyncBridgeCandidate", Score = 70, Reason = "calls-CommonSearch:70", FlaggedDate = "2026-06-01")]
                public int GetTrips(int companyId)
                {
                    return companyId + 1;
                }
            }

            """ + "\n" + AttrStub;
        var lf = source.Replace("\r\n", "\n");
        SetSource(workspaceText: lf, diskText: lf);

        var result = await _batchEngine.RunBridgeBatchAsync(maxBridges: 5);

        Assert.That(result.Skipped, Is.Empty, string.Join("; ", result.Skipped.Select(s => s.Reason)));
        Assert.That(result.Applied, Has.Count.EqualTo(2));
        var onDisk = (await _workspaceManager.ReadCommittedTextAsync(Path.Combine(_tempDir, "TripService.cs")))!.Replace("\r\n", "\n");
        Assert.That(System.Text.RegularExpressions.Regex.Count(onDisk, @"async Task<int> GetTripsAsync\("), Is.EqualTo(2),
            "Each class must gain its own GetTripsAsync overload.");
    }

    // Two same-named candidates in different classes that each already have an async overload: both
    // GetTripsAsync must gain a CancellationToken. The second add used to fail as ambiguous by name alone.
    [Test, CancelAfter(60000)]
    public async Task RunBridgeBatch_TwoSameNamedCandidatesWithExistingAsyncOverload_BothGainCancellationToken()
    {
        var source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            public class FirstService
            {
                [MigrationCandidate("AsyncBridgeCandidate", Score = 70, Reason = "calls-CommonSearch:70", FlaggedDate = "2026-06-01")]
                public int GetTrips(int companyId)
                {
                    return companyId;
                }

                public async Task<int> GetTripsAsync(int companyId)
                {
                    await Task.Yield();
                    return companyId;
                }
            }

            public class SecondService
            {
                [MigrationCandidate("AsyncBridgeCandidate", Score = 70, Reason = "calls-CommonSearch:70", FlaggedDate = "2026-06-01")]
                public int GetTrips(int companyId)
                {
                    return companyId + 1;
                }

                public async Task<int> GetTripsAsync(int companyId)
                {
                    await Task.Yield();
                    return companyId + 1;
                }
            }

            """ + "\n" + AttrStub;
        var lf = source.Replace("\r\n", "\n");
        SetSource(workspaceText: lf, diskText: lf);

        var result = await _batchEngine.RunBridgeBatchAsync(maxBridges: 5);

        Assert.That(result.Skipped, Is.Empty, string.Join("; ", result.Skipped.Select(s => s.Reason)));
        Assert.That(result.Applied, Has.Count.EqualTo(2));
        var onDisk = (await _workspaceManager.ReadCommittedTextAsync(Path.Combine(_tempDir, "TripService.cs")))!.Replace("\r\n", "\n");
        Assert.That(System.Text.RegularExpressions.Regex.Count(onDisk, @"GetTripsAsync\(int companyId, CancellationToken cancellationToken = default\)"), Is.EqualTo(2),
            "Both classes' GetTripsAsync must gain a CancellationToken parameter.");
    }
}
