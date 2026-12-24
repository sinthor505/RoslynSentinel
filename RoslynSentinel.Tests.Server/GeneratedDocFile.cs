using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Tests.Server;

public class GeneratedDocFile
{
    private const string UpdateEnvVar = "ROSLYNSENTINEL_UPDATE_GENERATED_DOCS";
    private const string RegenerateHint =
        "Regenerate with: $env:ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1; dotnet test RoslynSentinel.Tests.Server --filter ArchitectureDocFreshness\n" +
        "Or run: scripts/Generate-ArchitectureMap.ps1";

    internal static string GetRepoRoot()
    {
        return RepoRootLocator.TryFind(AppContext.BaseDirectory) ?? throw new InvalidOperationException("Could not find RoslynSentinel.slnx - unable to locate repo root");
    }

    private static bool IsUpdateMode()
    {
        return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(UpdateEnvVar));
    }

    private static string NormalizeLineEndings(string text)
    {
        return text.Replace("\r\n", "\n").Replace("\r", "\n");
    }

    private static string Clip(string? line, int maxLength)
    {
        if (line is null)
        {
            return "<no such line>";
        }

        return line.Length <= maxLength ? line : line.Substring(0, maxLength) + "...";
    }

    /// <summary>
    /// A simple positional line diff after line-ending normalization: the first <paramref name="maxLines"/>
    /// differing lines as "line N / expected / actual", each clipped to <paramref name="maxLineLength"/>,
    /// plus a count of the rest. Positional, so an inserted or removed row shifts every later line; the
    /// first differing line is still the place to look.
    /// </summary>
    internal static string DescribeDifferences(string expected, string actual, int maxLines = 20, int maxLineLength = 200)
    {
        var expectedLines = NormalizeLineEndings(expected).Split('\n');
        var actualLines = NormalizeLineEndings(actual).Split('\n');
        var lineCount = Math.Max(expectedLines.Length, actualLines.Length);

        var details = new System.Text.StringBuilder();
        var total = 0;
        var shown = 0;

        for (var i = 0; i < lineCount; i++)
        {
            var expectedLine = i < expectedLines.Length ? expectedLines[i] : null;
            var actualLine = i < actualLines.Length ? actualLines[i] : null;
            if (string.Equals(expectedLine, actualLine, StringComparison.Ordinal))
            {
                continue;
            }

            total++;
            if (shown >= maxLines)
            {
                continue;
            }

            shown++;
            details.Append("  line ").Append(i + 1).Append(":\n");
            details.Append("    expected: ").Append(Clip(expectedLine, maxLineLength)).Append('\n');
            details.Append("    actual:   ").Append(Clip(actualLine, maxLineLength)).Append('\n');
        }

        if (total > shown)
        {
            details.Append("  ... and ").Append(total - shown).Append(" more differing line(s)\n");
        }

        return $"{total} differing line(s) (expected = freshly generated, actual = committed file):\n{details}";
    }

    internal static void RegenerateWhenRequested(string fileName, string generatedContent)
    {
        if (!IsUpdateMode())
        {
            Assert.Ignore($"Regeneration skipped: set {UpdateEnvVar}=1 to rewrite docs/generated/{fileName}. " +
                          "This test writes a file and asserts nothing, so a green run would not prove it ran.");
        }

        var docsGenDir = Path.Combine(GetRepoRoot(), "docs", "generated");
        var target = Path.Combine(docsGenDir, fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, generatedContent, System.Text.Encoding.UTF8);
    }

    internal static void AssertCommittedFileIsFresh(string fileName, string generatedContent)
    {
        // Skip if update env var set (regen mode)
        if (IsUpdateMode())
        {
            Assert.Ignore("Update mode active - regenerating instead of asserting");
        }

        var path = Path.Combine(GetRepoRoot(), "docs", "generated", fileName);

        if (!File.Exists(path))
        {
            Assert.Fail($"Architecture documentation stale or missing: {path}\n{RegenerateHint}");
        }

        var committedContent = NormalizeLineEndings(File.ReadAllText(path, System.Text.Encoding.UTF8));
        var freshContent = NormalizeLineEndings(generatedContent);

        if (!string.Equals(committedContent, freshContent, StringComparison.Ordinal))
        {
            Assert.Fail($"Architecture documentation is stale: {path}\n" +
                        DescribeDifferences(freshContent, committedContent) +
                        RegenerateHint);
        }
    }

    /// <summary>The comma-separated Modes cell of one row of the generated tools table, or null if the row is absent.</summary>
    internal static string[]? FindModes(string toolsMarkdown, string className, string toolName)
    {
        var rowPrefix = $"| {className} | {toolName} | ";
        foreach (var line in NormalizeLineEndings(toolsMarkdown).Split('\n'))
        {
            if (!line.StartsWith(rowPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            var cells = line.Split('|');
            return cells[3].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        }

        return null;
    }

    internal static IEnumerable<string> ShippedToolsetNames() => ToolsetFileLoader.ShippedNames;

    /// <summary>The names one shipped toolset resolves to, sorted ordinal, one per line, LF line ends.</summary>
    internal static string ResolvedToolsetNames(string toolsetName)
    {
        var resolved = ToolsetResolver.Resolve(ToolsetFileLoader.LoadShipped(toolsetName), ToolSurfaceSource.Shipped,
            ToolsetFileLoader.TryLoadShipped, DeclaredToolCatalog.Instance);
        return string.Concat(resolved.EnabledToolNames.OrderBy(n => n, StringComparer.Ordinal).Select(n => n + "\n"));
    }
}
