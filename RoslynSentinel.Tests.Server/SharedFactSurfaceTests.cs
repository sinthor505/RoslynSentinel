using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Rendering;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class SharedFactSurfaceTests
{
    private static readonly string[] PrimaryToolsets = { "claude", "claude-lean", "subagent", "subagent-child", "eval-lean", "eval-full", "all" };

    [TestCaseSource(nameof(PrimaryToolsets))]
    public void SharedFactsRenderOnEveryPrimaryToolset(string toolset)
    {
        var renderers = new ServiceCollection().AddRendering().BuildServiceProvider().GetServices<IFactRenderer>();
        var names = new HashSet<string>(
            GeneratedDocFile.ResolvedToolsetNames(toolset).Split('\n', StringSplitOptions.RemoveEmptyEntries),
            StringComparer.Ordinal);
        var gaps = SharedFactSurfaceCheck.Check(renderers, names.Contains);

        var actual = gaps
            .Select(gap => HintGapBaselineFile.IdentityOf(toolset, gap.FactType, gap.Key))
            .ToHashSet(StringComparer.Ordinal);
        var baseline = HintGapBaselineFile.Read().Entries.Select(entry => entry.Identity)
            .Where(entry => entry.StartsWith($"{toolset}|", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);

        var newGapLines = gaps
            .Select(gap => (Key: HintGapBaselineFile.IdentityOf(toolset, gap.FactType, gap.Key), Gap: gap))
            .Where(item => !baseline.Contains(item.Key))
            .OrderBy(item => item.Key, StringComparer.Ordinal)
            .Select(item => $"NEW-GAP {item.Key}  tools: {string.Join(", ", item.Gap.Tools)}")
            .ToList();
        var staleBaselineLines = baseline
            .Where(entry => !actual.Contains(entry))
            .OrderBy(entry => entry, StringComparer.Ordinal)
            .Select(entry => $"STALE-BASELINE {entry}")
            .ToList();

        Assert.That(newGapLines, Is.Empty, string.Join("\n", newGapLines));
        Assert.That(staleBaselineLines, Is.Empty, string.Join("\n", staleBaselineLines));
    }
}
