using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace RoslynSentinel.Tests.Engines.Basic;

// The walk-and-parse step shared by the source ratchets. Each ratchet keeps its own project predicate: they differ on purpose.
internal static class RepoSourceScan
{
    // Parses every .cs file of the repo's top-level project directories the predicate accepts (by directory name), skipping
    // bin, obj and Worktree folders. Returned in relative-path order for stable messages.
    public static List<(string RelativePath, SyntaxNode Root)> ParseSources(string repoRoot, Func<string, bool> includeProject)
    {
        var result = new List<(string RelativePath, SyntaxNode Root)>();
        foreach (var projectDir in Directory.GetDirectories(repoRoot))
        {
            if (!includeProject(Path.GetFileName(projectDir)))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(projectDir, "*.cs", SearchOption.AllDirectories))
            {
                var relativePath = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
                if (relativePath.Split('/').Any(segment => segment is "bin" or "obj" or "Worktree"))
                {
                    continue;
                }

                var root = CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: file).GetRoot();
                result.Add((relativePath, root));
            }
        }

        result.Sort((left, right) => string.CompareOrdinal(left.RelativePath, right.RelativePath));
        return result;
    }
}
