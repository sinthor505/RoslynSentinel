// ExternalFileDriftService -> Acknowledge and ledger (LedgerList / LedgerFix / LedgerRelease) results and refusals,
// moved from AdminToolsTests / AdminToolsLedgerTests where they exercise only the service. A refusal is a thrown
// InvalidArgumentException / NotFoundException; asserts are on the exception type, its ErrorCode and the state left behind.
// The ExternalFileDriftTool wrapper (description, error folding) stays covered by AdminToolsTests / AdminToolsLedgerTests.

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Tools.Basic;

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

        Assert.That(health.ClearSessionHaltCalls, Is.EqualTo(1));
        Assert.That(health.Tracked, Is.EqualTo(new[] { "B.cs", "C.cs" }));
        Assert.That(result, Does.Contain("B.cs"));
        Assert.That(result, Does.Contain("C.cs"));
        Assert.That(result, Does.StartWith("Cleared 1: A.cs from the drift list."));
    }

    [Test]
    public void Acknowledge_NoFilesDefaultScope_IsInvalidArgumentAndClearsNothing()
    {
        var health = new StubHealth("A.cs", "B.cs", "C.cs");

        var ex = Assert.Throws<InvalidArgumentException>(() =>
            ExternalFileDriftService.AcknowledgeDrift(health, files: null, ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles))!;

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(health.ClearSessionHaltCalls, Is.EqualTo(0));
        Assert.That(health.Tracked, Has.Count.EqualTo(3));
    }

    [Test]
    public void Acknowledge_ConfirmAll_ClearsEverythingFromVisibilityList()
    {
        var health = new StubHealth("A.cs", "B.cs", "C.cs");

        var result = ExternalFileDriftService.AcknowledgeDrift(health, files: null, ExternalFileDriftAcknowledgeScope.ConfirmAll);

        Assert.That(health.ClearSessionHaltCalls, Is.EqualTo(1));
        Assert.That(health.Tracked, Is.Empty);
        Assert.That(result, Is.EqualTo("Cleared 3 tracked external file change(s): A.cs, B.cs, C.cs from the drift list."));
    }

    [Test]
    public void Acknowledge_ConfirmAllWithFiles_IsInvalidArgumentAndClearsNothing()
    {
        var health = new StubHealth("A.cs", "B.cs", "C.cs");

        var ex = Assert.Throws<InvalidArgumentException>(() =>
            ExternalFileDriftService.AcknowledgeDrift(health, "A.cs", ExternalFileDriftAcknowledgeScope.ConfirmAll))!;

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(health.ClearSessionHaltCalls, Is.EqualTo(0));
        Assert.That(health.Tracked, Has.Count.EqualTo(3));
    }

    [Test]
    public void Acknowledge_PartialWithUnknownName_ClearsTrackedNameAndNamesUnknownOne()
    {
        var health = new StubHealth("A.cs", "B.cs");

        var result = ExternalFileDriftService.AcknowledgeDrift(health, "A.cs,nope.cs", ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles);

        Assert.That(health.ClearSessionHaltCalls, Is.EqualTo(1));
        Assert.That(health.Tracked, Is.EqualTo(new[] { "B.cs" }));
        Assert.That(result, Does.StartWith("Cleared 1: A.cs from the drift list."));
        Assert.That(result, Does.Contain("nope.cs"));
    }

    [Test]
    public void Acknowledge_AllUnknownNames_IsNotFoundAndClearsNothing()
    {
        var health = new StubHealth("A.cs", "B.cs");

        var ex = Assert.Throws<NotFoundException>(() =>
            ExternalFileDriftService.AcknowledgeDrift(health, "nope.cs", ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles))!;

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Does.Contain("nope.cs"));
        Assert.That(health.ClearSessionHaltCalls, Is.EqualTo(0));
        Assert.That(health.Tracked, Has.Count.EqualTo(2));
    }

    // ---- LedgerList ----

    [Test]
    public void LedgerList_OpenLedger_NamesOperationEntriesLocationsAndCallText()
    {
        var engine = new ScopedOperationLedgerEngine();
        OpenTwoEntryLedger(engine);

        var text = ExternalFileDriftService.Ledger(engine, ExternalFileDriftOperation.LedgerList, null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.Contain("Ledger open for 'MoveMember'"));
            Assert.That(text, Does.Contain("opened by change move-change-id"));
            Assert.That(text, Does.Contain("2 entries, 1 unresolved"));
            Assert.That(text, Does.Contain($"{FileA}:1"));
            Assert.That(text, Does.Contain($"{FileB}:5"));
            Assert.That(text, Does.Contain(LedgerMessages.FixCall("entry-2")));
            Assert.That(text, Does.Contain(LedgerMessages.ReleaseCall()));
        }
        // Unresolved entries come first so a cap never hides the ones still blocking writes.
        Assert.That(text.IndexOf("entry-2", StringComparison.Ordinal), Is.LessThan(text.IndexOf("entry-1", StringComparison.Ordinal)));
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
        Assert.That(ex.Message, Does.Contain("no-such-entry"));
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

        var text = ExternalFileDriftService.Ledger(engine, ExternalFileDriftOperation.LedgerFix, "entry-2");

        Assert.That(text, Does.Contain("1 unresolved remain; ledger still open"));
        using (Assert.EnterMultipleScope())
        {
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

        var text = ExternalFileDriftService.Ledger(engine, ExternalFileDriftOperation.LedgerFix, "entry-2");

        Assert.That(text, Does.Contain("ledger released"));
        using (Assert.EnterMultipleScope())
        {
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

        var text = ExternalFileDriftService.Ledger(engine, ExternalFileDriftOperation.LedgerRelease, null);

        Assert.That(text, Does.Contain("1 unresolved entry(ies) were abandoned"));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(engine.GetOpenEntries(), Is.Empty);
            Assert.That(engine.OpenOperationName, Is.Null);
        }
    }

    [Test]
    public void LedgerRelease_NoLedgerOpen_ChangesNothing()
    {
        var engine = new ScopedOperationLedgerEngine();

        var text = ExternalFileDriftService.Ledger(engine, ExternalFileDriftOperation.LedgerRelease, null);

        Assert.That(text, Is.EqualTo("Ledger: none open; nothing changed."));
        Assert.That(engine.OpenOperationName, Is.Null);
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

    [Test]
    public void Status_And_List_OnFreshManager_ReportNoTrackedChanges()
    {
        var status = _service.ExternalFileDrift(ExternalFileDriftOperation.Status, null, ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles, null);
        var list = _service.ExternalFileDrift(ExternalFileDriftOperation.List, null, ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles, null);

        Assert.That(status, Does.Contain("tracked external changes: 0"));
        Assert.That(list, Is.EqualTo("No tracked external file changes."));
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

        public int ClearSessionHaltCalls
        {
            get; private set;
        }

        public List<string> GetExternalFileChanges() => new(Tracked);

        public void ClearExternalFileChanges() => Tracked.Clear();

        public void ClearExternalFileChanges(IReadOnlyCollection<string> paths) => Tracked.RemoveAll(t => paths.Contains(t));

        public void RegisterOwnWrites(IReadOnlyCollection<string> paths) => throw new NotImplementedException();

        public void ClearSessionHalt() => ClearSessionHaltCalls++;

        public bool IsSessionHalted() => ClearSessionHaltCalls == 0;

        public Task<List<string>> GetContentExternalFileChangesAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();

        public IEnumerable<string> GetDiagnostics() => throw new NotImplementedException();

        public HealthComponents GetHealthComponents() => throw new NotImplementedException();

        public List<string> GetWorkspaceLoadErrors() => throw new NotImplementedException();

        public WorkspaceStatus GetWorkspaceStatus() => throw new NotImplementedException();
    }
}
