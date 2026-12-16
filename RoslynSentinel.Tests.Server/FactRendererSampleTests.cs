using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Rendering;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class FactRendererSampleTests
{
    [Test]
    public void EveryRendererSamplesCoverEveryKey()
    {
        var provider = new ServiceCollection().AddRendering().BuildServiceProvider();
        var renderers = provider.GetServices<IFactRenderer>().ToList();
        Assert.That(renderers, Is.Not.Empty, "no IFactRenderer resolved from AddRendering()");

        var violations = new List<string>();
        foreach (var renderer in renderers)
        {
            var rendererName = renderer.GetType().Name;
            var sampleKeys = renderer.Samples.Select(sample => FactKeys.KeyOf(sample)).ToList();

            var duplicateKeys = sampleKeys
                .GroupBy(key => key, StringComparer.Ordinal)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .OrderBy(key => key, StringComparer.Ordinal)
                .ToList();
            if (duplicateKeys.Count > 0)
            {
                violations.Add($"{rendererName}: duplicate sample keys [{string.Join(", ", duplicateKeys)}]");
            }

            var expectedKeys = FactKeys.SampleKeys(renderer.FactType).ToHashSet(StringComparer.Ordinal);
            var actualKeys = sampleKeys.ToHashSet(StringComparer.Ordinal);

            var missingKeys = expectedKeys.Except(actualKeys, StringComparer.Ordinal)
                .OrderBy(key => key, StringComparer.Ordinal)
                .ToList();
            var extraKeys = actualKeys.Except(expectedKeys, StringComparer.Ordinal)
                .OrderBy(key => key, StringComparer.Ordinal)
                .ToList();
            if (missingKeys.Count > 0)
            {
                violations.Add($"{rendererName}: missing sample keys [{string.Join(", ", missingKeys)}]");
            }

            if (extraKeys.Count > 0)
            {
                violations.Add($"{rendererName}: extra sample keys [{string.Join(", ", extraKeys)}]");
            }
        }

        Assert.That(violations, Is.Empty,
            "renderer samples must cover every FactKeys key exactly once:\n" + string.Join("\n", violations));
    }
}
