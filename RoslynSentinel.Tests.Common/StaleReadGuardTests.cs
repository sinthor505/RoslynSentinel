using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Common;

// Stale-read guard at the write chokepoint (observed-content ledger, read-ledger plan step 3a): a batch is refused
// with ToolErrorCode.StaleRead when a target this agent recorded via RecordObserved no longer matches the disk
// pre-image or the in-memory document. Uses the public API (RecordObserved, ApplyProposedChangesAsync) plus the
// test-only AddExternalChangeForTest seam (Common has InternalsVisibleTo for this project). Every test uses the real
// manager, never FakeWorkspaceManager.
[TestFixture]
public class StaleReadGuardTests
{
    private const string Original = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";

    [SetUp]
    public void ResetIdentity() => OperationContext.Set(null);

    [TearDown]
    public void ClearIdentity() => OperationContext.Set(null);

    private static string Variant(int n) => Original.Replace("=> 1", $"=> {n}");

    private static void AsAgent(string agentId, long startSeq = 0) =>
        OperationContext.Set(new OperationContext(agentId, null, "WriteFile", null, startSeq));

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "StaleReadGuard", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    // Real documents whose FilePath is the temp file, so the in-memory branch of the guard has something to compare.
    private static Solution SolutionWithDocuments(params (string File, string Text)[] documents)
    {
        var project = new AdhocWorkspace().AddProject("StaleRead", LanguageNames.CSharp);
        foreach (var (file, text) in documents)
        {
            project = project.AddDocument(Path.GetFileName(file), SourceText.From(text), filePath: file).Project;
        }

        return project.Solution;
    }

    private static PersistentWorkspaceManager NewManager(params (string File, string Text)[] documents)
    {
        var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        manager.EolModeOverride = EolMode.Crlf;
        manager.SetTestSolution(SolutionWithDocuments(documents));
        return manager;
    }

    [Test]
    public async Task ObservedStaleOnDisk_RefusesWithStaleReadAndWritesNothing()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager((file, Original));
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            File.WriteAllText(file, Variant(3));

