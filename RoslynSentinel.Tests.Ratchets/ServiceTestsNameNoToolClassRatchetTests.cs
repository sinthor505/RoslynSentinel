using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;
using static RoslynSentinel.Tests.Ratchets.TestSourceScan;

namespace RoslynSentinel.Tests.Ratchets;

// Ratchet for the Tests.Services.* projects: no identifier token in a .cs file there may name a tool class. The tool-class set
// is scanned from production sources (classes with [McpServerToolType] under RoslynSentinel.Tools.* and RoslynSentinel.Server.Advanced),
// never listed by hand; BatteryToolFactory and TestToolsAdvanced are added by name. String and comment text is not an identifier
// token, so it does not count. The baseline is empty: a file that names a tool class moves back to its tool test project.
[TestFixture]
[Category("Ratchet")]
[Category("ServiceTestsNameNoToolClassRatchet")]
public class ServiceTestsNameNoToolClassRatchetTests
{
    private const string ToolTypeAttribute = "McpServerToolType";
    private const string ToolMethodAttribute = "McpServerTool";
    private const string ToolsProjectPrefix = "RoslynSentinel.Tools.";
    private const string ServerAdvancedProject = "RoslynSentinel.Server.Advanced";
    private const string ServiceTestsPrefix = "RoslynSentinel.Tests.Services.";
    private const string BasicToolTestProject = "RoslynSentinel.Tests.Tools.Basic";
    private const string AdvancedToolTestProject = "RoslynSentinel.Tests.Tools.Advanced";
    private const string BasicProjectMarker = ".Basic";
    private const int MinimumToolClassCount = 37;

    private static readonly string[] TestSideToolNames = { "BatteryToolFactory", "TestToolsAdvanced" };

    [Test]
    public void ServiceTests_NameNoToolClass()
    {
        var repo = RepoRootLocator.Find(AppContext.BaseDirectory);
        var toolHomes = OffenderHomes(repo);
        var files = EnumerateServiceTestFiles(repo).ToList();
        Assert.That(files, Is.Not.Empty, "The scan saw no .cs files under RoslynSentinel.Tests.Services.*; the ratchet would pass vacuously.");

        var problems = new List<string>();
        foreach (var file in files)
        {
            var relative = RelativePath(repo, file);
            foreach (var toolName in NamedToolClasses(ParseFile(file), toolHomes))
            {
                problems.Add(OffenderMessage(relative, toolName, toolHomes[toolName]));
            }
        }

        Assert.That(problems, Is.Empty, string.Join(Environment.NewLine, problems));
    }

    [Test]
    public void ToolClassSet_IsScannedNotListed()
    {
        var repo = RepoRootLocator.Find(AppContext.BaseDirectory);
        var scanned = ScanProductionClasses(repo);
        var toolClasses = scanned.Where(scan => scan.ToolType).Select(scan => scan.Name).ToHashSet(StringComparer.Ordinal);

        Assert.That(toolClasses.Count, Is.GreaterThanOrEqualTo(MinimumToolClassCount), $"the scan found {toolClasses.Count} tool classes; expected at least {MinimumToolClassCount}.");
        Assert.That(toolClasses, Does.Contain("CoreRefactoringTools"));

        var missing = scanned.Where(scan => scan.DeclaresTool && !toolClasses.Contains(scan.Name))
            .Select(scan => scan.Name)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
        Assert.That(missing, Is.Empty, "classes declare [McpServerTool] but lack [McpServerToolType]: " + string.Join(", ", missing));
    }

    [Test]
    public void Detector_FlagsToolNameToken()
    {
        const string source = """
            using NUnit.Framework;

            [TestFixture]
            public class SyntheticServiceTests
            {
                [Test]
                public void Runs()
                {
                    var tools = new CoreRefactoringTools();
                }
            }
            """;

        var offenders = NamedToolClasses(CSharpSyntaxTree.ParseText(source).GetRoot(), SyntheticToolHomes());

        Assert.That(offenders, Has.Count.EqualTo(1));
        Assert.That(offenders[0], Is.EqualTo("CoreRefactoringTools"));
    }

    [Test]
    public void Detector_IgnoresStringAndComment()
    {
        const string source = """
            using NUnit.Framework;

            [TestFixture]
            [Category("CoreRefactoringTools")]
            public class LabelledServiceTests
            {
                // CoreRefactoringTools is named only in this comment.
                [Test]
                public void Runs()
                {
                    var label = "CoreRefactoringTools";
                }
            }
            """;

        var offenders = NamedToolClasses(CSharpSyntaxTree.ParseText(source).GetRoot(), SyntheticToolHomes());

        Assert.That(offenders, Is.Empty);
    }

    private static IReadOnlyList<string> NamedToolClasses(SyntaxNode root, IReadOnlyDictionary<string, ToolHome> toolHomes) =>
        root.DescendantTokens()
            .Where(token => token.IsKind(SyntaxKind.IdentifierToken) && toolHomes.ContainsKey(token.ValueText))
            .Select(token => token.ValueText)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

    private static Dictionary<string, ToolHome> OffenderHomes(string repo)
    {
        var homes = new Dictionary<string, ToolHome>(StringComparer.Ordinal);
        foreach (var scan in ScanProductionClasses(repo).Where(scan => scan.ToolType).OrderBy(scan => scan.Project, StringComparer.Ordinal))
        {
            homes.TryAdd(scan.Name, new ToolHome(scan.Project, DestinationFor(scan.Project)));
        }

        foreach (var name in TestSideToolNames)
        {
            homes.TryAdd(name, new ToolHome("test-side helper", AdvancedToolTestProject));
        }

        return homes;
    }

    private static Dictionary<string, ToolHome> SyntheticToolHomes() => new(StringComparer.Ordinal)
    {
        ["CoreRefactoringTools"] = new ToolHome("RoslynSentinel.Tools.Basic", BasicToolTestProject),
    };

    private static IReadOnlyList<ScannedClass> ScanProductionClasses(string repo)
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

    private static IEnumerable<string> EnumerateServiceTestFiles(string repo)
    {
        foreach (var projectDir in Directory.EnumerateDirectories(repo, ServiceTestsPrefix + "*"))
        {
            if (!Directory.EnumerateFiles(projectDir, "*.csproj").Any())
            {
                continue;
            }

            foreach (var file in EnumerateCsFiles(repo, projectDir))
            {
                yield return file;
            }
        }
    }

    private static string DestinationFor(string project) =>
        project.Contains(BasicProjectMarker, StringComparison.Ordinal) ? BasicToolTestProject : AdvancedToolTestProject;

    private static string OffenderMessage(string relative, string toolName, ToolHome home) =>
        $"{relative} names tool class {toolName} (declared in {home.Declaring}). One-call retry: MoveFile(moves: [{{ sourcePath: \"{relative}\", destinationPath: \"{home.Destination}/{Path.GetFileName(relative)}\" }}], namespaceHandling: \"update\") moves the file back to its tool test project.";

    private static string RelativePath(string repo, string file) => Path.GetRelativePath(repo, file).Replace('\\', '/');

    private sealed record ScannedClass(string Name, string Project, bool ToolType, bool DeclaresTool);

    private readonly record struct ToolHome(string Declaring, string Destination);
}
