// AdminTools -> ExternalFileDrift LedgerList / LedgerFix / LedgerRelease over a scoped operation ledger,
// plus the engine-level ForceRelease contract they depend on. The end-to-end refusal of unrelated writes
// lives in ScopedOperationLedgerRefusalTests (Tests.Battery.Basic) because it needs a real solution on disk.

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.FileEdits;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
public class AdminToolsLedgerTests
{
    private const string FileA = "C:\\fake\\Caller1.cs";
    private const string FileB = "C:\\fake\\Caller2.cs";

    private IWorkspaceManager _workspaceManager = null!;
    private ExternalFileDriftService _tools = null!;

    [SetUp]
    public void SetUp()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _tools = new ExternalFileDriftService(_workspaceManager);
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

    // ---- LedgerList ----

    [Test]
    public void LedgerList_NoLedgerOpen_SaysNoneOpen()
    {
        var result = TestCall.Run(() => _tools.ExternalFileDrift(operation: ExternalFileDriftOperation.LedgerList, files: null, acknowledgeScope: RoslynSentinel.Services.Basic.FileEdits.ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles, entryIds: null));

        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData!.LedgerOperation, Is.Null);
        Assert.That(result.SuccessData.LedgerEntryTotal, Is.Zero);
    }

    // ---- entryIds is LedgerFix-only ----

    [TestCase(ExternalFileDriftOperation.Status)]
    [TestCase(ExternalFileDriftOperation.List)]
    [TestCase(ExternalFileDriftOperation.Acknowledge)]
    [TestCase(ExternalFileDriftOperation.LedgerList)]
    [TestCase(ExternalFileDriftOperation.LedgerRelease)]
    public void EntryIds_OnNonLedgerFixOperation_IsInvalidArgumentRefusal(ExternalFileDriftOperation operation)
    {
        var result = TestCall.Run(() => _tools.ExternalFileDrift(operation: operation, entryIds: "entry-1", files: null, acknowledgeScope: RoslynSentinel.Services.Basic.FileEdits.ExternalFileDriftAcknowledgeScope.ConfirmWithListedFiles));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Message, Does.Contain("entryIds is only used with operation: LedgerFix"));
        Assert.That(result.ErrorData!.Message, Does.Contain("nothing changed"));
    }

    // ---- ForceRelease (engine contract used by LedgerRelease) ----

    [Test]
    public void ForceRelease_WithUnresolvedEntries_ReturnsUnresolvedCountAndClearsOpeningFields()
    {
        var engine = new ScopedOperationLedgerEngine();
        OpenTwoEntryLedger(engine);
        Assert.That(engine.OpeningChangeId, Is.EqualTo("move-change-id"));

        var abandoned = engine.ForceRelease();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(abandoned, Is.EqualTo(1), "only entry-2 was unresolved");
            Assert.That(engine.OpenOperationName, Is.Null);
            Assert.That(engine.OpeningChangeId, Is.Null);
            Assert.That(engine.GetOpenEntries(), Is.Empty);
        }
    }

    [Test]
    public void ForceRelease_NothingOpen_ReturnsZero()
    {
        var engine = new ScopedOperationLedgerEngine();

        Assert.That(engine.ForceRelease(), Is.EqualTo(0));
    }
}
