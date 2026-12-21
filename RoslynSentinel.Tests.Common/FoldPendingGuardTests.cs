using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Common;

// Fold-pending guard at the write chokepoint (stale-read follow-ups step 8b): a batch is refused with
// ToolErrorCode.FoldPending, non-latching, when a target's in-memory document differs from its disk pre-image beyond
// the trivia FoldComparison converges (BOM, line endings, per-line trailing whitespace). The refused files are folded
// from disk inline, so the retry sees fresh text. Also covers FoldComparison itself and WriteRefusal's FoldPending
// mapping. Real-manager tests use PersistentWorkspaceManager, never FakeWorkspaceManager.
[TestFixture]
public class FoldPendingGuardTests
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
        var dir = Path.Combine(Path.GetTempPath(), "FoldPendingGuard", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    // Real documents whose FilePath is the temp file, so the fold guard has an in-memory text to compare with disk.
    private static Solution SolutionWithDocuments(params (string File, string Text)[] documents)
    {
        var project = new AdhocWorkspace().AddProject("FoldPending", LanguageNames.CSharp);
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

    private static async Task<string> InMemoryText(PersistentWorkspaceManager manager, string file)
    {
        var documentId = manager.CurrentSolution!.GetDocumentIdsWithFilePath(file).Single();
        return (await manager.CurrentSolution.GetDocument(documentId)!.GetTextAsync()).ToString();
    }

    [TestCase("\uFEFFclass A { }\n", "class A { }\n", TestName = "Bom")]
    [TestCase("class A {\r\n}\r\n", "class A {\n}\n", TestName = "CrlfVsLf")]
    [TestCase("class A {  \n}\n", "class A {\n}\n", TestName = "TrailingSpacesPerLine")]
    public void Compare_DiffersOnlyByBomEolOrTrailingWhitespace_IsConverged(string disk, string memory)
    {
        Assert.That(FoldComparison.Compare(disk, memory), Is.EqualTo(FoldComparisonOutcome.Converged));
    }

    [Test]
    public void Compare_IdenticalText_IsEqual()
    {
        Assert.That(FoldComparison.Compare("class A { }\n", "class A { }\n"), Is.EqualTo(FoldComparisonOutcome.Equal));
    }

    [TestCase("// old\nclass A { }\n", "// new\nclass A { }\n", TestName = "ChangedComment")]
    [TestCase("class A { }\n", "class A { }", TestName = "FinalNewlineDiffers")]
    public void Compare_ContentOrFinalNewlineDiffers_IsMismatch(string disk, string memory)
    {
        Assert.That(FoldComparison.Compare(disk, memory), Is.EqualTo(FoldComparisonOutcome.Mismatch));
    }

    private const string ToolName = "WriteFile";
    private const string Dir = @"C:\repo\src\";

    private static string FileNamed(int index) => $@"{Dir}F{index:D2}.cs";

    private static ApplyChangesResult FoldPendingRefusal(params string[] files)
    {
        var failed = new Dictionary<FilePathWrapper, string>();
        foreach (var file in files)
        {
            failed.Add(new FilePathWrapper(file), "changing on disk; retry in a moment");
        }

        return new ApplyChangesResult(
            IsError: true,
            SucceededFiles: new List<string>(),
            FailedFiles: failed,
            Summary: "FoldPending",
            RefusalCode: FailureCode.FoldPending);
    }

    [Test]
    public void FoldPendingSingleFile_MapsToFoldPendingErrorNamingFileAndRetry()
    {
        var file = FileNamed(1);

        var mapped = WriteRefusal.TryMap(ToolName, FoldPendingRefusal(file), out var error);

        Assert.That(mapped, Is.True);
        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.FoldPending));
        Assert.That(error.Message, Does.Contain(file));
        Assert.That(error.Message, Does.Contain("is changing on disk; retry in a moment"));
    }

    [Test]
    public void FoldPendingTwelveFiles_ListsFirstTenAndCountsTheRestAsMore()
    {
        var files = Enumerable.Range(1, 12).Select(FileNamed).ToArray();

        var mapped = WriteRefusal.TryMap(ToolName, FoldPendingRefusal(files), out var error);

        Assert.That(mapped, Is.True);
        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.FoldPending));
        for (var i = 0; i < 10; i++)
        {
            Assert.That(error.Message, Does.Contain(files[i]), $"first ten should be listed: {files[i]}");
        }

        for (var i = 10; i < 12; i++)
        {
            Assert.That(error.Message, Does.Not.Contain(files[i]), $"file beyond the first ten should not be listed: {files[i]}");
        }

        Assert.That(error.Message, Does.Contain("and 2 more"));
    }

    [Test]
    public async Task DiskDivergesFromMemory_RefusesWithFoldPendingWritesNothingAndDoesNotLatch()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Variant(3));
            using var manager = NewManager((file, Original));
            AsAgent("agentA");

            var refused = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false);

            Assert.That(refused.IsError, Is.True, refused.Summary);
            Assert.That(refused.RefusalCode, Is.EqualTo(FailureCode.FoldPending));
            Assert.That(refused.Summary, Does.StartWith("FoldPending:"));
            Assert.That(refused.FailedFiles.ContainsKey(new FilePathWrapper(file)), Is.True);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(3)),
                "A fold refusal must not write anything.");
                        Assert.That(await InMemoryText(manager, file), Is.EqualTo(Variant(3)),
                "The refused file must be folded from disk inline.");

            var retried = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false);

            Assert.That(retried.IsError, Is.False, retried.Summary);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(2)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task OneDivergingTargetInBatch_RefusesWholeBatchAndWritesNeither()
    {
        var dir = NewTempDir();
        try
        {
            var diverged = Path.Combine(dir, "Diverged.cs");
            var clean = Path.Combine(dir, "Clean.cs");
            File.WriteAllText(diverged, Variant(3));
            File.WriteAllText(clean, Original);
            using var manager = NewManager((diverged, Original), (clean, Original));
            AsAgent("agentA");

            var refused = await manager.ApplyProposedChangesAsync(
                new() { [diverged] = Variant(2), [clean] = Variant(2) }, retryCount: 0, validateChanges: false);

            Assert.That(refused.IsError, Is.True, refused.Summary);
            Assert.That(refused.RefusalCode, Is.EqualTo(FailureCode.FoldPending));
            Assert.That(refused.FailedFiles.ContainsKey(new FilePathWrapper(diverged)), Is.True);
            Assert.That(refused.FailedFiles.ContainsKey(new FilePathWrapper(clean)), Is.False,
                "Only the diverging file is named; the clean file is refused by the batch, not by its own check.");
            Assert.That(await File.ReadAllTextAsync(diverged), Is.EqualTo(Variant(3)));
            Assert.That(await File.ReadAllTextAsync(clean), Is.EqualTo(Original),
                "All-or-nothing: the clean file must not be written when the batch is refused.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task DiskDivergesFromMemory_ExactRestore_IsNotRefused()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Variant(3));
            using var manager = NewManager((file, Original));
            AsAgent("agentA");

            var result = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false, exactRestore: true);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(result.RefusalCode, Is.Not.EqualTo(FailureCode.FoldPending));
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(2)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task NewFileWithNoDocument_IsNotChecked()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "New.cs");
            using var manager = NewManager();
            AsAgent("agentA");

            var result = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(result.RefusalCode, Is.Not.EqualTo(FailureCode.FoldPending));
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(2)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task TargetWithNoDiskPreImage_IsNotChecked()
    {
        var dir = NewTempDir();
        try
        {
            // The document exists in memory but the file does not exist on disk, so there is no pre-image to compare.
            var file = Path.Combine(dir, "A.cs");
            using var manager = NewManager((file, Variant(4)));
            AsAgent("agentA");

            var result = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(result.RefusalCode, Is.Not.EqualTo(FailureCode.FoldPending));
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(2)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task StaleReadOfFourFiles_CarriesAReadTargetForThreeOfThem()
    {
        var dir = NewTempDir();
        try
        {
            var files = Enumerable.Range(1, 4).Select(i => Path.Combine(dir, $"F{i}.cs")).ToArray();
            foreach (var file in files)
            {
                File.WriteAllText(file, Variant(3));
            }

            using var manager = NewManager();
            AsAgent("agentA");
            var changes = new Dictionary<FilePathWrapper, string>();
            foreach (var file in files)
            {
                manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
                changes[file] = Variant(2);
            }

            var result = await manager.ApplyProposedChangesAsync(
                new DocumentChangeSet(changes), retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale);

            Assert.That(result.RefusalCode, Is.EqualTo(FailureCode.StaleRead), result.Summary);
            var targets = result.Facts.Cast<ReadTargetHint>().Select(f => f.FilePath).ToList();
            Assert.That(targets, Has.Count.EqualTo(3));
            Assert.That(targets, Is.Unique);
            Assert.That(targets, Is.SubsetOf(files));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task SecondMismatchSinceTheLastFold_FindingCarriesTheReloadFact()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            var solutionPath = Path.Combine(dir, "T.sln");
            File.WriteAllText(file, Variant(3));
            var workspace = new AdhocWorkspace();
            workspace.AddSolution(SolutionInfo.Create(SolutionId.CreateNewId(), VersionStamp.Create(), filePath: solutionPath));
            var project = workspace.AddProject("FoldPending", LanguageNames.CSharp);
            var solution = project.AddDocument("A.cs", SourceText.From(Original), filePath: file).Project.Solution;
            using var manager = NewManager();
            manager.SetTestSolution(solution);
            AsAgent("agentA");
            // The state a refusal leaves when the refold did not converge (not reachable without a racing writer):
            // the path is marked as refused and memory still differs from disk.
            var marked = (System.Collections.Concurrent.ConcurrentDictionary<string, byte>)typeof(PersistentWorkspaceManager)
                .GetField("_foldRefusedFiles", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(manager)!;
            marked[file] = 0;

            var result = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false);

            Assert.That(result.IsError, Is.False, result.Summary);
            var finding = result.OtherData!.Single(f => f.Severity == FindingSeverity.Warning);
            Assert.That(finding.Fact, Is.EqualTo(new WorkspaceReloadHint(solutionPath)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task StaleLedgerEntryAndDivergence_RefusesWithStaleReadNotFoldPending()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager((file, Variant(4)));
            AsAgent("agentA");
            manager.ObservedContent.RecordObserved(new FilePathWrapper(file), Original);
            File.WriteAllText(file, Variant(3));

            var result = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale);

            Assert.That(result.IsError, Is.True, result.Summary);
            Assert.That(result.RefusalCode, Is.EqualTo(FailureCode.StaleRead),
                "StaleRead wins over FoldPending for the same target.");
            Assert.That(result.Facts, Is.EqualTo(new IEngineHint[] { new ReadTargetHint(file) }));
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(3)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task CrlfOnDiskWhereMemoryHasLf_ProceedsWithConvergedInfoFinding()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original);
            using var manager = NewManager((file, Original.Replace("\r\n", "\n")));
            AsAgent("agentA");

            var result = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(2)));
            Assert.That(result.OtherData, Is.Not.Null);
            Assert.That(result.OtherData!.Any(f => f.Source == "WriteChokepoint"
                && f.Severity == FindingSeverity.Info && f.Message.Contains("converged")), Is.True,
                "A converged target must carry an Info finding from WriteChokepoint.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task TrailingWhitespaceOnDisk_ProceedsWithConvergedInfoFinding()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Original.Replace("=> 1;", "=> 1;   "));
            using var manager = NewManager((file, Original));
            AsAgent("agentA");

            var result = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(2)));
            Assert.That(result.OtherData, Is.Not.Null);
            Assert.That(result.OtherData!.Any(f => f.Source == "WriteChokepoint"
                && f.Severity == FindingSeverity.Info && f.Message.Contains("converged")), Is.True,
                "A converged target must carry an Info finding from WriteChokepoint.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [TestCase(StaleReadPolicy.None)]
    [TestCase(StaleReadPolicy.RefuseIfObservedStale)]
    [TestCase(StaleReadPolicy.RefuseIfObservedStaleQuiet)]
    public async Task DiskDivergesFromMemory_RefusedUnderEveryStaleReadPolicy(StaleReadPolicy policy)
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Variant(3));
            using var manager = NewManager((file, Original));
            AsAgent("agentA");

            var result = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false,
                staleReadPolicy: policy);

            Assert.That(result.IsError, Is.True, result.Summary);
            Assert.That(result.RefusalCode, Is.EqualTo(FailureCode.FoldPending));
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(3)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // Pre-seeds the private fold ledger (reflection) so the next Mismatch on the file takes the persisting-mismatch path: Warning, no refusal.
    private static void SeedFoldRefused(PersistentWorkspaceManager manager, string file)
    {
        var field = typeof(PersistentWorkspaceManager).GetField("_foldRefusedFiles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?? throw new InvalidOperationException("PersistentWorkspaceManager._foldRefusedFiles not found; update SeedFoldRefused.");
        var refused = (System.Collections.Concurrent.ConcurrentDictionary<string, byte>)field.GetValue(manager)!;
        refused[file] = 0;
    }

    [Test]
    public async Task ProposedEqualsDiskPreImage_FoldsInlineAndProceedsWithoutRefusal()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Variant(3));
            using var manager = NewManager((file, Original));
            AsAgent("agentA");

            var result = await manager.ApplyProposedChangesAsync(
                new()
                {
                    [file] = Variant(3)
                }, retryCount: 0, validateChanges: false);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(result.RefusalCode, Is.Null, "A no-op write must not be refused with FoldPending.");
            Assert.That(await InMemoryText(manager, file), Is.EqualTo(Variant(3)),
                "The no-op target must be folded from disk inline.");
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(3)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task PersistingMismatchAfterFold_ProceedsWithWarningFindingNamingForceReload()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, Variant(3));
            using var manager = NewManager((file, Original));
            SeedFoldRefused(manager, file);
            AsAgent("agentA");

            var result = await manager.ApplyProposedChangesAsync(
                new()
                {
                    [file] = Variant(2)
                }, retryCount: 0, validateChanges: false);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(result.RefusalCode, Is.Null, "A persisting mismatch must proceed, not be refused.");
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(2)));
            Assert.That(result.OtherData, Is.Not.Null);
            Assert.That(result.OtherData!.Any(f => f.Source == "WriteChokepoint"
                && f.Severity == FindingSeverity.Warning && f.Fact is WorkspaceReloadHint), Is.True,
                "A mismatch that persists after a fold must carry a Warning finding naming the force reload.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
