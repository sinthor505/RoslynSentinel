using RoslynSentinel.Common.RepoQuery;
using RoslynSentinel.Git;

namespace RoslynSentinel.Tests.Server;

/// <summary>A reader that answers "its name" for <see cref="GetHeadSha"/> and null elsewhere, throwing what <c>failure</c> returns for the zero-based call number.</summary>
// Copy of GitReaderParityTests.ScriptedReader (Tests.Git), which this project does not reference.
internal sealed class ScriptedReader(string name, Func<int, Exception?> failure) : IGitReader
{
    private int _calls;

    private void Gate()
    {
        var call = _calls++;
        if (failure(call) is { } exception)
        {
            throw exception;
        }
    }

    public string? GetHeadSha(string workingDirectory, bool shortForm, TimeSpan cliTimeout)
    {
        Gate();
        return name;
    }

    public IReadOnlyList<ChangedCommit>? GetCommitsSince(string workingDirectory, string sha, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public IReadOnlyList<WorkingTreeChange>? GetStatus(string workingDirectory, IReadOnlyList<string>? pathspecs, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public WorkingTreeStatus? GetRepositoryStatus(string workingDirectory, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public IReadOnlyList<LogCommit>? GetLog(string workingDirectory, int maxCount, string? revision, IReadOnlyList<string>? paths, string? pickaxe, bool pickaxeRegex, bool follow, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public string? ReadBlobAtHead(string workingDirectory, string relativePath, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public IReadOnlyList<string>? ListTrackedPaths(string workingDirectory, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public IReadOnlyList<string>? ListIndexPathsMatching(string workingDirectory, IReadOnlyList<string> paths, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public IReadOnlyList<string>? ListHeadPathsMatching(string workingDirectory, IReadOnlyList<string> paths, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public IReadOnlyList<string>? FindIgnoredPaths(string workingDirectory, IReadOnlyList<string> paths, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public IReadOnlyList<BranchRef>? ListBranches(string workingDirectory, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public IReadOnlyList<StashRef>? ListStashes(string workingDirectory, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public int? CountStashes(string workingDirectory, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public IReadOnlyList<NameStatusEntry>? GetNameStatus(string workingDirectory, string target, IReadOnlyList<string>? paths, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public IReadOnlyList<NameStatusEntry>? GetCommitNameStatus(string workingDirectory, string revision, IReadOnlyList<string>? paths, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public string? GetPatchText(string workingDirectory, string target, IReadOnlyList<string>? paths, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public string? GetCommitPatchText(string workingDirectory, string revision, IReadOnlyList<string>? paths, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public CommitHeader? GetCommitHeader(string workingDirectory, string revision, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public IReadOnlyList<CommitMessage>? GetCommitMessages(string workingDirectory, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public string? FindCommitByTrailer(string workingDirectory, string key, string value, int maxCommits, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public GitRunResult StageWholeFiles(string workingDirectory, IndexStageMode mode, IReadOnlyList<string> paths, TimeSpan cliTimeout, CancellationToken cancellationToken)
    {
        Gate();
        return default;
    }

    public GitRunResult UnstagePaths(string workingDirectory, IReadOnlyList<string> paths, TimeSpan cliTimeout, CancellationToken cancellationToken)
    {
        Gate();
        return default;
    }

    public bool? GetBoolConfig(string workingDirectory, string key, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public string? GetConfigValue(string workingDirectory, string key, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public HeadWithParents? GetHeadWithParents(string workingDirectory, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public string? GetMergeHead(string workingDirectory, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public string? ResolveCommitAbbreviation(string workingDirectory, string abbreviation, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public string? GetCommitMessage(string workingDirectory, string revision, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public string? GetUpstreamContainingHead(string workingDirectory, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public string? GetInProgressOperation(string workingDirectory, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }

    public bool? HasStagedChanges(string workingDirectory, IReadOnlyList<string>? paths, TimeSpan cliTimeout)
    {
        Gate();
        return null;
    }
}
