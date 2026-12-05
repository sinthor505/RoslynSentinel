using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace RoslynSentinel.Tests.Engines.Basic;

// Shared source-scan helper for ratchet tests: enumerates project .cs files, parses them and reads attribute names.
internal static class TestSourceScan
{
    internal static IEnumerable<string> EnumerateCsFiles(string repo, string projectDir)
    {
        if (!Directory.Exists(projectDir))
        {
            throw new DirectoryNotFoundException("Expected project folder is missing: " + projectDir);
        }

        foreach (var file in Directory.EnumerateFiles(projectDir, "*.cs", SearchOption.AllDirectories))
        {
            var segments = Path.GetRelativePath(repo, file).Split('\\', '/');
            if (segments.Any(segment => segment is "bin" or "obj" or "Worktree"))
            {
                continue;
            }

            yield return file;
        }
    }

    internal static SyntaxNode ParseFile(string path) => CSharpSyntaxTree.ParseText(File.ReadAllText(path), path: path).GetRoot();

    internal static IEnumerable<string> AttributeNames(SyntaxList<AttributeListSyntax> lists) =>
        lists.SelectMany(list => list.Attributes).Select(attribute => ShortName(attribute.Name.ToString()));

    internal static string ShortName(string qualifiedName)
    {
        var dot = qualifiedName.LastIndexOf('.');
        return dot < 0 ? qualifiedName : qualifiedName[(dot + 1)..];
    }
}
