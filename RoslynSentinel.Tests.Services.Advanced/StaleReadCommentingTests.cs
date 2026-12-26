using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Advanced.Refactoring;
using RoslynSentinel.Tests.Engines.Advanced;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Engines.Core.Support;

#pragma warning disable CS8618

namespace RoslynSentinel.Tests.Services.Advanced;

// Stale-read guard through CommentingService.BulkComment (plan_stale_read_guard_followups.md, Steps 5b and 5d, test row H).
// The seed phase writes through ApplyProposedChangesAsync with RefuseIfObservedStaleQuiet. A target this agent READ
// and that changed on disk since is refused: the call reports seed_write_refused with the StaleRead summary, and no
// seed or comment changes are written. An unobserved target is seeded normally. Runs on a real PersistentWorkspaceManager.
[TestFixture]
[Category("BulkComment")]
public class StaleReadCommentingTests
{
    // Reading agent's StartSeq past any competing write, so ConcurrentEditRefused cannot pre-empt StaleRead on one process.
    private const long StartSeqAfterEveryWrite = long.MaxValue;

    private IWorkspaceManager _workspaceManager;
    private CommentingService _commentingService;
    private string _tempDir;

    // A public member with no [ContentHash] stamp gives the seed phase something to write.
    private const string Source = """
        public class OrderService
        {
            public int Count() => 1;
        }
        """;

    [SetUp]
    public void SetUp()
    {
        OperationContext.Set(null);
        _workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);

