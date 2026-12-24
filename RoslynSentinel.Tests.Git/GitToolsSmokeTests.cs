// Smoke coverage for the GitTool tool's read-only operations (status/log/diff). Not a repro attempt for
// the unreproduced one-off "GitTool(operation: status) hung indefinitely" TODO entry -> the 30s
// GitProcessTimeout added for that entry already gives it a bounded failure mode. The goal here is
// just confirming each operation responds well within that bound against a real git repo, so a
// regression that made every GitTool call slow/hang would fail fast in CI instead of only surfacing
// live via a 30s timeout during actual use.

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Git;
using RoslynSentinel.Services.Basic.GitOps;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Git;

// KNOWN FLAKE on full/parallel runs (spawns git): disregard a failure here when the change did not touch process spawning; re-run the class alone first.
// Suspected cause: pipe EOF reads starved under load. Fix pointer: GitProcess.TryRun dedicated reader threads and GitTestRepo (docs/current/issues/closed/issue_process_spawn_test_flake.md).
[TestFixture]
[Parallelizable(ParallelScope.All)]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Category("GitTools")] // sentinel:auto-category
[Category("OutOfProcess")] // starts git/dotnet/powershell processes; excluded from RunTest suite "fast" (the default), run with suite "full"
public class GitToolsSmokeTests
{
    // Generous relative to GitProcessTimeout's 30s -> this isn't testing the timeout boundary
    // itself, just that a normal call on a tiny repo comes back promptly, not near the ceiling.
    private static readonly TimeSpan ResponseBound = TimeSpan.FromSeconds(10);

    // Shared template repo (init, config, README commit) built once per fixture run; each test copies it.
    private static readonly Lazy<string> TemplateRepo = new(BuildTemplateRepo);

    private string _repoDir = null!;
    private GitService _gitTools = null!;
    private GitRemoteService _gitRemote = null!;

    [SetUp]
    public void SetUp()
    {
        // Each test gets its own writable copy of the shared template repo (built once, see
        // TemplateRepo) instead of spawning init/config/add/commit per test.
        _repoDir = Path.Combine(Path.GetTempPath(), "RoslynSentinelGitSmoke_" + Guid.NewGuid());
        GitTestRepo.CopyRepo(TemplateRepo.Value, _repoDir);

        // GitTools only ever calls GetSolutionRoot() to find the git root - it doesn't need a real
        // Roslyn solution loaded, so FakeWorkspaceManager.SolutionPath alone is enough (see its own
        // "Mirrors PersistentWorkspaceManager.GetSolutionRoot()" comment).
        var workspaceManager = new FakeWorkspaceManager(WorkspaceAccess.ReadOnly) { SolutionPath = Path.Combine(_repoDir, "Fake.sln") };
        _gitTools = new GitService(workspaceManager, NullLogger<GitService>.Instance);
        _gitRemote = new GitRemoteService(workspaceManager, NullLogger<GitRemoteService>.Instance);
    }

    [TearDown]
    public void TearDown()
    {
        DeleteDirectoryTree(_repoDir);
        DeleteDirectoryTree(RemoteDir);
        DeleteDirectoryTree(CloneDir);
        DeleteDirectoryTree(WorktreeDir);
    }

    // Sibling directories used by the remote-fixture tests (bare remote, second clone).
    private string RemoteDir => _repoDir + "_remote";

    private string CloneDir => _repoDir + "_clone";

    // Sibling directory used by the worktree tests (outside the repo root, as worktree add requires).
    private string WorktreeDir => _repoDir + "_wt";

    private static void DeleteDirectoryTree(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        // Windows can leave .git's object files read-only; clear that before recursive delete.
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(directory, recursive: true);
    }

    private static void RunGit(string workingDirectory, params string[] args) => GitTestRepo.RunGit(workingDirectory, args);

    // Captures git command output (stdout only), returns empty string on non-zero exit.
    private string RunGitCapture(params string[] args)
    {
        var (exitCode, output, _) = RunGitRaw(args);
        return exitCode == 0 ? output : string.Empty;
    }

    // Runs git in the test repo and returns exit code, stdout and stderr regardless of exit code.
    // stdin is redirected and closed immediately (and stderr drained): with stdin inherited from the
    // testhost, a git child spawned with only stdout redirected stalled forever. The bounded wait
    // turns any future stall into a fast, named failure instead of a hung test run.
    private (int ExitCode, string Stdout, string Stderr) RunGitRaw(params string[] args) => GitTestRepo.RunGitRaw(_repoDir, TimeSpan.FromSeconds(20), args);

    // Returns the list of file paths currently staged in the index.
    private List<string> StagedPaths()
    {
        // core.quotePath=false so non-ASCII names come back verbatim rather than octal-escaped.
        var output = RunGitCapture("-c", "core.quotePath=false", "diff", "--cached", "--name-only");
        return output.Split(new[] { '\n', '\r' }, System.StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Trim())
            .Where(p => !string.IsNullOrEmpty(p))
            .ToList();
    }

    // Returns the list of file paths in HEAD (the current commit).
    private List<string> HeadPaths()
    {
        // --no-renames: without it a rename collapses to just the new path, hiding the deleted old path.
        var output = RunGitCapture("show", "--no-renames", "--name-only", "--format=", "HEAD");
        return output.Split(new[] { '\n', '\r' }, System.StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Trim())
            .Where(p => !string.IsNullOrEmpty(p))
            .ToList();
    }

