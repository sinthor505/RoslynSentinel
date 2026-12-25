using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Git;

/// <summary>Finds the root of the git repository that a Git operation works on.</summary>
public sealed class GitRootLocator
{
    private readonly ISolutionProvider _solutionProvider;
    private readonly Func<IReadOnlyList<string>> _fallbackDirectories;

    public GitRootLocator(ISolutionProvider solutionProvider)
        : this(solutionProvider, static () => [AppContext.BaseDirectory, Directory.GetCurrentDirectory()])
    {
    }

    internal GitRootLocator(ISolutionProvider solutionProvider, Func<IReadOnlyList<string>> fallbackDirectories)
    {
        _solutionProvider = solutionProvider;
        _fallbackDirectories = fallbackDirectories;
    }

    /// <summary>
    /// Returns the git repository root, or throws a <see cref="GitFailedException"/> whose message carries only the facts;
    /// the next step travels as a <see cref="GitHint"/> fact on the exception. Resolution order: explicit repoPath, then the
    /// loaded solution's directory (authoritative when loaded), then the server's base directory, then its working directory.
    /// GitTool operations read the working tree, not the Roslyn
    /// compilation, so this deliberately does NOT require a loaded solution: it falls back to
    /// walking up from the server's own base/working directory when nothing is loaded. When a
    /// solution IS loaded, its directory is tried FIRST -> a loaded solution reflects the
    /// worktree/repo the caller most recently pointed the server at via LoadSolutionTool, whereas the // hint-ok: prose names the LoadSolutionTool class, not a callable tool form
    /// server's base directory and process working directory are fixed at process launch and
    /// never change afterward. Trying those first meant that once LoadSolutionTool pointed the // hint-ok: prose names the LoadSolutionTool class, not a callable tool form
    /// workspace at a git worktree, status/diff/commit still silently resolved against whatever
    /// repo the server binary happened to be launched from/inside (almost always the primary
    /// checkout) instead of the worktree -> a plausible, well-formed, wrong answer with no error.
    /// See docs/current/blockers/blocking_error_git_tool_commit_reports_clean_tree_worktree.md.
    /// </summary>
    public string Locate(string? repoPath = null)
    {
        // 0. An explicit repoPath override: takes priority over everything else.
        if (!string.IsNullOrWhiteSpace(repoPath))
        {
            return FindRepositoryRoot(repoPath)
                ?? throw new GitFailedException(GitErrorCodes.RootNotFound, $"repoPath '{repoPath}' does not resolve to a git repository or worktree (no .git entry found walking up from it). Double-check the path - it must be a real directory that is itself inside a git working tree.");
        }

        // 1. The loaded solution's directory, if there is one (the caller's most recent explicit signal of which repo they mean).
        var solutionRoot = _solutionProvider.GetSolutionRoot();
        if (solutionRoot is not null)
        {
            // A loaded solution is authoritative: do not fall through to the base or working directory.
            return FindRepositoryRoot(solutionRoot)
                ?? throw new GitFailedException(GitErrorCodes.RootNotFound, $"The loaded solution's directory ('{solutionRoot}') is not inside a git repository, so there is nothing for Git to operate on. Git does not fall back to the server's own repository when a solution is loaded. Pass repoPath (status/log/diff/show) to inspect another repository."); // hint-ok: names the Git tool's own repoPath parameter, not a call to another tool
        }

        // 2. Walk up from the server's base directory (the server runs from a bin/ folder inside the repo it operates on),
        // 3. then from the current working directory (binaries deployed outside the repo but launched from inside it).
        foreach (var startDirectory in _fallbackDirectories())
        {
            var found = FindRepositoryRoot(startDirectory);
            if (found is not null)
                return found;
        }

        throw new GitFailedException(GitErrorCodes.RootNotFound, "No git repository found. Searched upward from the server's base directory and working directory without finding a .git entry, and no solution is loaded to search from either.")
        {
            Facts = [new GitHint(GitHintKey.RepositoryNotFound)],
        };
    }

    /// <summary>
    /// Walks up from <paramref name="startDirectory"/> looking for a <c>.git</c> entry. Accepts a
    /// <c>.git</c> <b>file</b> as well as a directory: linked worktrees and submodules use a
    /// <c>.git</c> file holding a gitdir pointer, and a directory-only check silently walks past
    /// them into the parent repository -> which is exactly how a PlanStepRunner harness clone would
    /// end up having git operations aimed at the wrong repo.
    /// </summary>
    private static string? FindRepositoryRoot(string? startDirectory)
    {
        if (string.IsNullOrWhiteSpace(startDirectory))
            return null;

        string? dir;
        try
        {
            dir = Path.GetFullPath(startDirectory);
        }
        catch (Exception)
        {
            // A malformed or over-long path is not something the caller can act on -> treat it as
            // "nothing found here" so the next candidate directory still gets tried.
            return null;
        }

        while (!string.IsNullOrEmpty(dir))
        {
            var gitEntry = Path.Combine(dir, ".git");
            if (Directory.Exists(gitEntry) || File.Exists(gitEntry))
                return dir;

            var parent = Path.GetDirectoryName(dir);
            if (parent == dir)
                break;
            dir = parent;
        }

        return null;
    }
}
