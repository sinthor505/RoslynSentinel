using System.Text.RegularExpressions;

namespace RoslynSentinel.Tests.Engines.Basic;

// Shared scan for the namespace ratchets (plan_engines_basic_namespace_grouping.md, Step 1).
internal static class NamespaceDeclarationScan
{
    private static readonly Regex NamespaceDeclaration = new(@"^\s*namespace\s+([A-Za-z_][\w.]*)\s*[;{]", RegexOptions.Multiline);

    // Repo-relative forward-slash path of every .cs file under repoRoot/projectFolder (bin, obj and Worktree excluded) that declares
    // a namespace, mapped to its first declaration.
    internal static Dictionary<string, string> ByFile(string repoRoot, string projectFolder)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(repoRoot, projectFolder), "*.cs", SearchOption.AllDirectories))
        {
            var relativePath = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
            if (IsExcludedPath(relativePath))
            {
                continue;
            }

            var match = NamespaceDeclaration.Match(File.ReadAllText(file));
            if (match.Success)
            {
                result[relativePath] = match.Groups[1].Value;
            }
        }

        return result;
    }

    private static bool IsExcludedPath(string relativePath) =>
        relativePath.Replace('\\', '/').Split('/').Any(segment => segment is "bin" or "obj" or "Worktree");
}