        _tempDir = Path.Combine(Path.GetTempPath(), "StaleReadCommentingTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _workspaceManager.SolutionPath = Path.Combine(_tempDir, "Test.sln");

        var summaryCommentEditor = new SummaryCommentEditor(_workspaceManager);
        var commentingEngine = new CommentingEngine(_workspaceManager, summaryCommentEditor, new FakeLlmClient());
        _commentingService = new CommentingService(commentingEngine, _workspaceManager, NullLogger<CommentingService>.Instance);
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        _workspaceManager.Dispose();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    /// <summary>Absolute path of a fixture file inside this test's own temp directory.</summary>
    private string PathOf(string fileName) => Path.Combine(_tempDir, fileName);

    // Written to disk under the per-test temp directory (ApplyProposedChangesAsync reads the pre-image from disk).
    private void SetSource(string source, string fileName)
    {
        var path = PathOf(fileName);
        File.WriteAllText(path, source);
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", Path.Combine(_tempDir, "TestProj.csproj"), [(fileName, source, path)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private static void AsAgent(string agentId) =>
        OperationContext.Set(new OperationContext(agentId, null, "ReadFile", null, StartSeqAfterEveryWrite));

    [Test, CancelAfter(60000)]
    public async Task BulkComment_File_ObservedThenChangedOnDisk_SeedRefusedWithStaleReadAndWritesNothing()
    {
        SetSource(Source.Replace("\r\n", "\n"), "OrderService.cs");
        var path = PathOf("OrderService.cs");

        // The agent READ the file (RecordObserved, as the read tools do), then another session rewrote it on disk.
        var observed = File.ReadAllText(path);
        AsAgent("agentA");
        _workspaceManager.ObservedContent.RecordObserved(new FilePathWrapper(path), observed);
        var external = observed + "// changed on disk by another session\n";
        File.WriteAllText(path, external);

        var result = await _commentingService.BulkCommentTool(
            reason: "test message", scope: ScopeLevel.file, filePath: path, dryRun: false);

        Assert.That(ServiceError.IsError(result), Is.True);
        Assert.That(result, Is.Not.Null);
        var reasons = result.SkippedByReason.Keys.ToList();
        Assert.That(reasons, Has.Some.Contain("seed_write_refused"),
            "The refused seed write must abort the call with seed_write_refused. Reasons: " + string.Join(" | ", reasons));
        Assert.That(reasons, Has.Some.Contain("StaleRead"),
            "The abort reason must carry the StaleRead summary. Reasons: " + string.Join(" | ", reasons));
        Assert.That(result.Seeded, Is.Zero, "A refused seed phase must not count any seeded member.");
        Assert.That(result.Code, Is.EqualTo(FailureCode.StaleRead));
        Assert.That(File.ReadAllText(path), Is.EqualTo(external),
            "A refused seed write must leave the externally written disk text untouched.");
    }

    [Test, CancelAfter(60000)]
    public async Task BulkComment_File_ObservedThenChangedOnDisk_PerFileWriteRefusedWithStaleReadAsync()
    {
        // Every taggable member already carries a [ContentHash] whose hash no longer matches its body, so the seed
        // phase has nothing to write and FindStaleMembersAsync reports the member as stale for the per-file phase.
        // The attribute class is declared in the fixture with a primary constructor (not a taggable member) so the
        // seed phase does not try to stamp it.
        var stagedSource = """
            using System;

            public sealed class ContentHashAttribute(string purpose, string hash) : Attribute { }

            public class OrderService
            {
                [ContentHash("Comment", "stale-hash")]
                public int Count() => 1;
            }
            """.Replace("\r\n", "\n");
        SetSource(stagedSource, "OrderService.cs");
        var path = PathOf("OrderService.cs");

        // The agent READ the file (RecordObserved, as the read tools do), then another session rewrote it on disk.
        var observed = File.ReadAllText(path);
        AsAgent("agentA");
        _workspaceManager.ObservedContent.RecordObserved(new FilePathWrapper(path), observed);
        var external = observed + "// changed on disk by another session\n";
        File.WriteAllText(path, external);

        var result = await _commentingService.BulkCommentTool(
            reason: "test message", scope: ScopeLevel.file, filePath: path, dryRun: false);

        Assert.That(ServiceError.IsError(result), Is.True);
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Seeded, Is.Zero, "The seed phase must have nothing to write for this fixture.");
        Assert.That(result.Code, Is.EqualTo(FailureCode.AllItemsFailed));
        var reasons = result.SkippedByReason.Keys.ToList();
        Assert.That(reasons, Has.Some.Contain("write refused"),
            "The per-file write must be refused with a write-refused reason. Reasons: " + string.Join(" | ", reasons));
        Assert.That(reasons, Has.Some.Contain("StaleRead"),
            "The per-file refusal must carry the StaleRead summary. Reasons: " + string.Join(" | ", reasons));
        Assert.That(File.ReadAllText(path), Is.EqualTo(external),
            "A refused per-file write must leave the externally written disk text untouched.");
    }

    // Two files whose members carry a stale [ContentHash] (nothing to seed, so the only writes are per file). The
    // second file is read-only: its disk write fails after the first file was written. The read-only attribute is the
    // only difference between the two, so the failed row comes from the disk write and not from an earlier guard.
    [Test, CancelAfter(60000)]
    public async Task BulkComment_SecondFileDiskWriteFails_EarlierFileStaysRecordedAsync()
    {
        var writableSource = """
            using System;

            public sealed class ContentHashAttribute(string purpose, string hash) : Attribute { }

            public class OrderService
            {
                [ContentHash("Comment", "stale-hash")]
                public int Count() => 1;
            }
            """.Replace("\r\n", "\n");
        var readOnlySource = """
            public class InvoiceService
            {
                [ContentHash("Comment", "stale-hash")]
                public int Total() => 2;
            }
            """.Replace("\r\n", "\n");
        var writablePath = PathOf("OrderService.cs");
        var readOnlyPath = PathOf("InvoiceService.cs");
        File.WriteAllText(writablePath, writableSource);
        File.WriteAllText(readOnlyPath, readOnlySource);
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", Path.Combine(_tempDir, "TestProj.csproj"),
            [("OrderService.cs", writableSource, writablePath), ("InvoiceService.cs", readOnlySource, readOnlyPath)]));
        File.SetAttributes(readOnlyPath, FileAttributes.ReadOnly);

        try
        {
            var result = await _commentingService.BulkCommentTool(
                reason: "test message", scope: ScopeLevel.solution, dryRun: false);

            Assert.That(result.IsError, Is.False);
            var data = result;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(data.Seeded, Is.Zero);
                Assert.That(data.CommentedThisCall, Is.EqualTo(1));
                Assert.That(data.RemainingStale, Is.EqualTo(1));
                Assert.That(data.FilesTouched, Is.EqualTo(2));
                // SIGNAL-GAP: CommentingResult has no typed per-site failure cause, only the SkippedByReason key.
                Assert.That(data.SkippedByReason, Is.EquivalentTo(new Dictionary<string, int> { ["apply failed"] = 1 }));
                Assert.That(File.ReadAllText(writablePath), Is.Not.EqualTo(writableSource), "The earlier file must stay written.");
                Assert.That(File.ReadAllText(readOnlyPath), Is.EqualTo(readOnlySource));
            }

