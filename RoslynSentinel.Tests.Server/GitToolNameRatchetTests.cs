using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Tests.Server;

// Ratchet for the Git project: its string literals must not name a registered MCP tool, because
// the Git layer sits below the tool layer and a tool name there is a dangling pointer for callers.
// The name "Git" is excluded (it is also the project's own name). The allowed count is zero.
[TestFixture]
[Category("Ratchet")]
public class GitToolNameRatchetTests
{
    private const string GitProjectDir = "RoslynSentinel.Git";
    private const string ExcludedToolName = "Git";

    [Test]
    public void GitStringLiterals_NameNoTool()
    {
        var toolNames = RegisteredToolNames();
        var repoRoot = RepoRootLocator.Find(AppContext.BaseDirectory);
        var gitRoot = Path.Combine(repoRoot, GitProjectDir);

        var scanned = 0;
        var hits = new List<string>();
        foreach (var file in EnumerateGitSources(gitRoot))
        {
            scanned++;
            var relativePath = Path.GetRelativePath(repoRoot, file).Replace(Path.DirectorySeparatorChar, '/');
            hits.AddRange(ScanSource(relativePath, File.ReadAllText(file), toolNames));
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(scanned, Is.GreaterThan(0), "no .cs files were scanned under " + gitRoot);
            Assert.That(hits, Is.Empty, string.Join(Environment.NewLine, hits));
        }
    }

    [Test]
    public void Scanner_LiteralNamingATool_IsReported()
    {
        var source = """
            class C
            {
                string M() => "check with ReadFile first";
            }
            """;

        var hits = ScanSource("RoslynSentinel.Tests.Server/Sample.cs", source, new[] { "ReadFile" });

        Assert.That(hits, Has.Count.EqualTo(1), string.Join(Environment.NewLine, hits));
    }

    private static List<string> RegisteredToolNames()
    {
        // Force-load every tool assembly so the reflection catalog lists all tools.
        _ = Assembly.Load("RoslynSentinel.Tools.Basic");
        _ = Assembly.Load("RoslynSentinel.Tools.Advanced");
        _ = Assembly.Load("RoslynSentinel.Tools.Experimental");
        _ = Assembly.Load("RoslynSentinel.Server.Advanced");
        var names = ToolSignatureCatalogReflection.FromLoadedAssemblies().ToolNames.ToList();
        Assert.That(names, Does.Contain("LoadSolution").And.Contain("ReadFile").And.Contain("GetFileOutline"),
            "tool catalog is incomplete: a tool assembly was not loaded");
        return names.Where(name => name != ExcludedToolName).Distinct(StringComparer.Ordinal).ToList();
    }

    private static IEnumerable<string> EnumerateGitSources(string gitRoot)
    {
        var separator = Path.DirectorySeparatorChar;
        foreach (var file in Directory.EnumerateFiles(gitRoot, "*.cs", SearchOption.AllDirectories))
        {
            var segments = Path.GetRelativePath(gitRoot, file).Split(separator);
            if (segments.Any(segment => segment is "bin" or "obj" or "Worktree"))
            {
                continue;
            }

            yield return file;
        }
    }

    // Only string literal and interpolated string text tokens are inspected; a hit is each
    // case-sensitive whole-word occurrence of a tool name inside one of those tokens.
    private static List<string> ScanSource(string relativePath, string sourceText, IEnumerable<string> toolNames)
    {
        var patterns = toolNames.Distinct(StringComparer.Ordinal)
            .Select(name => (Name: name, Pattern: new Regex(@"\b" + Regex.Escape(name) + @"\b", RegexOptions.CultureInvariant)))
            .ToList();

        var hits = new List<string>();
        var root = CSharpSyntaxTree.ParseText(sourceText).GetRoot();
        foreach (var token in root.DescendantTokens())
        {
            if (!token.IsKind(SyntaxKind.StringLiteralToken) && !token.IsKind(SyntaxKind.InterpolatedStringTextToken))
            {
                continue;
            }

            var text = token.ValueText;
            if (text.Length == 0)
            {
                continue;
            }

            var line = token.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            foreach (var (name, pattern) in patterns)
            {
                foreach (Match match in pattern.Matches(text))
                {
                    hits.Add($"{relativePath}:{line}: string literal names tool '{name}'");
                }
            }
        }

        return hits;
    }
}
