using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.NotFound;

namespace RoslynSentinel.Engines.Core.Workspace;

internal static class SolutionPathResolver
{
    // Delegates to FilePathWrapper.NormalizeWirePath -> the same sanitization every other tool's path
    // argument gets via _workspaceManager.ResolveFromWire -> so LoadSolution doesn't drift from that behavior.
    internal static string? SanitizePathArgument(string? path)
    {
        return string.IsNullOrEmpty(path) ? path : FilePathWrapper.NormalizeWirePath(path);
    }

    /// <summary>
    /// Resolves a solution path that may be absolute or relative. Relative paths are checked,
    /// in order, against: the current working directory, <paramref name="baseRepoDirOverride"/>
    /// (if supplied for this call), <paramref name="baseRepoDirectory"/> (the server-wide default set
    /// via --base-repo-dir, if any), and the server's <see cref="AppDomain.CurrentDomain"/> base directory.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="baseRepoDirOverride"/> is supplied but does not exist as a
    /// directory on this host. A caller-supplied override that doesn't exist is treated as a
    /// fabricated/guessed value (e.g. an agent inventing a plausible-looking path instead of
    /// omitting the argument as the tool description recommends for relative paths) rather than
    /// silently discarded -> discarding it would fall through to other candidates and could
    /// resolve to an unintended solution that happens to share the same relative path under a
    /// different base directory, with no error to signal the mismatch.
    /// </exception>
    /// <exception cref="FileNotFoundException">
    /// Thrown when a relative <paramref name="solutionPath"/> does not exist under any of the
    /// candidate directories. Lists every candidate tried so the caller can diagnose a missing
    /// or misconfigured base repo directory.
    /// </exception>
    internal static string ResolveSolutionPath(string solutionPath, string? baseRepoDirOverride, string? baseRepoDirectory)
    {
        solutionPath = SanitizePathArgument(solutionPath) ?? solutionPath;
        baseRepoDirOverride = SanitizePathArgument(baseRepoDirOverride);

        if (string.IsNullOrWhiteSpace(solutionPath) || Path.IsPathRooted(solutionPath))
        {
            return solutionPath;
        }

        if (!string.IsNullOrWhiteSpace(baseRepoDirOverride) && !Directory.Exists(baseRepoDirOverride))
        {
            throw new InvalidArgumentException(
                $"baseRepoDir '{baseRepoDirOverride}' does not exist on this host. Omit baseRepoDir: a relative " +
                "solutionPath then resolves against the server's configured base directory.")
            {
                Facts = [new SolutionSearchHint(SearchDirectory(null, baseRepoDirectory))]
            };
        }

        var candidates = new List<string> { Path.GetFullPath(solutionPath) };

        if (!string.IsNullOrWhiteSpace(baseRepoDirOverride))
        {
            candidates.Add(Path.GetFullPath(Path.Combine(baseRepoDirOverride, solutionPath)));
        }

        if (!string.IsNullOrWhiteSpace(baseRepoDirectory))
        {
            candidates.Add(Path.GetFullPath(Path.Combine(baseRepoDirectory, solutionPath)));
        }

        candidates.Add(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, solutionPath)));

        foreach (var candidate in candidates.Distinct())
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        // The path-sanitization tests split on "Tried: ", so keep quote characters out of everything that follows it.
        throw new NotFoundException(
            $"Could not resolve relative solution path '{solutionPath}'. Tried: {string.Join(", ", candidates.Distinct())}. " +
            "solutionPath may be absolute, or relative to baseRepoDir; --base-repo-dir at server startup sets a default.", missingTargetKind: MissingTargetKinds.File, missingTargetName: solutionPath)
        {
            Facts = [new SolutionSearchHint(SearchDirectory(baseRepoDirOverride, baseRepoDirectory))]
        };
    }

    // The directory a solution search starts from: the first existing base directory, else the current one; null for a drive
    // root, which a solution listing refuses.
    private static string? SearchDirectory(string? baseRepoDirOverride, string? baseRepoDirectory)
    {
        var directory = !string.IsNullOrWhiteSpace(baseRepoDirOverride)
            ? baseRepoDirOverride
            : !string.IsNullOrWhiteSpace(baseRepoDirectory) && Directory.Exists(baseRepoDirectory)
                ? baseRepoDirectory
                : Directory.GetCurrentDirectory();
        var full = Path.GetFullPath(directory);
        return Path.GetDirectoryName(full) is null ? null : full;
    }

    // True when both paths name the same solution file: full paths (separators and relative segments normalised) compared with the repo's
    // path comparison (case-insensitive), not ordinal string equality. A path that cannot be normalised is compared as given.
    internal static bool IsSameSolutionFile(string left, string right)
    {
        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), PathComparison.Comparison);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return string.Equals(left, right, PathComparison.Comparison);
        }
    }
}
