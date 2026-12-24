using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Basic.BuildTest;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Tools.Basic.BuildRunTest;

// KNOWN FLAKE on full/parallel runs (spawns child processes through ChildProcessCapture): disregard a failure here when the change did not touch process spawning; re-run the class alone first.
// Suspected cause: ChildProcessCapture's pool-backed async pipe reads starved under load. Reference fix to copy if confirmed: GitProcess.TryRun dedicated reader threads (docs/current/issues/closed/issue_process_spawn_test_flake.md).
[TestFixture]

[Category("OutOfProcess")] // starts git/dotnet/powershell processes; excluded from RunTest suite "fast" (the default), run with suite "full"
public class BuildDiagnosticsAttributionFindingsTests
{
    private const string BrokenSource = "namespace T;\r\npublic class C { Missing m; }\r\n";

    private string? _dir;
    private FakeWorkspaceManager? _manager;

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        _manager?.Dispose();
        _manager = null;
        if (_dir != null && Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }

        _dir = null;
    }

    private WorkspaceBuildTestService CreateService(string? foreignAgentId)
    {
        _dir = Path.Combine(Path.GetTempPath(), "BuildDiagnosticsAttributionFindings", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(_dir);
        var file = Path.Combine(_dir, "C.cs");
        File.WriteAllText(file, BrokenSource);
        var projectId = ProjectId.CreateNewId();
        var solution = new AdhocWorkspace().CurrentSolution
            .AddProject(ProjectInfo.Create(projectId, VersionStamp.Default, "Broken", "Broken", LanguageNames.CSharp,
                metadataReferences: new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) }))
            .AddDocument(DocumentId.CreateNewId(projectId), "C.cs", SourceText.From(BrokenSource), filePath: file);
        _manager = FakeWorkspaceManager.ReadWrite();
        var ledger = new StubEditAttributionLedgerProvider();
        _manager.EolModeOverride = EolMode.Crlf;
        _manager.SetTestSolution(solution);
        if (foreignAgentId != null)
        {
            ledger.EditAttributions.Append(
                file, new OperationContext(foreignAgentId, "implementer", "ReplaceSnippet", "other agent edit", 0), EditAttributionOp.Write, "hash");
        }

        OperationContext.Set(new OperationContext("agent-a", "implementer", "Build", "build attribution check", 0));
        return new WorkspaceBuildTestService(_manager,
            Support.Basic.TestEngines.DiagnosticEngine(_manager),
            Support.Basic.TestEngines.BuildEngine(_manager),
            Support.Basic.TestEngines.TestRunEngine(_manager),
            NullLogger<WorkspaceBuildTestService>.Instance,
            editAttributionLedgerProvider: ledger);
    }

    [Test]
    public async Task GetDiagnostics_ErrorFileLastWrittenByOtherAgent_CarriesFinding()
    {
        var impl = CreateService("agent-b");

        var result = await TestCall.Run(() => impl.GetDiagnostics("diagnostics attribution check", ScopeLevel.solution));

        var summary = (DiagnosticSummary)result.SuccessData!;
        var attribution = (summary.OtherData ?? []).Where(f => f.Source == "EditAttribution").ToList();
        Assert.That(attribution, Has.Count.EqualTo(1));
        Assert.That(attribution[0].Message, Does.Contain("agent-b"));
    }

    [Test]
    public async Task GetDiagnostics_NoForeignEntry_HasNoFinding()
    {
        var impl = CreateService(null);

        var result = await TestCall.Run(() => impl.GetDiagnostics("diagnostics attribution check", ScopeLevel.solution));

        var summary = (DiagnosticSummary)result.SuccessData!;
        Assert.That((summary.OtherData ?? []).Any(f => f.Source == "EditAttribution"), Is.False);
    }

    [Test]
    public async Task Build_FailedOnFileLastWrittenByOtherAgent_CarriesFinding()
    {
        var impl = CreateService("agent-b");

        var result = await TestCall.Run(() => impl.Build("build attribution check", BuildVerifyLevel.quickBuild, ScopeLevel.solution));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.Code, Is.EqualTo(FailureCode.BuildFailed));
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.BuildFailed));
        var build = (RoslynSentinel.Common.BuildModel.BuildResult)result.SuccessData!;
        Assert.That((build.OtherData ?? []).Any(f => f.Source == "EditAttribution" && f.Message.Contains("agent-b")), Is.True);
    }

    [Test]
    public async Task Build_FailedWithNoForeignEntry_HasNoFinding()
    {
        var impl = CreateService(null);

        var result = await TestCall.Run(() => impl.Build("build attribution check", BuildVerifyLevel.quickBuild, ScopeLevel.solution));

        Assert.That(result.IsError, Is.True);
        var build = (RoslynSentinel.Common.BuildModel.BuildResult)result.SuccessData!;
        Assert.That((build.OtherData ?? []).Any(f => f.Source == "EditAttribution"), Is.False);
    }

}
