using System.Security;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>Finds solution files to offer when no solution is loaded.</summary>
public static class SolutionCandidateFinder
{
    private const int MaxCandidates = 3;
    private const int MaxDepth = 2;

    /// <summary>
    /// Returns at most three candidates: <paramref name="lastRequestedPath"/> when it still exists, then the .sln and .slnx files of the
    /// search directory and two levels below it, shallowest first, skipping bin, obj and hidden folders. The search directory is
    /// <paramref name="baseRepoDirectory"/> when it exists, else <paramref name="currentDirectory"/>. A drive root is never searched.
    /// Directories that cannot be read are skipped.
    /// </summary>
    /// <param name="lastRequestedPath">The solution path most recently requested for load, or null.</param>
    /// <param name="baseRepoDirectory">The server's base repository directory, or null.</param>
    /// <param name="currentDirectory">The directory to search when there is no usable base repository directory.</param>
    public static SolutionCandidates Find(string? lastRequestedPath, string? baseRepoDirectory, string currentDirectory)
    {
        var paths = new List<string>(MaxCandidates);
        if (!string.IsNullOrWhiteSpace(lastRequestedPath) && File.Exists(lastRequestedPath))
        {
            paths.Add(Path.GetFullPath(lastRequestedPath));
        }

        var start = !string.IsNullOrWhiteSpace(baseRepoDirectory) && Directory.Exists(baseRepoDirectory) ? baseRepoDirectory : currentDirectory;
        if (string.IsNullOrWhiteSpace(start) || !Directory.Exists(start))
        {
            return new SolutionCandidates(null, paths);
        }

        var searchDirectory = Path.GetFullPath(start);
        if (IsDriveRoot(searchDirectory))
        {
            return new SolutionCandidates(null, paths);
        }

        List<string> level = [searchDirectory];
        for (var depth = 0; depth <= MaxDepth && level.Count > 0 && paths.Count < MaxCandidates; depth++)
        {
            var next = new List<string>();
            foreach (var directory in level)
            {
                AddSolutions(directory, paths);
                if (depth < MaxDepth)
                {
                    AddSubdirectories(directory, next);
                }
            }

            level = next;
        }

        return new SolutionCandidates(searchDirectory, paths);
    }

    private static bool IsDriveRoot(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath);
        return root is not null && string.Equals(Path.TrimEndingDirectorySeparator(fullPath), Path.TrimEndingDirectorySeparator(root), PathComparison.Comparison);
    }

    private static void AddSolutions(string directory, List<string> paths)
    {
        try
        {
            var found = Directory.EnumerateFiles(directory)
                .Where(file => Path.GetExtension(file).Equals(".sln", StringComparison.OrdinalIgnoreCase)
                    || Path.GetExtension(file).Equals(".slnx", StringComparison.OrdinalIgnoreCase))
                .Order(PathComparison.Comparer)
                .ToList();
            foreach (var file in found)
            {
                if (paths.Count >= MaxCandidates)
                {
                    return;
                }

                if (!paths.Contains(file, PathComparison.Comparer))
                {
                    paths.Add(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            // An unreadable directory offers no candidates.
        }
    }

    private static void AddSubdirectories(string directory, List<string> next)
    {
        try
        {
            next.AddRange(new DirectoryInfo(directory).EnumerateDirectories()
                .Where(child => !IsSkipped(child))
                .Select(child => child.FullName)
                .Order(PathComparison.Comparer));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            // An unreadable directory is not descended into.
        }
    }

    private static bool IsSkipped(DirectoryInfo directory) =>
        directory.Name.Equals("bin", StringComparison.OrdinalIgnoreCase)
        || directory.Name.Equals("obj", StringComparison.OrdinalIgnoreCase)
        || directory.Name.StartsWith('.')
        || (directory.Attributes & FileAttributes.Hidden) != 0;
}
