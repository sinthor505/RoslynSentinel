// ExternalFileDriftService -> Acknowledge and ledger (LedgerList / LedgerFix / LedgerRelease) results and refusals,
// moved from AdminToolsTests / AdminToolsLedgerTests where they exercise only the service. A refusal is a thrown
// InvalidArgumentException / NotFoundException; asserts are on the exception type, its ErrorCode, the typed facts and
// result fields, and the state left behind.
// The ExternalFileDriftTool wrapper (description, error folding) stays covered by AdminToolsTests / AdminToolsLedgerTests.

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("AdminTools")]
public class ExternalFileDriftServiceTests
{
    private const string FileA = "C:\\fake\\Caller1.cs";
    private const string FileB = "C:\\fake\\Caller2.cs";

    private FakeWorkspaceManager _workspaceManager = null!;
    private ExternalFileDriftService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _service = new ExternalFileDriftService(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private static CallSiteLedgerEntry Entry(string entryId, string filePath, int line) => new()
    {
        EntryId = entryId,
        FilePath = filePath,
        Line = line,
        BrokenExpression = "classCLocalVarA.Foo()",
        OldStaticType = "ClassA",
        Status = CallSiteStatus.Ambiguous,
    };

    // Opens a MoveMember ledger with entry-1 (fixed) and entry-2 (unresolved) on the given ledger.
    private static void OpenTwoEntryLedger(IScopedOperationLedger ledger)
    {
        var opened = ledger.TryOpen(
            "MoveMember",
            [Entry("entry-1", FileA, 1), Entry("entry-2", FileB, 5)],
            out var rejectionReason,
            openingChangeId: "move-change-id");
        Assert.That(opened, Is.True, rejectionReason);
        ledger.RecordFix(["entry-1"], "fix-change-id");
    }

    // ---- Acknowledge ----

    [Test]
    public void Acknowledge_Partial_ClearsNamedFilesAndNamesRemainingFiles()
    {
        var health = new StubHealth("A.cs", "B.cs", "C.cs");

        var result = ExternalFileDriftService.AcknowledgeDrift(health, "A.cs", ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles);

        Assert.That(health.Tracked, Is.EqualTo(new[] { "B.cs", "C.cs" }));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Operation, Is.EqualTo(ExternalFileDriftOperation.Acknowledge));
            Assert.That(result.ClearedFiles, Is.EqualTo(new[] { "A.cs" }));
            Assert.That(result.TrackedFiles, Is.EqualTo(new[] { "B.cs", "C.cs" }));
            Assert.That(result.UnmatchedNames, Is.Empty);
            Assert.That(result.Facts, Is.Empty);
        }
    }

    [Test]
    public void Acknowledge_NoFilesDefaultScope_IsInvalidArgumentAndClearsNothing()
    {
        var health = new StubHealth("A.cs", "B.cs", "C.cs");

        var ex = Assert.Throws<InvalidArgumentException>(() =>
            ExternalFileDriftService.AcknowledgeDrift(health, files: null, ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles))!;

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(ex.Facts, Is.EqualTo(new[] { new DriftHint(DriftHintKey.ListFiles), new DriftHint(DriftHintKey.AcknowledgeAll) }));
        Assert.That(health.Tracked, Has.Count.EqualTo(3));
    }

    [Test]
    public void Acknowledge_BlankNamesOnly_IsNotFoundWithListFact()
    {
        var health = new StubHealth("A.cs");

        var ex = Assert.Throws<NotFoundException>(() =>
            ExternalFileDriftService.AcknowledgeDrift(health, "[\"  \"]", ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles))!;

        Assert.That(ex.Facts, Is.EqualTo(new[] { new DriftHint(DriftHintKey.ListFiles) }));
        Assert.That(health.Tracked, Has.Count.EqualTo(1));
    }

    [Test]
    public void Acknowledge_ConfirmAll_ClearsEverythingFromVisibilityList()
    {
        var health = new StubHealth("A.cs", "B.cs", "C.cs");

        var result = ExternalFileDriftService.AcknowledgeDrift(health, files: null, ExternalFileDriftAcknowledgeScope.ConfirmAll);

        Assert.That(health.Tracked, Is.Empty);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ClearedFiles, Is.EqualTo(new[] { "A.cs", "B.cs", "C.cs" }));
            Assert.That(result.TrackedFiles, Is.Empty);
        }
    }

    [Test]
    public void Acknowledge_ConfirmAllWithFiles_IsInvalidArgumentAndClearsNothing()
    {
        var health = new StubHealth("A.cs", "B.cs", "C.cs");

        var ex = Assert.Throws<InvalidArgumentException>(() =>
            ExternalFileDriftService.AcknowledgeDrift(health, "A.cs", ExternalFileDriftAcknowledgeScope.ConfirmAll))!;

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(health.Tracked, Has.Count.EqualTo(3));
    }

    [Test]
    public void Acknowledge_PartialWithUnknownName_ClearsTrackedNameAndNamesUnknownOne()
    {
        var health = new StubHealth("A.cs", "B.cs");

        var result = ExternalFileDriftService.AcknowledgeDrift(health, "A.cs,nope.cs", ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles);

        Assert.That(health.Tracked, Is.EqualTo(new[] { "B.cs" }));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ClearedFiles, Is.EqualTo(new[] { "A.cs" }));
            Assert.That(result.UnmatchedNames, Is.EqualTo(new[] { "nope.cs" }));
            Assert.That(result.Facts, Does.Contain(new DriftHint(DriftHintKey.ListFiles)));
        }
    }

    [Test]
    public void Acknowledge_AllUnknownNames_IsNotFoundAndClearsNothing()
    {
        var health = new StubHealth("A.cs", "B.cs");

        var ex = Assert.Throws<NotFoundException>(() =>
            ExternalFileDriftService.AcknowledgeDrift(health, "nope.cs", ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles))!;

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Facts, Does.Contain(new DriftHint(DriftHintKey.ListFiles)));
        Assert.That(health.Tracked, Has.Count.EqualTo(2));
    }

    // ---- LedgerList ----

    [Test]
    public void LedgerList_OpenLedger_ReportsOperationEntriesAndNextSteps()
    {
        var engine = new ScopedOperationLedgerEngine();
        OpenTwoEntryLedger(engine);

        var result = ExternalFileDriftService.Ledger(engine, ExternalFileDriftOperation.LedgerList, null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.LedgerOperation, Is.EqualTo("MoveMember"));
            Assert.That(result.OpeningChangeId, Is.EqualTo("move-change-id"));
            Assert.That(result.LedgerEntryTotal, Is.EqualTo(2));
            Assert.That(result.Caveat, Is.Null);
            Assert.That(result.UnresolvedCount, Is.EqualTo(1));
            // Unresolved entries come first so a cap never hides the ones still blocking writes.
            Assert.That(result.LedgerEntries.Select(e => e.EntryId), Is.EqualTo(new[] { "entry-2", "entry-1" }));
            Assert.That(result.LedgerEntries.Select(e => (e.FilePath, e.Line)), Is.EqualTo(new[] { (FileB, 5), (FileA, 1) }));
            Assert.That(result.Facts, Is.EqualTo(new[] { new LedgerHint(LedgerHintKey.Fix, "entry-2"), new LedgerHint(LedgerHintKey.Release) }));
        }
    }

    [Test]
    public void LedgerList_EveryEntryFixed_OffersOnlyRelease()
    {
        var engine = new ScopedOperationLedgerEngine();
        OpenTwoEntryLedger(engine);
        engine.RecordFix(["entry-2"], "fix-change-id");

        var result = ExternalFileDriftService.Ledger(engine, ExternalFileDriftOperation.LedgerList, null);

        Assert.That(result.Facts, Is.EqualTo(new[] { new LedgerHint(LedgerHintKey.Release) }));
    }

    [Test]
    public void LedgerList_NullLedger_IsInvalidArgument()
    {
        var ex = Assert.Throws<InvalidArgumentException>(() =>
            ExternalFileDriftService.Ledger(null, ExternalFileDriftOperation.LedgerList, null))!;

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public void Ledger_NonLedgerOperation_IsInvalidArgument()
    {
        var ex = Assert.Throws<InvalidArgumentException>(() =>
            ExternalFileDriftService.Ledger(new ScopedOperationLedgerEngine(), ExternalFileDriftOperation.Status, null))!;

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    // ---- LedgerFix ----

    [Test]
    public void LedgerFix_UnknownId_IsNotFoundAndChangesNothing()
    {
        var engine = new ScopedOperationLedgerEngine();
        OpenTwoEntryLedger(engine);

        var ex = Assert.Throws<NotFoundException>(() =>
            ExternalFileDriftService.Ledger(engine, ExternalFileDriftOperation.LedgerFix, "no-such-entry"))!;

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Facts, Does.Contain(new LedgerHint(LedgerHintKey.List)));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(engine.GetOpenEntries().Single(e => e.EntryId == "entry-2").IsFixed, Is.False);
            Assert.That(engine.OpenOperationName, Is.EqualTo("MoveMember"));
        }
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void LedgerFix_EmptyEntryIds_IsInvalidArgument(string? entryIds)
    {
        var engine = new ScopedOperationLedgerEngine();
        OpenTwoEntryLedger(engine);

        var ex = Assert.Throws<InvalidArgumentException>(() =>
            ExternalFileDriftService.Ledger(engine, ExternalFileDriftOperation.LedgerFix, entryIds))!;

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(ex.Facts, Is.EqualTo(new[] { new LedgerHint(LedgerHintKey.List) }));
        Assert.That(engine.GetOpenEntries().Single(e => e.EntryId == "entry-2").IsFixed, Is.False);
    }

    [Test]
    public void LedgerFix_OneOfTwoRemaining_LeavesLedgerOpen()
    {
        // Both entries start unresolved, so fixing one must leave the other still blocking.
        var engine = new ScopedOperationLedgerEngine();
        var opened = engine.TryOpen(
            "MoveMember",
            [Entry("entry-1", FileA, 1), Entry("entry-2", FileB, 5)],
            out var rejectionReason,
            openingChangeId: "move-change-id");
        Assert.That(opened, Is.True, rejectionReason);

        var result = ExternalFileDriftService.Ledger(engine, ExternalFileDriftOperation.LedgerFix, "entry-2");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.MarkedFixedCount, Is.EqualTo(1));
            Assert.That(result.UnresolvedCount, Is.EqualTo(1));
            Assert.That(result.LedgerReleased, Is.False);
            Assert.That(result.Caveat, Is.Not.Null);
            Assert.That(result.Facts, Is.EqualTo(new[] { new LedgerHint(LedgerHintKey.List) }));
            Assert.That(engine.OpenOperationName, Is.EqualTo("MoveMember"));
            Assert.That(engine.GetOpenEntries().Single(e => e.EntryId == "entry-2").IsFixed, Is.True);
            Assert.That(engine.GetOpenEntries().Single(e => e.EntryId == "entry-1").IsFixed, Is.False);
        }
    }

    [Test]
    public void LedgerFix_LastUnresolvedEntry_ReleasesLedgerSoANewOneCanOpen()
    {
        var engine = new ScopedOperationLedgerEngine();
        OpenTwoEntryLedger(engine);

        var result = ExternalFileDriftService.Ledger(engine, ExternalFileDriftOperation.LedgerFix, "entry-2");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.LedgerReleased, Is.True);
            Assert.That(result.UnresolvedCount, Is.Zero);
            Assert.That(result.LedgerOperation, Is.EqualTo("MoveMember"));
            Assert.That(result.Caveat, Is.Not.Null);
            Assert.That(result.Facts, Is.Empty);
            Assert.That(engine.GetOpenEntries(), Is.Empty);
            Assert.That(engine.OpenOperationName, Is.Null);
        }

        var reopened = engine.TryOpen("MoveMember", [Entry("entry-3", FileA, 9)], out var rejectionReason);
        Assert.That(reopened, Is.True, rejectionReason);
    }

    // ---- LedgerRelease ----

    [Test]
    public void LedgerRelease_WithUnresolvedEntries_AbandonsAndSaysHowMany()
    {
        var engine = new ScopedOperationLedgerEngine();
        OpenTwoEntryLedger(engine);

        var result = ExternalFileDriftService.Ledger(engine, ExternalFileDriftOperation.LedgerRelease, null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.AbandonedCount, Is.EqualTo(1));
            Assert.That(result.Caveat, Is.Not.Null);
            Assert.That(result.LedgerReleased, Is.True);
            Assert.That(result.LedgerOperation, Is.EqualTo("MoveMember"));
            Assert.That(engine.GetOpenEntries(), Is.Empty);
            Assert.That(engine.OpenOperationName, Is.Null);
        }
    }

    [Test]
    public void LedgerRelease_NoLedgerOpen_ChangesNothing()
    {
        var engine = new ScopedOperationLedgerEngine();

        var result = ExternalFileDriftService.Ledger(engine, ExternalFileDriftOperation.LedgerRelease, null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.LedgerReleased, Is.False);
            Assert.That(result.LedgerOperation, Is.Null);
            Assert.That(result.AbandonedCount, Is.Zero);
            Assert.That(engine.OpenOperationName, Is.Null);
        }
    }

    // ---- ExternalFileDrift entry point ----

    [TestCase(ExternalFileDriftOperation.Status)]
    [TestCase(ExternalFileDriftOperation.List)]
    [TestCase(ExternalFileDriftOperation.Acknowledge)]
    [TestCase(ExternalFileDriftOperation.LedgerList)]
    [TestCase(ExternalFileDriftOperation.LedgerRelease)]
    public void EntryIds_OnNonLedgerFixOperation_IsInvalidArgument(ExternalFileDriftOperation operation)
    {
        var ex = Assert.Throws<InvalidArgumentException>(() =>
            _service.ExternalFileDrift(operation, files: null, ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles, entryIds: "entry-1"))!;

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public void FilesWithStatus_IsInvalidArgument()
    {
        var ex = Assert.Throws<InvalidArgumentException>(() =>
            _service.ExternalFileDrift(ExternalFileDriftOperation.Status, "a.cs", ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles, entryIds: null))!;

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [TestCase(ExternalFileDriftOperation.Status)]
    [TestCase(ExternalFileDriftOperation.List)]
    public void StatusAndList_OnFreshManager_ReportNoTrackedChanges(ExternalFileDriftOperation operation)
    {
        var result = _service.ExternalFileDrift(operation, null, ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles, null);

        Assert.That(result.Operation, Is.EqualTo(operation));
        Assert.That(result.TrackedFiles, Is.Empty);
    }

    // Stub drift source: the real manager cannot be seeded with drift without a file-watcher round trip.
    private sealed class StubHealth : IWorkspaceHealthReporter
    {
        public StubHealth(params string[] driftPaths)
        {
            Tracked = new List<string>(driftPaths);
        }

        public List<string> Tracked
        {
            get;
        }

        public List<string> GetExternalFileChanges() => new(Tracked);

        public void ClearExternalFileChanges() => Tracked.Clear();

        public void ClearExternalFileChanges(IReadOnlyCollection<string> paths) => Tracked.RemoveAll(t => paths.Contains(t));

        public void RegisterOwnWrites(IReadOnlyCollection<string> paths) => throw new NotImplementedException();

        public Task<List<string>> GetContentExternalFileChangesAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();

        public IEnumerable<string> GetDiagnostics() => throw new NotImplementedException();

        public HealthComponents GetHealthComponents() => throw new NotImplementedException();

        public List<string> GetWorkspaceLoadErrors() => throw new NotImplementedException();

        public WorkspaceStatus GetWorkspaceStatus() => throw new NotImplementedException();
    }
}
