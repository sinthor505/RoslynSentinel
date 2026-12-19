using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace RoslynSentinel.Tests.Ratchets;

// The walk-and-parse step shared by the source ratchets. Each ratchet keeps its own project predicate: they differ on purpose.
internal static class RepoSourceScan
{
    // Parses every .cs file of the repo's top-level project directories the predicate accepts (by directory name), skipping
    // bin, obj and Worktree folders. Returned in relative-path order for stable messages.
    public static List<(string RelativePath, SyntaxNode Root)> ParseSources(string repoRoot, Func<string, bool> includeProject, bool includeServerControl = false)
    {
        var result = new List<(string RelativePath, SyntaxNode Root)>();
        var directories = Directory.GetDirectories(repoRoot).Where(directory => includeProject(Path.GetFileName(directory))).ToList();
        var serverControl = Path.Combine(repoRoot, ServerControlFolder);
        if (includeServerControl && Directory.Exists(serverControl))
        {
            directories.Add(serverControl);
        }

        foreach (var projectDir in directories)
        {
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

    // Server-control tool classes live in the server project but are tool code, so the tool-layer ratchets also scan this folder.
    public const string ServerControlFolder = "RoslynSentinel.Server.Advanced/ServerControl";
}
