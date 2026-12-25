using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Common;

[TestFixture]
public class EditAttributionRevalidationTests
{
    private const string AOriginal = "namespace T;\r\npublic class A\r\n{\r\n    public int M() => 1;\r\n    public int N() => 2;\r\n}\r\n";
    private const string BOriginal = "namespace T;\r\npublic class B\r\n{\r\n    public int C() => 0;\r\n}\r\n";
    private const string ANoM = "namespace T;\r\npublic class A\r\n{\r\n    public int N() => 2;\r\n}\r\n";
    private const string BCallsM = "namespace T;\r\npublic class B\r\n{\r\n    public int C() => new A().M();\r\n}\r\n";
    private const string BOk = "namespace T;\r\npublic class B\r\n{\r\n    public int C() => new A().N();\r\n}\r\n";
    private const string BMissing = "namespace T;\r\npublic class B\r\n{\r\n    public int C() => new Missing().M();\r\n}\r\n";

    private string _dir = null!;
    private string _aPath = null!;
    private string _bPath = null!;
    private Solution _solution = null!;
    private PersistentWorkspaceManager? _realManager;

    // Built on first use, so tests that only need the fake never create the real manager.
    private PersistentWorkspaceManager Manager => _realManager ??= BuildRealManager();
    private EditAttributionLedger Ledger => Manager.EditAttribution.EditAttributions;

    private PersistentWorkspaceManager BuildRealManager()
    {
        var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        manager.EolModeOverride = EolMode.Crlf;
        manager.SetTestSolution(_solution);
        return manager;
    }

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "EditAttributionRevalidation", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(_dir);
        _aPath = Path.Combine(_dir, "A.cs");
        _bPath = Path.Combine(_dir, "B.cs");
        File.WriteAllText(_aPath, AOriginal);
        File.WriteAllText(_bPath, BOriginal);

