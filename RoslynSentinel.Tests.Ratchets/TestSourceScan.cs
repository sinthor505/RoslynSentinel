using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace RoslynSentinel.Tests.Ratchets;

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

    private const string ToolTypeAttribute = "McpServerToolType";
    private const string ToolMethodAttribute = "McpServerTool";
    private const string ToolsProjectPrefix = "RoslynSentinel.Tools.";
    private const string ServerAdvancedProject = "RoslynSentinel.Server.Advanced";
    internal static readonly string[] TestSideToolNames = { "BatteryToolFactory", "TestToolsAdvanced" };

    internal static IReadOnlyList<ScannedClass> ScanProductionClasses(string repo)
    {
        var result = new List<ScannedClass>();
        foreach (var projectDir in ProductionProjectDirs(repo))
        {
            var project = Path.GetFileName(projectDir);
            foreach (var file in EnumerateCsFiles(repo, projectDir))
            {
                foreach (var declaration in ParseFile(file).DescendantNodes().OfType<ClassDeclarationSyntax>())
                {
                    var isToolType = AttributeNames(declaration.AttributeLists).Contains(ToolTypeAttribute);
                    var declaresTool = declaration.Members.OfType<MethodDeclarationSyntax>()
                        .Any(method => AttributeNames(method.AttributeLists).Contains(ToolMethodAttribute));
                    result.Add(new ScannedClass(declaration.Identifier.ValueText, project, isToolType, declaresTool));
                }
            }
        }

        return result;
    }

    private static IEnumerable<string> ProductionProjectDirs(string repo)
    {
        foreach (var dir in Directory.EnumerateDirectories(repo, ToolsProjectPrefix + "*"))
        {
            if (Directory.EnumerateFiles(dir, "*.csproj").Any())
            {
                yield return dir;
            }
        }

        yield return Path.Combine(repo, ServerAdvancedProject);
    }

    internal sealed record ScannedClass(string Name, string Project, bool ToolType, bool DeclaresTool);
}
