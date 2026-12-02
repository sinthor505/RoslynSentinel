using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Tests.Basic;

// Not parallel: both test assemblies set Parallelizable(ParallelScope.Fixtures), and HintRenderingGuard.Strict and
// HintRenderingGuard.Warn are process-wide statics. This fixture sets both, so it must not overlap other fixtures.
[TestFixture]
[NonParallelizable]
public class SuccessDataRenderCheckTests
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
    public void StrictOn_UnrenderedFacts_Throws()
    {
        HintRenderingGuard.Strict = true;

        Assert.Throws<InvalidOperationException>(() => Envelope(new FakeHintedResult(false, new FakeFact())));
        Assert.That(_warnings, Is.Empty);
    }

    [Test]
    public void StrictOff_UnrenderedFacts_CallsWarnOnly()
    {
        HintRenderingGuard.Strict = false;

        var result = Envelope(new FakeHintedResult(false, new FakeFact()));

        Assert.That(result.SuccessData, Is.Not.Null);
        Assert.That(_warnings, Has.Count.EqualTo(1));
    }

    [Test]
    public void RenderedHints_Passes()
    {
        HintRenderingGuard.Strict = true;

        var result = Envelope(new FakeHintedResult(true, new FakeFact()));

        Assert.That(result.SuccessData, Is.Not.Null);
        Assert.That(_warnings, Is.Empty);
    }

    [Test]
    public void EmptyHints_Passes()
    {
        HintRenderingGuard.Strict = true;

        var result = Envelope(new FakeHintedResult(false));

        Assert.That(result.SuccessData, Is.Not.Null);
        Assert.That(_warnings, Is.Empty);
    }

    [Test]
    public void NonHintedValue_Passes()
    {
        HintRenderingGuard.Strict = true;

        var result = Envelope("plain value");

        Assert.That(result.SuccessData, Is.EqualTo("plain value"));
        Assert.That(_warnings, Is.Empty);
    }

    private static SentinelCallToolResult<object> Envelope(object? successData) =>
        new() { IsError = false, SuccessData = successData };

    private sealed record FakeFact : IEngineHint;

    private sealed class FakeHintedResult : IHasEngineHints
    {
        public FakeHintedResult(bool rendered, params IEngineHint[] hints)
        {
            HintsRendered = rendered;
            EngineHints = hints;
        }

        public IReadOnlyList<IEngineHint> EngineHints { get; }

        public bool HintsRendered { get; }
    }
}