            var blobPath = Directory.GetFiles(_tempDir, data.BlobName, SearchOption.AllDirectories).Single();
            using var blob = System.Text.Json.JsonDocument.Parse(File.ReadAllText(blobPath));
            var items = blob.RootElement.GetProperty("items").EnumerateArray()
                .Select(e => System.Text.Json.JsonSerializer.Deserialize<OperationItemRecord>(e.GetRawText())!)
                .ToList();
            Assert.That(items.Select(i => (i.MethodName, i.Outcome)), Is.EqualTo(new[] { ("Count", ItemRecordOutcome.Succeeded) }),
                "The write made before the failure must stay in the operation blob.");
        }
        finally
        {
            File.SetAttributes(readOnlyPath, FileAttributes.Normal);
        }
    }

    // Cancels the caller's token on the given completion call. One member per file, so call 2 is the second file.
    private sealed class CancellingLlmClient(CancellationTokenSource source, int cancelOnCall) : RoslynSentinel.Common.Llm.ILlmClient
    {
        private int _calls;

        public Task<string> CompleteAsync(string systemPrompt, string userPrompt, int maxTokens, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _calls) == cancelOnCall)
            {
                source.Cancel();
                cancellationToken.ThrowIfCancellationRequested();
            }

            return Task.FromResult("Does the work.");
        }
    }

    // Two files that need only per-file writes (their members already carry a stale [ContentHash], so nothing is seeded).
    private (string Path, string Source)[] SetTwoStaleFiles()
    {
        var first = """
            using System;

            public sealed class ContentHashAttribute(string purpose, string hash) : Attribute { }

            public class OrderService
            {
                [ContentHash("Comment", "stale-hash")]
                public int Count() => 1;
            }
            """.Replace("\r\n", "\n");
        var second = """
            public class InvoiceService
            {
                [ContentHash("Comment", "stale-hash")]
                public int Total() => 2;
            }
            """.Replace("\r\n", "\n");
        (string Path, string Source)[] files = [(PathOf("OrderService.cs"), first), (PathOf("InvoiceService.cs"), second)];
        foreach (var file in files)
        {
            File.WriteAllText(file.Path, file.Source);
        }

        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", Path.Combine(_tempDir, "TestProj.csproj"),
            [("OrderService.cs", first, files[0].Path), ("InvoiceService.cs", second, files[1].Path)]));
        return files;
    }

    private CommentingService ServiceCancellingOnCall(CancellationTokenSource source, int call) =>
        new(new CommentingEngine(_workspaceManager, new SummaryCommentEditor(_workspaceManager), new CancellingLlmClient(source, call)),
            _workspaceManager, NullLogger<CommentingService>.Instance);

    [Test, CancelAfter(60000)]
    public async Task BulkComment_CancelledAfterTheFirstFileWrite_StopsAndKeepsTheUndoRecordAsync()
    {
        var files = SetTwoStaleFiles();
        using var source = new CancellationTokenSource();

        var result = await ServiceCancellingOnCall(source, 2).BulkCommentTool(
            reason: "test message", scope: ScopeLevel.solution, dryRun: false, cancellationToken: source.Token);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.CommentedThisCall, Is.EqualTo(1));
            Assert.That(result.RemainingStale, Is.EqualTo(1));
            Assert.That(result.SkippedByReason, Is.EquivalentTo(new Dictionary<string, int> { [CommentingService.CancelledReason] = 1 }));
            Assert.That(files.Count(f => File.ReadAllText(f.Path) != f.Source), Is.EqualTo(1), "Only the first file may be written.");
        }

        var blobPath = Directory.GetFiles(_tempDir, result.BlobName, SearchOption.AllDirectories).Single();
        using var blob = System.Text.Json.JsonDocument.Parse(File.ReadAllText(blobPath));
        Assert.That(blob.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(1), "The written file must have its undo record.");
    }

    [Test, CancelAfter(60000)]
    public async Task BulkComment_CancelledBeforeAnyWrite_PropagatesAndWritesNothingAsync()
    {
        var files = SetTwoStaleFiles();
        using var source = new CancellationTokenSource();
        var service = ServiceCancellingOnCall(source, 1);

        await Assert.CatchAsync<OperationCanceledException>(() => service.BulkCommentTool(
            reason: "test message", scope: ScopeLevel.solution, dryRun: false, cancellationToken: source.Token));

        Assert.That(files.Select(f => File.ReadAllText(f.Path)), Is.EqualTo(files.Select(f => f.Source)));
    }

    [Test, CancelAfter(60000)]
    public async Task BulkComment_BreakerOpen_IsRefusedWithMutationBreakerOpenAndWritesNothing()
    {
        var source = Source.Replace("\r\n", "\n");
        SetSource(source, "OrderService.cs");
        var path = PathOf("OrderService.cs");
        for (var i = 0; i < 8; i++)
        {
            _workspaceManager.Breakers.Manual.RecordBatchOutcome(0, 1, 0, 0);
        }

        var result = await ServiceError.ExpectAsync(() => _commentingService.BulkCommentTool(
            reason: "test message", scope: ScopeLevel.file, filePath: path, dryRun: false));

        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.MutationBreakerOpen));
        Assert.That(File.ReadAllText(path), Is.EqualTo(source));
    }

    [Test, CancelAfter(60000)]
    public async Task BulkComment_File_DryRun_PayloadIsNotAnError()
    {
        SetSource(Source.Replace("\r\n", "\n"), "OrderService.cs");

        var result = await _commentingService.BulkCommentTool(
            reason: "test message", scope: ScopeLevel.file, filePath: PathOf("OrderService.cs"), dryRun: true);

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Code, Is.Null);
    }

    [Test, CancelAfter(60000)]
    public async Task BulkComment_File_NeverObservedThenChangedOnDisk_SeedsNormally()
    {
        SetSource(Source.Replace("\r\n", "\n"), "OrderService.cs");
        var path = PathOf("OrderService.cs");
        var external = File.ReadAllText(path) + "// changed on disk by another session\n";
        File.WriteAllText(path, external);
        AsAgent("agentA");

        // The agent never read the file, so no StaleRead applies. The write chokepoint still sees memory differ from
        // disk and refuses the first call once with FoldPending, folding the file in memory as it does. The internal
        // fold is not reachable from this project (Common has no InternalsVisibleTo for Tests.Engines.Advanced), so the test
        // asserts the refusal, then retries and checks the unobserved target seeds normally.
        var first = await _commentingService.BulkCommentTool(
            reason: "test message", scope: ScopeLevel.file, filePath: path, dryRun: false);

        Assert.That(ServiceError.IsError(first), Is.True);
        Assert.That(first, Is.Not.Null);
        Assert.That(first.Code, Is.EqualTo(FailureCode.FoldPending));
        var firstReasons = first.SkippedByReason.Keys.ToList();
        Assert.That(firstReasons, Has.Some.Contain("seed_write_refused"),
            "The first call must be refused once while memory differs from disk. Reasons: " + string.Join(" | ", firstReasons));
        Assert.That(firstReasons, Has.Some.Contain("FoldPending"),
            "The first refusal must carry the FoldPending code. Reasons: " + string.Join(" | ", firstReasons));
        Assert.That(File.ReadAllText(path), Is.EqualTo(external),
            "A FoldPending refusal must leave the externally written disk text untouched.");

        var result = await _commentingService.BulkCommentTool(
            reason: "test message", scope: ScopeLevel.file, filePath: path, dryRun: false);

        Assert.That(result.IsError, Is.False);
        Assert.That(result, Is.Not.Null);
        var reasons = result.SkippedByReason.Keys.ToList();
        Assert.That(reasons, Has.None.Contains("seed_write_refused"),
            "An unobserved target must be seeded normally on the retry under the quiet policy. Reasons: " + string.Join(" | ", reasons));
        Assert.That(File.ReadAllText(path), Is.Not.EqualTo(external), "The unobserved file must be modified on the retry.");
    }

    [Test, CancelAfter(60000)]
    public async Task BulkComment_File_BareFileName_CommentsTheRealNestedFileAsync()
    {
        var source = Source.Replace("\r\n", "\n");
        Directory.CreateDirectory(PathOf("Sub"));
        var path = Path.Combine(_tempDir, "Sub", "OrderService.cs");
        File.WriteAllText(path, source);
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", Path.Combine(_tempDir, "TestProj.csproj"), [("OrderService.cs", source, path)]));

        var result = await _commentingService.BulkCommentTool(
            reason: "test message", scope: ScopeLevel.file, filePath: "OrderService.cs", dryRun: false);

        Assert.That(result.IsError, Is.False);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(File.ReadAllText(path), Is.Not.EqualTo(source), "The real file must be modified.");
            Assert.That(File.Exists(PathOf("OrderService.cs")), Is.False, "No second file at the solution root.");
            Assert.That(result.OtherData, Has.Some.Matches<OtherDataItem>(item => item.Source == OtherDataItem.Sources.FileResolved));
        }
    }

    // The seed write goes to disk and fails (read-only target, same fixture idea as the phase-2 disk-failure test):
    // the call must abort with the seed_write_failed key, not the seed_write_refused key, and write nothing.
    [Test, CancelAfter(60000)]
    public async Task BulkComment_File_SeedDiskWriteFails_ReportsSeedWriteFailedAndWritesNothing()
    {
        // The attribute is declared up front, so the seed phase injects nothing and the only seeded file is OrderService.cs.
        var attrPath = PathOf(RoslynSentinel.Engines.Advanced.ContentHash.ContentHashAttributeSource.FullName + ".cs");
        var attrSource = RoslynSentinel.Engines.Advanced.ContentHash.ContentHashAttributeSource.BuildSource();
        File.WriteAllText(attrPath, attrSource);
        var orderSource = Source.Replace("\r\n", "\n");
        var path = PathOf("OrderService.cs");
        File.WriteAllText(path, orderSource);
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", Path.Combine(_tempDir, "TestProj.csproj"),
            [(RoslynSentinel.Engines.Advanced.ContentHash.ContentHashAttributeSource.FullName + ".cs", attrSource, attrPath), ("OrderService.cs", orderSource, path)]);
        _workspaceManager.SetTestSolution(solution);
        var original = File.ReadAllText(path);
        File.SetAttributes(path, FileAttributes.ReadOnly);

        try
        {
            var result = await _commentingService.BulkCommentTool(
                reason: "test message", scope: ScopeLevel.file, filePath: path, dryRun: false);

            Assert.That(ServiceError.IsError(result), Is.True);
            Assert.That(result.Code, Is.EqualTo(FailureCode.WriteFailed));
            Assert.That(result, Is.Not.Null);
            var reasons = result.SkippedByReason.Keys.ToList();
            Assert.That(reasons, Has.Some.Contain("seed_write_failed"),
                "A disk-failed seed write must abort the call with seed_write_failed. Reasons: " + string.Join(" | ", reasons));
            Assert.That(reasons, Has.None.Contain("seed_write_refused"),
                "A disk failure must not be reported as a guard refusal. Reasons: " + string.Join(" | ", reasons));
            Assert.That(result.Seeded, Is.Zero, "A failed seed phase must not count any seeded member.");
            Assert.That(File.ReadAllText(path), Is.EqualTo(original), "A failed seed write must leave the file untouched.");
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    // The seed write ([ContentHash] stamp) and the comment write are both in the record, so one undo takes both back.
    [Test, CancelAfter(60000)]
    public async Task BulkComment_UndoChange_RestoresTheSeedAndCommentWritesAsync()
    {
        var source = """
            using System;

            public sealed class ContentHashAttribute(string purpose, string hash) : Attribute { }

            public class OrderService
            {
                public int Count() => 1;
            }
            """.Replace("\r\n", "\n");
        SetSource(source, "OrderService.cs");
        var path = PathOf("OrderService.cs");

        var result = await _commentingService.BulkCommentTool(
            reason: "test message", scope: ScopeLevel.file, filePath: path, dryRun: false);

        Assert.That(result.Seeded, Is.EqualTo(1));
        Assert.That(result.CommentedThisCall, Is.EqualTo(1));
        var blobPath = Directory.GetFiles(_tempDir, result.BlobName, SearchOption.AllDirectories).Single();
        using var blob = System.Text.Json.JsonDocument.Parse(File.ReadAllText(blobPath));
        var items = blob.RootElement.GetProperty("items").EnumerateArray()
            .Select(e => System.Text.Json.JsonSerializer.Deserialize<OperationItemRecord>(e.GetRawText())!)
            .ToList();
        Assert.That(items.Select(i => i.AfterSource), Has.All.Not.Null);
        Assert.That(items[^1].AfterSource, Is.EqualTo(File.ReadAllText(path)));

        var changeId = Path.GetFileNameWithoutExtension(result.BlobName!).Split('_')[^1];
        var edit = TestServices.Create<RoslynSentinel.Services.Basic.FileEdits.WorkspaceFileEditService>(_workspaceManager);
        var undo = await edit.UndoChange(new ToolCallReason("undo the recorded change"), changeId);

        Assert.That(ServiceError.IsError(undo), Is.False);
        Assert.That(File.ReadAllText(path), Is.EqualTo(source));
    }
}