    // Writes a file at the relative path within the test repo.
    private void WriteFile(string relPath, string content)
    {
        var fullPath = Path.Combine(_repoDir, relPath);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }
        File.WriteAllText(fullPath, content);
    }

    // Creates a .gitignore file in the repo root with the given patterns.
    private void CreateGitignore(string patterns)
    {
        WriteFile(".gitignore", patterns);
        RunGit(_repoDir, "add", ".gitignore");
        RunGit(_repoDir, "commit", "-m", "add .gitignore");
    }

    // Force-tracks a file under a gitignored path so it is included despite the ignore pattern.
    private void ForceTrackUnderGitignored(string relPath, string content)
    {
        WriteFile(relPath, content);
        RunGit(_repoDir, "add", "-f", relPath);
        RunGit(_repoDir, "commit", "-m", $"force-track {relPath}");
    }

    // Configures git to use CRLF mode and warn on conversion, for testing CRLF-related corner cases.
    private void EnableCrlfWarnings()
    {
        RunGit(_repoDir, "config", "core.autocrlf", "true");
        RunGit(_repoDir, "config", "core.safecrlf", "warn");
    }

    [Test]
    public async Task Git_Status_RespondsWithinBoundAsync()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.status));
        sw.Stop();

        Assert.That(result.IsError, Is.False); Assert.That(System.Text.Json.JsonSerializer.Serialize(result.SuccessData), Does.Contain("\"IsClean\":true").And.Contain("\"Staged\":[]").And.Contain("\"Unstaged\":[]").And.Contain("\"Untracked\":[]")); // NOTE: fixture dependence: Branch is the temp repo's default branch name, so it is not pinned
        Assert.That(sw.Elapsed, Is.LessThan(ResponseBound), $"Git(status) took {sw.Elapsed}, expected under {ResponseBound}.");
    }

    [Test]
    public async Task Git_Log_RespondsWithinBoundAsync()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.log, count: 5));
        sw.Stop();

        Assert.That(result.IsError, Is.False); Assert.That(System.Text.Json.JsonSerializer.Serialize(result.SuccessData), Does.Contain("\"Message\":\"initial commit\"")); // NOTE: fixture dependence: pins the fixture's single commit; hash and date are not stable
        Assert.That(sw.Elapsed, Is.LessThan(ResponseBound), $"Git(log) took {sw.Elapsed}, expected under {ResponseBound}.");
    }

    [Test]
    public async Task Git_Log_Pickaxe_ReturnsOnlyCommitThatAddsTheStringAsync()
    {
        WriteFile("notes.txt", "alpha\nunique_marker_string_123\n");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "add marker");
        WriteFile("other.txt", "unrelated");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "unrelated change");

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "pickaxe literal search", operation: GitOperation.log, pickaxe: "unique_marker_string_123"));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(((GitLogResult)result.SuccessData!).Commits.Select(c => c.Message), Is.EqualTo(new[] { "add marker" }));
    }

    [Test]
    public async Task Git_Log_PickaxeRegex_MatchesRegularExpressionAndLiteralDoesNotAsync()
    {
        WriteFile("tokens.txt", "const string Token = \"uniqueAlpha42\";");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "add token");
        WriteFile("plain.txt", "nothing here");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "unrelated change");

        var regex = await TestCall.Run(() => _gitTools.GitTool(reason: "pickaxe regex search", operation: GitOperation.log, pickaxe: "uniqueAlpha[0-9]+", pickaxeRegex: true));
        Assert.That(!regex.IsError, Is.True, regex.ErrorData?.Message);
        Assert.That(((GitLogResult)regex.SuccessData!).Commits.Select(c => c.Message), Is.EqualTo(new[] { "add token" }));

        // The same text as a plain string is not a pattern, so nothing matches.
        var literal = await TestCall.Run(() => _gitTools.GitTool(reason: "pickaxe literal control", operation: GitOperation.log, pickaxe: "uniqueAlpha[0-9]+"));
        Assert.That(!literal.IsError, Is.True, literal.ErrorData?.Message);
        Assert.That(((GitLogResult)literal.SuccessData!).Commits, Is.Empty);
    }

    [Test]
    public async Task Git_Log_Pickaxe_LeadingDash_IsTreatedAsTextNotGitOptionAsync()
    {
        WriteFile("flags.txt", "value -foo here");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "add dash flag");
        WriteFile("plain.txt", "nothing here");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "unrelated change");

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "pickaxe leading dash", operation: GitOperation.log, pickaxe: "-foo"));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(((GitLogResult)result.SuccessData!).Commits.Select(c => c.Message), Is.EqualTo(new[] { "add dash flag" }));
    }

    [Test]
    public async Task Git_Log_Follow_AcrossRename_ReturnsHistoryBeforeTheRenameAsync()
    {
        WriteFile("old.txt", "history line");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "add old file");
        RunGit(_repoDir, "mv", "old.txt", "new.txt");
        RunGit(_repoDir, "commit", "-m", "rename file");

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "follow across rename", operation: GitOperation.log, paths: "new.txt", follow: true));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(((GitLogResult)result.SuccessData!).Commits.Select(c => c.Message), Is.EqualTo(new[] { "rename file", "add old file" }));
    }

    [Test]
    public async Task Git_Log_Follow_WithZeroOrTwoPaths_ReturnsGitErrorWithoutRawStderrAsync()
    {
        var noPaths = await TestCall.Run(() => _gitTools.GitTool(reason: "follow without paths", operation: GitOperation.log, follow: true));
        var twoPaths = await TestCall.Run(() => _gitTools.GitTool(reason: "follow with two paths", operation: GitOperation.log, paths: "README.md,other.txt", follow: true));

        foreach (var result in new[] { noPaths, twoPaths })
        {
            Assert.That(result.IsError, Is.True);
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo("GitError"));
            Assert.That(result.ErrorData?.Message, Is.Not.Null.And.Not.Empty);
            Assert.That(result.ErrorData?.Message, Does.Not.Contain("fatal:"));
        }
    }

    [Test]
    public async Task Git_PickaxeAndFollow_OnNonLogOperation_ReturnsInvalidArgumentsAsync()
    {
        var pickaxeOnShow = await TestCall.Run(() => _gitTools.GitTool(reason: "pickaxe on show", operation: GitOperation.show, pickaxe: "x"));
        var followOnDiff = await TestCall.Run(() => _gitTools.GitTool(reason: "follow on diff", operation: GitOperation.diff, paths: "README.md", follow: true));

        foreach (var result in new[] { pickaxeOnShow, followOnDiff })
        {
            Assert.That(result.IsError, Is.True);
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        }
    }

    [Test]
    public async Task Git_Log_PickaxeRegexWithoutPickaxe_ReturnsInvalidArgumentsAsync()
    {
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "pickaxeRegex without pickaxe", operation: GitOperation.log, pickaxeRegex: true));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public async Task Git_Diff_RespondsWithinBoundAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "hello again");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.diff));
        sw.Stop();

        Assert.That(result.IsError, Is.False); Assert.That(System.Text.Json.JsonSerializer.Serialize(result.SuccessData), Does.Contain("\"FilesChanged\":1").And.Contain("diff --git a/README.md b/README.md").And.Contain("hello again"));
        Assert.That(sw.Elapsed, Is.LessThan(ResponseBound), $"Git(diff) took {sw.Elapsed}, expected under {ResponseBound}.");
    }

    [Test]
    public async Task Git_Diff_UnstagedAlias_MatchesWorkingAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "hello again");

        var unstagedResult = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.diff, @ref: "unstaged"));
        var workingResult = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.diff, @ref: "working"));

        Assert.That(!unstagedResult.IsError, Is.True);
        var unstagedDiff = (GitDiffResult)unstagedResult.SuccessData!;
        Assert.That(!unstagedDiff.IsError, Is.True, unstagedDiff.Error);

        Assert.That(!workingResult.IsError, Is.True);
        var workingDiff = (GitDiffResult)workingResult.SuccessData!;
        Assert.That(!workingDiff.IsError, Is.True, workingDiff.Error);

        Assert.That(unstagedDiff.Diff, Is.EqualTo(workingDiff.Diff), "unstaged and working should produce identical diffs");
        Assert.That(unstagedDiff.Diff, Does.Contain("README.md"), "diff should contain the modified file name");
    }

    [Test]
    public async Task Git_Diff_UnknownRef_ListsValidTargetsAsync()
    {
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.diff, @ref: "nosuchref"));

        Assert.That(result.IsError, Is.True, "diff with unknown ref should be an error");
        Assert.That(result.ErrorData?.Message, Does.Contain("Valid diff targets"), "error message should list valid diff targets");
    }

    [Test]
    [Category("GitCommitEntry")] // sentinel:auto-category
    [Category("GitLogResult")] // sentinel:auto-category
    [Category("GitResult")] // sentinel:auto-category
    [Category("GitStatusEntry")] // sentinel:auto-category
    [Category("GitStatusResult")] // sentinel:auto-category
    public async Task Git_Reset_Soft_MovesHeadAndRestagesChangesAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "second commit content");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "second commit");

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.reset, mode: GitResetMode.soft, @ref: "HEAD~1"));

        Assert.That(result, Is.Not.Null);
        var status = result.SuccessData as GitStatusResult;
        Assert.That(status, Is.Not.Null);
        Assert.That(!status!.IsError, Is.True);
        Assert.That(status.Staged.Select(s => s.Path), Does.Contain("README.md"),
            "git reset --soft should leave the second commit's change staged, not discarded.");

        var log = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.log, count: 5));
        var logResult = log.SuccessData as GitLogResult;
        Assert.That(logResult?.Commits.Select(c => c.Message), Does.Not.Contain("second commit"),
            "git reset --soft should move HEAD past the second commit.");
    }

    [Test]
    [Category("GitResult")] // sentinel:auto-category
    [Category("GitStatusEntry")] // sentinel:auto-category
    [Category("GitStatusResult")] // sentinel:auto-category
    public async Task Git_Reset_Mixed_UnstagesButKeepsWorkingTreeChangesAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "second commit content");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "second commit");

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.reset, mode: GitResetMode.mixed, @ref: "HEAD~1"));

        Assert.That(result, Is.Not.Null);
        var status = result.SuccessData as GitStatusResult;
        Assert.That(status, Is.Not.Null);
        Assert.That(!status!.IsError, Is.True, status.Error);
        Assert.That(status.Staged, Is.Empty, "git reset --mixed should leave nothing staged.");
        Assert.That(status?.Unstaged.Select(s => s.Path), Does.Contain("README.md"),
            "git reset --mixed should leave the second commit's change unstaged, not discarded.");
        Assert.That(File.ReadAllText(Path.Combine(_repoDir, "README.md")), Is.EqualTo("second commit content"),
            "git reset --mixed must never touch the working tree.");
    }

    [Test]
    [Category("GitResult")] // sentinel:auto-category
    [Category("GitStatusEntry")] // sentinel:auto-category
    [Category("GitStatusResult")] // sentinel:auto-category
    public async Task Git_Status_RepoPath_TargetsADifferentRepoThanTheLoadedSolutionAsync()
    {
        var otherRepoDir = Path.Combine(Path.GetTempPath(), "RoslynSentinelGitSmoke_Other_" + Guid.NewGuid());
        Directory.CreateDirectory(otherRepoDir);
        try
        {
            RunGit(otherRepoDir, "init");
            RunGit(otherRepoDir, "config", "user.email", "test@example.com");
            RunGit(otherRepoDir, "config", "user.name", "Test");
            File.WriteAllText(Path.Combine(otherRepoDir, "OTHER.md"), "other repo");
            RunGit(otherRepoDir, "add", "-A");
            RunGit(otherRepoDir, "commit", "-m", "other repo initial commit");
            File.WriteAllText(Path.Combine(otherRepoDir, "OTHER.md"), "other repo, modified");

            // _gitTools' own loaded-solution repo (_repoDir) is clean at this point - if repoPath were
            // ignored and the tool fell back to _repoDir, this would incorrectly come back clean too.
            var result = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.status, repoPath: otherRepoDir));

            Assert.That(result, Is.Not.Null);
            Assert.That(!result.IsError, Is.True);
            Assert.That(result.SuccessData, Is.Not.Null);
            var status = (GitStatusResult)result.SuccessData!;
            Assert.That(!status.IsError, Is.True, status.Error);
            Assert.That(status.IsClean, Is.False, "the other repo has an uncommitted change and should not report clean.");
            Assert.That(status.Unstaged.Select(s => s.Path), Does.Contain("OTHER.md"));
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(otherRepoDir, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(otherRepoDir, recursive: true);
        }
    }

    [Test]
    public void Git_TryGetGitRoot_LoadedSolutionOutsideAnyRepo_ReturnsNullWithoutFallingBackToServerRepo()
    {
        // A plain temp folder with no .git entry above it. The server's own base directory sits
        // inside the dev repo, so before the fix this silently resolved to that repo instead of failing.
        var outsideDir = Path.Combine(Path.GetTempPath(), "RoslynSentinelNoRepo_" + Guid.NewGuid());
        Directory.CreateDirectory(outsideDir);
        try
        {
            using var workspaceManager = new FakeWorkspaceManager(WorkspaceAccess.ReadOnly) { SolutionPath = Path.Combine(outsideDir, "Fake.sln") };
            var gitEngine = new GitEngine(workspaceManager, NullLogger<GitEngine>.Instance);

            var root = gitEngine.TryGetGitRoot(out var error, out _);

            Assert.That(root, Is.Null);
            Assert.That(error, Does.Contain("not inside a git repository"));
        }
        finally
        {
            Directory.Delete(outsideDir, recursive: true);
        }
    }

    [Test]
    [Category("GitCommitResult")] // sentinel:auto-category
    public async Task Git_Commit_ReturnsCommitHashLengthMatchingActualHashAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "commit hash length test");
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.commit, message: "test commit", scope: GitStageScope.tracked));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        var commit = result.SuccessData as GitCommitResult;
        Assert.That(commit, Is.Not.Null);
        Assert.That(commit!.CommitHashLength, Is.EqualTo(commit.CommitHash.Length),
            "CommitHashLength must always match the literal length of CommitHash.");
        Assert.That(commit.CommitHashLength, Is.EqualTo(40),
            "A real commit's hash is a 40-character SHA-1.");
    }

    [Test]
    [Category("GitCommitEntry")] // sentinel:auto-category
    [Category("GitLogResult")] // sentinel:auto-category
    [Category("GitRevertResult")] // sentinel:auto-category
    public async Task Git_Revert_ReturnsCommitHashLengthMatchingActualHashAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "revert hash length test");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "commit to revert");
        var log = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.log, count: 1));
        var hashToRevert = ((GitLogResult)log.SuccessData!).Commits[0].Hash;

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.revert, @ref: hashToRevert));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        var revert = result.SuccessData as GitRevertResult;
        Assert.That(revert, Is.Not.Null);
        Assert.That(revert!.CommitHashLength, Is.EqualTo(revert.CommitHash.Length),
            "CommitHashLength must always match the literal length of CommitHash.");
        Assert.That(revert.CommitHashLength, Is.EqualTo(40),
            "A real revert commit's hash is a 40-character SHA-1.");
    }

    [Test]
    public async Task Git_Commit_RepoPath_IsRejectedAsync()
    {
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.commit, message: "should be rejected", repoPath: _repoDir));

        Assert.That(result, Is.Not.Null);
        // The repoPath/mutating-op guard returns an error envelope (IsError = true, InvalidArguments), not a
        // GitStatusResult.
        Assert.That(result.IsError, Is.True,
            "repoPath must only be accepted for status/log/diff/show - mutating operations should stay scoped to the loaded solution.");
    }


    // Regression coverage for docs/current/blockers/closed/blocking_error_git_diff_mojibake_display.md:
    // RunGitAsync previously decoded git's redirected stdout/stderr using Console.OutputEncoding
    // (the legacy OS codepage) instead of UTF-8, so any non-ASCII multi-byte character in a diffed
    // file's content came back as mojibake. This asserts the actual UTF-8 character round-trips.
    [Test]
    [Category("GitDiffResult")] // sentinel:auto-category
    [Category("GitResult")] // sentinel:auto-category
    public async Task Git_Diff_RoundTripsNonAsciiCharacterCorrectlyAsync()
    {
        // U+2014 EM DASH is UTF-8 encoded as the 3-byte sequence E2 80 94 - exactly the shape that
        // decoded one byte at a time through a legacy codepage, per the linked blocker doc.
        const string emDash = "—";
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), $"hello {emDash} again", System.Text.Encoding.UTF8);

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.diff));

        Assert.That(!result.IsError, Is.True);
        var diff = (GitDiffResult)result.SuccessData!;
        Assert.That(!diff.IsError, Is.True, diff.Error);
        Assert.That(diff.Diff, Does.Contain(emDash),
            "the diff should contain the real UTF-8 em dash, not a mis-decoded mojibake substitute.");
        Assert.That(diff.Warning, Is.Null, "a correctly-decoded diff should not raise a corruption warning.");
    }


    [Test]
    [Category("GitResult")] // sentinel:auto-category
    [Category("GitShowResult")] // sentinel:auto-category
    public async Task Git_Show_RoundTripsNonAsciiCharacterInFileContentCorrectlyAsync()
    {
        const string emDash = "—";
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), $"hello {emDash} again", System.Text.Encoding.UTF8);
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "add non-ascii content");

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.show, @ref: "HEAD"));

        Assert.That(!result.IsError, Is.True);
        var show = (GitShowResult)result.SuccessData!;
        Assert.That(!show.IsError, Is.True, show.Error);
        Assert.That(show.Diff, Does.Contain(emDash),
            "git show's diff should contain the real UTF-8 em dash, not a mis-decoded mojibake substitute.");
        Assert.That(show.Warning, Is.Null, "a correctly-decoded show result should not raise a corruption warning.");
    }


    [Test]
    [Category("GitDiffResult")] // sentinel:auto-category
    [Category("GitResult")] // sentinel:auto-category
    public async Task Git_Diff_WarnsWhenOutputContainsReplacementCharacterAsync()
    {
        // Simulates a genuinely undecodable byte sequence reaching the diff text (rather than
        // re-triggering the original bug, which is now fixed) - if any future regression or a
        // different-cause decode failure inserts U+FFFD, the Warning field must surface it instead
        // of silently returning corrupted text.
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "hello � again");

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "test message", operation: GitOperation.diff));

        Assert.That(!result.IsError, Is.True);
        var diff = (GitDiffResult)result.SuccessData!;
        Assert.That(!diff.IsError, Is.True, diff.Error);
        Assert.That(diff.Warning, Is.Not.Null.And.Contains("U+FFFD"),
            "a diff containing the Unicode replacement character must raise a decode-corruption warning.");
    }

    // Phase 1 tests: listed-scope commit fixes (blocker case 1 and 2, gaps A-B, and CRLF hygiene)

    [Test]
    public async Task Git_Commit_ListedScope_RenameStagedViaAllThenCommittedWithBothSidesAsync()
    {
        // Blocker case 1: a rename is staged via scope: all, then commit scope: listed
        // naming both the old and new path. Must succeed (not reject with "did not match").
        File.WriteAllText(Path.Combine(_repoDir, "original.txt"), "content");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "add original.txt");

        File.Move(Path.Combine(_repoDir, "original.txt"), Path.Combine(_repoDir, "renamed.txt"));
        var stageResult = await TestCall.Run(() => _gitTools.GitTool(reason: "stage rename", operation: GitOperation.stage, scope: GitStageScope.all));
        Assert.That(!stageResult.IsError, Is.True, stageResult.ErrorData?.Message);

        var commitResult = await TestCall.Run(() => _gitTools.GitTool(
            reason: "commit both sides of rename",
            operation: GitOperation.commit,
            message: "rename file",
            scope: GitStageScope.listed,
            paths: "original.txt,renamed.txt"));

        Assert.That(!commitResult.IsError, Is.True, commitResult.ErrorData?.Message);
        var commit = commitResult.SuccessData as GitCommitResult;
        var headPaths = HeadPaths();
        Assert.That(headPaths, Does.Contain("renamed.txt"),
            "the renamed file should be in HEAD after successful commit");
        Assert.That(headPaths, Does.Contain("original.txt"),
            "the commit should record the deletion of the original path (both rename sides committed)");
        Assert.That(StagedPaths(), Is.Empty, "nothing should remain staged after committing both sides");
    }

    [Test]
    [Category("GitCommitResult")] // sentinel:auto-category
    public async Task Git_Commit_ListedScope_ForceTrackedFileUnderGitignoredDirAsync()
    {
        // Blocker case 2: a force-tracked file under a gitignored directory is deleted
        // on disk and committed. Must succeed with no advisory error.
        CreateGitignore("TestResults/\n");
        ForceTrackUnderGitignored("TestResults/test.coverage", "coverage data");

        // Delete the file on disk to simulate case where it's tracked but gone.
        File.Delete(Path.Combine(_repoDir, "TestResults/test.coverage"));

        var commitResult = await TestCall.Run(() => _gitTools.GitTool(
            reason: "commit deletion under ignored dir",
            operation: GitOperation.commit,
            message: "remove coverage file",
            scope: GitStageScope.listed,
            paths: "TestResults/test.coverage"));

        Assert.That(!commitResult.IsError, Is.True, commitResult.ErrorData?.Message);
        var commit = commitResult.SuccessData as GitCommitResult;
        Assert.That(commit!.CommitHash.Length, Is.GreaterThan(0),
            "commit should have a hash");
        // HeadPaths lists paths touched by HEAD (deletions included), so check the tree itself.
        var treePaths = RunGitCapture("ls-tree", "-r", "--name-only", "HEAD");
        Assert.That(treePaths, Does.Not.Contain("TestResults/test.coverage"),
            "the deleted file should not be in the HEAD tree");
        Assert.That(HeadPaths(), Does.Contain("TestResults/test.coverage"),
            "HEAD should record the deletion of the force-tracked file");
    }

    [Test]
    [Category("GitCommitResult")] // sentinel:auto-category
    public async Task Git_Commit_FilesWithoutScope_CommitsExactPathsAndLeavesOtherStaged_GapAAsync()
    {
        // Gap A: commit with files and no scope should commit exactly those paths
        // and leave other staged paths staged.
        File.WriteAllText(Path.Combine(_repoDir, "file1.txt"), "content1");
        File.WriteAllText(Path.Combine(_repoDir, "file2.txt"), "content2");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "initial two files");

        // Modify both files and stage both.
        File.WriteAllText(Path.Combine(_repoDir, "file1.txt"), "modified1");
        File.WriteAllText(Path.Combine(_repoDir, "file2.txt"), "modified2");
        RunGit(_repoDir, "add", "-A");

        // Commit only file1 via the tool (no scope parameter).
        var commitResult = await TestCall.Run(() => _gitTools.GitTool(
            reason: "commit with files, no scope",
            operation: GitOperation.commit,
            message: "modify file1",
            paths: "file1.txt"));

        Assert.That(!commitResult.IsError, Is.True, commitResult.ErrorData?.Message);
        var commit = commitResult.SuccessData as GitCommitResult;

        // Verify file1 was committed.
        var headPaths = HeadPaths();
        Assert.That(headPaths, Does.Contain("file1.txt"),
            "file1 should be in the committed HEAD");

        // Verify file2 is still staged.
        var remainingStaged = StagedPaths();
        Assert.That(remainingStaged, Does.Contain("file2.txt"),
            "file2 should still be staged after the partial commit");
        Assert.That(commit!.RemainingStaged, Does.Contain("file2.txt"),
            "RemainingStaged should report file2");
    }

    [Test]
    public async Task Git_Stage_FilesWithoutScope_StagesOnlyThosePaths_GapBAsync()
    {
        // Gap B: stage with files and no scope should stage only those paths.
        File.WriteAllText(Path.Combine(_repoDir, "new1.txt"), "new content1");
        File.WriteAllText(Path.Combine(_repoDir, "new2.txt"), "new content2");

        // Stage only new1.txt.
        var stageResult = await TestCall.Run(() => _gitTools.GitTool(
            reason: "stage with files, no scope",
            operation: GitOperation.stage,
            paths: "new1.txt"));

        Assert.That(!stageResult.IsError, Is.True, stageResult.ErrorData?.Message);

        // Verify only new1.txt is staged.
        var stagedPaths = StagedPaths();
        Assert.That(stagedPaths, Does.Contain("new1.txt"),
            "new1 should be staged");
        Assert.That(stagedPaths, Does.Not.Contain("new2.txt"),
            "new2 should not be staged");
    }

    [Test]
    public async Task Git_Stage_MissingUntrackedPath_ErrorNamesPathAndLeavesIndexUnchangedAsync()
    {
        // Atomic failure: listing a missing (untracked, not on disk) path should error,
        // name the path, and leave StagedPaths unchanged.
        File.WriteAllText(Path.Combine(_repoDir, "existing.txt"), "exists");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "add existing");

        var stageResult = await TestCall.Run(() => _gitTools.GitTool(
            reason: "stage missing path",
            operation: GitOperation.stage,
            scope: GitStageScope.listed,
            paths: "missing.txt"));

        Assert.That(!stageResult.IsError, Is.False,
            "staging a missing path should fail");
        var error = stageResult.ErrorData;
        Assert.That(error?.Message, Does.Contain("missing.txt"),
            "error should name the missing path");
        var stagedPaths = StagedPaths();
        Assert.That(stagedPaths, Is.Empty,
            "index should be unchanged after failed stage");
    }

    [Test]
    public async Task Git_Stage_UntrackedPathUnderGitignoredDir_ErrorNamesMissingFlagAsync()
    {
        // Listed untracked path under a gitignored directory should error and mention
        // that -f is not available (tool has no force flag).
        CreateGitignore("ignored/\n");
        // Must exist on disk: a path that is neither tracked nor on disk is (correctly) reported Missing.
        WriteFile("ignored/file.txt", "ignored content");

        var stageResult = await TestCall.Run(() => _gitTools.GitTool(
            reason: "stage ignored path",
            operation: GitOperation.stage,
            scope: GitStageScope.listed,
            paths: "ignored/file.txt"));

        Assert.That(!stageResult.IsError, Is.False,
            "staging an ignored path should fail");
        var error = stageResult.ErrorData;
        Assert.That(error?.Message, Does.Contain("ignored/file.txt"),
            "error should name the ignored path");
        Assert.That(error?.Message, Does.Contain("-f"),
            "error should mention the -f flag is not available");
    }

    [Test]
    public async Task Git_Stage_MixedOkAndIgnoredPaths_StagesNothingAsync()
    {
        // git add stages the non-ignored paths of a mixed list and only then exits 1, so the tool
        // must refuse up front to honour "Nothing was staged."
        CreateGitignore("ignored/\n");
        WriteFile("ignored/file.txt", "ignored content");
        WriteFile("ok.txt", "fine");

        var stageResult = await TestCall.Run(() => _gitTools.GitTool(
            reason: "stage mixed list",
            operation: GitOperation.stage,
            scope: GitStageScope.listed,
            paths: "ok.txt,ignored/file.txt"));

        Assert.That(!stageResult.IsError, Is.False);
        Assert.That(stageResult.ErrorData?.Message, Does.Contain("ignored/file.txt"));
        Assert.That(stageResult.ErrorData?.Message, Does.Contain("Nothing was staged"));
        Assert.That(StagedPaths(), Is.Empty, "ok.txt must not have been staged by the failed call");
    }

    [Test]
    [Category("GitCommitResult")] // sentinel:auto-category
    public async Task Git_Commit_RenameWithOnlyOneListedSide_LeavesOtherSideStaged_Async()
    {
        // Rename listed by only one side: commit succeeds, RemainingStaged contains the other side.
        File.WriteAllText(Path.Combine(_repoDir, "original.txt"), "content");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "add original");

        File.Move(Path.Combine(_repoDir, "original.txt"), Path.Combine(_repoDir, "renamed.txt"));
        RunGit(_repoDir, "add", "-A");

        // Commit only the new side of the rename.
        var commitResult = await TestCall.Run(() => _gitTools.GitTool(
            reason: "commit only new side",
            operation: GitOperation.commit,
            message: "rename",
            scope: GitStageScope.listed,
            paths: "renamed.txt"));

        Assert.That(!commitResult.IsError, Is.True, commitResult.ErrorData?.Message);
        var commit = commitResult.SuccessData as GitCommitResult;
        Assert.That(commit!.RemainingStaged, Does.Contain("original.txt"),
            "the old side of the rename should remain staged");
    }

    [Test]
    [Category("GitCommitResult")] // sentinel:auto-category
    public async Task Git_Commit_ListedScope_AlreadyStagedDeletion_CommitsOnlyItAndReportsCleanRemainingStagedAsync()
    {
        // Answers the plan's open question: git commit --only -- <path> resolves a path whose
        // deletion is already staged (in HEAD, absent from index and disk). Also pins that
        // RemainingStaged entries carry no trailing CR when there is more than one.
        WriteFile("a.txt", "a");
        WriteFile("b.txt", "b");
        WriteFile("c.txt", "c");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "add a b c");

        WriteFile("a.txt", "a2");
        File.Delete(Path.Combine(_repoDir, "b.txt"));
        WriteFile("c.txt", "c2");
        RunGit(_repoDir, "add", "-A");
        Assert.That(StagedPaths(), Is.EquivalentTo(new[] { "a.txt", "b.txt", "c.txt" }));

        var commitResult = await TestCall.Run(() => _gitTools.GitTool(
            reason: "commit staged deletion only",
            operation: GitOperation.commit,
            message: "delete b",
            scope: GitStageScope.listed,
            paths: "b.txt"));

        Assert.That(!commitResult.IsError, Is.True, commitResult.ErrorData?.Message);
        var commit = (GitCommitResult)commitResult.SuccessData!;
        Assert.That(HeadPaths(), Is.EqualTo(new[] { "b.txt" }), "HEAD should contain only the deletion of b.txt");
        Assert.That(commit.RemainingStaged, Is.EquivalentTo(new[] { "a.txt", "c.txt" }),
            "the other staged paths stay staged, reported without stray line-ending characters");
    }

    [Test]
    public async Task Git_Stage_ListedScope_TrackedDirectoryDeletedFromDisk_StagesTheDeletionsAsync()
    {
        // A directory path that is tracked (files under it are in the index) but gone from disk must
        // classify as InIndex, not Missing, so `git add -- <dir>` stages the removals.
        WriteFile("subdir/one.txt", "one");
        WriteFile("subdir/nested/two.txt", "two");
        WriteFile("keep.txt", "keep");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "add subdir");

        Directory.Delete(Path.Combine(_repoDir, "subdir"), recursive: true);
        Assert.That(StagedPaths(), Is.Empty, "precondition: nothing staged before the tool call");

        var stageResult = await TestCall.Run(() => _gitTools.GitTool(
            reason: "stage deleted tracked directory",
            operation: GitOperation.stage,
            scope: GitStageScope.listed,
            paths: "subdir"));

        Assert.That(!stageResult.IsError, Is.True, stageResult.ErrorData?.Message);
        Assert.That(StagedPaths(), Is.EquivalentTo(new[] { "subdir/one.txt", "subdir/nested/two.txt" }),
            "both deletions under the removed directory should be staged");
    }

    [Test]
    public async Task Git_Stage_FilenameWithSpecialChars_StagedLiterally_NotGlobbedAsync()
    {
        // Filename containing '[' and '*' is staged literally (not globbed).
        // Create two files: one matching the glob, one literal.
        WriteFile("test[a].txt", "literal special chars");
        WriteFile("testa.txt", "would match glob");

        var stageResult = await TestCall.Run(() => _gitTools.GitTool(
            reason: "stage literal with special chars",
            operation: GitOperation.stage,
            scope: GitStageScope.listed,
            paths: "test[a].txt"));

        Assert.That(!stageResult.IsError, Is.True, stageResult.ErrorData?.Message);

        var stagedPaths = StagedPaths();
        Assert.That(stagedPaths, Does.Contain("test[a].txt"),
            "the literal filename with brackets should be staged");
        Assert.That(stagedPaths, Does.Not.Contain("testa.txt"),
            "the glob-matching file should not be staged (literal, not glob)");
    }

    [Test]
    public async Task Git_Commit_WithCrlfWarnings_ErrorDoesNotContainLfWarningTextAsync()
    {
        // A tracked LF file modified under core.autocrlf=true + core.safecrlf=warn makes git emit
        // "LF will be replaced by CRLF" on stderr. A failing pre-commit hook then makes the commit
        // fail with git stderr in the error path, so CleanGitStderr is actually exercised.
        WriteFile("lf.txt", "line one\nline two\n");
        RunGit(_repoDir, "add", "lf.txt");
        RunGit(_repoDir, "commit", "-m", "add lf file");

        EnableCrlfWarnings();
        WriteFile("lf.txt", "line one\nline two\nline three\n");

        var hookPath = Path.Combine(_repoDir, ".git", "hooks", "pre-commit");
        Directory.CreateDirectory(Path.GetDirectoryName(hookPath)!);
        File.WriteAllText(hookPath, "#!/bin/sh\necho hook-rejected >&2\nexit 1\n");

        // Sanity: raw git stderr for the same flow really contains the warning, so the negative
        // assertion below cannot pass vacuously.
        var raw = RunGitRaw("commit", "-m", "raw probe", "--only", "--", "lf.txt");
        Assert.That(raw.ExitCode, Is.Not.EqualTo(0), "the failing hook should make the raw commit fail");
        Assert.That(raw.Stderr, Does.Contain("LF will be replaced"),
            "precondition: git must emit the LF/CRLF warning in this flow, otherwise this test proves nothing");
        Assert.That(raw.Stderr, Does.Contain("hook-rejected"));

        var commitResult = await TestCall.Run(() => _gitTools.GitTool(
            reason: "commit with failing hook under crlf warnings",
            operation: GitOperation.commit,
            message: "should fail",
            scope: GitStageScope.listed,
            paths: "lf.txt"));

        Assert.That(!commitResult.IsError, Is.False, "the failing pre-commit hook should fail the commit");
        var message = commitResult.ErrorData?.Message;
        Assert.That(message, Does.Contain("hook-rejected"),
            "the hook's stderr should still reach the caller");
        Assert.That(message, Does.Not.Contain("LF will be replaced"),
            "CleanGitStderr should filter the LF/CRLF warning out of the error message");
    }

    [Test]
    public async Task Git_Commit_FilesPlusAllScope_ReturnsRefusalAsync()
    {
        // files plus scope: all should return a refusal (existing behavior).
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "modified");
        RunGit(_repoDir, "add", "-A");

        var result = await TestCall.Run(() => _gitTools.GitTool(
            reason: "attempt files plus all scope",
            operation: GitOperation.commit,
            message: "test",
            scope: GitStageScope.all,
            paths: "README.md"));

        Assert.That(!result.IsError, Is.False,
            "files plus scope: all should be rejected");
        var error = result.ErrorData;
        Assert.That(error?.Message, Does.Contain("files").Or.Contain("scope"),
            "error should name the conflicting parameters");
    }

    [Test]
    public async Task Git_Stage_FilesPlusAllScope_ReturnsRefusalAsync()
    {
        // files plus scope: all should return a refusal for stage too.
        File.WriteAllText(Path.Combine(_repoDir, "new.txt"), "new");

        var result = await TestCall.Run(() => _gitTools.GitTool(
            reason: "attempt files plus all scope on stage",
            operation: GitOperation.stage,
            scope: GitStageScope.all,
            paths: "new.txt"));

        Assert.That(!result.IsError, Is.False,
            "files plus scope: all should be rejected for stage");
        var error = result.ErrorData;
        Assert.That(error?.Message, Does.Contain("files").Or.Contain("scope"),
            "error should name the conflicting parameters");
    }

    [Test]
    public async Task Git_Stage_DirectoryPath_WorksRegression_Async()
    {
        // Directory path listed (git add of a directory) still works (regression guard).
        WriteFile("subdir/file1.txt", "content1");
        WriteFile("subdir/file2.txt", "content2");

        var result = await TestCall.Run(() => _gitTools.GitTool(
            reason: "stage a directory",
            operation: GitOperation.stage,
            scope: GitStageScope.listed,
            paths: "subdir"));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);

        var stagedPaths = StagedPaths();
        Assert.That(stagedPaths, Does.Contain("subdir/file1.txt"),
            "files under the staged directory should be staged");
        Assert.That(stagedPaths, Does.Contain("subdir/file2.txt"),
            "files under the staged directory should be staged");
    }

    // Phase 3 tests: read-side parity (status -z parsing, maxEntries, nameOnly/stat, byte cap, conflicts)

    [Test]
    [Category("GitCommitResult")] // sentinel:auto-category
    [Category("GitStatusEntry")] // sentinel:auto-category
    [Category("GitStatusResult")] // sentinel:auto-category
    public async Task Git_Status_PathsWithSpacesAndNonAscii_RoundTripIntoFilesAsync()
    {
        // Non-ASCII built from char codes (e-acute, u-umlaut) so this source file stays ASCII-only.
        const string spaced = "my notes.txt";
        var accented = "caf" + (char)0xE9 + " men" + (char)0xFC + ".txt";
        WriteFile(spaced, "a");
        WriteFile(accented, "b");

        var statusResult = await TestCall.Run(() => _gitTools.GitTool(reason: "list untracked paths", operation: GitOperation.status));
        Assert.That(!statusResult.IsError, Is.True, statusResult.ErrorData?.Message);
        var status = (GitStatusResult)statusResult.SuccessData!;
        Assert.That(status.Untracked, Is.EquivalentTo(new[] { spaced, accented }),
            "status must return the real names (no quotes, no octal escapes) so they are usable as-is");

        // Stage using exactly the strings status returned.
        var files = System.Text.Json.JsonSerializer.Serialize(status.Untracked.ToArray());
        var stageResult = await TestCall.Run(() => _gitTools.GitTool(reason: "stage status-returned paths", operation: GitOperation.stage, paths: files));
        Assert.That(!stageResult.IsError, Is.True, stageResult.ErrorData?.Message);
        Assert.That(StagedPaths(), Is.EquivalentTo(new[] { spaced, accented }));

        var stagedStatus = (GitStatusResult)stageResult.SuccessData!;
        Assert.That(stagedStatus.Staged.Select(e => e.Path), Is.EquivalentTo(new[] { spaced, accented }));

        // Commit one of them, again using the returned string; RemainingStaged must report the
        // other one unquoted so it too can be fed back into files.
        var commitResult = await TestCall.Run(() => _gitTools.GitTool(
            reason: "commit the spaced path", operation: GitOperation.commit, message: "add spaced", paths: spaced));
        Assert.That(!commitResult.IsError, Is.True, commitResult.ErrorData?.Message);
        var commit = (GitCommitResult)commitResult.SuccessData!;
        Assert.That(commit.RemainingStaged, Is.EqualTo(new[] { accented }),
            "RemainingStaged must list the non-ASCII path verbatim, not octal-escaped");
    }

    [Test]
    [Category("GitStatusEntry")] // sentinel:auto-category
    [Category("GitStatusResult")] // sentinel:auto-category
    public async Task Git_Status_StagedRename_ReturnsPathAndOriginalPathAsync()
    {
        WriteFile("old name.txt", "line one\nline two\nline three\nline four\nline five\n");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "add old name");

        // git mv stages the rename; the destination has a space so -z record ordering and
        // whitespace handling are both exercised.
        RunGit(_repoDir, "mv", "old name.txt", "new name.txt");

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "status after rename", operation: GitOperation.status));
        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        var status = (GitStatusResult)result.SuccessData!;

        var renamed = status.Staged.Single(e => e.Status == "renamed");
        Assert.That(renamed.Path, Is.EqualTo("new name.txt"), "Path is the rename destination");
        Assert.That(renamed.OriginalPath, Is.EqualTo("old name.txt"), "OriginalPath is the rename source");
        Assert.That(status.Staged, Has.Count.EqualTo(1), "the source path must not also appear as its own entry");
        Assert.That(status.Untracked, Is.Empty);

        // A non-rename entry has no OriginalPath.
        WriteFile("plain.txt", "x");
        RunGit(_repoDir, "add", "plain.txt");
        var again = (GitStatusResult)(await TestCall.Run(() => _gitTools.GitTool(reason: "status with plain add", operation: GitOperation.status))).SuccessData!;
        Assert.That(again.Staged.Single(e => e.Path == "plain.txt").OriginalPath, Is.Null);
    }

    [Test]
    [Category("GitStatusResult")] // sentinel:auto-category
    public async Task Git_Status_MaxEntries_ControlsTruncationThresholdAsync()
    {
        for (var i = 0; i < 60; i++)
        {
            WriteFile($"bulk{i:D2}.txt", "x");
        }

        // Default (50): 60 entries is over the threshold, so the result is truncated to a sample.
        var defaultResult = await TestCall.Run(() => _gitTools.GitTool(reason: "default status", operation: GitOperation.status));
        var truncated = (GitStatusResult)defaultResult.SuccessData!;
        Assert.That(GitCautions(truncated.OtherData), Is.Not.Empty);
        Assert.That(truncated.TotalUntrackedCount, Is.EqualTo(60), "counts stay complete when truncated");
        Assert.That(truncated.Untracked, Has.Count.EqualTo(10));
                Assert.That(System.Text.Json.JsonSerializer.Serialize(truncated), Does.Not.Contain("IsError").IgnoreCase, "the envelope carries isError; the payload must not repeat it");

        // maxEntries above 50 lists every entry, no truncation.
        var bigResult = await TestCall.Run(() => _gitTools.GitTool(reason: "status with larger cap", operation: GitOperation.status, maxEntries: 100));
        Assert.That(!bigResult.IsError, Is.True, bigResult.ErrorData?.Message);
        var full = (GitStatusResult)bigResult.SuccessData!;
        Assert.That(GitCautions(full.OtherData), Is.Empty);
        Assert.That(full.Untracked, Has.Count.EqualTo(60), "maxEntries: 100 must return every one of the 60 entries");
        Assert.That(full.Untracked, Does.Contain("bulk00.txt").And.Contain("bulk59.txt"));

        // Boundary: total == maxEntries is not truncated; one fewer is.
        var exact = await TestCall.Run(() => _gitTools.GitTool(reason: "exact cap", operation: GitOperation.status, maxEntries: 60));
        Assert.That(GitCautions(((GitStatusResult)exact.SuccessData!).OtherData), Is.Empty);
        var under = await TestCall.Run(() => _gitTools.GitTool(reason: "cap below total", operation: GitOperation.status, maxEntries: 59));
        Assert.That(GitCautions(((GitStatusResult)under.SuccessData!).OtherData), Is.Not.Empty);
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(5001)]
    public async Task Git_Status_MaxEntriesOutOfRange_IsRefusedWithNamedParameterAsync(int maxEntries)
    {
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "out of range cap", operation: GitOperation.status, maxEntries: maxEntries));

        Assert.That(!result.IsError, Is.False);
        var message = result.ErrorData?.Message;
        Assert.That(message, Does.Contain("maxEntries"), "error must name the offending parameter");
        Assert.That(message, Does.Contain("1").And.Contain("5000"), "error must state the valid range");
        Assert.That(message, Does.Contain(maxEntries.ToString()), "error must echo the rejected value");
    }

    [Test]
    [Category("GitDiffResult")] // sentinel:auto-category
    [Category("GitShowResult")] // sentinel:auto-category
    public async Task Git_ShowAndDiff_NameOnlyAndStat_ReturnFileListAndStatInsteadOfPatchAsync()
    {
        var accented = "caf" + (char)0xE9 + ".txt";
        WriteFile("a.txt", "alpha\nalpha2\n");
        WriteFile("sub dir/b.txt", "beta\n");
        WriteFile(accented, "gamma\n");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "add three files");

        // show + nameOnly: --name-status lines, no patch.
        var nameOnly = await TestCall.Run(() => _gitTools.GitTool(reason: "show name list", operation: GitOperation.show, @ref: "HEAD", nameOnly: true));
        Assert.That(!nameOnly.IsError, Is.True, nameOnly.ErrorData?.Message);
        var nameShow = (GitShowResult)nameOnly.SuccessData!;
        Assert.That(nameShow.FilesChanged, Is.EqualTo(3));
        Assert.That(nameShow.Diff, Does.Contain("A\ta.txt").And.Contain("A\tsub dir/b.txt").And.Contain("A\t" + accented),
            "name-status lines, with non-ASCII and spaced paths verbatim");
        Assert.That(nameShow.Diff, Does.Not.Contain("diff --git").And.Not.Contain("+alpha"), "no patch text");

        // show + stat: --stat text, no patch.
        var statOnly = await TestCall.Run(() => _gitTools.GitTool(reason: "show stat", operation: GitOperation.show, @ref: "HEAD", stat: true));
        Assert.That(!statOnly.IsError, Is.True, statOnly.ErrorData?.Message);
        var statShow = (GitShowResult)statOnly.SuccessData!;
        Assert.That(statShow.FilesChanged, Is.EqualTo(3));
        Assert.That(statShow.Diff, Does.Contain("a.txt").And.Contain("3 files changed"));
        Assert.That(statShow.Diff, Does.Not.Contain("diff --git").And.Not.Contain("+alpha"), "no patch text");

        // diff honours the same flags (working-tree change to one file).
        WriteFile("a.txt", "alpha\nalpha2\nalpha3\n");
        var diffNames = (GitDiffResult)(await TestCall.Run(() => _gitTools.GitTool(reason: "diff name list", operation: GitOperation.diff, nameOnly: true))).SuccessData!;
        Assert.That(diffNames.Diff.Trim(), Is.EqualTo("M\ta.txt"));
        Assert.That(diffNames.FilesChanged, Is.EqualTo(1));
        var diffStat = (GitDiffResult)(await TestCall.Run(() => _gitTools.GitTool(reason: "diff stat", operation: GitOperation.diff, stat: true))).SuccessData!;
        Assert.That(diffStat.Diff, Does.Contain("a.txt").And.Contain("1 file changed"));
        Assert.That(diffStat.FilesChanged, Is.EqualTo(1));

        // Default is still the full patch.
        var patch = (GitDiffResult)(await TestCall.Run(() => _gitTools.GitTool(reason: "diff patch", operation: GitOperation.diff))).SuccessData!;
        Assert.That(patch.Diff, Does.Contain("diff --git").And.Contain("+alpha3"));
    }

    [TestCase(GitOperation.diff)]
    [TestCase(GitOperation.show)]
    public async Task Git_DiffAndShow_NameOnlyPlusStat_IsRefusedNamingBothParametersAsync(GitOperation operation)
    {
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "both format flags", operation: operation, @ref: operation == GitOperation.show ? "HEAD" : "working", nameOnly: true, stat: true));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData?.Message, Does.Contain("nameOnly").And.Contain("stat"),
            "refusal must name both conflicting parameters");
    }

    [Test]
    [Category("GitDiffResult")] // sentinel:auto-category
    public async Task Git_Diff_MaxBytes_CountsUtf8BytesAndNeverSplitsSurrogatePairAsync()
    {
        // U+1F600 is 4 UTF-8 bytes and a 2-char surrogate pair in .NET: 2000 of them are 8000
        // bytes / 4000 chars, so a char-based cap of 1024 would keep ~4 KB of bytes, and any cut
        // that is not pair-aware can leave a lone high surrogate at the end.
        var emoji = char.ConvertFromUtf32(0x1F600);
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), string.Concat(Enumerable.Repeat(emoji, 2000)), System.Text.Encoding.UTF8);

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "diff with tiny cap", operation: GitOperation.diff, maxBytes: 1024));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        var diff = (GitDiffResult)result.SuccessData!;
        const string marker = "\n... (truncated at 1024 bytes)";
        Assert.That(diff.Diff, Does.EndWith(marker), "output past the cap must be marked truncated");

        var body = diff.Diff[..^marker.Length];
        Assert.That(System.Text.Encoding.UTF8.GetByteCount(body), Is.LessThanOrEqualTo(1024),
            "the cap is measured in UTF-8 bytes, not chars");
        Assert.That(body.EnumerateRunes().Any(r => r == System.Text.Rune.ReplacementChar), Is.False,
            "no lone surrogate (which would become U+FFFD) may result from cutting mid-pair");
        Assert.That(body, Does.EndWith(emoji), "the cut lands on a whole emoji, not mid-character");
        Assert.That(diff.Warning, Is.Null, "a clean cut must not raise the decode-corruption warning");
    }

    // Leaves the repo mid-merge with a real conflict on relPath: two branches change (or, when
    // existsInBase is false, both independently add) the same file with different content.
    private void CreateMergeConflict(string relPath, bool existsInBase)
    {
        if (existsInBase)
        {
            WriteFile(relPath, "base\n");
            RunGit(_repoDir, "add", "-A");
            RunGit(_repoDir, "commit", "-m", "add base file");
        }

        var baseBranch = RunGitCapture("rev-parse", "--abbrev-ref", "HEAD").Trim();
        RunGit(_repoDir, "checkout", "-b", "feature");
        WriteFile(relPath, "feature side\n");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "feature change");

        RunGit(_repoDir, "checkout", baseBranch);
        WriteFile(relPath, "main side\n");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "main change");

        // A conflicting merge exits non-zero by design, so RunGit (which throws) is not usable here.
        var (exitCode, _, stderr) = RunGitRaw("merge", "feature");
        Assert.That(exitCode, Is.Not.EqualTo(0), "fixture must produce a conflict: " + stderr);
    }

    [TestCase("shared.txt", true, "UU")]
    [TestCase("bothadded.txt", false, "AA")]
    [Category("GitStatusEntry")] // sentinel:auto-category
    [Category("GitStatusResult")] // sentinel:auto-category
    public async Task Git_Status_MergeConflict_IsLabelledConflictOnBothSidesAsync(string relPath, bool existsInBase, string expectedPair)
    {
        CreateMergeConflict(relPath, existsInBase);
        Assert.That(RunGitCapture("status", "--porcelain=v1"), Does.Contain(expectedPair + " " + relPath),
            "fixture sanity: git itself must report the " + expectedPair + " pair");

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "status during merge conflict", operation: GitOperation.status));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        var status = (GitStatusResult)result.SuccessData!;
        var staged = status.Staged.Single(e => e.Path == relPath);
        var unstaged = status.Unstaged.Single(e => e.Path == relPath);
        Assert.That(staged.Status, Is.EqualTo("conflict"), "AA must not read as a staged 'added'");
        Assert.That(unstaged.Status, Is.EqualTo("conflict"));
        Assert.That(status.IsClean, Is.False);
    }

    // Phase 4 tests: ref parameter, reset safety, checkout, pull, amend, non-interactive env

    [TestCase(GitResetMode.soft)]
    [TestCase(GitResetMode.mixed)]
    public async Task Git_Reset_WithoutRef_IsRefusedNamingRefParameterAndMovesNothingAsync(GitResetMode mode)
    {
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "second commit content");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "second commit");
        var headBefore = RunGitCapture("rev-parse", "HEAD").Trim();

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "bare reset", operation: GitOperation.reset, mode: mode));

        Assert.That(!result.IsError, Is.False, "reset must no longer default to HEAD~1");
        var message = result.ErrorData?.Message;
        Assert.That(message, Does.Contain("ref"), "error must name the ref parameter");
        Assert.That(message, Does.Contain("HEAD~1"), "error must show a concrete example value");
        Assert.That(result.Facts, Is.EqualTo(new[] { new GitHint(GitHintKey.ResetRefMissing) }), "the fact carries the no-move alternative");
        Assert.That(RunGitCapture("rev-parse", "HEAD").Trim(), Is.EqualTo(headBefore), "HEAD must not move");
        Assert.That(File.ReadAllText(Path.Combine(_repoDir, "README.md")), Is.EqualTo("second commit content"));
    }

    [Test]
    [Category("GitCommitEntry")] // sentinel:auto-category
    [Category("GitDiffResult")] // sentinel:auto-category
    [Category("GitLogResult")] // sentinel:auto-category
    [Category("GitShowResult")] // sentinel:auto-category
    public async Task Git_Ref_WorksOnLogShowDiffAndReset_AndAliasesStillAcceptedAsync()
    {
        File.WriteAllText(Path.Combine(_repoDir, "README.md"), "second commit content");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "second commit");
        var firstHash = RunGitCapture("rev-parse", "HEAD~1").Trim();

        // log: ref is the start ref, so history begins at the first commit.
        var log = await TestCall.Run(() => _gitTools.GitTool(reason: "log from ref", operation: GitOperation.log, @ref: "HEAD~1"));
        Assert.That(!log.IsError, Is.True, log.ErrorData?.Message);
        Assert.That(((GitLogResult)log.SuccessData!).Commits.Select(c => c.Message), Is.EqualTo(new[] { "initial commit" }));

        // (branchName is a validator alias for ref on Git, see ToolParameterAliasTests.)

        // show: ref names the commit (the commitHash/target spellings are validator aliases, see ToolParameterAliasTests).
        var show = await TestCall.Run(() => _gitTools.GitTool(reason: "show by ref", operation: GitOperation.show, @ref: firstHash));
        Assert.That(!show.IsError, Is.True, show.ErrorData?.Message);
        Assert.That(((GitShowResult)show.SuccessData!).Hash, Is.EqualTo(firstHash));

        // diff: ref diffs the working tree against that ref.
        var diff = await TestCall.Run(() => _gitTools.GitTool(reason: "diff against ref", operation: GitOperation.diff, @ref: "HEAD~1", nameOnly: true));
        Assert.That(!diff.IsError, Is.True, diff.ErrorData?.Message);
        Assert.That(((GitDiffResult)diff.SuccessData!).Diff.Trim(), Is.EqualTo("M\tREADME.md"));

        // reset: ref is the commit HEAD moves to.
        var reset = await TestCall.Run(() => _gitTools.GitTool(reason: "reset via ref", operation: GitOperation.reset, @ref: "HEAD~1", mode: GitResetMode.soft));
        Assert.That(!reset.IsError, Is.True, reset.ErrorData?.Message);
        Assert.That(RunGitCapture("rev-parse", "HEAD").Trim(), Is.EqualTo(firstHash));
    }

    [Test]
    public async Task Git_Ref_OnUnsupportedOperation_IsRefusedAsync()
    {
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "ref on status", operation: GitOperation.status, @ref: "HEAD"));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("ref").And.Contain("log/show/diff/reset"));
    }

    [Test]
    [Category("GitCheckoutResult")] // sentinel:auto-category
    public async Task Git_Checkout_CreateBranch_ExistingIsPlainCheckoutAndNewIsCreated_ReportedTruthfullyAsync()
    {
        var baseBranch = RunGitCapture("rev-parse", "--abbrev-ref", "HEAD").Trim();

        // Missing branch: created, and reported as created.
        var created = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "create and switch", operation: GitRemoteOperation.checkout, branchName: "topic", createBranch: true));
        Assert.That(!created.IsError, Is.True, created.ErrorData?.Message);
        var createdResult = (GitCheckoutResult)created.SuccessData!;
        Assert.That(createdResult.CreatedNewBranch, Is.True);
        Assert.That(createdResult.Note, Is.Null);
        Assert.That(RunGitCapture("rev-parse", "--abbrev-ref", "HEAD").Trim(), Is.EqualTo("topic"));

        // Move the existing branch ahead so a wrongly re-created/reset branch would be visible.
        WriteFile("topic.txt", "topic work");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "topic work");
        var topicTip = RunGitCapture("rev-parse", "HEAD").Trim();
        RunGit(_repoDir, "checkout", baseBranch);

        // Existing branch: plain checkout, not an error, and CreatedNewBranch is false.
        var existing = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "create-or-switch existing", operation: GitRemoteOperation.checkout, branchName: "topic", createBranch: true));
        Assert.That(!existing.IsError, Is.True, existing.ErrorData?.Message);
        var existingResult = (GitCheckoutResult)existing.SuccessData!;
        Assert.That(existingResult.CreatedNewBranch, Is.False, "the branch already existed, so nothing was created");
        Assert.That(existingResult.Branch, Is.EqualTo("topic"));
        Assert.That(RunGitCapture("rev-parse", "--abbrev-ref", "HEAD").Trim(), Is.EqualTo("topic"));
        Assert.That(RunGitCapture("rev-parse", "HEAD").Trim(), Is.EqualTo(topicTip), "the existing branch must be untouched");

        // A startPoint cannot apply to an existing branch: still a plain checkout, but say so.
        RunGit(_repoDir, "checkout", baseBranch);
        var withStart = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "existing with startPoint", operation: GitRemoteOperation.checkout, branchName: "topic", createBranch: true, startPoint: "HEAD"));
        Assert.That(!withStart.IsError, Is.True, withStart.ErrorData?.Message);
        var withStartResult = (GitCheckoutResult)withStart.SuccessData!;
        Assert.That(withStartResult.CreatedNewBranch, Is.False);
        Assert.That(withStartResult.Note, Does.Contain("startPoint").And.Contain("ignored"));
        Assert.That(RunGitCapture("rev-parse", "HEAD").Trim(), Is.EqualTo(topicTip));
    }

    [Test]
    public async Task Git_Checkout_StartPointWithoutCreateBranch_IsRefusedNamingMissingFlagAsync()
    {
        var baseBranch = RunGitCapture("rev-parse", "--abbrev-ref", "HEAD").Trim();
        RunGit(_repoDir, "branch", "other");

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "startPoint alone", operation: GitRemoteOperation.checkout, branchName: "other", startPoint: "HEAD"));

        Assert.That(!result.IsError, Is.False, "a startPoint that would be silently ignored must be refused");
        Assert.That(result.ErrorData?.Message, Does.Contain("startPoint").And.Contain("createBranch"));
        Assert.That(RunGitCapture("rev-parse", "--abbrev-ref", "HEAD").Trim(), Is.EqualTo(baseBranch), "nothing may be checked out");
    }

    // Creates a bare repo next to the test repo, registers it as 'origin', and pushes the current
    // branch with upstream tracking. Returns the current branch name. Cleaned up by TearDown.
    private string AddBareRemoteAndPush()
    {
        Directory.CreateDirectory(RemoteDir);
        RunGit(RemoteDir, "init", "--bare");
        RunGit(_repoDir, "remote", "add", "origin", RemoteDir);
        var branch = RunGitCapture("rev-parse", "--abbrev-ref", "HEAD").Trim();
        RunGit(_repoDir, "push", "-u", "origin", branch);
        return branch;
    }

    [Test]
    public async Task Git_Checkout_BranchNameSharedWithTrackedFile_SwitchesToTheBranchAsync()
    {
        // 'feat' exists only as origin/feat AND as a tracked file. Without a trailing "--", git
        // refuses ("could be both a local file and a tracking branch"); with it, the argument is
        // unambiguously a branch and git creates the tracking branch.
        var baseBranch = AddBareRemoteAndPush();
        RunGit(_repoDir, "branch", "feat");
        RunGit(_repoDir, "push", "origin", "feat");
        RunGit(_repoDir, "branch", "-D", "feat");
        WriteFile("feat", "a file that shares the branch name");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "add file named feat");
        Assert.That(RunGitRaw("checkout", "feat").ExitCode, Is.Not.EqualTo(0), "fixture sanity: bare checkout of the name is ambiguous");

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "checkout ambiguous name", operation: GitRemoteOperation.checkout, branchName: "feat"));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(RunGitCapture("rev-parse", "--abbrev-ref", "HEAD").Trim(), Is.EqualTo("feat"));
        Assert.That(baseBranch, Is.Not.EqualTo("feat"));
    }

    // A second clone pushes remote.txt to the remote, then the test repo commits local.txt, so the
    // local branch and its upstream have each moved on independently (divergent).
    private void DivergeFromRemote(string branch)
    {
        RunGit(Path.GetTempPath(), "clone", RemoteDir, CloneDir);
        RunGit(CloneDir, "config", "user.email", "other@example.com");
        RunGit(CloneDir, "config", "user.name", "Other");
        File.WriteAllText(Path.Combine(CloneDir, "remote.txt"), "from the remote");
        RunGit(CloneDir, "add", "-A");
        RunGit(CloneDir, "commit", "-m", "remote commit");
        RunGit(CloneDir, "push", "origin", branch);

        WriteFile("local.txt", "from local");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "local commit");
    }

    // Sets the process-wide GIT_CONFIG_NOSYSTEM env var for its duration, so it must not overlap
    // the other (parallel) tests in this fixture, whose git children would inherit it.
    [Test]
    [NonParallelizable]
    public async Task Git_Pull_DivergentBranchesWithNoPullConfig_MergesInsteadOfFailingAsync()
    {
        var previousNoSystem = Environment.GetEnvironmentVariable("GIT_CONFIG_NOSYSTEM");
        Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", "1");
        try
        {
            var branch = AddBareRemoteAndPush();
            DivergeFromRemote(branch);

            // Fixture sanity: with no pull.rebase/pull.ff configured, git refuses a bare pull of
            // divergent branches, which is exactly what rebase=false used to fall into.
            Assert.That(RunGitCapture("config", "--get", "pull.rebase"), Is.Empty, "fixture assumes no pull.rebase config");
            Assert.That(RunGitCapture("config", "--get", "pull.ff"), Is.Empty, "fixture assumes no pull.ff config");
            var bare = RunGitRaw("pull", "origin");
            Assert.That(bare.ExitCode, Is.Not.EqualTo(0), "fixture sanity: a bare pull must fail here: " + bare.Stderr);

            var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "pull divergent", operation: GitRemoteOperation.pull));

            Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
            Assert.That(File.Exists(Path.Combine(_repoDir, "remote.txt")), Is.True, "the remote commit must be merged in");
            Assert.That(File.Exists(Path.Combine(_repoDir, "local.txt")), Is.True, "the local commit must be kept");
            Assert.That(RunGitCapture("rev-list", "--merges", "--count", "HEAD").Trim(), Is.EqualTo("1"), "rebase=false must produce a merge commit");
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", previousNoSystem);
        }
    }

    [Test]
    public async Task Git_Pull_RebaseTrue_RebasesInsteadOfMergingAsync()
    {
        var branch = AddBareRemoteAndPush();
        DivergeFromRemote(branch);

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "pull with rebase", operation: GitRemoteOperation.pull, rebase: true));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(RunGitCapture("rev-list", "--merges", "--count", "HEAD").Trim(), Is.EqualTo("0"), "rebase=true must not create a merge commit");
        Assert.That(File.Exists(Path.Combine(_repoDir, "remote.txt")), Is.True);
        Assert.That(File.Exists(Path.Combine(_repoDir, "local.txt")), Is.True);
    }

    [Test]
    public async Task Git_Commit_Amend_OfHeadAlreadyPushedToUpstream_IsRefusedAndHeadUnchangedAsync()
    {
        AddBareRemoteAndPush();
        var headBefore = RunGitCapture("rev-parse", "HEAD").Trim();

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "amend pushed head", operation: GitOperation.commit, amend: true, message: "reworded"));

        Assert.That(!result.IsError, Is.False, "amending a commit already contained in its upstream must be refused");
        Assert.That(result.ErrorData?.Message, Does.Contain("upstream"), "error must explain the upstream reason");
        Assert.That(result.ErrorData?.Message, Does.Contain("Nothing was amended"));
        Assert.That(result.Facts, Is.EqualTo(new[] { new GitHint(GitHintKey.AmendPublished) }));
        Assert.That(RunGitCapture("rev-parse", "HEAD").Trim(), Is.EqualTo(headBefore), "HEAD must not be rewritten");
    }

    [Test]
    public async Task Git_Commit_Amend_WithNoUpstreamConfigured_IsAllowedAsync()
    {
        var headBefore = RunGitCapture("rev-parse", "HEAD").Trim();

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "amend local only", operation: GitOperation.commit, amend: true, message: "reworded locally"));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(RunGitCapture("rev-parse", "HEAD").Trim(), Is.Not.EqualTo(headBefore), "amend must rewrite HEAD");
        Assert.That(RunGitCapture("log", "-1", "--format=%s").Trim(), Is.EqualTo("reworded locally"));
    }

    [Test]
    public async Task Git_Commit_Amend_OfUnpushedCommitOnTopOfPushedHistory_IsAllowedAsync()
    {
        AddBareRemoteAndPush();
        File.WriteAllText(Path.Combine(_repoDir, "unpushed.txt"), "not pushed yet");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "unpushed commit");
        var headBefore = RunGitCapture("rev-parse", "HEAD").Trim();

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "amend unpushed head", operation: GitOperation.commit, amend: true, message: "reworded unpushed"));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(RunGitCapture("rev-parse", "HEAD").Trim(), Is.Not.EqualTo(headBefore), "amend must rewrite the unpushed HEAD");
        Assert.That(RunGitCapture("log", "-1", "--format=%s").Trim(), Is.EqualTo("reworded unpushed"));
    }

    // Phase 5 tests: abort, InProgress, conflict advice, revert of a merge commit

    [Test]
    [Category("GitStatusResult")] // sentinel:auto-category
    public async Task Git_Abort_ConflictedMerge_RestoresCleanTreeAsync()
    {
        CreateMergeConflict("shared.txt", existsInBase: true);
        var headBefore = RunGitCapture("rev-parse", "HEAD").Trim();

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "abort conflicted merge", operation: GitOperation.abort));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        var status = (GitStatusResult)result.SuccessData!;
        Assert.That(status.AbortedOperation, Is.EqualTo("merge"));
        Assert.That(status.InProgress, Is.Null, "nothing may remain in progress after the abort");
        Assert.That(status.IsClean, Is.True);
        Assert.That(RunGitCapture("rev-parse", "HEAD").Trim(), Is.EqualTo(headBefore), "abort must not move HEAD");
        Assert.That(File.ReadAllText(Path.Combine(_repoDir, "shared.txt")), Does.Contain("main side").And.Not.Contain("<<<<<<<"));
    }

    [Test]
    public async Task Git_Abort_NothingInProgress_IsRefusedAndChangesNothingAsync()
    {
        var headBefore = RunGitCapture("rev-parse", "HEAD").Trim();

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "abort with nothing to abort", operation: GitOperation.abort));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData?.Message, Does.Contain("Nothing to abort"));
        Assert.That(result.Facts, Is.EqualTo(new[] { new GitHint(GitHintKey.NothingToAbort) }));
        Assert.That(RunGitCapture("rev-parse", "HEAD").Trim(), Is.EqualTo(headBefore));
    }

    [Test]
    [Category("GitStatusResult")] // sentinel:auto-category
    public async Task Git_Status_InProgress_IsNullWhenIdleAndMergeDuringConflictedMergeAsync()
    {
        var idle = await TestCall.Run(() => _gitTools.GitTool(reason: "status when idle", operation: GitOperation.status));
        Assert.That(((GitStatusResult)idle.SuccessData!).InProgress, Is.Null);

        CreateMergeConflict("shared.txt", existsInBase: true);
        var merging = await TestCall.Run(() => _gitTools.GitTool(reason: "status during merge", operation: GitOperation.status));

        Assert.That(!merging.IsError, Is.True, merging.ErrorData?.Message);
        Assert.That(((GitStatusResult)merging.SuccessData!).InProgress, Is.EqualTo("merge"));
    }

    // A second clone pushes a conflicting edit of README.md to the remote, then the test repo commits
    // its own different edit of README.md, so a pull must conflict. Returns the local HEAD hash.
    private string DivergeConflictingFromRemote(string branch)
    {
        RunGit(Path.GetTempPath(), "clone", RemoteDir, CloneDir);
        RunGit(CloneDir, "config", "user.email", "other@example.com");
        RunGit(CloneDir, "config", "user.name", "Other");
        File.WriteAllText(Path.Combine(CloneDir, "README.md"), "remote readme\n");
        RunGit(CloneDir, "commit", "-am", "remote readme edit");
        RunGit(CloneDir, "push", "origin", branch);

        WriteFile("README.md", "local readme\n");
        RunGit(_repoDir, "commit", "-am", "local readme edit");
        return RunGitCapture("rev-parse", "HEAD").Trim();
    }

    [TestCase(false, "merge")]
    [TestCase(true, "rebase")]
    [Category("GitStatusResult")] // sentinel:auto-category
    public async Task Git_Pull_Conflict_MentionsAbortAndStateThenAbortRestoresLocalHeadAsync(bool rebase, string expectedState)
    {
        var branch = AddBareRemoteAndPush();
        var localHead = DivergeConflictingFromRemote(branch);

        var pull = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "conflicting pull", operation: GitRemoteOperation.pull, rebase: rebase));

        Assert.That(!pull.IsError, Is.False, "fixture must produce a conflict");
        Assert.That(pull.ErrorData?.Message, Does.Contain("mid-" + expectedState).And.Contain("back out"));
        Assert.That(pull.Facts, Does.Contain(new GitHint(GitHintKey.OperationInProgress)));
        var during = (GitStatusResult)(await TestCall.Run(() => _gitTools.GitTool(reason: "status mid-pull", operation: GitOperation.status))).SuccessData!;
        Assert.That(during.InProgress, Is.EqualTo(expectedState));

        var abort = await TestCall.Run(() => _gitTools.GitTool(reason: "abort conflicting pull", operation: GitOperation.abort));

        Assert.That(!abort.IsError, Is.True, abort.ErrorData?.Message);
        Assert.That(((GitStatusResult)abort.SuccessData!).IsClean, Is.True);
        Assert.That(RunGitCapture("rev-parse", "HEAD").Trim(), Is.EqualTo(localHead), "abort must restore the pre-pull HEAD");
    }

    [Test]
    [Category("GitStatusResult")] // sentinel:auto-category
    public async Task Git_Revert_Conflict_MentionsAbortThenAbortRestoresCleanTreeAsync()
    {
        foreach (var version in new[] { "v1", "v2", "v3" })
        {
            WriteFile("README.md", version + "\n");
            RunGit(_repoDir, "commit", "-am", "readme " + version);
        }

        var v2 = RunGitCapture("rev-parse", "HEAD~1").Trim();
        var headBefore = RunGitCapture("rev-parse", "HEAD").Trim();

        var revert = await TestCall.Run(() => _gitTools.GitTool(reason: "conflicting revert", operation: GitOperation.revert, @ref: v2));

        Assert.That(!revert.IsError, Is.False, "reverting v2 under v3 must conflict");
        Assert.That(revert.ErrorData?.Message, Does.Contain("mid-revert").And.Contain("back out"));
        Assert.That(revert.Facts, Does.Contain(new GitHint(GitHintKey.OperationInProgress)));
        var abort = await TestCall.Run(() => _gitTools.GitTool(reason: "abort conflicting revert", operation: GitOperation.abort));

        Assert.That(!abort.IsError, Is.True, abort.ErrorData?.Message);
        var status = (GitStatusResult)abort.SuccessData!;
        Assert.That(status.AbortedOperation, Is.EqualTo("revert"));
        Assert.That(status.IsClean, Is.True);
        Assert.That(RunGitCapture("rev-parse", "HEAD").Trim(), Is.EqualTo(headBefore));
        Assert.That(File.ReadAllText(Path.Combine(_repoDir, "README.md")), Does.Contain("v3"));
    }

    // Creates feature (adds feature.txt) and main (adds main.txt) branches and merges feature into main
    // with --no-ff. Returns the merge commit hash.
    private string CreateMergeCommit()
    {
        var baseBranch = RunGitCapture("rev-parse", "--abbrev-ref", "HEAD").Trim();
        RunGit(_repoDir, "checkout", "-b", "feature");
        WriteFile("feature.txt", "feature\n");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "feature work");
        RunGit(_repoDir, "checkout", baseBranch);
        WriteFile("main.txt", "main\n");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "main work");
        RunGit(_repoDir, "merge", "--no-ff", "-m", "merge feature", "feature");
        return RunGitCapture("rev-parse", "HEAD").Trim();
    }

    [Test]
    public async Task Git_Revert_MergeCommit_WithoutMainline_IsRefusedNamingMainlineAndChangesNothingAsync()
    {
        var mergeHash = CreateMergeCommit();

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "revert merge without mainline", operation: GitOperation.revert, @ref: mergeHash));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData?.Message, Does.Contain("mainline").And.Contain("merge commit"));
        Assert.That(RunGitCapture("rev-parse", "HEAD").Trim(), Is.EqualTo(mergeHash), "nothing may be reverted");
        Assert.That(RunGitCapture("status", "--porcelain"), Is.Empty);
    }

    [Test]
    public async Task Git_Revert_MergeCommit_WithMainline1_RevertsTheMergedInBranchAsync()
    {
        var mergeHash = CreateMergeCommit();

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "revert merge with mainline", operation: GitOperation.revert, @ref: mergeHash, mainline: 1));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(RunGitCapture("rev-parse", "HEAD").Trim(), Is.Not.EqualTo(mergeHash), "a revert commit must be created");
        Assert.That(File.Exists(Path.Combine(_repoDir, "feature.txt")), Is.False, "the merged-in branch's change must be undone");
        Assert.That(File.Exists(Path.Combine(_repoDir, "main.txt")), Is.True, "the mainline's own change must stay");
    }

    [Test]
    public async Task Git_Revert_MainlineMisuse_IsRefusedWithNamedReasonAsync()
    {
        var mergeHash = CreateMergeCommit();
        var plain = RunGitCapture("rev-parse", "HEAD^2").Trim();

        var onPlainCommit = await TestCall.Run(() => _gitTools.GitTool(reason: "mainline on plain commit", operation: GitOperation.revert, @ref: plain, mainline: 1));
        var outOfRange = await TestCall.Run(() => _gitTools.GitTool(reason: "mainline out of range", operation: GitOperation.revert, @ref: mergeHash, mainline: 3));
        var onOtherOperation = await TestCall.Run(() => _gitTools.GitTool(reason: "mainline on status", operation: GitOperation.status, mainline: 1));

        Assert.That(onPlainCommit.ErrorData?.Message, Does.Contain("not a merge commit"));
        Assert.That(outOfRange.ErrorData?.Message, Does.Contain("out of range"));
        Assert.That(onOtherOperation.ErrorData?.Message, Does.Contain("only supported for revert"));
        Assert.That(RunGitCapture("rev-parse", "HEAD").Trim(), Is.EqualTo(mergeHash));
    }

    // A local HTTP endpoint that answers every request with 401 + Basic challenge forces git to ask for
    // credentials. With GIT_TERMINAL_PROMPT=0 set by RunGitAsync, git must fail fast with
    // "terminal prompts disabled" instead of blocking on a prompt nobody can answer.
    [Test]
    public async Task Git_Fetch_AuthChallenge_FailsFastWithoutPromptingAsync()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        var serverTask = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    var stream = client.GetStream();
                    var buffer = new byte[8192];
                    var read = 0;
                    var seen = new System.Text.StringBuilder();
                    while (!seen.ToString().Contains("\r\n\r\n") && (read = await stream.ReadAsync(buffer)) > 0)
                    {
                        seen.Append(System.Text.Encoding.ASCII.GetString(buffer, 0, read));
                    }
                    var response = "HTTP/1.1 401 Unauthorized\r\nWWW-Authenticate: Basic realm=\"test\"\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                    var bytes = System.Text.Encoding.ASCII.GetBytes(response);
                    await stream.WriteAsync(bytes);
                    await stream.FlushAsync();
                }
            }
            catch (Exception)
            {
                // Listener stopped by the test; nothing to report.
            }
        });

        try
        {
            RunGit(_repoDir, "config", "credential.helper", "");
            RunGit(_repoDir, "remote", "add", "origin", $"http://127.0.0.1:{port}/repo.git");

            var task = TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "fetch with auth challenge", operation: GitRemoteOperation.fetch));
            var finished = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(60)));

            Assert.That(finished, Is.SameAs(task), "git fetch blocked instead of failing fast - credential prompting is not disabled");
            var result = await task;
            Assert.That(!result.IsError, Is.False);
            Assert.That(result.ErrorData?.Message, Does.Contain("terminal prompts disabled"));
        }
        finally
        {
            listener.Stop();
            await Task.WhenAny(serverTask, Task.Delay(TimeSpan.FromSeconds(5)));
        }
    }

    // Phase 6 tests: specific machine-readable ErrorCode + Detail on known failure causes, GitError as fallback

    private static void AssertCoded(SentinelCallToolResult<object> result, string expectedCode)
    {
        Assert.That(!result.IsError, Is.False, "the call must fail");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(expectedCode), result.ErrorData?.Message);
        Assert.That(result.ErrorData?.Message, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    public async Task Git_Stage_MissingPath_ReportsGitPathNotFoundWithDetailAsync()
    {
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "stage missing path", operation: GitOperation.stage, scope: GitStageScope.listed, paths: "missing.txt"));

        AssertCoded(result, "GitPathNotFound");
        Assert.That(result.ErrorData?.Message, Does.Contain("missing.txt"));
        Assert.That(result.ErrorData?.Message, Does.Contain("retry with exact names"));
        Assert.That(result.Facts, Is.EqualTo(new[] { new GitHint(GitHintKey.PathNotFound) }));
    }

    [Test]
    public async Task Git_Stage_PathOutsideRepo_ReportsGitPathNotFoundAsync()
    {
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "stage outside path", operation: GitOperation.stage, scope: GitStageScope.listed, paths: "../outside.txt"));

        AssertCoded(result, "GitPathNotFound");
        Assert.That(result.ErrorData?.Message, Does.Contain("outside the repository"));
    }

    [Test]
    public async Task Git_Commit_MissingPath_ReportsGitPathNotFoundAsync()
    {
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "commit missing path", operation: GitOperation.commit, message: "x", paths: "missing.txt"));

        AssertCoded(result, "GitPathNotFound");
    }

    [Test]
    public void GitErrorCodes_MissingTargetKind_MapsNotFoundCodes()
    {
        Assert.That(GitErrorCodes.MissingTargetKind(GitErrorCodes.PathNotFound), Is.EqualTo(MissingTargetKinds.File));
        Assert.That(GitErrorCodes.MissingTargetKind(GitErrorCodes.TargetNotFound), Is.EqualTo(MissingTargetKinds.GitTarget));
        Assert.That(GitErrorCodes.MissingTargetKind(GitErrorCodes.Fallback), Is.Null);
        Assert.That(GitErrorCodes.MissingTargetKind(null), Is.Null);
    }

    [Test]
    public async Task Git_Stage_MissingPath_RecordsFileMissingTargetKindAsync()
    {
        var ctx = new OperationContext(null, null, "Git", null, 0);
        OperationContext.Set(ctx);
        try
        {
            var result = await TestCall.Run(() => _gitTools.GitTool(reason: "stage missing path", operation: GitOperation.stage, scope: GitStageScope.listed, paths: "missing.txt"));

            AssertCoded(result, "GitPathNotFound");
            Assert.That(ctx.MissingTargetKind, Is.EqualTo(MissingTargetKinds.File));
        }
        finally
        {
            OperationContext.Set(null);
        }
    }

    [Test]
    public async Task Git_StageAndCommit_IgnoredPath_ReportGitIgnoredPathAsync()
    {
        CreateGitignore("ignored/\n");
        WriteFile("ignored/file.txt", "ignored content");

        var stage = await TestCall.Run(() => _gitTools.GitTool(reason: "stage ignored", operation: GitOperation.stage, scope: GitStageScope.listed, paths: "ignored/file.txt"));
        var commit = await TestCall.Run(() => _gitTools.GitTool(reason: "commit ignored", operation: GitOperation.commit, message: "x", paths: "ignored/file.txt"));

        AssertCoded(stage, "GitIgnoredPath");
        AssertCoded(commit, "GitIgnoredPath");
        Assert.That(stage.ErrorData?.Message, Does.Contain(".gitignore"));
        Assert.That(StagedPaths(), Is.Empty);
    }

    [Test]
    public async Task Git_Commit_NothingStaged_ReportsGitNothingToCommitAsync()
    {
        var headBefore = RunGitCapture("rev-parse", "HEAD").Trim();

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "commit with empty index", operation: GitOperation.commit, message: "empty"));

        AssertCoded(result, "GitNothingToCommit");
        Assert.That(result.Facts, Is.EqualTo(new[] { new GitHint(GitHintKey.NothingToCommit) }));
        Assert.That(RunGitCapture("rev-parse", "HEAD").Trim(), Is.EqualTo(headBefore));
    }

    [Test]
    public async Task Git_Commit_ListedUnchangedTrackedFile_ReportsGitNothingToCommitAsync()
    {
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "commit unchanged listed file", operation: GitOperation.commit, message: "no-op", paths: "README.md"));

        AssertCoded(result, "GitNothingToCommit");
    }

    [Test]
    public async Task Git_Revert_Conflict_ReportsGitOperationInProgressAsync()
    {
        foreach (var version in new[] { "v1", "v2", "v3" })
        {
            WriteFile("README.md", version + "\n");
            RunGit(_repoDir, "commit", "-am", "readme " + version);
        }

        var v2 = RunGitCapture("rev-parse", "HEAD~1").Trim();

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "conflicting revert", operation: GitOperation.revert, @ref: v2));

        AssertCoded(result, "GitOperationInProgress");
        Assert.That(result.ErrorData?.Message, Does.Contain("mid-revert"));
        Assert.That(result.Facts, Does.Contain(new GitHint(GitHintKey.OperationInProgress)));
    }

    [Test]
    public async Task Git_Commit_DuringConflictedMerge_ReportsGitOperationInProgressAsync()
    {
        CreateMergeConflict("shared.txt", existsInBase: true);

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "commit while conflicted", operation: GitOperation.commit, message: "premature"));

        AssertCoded(result, "GitOperationInProgress");
        Assert.That(result.ErrorData?.Message, Does.Contain("mid-merge"));
    }

    [Test]
    public async Task Git_Pull_Conflict_ReportsGitOperationInProgressAsync()
    {
        var branch = AddBareRemoteAndPush();
        DivergeConflictingFromRemote(branch);

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "conflicting pull", operation: GitRemoteOperation.pull));

        AssertCoded(result, "GitOperationInProgress");
    }

    [Test]
    public async Task Git_RefRequiredRefusals_ReportGitRefRequiredAsync()
    {
        var reset = await TestCall.Run(() => _gitTools.GitTool(reason: "reset without ref", operation: GitOperation.reset));
        var revert = await TestCall.Run(() => _gitTools.GitTool(reason: "revert without commitHash", operation: GitOperation.revert));
        var checkout = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "checkout without branchName", operation: GitRemoteOperation.checkout));

        AssertCoded(reset, "GitRefRequired");
        AssertCoded(revert, "GitRefRequired");
        AssertCoded(checkout, "GitRefRequired");
        Assert.That(reset.ErrorData?.Message, Does.Contain("HEAD~1"));
        Assert.That(reset.Facts, Is.EqualTo(new[] { new GitHint(GitHintKey.ResetRefMissing) }));
        Assert.That(revert.Facts, Is.EqualTo(new[] { new GitHint(GitHintKey.RevertRefMissing) }));
        Assert.That(checkout.Facts, Is.EqualTo(new[] { new GitHint(GitHintKey.CheckoutBranchMissing) }));
    }

    [Test]
    public async Task Git_UnclassifiedFailure_StillReportsFallbackGitErrorWithoutDetailAsync()
    {
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "reset to unknown ref", operation: GitOperation.reset, @ref: "no-such-ref-anywhere"));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo("GitError"));
        Assert.That(result.ErrorData?.Detail, Is.Null, "unclassified failures carry no invented next step");
        Assert.That(result.ErrorData?.Message, Does.Contain("git reset failed"));
    }

    [Test]
    public async Task Git_AbortWithNothingInProgress_StillReportsFallbackGitErrorAsync()
    {
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "abort nothing", operation: GitOperation.abort));

        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo("GitError"));
    }

    [Test]
    [Category("GitStatusResult")] // sentinel:auto-category
    public async Task Git_Status_UntrackedFiles_ExpandsDirectoriesToIndividualFilesAsync()
    {
        // Create untracked nested directory structure.
        WriteFile("NewDir/a.txt", "content a");
        WriteFile("NewDir/sub/b.txt", "content b");
        WriteFile("NewDir/sub/c.txt", "content c");

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "status with nested untracked files", operation: GitOperation.status, maxEntries: 50));
        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);

        var status = (GitStatusResult)result.SuccessData!;

        // Assert all individual file paths are present.
        Assert.That(status.Untracked, Does.Contain("NewDir/a.txt"), "individual files must be listed");
        Assert.That(status.Untracked, Does.Contain("NewDir/sub/b.txt"), "nested files must be listed");
        Assert.That(status.Untracked, Does.Contain("NewDir/sub/c.txt"), "nested files must be listed");

        // Assert directory entries are NOT in the list (directories must be expanded, not collapsed).
        Assert.That(status.Untracked, Does.Not.Contain("NewDir/"), "collapsed directory entry must not appear");
        Assert.That(status.Untracked, Does.Not.Contain("NewDir/sub/"), "collapsed subdirectory entry must not appear");

        // Verify exact count: 3 files, no directory entries.
        Assert.That(status.Untracked, Has.Count.EqualTo(3), "exactly 3 individual files, no collapsed directories");
    }

    // Step 3 of plan_git_tool_tag_stash_worktree_hunks.md: GitTool(operation: tag, action: list|create|delete).

    private string ShortHead(string rev = "HEAD") => RunGitCapture("rev-parse", "--short", rev).Trim();

    private string TagNames() => RunGitCapture("tag", "-l").Trim();

    // Step 5 helpers (stash). GitOutStrict fails the test on a non-zero git exit, so an "is empty"
    // assertion cannot pass vacuously the way RunGitCapture's empty-on-failure result could.
    private string GitOutStrict(params string[] args)
    {
        var (exitCode, output, error) = RunGitRaw(args);
        Assert.That(exitCode, Is.EqualTo(0), $"git {string.Join(' ', args)} failed: {error}");
        return output.Trim();
    }

    private int StashEntryCount() => GitOutStrict("stash", "list").Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;

    private string ReadRepoFile(string relPath) => File.ReadAllText(Path.Combine(_repoDir, relPath));

    private bool RepoFileExists(string relPath) => File.Exists(Path.Combine(_repoDir, relPath));

    // Leaves one stash entry (README.md "changed" stashed away) and a clean tree.
    private void MakeOneStashEntry()
    {
        WriteFile("README.md", "changed");
        RunGit(_repoDir, "stash", "push");
    }

    private void CommitSecondChange()
    {
        WriteFile("second.txt", "second");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "second commit");
    }

    [Test]
    public async Task Git_Tag_List_OnRepoWithoutTags_ReturnsEmptyListAsync()
    {
        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "list tags in empty repo", operation: GitRemoteOperation.tag, action: GitAction.list));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var tags = (GitTagResult)result.SuccessData!;
        Assert.That(tags.Tags, Is.Empty);
        Assert.That(tags.TotalCount, Is.EqualTo(0));
        Assert.That(GitCautions(tags.OtherData), Is.Empty);
    }

    [Test]
    public async Task Git_Tag_List_CountBelowTotal_WarnsTruncatedFromCountsAsync()
    {
        RunGit(_repoDir, "tag", "v1");
        RunGit(_repoDir, "tag", "v2");
        RunGit(_repoDir, "tag", "v3");

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "list two of three tags", operation: GitRemoteOperation.tag, action: GitAction.list, count: 2));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var tags = (GitTagResult)result.SuccessData!;
        Assert.That(tags.Tags, Has.Count.EqualTo(2));
        Assert.That(tags.TotalCount, Is.EqualTo(3));
        Assert.That(GitCautions(tags.OtherData), Is.Not.Empty);
    }

    [Test]
    public async Task Git_Tag_Create_Lightweight_ThenListShowsItAsync()
    {
        var create = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "create lightweight tag", operation: GitRemoteOperation.tag, action: GitAction.create, tagName: "v1.0.0"));

        Assert.That(create.IsError, Is.False, create.ErrorData?.Message);
        var created = (GitTagResult)create.SuccessData!;
        Assert.That(created.Created, Is.EqualTo("v1.0.0"));
        Assert.That(created.Annotated, Is.False);
        Assert.That(created.TargetHash, Is.EqualTo(ShortHead()));
        Assert.That(TagNames(), Is.EqualTo("v1.0.0"));

        var list = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "list tags", operation: GitRemoteOperation.tag, action: GitAction.list));

        Assert.That(list.IsError, Is.False, list.ErrorData?.Message);
        var tags = (GitTagResult)list.SuccessData!;
        Assert.That(tags.Tags, Has.Count.EqualTo(1));
        Assert.That(tags.Tags[0].Name, Is.EqualTo("v1.0.0"));
        Assert.That(tags.Tags[0].Kind, Is.EqualTo("lightweight"));
        Assert.That(tags.Tags[0].TargetHash, Is.EqualTo(ShortHead()));
        Assert.That(tags.TotalCount, Is.EqualTo(1));
    }

    [Test]
    public async Task Git_Tag_Create_WithMessage_IsAnnotatedAsync()
    {
        var create = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "create annotated tag", operation: GitRemoteOperation.tag, action: GitAction.create, tagName: "v1.0.0", message: "release one"));

        Assert.That(create.IsError, Is.False, create.ErrorData?.Message);
        Assert.That(((GitTagResult)create.SuccessData!).Annotated, Is.True);
        Assert.That(RunGitCapture("cat-file", "-t", "refs/tags/v1.0.0").Trim(), Is.EqualTo("tag"));

        var list = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "list tags", operation: GitRemoteOperation.tag, action: GitAction.list));

        var entry = ((GitTagResult)list.SuccessData!).Tags.Single();
        Assert.That(entry.Kind, Is.EqualTo("annotated"));
        Assert.That(entry.Subject, Is.EqualTo("release one"));
        Assert.That(entry.TargetHash, Is.EqualTo(ShortHead()), "an annotated tag must report the peeled commit, not the tag object.");
    }

    [Test]
    public async Task Git_Tag_Create_AtRef_TagsThatCommitAsync()
    {
        var firstHash = ShortHead();
        CommitSecondChange();

        var create = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "tag the previous commit", operation: GitRemoteOperation.tag, action: GitAction.create, tagName: "old", @ref: "HEAD~1"));

        Assert.That(create.IsError, Is.False, create.ErrorData?.Message);
        var created = (GitTagResult)create.SuccessData!;
        Assert.That(created.TargetHash, Is.EqualTo(firstHash));
        Assert.That(created.TargetHash, Is.Not.EqualTo(ShortHead()));
        Assert.That(ShortHead("old^{commit}"), Is.EqualTo(firstHash));
    }

    [Test]
    public async Task Git_Tag_Create_ExistingName_ReportsGitAlreadyExistsAndDoesNotMoveTagAsync()
    {
        var firstHash = ShortHead();
        var first = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "create tag", operation: GitRemoteOperation.tag, action: GitAction.create, tagName: "v1.0.0"));
        Assert.That(first.IsError, Is.False, first.ErrorData?.Message);
        CommitSecondChange();

        var again = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "create same tag again", operation: GitRemoteOperation.tag, action: GitAction.create, tagName: "v1.0.0"));

        AssertCoded(again, "GitAlreadyExists");
        Assert.That(again.ErrorData?.Message, Does.Contain("never overwritten or moved"));
        Assert.That(ShortHead("v1.0.0^{commit}"), Is.EqualTo(firstHash), "the existing tag must not move.");
    }

    [Test]
    public async Task Git_Tag_Create_InvalidName_ReportsGitInvalidNameAsync()
    {
        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "create tag with invalid name", operation: GitRemoteOperation.tag, action: GitAction.create, tagName: "bad name"));

        AssertCoded(result, "GitInvalidName");
        Assert.That(result.ErrorData?.Message, Does.Contain("bad name"));
        Assert.That(TagNames(), Is.Empty);
    }

    [Test]
    public async Task Git_Tag_Create_WithoutTagName_ReportsGitRefRequiredAsync()
    {
        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "create tag without a name", operation: GitRemoteOperation.tag, action: GitAction.create));

        AssertCoded(result, "GitRefRequired");
        Assert.That(result.ErrorData?.Message, Does.Contain("tagName"));
        Assert.That(TagNames(), Is.Empty);
    }

    [Test]
    public async Task Git_Tag_Create_UnknownRef_ReportsGitTargetNotFoundAsync()
    {
        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "create tag at unknown ref", operation: GitRemoteOperation.tag, action: GitAction.create, tagName: "v1.0.0", @ref: "no-such-ref-anywhere"));

        AssertCoded(result, "GitTargetNotFound");
        Assert.That(result.ErrorData?.Message, Does.Contain("no-such-ref-anywhere"));
        Assert.That(TagNames(), Is.Empty);
    }

    [Test]
    public async Task Git_Tag_Delete_RemovesTagAndReportsPreviousTargetAsync()
    {
        var headHash = ShortHead();
        RunGit(_repoDir, "tag", "v1.0.0");

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "delete tag", operation: GitRemoteOperation.tag, action: GitAction.delete, tagName: "v1.0.0"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var deleted = (GitTagResult)result.SuccessData!;
        Assert.That(deleted.Deleted, Is.EqualTo("v1.0.0"));
        Assert.That(deleted.PreviousTargetHash, Is.EqualTo(headHash));
        Assert.That(deleted.Note, Does.Contain("Deleted locally only"));
        Assert.That(TagNames(), Is.Empty);
    }

    [Test]
    public async Task Git_Tag_Delete_Missing_ReportsGitTargetNotFoundAsync()
    {
        RunGit(_repoDir, "tag", "keep-me");

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "delete missing tag", operation: GitRemoteOperation.tag, action: GitAction.delete, tagName: "nope"));

        AssertCoded(result, "GitTargetNotFound");
        Assert.That(result.ErrorData?.Message, Does.Contain("keep-me"));
        Assert.That(TagNames(), Is.EqualTo("keep-me"));
    }

    [Test]
    public async Task Git_Tag_WithoutAction_ReportsGitActionRequiredNamingValidValuesAsync()
    {
        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "tag without action", operation: GitRemoteOperation.tag));

        AssertCoded(result, "GitActionRequired");
        Assert.That(result.ErrorData?.Message, Does.Contain("list, create, delete"));
    }

    [Test]
    public async Task Git_Tag_List_WithRepoPath_TargetsThatRepoAsync()
    {
        var otherRepoDir = Path.Combine(Path.GetTempPath(), "RoslynSentinelGitSmoke_Other_" + Guid.NewGuid());
        Directory.CreateDirectory(otherRepoDir);
        try
        {
            RunGit(otherRepoDir, "init");
            RunGit(otherRepoDir, "config", "user.email", "test@example.com");
            RunGit(otherRepoDir, "config", "user.name", "Test");
            File.WriteAllText(Path.Combine(otherRepoDir, "OTHER.md"), "other repo");
            RunGit(otherRepoDir, "add", "-A");
            RunGit(otherRepoDir, "commit", "-m", "other repo initial commit");
            RunGit(otherRepoDir, "tag", "other-tag");

            // The loaded solution's repo (_repoDir) has no tags; if repoPath were ignored this would be empty.
            var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "list tags in other repo", operation: GitRemoteOperation.tag, action: GitAction.list, repoPath: otherRepoDir));

            Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
            var tags = (GitTagResult)result.SuccessData!;
            Assert.That(tags.Tags.Select(t => t.Name), Is.EqualTo(new[] { "other-tag" }));
        }
        finally
        {
            DeleteDirectoryTree(otherRepoDir);
        }
    }

    [Test]
    public async Task Git_Tag_Create_WithRepoPath_IsRefusedAsync()
    {
        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "create tag with repoPath", operation: GitRemoteOperation.tag, action: GitAction.create, tagName: "v1.0.0", repoPath: _repoDir));

        Assert.That(result.IsError, Is.True, "repoPath is only accepted for read-only operations and list actions.");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("repoPath"));
        Assert.That(TagNames(), Is.Empty);
    }

    [Test]
    public async Task Git_Stash_List_Empty_ReturnsEmptyListAsync()
    {
        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "list stash without entries", operation: GitRemoteOperation.stash, action: GitAction.list));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var stash = (GitStashResult)result.SuccessData!;
        Assert.That(stash.Entries, Is.Empty);
        Assert.That(stash.TotalCount, Is.EqualTo(0));
        Assert.That(GitCautions(stash.OtherData), Is.Empty);
    }

    [Test]
    public async Task Git_Stash_List_CountBelowTotal_WarnsTruncatedFromCountsAsync()
    {
        // Racy timestamp: identical size and content is seen as unchanged, so vary both per entry.
        for (var i = 1; i <= 3; i++)
        {
            WriteFile("README.md", new string('x', i * 7));
            RunGit(_repoDir, "stash", "push");
        }

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "list two of three stash entries", operation: GitRemoteOperation.stash, action: GitAction.list, count: 2));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var stash = (GitStashResult)result.SuccessData!;
        Assert.That(stash.Entries, Has.Count.EqualTo(2));
        Assert.That(stash.TotalCount, Is.EqualTo(3));
        Assert.That(GitCautions(stash.OtherData), Is.Not.Empty);
    }

    [Test]
    public async Task Git_Stash_Push_NoChanges_ReportsGitNoChangesAndCreatesNoEntryAsync()
    {
        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "stash a clean tree", operation: GitRemoteOperation.stash, action: GitAction.push));

        AssertCoded(result, "GitNoChanges");
        Assert.That(result.ErrorData?.Message, Does.Contain("Nothing to stash"));
        Assert.That(StashEntryCount(), Is.EqualTo(0));
    }

    [Test]
    public async Task Git_Stash_Push_StashesTrackedChangeAndLeavesUntrackedFileAsync()
    {
        WriteFile("README.md", "changed");
        WriteFile("untracked.txt", "keep me");

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "stash tracked change", operation: GitRemoteOperation.stash, action: GitAction.push));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var stash = (GitStashResult)result.SuccessData!;
        Assert.That(stash.Created, Is.True);
        Assert.That(StashEntryCount(), Is.EqualTo(1));
        Assert.That(ReadRepoFile("README.md"), Is.EqualTo("hello"), "the tracked change must be stashed away.");
        Assert.That(RepoFileExists("untracked.txt"), Is.True, "untracked files stay put unless includeUntracked is set.");
    }

    [Test]
    public async Task Git_Stash_Push_IncludeUntracked_StashesUntrackedFileAsync()
    {
        WriteFile("untracked.txt", "stash me");

        var withoutFlag = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "stash only an untracked file without the flag", operation: GitRemoteOperation.stash, action: GitAction.push));
        AssertCoded(withoutFlag, "GitNoChanges");
        Assert.That(RepoFileExists("untracked.txt"), Is.True);

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "stash untracked file", operation: GitRemoteOperation.stash, action: GitAction.push, includeUntracked: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(((GitStashResult)result.SuccessData!).Created, Is.True);
        Assert.That(RepoFileExists("untracked.txt"), Is.False);
        Assert.That(GitOutStrict("show", "--name-only", "--format=", "stash@{0}^3"), Does.Contain("untracked.txt"));
    }

    [Test]
    public async Task Git_Stash_Push_WithMessageAndPaths_StashesOnlyListedPathAsync()
    {
        WriteFile("other.txt", "orig");
        RunGit(_repoDir, "add", "-A");
        RunGit(_repoDir, "commit", "-m", "add other.txt");
        WriteFile("README.md", "readme changed");
        WriteFile("other.txt", "other changed");

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "stash one path with a label", operation: GitRemoteOperation.stash, action: GitAction.push, message: "only readme", paths: "README.md"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var stash = (GitStashResult)result.SuccessData!;
        Assert.That(stash.Created, Is.True);
        Assert.That(stash.Message, Is.EqualTo("only readme"));
        Assert.That(ReadRepoFile("README.md"), Is.EqualTo("hello"), "the listed path must be stashed away.");
        Assert.That(ReadRepoFile("other.txt"), Is.EqualTo("other changed"), "an unlisted path must stay modified.");
        Assert.That(StashEntryCount(), Is.EqualTo(1));
    }

    [Test]
    public async Task Git_Stash_List_ReportsIndexMessageAndHashAsync()
    {
        WriteFile("README.md", "first change");
        var first = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "stash first", operation: GitRemoteOperation.stash, action: GitAction.push, message: "label one"));
        Assert.That(first.IsError, Is.False, first.ErrorData?.Message);
        WriteFile("README.md", "second change");
        var second = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "stash second", operation: GitRemoteOperation.stash, action: GitAction.push, message: "label two"));
        Assert.That(second.IsError, Is.False, second.ErrorData?.Message);

        var list = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "list stash", operation: GitRemoteOperation.stash, action: GitAction.list));

        Assert.That(list.IsError, Is.False, list.ErrorData?.Message);
        var stash = (GitStashResult)list.SuccessData!;
        Assert.That(stash.TotalCount, Is.EqualTo(2));
        Assert.That(stash.Entries.Select(e => e.Index), Is.EqualTo(new[] { 0, 1 }));
        Assert.That(stash.Entries[0].Message, Is.EqualTo("label two"), "index 0 is the newest entry.");
        Assert.That(stash.Entries[1].Message, Is.EqualTo("label one"));
        Assert.That(stash.Entries[0].Hash, Is.Not.Empty);
        Assert.That(stash.Entries[0].Branch, Is.Not.Null.And.Not.Empty);
        Assert.That(stash.Entries[0].Date, Is.Not.Empty);
    }

    [Test]
    public async Task Git_Stash_Pop_WithoutStashIndex_ReportsGitRefRequiredAndKeepsEntryAsync()
    {
        MakeOneStashEntry();

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "pop without an index", operation: GitRemoteOperation.stash, action: GitAction.pop));

        AssertCoded(result, "GitRefRequired");
        Assert.That(result.ErrorData?.Message, Does.Contain("stashIndex"));
        Assert.That(StashEntryCount(), Is.EqualTo(1));
        Assert.That(ReadRepoFile("README.md"), Is.EqualTo("hello"));
    }

    [Test]
    public async Task Git_Stash_Pop_UnknownIndex_ReportsGitTargetNotFoundAsync()
    {
        MakeOneStashEntry();

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "pop an index that does not exist", operation: GitRemoteOperation.stash, action: GitAction.pop, stashIndex: 5));

        AssertCoded(result, "GitTargetNotFound");
        Assert.That(result.ErrorData?.Message, Does.Contain("stash@{5}"));
        Assert.That(StashEntryCount(), Is.EqualTo(1));
    }

    [Test]
    public async Task Git_Stash_Pop_DirtyTree_ReportsGitWorkingTreeDirtyAndKeepsEntryAsync()
    {
        MakeOneStashEntry();
        WriteFile("README.md", "dirty again");

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "pop onto a dirty tree", operation: GitRemoteOperation.stash, action: GitAction.pop, stashIndex: 0));

        AssertCoded(result, "GitWorkingTreeDirty");
        Assert.That(result.ErrorData?.Message, Does.Contain("README.md"));
        Assert.That(StashEntryCount(), Is.EqualTo(1));
        Assert.That(ReadRepoFile("README.md"), Is.EqualTo("dirty again"), "the refused pop must not touch the tree.");
    }

    [Test]
    public async Task Git_Stash_Pop_RestoresChangeAndDropsEntryAsync()
    {
        MakeOneStashEntry();

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "pop the newest entry", operation: GitRemoteOperation.stash, action: GitAction.pop, stashIndex: 0));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(((GitStashResult)result.SuccessData!).AppliedIndex, Is.EqualTo(0));
        Assert.That(ReadRepoFile("README.md"), Is.EqualTo("changed"));
        Assert.That(StashEntryCount(), Is.EqualTo(0), "pop must drop the entry once it applied cleanly.");
    }

    [Test]
    public async Task Git_Stash_Apply_RestoresChangeAndKeepsEntryAsync()
    {
        MakeOneStashEntry();

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "apply the newest entry", operation: GitRemoteOperation.stash, action: GitAction.apply, stashIndex: 0));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(((GitStashResult)result.SuccessData!).AppliedIndex, Is.EqualTo(0));
        Assert.That(ReadRepoFile("README.md"), Is.EqualTo("changed"));
        Assert.That(StashEntryCount(), Is.EqualTo(1), "apply must keep the entry.");
    }

    [Test]
    public async Task Git_Stash_Push_Result_NoteMentionsLoadSolutionAsync()
    {
        WriteFile("README.md", "changed");

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "stash and read the note", operation: GitRemoteOperation.stash, action: GitAction.push));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(((GitStashResult)result.SuccessData!).Note, Does.StartWith("Tracked files changed on disk."));
        Assert.That(result.Facts, Is.EqualTo(new RoslynSentinel.Common.EngineHints.IEngineHint[]
        {
            new RoslynSentinel.Common.WorkspaceManagement.WorkspaceReloadHint(Path.Combine(_repoDir, "Fake.sln")),
            new GitHint(GitHintKey.StashChangedDisk),
        }));
    }

    [Test]
    public async Task Git_Stash_Push_WithRepoPath_IsRefusedAsync()
    {
        WriteFile("README.md", "changed");

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "stash with repoPath", operation: GitRemoteOperation.stash, action: GitAction.push, repoPath: _repoDir));

        Assert.That(result.IsError, Is.True, "repoPath is only accepted for read-only operations and list actions.");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("repoPath"));
        Assert.That(StashEntryCount(), Is.EqualTo(0));
        Assert.That(ReadRepoFile("README.md"), Is.EqualTo("changed"), "the refused push must not touch the tree.");
    }

    [Test]
    public async Task Git_StashIndexAndIncludeUntracked_OnOtherOperation_AreRefusedAsync()
    {
        var withIndex = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "stashIndex on branch", operation: GitRemoteOperation.branch, stashIndex: 0));
        var withUntracked = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "includeUntracked on branch", operation: GitRemoteOperation.branch, includeUntracked: true));

        Assert.That(withIndex.IsError, Is.True);
        Assert.That(withIndex.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(withIndex.ErrorData?.Message, Does.Contain("stashIndex"));
        Assert.That(withUntracked.IsError, Is.True);
        Assert.That(withUntracked.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(withUntracked.ErrorData?.Message, Does.Contain("includeUntracked"));
    }

    [Test]
    public async Task Git_Stash_Pop_UntrackedFileInTheWay_FailsAndKeepsEntryAsync()
    {
        WriteFile("untracked.txt", "stashed copy");
        RunGit(_repoDir, "stash", "push", "--include-untracked");
        WriteFile("untracked.txt", "new file in the way");

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "pop over a colliding untracked file", operation: GitRemoteOperation.stash, action: GitAction.pop, stashIndex: 0));

        Assert.That(result.IsError, Is.True);
        Assert.That(StashEntryCount(), Is.EqualTo(1), "a failed pop must keep the entry.");
        Assert.That(ReadRepoFile("untracked.txt"), Is.EqualTo("new file in the way"), "the colliding file must not be overwritten.");
        Assert.That(GitOutStrict("status", "--porcelain", "--untracked-files=no"), Is.Empty);
    }

    [Test]
    public async Task Git_Stash_Pop_Conflict_RollsBackToCleanTreeKeepsEntryAndReportsGitStashConflictAsync()
    {
        await MakeStashConflictAsync();

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "pop a stash that conflicts", operation: GitRemoteOperation.stash, action: GitAction.pop, stashIndex: 0));

        AssertStashConflictRolledBack(result);
    }

    [Test]
    public async Task Git_Stash_Apply_Conflict_RollsBackToCleanTreeKeepsEntryAsync()
    {
        await MakeStashConflictAsync();

        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "apply a stash that conflicts", operation: GitRemoteOperation.stash, action: GitAction.apply, stashIndex: 0));

        AssertStashConflictRolledBack(result);
    }

    // D-18 setup: README.md is edited and stashed through the tool, then a different edit to the same
    // line is committed, so applying stash@{0} must conflict.
    private async Task MakeStashConflictAsync()
    {
        WriteFile("README.md", "from stash");
        var push = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "stash the first edit", operation: GitRemoteOperation.stash, action: GitAction.push));
        Assert.That(push.IsError, Is.False, push.ErrorData?.Message);
        WriteFile("README.md", "from commit");
        RunGit(_repoDir, "commit", "-am", "conflicting change to the same line");
    }

    // The four repo assertions of D-18: clean tracked tree, no unmerged paths, entry kept, committed content intact.
    private void AssertStashConflictRolledBack(SentinelCallToolResult<object> result)
    {
        AssertCoded(result, "GitStashConflict");
        Assert.That(result.ErrorData?.Message, Does.Contain("rolled back"));
        Assert.That(result.ErrorData?.Message, Does.Contain("stash@{0} was kept"));
        Assert.That(GitOutStrict("status", "--porcelain", "--untracked-files=no"), Is.Empty, "the tracked tree must be clean after the rollback.");
        Assert.That(GitOutStrict("diff", "--name-only", "--diff-filter=U"), Is.Empty, "no path may stay unmerged.");
        Assert.That(StashEntryCount(), Is.EqualTo(1), "the stash entry must be kept.");
        var content = ReadRepoFile("README.md");
        Assert.That(content, Does.Not.Contain("<<<<<<<"), "no conflict markers may remain.");
        Assert.That(content, Is.EqualTo("from commit"), "README.md must equal the committed content.");
    }

    [Test]
    public async Task Git_Worktree_List_ReportsMainAndCurrentAsync()
    {
        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "list worktrees", operation: GitRemoteOperation.worktree, action: GitAction.list));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var worktrees = (GitWorktreeResult)result.SuccessData!;
        Assert.That(worktrees.Worktrees, Has.Count.EqualTo(1));
        Assert.That(worktrees.Worktrees[0].IsMain, Is.True);
        Assert.That(worktrees.Worktrees[0].IsCurrent, Is.True);
        Assert.That(worktrees.Worktrees[0].IsLocked, Is.False);
        Assert.That(worktrees.Worktrees[0].Branch, Is.Not.Null.And.Not.Empty);
    }

    // Step 7 helpers (worktree).
    private string CurrentBranch() => GitOutStrict("branch", "--show-current");

    private Task<SentinelCallToolResult<object>> AddWorktreeAsync(string branch, bool createBranch = true, string? path = null)
        => TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "add a worktree", operation: GitRemoteOperation.worktree, action: GitAction.add, worktreePath: path ?? WorktreeDir, branchName: branch, createBranch: createBranch));

    private Task<SentinelCallToolResult<object>> RemoveWorktreeAsync(bool discard = false, string? path = null)
        => TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "remove a worktree", operation: GitRemoteOperation.worktree, action: GitAction.remove, worktreePath: path ?? WorktreeDir, discardUncommittedChanges: discard));

    // Adds WorktreeDir on a new branch, then leaves one modified tracked file and one untracked file inside it.
    private async Task MakeDirtyWorktreeAsync()
    {
        var add = await AddWorktreeAsync("wt-dirty");
        Assert.That(add.IsError, Is.False, add.ErrorData?.Message);
        File.WriteAllText(Path.Combine(WorktreeDir, "README.md"), "edited in the worktree");
        File.WriteAllText(Path.Combine(WorktreeDir, "scratch.txt"), "untracked");
    }

    [Test]
    public async Task Git_Worktree_Add_NewBranchOutsideRepo_CreatesWorktreeAsync()
    {
        var result = await AddWorktreeAsync("wt-feature");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var added = (GitWorktreeResult)result.SuccessData!;
        Assert.That(added.Added, Is.Not.Null.And.Not.Empty);
        Assert.That(added.Branch, Is.EqualTo("wt-feature"));
        Assert.That(added.Note, Does.StartWith("Working in the new worktree"));
        Assert.That(result.Facts, Is.EqualTo(new[] { new GitHint(GitHintKey.WorktreeAdded) }));
        Assert.That(File.Exists(Path.Combine(WorktreeDir, "README.md")), Is.True, "the worktree must be checked out on disk.");
        Assert.That(GitOutStrict("branch", "--list", "wt-feature"), Does.Contain("wt-feature"));

        var list = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "list worktrees", operation: GitRemoteOperation.worktree, action: GitAction.list));
        var worktrees = ((GitWorktreeResult)list.SuccessData!).Worktrees;
        Assert.That(worktrees, Has.Count.EqualTo(2));
        Assert.That(worktrees.Count(w => w.IsMain), Is.EqualTo(1));
        Assert.That(worktrees.Single(w => !w.IsMain).Branch, Is.EqualTo("wt-feature"));
        Assert.That(worktrees.Single(w => !w.IsMain).IsCurrent, Is.False);
    }

    [Test]
    public async Task Git_Worktree_Add_PathInsideRepo_ReportsGitRefusedAsync()
    {
        var inside = Path.Combine(_repoDir, "inner_wt");

        var result = await AddWorktreeAsync("wt-inside", path: inside);

        AssertCoded(result, "GitRefused");
        Assert.That(Directory.Exists(inside), Is.False, "nothing may be created inside the repo.");
        Assert.That(GitOutStrict("branch", "--list", "wt-inside"), Is.Empty, "no branch may be created by a refused add.");
    }

    [Test]
    public async Task Git_Worktree_Add_RelativePath_ReportsGitRefusedAsync()
    {
        var result = await AddWorktreeAsync("wt-relative", path: Path.Combine("sub", "wt"));

        AssertCoded(result, "GitRefused");
        Assert.That(result.ErrorData?.Message, Does.Contain("absolute"));
        Assert.That(result.ErrorData?.Detail, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    public async Task Git_Worktree_Add_NonEmptyExistingPath_ReportsGitAlreadyExistsAsync()
    {
        Directory.CreateDirectory(WorktreeDir);
        File.WriteAllText(Path.Combine(WorktreeDir, "occupant.txt"), "already here");

        var result = await AddWorktreeAsync("wt-occupied");

        AssertCoded(result, "GitAlreadyExists");
        Assert.That(File.Exists(Path.Combine(WorktreeDir, "occupant.txt")), Is.True);
        Assert.That(GitOutStrict("branch", "--list", "wt-occupied"), Is.Empty);
    }

    [Test]
    public async Task Git_Worktree_Add_BranchAlreadyCheckedOutElsewhere_ReportsGitAlreadyExistsNamingThatPathAsync()
    {
        // The main worktree has the current branch checked out; a second checkout of it is refused.
        var result = await AddWorktreeAsync(CurrentBranch(), createBranch: false);

        AssertCoded(result, "GitAlreadyExists");
        Assert.That(result.ErrorData?.Message, Does.Contain(Path.GetFileName(_repoDir)), "the message must name the worktree holding the branch.");
        Assert.That(Directory.Exists(WorktreeDir), Is.False);
    }

    [Test]
    public async Task Git_Worktree_Add_MissingBranchWithoutCreateBranch_ReportsGitTargetNotFoundAsync()
    {
        var result = await AddWorktreeAsync("no-such-branch", createBranch: false);

        AssertCoded(result, "GitTargetNotFound");
        Assert.That(result.ErrorData?.Message, Does.Contain("createBranch"));
        Assert.That(result.Facts, Is.EqualTo(new[] { new GitHint(GitHintKey.WorktreeBranchMissing) }));
        Assert.That(Directory.Exists(WorktreeDir), Is.False);
    }

    [Test]
    public async Task Git_Worktree_Add_CreateBranchOnExistingBranch_ReportsGitAlreadyExistsAsync()
    {
        RunGit(_repoDir, "branch", "already-there");

        var result = await AddWorktreeAsync("already-there", createBranch: true);

        AssertCoded(result, "GitAlreadyExists");
        Assert.That(Directory.Exists(WorktreeDir), Is.False);
    }

    [Test]
    public async Task Git_Worktree_Remove_CleanWorktree_RemovesDirectoryAndKeepsBranchAsync()
    {
        var add = await AddWorktreeAsync("wt-clean");
        Assert.That(add.IsError, Is.False, add.ErrorData?.Message);

        var result = await RemoveWorktreeAsync();

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var removed = (GitWorktreeResult)result.SuccessData!;
        Assert.That(removed.Removed, Is.Not.Null.And.Not.Empty);
        Assert.That(removed.DiscardedPaths, Is.Null.Or.Empty);
        Assert.That(removed.Note, Does.Contain("wt-clean"));
        Assert.That(Directory.Exists(WorktreeDir), Is.False);
        Assert.That(GitOutStrict("branch", "--list", "wt-clean"), Does.Contain("wt-clean"), "the branch must be kept.");
    }

    [Test]
    public async Task Git_Worktree_Remove_MainWorktree_ReportsGitRefusedAsync()
    {
        var result = await RemoveWorktreeAsync(path: _repoDir);

        AssertCoded(result, "GitRefused");
        Assert.That(Directory.Exists(Path.Combine(_repoDir, ".git")), Is.True);
        Assert.That(File.Exists(Path.Combine(_repoDir, "README.md")), Is.True);
    }

    [Test]
    public async Task Git_Worktree_Remove_Unknown_ReportsGitTargetNotFoundAsync()
    {
        var result = await RemoveWorktreeAsync(path: WorktreeDir);

        AssertCoded(result, "GitTargetNotFound");
    }

    [Test]
    public async Task Git_Worktree_WithoutAction_ReportsGitActionRequiredAsync()
    {
        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "worktree without action", operation: GitRemoteOperation.worktree));

        AssertCoded(result, "GitActionRequired");
        Assert.That(result.ErrorData?.Message, Does.Contain("list, add, remove"));
    }

    [Test]
    public async Task Git_Worktree_Remove_DirtyWorktree_WithoutFlag_ReportsGitWorkingTreeDirtyNamingFlagAndLeavesDirectoryAsync()
    {
        await MakeDirtyWorktreeAsync();

        var result = await RemoveWorktreeAsync();

        AssertCoded(result, "GitWorkingTreeDirty");
        Assert.That(result.ErrorData?.Message, Does.Contain("uncommitted changes"));
        Assert.That(result.ErrorData?.Message, Does.Contain("Nothing was removed"));
        Assert.That(result.Facts.OfType<GitHint>().Select(f => f.Key), Is.EqualTo(new[] { GitHintKey.WorktreeRemoveDirty }));
        Assert.That(result.ErrorData?.Detail, Does.Contain("discardUncommittedChanges: true"));
        Assert.That(Directory.Exists(WorktreeDir), Is.True, "the directory must be left in place.");
        Assert.That(File.ReadAllText(Path.Combine(WorktreeDir, "README.md")), Is.EqualTo("edited in the worktree"));
        Assert.That(File.ReadAllText(Path.Combine(WorktreeDir, "scratch.txt")), Is.EqualTo("untracked"));
    }

    [Test]
    public async Task Git_Worktree_Remove_DirtyWorktree_WithFlag_RemovesAndReportsDiscardedPathsAsync()
    {
        await MakeDirtyWorktreeAsync();

        var result = await RemoveWorktreeAsync(discard: true);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var removed = (GitWorktreeResult)result.SuccessData!;
        Assert.That(removed.Removed, Is.Not.Null.And.Not.Empty);
        Assert.That(removed.DiscardedPaths, Is.Not.Null);
        Assert.That(removed.DiscardedPaths!.Any(p => p.Contains("README.md")), Is.True, "the modified tracked file must be listed.");
        Assert.That(removed.DiscardedPaths!.Any(p => p.Contains("scratch.txt")), Is.True, "the untracked file must be listed.");
        Assert.That(removed.Note, Does.Contain("not recoverable"));
        Assert.That(Directory.Exists(WorktreeDir), Is.False);
        Assert.That(GitOutStrict("branch", "--list", "wt-dirty"), Does.Contain("wt-dirty"), "the branch must be kept.");
    }

    [Test]
    public async Task Git_Worktree_Remove_CleanWorktree_WithFlag_RemovesWithoutDiscardedPathsAsync()
    {
        var add = await AddWorktreeAsync("wt-clean-flag");
        Assert.That(add.IsError, Is.False, add.ErrorData?.Message);

        var result = await RemoveWorktreeAsync(discard: true);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(((GitWorktreeResult)result.SuccessData!).DiscardedPaths, Is.Null.Or.Empty);
        Assert.That(Directory.Exists(WorktreeDir), Is.False);
    }

    [Test]
    public async Task Git_Worktree_Remove_LockedWorktree_WithFlag_StillReportsGitRefusedAsync()
    {
        var add = await AddWorktreeAsync("wt-locked");
        Assert.That(add.IsError, Is.False, add.ErrorData?.Message);
        RunGit(_repoDir, "worktree", "lock", WorktreeDir);

        var result = await RemoveWorktreeAsync(discard: true);

        AssertCoded(result, "GitRefused");
        Assert.That(result.ErrorData?.Detail, Does.Contain("git worktree unlock"));
        Assert.That(Directory.Exists(WorktreeDir), Is.True, "a locked worktree must be left in place.");
    }

    [Test]
    public async Task Git_DiscardUncommittedChanges_OnOtherOperationOrAction_IsRefusedAsync()
    {
        var onStatus = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "discard flag on branch", operation: GitRemoteOperation.branch, discardUncommittedChanges: true));
        var onWorktreeList = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "discard flag on worktree list", operation: GitRemoteOperation.worktree, action: GitAction.list, discardUncommittedChanges: true));

        foreach (var result in new[] { onStatus, onWorktreeList })
        {
            Assert.That(result.IsError, Is.True);
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(result.ErrorData?.Message, Does.Contain("discardUncommittedChanges"));
        }
    }

    [Test]
    public async Task Git_WorktreePath_OnOtherOperation_IsRefusedAsync()
    {
        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "worktreePath on branch", operation: GitRemoteOperation.branch, worktreePath: WorktreeDir));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("worktreePath"));
    }

    [Test]
    public async Task Git_ActionOnOtherOperation_IsRefusedAsync()
    {
        var result = await TestCall.Run(() => _gitRemote.GitRemoteTool(reason: "action on branch", operation: GitRemoteOperation.branch, action: GitAction.list));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("action"));
    }

    // ---- operation=hunks ----

    // Commits a file of "line 1".."line N" (LF endings, written as bytes so the platform and any
    // global autocrlf setting cannot change them) and returns its lines for the caller to edit.
    private List<string> CommitNumberedFile(string relPath, int lineCount)
    {
        RunGit(_repoDir, "config", "core.autocrlf", "false");
        var lines = Enumerable.Range(1, lineCount).Select(n => "line " + n).ToList();
        WriteLines(relPath, lines);
        RunGit(_repoDir, "add", "--", relPath);
        RunGit(_repoDir, "commit", "-m", "add " + relPath);
        return lines;
    }

    private void WriteLines(string relPath, IEnumerable<string> lines, string eol = "\n")
    {
        File.WriteAllBytes(Path.Combine(_repoDir, relPath), System.Text.Encoding.UTF8.GetBytes(string.Join(eol, lines) + eol));
    }

    // Three distant, differently shaped edits: line 3 replaced, one line inserted after line 15,
    // original line 27 deleted. Zero-context hunks: (-3,1 +3,1) (-15,0 +16,1) (-27,1 +27,0); the deletion's new-file
    // position is git's "line before the deletion", shifted by the earlier insertion.
    private static List<string> ApplyThreeDistantEdits(List<string> lines)
    {
        var edited = new List<string>(lines);
        edited[2] = "line 3 changed";
        edited.Insert(15, "inserted after 15");
        edited.RemoveAt(27);
        return edited;
    }

    [Test]
    public async Task Git_Hunks_ListsSeparateHunksWithLineNumbersAsync()
    {
        var lines = CommitNumberedFile("a.txt", 30);
        WriteLines("a.txt", ApplyThreeDistantEdits(lines));

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "list hunks", operation: GitOperation.hunks, paths: "a.txt"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var hunks = (GitHunksResult)result.SuccessData!;
        Assert.That(hunks.Path, Is.EqualTo("a.txt"));
        Assert.That(hunks.TotalHunks, Is.EqualTo(3));
        Assert.That(hunks.Hunks, Has.Count.EqualTo(hunks.TotalHunks));
        Assert.That(GitCautions(hunks.OtherData), Is.Empty);
        Assert.That(hunks.Fingerprint, Is.Not.Null.And.Not.Empty);
        Assert.That(hunks.Hunks.Select(h => h.Index), Is.EqualTo(new[] { 1, 2, 3 }));
        Assert.That(hunks.Hunks.Select(h => h.NewStart), Is.EqualTo(new[] { 3, 16, 27 }));
        Assert.That(hunks.Hunks.Select(h => h.Added), Is.EqualTo(new[] { 1, 1, 0 }));
        Assert.That(hunks.Hunks.Select(h => h.Removed), Is.EqualTo(new[] { 1, 0, 1 }));
        Assert.That(hunks.Hunks[0].Preview, Does.Contain("line 3 changed"));
        Assert.That(hunks.Note, Does.Contain("hunkFingerprint"));
    }

    [Test]
    public async Task Git_Hunks_FingerprintChangesWhenFileChangesAsync()
    {
        var lines = CommitNumberedFile("a.txt", 30);
        var edited = ApplyThreeDistantEdits(lines);
        WriteLines("a.txt", edited);

        var first = (GitHunksResult)(await TestCall.Run(() => _gitTools.GitTool(reason: "list hunks", operation: GitOperation.hunks, paths: "a.txt"))).SuccessData!;
        var again = (GitHunksResult)(await TestCall.Run(() => _gitTools.GitTool(reason: "list hunks again", operation: GitOperation.hunks, paths: "a.txt"))).SuccessData!;
        edited[29] = "line 30 also changed";
        WriteLines("a.txt", edited);
        var changed = (GitHunksResult)(await TestCall.Run(() => _gitTools.GitTool(reason: "list hunks after another edit", operation: GitOperation.hunks, paths: "a.txt"))).SuccessData!;

        Assert.That(again.Fingerprint, Is.EqualTo(first.Fingerprint), "an unchanged file must keep its fingerprint.");
        Assert.That(changed.Fingerprint, Is.Not.EqualTo(first.Fingerprint));
        Assert.That(changed.TotalHunks, Is.EqualTo(4));
    }

    [Test]
    public async Task Git_Hunks_CountCapsTheListedHunksButNotTheFingerprintAsync()
    {
        var lines = CommitNumberedFile("a.txt", 30);
        WriteLines("a.txt", ApplyThreeDistantEdits(lines));

        var all = (GitHunksResult)(await TestCall.Run(() => _gitTools.GitTool(reason: "list all hunks", operation: GitOperation.hunks, paths: "a.txt"))).SuccessData!;
        var capped = await TestCall.Run(() => _gitTools.GitTool(reason: "list one hunk", operation: GitOperation.hunks, paths: "a.txt", count: 1));

        Assert.That(capped.IsError, Is.False, capped.ErrorData?.Message);
        var cappedHunks = (GitHunksResult)capped.SuccessData!;
        Assert.That(cappedHunks.Hunks, Has.Count.EqualTo(1));
        Assert.That(cappedHunks.TotalHunks, Is.EqualTo(3));
        Assert.That(cappedHunks.TotalHunks, Is.GreaterThan(cappedHunks.Hunks.Count));
        Assert.That(GitCautions(cappedHunks.OtherData), Is.Not.Empty);
        Assert.That(cappedHunks.Fingerprint, Is.EqualTo(all.Fingerprint), "the fingerprint covers the whole file diff, not the listed subset.");
    }

    [Test]
    public async Task Git_Hunks_UntrackedFile_ReportsGitHunkUnsupportedAsync()
    {
        WriteFile("brand-new.txt", "one\ntwo\n");

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "hunks of untracked file", operation: GitOperation.hunks, paths: "brand-new.txt"));

        AssertCoded(result, "GitHunkUnsupported");
        Assert.That(result.ErrorData?.Message, Does.Contain("untracked"));
    }

    [Test]
    public async Task Git_Hunks_UnchangedFile_ReportsGitNoChangesAsync()
    {
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "hunks of unchanged file", operation: GitOperation.hunks, paths: "README.md"));

        AssertCoded(result, "GitNoChanges");
        Assert.That(result.ErrorData?.Message, Does.Contain("README.md"));
    }

    [Test]
    public async Task Git_Hunks_TwoPaths_ReportsGitHunkSelectionAsync()
    {
        CommitNumberedFile("a.txt", 5);

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "hunks of two files", operation: GitOperation.hunks, paths: "README.md,a.txt"));

        AssertCoded(result, "GitHunkSelection");
        Assert.That(result.ErrorData?.Message, Does.Contain("one file at a time"));
    }

    [Test]
    public async Task Git_Hunks_WithoutFiles_ReportsGitRefRequiredAsync()
    {
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "hunks without files", operation: GitOperation.hunks));

        AssertCoded(result, "GitRefRequired");
        Assert.That(result.ErrorData?.Detail, Does.Contain("paths"));
    }

    [Test]
    public async Task Git_Hunks_BinaryFile_ReportsGitHunkUnsupportedAsync()
    {
        RunGit(_repoDir, "config", "core.autocrlf", "false");
        File.WriteAllBytes(Path.Combine(_repoDir, "blob.bin"), [0x00, 0x01, 0x02, 0x03]);
        RunGit(_repoDir, "add", "--", "blob.bin");
        RunGit(_repoDir, "commit", "-m", "add binary");
        File.WriteAllBytes(Path.Combine(_repoDir, "blob.bin"), [0x00, 0x01, 0x09, 0x03, 0x00]);

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "hunks of binary file", operation: GitOperation.hunks, paths: "blob.bin"));

        AssertCoded(result, "GitHunkUnsupported");
        Assert.That(result.ErrorData?.Message, Does.Contain("binary").IgnoreCase);
    }

    [Test]
    public async Task Git_Hunks_CrlfFile_ParsesAsync()
    {
        // Committed with CRLF and autocrlf off, so the diff body lines carry a literal CR.
        RunGit(_repoDir, "config", "core.autocrlf", "false");
        var lines = Enumerable.Range(1, 30).Select(n => "crlf line " + n).ToList();
        WriteLines("crlf.txt", lines, "\r\n");
        RunGit(_repoDir, "add", "--", "crlf.txt");
        RunGit(_repoDir, "commit", "-m", "add crlf file");
        lines[4] = "crlf line 5 changed";
        lines[24] = "crlf line 25 changed";
        WriteLines("crlf.txt", lines, "\r\n");

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "hunks of CRLF file", operation: GitOperation.hunks, paths: "crlf.txt"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var hunks = (GitHunksResult)result.SuccessData!;
        Assert.That(hunks.TotalHunks, Is.EqualTo(2));
        Assert.That(hunks.Hunks.Select(h => h.NewStart), Is.EqualTo(new[] { 5, 25 }));
        Assert.That(hunks.Hunks.Select(h => h.Added), Is.EqualTo(new[] { 1, 1 }));
        Assert.That(hunks.Hunks.Select(h => h.Removed), Is.EqualTo(new[] { 1, 1 }));
        Assert.That(hunks.Hunks[0].Preview, Does.Contain("crlf line 5 changed"));
    }

    [Test]
    public async Task Git_Hunks_RepoPath_TargetsThatRepoAsync()
    {
        var otherRepoDir = Path.Combine(Path.GetTempPath(), "RoslynSentinelGitSmoke_Other_" + Guid.NewGuid());
        Directory.CreateDirectory(otherRepoDir);
        try
        {
            RunGit(otherRepoDir, "init");
            RunGit(otherRepoDir, "config", "user.email", "test@example.com");
            RunGit(otherRepoDir, "config", "user.name", "Test");
            RunGit(otherRepoDir, "config", "core.autocrlf", "false");
            File.WriteAllBytes(Path.Combine(otherRepoDir, "OTHER.md"), System.Text.Encoding.UTF8.GetBytes("other repo\n"));
            RunGit(otherRepoDir, "add", "-A");
            RunGit(otherRepoDir, "commit", "-m", "other repo initial commit");
            File.WriteAllBytes(Path.Combine(otherRepoDir, "OTHER.md"), System.Text.Encoding.UTF8.GetBytes("other repo changed\n"));

            // OTHER.md does not exist in the loaded solution's repo (_repoDir); if repoPath were ignored this would fail.
            var result = await TestCall.Run(() => _gitTools.GitTool(reason: "hunks in other repo", operation: GitOperation.hunks, paths: "OTHER.md", repoPath: otherRepoDir));

            Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
            var hunks = (GitHunksResult)result.SuccessData!;
            Assert.That(hunks.Path, Is.EqualTo("OTHER.md"));
            Assert.That(hunks.TotalHunks, Is.EqualTo(1));
        }
        finally
        {
            DeleteDirectoryTree(otherRepoDir);
        }
    }

    // ---- stage with hunkIds / lineRange ----

    private async Task<GitHunksResult> ListHunksAsync(string relPath)
    {
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "list hunks", operation: GitOperation.hunks, paths: relPath));
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        return (GitHunksResult)result.SuccessData!;
    }

    private async Task<SentinelCallToolResult<object>> StageHunksAsync(string relPath, string? hunkIds = null, string? hunkFingerprint = null, string? lineRange = null)
    {
        return await TestCall.Run(() => _gitTools.GitTool(reason: "stage hunks", operation: GitOperation.stage, paths: relPath, hunkIds: hunkIds, hunkFingerprint: hunkFingerprint, lineRange: lineRange));
    }

    private string StagedDiff() => RunGitCapture("diff", "--cached", "--no-color");

    // The staged (index) content of a file, byte-faithful for ASCII content including CR.
    private string IndexContent(string relPath) => RunGitCapture("show", ":" + relPath);

    [Test]
    public async Task Git_Stage_FingerprintWithoutHunkIds_ReportsFactAsync()
    {
        var result = await StageHunksAsync("README.md", hunkFingerprint: "abc");

        // Not AssertCoded: this site carries a fact instead of a Detail.
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument), result.ErrorData?.Message);
        Assert.That(result.ErrorData?.Message, Is.EqualTo("hunkFingerprint only goes with hunkIds. Pass hunkIds with it, or use lineRange without a fingerprint."));
        Assert.That(result.ErrorData?.Facts, Is.EqualTo(new[] { new GitHint(GitHintKey.HunkFingerprintWithoutIds) }));
    }

    [Test]
    public async Task Git_Stage_HunkIds_StagesOnlyThoseHunksAsync()
    {
        var lines = CommitNumberedFile("a.txt", 30);
        var edited = ApplyThreeDistantEdits(lines);
        WriteLines("a.txt", edited);
        var listing = await ListHunksAsync("a.txt");

        var result = await StageHunksAsync("a.txt", hunkIds: "1,3", hunkFingerprint: listing.Fingerprint);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var staged = (GitStageHunksResult)result.SuccessData!;
        Assert.That(staged.RemainingUnstagedHunks, Is.EqualTo(1));
        Assert.That(staged.StagedHunks.Select(h => h.Index), Is.EqualTo(new[] { 1, 3 }));
        Assert.That(staged.Warning, Is.Null.Or.Empty);
        var cached = StagedDiff();
        Assert.That(cached, Does.Contain("+line 3 changed"));
        Assert.That(cached, Does.Contain("-line 27"));
        Assert.That(cached, Does.Not.Contain("inserted after 15"));
        Assert.That(File.ReadAllText(Path.Combine(_repoDir, "a.txt")), Does.Contain("inserted after 15"), "the working tree must not be touched.");
    }

    [Test]
    public async Task Git_Stage_HunkIds_LowerInsertionAfterUnselectedInsertion_LandsAfterItsNeighbourAsync()
    {
        var lines = CommitNumberedFile("a.txt", 30);
        var edited = new List<string>(lines);
        edited.Insert(15, "inserted after 15"); // hunk 2, lower in the file: staged alone
        edited.InsertRange(2, new[] { "top 1", "top 2", "top 3", "top 4", "top 5" }); // hunk 1, near the top: not staged
        WriteLines("a.txt", edited);
        var listing = await ListHunksAsync("a.txt");

        var result = await StageHunksAsync("a.txt", hunkIds: "2", hunkFingerprint: listing.Fingerprint);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var staged = (GitStageHunksResult)result.SuccessData!;
        Assert.That(staged.RemainingUnstagedHunks, Is.EqualTo(1));
        var index = IndexContent("a.txt").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
        var neighbour = index.IndexOf("line 15");
        Assert.That(neighbour, Is.GreaterThanOrEqualTo(0), "original line 15 must be in the staged blob.");
        Assert.That(index[neighbour + 1], Is.EqualTo("inserted after 15"));
        Assert.That(index.Where(l => l.StartsWith("top ", StringComparison.Ordinal)), Is.Empty);
    }

    [Test]
    public async Task Git_Stage_HunkIds_ThenCommit_CommitsOnlyStagedHunksAsync()
    {
        var lines = CommitNumberedFile("a.txt", 30);
        WriteLines("a.txt", ApplyThreeDistantEdits(lines));
        var listing = await ListHunksAsync("a.txt");
        var staged = await StageHunksAsync("a.txt", hunkIds: "1,3", hunkFingerprint: listing.Fingerprint);
        Assert.That(staged.IsError, Is.False, staged.ErrorData?.Message);

        var commit = await TestCall.Run(() => _gitTools.GitTool(reason: "commit staged hunks", operation: GitOperation.commit, message: "partial commit"));

        Assert.That(commit.IsError, Is.False, commit.ErrorData?.Message);
        var committed = RunGitCapture("show", "HEAD:a.txt").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.That(committed, Does.Contain("line 3 changed"));
        Assert.That(committed, Does.Not.Contain("line 27"));
        Assert.That(committed, Does.Not.Contain("inserted after 15"));
        var remaining = await ListHunksAsync("a.txt");
        Assert.That(remaining.TotalHunks, Is.EqualTo(1));
        Assert.That(remaining.Hunks[0].Preview, Does.Contain("inserted after 15"));
    }

    [Test]
    public async Task Git_Stage_HunkIds_StaleFingerprint_ReportsGitHunkStaleAndStagesNothingAsync()
    {
        var lines = CommitNumberedFile("a.txt", 30);
        var edited = ApplyThreeDistantEdits(lines);
        WriteLines("a.txt", edited);
        var listing = await ListHunksAsync("a.txt");
        edited[edited.Count - 1] = "last line changed after listing";
        WriteLines("a.txt", edited);

        var result = await StageHunksAsync("a.txt", hunkIds: "1", hunkFingerprint: listing.Fingerprint);

        AssertCoded(result, "GitHunkStale");
        Assert.That(result.ErrorData?.Message, Does.Contain("Nothing was staged"));
        Assert.That(StagedPaths(), Is.Empty);
    }

    [Test]
    public async Task Git_Stage_HunkIds_WithoutFingerprint_ReportsGitHunkSelectionAsync()
    {
        var lines = CommitNumberedFile("a.txt", 30);
        WriteLines("a.txt", ApplyThreeDistantEdits(lines));

        var result = await StageHunksAsync("a.txt", hunkIds: "1");

        AssertCoded(result, "GitHunkSelection");
        Assert.That(result.ErrorData?.Message, Does.Contain("hunkFingerprint"));
        Assert.That(StagedPaths(), Is.Empty);
    }

    [Test]
    public async Task Git_Stage_LineRange_StagesHunksInsideAsync()
    {
        var lines = CommitNumberedFile("a.txt", 30);
        WriteLines("a.txt", ApplyThreeDistantEdits(lines));

        var result = await StageHunksAsync("a.txt", lineRange: "1-20");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var staged = (GitStageHunksResult)result.SuccessData!;
        Assert.That(staged.StagedHunks.Select(h => h.Index), Is.EqualTo(new[] { 1, 2 }));
        Assert.That(staged.RemainingUnstagedHunks, Is.EqualTo(1));
        var cached = StagedDiff();
        Assert.That(cached, Does.Contain("+line 3 changed"));
        Assert.That(cached, Does.Contain("+inserted after 15"));
        Assert.That(cached, Does.Not.Contain("-line 27"));
    }

    // A five-line replacement (lines 10-14) plus a single-line edit at 25, so a range can cut the first hunk.
    private List<string> CommitFileWithFiveLineEditAndSingleLineEdit()
    {
        var lines = CommitNumberedFile("a.txt", 30);
        var edited = new List<string>(lines);
        for (var i = 9; i <= 13; i++)
        {
            edited[i] = lines[i] + " changed";
        }

        edited[24] = "line 25 changed";
        WriteLines("a.txt", edited);
        return edited;
    }

    [Test]
    public async Task Git_Stage_LineRange_StraddlingMixedHunk_IsCutNotRefusedAsync()
    {
        CommitFileWithFiveLineEditAndSingleLineEdit();

        var result = await StageHunksAsync("a.txt", lineRange: "12-30");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var staged = (GitStageHunksResult)result.SuccessData!;
        Assert.That(staged.Note, Does.Contain("only in part"));
        Assert.That(staged.Warning, Is.Null.Or.Empty);
        Assert.That(StagedPaths(), Does.Contain("a.txt"));
        Assert.That(staged.StagedHunks.Select(h => h.Index), Is.EqualTo(new[] { 1, 2 }));
    }

    [Test]
    public async Task Git_Stage_LineRange_NoHunkInside_ListsAvailableSpansAsync()
    {
        var lines = CommitNumberedFile("a.txt", 30);
        WriteLines("a.txt", ApplyThreeDistantEdits(lines));

        var result = await StageHunksAsync("a.txt", lineRange: "5-8");

        AssertCoded(result, "GitHunkSelection");
        Assert.That(result.ErrorData?.Message, Does.Contain("1: 3; 2: 16; 3: 27"));
        Assert.That(StagedPaths(), Is.Empty);
    }

    [Test]
    public async Task Git_Stage_Hunks_UntrackedFile_ReportsGitHunkUnsupportedAsync()
    {
        WriteFile("brand-new.txt", "one\ntwo\n");

        var result = await StageHunksAsync("brand-new.txt", hunkIds: "1", hunkFingerprint: "000000000000");

        AssertCoded(result, "GitHunkUnsupported");
        Assert.That(result.ErrorData?.Message, Does.Contain("untracked"));
        Assert.That(StagedPaths(), Is.Empty);
    }

    [Test]
    public async Task Git_Stage_Hunks_WithScopeAll_IsRefusedAsync()
    {
        var lines = CommitNumberedFile("a.txt", 30);
        WriteLines("a.txt", ApplyThreeDistantEdits(lines));

        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "hunks with scope all", operation: GitOperation.stage, scope: GitStageScope.all, paths: "a.txt", lineRange: "1-5"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("lineRange").And.Contain("scope"));
        Assert.That(StagedPaths(), Is.Empty);
    }

    [Test]
    public async Task Git_Stage_HunkFingerprint_WithoutHunkIds_IsRefusedAsync()
    {
        var result = await StageHunksAsync("README.md", hunkFingerprint: "000000000000", lineRange: "1");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("hunkIds"));
    }

    [Test]
    public async Task Git_HunkParameters_OnOtherOperation_AreRefusedAsync()
    {
        var result = await TestCall.Run(() => _gitTools.GitTool(reason: "lineRange on status", operation: GitOperation.status, lineRange: "1-5"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("only supported for stage"));
    }

    [Test]
    public async Task Git_Stage_Hunks_LfFile_AppliesAsync()
    {
        var lines = CommitNumberedFile("a.txt", 30);
        WriteLines("a.txt", ApplyThreeDistantEdits(lines));
        var listing = await ListHunksAsync("a.txt");

        var result = await StageHunksAsync("a.txt", hunkIds: "2", hunkFingerprint: listing.Fingerprint);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var expected = new List<string>(lines);
        expected.Insert(15, "inserted after 15");
        Assert.That(IndexContent("a.txt"), Is.EqualTo(string.Join("\n", expected) + "\n"));
        Assert.That(IndexContent("a.txt"), Does.Not.Contain("\r"));
    }

    [Test]
    public async Task Git_Stage_Hunks_CrlfFile_AppliesWithoutLineEndingChangeAsync()
    {
        RunGit(_repoDir, "config", "core.autocrlf", "false");
        var lines = Enumerable.Range(1, 30).Select(n => "crlf line " + n).ToList();
        WriteLines("crlf.txt", lines, "\r\n");
        RunGit(_repoDir, "add", "--", "crlf.txt");
        RunGit(_repoDir, "commit", "-m", "add crlf file");
        var edited = new List<string>(lines);
        edited[4] = "crlf line 5 changed";
        edited[24] = "crlf line 25 changed";
        WriteLines("crlf.txt", edited, "\r\n");
        var listing = await ListHunksAsync("crlf.txt");

        var result = await StageHunksAsync("crlf.txt", hunkIds: "2", hunkFingerprint: listing.Fingerprint);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var expected = new List<string>(lines);
        expected[24] = "crlf line 25 changed";
        Assert.That(IndexContent("crlf.txt"), Is.EqualTo(string.Join("\r\n", expected) + "\r\n"), "the staged blob must keep CRLF on every line.");
        Assert.That(StagedDiff(), Does.Contain("\r\n"));
        Assert.That(((GitStageHunksResult)result.SuccessData!).RemainingUnstagedHunks, Is.EqualTo(1));
    }

    [Test]
    public async Task Git_Stage_Hunks_FileWithoutTrailingNewline_AppliesAsync()
    {
        RunGit(_repoDir, "config", "core.autocrlf", "false");
        var lines = Enumerable.Range(1, 12).Select(n => "row " + n).ToList();
        File.WriteAllBytes(Path.Combine(_repoDir, "nonl.txt"), System.Text.Encoding.UTF8.GetBytes(string.Join("\n", lines)));
        RunGit(_repoDir, "add", "--", "nonl.txt");
        RunGit(_repoDir, "commit", "-m", "add file without trailing newline");
        var edited = new List<string>(lines);
        edited[1] = "row 2 changed";
        edited[11] = "row 12 changed";
        File.WriteAllBytes(Path.Combine(_repoDir, "nonl.txt"), System.Text.Encoding.UTF8.GetBytes(string.Join("\n", edited)));
        var listing = await ListHunksAsync("nonl.txt");

        var result = await StageHunksAsync("nonl.txt", hunkIds: "2", hunkFingerprint: listing.Fingerprint);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var expected = new List<string>(lines);
        expected[11] = "row 12 changed";
        Assert.That(IndexContent("nonl.txt"), Is.EqualTo(string.Join("\n", expected)), "no trailing newline must be preserved.");
    }

    [Test]
    public async Task Git_Stage_Hunks_NonAsciiFileName_AppliesAsync()
    {
        var name = "héllo-ü.txt";
        var lines = CommitNumberedFile(name, 30);
        WriteLines(name, ApplyThreeDistantEdits(lines));
        var listing = await ListHunksAsync(name);

        var result = await StageHunksAsync(name, hunkIds: "1", hunkFingerprint: listing.Fingerprint);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(StagedPaths(), Is.EqualTo(new[] { name }));
        Assert.That(StagedDiff(), Does.Contain("+line 3 changed"));
    }

    [Test]
    public async Task Git_Stage_Hunks_AlreadyStagedHunkNotRestagedAsync()
    {
        var lines = CommitNumberedFile("a.txt", 30);
        WriteLines("a.txt", ApplyThreeDistantEdits(lines));
        var first = await ListHunksAsync("a.txt");
        var staged = await StageHunksAsync("a.txt", hunkIds: "1", hunkFingerprint: first.Fingerprint);
        Assert.That(staged.IsError, Is.False, staged.ErrorData?.Message);

        var again = await ListHunksAsync("a.txt");
        var stale = await StageHunksAsync("a.txt", hunkIds: "1", hunkFingerprint: first.Fingerprint);

        Assert.That(again.TotalHunks, Is.EqualTo(2), "the staged hunk no longer appears in the unstaged diff.");
        Assert.That(again.Hunks[0].Preview, Does.Contain("inserted after 15"), "ids are renumbered from 1.");
        Assert.That(again.Fingerprint, Is.Not.EqualTo(first.Fingerprint));
        AssertCoded(stale, "GitHunkStale");
    }

    private static string BuildTemplateRepo()
    {
        var templateDir = Path.Combine(Path.GetTempPath(), "RoslynSentinelGitTemplate_" + Guid.NewGuid());
        Directory.CreateDirectory(templateDir);
        // InitRepo also pins roslynsentinel.inProcessCommit=false (the CLI commit route)
        GitTestRepo.InitRepo(templateDir);
        // identity stays in repo config: GitTools commits without -c user flags
        RunGit(templateDir, "config", "user.email", "test@example.com");
        RunGit(templateDir, "config", "user.name", "Test");
        File.WriteAllText(Path.Combine(templateDir, "README.md"), "hello");
        GitTestRepo.CommitAll(templateDir, "initial commit");
        return templateDir;
    }

    // Removes the shared template after the fixture run. Only deletes it if a test actually built it.
    [OneTimeTearDown]
    public static void DeleteTemplateRepo()
    {
        if (TemplateRepo.IsValueCreated)
        {
            DeleteDirectoryTree(TemplateRepo.Value);
        }
    }

    // The Caution items Git put on a payload: its truncation warnings (Source Git, Severity Caution).
    private static List<OtherDataItem> GitCautions(IEnumerable<OtherDataItem>? items) =>
        [.. (items ?? []).Where(i => i.Source == OtherDataItem.Sources.Git && i.Severity == FindingSeverity.Caution)];

    // ---- end stage hunks ----
}
