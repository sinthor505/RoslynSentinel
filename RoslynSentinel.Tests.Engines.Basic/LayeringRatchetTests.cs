using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Tests.Engines.Basic;

// Layering ratchet for the Services layer (plan_namespace_first_pilot_hint_machinery.md, Step 9). The Services layer has its own projects
// (RoslynSentinel.Services.Core and Services.Basic, since Phase 4.1), but most RoslynSentinel.Services.* types still live in Common until
// Phases 5 and 6. Production code below the Services layer (Common, Git and Engines.*) must not use a Services namespace unless its path
// is listed in docs/known-services-namespace-users.txt.
// The scan is syntactic and per file: a file is a user when one of its usings or qualified names starts with the prefix.
// Known limit: a name qualified from a parent namespace (Services.Core.X inside namespace RoslynSentinel.*) is invisible, and so is an
// expression-level member access chain (RoslynSentinel.Services.X.Member()), because that is not a qualified name node.
// There is no update env var and no WriteBaseline: a new env var needs a declaration, and the baseline is edited by hand.
// A stale entry fails the test (unlike TestPlacementRatchetTests, which only warns), so the list cannot drift.
// Growth rule: a new below-layer user fails ServicesNamespaceUsers_BelowTheServicesLayer_AreInTheBaseline until its path is added to
// docs/known-services-namespace-users.txt, or its code moves to the Services layer.
// Excluded: test projects, and bin, obj and Worktree folders.
[TestFixture]
[Category("LayeringRatchet")]
[Category("Ratchet")]
public class LayeringRatchetTests
{
    internal const string ServicesLayerNamespacePrefix = "RoslynSentinel.Services.";
    internal const string HintsNamespace = "RoslynSentinel.Services.Core.Hints";
    internal const string LayerNamespace = "RoslynSentinel.Services.Core";

    private const string BaselineRelativePath = "docs/known-services-namespace-users.txt";

    [Test]
    public void ServicesNamespaceUsers_BelowTheServicesLayer_AreInTheBaseline()
    {
        var scanned = ScanServicesUsers();
        Assert.That(scanned, Is.Not.Empty, "The scan found no production .cs files; the repo root lookup is broken.");

        var baseline = LoadBaseline();
        var offenders = scanned.Where(path => !baseline.Contains(path)).Order(StringComparer.Ordinal).ToList();

        Assert.That(offenders, Is.Empty,
            "Below-layer code uses RoslynSentinel.Services.*, and these files are not in the baseline " + BaselineRelativePath + ". "
            + "Alternative: move the code to the Services layer (preferred). If it must stay below the layer, add its repo-relative path to the baseline file."
            + Environment.NewLine + string.Join(Environment.NewLine, offenders.Select(path => "  " + path)));
    }

    [Test]
    public void Baseline_OnlyShrinks_EveryEntryStillUsesAServicesNamespace()
    {
        var scanned = ScanServicesUsers();
        Assert.That(scanned, Is.Not.Empty, "The scan found no production .cs files; the repo root lookup is broken.");

        var stale = LoadBaseline().Where(path => !scanned.Contains(path)).Order(StringComparer.Ordinal).ToList();
        Assert.That(stale, Is.Empty,
            "Stale baseline entries in " + BaselineRelativePath + ": these files no longer use RoslynSentinel.Services.*. "
            + "Remove their lines so the list only shrinks:"
            + Environment.NewLine + string.Join(Environment.NewLine, stale.Select(path => "  " + path)));
    }

