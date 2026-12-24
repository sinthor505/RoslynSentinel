using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Rendering;
using RoslynSentinel.Services.Core.Docs;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class SharedFactSurfaceCheckTests
{
    private sealed record LocalFact : IEngineHint { }

    [Test]
    public void IsSharedFact_CommonEnginesCoreAndServices()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SharedFactSurfaceCheck.IsSharedFact(typeof(TargetNotFoundHint)), Is.True);
            Assert.That(SharedFactSurfaceCheck.IsSharedFact(typeof(DeclarationNotFoundHint)), Is.True);
            Assert.That(SharedFactSurfaceCheck.IsSharedFact(typeof(ProjectDocListHint)), Is.True);
            Assert.That(SharedFactSurfaceCheck.IsSharedFact(typeof(LocalFact)), Is.False);
            Assert.That(SharedFactSurfaceCheck.IsSharedFact(typeof(DocHint)), Is.False);
        });
    }

    [Test]
    public void Check_ReturnsPredictedGapsWithCountZero()
    {
        using var provider = new ServiceCollection().AddRendering().BuildServiceProvider();
        var renderers = provider.GetServices<IFactRenderer>().ToList();

        var predicted = SharedFactSurfaceCheck.Check(renderers, _ => false);

        Assert.That(predicted, Is.Not.Empty);
        Assert.That(predicted.Select(gap => gap.Kind).Distinct(), Is.EqualTo(new[] { HintGapKind.SurfaceGap }));
        Assert.That(predicted.Select(gap => gap.Count).Distinct(), Is.EqualTo(new[] { 0 }));

        var target = predicted.Where(gap => gap.FactType == nameof(TargetNotFoundHint)).ToList();
        var symbol = target.Single(gap => gap.Key == nameof(TargetNotFoundHintKey.Symbol));
        var file = target.Single(gap => gap.Key == nameof(TargetNotFoundHintKey.File));
        Assert.Multiple(() =>
        {
            Assert.That(symbol.Tools, Does.Contain("Search"));
            Assert.That(file.Tools, Does.Contain("ListAll"));
            Assert.That(file.Tools, Does.Contain("ListSolutionItems"));
            Assert.That(target.Select(gap => gap.Key), Does.Not.Contain(nameof(TargetNotFoundHintKey.GitTarget)));
            Assert.That(target.Select(gap => gap.Key), Does.Not.Contain(nameof(TargetNotFoundHintKey.Other)));
        });

        Assert.That(SharedFactSurfaceCheck.Check(renderers, _ => true), Is.Empty);
    }
}
