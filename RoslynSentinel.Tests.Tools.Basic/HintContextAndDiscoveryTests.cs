using System.Diagnostics;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core;

namespace RoslynSentinel.Tests.Tools.Basic;

// Not parallel: this fixture sets the process-wide static HintRenderingGuard.Warn, and both test assemblies run fixtures
// in parallel. Its teardown restores the previous Warn and Strict.
[TestFixture]
[NonParallelizable]
public class HintContextAndDiscoveryTests
{
    private bool _previousStrict;
    private Action<string>? _previousWarn;
    private List<string> _warnings = new();

    [SetUp]
    public void SaveAndInstallWarnCollector()
    {
        _previousStrict = HintRenderingGuard.Strict;
        _previousWarn = HintRenderingGuard.Warn;
        _warnings = new List<string>();
        HintRenderingGuard.Warn = _warnings.Add;
    }

    [TearDown]
    public void RestoreStrictAndWarn()
    {
        HintRenderingGuard.Strict = _previousStrict;
        HintRenderingGuard.Warn = _previousWarn;
    }

    [Test]
    public void NoRenderContext_AllToolsCallable()
    {
        try
        {
            HintRenderContext.Current = null;
            Assert.That(HintRenderContext.IsCallable("AnyTool"), Is.True);

            HintRenderContext.Current = _ => false;
            Assert.That(HintRenderContext.IsCallable("AnyTool"), Is.False);
        }
        finally
        {
            HintRenderContext.Current = null;
        }
    }

    [Test]
    public void Discovery_SecondCallServedFromCache()
    {
        var stopwatch = Stopwatch.StartNew();
        var first = HintDiscovery.FindRenderers(typeof(DocHint));
        stopwatch.Stop();
        TestContext.Out.WriteLine($"First HintDiscovery.FindRenderers(typeof(DocHint)) call: {stopwatch.Elapsed.TotalMilliseconds:F1} ms");

        var second = HintDiscovery.FindRenderers(typeof(DocHint));

        Assert.That(second, Is.SameAs(first));
    }

    [Test]
    public void RendererLessFact_OmittedWithWarn()
    {
        var sentences = HintDiscovery.RenderHints(new IEngineHint[] { new UnrenderedFact() });

        Assert.That(sentences, Is.Empty);
        Assert.That(_warnings, Is.Not.Empty);
    }

    private sealed record UnrenderedFact : IEngineHint;
}
