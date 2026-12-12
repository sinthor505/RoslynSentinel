using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Guards the RS0030 ban plumbing of plan_explicit_intent_selection_migration. BannedSymbols.txt must resolve and
/// cover every banned Enumerable overload, RS0030 may only be suppressed with a justification, and every production
/// project must either enforce the ban or be listed in NotYetEnforced.
/// </summary>
[TestFixture]
[Category("Ratchet")]
public class IntentSelectionBanTests
{
    private static readonly string[] BannedMethodNames =
    {
        "First", "FirstOrDefault", "Last", "LastOrDefault", "Single", "SingleOrDefault",
    };

    private static readonly string[] SkippedDirectoryNames =
    {
        "bin", "obj", "Worktree", ".git", ".roslynsentinel", "node_modules",
    };

    private const string EnforceFlagLine = "<EnforceIntentSelection>true</EnforceIntentSelection>";
    private const string AllowedEditorconfigLine = "dotnet_diagnostic.RS0030.severity = error";

    // Shrinks as plan_explicit_intent_selection_migration enables the ban per project; empty after its Step 8, then deleted.
    private static readonly string[] NotYetEnforced =
    {
        "RoslynSentinel.AgentLoop",
        "RoslynSentinel.Common",
        "RoslynSentinel.Engines.Advanced",
        "RoslynSentinel.Engines.Basic",
        "RoslynSentinel.Engines.Core",
        "RoslynSentinel.Engines.RoslynFeatures",
        "RoslynSentinel.Git",
        "RoslynSentinel.Rendering",
        "RoslynSentinel.Server.Advanced",
        "RoslynSentinel.Services.Basic",
        "RoslynSentinel.Services.Core",
        "RoslynSentinel.Tools.Advanced",
        "RoslynSentinel.Tools.Basic",
        "RoslynSentinel.Tools.Core",
        "RoslynSentinel.Tools.Experimental",
        "RoslynSentinel.Utilities.AgentIdentityHook",
        "RoslynSentinel.Utilities.PlanStepRunner",
    };

    [Test]
    public void BannedSymbols_AllIdsResolve()
    {
        var compilation = BuildCompilation();
        var unresolved = new List<string>();
        foreach (var id in ReadBannedIds())
        {
            if (DocumentationCommentId.GetFirstSymbolForDeclarationId(id, compilation) is null)
            {
                unresolved.Add(id);
            }
        }

        Assert.That(unresolved, Is.Empty, "Banned IDs that resolve to no symbol: " + string.Join(" | ", unresolved));
    }

    [Test]
    public void BannedSymbols_CoverEveryEnumerableOverload()
    {
        var compilation = BuildCompilation();
        var enumerable = compilation.GetTypeByMetadataName("System.Linq.Enumerable");
        Assert.That(enumerable, Is.Not.Null, "System.Linq.Enumerable was not found in the trusted platform assemblies");

        var fromEnumerable = new List<string>();
        foreach (var member in enumerable!.GetMembers())
        {
            if (member is IMethodSymbol method && IsBannedOverload(method))
            {
                fromEnumerable.Add(method.GetDocumentationCommentId()!);
            }
        }

        Assert.That(fromEnumerable.Count, Is.GreaterThanOrEqualTo(18),
            "Expected at least 18 banned Enumerable overloads, found " + fromEnumerable.Count + "; the scan must not pass on an empty set");

        var fileIds = ReadBannedIds();
        var fileSet = new HashSet<string>(fileIds, StringComparer.Ordinal);
        var enumerableSet = new HashSet<string>(fromEnumerable, StringComparer.Ordinal);
        var missingFromFile = NotIn(fromEnumerable, fileSet);
        var extraInFile = NotIn(fileIds, enumerableSet);

        Assert.That(missingFromFile, Is.Empty,
            "Enumerable overloads missing from BannedSymbols.txt: " + string.Join(" | ", missingFromFile));
        Assert.That(extraInFile, Is.Empty,
            "BannedSymbols.txt lines with no matching Enumerable overload: " + string.Join(" | ", extraInFile));
    }

    [Test]
    public void BannedSymbols_HasNoDuplicateLines()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var duplicates = new List<string>();
        foreach (var id in ReadBannedIds())
        {
            if (!seen.Add(id))
            {
                duplicates.Add(id);
            }
        }

