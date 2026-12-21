using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Git;
using RoslynSentinel.Tests;
using RoslynSentinel.Tools.Basic;
using static RoslynSentinel.Tests.Support.Basic.GitTestRepo;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Services.Basic.GitOps;

namespace RoslynSentinel.Tests.Git;

// KNOWN FLAKE on full/parallel runs (spawns git): disregard a failure here when the change did not touch process spawning; re-run the class alone first.
// Suspected cause: pipe EOF reads starved under load. Fix pointer: GitProcess.TryRun dedicated reader threads and GitTestRepo (docs/current/issues/closed/issue_process_spawn_test_flake.md).
[TestFixture]
[Category("OutOfProcess")] // starts git/dotnet/powershell processes; excluded from RunTest suite "fast" (the default), run with suite "full"
public class GitStatusAttributionFindingsTests
{
    private string _repoDir = "";
    private FakeWorkspaceManager _manager = null!;
    private StubEditAttributionLedgerProvider _ledger = null!;
    private GitService _gitTools = null!;

    [SetUp]
    public void SetUp()
    {
        _repoDir = Path.Combine(Path.GetTempPath(), "RoslynSentinelGitAttribution_" + Guid.NewGuid());
        Directory.CreateDirectory(_repoDir);
        RunGit(_repoDir, "init");

        // GitTool finds the git root from the manager's solution root, so point the manager at the temp repo.
        _manager = FakeWorkspaceManager.ReadWrite();
        _manager.SolutionPath = Path.Combine(_repoDir, "Fake.sln");
        _ledger = new StubEditAttributionLedgerProvider();
        _gitTools = new GitService(_manager, NullLogger<GitService>.Instance, editAttributionLedgerProvider: _ledger);
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        _manager.Dispose();
        Directory.Delete(_repoDir, recursive: true);
    }

    [Test]
    public async Task Status_DirtyFileLastWrittenByOtherAgent_CarriesFinding()
    {
        var filePath = Path.Combine(_repoDir, "File.cs");
        File.WriteAllText(filePath, "class File { }");
        _ledger.EditAttributions.Append(
            filePath,
            new OperationContext("agent-b", "implementer", "ReplaceSnippet", "other agent edit", 0),
            EditAttributionOp.Write,
            "hash");
        OperationContext.Set(new OperationContext("agent-a", "implementer", "ReplaceSnippet", "caller edit", 0));

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.status));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var attributed = (((GitStatusResult)result.SuccessData!).OtherData ?? []).Where(f => f.Source == "EditAttribution").ToList();
        Assert.That(attributed, Has.Count.EqualTo(1));
        Assert.That(attributed[0].Message, Does.Contain("agent-b"));
    }

    [Test]
    public async Task Status_NoForeignEntry_HasNoFinding()
    {
        File.WriteAllText(Path.Combine(_repoDir, "File.cs"), "class File { }");
        OperationContext.Set(new OperationContext("agent-a", "implementer", "ReplaceSnippet", "caller edit", 0));

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.status));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That((((GitStatusResult)result.SuccessData!).OtherData ?? []).Where(f => f.Source == "EditAttribution"), Is.Empty);
    }

    [Test]
    public async Task Status_WithRepoPath_IsNotAttributed()
    {
        var filePath = Path.Combine(_repoDir, "File.cs");
        File.WriteAllText(filePath, "class File { }");
        _ledger.EditAttributions.Append(
            filePath,
            new OperationContext("agent-b", "implementer", "ReplaceSnippet", "other agent edit", 0),
            EditAttributionOp.Write,
            "hash");
        OperationContext.Set(new OperationContext("agent-a", "implementer", "ReplaceSnippet", "caller edit", 0));

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.status, repoPath: _repoDir));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That((((GitStatusResult)result.SuccessData!).OtherData ?? []).Where(f => f.Source == "EditAttribution"), Is.Empty);
    }
}