            var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale));

            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.StaleRead));
            Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.StaleRead));
            Assert.That(ex.Failure.FailedFiles.ContainsKey(new FilePathWrapper(file)), Is.True);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(3)),
                "The externally written disk text must be left untouched.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task ObservedStaleInMemoryOnly_RefusesWithStaleRead()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            // Disk still matches the ledger; only the in-memory document differs from it.
            using var manager = NewManager((file, Variant(4)));
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);

            var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale));

            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.StaleRead));
            Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.StaleRead));
            Assert.That(ex.Failure.FailedFiles.ContainsKey(new FilePathWrapper(file)), Is.True);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Original));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task ObservedStaleOnDisk_DefaultPolicy_IsNotChecked()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager((file, Original));
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            File.WriteAllText(file, Variant(3));
            // Fold the external change into memory so disk and the in-memory document agree; otherwise FoldPending refuses.
            await manager.ApplyDocumentUpdatesForTestAsync(new List<string> { file }, CancellationToken.None);

            var result = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(result.RefusalCode, Is.Not.EqualTo(FailureCode.StaleRead));
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(2)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task NoLedgerEntryForTarget_IsAllowed()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager((file, Original));
            AsAgent("agentA");
            File.WriteAllText(file, Variant(3));
            // Fold the external change into memory so disk and the in-memory document agree; otherwise FoldPending refuses.
            await manager.ApplyDocumentUpdatesForTestAsync(new List<string> { file }, CancellationToken.None);

            var result = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(2)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task ExactRestore_IsExemptFromStaleCheck()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager((file, Original));
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            File.WriteAllText(file, Variant(3));

            var result = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false,
                exactRestore: true, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(result.RefusalCode, Is.Not.EqualTo(FailureCode.StaleRead));
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(2)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // Covers the session-halt-first ordering using the public unrecoverable breaker, which the manager checks before
    // the stale-read guard.
    [Test]
    public async Task SessionHaltTripped_WinsOverStaleLedgerEntry_ThrowsSessionHaltedException()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager((file, Original));
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            File.WriteAllText(file, Variant(3));
            manager.Breakers.Unrecoverable.Trip("WriteFile", "change-1", "diagnostic");

            await Assert.ThrowsAsync<SessionHaltedException>(async () => await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale));

            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(3)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task DriftFlaggedTarget_WithStaleLedgerEntry_RefusedWithStaleRead_NoLatch()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager((file, Original));
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            File.WriteAllText(file, Variant(3));
            manager.AddExternalChangeForTest(file);

            var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await manager.ApplyProposedChangesAsync(
                new()
                {
                    [file] = Variant(2)
                }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale));

            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.StaleRead));
            Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.StaleRead));
            Assert.That(ex.Failure.FailedFiles.ContainsKey(new FilePathWrapper(file)), Is.True);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(3)),
                "The externally written disk text must be left untouched.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task DriftFlaggedTarget_NeverObserved_MemoryEqualsDisk_WriteSucceedsWithoutHalt()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager((file, Original));
            AsAgent("agentA");
            manager.AddExternalChangeForTest(file);

            var result = await manager.ApplyProposedChangesAsync(
                new()
                {
                    [file] = Variant(2)
                }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(2)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task DriftFlaggedTarget_ReadThenReObserved_RetrySucceeds()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager((file, Original));
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            File.WriteAllText(file, Variant(3));
            manager.AddExternalChangeForTest(file);

            var refused = await Assert.ThrowsAsync<WriteRejectedException>(async () => await manager.ApplyProposedChangesAsync(
                new()
                {
                    [file] = Variant(2)
                }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale));

            Assert.That(refused.ErrorCode, Is.EqualTo(FailureCode.StaleRead));
            Assert.That(refused.Failure.RefusalCode, Is.EqualTo(FailureCode.StaleRead));

            // The agent re-reads: fold the disk change into memory, then record the current disk text as observed.
            await manager.ApplyDocumentUpdatesForTestAsync(new List<string> { file }, CancellationToken.None);
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Variant(3));

            var retried = await manager.ApplyProposedChangesAsync(
                new()
                {
                    [file] = Variant(2)
                }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale);

            Assert.That(retried.IsError, Is.False, retried.Summary);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(2)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task DriftFlaggedPath_StaysListedAcrossOtherWrite_ClearByPathEmptiesListWithoutChangingWrites()
    {
        var dir = NewTempDir();
        try
        {
            var flagged = Path.Combine(dir, "A.cs");
            var other = Path.Combine(dir, "B.cs");
            File.WriteAllText(flagged, Original);
            File.WriteAllText(other, Original);
            using var manager = NewManager((flagged, Original), (other, Original));
            AsAgent("agentA");
            manager.AddExternalChangeForTest(flagged);

            var firstWrite = await manager.ApplyProposedChangesAsync(
                new()
                {
                    [other] = Variant(2)
                }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale);

            Assert.That(firstWrite.IsError, Is.False, firstWrite.Summary);
            Assert.That(manager.Drift.GetExternalFileChanges(), Does.Contain(flagged),
                "A drift flag is visibility only; a write elsewhere must not clear it.");

            manager.Drift.ClearExternalFileChanges(new List<string> { flagged });

            Assert.That(manager.Drift.GetExternalFileChanges(), Is.Empty);

            var secondWrite = await manager.ApplyProposedChangesAsync(
                new()
                {
                    [other] = Variant(4)
                }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale);

            Assert.That(secondWrite.IsError, Is.False, secondWrite.Summary);
            Assert.That(await File.ReadAllTextAsync(other), Is.EqualTo(Variant(4)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task OtherAgentWrote_StaleForAgentA_RefusedWithStaleRead()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager((file, Original));

            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            AsAgent("agentB");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);

            var writeB = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(5) }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale);
            Assert.That(writeB.IsError, Is.False, writeB.Summary);

            // StartSeq at long.MaxValue means this call started after every recorded write, so the concurrent-edit
            // check cannot fire and only the stale-read guard decides the outcome.
            AsAgent("agentA", startSeq: long.MaxValue);
            var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale));

            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.StaleRead));
            Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.StaleRead));
            Assert.That(ex.Failure.FailedFiles.ContainsKey(new FilePathWrapper(file)), Is.True);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task StaleFileInBatch_RefusesWholeBatchAndWritesNeitherFile()
    {
        var dir = NewTempDir();
        try
        {
            var stale = Path.Combine(dir, "Stale.cs");
            var fresh = Path.Combine(dir, "Fresh.cs");
            File.WriteAllText(stale, Original);
            File.WriteAllText(fresh, Original);
            using var manager = NewManager((stale, Original), (fresh, Original));
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(stale), Original);
            manager.ObservedContent.RecordObserved(new FilePathWrapper(fresh), Original);
            File.WriteAllText(stale, Variant(3));

            var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await manager.ApplyProposedChangesAsync(
                new() { [stale] = Variant(2), [fresh] = Variant(2) }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale));

            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.StaleRead));
            Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.StaleRead));
            Assert.That(ex.Failure.FailedFiles.ContainsKey(new FilePathWrapper(stale)), Is.True);
            Assert.That(ex.Failure.FailedFiles.ContainsKey(new FilePathWrapper(fresh)), Is.False,
                "Only the stale file is named; the fresh file is refused by the batch, not by its own check.");
            Assert.That(await File.ReadAllTextAsync(stale), Is.EqualTo(Variant(3)));
            Assert.That(await File.ReadAllTextAsync(fresh), Is.EqualTo(Original),
                "All-or-nothing: the fresh file must not be written when the batch is refused.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task UnobservedExistingTarget_WriteSucceedsAndCarriesUnobservedFinding()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager((file, Original));
            AsAgent("agentA");

            var result = await manager.ApplyProposedChangesAsync(
                new()
                {
                    [file] = Variant(2)
                }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(2)));
            Assert.That(result.OtherData, Has.Count.EqualTo(1));
            Assert.That(result.OtherData[0].Source, Is.EqualTo("WriteChokepoint"));
            Assert.That(result.OtherData[0].Message, Does.Contain(Path.GetFileName(file)));
            Assert.That(result.OtherData[0].Message, Does.Contain("read them first"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task ObservedUnchangedTarget_WriteSucceedsWithoutUnobservedFinding()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager((file, Original));
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);

            var result = await manager.ApplyProposedChangesAsync(
                new()
                {
                    [file] = Variant(2)
                }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(2)));
            Assert.That((result.OtherData ?? []).Any(f => f.Message.Contains("read them first")), Is.False,
                "An observed, unchanged target was read by this agent, so it must not be reported as unobserved.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task UnobservedDelete_SucceedsAndCarriesUnobservedFinding()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager((file, Original));
            AsAgent("agentA");

            var result = await manager.ApplyProposedChangesAsync(
                new(), retryCount: 0, validateChanges: false,
                deletePaths: [new FilePathWrapper(file)],
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(File.Exists(file), Is.False);
            Assert.That(result.OtherData, Has.Count.EqualTo(1));
            Assert.That(result.OtherData[0].Source, Is.EqualTo("WriteChokepoint"));
            Assert.That(result.OtherData[0].Message, Does.Contain(Path.GetFileName(file)));
            Assert.That(result.OtherData[0].Message, Does.Contain("read them first"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task NewFileTarget_NotReportedAsUnobserved()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "New.cs");
            using var manager = NewManager();
            AsAgent("agentA");

            var result = await manager.ApplyProposedChangesAsync(
                new()
                {
                    [file] = Variant(2)
                }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(2)));
            Assert.That((result.OtherData ?? []).Any(f => f.Message.Contains("read them first")), Is.False,
                "A target with no disk pre-image has nothing to have been read, so it must not be reported as unobserved.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task DefaultPolicy_UnobservedTarget_NoFinding()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager((file, Original));
            AsAgent("agentA");

            var result = await manager.ApplyProposedChangesAsync(
                new()
                {
                    [file] = Variant(2)
                }, retryCount: 0, validateChanges: false);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(2)));
            Assert.That((result.OtherData ?? []).Any(f => f.Message.Contains("read them first")), Is.False,
                "The default policy does not check the ledger, so no unobserved finding is produced.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task QuietPolicy_ObservedStaleOnDisk_RefusesWithStaleReadAndWritesNothing()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager((file, Original));
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            File.WriteAllText(file, Variant(3));

            var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await manager.ApplyProposedChangesAsync(
                new()
                {
                    [file] = Variant(2)
                }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet));

            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.StaleRead));
            Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.StaleRead));
            Assert.That(ex.Failure.FailedFiles.ContainsKey(new FilePathWrapper(file)), Is.True);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(3)),
                "The externally written disk text must be left untouched.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task QuietPolicy_UnobservedExistingTarget_WriteSucceedsWithoutUnobservedFinding()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager((file, Original));
            AsAgent("agentA");

            var result = await manager.ApplyProposedChangesAsync(
                new()
                {
                    [file] = Variant(2)
                }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(2)));
            Assert.That((result.OtherData ?? []).Any(f => f.Message.Contains("read them first")), Is.False,
                "The Quiet policy must not report unobserved targets as a finding.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task StrictPolicy_UnobservedExistingTarget_ReportsExactlyOneUnobservedFinding()
    {
        // Control for the Quiet test above: the same setup must produce the finding under the strict policy,
        // otherwise the Quiet test's "no finding" assertion could pass for the wrong reason.
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager((file, Original));
            AsAgent("agentA");

            var result = await manager.ApplyProposedChangesAsync(
                new()
                {
                    [file] = Variant(2)
                }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(result.OtherData, Has.Count.EqualTo(1));
            Assert.That(result.OtherData[0].Message, Does.Contain("read them first"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // Row B, FAKE ONLY: exception to the header rule above. FakeWorkspaceManager keeps its own copy of the stale-read
    // logic, so this green result says nothing about PersistentWorkspaceManager; the real-manager cases are the
    // QuietPolicy_ tests above.
    [Test]
    public async Task FakeQuietPolicy_ObservedStaleEntry_RefusesWithStaleRead()
    {
        var file = Path.Combine(Path.GetTempPath(), "StaleReadGuard", "FakeOnly", "A.cs");
        var fake = FakeWorkspaceManager.ReadWrite();
        fake.SetTestSolution(SolutionWithDocuments((file, Variant(4))));
        AsAgent("agentA");
        fake.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);

        IWorkspaceMutator mutator = fake;
        var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await mutator.ApplyProposedChangesAsync(
            new()
            {
                [file] = Variant(2)
            }, retryCount: 0, validateChanges: false,
            staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.StaleRead));
        Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.StaleRead));
        Assert.That(ex.Failure.FailedFiles.ContainsKey(new FilePathWrapper(file)), Is.True);
        Assert.That(ex.Failure.SucceededFiles ?? Array.Empty<string>(), Is.Empty);
    }
}