        var projectId = ProjectId.CreateNewId();
        _solution = new AdhocWorkspace().CurrentSolution
            .AddProject(ProjectInfo.Create(projectId, VersionStamp.Default, "Revalidate", "Revalidate", LanguageNames.CSharp,
                metadataReferences: new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) }))
            .AddDocument(DocumentId.CreateNewId(projectId), "A.cs", SourceText.From(AOriginal), filePath: _aPath)
            .AddDocument(DocumentId.CreateNewId(projectId), "B.cs", SourceText.From(BOriginal), filePath: _bPath);
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        _realManager?.Dispose();
        _realManager = null;
        Directory.Delete(_dir, recursive: true);
    }

    private OperationContext Context(string? agent, bool gatePassed)
    {
        var ctx = new OperationContext(agent, "implementer", "ReplaceSnippet", "race test", Ledger.CurrentSeq);
        if (gatePassed)
        {
            ctx.MarkGatePassed();
        }

        return ctx;
    }

    private ValidationEngine Validation() =>
        Support.Basic.TestTools.Create<ValidationEngine>(Manager);

    [Test]
    public async Task GatePassedThenForeignWriteBreaksIt_IsRefused()
    {
        var caller = Context("agent-b", true);
        OperationContext.Set(Context("agent-a", false));
        await Manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_aPath] = ANoM });

        OperationContext.Set(caller);
        var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_bPath] = BCallsM }));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.ConcurrentEditRefused));
        Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.ConcurrentEditRefused));
        var writer = ex.Failure.Facts.OfType<RoslynSentinel.Common.EngineHints.OtherAgentHint>().Single();
        Assert.That(writer.Key, Is.EqualTo(RoslynSentinel.Common.EngineHints.OtherAgentHintKey.FileWriter));
        Assert.That(writer.AgentId, Is.EqualTo("agent-a"));
        Assert.That(writer.Tool, Is.EqualTo("ReplaceSnippet"));
        Assert.That(ex.Failure.FailedFiles.ContainsKey(_bPath), Is.True);
        Assert.That(ex.Failure.Facts.OfType<RoslynSentinel.Engines.Core.NotFound.ReadTargetHint>(), Is.EqualTo(new[] { new RoslynSentinel.Engines.Core.NotFound.ReadTargetHint(_bPath) }));
        Assert.That(File.ReadAllText(_bPath), Is.EqualTo(BOriginal));
    }

    [Test]
    public async Task ForeignWriteButStillCompiles_Proceeds()
    {
        var caller = Context("agent-b", true);
        OperationContext.Set(Context("agent-a", false));
        await Manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_aPath] = ANoM });

        OperationContext.Set(caller);
        await Manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_bPath] = BOk });
        Assert.That(File.ReadAllText(_bPath), Is.EqualTo(BOk));
    }

    [Test]
    public async Task NoForeignWrite_DoesNotRevalidate()
    {
        OperationContext.Set(Context("agent-b", true));
        var result = await Manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_bPath] = BMissing });
        Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(result), Is.False);
    }

    [Test]
    public async Task GateNotPassed_DoesNotRevalidate()
    {
        var caller = Context("agent-b", false);
        OperationContext.Set(Context("agent-a", false));
        var first = await Manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_aPath] = ANoM });
        Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(first), Is.False);

        OperationContext.Set(caller);
        var result = await Manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_bPath] = BCallsM });
        Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(result), Is.False);
    }

    [Test]
    public async Task OwnEarlierWrite_DoesNotRevalidate()
    {
        var caller = Context("agent-b", true);
        OperationContext.Set(caller);
        var first = await Manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_aPath] = ANoM });
        Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(first), Is.False);

        var result = await Manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_bPath] = BCallsM });
        Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(result), Is.False);
    }

    [Test]
    public async Task CallerWithoutIdentity_DoesNotRevalidate()
    {
        var caller = Context(null, true);
        OperationContext.Set(Context("agent-a", false));
        var first = await Manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_aPath] = ANoM });
        Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(first), Is.False);

        OperationContext.Set(caller);
        var result = await Manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_bPath] = BCallsM });
        Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(result), Is.False);
    }

    [Test]
    public async Task AnonymousForeignWriter_DoesNotRevalidate()
    {
        var caller = Context("agent-b", true);
        OperationContext.Set(Context(null, false));
        var first = await Manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_aPath] = ANoM });
        Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(first), Is.False);

        OperationContext.Set(caller);
        var result = await Manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_bPath] = BCallsM });
        Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(result), Is.False);
    }

    [Test]
    public async Task GatePassed_IsMarkedByHelper()
    {
        OperationContext.Set(new OperationContext("agent-b", "implementer", "ReplaceSnippet", "race test", 0));
        using var fake = FakeWorkspaceManager.ReadWrite();
        fake.EolModeOverride = EolMode.Crlf;
        fake.SetTestSolution(_solution);
        await new ValidateAndApplyService(new StubEditAttributionLedgerProvider()).ValidateAndApplyAsync(
            Support.Basic.TestTools.Create<ValidationEngine>(fake), fake, NullLogger.Instance,
            new Dictionary<FilePathWrapper, string> { [_bPath] = BOk }, "RevalidationTest");

        Assert.That(OperationContext.Current?.GatePassed, Is.True);
    }

    [Test]
    public async Task GateFailure_DoesNotMark()
    {
        OperationContext.Set(new OperationContext("agent-b", "implementer", "ReplaceSnippet", "race test", 0));
        using var fake = FakeWorkspaceManager.ReadWrite();
        fake.EolModeOverride = EolMode.Crlf;
        fake.SetTestSolution(_solution);
        var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await new ValidateAndApplyService(new StubEditAttributionLedgerProvider()).ValidateAndApplyAsync(
            Support.Basic.TestTools.Create<ValidationEngine>(fake), fake, NullLogger.Instance,
            new Dictionary<FilePathWrapper, string> { [_bPath] = BMissing }, "RevalidationTest"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
        Assert.That(ex.Failure.Diagnostics, Is.Not.Null);
        Assert.That(OperationContext.Current?.GatePassed, Is.False);
    }

    // Throws from the ledger read a chokepoint guard makes, to fault that guard.
    private sealed class FaultingLedger : EditAttributionLedger
    {
        public Exception? OnGetLatest
        {
            get; set;
        }

        public Exception? OnLatestForeignSince
        {
            get; set;
        }

        public override EditAttribution? GetLatest(string path) =>
            OnGetLatest is { } fault ? throw fault : base.GetLatest(path);

        public override EditAttribution? LatestForeignSince(long afterSeq, string agentId) =>
            OnLatestForeignSince is { } fault ? throw fault : base.LatestForeignSince(afterSeq, agentId);
    }

    private FaultingLedger InstallFaultingLedger()
    {
        var ledger = new FaultingLedger();
        Manager.SetTestEditAttributionLedger(ledger);
        return ledger;
    }

    // Agent A writes A.cs after agent B's call started, so B's write reaches the re-validation compile.
    private async Task<OperationContext> CallerWithForeignWriteAsync()
    {
        var caller = Context("agent-b", true);
        OperationContext.Set(Context("agent-a", false));
        await Manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_aPath] = ANoM });
        return caller;
    }

    [Test]
    public async Task ConcurrentEditCheckThrows_IsRefusedAndNothingWritten()
    {
        var ledger = InstallFaultingLedger();
        ledger.OnGetLatest = new InvalidOperationException("injected fault");
        OperationContext.Set(Context("agent-b", false));

        var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_bPath] = BOk }));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.WriteGuardFailed));
        Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.WriteGuardFailed));
        // SIGNAL-GAP: a typed guard name on the guard-failure WriteFailure; it is only in the summary text.
        Assert.That(ex.Failure.FailedFiles.ContainsKey(_bPath), Is.True);
        Assert.That(ex.Failure.SucceededFiles, Is.Empty);
        Assert.That(File.ReadAllText(_bPath), Is.EqualTo(BOriginal));
    }

    [Test]
    public async Task RevalidationThrows_IsRefusedAndNothingWritten()
    {
        var ledger = InstallFaultingLedger();
        var caller = await CallerWithForeignWriteAsync();
        ledger.OnLatestForeignSince = new InvalidOperationException("injected fault");
        OperationContext.Set(caller);

        var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_bPath] = BOk }));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.WriteGuardFailed));
        Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.WriteGuardFailed));
        Assert.That(ex.Failure.FailedFiles.ContainsKey(_bPath), Is.True);
        Assert.That(ex.Failure.SucceededFiles, Is.Empty);
        Assert.That(File.ReadAllText(_bPath), Is.EqualTo(BOriginal));
    }

    [Test]
    public async Task ConcurrentEditCheckCancelled_PropagatesAndNothingWritten()
    {
        var ledger = InstallFaultingLedger();
        ledger.OnGetLatest = new OperationCanceledException();
        OperationContext.Set(Context("agent-b", false));

        await Assert.ThrowsAsync<OperationCanceledException>(async () => await Manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_bPath] = BOk }));

        Assert.That(File.ReadAllText(_bPath), Is.EqualTo(BOriginal));
    }

    [Test]
    public async Task RevalidationCancelled_PropagatesAndNothingWritten()
    {
        var ledger = InstallFaultingLedger();
        var caller = await CallerWithForeignWriteAsync();
        ledger.OnLatestForeignSince = new OperationCanceledException();
        OperationContext.Set(caller);

        await Assert.ThrowsAsync<OperationCanceledException>(async () => await Manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_bPath] = BOk }));

        Assert.That(File.ReadAllText(_bPath), Is.EqualTo(BOriginal));
    }

    [Test]
    public void LatestForeignSince_PicksNewestForeignAndSkipsOthers()
    {
        var ledger = new EditAttributionLedger();
        var pathA = Path.Combine(_dir, "A.cs");
        var pathB = Path.Combine(_dir, "B.cs");

        ledger.Append(pathA, new OperationContext("a", "implementer", "ReplaceSnippet", "t", 0), EditAttributionOp.Write, "hash");
        ledger.Append(pathB, new OperationContext("b", "implementer", "ReplaceSnippet", "t", 0), EditAttributionOp.Write, "hash");
        ledger.Append(pathA, new OperationContext("a", "implementer", "ReplaceSnippet", "t", 0), EditAttributionOp.Write, "hash");
        ledger.Append(pathA, new OperationContext(null, "implementer", "ReplaceSnippet", "t", 0), EditAttributionOp.Write, "hash");

        Assert.That(ledger.LatestForeignSince(0, "a")?.AgentId, Is.EqualTo("b"));
        Assert.That(ledger.LatestForeignSince(2, "a"), Is.Null);
        Assert.That(ledger.LatestForeignSince(0, "b")?.Seq, Is.EqualTo(3));
    }
}
