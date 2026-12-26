using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Basic.BuildTest;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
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

    private WorkspaceBuildTestService CreateService(string? foreignAgentId, bool withSolutionPath = false)
    {
        _dir = Path.Combine(Path.GetTempPath(), "BuildDiagnosticsAttributionFindings", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(_dir);
        var file = Path.Combine(_dir, "C.cs");
        File.WriteAllText(file, BrokenSource);
        var projectId = ProjectId.CreateNewId();
        var adhoc = new AdhocWorkspace();
        if (withSolutionPath)
        {
            adhoc.AddSolution(SolutionInfo.Create(SolutionId.CreateNewId(), VersionStamp.Default, Path.Combine(_dir, "Broken.sln")));
        }

        var solution = adhoc.CurrentSolution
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
    public async Task Build_FailedOnFileLastWrittenByOtherAgent_CarriesFinding()
    {
        var impl = CreateService("agent-b");

        var ex = await Assert.ThrowsAsync<BuildFailedException>(async () =>
            await impl.Build("build attribution check", BuildVerifyLevel.quickBuild, ScopeLevel.solution));

        Assert.That(ServiceError.Expect<object>(() => throw ex!).ErrorCode, Is.EqualTo(FailureCode.BuildFailed));
        var build = ex!.Result;
        Assert.That((build.OtherData ?? []).Any(f => f.Source == "EditAttribution" && f.Message.Contains("agent-b")), Is.True);
    }

    [Test]
    public async Task Build_FailedWithNoForeignEntry_HasNoFinding()
    {
        var impl = CreateService(null);

        var ex = await Assert.ThrowsAsync<BuildFailedException>(async () =>
            await impl.Build("build attribution check", BuildVerifyLevel.quickBuild, ScopeLevel.solution));

        var build = ex!.Result;
        Assert.That((build.OtherData ?? []).Any(f => f.Source == "EditAttribution"), Is.False);
    }

    // With a solution file path, quick-build error paths are relative; the ledger is keyed by absolute path.
    [Test]
    public async Task Build_FailedWithSolutionRelativeErrorPaths_StillCarriesFindingAsync()
    {
        var impl = CreateService("agent-b", withSolutionPath: true);

        var ex = await Assert.ThrowsAsync<BuildFailedException>(async () =>
            await impl.Build("build attribution check", BuildVerifyLevel.quickBuild, ScopeLevel.solution));

        var build = ex!.Result;
        Assert.That(Path.IsPathRooted(build.Errors[0].FilePath.ToString()), Is.False, "precondition: the wire path is relative");
        Assert.That((build.OtherData ?? []).Any(f => f.Source == "EditAttribution" && f.Message.Contains("agent-b")), Is.True);
    }

}
