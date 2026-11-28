using System.Text;
using static RoslynSentinel.Tests.Battery.Basic.GitTestRepo;

namespace RoslynSentinel.Tests.Tools.Basic;

/// <summary>
/// Behavioural tests for the shared git test helpers: <c>InitRepo</c> (fresh repo with the in-process commit route pinned off),
/// <c>CopyRepo</c> (copied repo keeps its HEAD and is writable) and the <c>RunGit</c>/<c>RunGitRaw</c>/<c>CommitAll</c> wrappers.
/// </summary>
[TestFixture]
[Category("OutOfProcess")] // starts git processes; excluded from RunTest suite "fast" (the default), run with suite "full"
public class GitTestRepoTests
{
    private string _root = null!;

    [SetUp]
    public void SetUp()
    {
        if (!IsGitAvailable())
        {
            Assert.Ignore("git is not available on PATH.");
        }

        _root = Path.Combine(Path.GetTempPath(), "rs-gittestrepo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown()
    {
        if (!Directory.Exists(_root))
        {
            return;
        }

        // git marks pack/object files read-only; clear it so the delete succeeds on Windows.
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, recursive: true);
    }

    [Test]
    public void InitRepo_NewDirectory_IsAWorkingRepoWithTheInProcessCommitRoutePinnedOff()
    {
        var dir = Path.Combine(_root, "a");

        InitRepo(dir);
        Assert.That(RunGit(dir, "rev-parse", "--git-dir"), Is.EqualTo(".git"));
        Assert.That(RunGit(dir, "config", "roslynsentinel.inProcessCommit"), Is.EqualTo("false"));

        Write(dir, "a.txt", "one\n");
        var sha = CommitAll(dir, "x");
        Assert.That(sha, Has.Length.EqualTo(40));
    }

    [Test]
    public void InitRepo_TwoDirectories_AreIndependent()
    {
        var first = Path.Combine(_root, "first");
        var second = Path.Combine(_root, "second");
        InitRepo(first);
        InitRepo(second);

        Write(first, "a.txt", "one\n");
        CommitAll(first, "x");

        Assert.That(RunGitRaw(second, "rev-parse", "--verify", "HEAD").ExitCode, Is.Not.EqualTo(0));
    }

    [Test]
    public void InitRepo_ExistingRepo_KeepsItsCommits()
    {
        var dir = Path.Combine(_root, "a");
        InitRepo(dir);
        Write(dir, "a.txt", "one\n");
        var sha = CommitAll(dir, "x");

        InitRepo(dir);

        Assert.That(RunGit(dir, "rev-parse", "HEAD"), Is.EqualTo(sha));
    }

    [Test]
    public void CopyRepo_CopiedRepo_HasTheSourceHeadAndIsWritable()
    {
        var source = Path.Combine(_root, "source");
        var copy = Path.Combine(_root, "copy");
        InitRepo(source);
        Write(source, "a.txt", "one\n");
        var sha = CommitAll(source, "x");

        CopyRepo(source, copy);

        Assert.That(RunGit(copy, "rev-parse", "HEAD"), Is.EqualTo(sha));

        Write(copy, "b.txt", "two\n");
        var secondSha = CommitAll(copy, "y");
        Assert.That(secondSha, Has.Length.EqualTo(40));
        Assert.That(secondSha, Is.Not.EqualTo(sha));
    }

    private static void Write(string directory, string relativePath, string content)
    {
        var path = Path.Combine(directory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new UTF8Encoding(false).GetBytes(content));
    }
}
