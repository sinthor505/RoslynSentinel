using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;
using static RoslynSentinel.Tests.Ratchets.TestSourceScan;

namespace RoslynSentinel.Tests.Ratchets;

// Ratchet for the success condition of the service-test move (Decision Q5, Q10). A test file outside the Tests.Services.*
// projects is flagged when one of its methods is a test, it names a class declared in a RoslynSentinel.Services.* project,
// and it names no tool class. Such a file is a service test and moves to Tests.Services.Basic (Tests.Services.Advanced when the
// class is in Services.Advanced or Services.SubAgent). A file that stays outside is listed with a reason in
// docs/known-service-tests-outside-services.txt; that baseline is hand-kept and may only shrink.
[TestFixture]
[Category("Ratchet")]
[Category("ServiceTestPlacementRatchet")]
public class ServiceTestPlacementRatchetTests
{
    private const string BaselineRelativePath = "docs/known-service-tests-outside-services.txt";
    private const string ServicesProjectGlob = "RoslynSentinel.Services.*";
    private static readonly string[] AdvancedServiceProjects = { "RoslynSentinel.Services.Advanced", "RoslynSentinel.Services.SubAgent" };
    private const string TestProjectGlob = "RoslynSentinel.Tests*";
    private const string ServiceTestsPrefix = "RoslynSentinel.Tests.Services.";
    private const string SupportPrefix = "RoslynSentinel.Tests.Support.";
    private const string BasicServiceTestProject = "RoslynSentinel.Tests.Services.Basic";
    private const string AdvancedServiceTestProject = "RoslynSentinel.Tests.Services.Advanced";

    private static readonly string[] ExemptProjects =
    {
        "RoslynSentinel.Tests.Git",
        "RoslynSentinel.Tests.Git.ProcessState",
        "RoslynSentinel.Tests.Tools.Basic.BuildRunTest",
        "RoslynSentinel.Tests.Ratchets",
    };

    private static readonly string[] TestMethodAttributes = { "Test", "TestCase", "TestCaseSource" };

    [Test]
    public void TestsOutsideServiceProjects_AreNotServiceOnly()
    {
        var repo = RepoRootLocator.Find(AppContext.BaseDirectory);
        var serviceClasses = ServiceClasses(repo);
        Assert.That(serviceClasses, Is.Not.Empty, "The scan saw no classes under RoslynSentinel.Services.*; the ratchet would pass vacuously.");

        var toolNames = ToolClassNames(repo);
        var baseline = ParseBaseline(File.ReadAllLines(Path.Combine(repo, BaselineRelativePath)));
        Assert.That(baseline.Errors, Is.Empty, string.Join(Environment.NewLine, baseline.Errors));

        var problems = new List<string>();
        var flagged = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in EnumerateOutsideServiceFiles(repo))
        {
            var matches = ServiceOffenderMatches(ParseFile(file), serviceClasses, toolNames);
            if (matches.Count == 0)
            {
                continue;
            }

            var relative = RelativePath(repo, file);
            flagged.Add(relative);
            if (!baseline.Entries.ContainsKey(relative))
            {
                problems.Add(OffenderMessage(relative, matches, serviceClasses));
            }
        }

        Assert.That(problems, Is.Empty, string.Join(Environment.NewLine, problems));

