using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Git;
using RoslynSentinel.Git.Vocabulary;
using RoslynSentinel.Services.Basic.GitOps;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Git.ProcessState;

// KNOWN FLAKE on full/parallel runs (spawns git): disregard a failure here when the change did not touch process spawning; re-run the class alone first.
// NonParallelizable: GIT_CONFIG_NOSYSTEM is set process-wide so the server's own git child inherits it.
[TestFixture]
[NonParallelizable]
[Category("GitTools")]
[Category("OutOfProcess")] // starts git processes; excluded from RunTest suite "fast" (the default), run with suite "full"
public class GitPullNoConfigTests
{
    private string _root = null!;
    private string _repoDir = null!;
    private GitRemoteService _gitRemote = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "RoslynSentinelGitPull_" + Guid.NewGuid());
        _repoDir = Path.Combine(_root, "repo");
        Directory.CreateDirectory(_repoDir);
        GitTestRepo.InitRepo(_repoDir);
        GitTestRepo.RunGit(_repoDir, "config", "user.email", "test@example.com");
        GitTestRepo.RunGit(_repoDir, "config", "user.name", "Test");
        CommitFile(_repoDir, "README.md", "readme");

        var workspaceManager = new FakeWorkspaceManager(WorkspaceAccess.ReadOnly) { SolutionPath = Path.Combine(_repoDir, "Fake.sln") };
        _gitRemote = new GitRemoteService(workspaceManager, NullLogger<GitRemoteService>.Instance);
    }

    [TearDown]
    public void TearDown()
    {
        if (!Directory.Exists(_root))
        {
            return;
        }

        // Windows can leave .git's object files read-only; clear that before recursive delete.
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, recursive: true);
    }

    [Test]
    public async Task Git_Pull_DivergentBranchesWithNoPullConfig_MergesInsteadOfFailingAsync()
    {
        var previousNoSystem = Environment.GetEnvironmentVariable("GIT_CONFIG_NOSYSTEM");
        Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", "1");
        try
        {
            DivergeFromRemote();

            // Fixture sanity: with no pull.rebase/pull.ff configured, git refuses a bare pull of
            // divergent branches, which is exactly what rebase=false used to fall into.
            Assert.That(Capture("config", "--get", "pull.rebase"), Is.Empty, "fixture assumes no pull.rebase config");
            Assert.That(Capture("config", "--get", "pull.ff"), Is.Empty, "fixture assumes no pull.ff config");
            var bare = Raw("pull", "origin");
            Assert.That(bare.ExitCode, Is.Not.EqualTo(0), "fixture sanity: a bare pull must fail here: " + bare.Stderr);

            var result = await _gitRemote.GitRemoteTool(reason: "pull divergent", operation: GitRemoteOperation.pull);

            Assert.That(ServiceError.IsError(result), Is.False);
            Assert.That(File.Exists(Path.Combine(_repoDir, "remote.txt")), Is.True, "the remote commit must be merged in");
            Assert.That(File.Exists(Path.Combine(_repoDir, "local.txt")), Is.True, "the local commit must be kept");
            Assert.That(Capture("rev-list", "--merges", "--count", "HEAD").Trim(), Is.EqualTo("1"), "rebase=false must produce a merge commit");
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", previousNoSystem);
        }
    }

    // A bare 'origin' and a second clone: the clone pushes remote.txt, then the test repo commits local.txt, so the
    // local branch and its upstream have each moved on independently.
    private void DivergeFromRemote()
    {
        var remoteDir = Path.Combine(_root, "remote");
        var cloneDir = Path.Combine(_root, "clone");
        Directory.CreateDirectory(remoteDir);
        GitTestRepo.RunGit(remoteDir, "init", "--bare");
        GitTestRepo.RunGit(_repoDir, "remote", "add", "origin", remoteDir);
        var branch = Capture("rev-parse", "--abbrev-ref", "HEAD").Trim();
        GitTestRepo.RunGit(_repoDir, "push", "-u", "origin", branch);

        GitTestRepo.RunGit(_root, "clone", remoteDir, cloneDir);
        GitTestRepo.RunGit(cloneDir, "config", "user.email", "other@example.com");
        GitTestRepo.RunGit(cloneDir, "config", "user.name", "Other");
        CommitFile(cloneDir, "remote.txt", "from the remote");
        GitTestRepo.RunGit(cloneDir, "push", "origin", branch);

        CommitFile(_repoDir, "local.txt", "from local");
    }

    private static void CommitFile(string directory, string name, string content)
    {
        File.WriteAllText(Path.Combine(directory, name), content);
        GitTestRepo.RunGit(directory, "add", "-A");
        GitTestRepo.RunGit(directory, "commit", "-m", "add " + name);
    }

    private (int ExitCode, string Stdout, string Stderr) Raw(params string[] args) =>
        GitTestRepo.RunGitRaw(_repoDir, TimeSpan.FromSeconds(20), args);

    // Stdout only; empty on a non-zero exit.
    private string Capture(params string[] args)
    {
        var (exitCode, output, _) = Raw(args);
        return exitCode == 0 ? output : string.Empty;
    }
}