    [Test]
    public void Scanner_FlagsUsingsAndQualifiedNames_IgnoresCommentsAndStrings()
    {
        var plainUsing = """
            using RoslynSentinel.Services.Core.Hints;

            namespace RoslynSentinel.Engines.Basic;

            public class Consumer
            {
            }
            """;
        var staticUsing = """
            using static RoslynSentinel.Services.Core.ToolErrorMapper;

            namespace RoslynSentinel.Engines.Basic;

            public class Consumer
            {
            }
            """;
        var aliasUsing = """
            using Hints = RoslynSentinel.Services.Core.Hints;

            namespace RoslynSentinel.Engines.Basic;

            public class Consumer
            {
            }
            """;
        var qualifiedName = """
            namespace RoslynSentinel.Engines.Basic;

            public class Consumer
            {
                private RoslynSentinel.Services.Core.Hints.ToolCallHint? _hint;
            }
            """;
        var comment = """
            namespace RoslynSentinel.Engines.Basic;

            // using RoslynSentinel.Services.Core.Hints;
            /* RoslynSentinel.Services.Core.Hints.ToolCallHint */
            public class Consumer
            {
            }
            """;
        var stringLiteral = """
            namespace RoslynSentinel.Engines.Basic;

            public class Consumer
            {
                private const string Name = "RoslynSentinel.Services.Core.Hints.ToolCallHint";
            }
            """;
        var commonUsing = """
            using RoslynSentinel.Common;

            namespace RoslynSentinel.Engines.Basic;

            public class Consumer
            {
            }
            """;
        var ownNamespaceUsing = """
            using RoslynSentinel.Services.Core.Hints;

            namespace RoslynSentinel.Services.Core.Hints;

            public class Sibling
            {
            }
            """;
        var namespaceDeclarationOnly = """
            namespace RoslynSentinel.Services.Core.Hints;

            public class Owner
            {
            }
            """;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(CountServicesUses(plainUsing), Is.EqualTo(1), "flagged: plain using");
            Assert.That(CountServicesUses(staticUsing), Is.EqualTo(1), "flagged: static using");
            Assert.That(CountServicesUses(aliasUsing), Is.EqualTo(1), "flagged: alias using target");
            Assert.That(CountServicesUses(qualifiedName), Is.EqualTo(1), "flagged: qualified name outside a namespace declaration");
            Assert.That(CountServicesUses(comment), Is.EqualTo(0), "ignored: comment");
            Assert.That(CountServicesUses(stringLiteral), Is.EqualTo(0), "ignored: string literal");
            Assert.That(CountServicesUses(commonUsing), Is.EqualTo(0), "ignored: RoslynSentinel.Common using");
            Assert.That(CountServicesUses(ownNamespaceUsing), Is.EqualTo(0), "ignored: using equal to the file's own declared namespace");
            Assert.That(CountServicesUses(namespaceDeclarationOnly), Is.EqualTo(0), "ignored: namespace declaration name");
        }
    }

    [Test]
    public void ServicesNamespaces_AreNeverAGlobalUsing()
    {
        var repo = RepoRoot();
        var files = Directory.EnumerateFiles(repo, "*.csproj", SearchOption.AllDirectories)
            .Where(file => !IsExcludedPath(Path.GetRelativePath(repo, file)))
            .ToList();
        Assert.That(files, Is.Not.Empty, "The scan found no .csproj files; the repo root lookup is broken.");
        foreach (var name in new[] { "Directory.Build.props", "Directory.Build.targets" })
        {
            var path = Path.Combine(repo, name);
            if (File.Exists(path))
            {
                files.Add(path);
            }
        }

        var violations = new List<string>();
        foreach (var file in files)
        {
            var relativePath = Path.GetRelativePath(repo, file).Replace('\\', '/');
            var document = XDocument.Parse(File.ReadAllText(file));
            foreach (var element in document.Descendants().Where(element => element.Name.LocalName == "Using"))
            {
                var include = element.Attribute("Include")?.Value ?? string.Empty;
                foreach (var token in include.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    if (token.StartsWith(ServicesLayerNamespacePrefix, StringComparison.Ordinal))
                    {
                        violations.Add("  " + relativePath + ": <Using Include=\"" + token + "\" />");
                    }
                }
            }
        }

        Assert.That(violations, Is.Empty,
            "Services namespaces must not be global usings (MSBuild <Using Include>). Add the using to the files that need it instead:"
            + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    [Test]
    public void CommonProject_ReferencesNoMsBuildPackages()
    {
        // The MSBuild packages belong to RoslynSentinel.Engines.Core.Workspace, which holds the workspace manager.
        var msBuildPackages = new[]
        {
            "Microsoft.Build.Framework",
            "Microsoft.Build.Locator",
            "Microsoft.NET.StringTools",
            "Microsoft.CodeAnalysis.Workspaces.MSBuild",
        };
        var document = XDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "RoslynSentinel.Common", "RoslynSentinel.Common.csproj")));
        var references = document.Descendants()
            .Where(element => element.Name.LocalName == "PackageReference")
            .Select(element => element.Attribute("Include")?.Value ?? string.Empty)
            .ToList();
        Assert.That(references, Is.Not.Empty, "The scan found no PackageReference in Common.csproj; the lookup is broken.");

        var violations = references.Intersect(msBuildPackages, StringComparer.OrdinalIgnoreCase).ToList();
        Assert.That(violations, Is.Empty,
            "RoslynSentinel.Common must not reference the MSBuild packages; they belong to RoslynSentinel.Engines.Core.Workspace: "
            + string.Join(", ", violations));
    }

    [Test]
    public void PilotTypes_LiveInServicesCoreNamespaces()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(typeof(ToolCallHint).Namespace, Is.EqualTo(HintsNamespace), "ToolCallHint");
            Assert.That(typeof(ToolSignatureCatalog).Namespace, Is.EqualTo(HintsNamespace), "ToolSignatureCatalog");
            Assert.That(typeof(ToolParameterSpec).Namespace, Is.EqualTo(HintsNamespace), "ToolParameterSpec");
            Assert.That(typeof(ToolSignatureCatalogReflection).Namespace, Is.EqualTo(HintsNamespace), "ToolSignatureCatalogReflection");
            Assert.That(typeof(ToolErrorMapper).Namespace, Is.EqualTo(LayerNamespace), "ToolErrorMapper");
            Assert.That(typeof(ToolCallHint).Namespace, Does.StartWith(ServicesLayerNamespacePrefix), "ToolCallHint prefix");
            Assert.That(typeof(ToolSignatureCatalog).Namespace, Does.StartWith(ServicesLayerNamespacePrefix), "ToolSignatureCatalog prefix");
            Assert.That(typeof(ToolParameterSpec).Namespace, Does.StartWith(ServicesLayerNamespacePrefix), "ToolParameterSpec prefix");
            Assert.That(typeof(ToolSignatureCatalogReflection).Namespace, Does.StartWith(ServicesLayerNamespacePrefix), "ToolSignatureCatalogReflection prefix");
            Assert.That(typeof(ToolErrorMapper).Namespace, Does.StartWith(ServicesLayerNamespacePrefix), "ToolErrorMapper prefix");
        }
    }

    // Counts the places in one file's source that use a Services namespace: usings (plain, static, alias target) whose name starts
    // with the prefix and is not the file's own declared namespace, plus outermost qualified names outside a namespace declaration's name.
    private static int CountServicesUses(string sourceText)
    {
        var root = CSharpSyntaxTree.ParseText(sourceText).GetRoot();
        var declared = root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>()
            .Select(declaration => declaration.Name.ToString())
            .ToHashSet(StringComparer.Ordinal);

        var count = 0;
        foreach (var usingDirective in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
        {
            var target = usingDirective.Name?.ToString();
            if (target is not null
                && target.StartsWith(ServicesLayerNamespacePrefix, StringComparison.Ordinal)
                && !declared.Contains(target))
            {
                count++;
            }
        }

        foreach (var name in root.DescendantNodes().OfType<QualifiedNameSyntax>())
        {
            if (name.Parent is QualifiedNameSyntax
                || name.Ancestors().OfType<UsingDirectiveSyntax>().Any()
                || IsInsideNamespaceDeclarationName(name))
            {
                continue;
            }

            if (name.ToString().StartsWith(ServicesLayerNamespacePrefix, StringComparison.Ordinal))
            {
                count++;
            }
        }

        return count;
    }

    private static bool IsInsideNamespaceDeclarationName(SyntaxNode node) =>
        node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Any(declaration => declaration.Name.Span.Contains(node.Span));

    private static string RepoRoot() => RepoRootLocator.Find(AppContext.BaseDirectory);

    private static bool IsExcludedPath(string relativePath) =>
        relativePath.Replace('\\', '/').Split('/').Any(segment => segment is "bin" or "obj" or "Worktree");

    // Common, Git and every Engines.* project (a directory holding a .csproj), as in ErrorPolicyKindRatchetTests.
    private static bool IsScannedProject(string directoryName) =>
        directoryName is "RoslynSentinel.Common" or "RoslynSentinel.Git"
        || directoryName.StartsWith("RoslynSentinel.Engines.", StringComparison.Ordinal);

    // Repo-relative (forward slash) paths of every scanned production file that uses a Services namespace.
    private static HashSet<string> ScanServicesUsers()
    {
        var repo = RepoRoot();
        var users = new HashSet<string>(StringComparer.Ordinal);
        foreach (var projectDir in Directory.GetDirectories(repo))
        {
            if (!IsScannedProject(Path.GetFileName(projectDir))
                || !Directory.EnumerateFiles(projectDir, "*.csproj", SearchOption.TopDirectoryOnly).Any())
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(projectDir, "*.cs", SearchOption.AllDirectories))
            {
                var relativePath = Path.GetRelativePath(repo, file).Replace('\\', '/');
                if (IsExcludedPath(relativePath))
                {
                    continue;
                }

                if (CountServicesUses(File.ReadAllText(file)) > 0)
                {
                    users.Add(relativePath);
                }
            }
        }

        return users;
    }

    // Non-comment lines of the baseline file: one repo-relative path each. A missing file throws (no default baseline).
    private static HashSet<string> LoadBaseline()
    {
        var path = Path.Combine(RepoRoot(), BaselineRelativePath);
        return File.ReadAllLines(path)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToHashSet(StringComparer.Ordinal);
    }
}