        Assert.That(duplicates, Is.Empty, "Duplicate banned IDs in BannedSymbols.txt: " + string.Join(" | ", duplicates));
    }

    [Test]
    public void Rs0030_IsOnlySuppressedWithAJustification()
    {
        var violations = new List<string>();
        foreach (var file in ProductionSourceFiles())
        {
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: file);
            AddSuppressionViolations(tree, Relative(file), violations);
        }

        var configFiles = new List<string>();
        CollectFiles(RepoRoot(), IsConfigFile, configFiles);
        foreach (var file in configFiles)
        {
            AddConfigViolations(file, violations);
        }

        Assert.That(violations, Is.Empty,
            "RS0030 must be suppressed only with a non-empty Justification and never via pragma, assembly attribute or config: "
            + string.Join(" | ", violations));
    }

    [Test]
    public void ProductionProjects_AreEnforcingOrListed()
    {
        var root = RepoRoot();
        var production = ProductionProjectNames();
        var problems = new List<string>();
        foreach (var name in production)
        {
            var enforcing = IsEnforcing(Path.Combine(root, name, name + ".csproj"));
            var listed = Array.IndexOf(NotYetEnforced, name) >= 0;
            if (enforcing == listed)
            {
                problems.Add(enforcing
                    ? name + " enforces the ban but is still listed in NotYetEnforced"
                    : name + " neither enforces the ban nor is listed in NotYetEnforced");
            }
        }

        foreach (var listedName in NotYetEnforced)
        {
            if (!production.Contains(listedName))
            {
                problems.Add(listedName + " is listed in NotYetEnforced but is not an existing production project");
            }
        }

        Assert.That(problems, Is.Empty,
            "Production projects out of step with NotYetEnforced: " + string.Join(" | ", problems));
    }

    private static string RepoRoot() => RepoRootLocator.Find(AppContext.BaseDirectory);

    private static List<string> ReadBannedIds()
    {
        var ids = new List<string>();
        foreach (var rawLine in File.ReadAllLines(Path.Combine(RepoRoot(), "BannedSymbols.txt")))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            var semicolon = line.IndexOf(';');
            ids.Add((semicolon < 0 ? line : line.Substring(0, semicolon)).Trim());
        }

        return ids;
    }

    private static CSharpCompilation BuildCompilation()
    {
        var references = new List<MetadataReference>();
        var trusted = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty;
        foreach (var path in trusted.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                references.Add(MetadataReference.CreateFromFile(path));
            }
            catch (BadImageFormatException)
            {
                // Entries that are not managed assemblies cannot be referenced; the probe does not need them.
            }
        }

        return CSharpCompilation.Create("BanProbe", references: references);
    }

    private static bool IsBannedOverload(IMethodSymbol method) =>
        method.DeclaredAccessibility == Accessibility.Public
        && method.IsStatic
        && Array.IndexOf(BannedMethodNames, method.Name) >= 0;

    private static List<string> NotIn(IEnumerable<string> ids, HashSet<string> other)
    {
        var result = new List<string>();
        foreach (var id in ids)
        {
            if (!other.Contains(id))
            {
                result.Add(id);
            }
        }

        return result;
    }

    private static bool IsSkippedDirectory(string directoryPath) =>
        Array.IndexOf(SkippedDirectoryNames, Path.GetFileName(directoryPath)) >= 0;

    private static void CollectFiles(string directory, Func<string, bool> accept, List<string> results)
    {
        foreach (var subdirectory in Directory.GetDirectories(directory))
        {
            if (!IsSkippedDirectory(subdirectory))
            {
                CollectFiles(subdirectory, accept, results);
            }
        }

        foreach (var file in Directory.GetFiles(directory))
        {
            if (accept(file))
            {
                results.Add(file);
            }
        }
    }

    private static bool IsCsFile(string path) => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

    private static bool IsConfigFile(string path)
    {
        var name = Path.GetFileName(path);
        return name.Equals(".editorconfig", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".props", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".targets", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".globalconfig", StringComparison.OrdinalIgnoreCase);
    }

    private static string Relative(string path) => Path.GetRelativePath(RepoRoot(), path);

    private static List<string> ProductionProjectNames()
    {
        var root = RepoRoot();
        var names = new List<string>();
        foreach (var directory in Directory.GetDirectories(root))
        {
            var name = Path.GetFileName(directory);
            if (!FirstMatchRatchetTests.IsProductionProject(name) || name.Contains("Tests", StringComparison.Ordinal))
            {
                continue;
            }

            if (File.Exists(Path.Combine(directory, name + ".csproj")))
            {
                names.Add(name);
            }
        }

        return names;
    }

    private static List<string> ProductionSourceFiles()
    {
        var root = RepoRoot();
        var files = new List<string>();
        foreach (var name in ProductionProjectNames())
        {
            CollectFiles(Path.Combine(root, name), IsCsFile, files);
        }

        return files;
    }

    private static bool IsEnforcing(string csprojPath) =>
        File.ReadAllText(csprojPath).Contains(EnforceFlagLine, StringComparison.Ordinal);

    private static int LineOf(SyntaxTree tree, TextSpan span) => tree.GetLineSpan(span).StartLinePosition.Line + 1;

    private static bool IsSuppressMessage(AttributeSyntax attribute)
    {
        var text = attribute.Name.ToString();
        var dot = text.LastIndexOf('.');
        var simpleName = dot < 0 ? text : text.Substring(dot + 1);
        return simpleName == "SuppressMessage" || simpleName == "SuppressMessageAttribute";
    }

    private static bool MentionsRs0030(AttributeSyntax attribute) =>
        attribute.ArgumentList is not null
        && attribute.ArgumentList.ToString().Contains("RS0030", StringComparison.Ordinal);

    private static bool IsAssemblyTargeted(AttributeSyntax attribute) =>
        attribute.Parent is AttributeListSyntax list
        && list.Target is not null
        && list.Target.Identifier.ValueText == "assembly";

    private static bool HasJustification(AttributeSyntax attribute)
    {
        if (attribute.ArgumentList is null)
        {
            return false;
        }

        foreach (var argument in attribute.ArgumentList.Arguments)
        {
            if (argument.NameEquals is null || argument.NameEquals.Name.Identifier.ValueText != "Justification")
            {
                continue;
            }

            return argument.Expression is LiteralExpressionSyntax literal
                && literal.IsKind(SyntaxKind.StringLiteralExpression)
                && literal.Token.ValueText.Trim().Length > 0;
        }

        return false;
    }

    private static void AddSuppressionViolations(SyntaxTree tree, string relativePath, List<string> violations)
    {
        var treeRoot = tree.GetRoot();
        foreach (var attribute in treeRoot.DescendantNodes().OfType<AttributeSyntax>())
        {
            if (!IsSuppressMessage(attribute) || !MentionsRs0030(attribute))
            {
                continue;
            }

            var where = relativePath + ":" + LineOf(tree, attribute.Span);
            if (IsAssemblyTargeted(attribute))
            {
                violations.Add(where + " assembly-level RS0030 suppression");
            }

            if (!HasJustification(attribute))
            {
                violations.Add(where + " RS0030 suppression without a non-empty Justification");
            }
        }

        foreach (var token in treeRoot.DescendantTokens())
        {
            foreach (var trivia in token.LeadingTrivia.Concat(token.TrailingTrivia))
            {
                if (!trivia.IsKind(SyntaxKind.PragmaWarningDirectiveTrivia))
                {
                    continue;
                }

                if (trivia.GetStructure() is not PragmaWarningDirectiveTriviaSyntax directive
                    || !directive.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword))
                {
                    continue;
                }

                foreach (var code in directive.ErrorCodes)
                {
                    if (code.ToString().Contains("RS0030", StringComparison.Ordinal))
                    {
                        violations.Add(relativePath + ":" + LineOf(tree, trivia.Span) + " #pragma warning disable RS0030");
                    }
                }
            }
        }
    }

    private static void AddConfigViolations(string file, List<string> violations)
    {
        var rootEditorconfig = Path.Combine(RepoRoot(), ".editorconfig");
        var isRootEditorconfig = string.Equals(
            Path.GetFullPath(file), Path.GetFullPath(rootEditorconfig), StringComparison.OrdinalIgnoreCase);
        var lines = File.ReadAllLines(file);
        for (var i = 0; i < lines.Length; i++)
        {
            if (!lines[i].Contains("RS0030", StringComparison.Ordinal))
            {
                continue;
            }

            if (isRootEditorconfig && lines[i].Trim() == AllowedEditorconfigLine)
            {
                continue;
            }

            violations.Add(Relative(file) + ":" + (i + 1) + " RS0030 in a config file (only the root .editorconfig severity line is allowed)");
        }
    }
}