        var stale = baseline.Entries.Keys.Where(key => !flagged.Contains(key)).OrderBy(key => key, StringComparer.Ordinal).ToList();
        if (stale.Count > 0)
        {
            Assert.Warn($"remove stale line(s) {string.Join("; ", stale)} from {BaselineRelativePath}: those files are no longer flagged.");
        }
    }

    [Test]
    public void Detector_FlagsServiceClassWithoutToolClass()
    {
        const string source = """
            using NUnit.Framework;

            [TestFixture]
            public class SyntheticServiceTests
            {
                [Test]
                public void Runs()
                {
                    var service = new WidgetService();
                }
            }
            """;

        var offenders = ServiceOffenderMatches(CSharpSyntaxTree.ParseText(source).GetRoot(), SyntheticServices(), NoTools());

        Assert.That(offenders, Has.Count.EqualTo(1));
        Assert.That(offenders[0], Is.EqualTo("WidgetService"));
    }

    [Test]
    public void Detector_IgnoresFileNamingAToolClass()
    {
        const string source = """
            using NUnit.Framework;

            [TestFixture]
            public class SyntheticServiceTests
            {
                [Test]
                public void Runs()
                {
                    var service = new WidgetService();
                    var tools = new CoreRefactoringTools();
                }
            }
            """;

        var offenders = ServiceOffenderMatches(CSharpSyntaxTree.ParseText(source).GetRoot(), SyntheticServices(), SyntheticTools());

        Assert.That(offenders, Is.Empty);
    }

    [Test]
    public void Detector_IgnoresRecordStringAndComment()
    {
        const string source = """
            using NUnit.Framework;

            [TestFixture]
            public class SyntheticRecordTests
            {
                private sealed record WidgetResult(string Value);

                // WidgetService is named only in this comment.
                [Test]
                public void Runs()
                {
                    var label = "WidgetService";
                }
            }
            """;

        var offenders = ServiceOffenderMatches(CSharpSyntaxTree.ParseText(source).GetRoot(), SyntheticServices(), NoTools());

        Assert.That(offenders, Is.Empty);
    }

    [Test]
    public void Detector_IgnoresEnumInterfaceAndException()
    {
        const string declarations = """
            public enum WidgetKind { Small }
            public interface IWidgetService { }
            public class WidgetException : System.Exception { }
            """;
        const string source = """
            using NUnit.Framework;

            [TestFixture]
            public class SyntheticEnumTests
            {
                [Test]
                public void Runs()
                {
                    var kind = WidgetKind.Small;
                    var service = typeof(IWidgetService);
                    var error = new WidgetException();
                }
            }
            """;

        var declared = DeclaredServiceClasses(CSharpSyntaxTree.ParseText(declarations).GetRoot(), "RoslynSentinel.Services.Synthetic").ToList();
        Assert.That(declared, Is.Empty);

        var offenders = ServiceOffenderMatches(CSharpSyntaxTree.ParseText(source).GetRoot(), declared.ToDictionary(entry => entry.Name, entry => entry.Project), NoTools());

        Assert.That(offenders, Is.Empty);
    }

    [Test]
    public void Baseline_LineWithoutReason_IsRejected()
    {
        var baseline = ParseBaseline(new[] { "RoslynSentinel.Tests.Harness/WorktreeTeardownTests.cs" });

        Assert.That(baseline.Errors, Has.Count.EqualTo(1));
        Assert.That(baseline.Entries, Is.Empty);
    }

    // Service classes by project: class declarations only, so records, enums and interfaces are not service classes, and neither is an
    // *Exception (Decision Q10). Services.* is scanned here; the shared TestSourceScan scan covers only tool projects.
    private static Dictionary<string, string> ServiceClasses(string repo)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var projectDir in Directory.EnumerateDirectories(repo, ServicesProjectGlob).OrderBy(dir => dir, StringComparer.Ordinal))
        {
            if (!Directory.EnumerateFiles(projectDir, "*.csproj").Any())
            {
                continue;
            }

            var project = Path.GetFileName(projectDir);
            foreach (var file in EnumerateCsFiles(repo, projectDir))
            {
                foreach (var (name, declaringProject) in DeclaredServiceClasses(ParseFile(file), project))
                {
                    result.TryAdd(name, declaringProject);
                }
            }
        }

        return result;
    }

    private static IEnumerable<(string Name, string Project)> DeclaredServiceClasses(SyntaxNode root, string project) =>
        root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Select(declaration => declaration.Identifier.ValueText)
            .Where(name => !name.EndsWith("Exception", StringComparison.Ordinal))
            .Select(name => (name, project));

    private static HashSet<string> ToolClassNames(string repo) =>
        ScanProductionClasses(repo).Where(scan => scan.ToolType).Select(scan => scan.Name)
            .Concat(TestSideToolNames)
            .ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<string> EnumerateOutsideServiceFiles(string repo)
    {
        foreach (var projectDir in Directory.EnumerateDirectories(repo, TestProjectGlob).OrderBy(dir => dir, StringComparer.Ordinal))
        {
            var project = Path.GetFileName(projectDir);
            if (!Directory.EnumerateFiles(projectDir, "*.csproj").Any() || IsExempt(project))
            {
                continue;
            }

            foreach (var file in EnumerateCsFiles(repo, projectDir))
            {
                yield return file;
            }
        }
    }

    private static bool IsExempt(string project) =>
        project.StartsWith(ServiceTestsPrefix, StringComparison.Ordinal)
        || project.StartsWith(SupportPrefix, StringComparison.Ordinal)
        || ExemptProjects.Contains(project);

    // The matched service class names, or none when the file holds no test or names a tool class.
    private static IReadOnlyList<string> ServiceOffenderMatches(SyntaxNode root, IReadOnlyDictionary<string, string> serviceClasses, HashSet<string> toolNames)
    {
        if (!HoldsTest(root))
        {
            return Array.Empty<string>();
        }

        var identifiers = IdentifierNames(root);
        if (identifiers.Overlaps(toolNames))
        {
            return Array.Empty<string>();
        }

        return identifiers.Where(name => serviceClasses.ContainsKey(name)).OrderBy(name => name, StringComparer.Ordinal).ToList();
    }

    private static bool HoldsTest(SyntaxNode root) =>
        root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Any(method => AttributeNames(method.AttributeLists).Any(name => TestMethodAttributes.Contains(name)));

    private static HashSet<string> IdentifierNames(SyntaxNode root) =>
        root.DescendantTokens()
            .Where(token => token.IsKind(SyntaxKind.IdentifierToken))
            .Select(token => token.ValueText)
            .ToHashSet(StringComparer.Ordinal);

    private static string OffenderMessage(string relative, IReadOnlyList<string> matches, IReadOnlyDictionary<string, string> serviceClasses)
    {
        var advanced = matches.Any(name => AdvancedServiceProjects.Contains(serviceClasses[name]));
        var destination = advanced ? AdvancedServiceTestProject : BasicServiceTestProject;
        return $"{relative} names service class {string.Join(", ", matches)} and no tool class, so it is a service test. "
            + $"One-call move: MoveFile(reason: \"move service test to {destination}\", moves: [{{ sourcePath: \"{relative}\", destinationPath: \"{destination}/{Path.GetFileName(relative)}\" }}], "
            + "namespaceHandling: \"update\"). "
            + $"If the file is not a service test, add this line to {BaselineRelativePath}: {relative} | <reason>";
    }

    // One line per file: <repo path> | <reason>. A line without a reason is an error.
    private static (Dictionary<string, string> Entries, List<string> Errors) ParseBaseline(IEnumerable<string> rawLines)
    {
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        var errors = new List<string>();
        foreach (var raw in rawLines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var split = line.IndexOf(" | ", StringComparison.Ordinal);
            if (split <= 0 || string.IsNullOrWhiteSpace(line[(split + 3)..]))
            {
                errors.Add($"baseline line has no reason (expected '<repo path> | <reason>'): {line}");
                continue;
            }

            entries[line[..split].Trim()] = line[(split + 3)..].Trim();
        }

        return (entries, errors);
    }

    private static string RelativePath(string repo, string file) => Path.GetRelativePath(repo, file).Replace('\\', '/');

    private static Dictionary<string, string> SyntheticServices() => new(StringComparer.Ordinal)
    {
        ["WidgetService"] = "RoslynSentinel.Services.Synthetic",
    };

    private static HashSet<string> SyntheticTools() => new(StringComparer.Ordinal) { "CoreRefactoringTools" };

    private static HashSet<string> NoTools() => new(StringComparer.Ordinal);
}
