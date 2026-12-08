using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using NUnit.Framework;

using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Engines.Basic;

// Ratchet for the test projects (plan_live_model_test_project.md, Step 9):
// 1. a declared namespace is the project folder name or starts with it plus '.';
// 2. a test marked as needing a loaded model lives in a *.Live project.
// Files with no namespace declaration (LeakDetectorSetUp covers its whole assembly) are not checked. The scan is
// syntactic, so namespace lines inside test source strings do not count.
[TestFixture]
[Category("Ratchet")]
public class TestNamespaceRatchetTests
{
    private const string TestFolderPattern = "RoslynSentinel.Tests*";
    private const string LiveSuffix = ".Live";

    // Not in the solution.
    private const string DetachedProject = "RoslynSentinel.Tests.Integration";

    // [SetUpFixture]s that must sit in RoslynSentinel.Tests to cover every namespace of their assembly.
    private static readonly string[] ExemptFiles =
    {
        "RoslynSentinel.Tests.Harness/HarnessAssemblySetUp.cs",
        "RoslynSentinel.Tests.ModelEval/ModelEvalRootSetUp.cs",
    };

    [Test]
    public void TestFiles_DeclareTheirProjectNamespace()
    {
        var offenders = TestFiles()
            .Where(file => !ExemptFiles.Contains(file.Path, StringComparer.Ordinal))
            .SelectMany(file => NamespaceOffenders(file.Path, file.Source))
            .ToList();

        Assert.That(offenders, Is.Empty,
            "A test file's namespace must be its project name, or start with it plus '.':\n" + string.Join("\n", offenders));
    }

    [Test]
    public void LiveModelTests_OnlyInLiveProjects()
    {
        var offenders = TestFiles()
            .Where(file => !ProjectOf(file.Path).EndsWith(LiveSuffix, StringComparison.Ordinal))
            .Where(file => MarksALiveModelTest(file.Source))
            .Select(file => file.Path)
            .ToList();

        Assert.That(offenders, Is.Empty,
            "A test that needs a loaded model belongs in a *.Live project:\n" + string.Join("\n", offenders));
    }

    [Test]
    public void Scan_ReportsAWrongNamespace_AndIgnoresStringLiterals()
    {
        var wrong = NamespaceOffenders("RoslynSentinel.Tests.Harness/A.cs", "namespace RoslynSentinel.Tests.ModelEval;");
        var inString = NamespaceOffenders(
            "RoslynSentinel.Tests.Harness/A.cs",
            "namespace RoslynSentinel.Tests.Harness; class A { string s = \"namespace Other;\"; }");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(wrong, Has.Count.EqualTo(1));
            Assert.That(inString, Is.Empty);
        }
    }

    private static List<string> NamespaceOffenders(string relativePath, string source)
    {
        var project = ProjectOf(relativePath);
        return CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot().Members
            .OfType<BaseNamespaceDeclarationSyntax>()
            .Select(declaration => declaration.Name.ToString())
            .Where(name => name != project && !name.StartsWith(project + ".", StringComparison.Ordinal))
            .Select(name => relativePath + " declares " + name)
            .ToList();
    }

    private static bool MarksALiveModelTest(string source) =>
        CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes()
            .OfType<AttributeSyntax>()
            .Where(attribute => attribute.Name.ToString() == "Explicit")
            .SelectMany(attribute => attribute.DescendantNodes().OfType<LiteralExpressionSyntax>())
            .Select(literal => literal.Token.ValueText)
            .Any(text => text.StartsWith("Requires loaded model", StringComparison.Ordinal)
                || text.StartsWith("Requires a loaded model", StringComparison.Ordinal));

    private static string ProjectOf(string relativePath) => relativePath.Split('/')[0];

    // Repo-relative forward-slash path and text of every .cs file in a test project folder.
    private static IEnumerable<(string Path, string Source)> TestFiles()
    {
        var root = RepoRootLocator.Find(AppContext.BaseDirectory);
        foreach (var folder in Directory.EnumerateDirectories(root, TestFolderPattern))
        {
            if (Path.GetFileName(folder) == DetachedProject)
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            {
                var relativePath = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (relativePath.Split('/').Any(segment => segment is "bin" or "obj" or "Worktree"))
                {
                    continue;
                }

                yield return (relativePath, File.ReadAllText(file));
            }
        }
    }
}
