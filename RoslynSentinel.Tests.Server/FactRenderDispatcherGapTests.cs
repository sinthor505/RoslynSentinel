using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Rendering;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class FactRenderDispatcherGapTests
{
    private static RenderContext ContextWith(Func<string, bool> isCallable) => new RenderContext(null, isCallable);

    private sealed record FakeFact : IEngineHint { }

    private sealed record FakeFallbackFact : IEngineHint, IFallbackHint { }

    private sealed record UnrenderedFact : IEngineHint { }

    // Returns one hint naming ToolA only when ToolA is callable; otherwise nothing.
    private sealed class ToolAGatedRenderer : FactRenderer<FakeFact>
    {
        protected override IReadOnlyList<ResponseHint> Render(FakeFact fact, RenderContext context)
        {
            if (!context.IsCallable("ToolA"))
            {
                return [];
            }

            return [new ResponseHint(ResponseHintKind.NextCall, "x") { Tool = "ToolA" }];
        }
    }

    // Renders nothing and never reports a pending reason.
    private sealed class SilentRenderer : FactRenderer<FakeFact>
    {
        protected override IReadOnlyList<ResponseHint> Render(FakeFact fact, RenderContext context) => [];
    }

    // Renders nothing and reports a pending reason through the context.
    private sealed class PendingRenderer : FactRenderer<FakeFact>
    {
        protected override IReadOnlyList<ResponseHint> Render(FakeFact fact, RenderContext context)
        {
            context.OnPending?.Invoke("sample reason");
            return [];
        }
    }

    // Always renders the given hint and counts its calls.
    private sealed class HintRenderer<TFact>(ResponseHint hint) : FactRenderer<TFact>
        where TFact : IEngineHint
    {
        public int Calls { get; private set; }

        protected override IReadOnlyList<ResponseHint> Render(TFact fact, RenderContext context)
        {
            Calls++;
            return [hint];
        }
    }

    // Renders nothing on the first call (the active render) and throws on every later call.
    private sealed class FailsAfterFirstRenderer : FactRenderer<FakeFact>
    {
        private int _calls;

        protected override IReadOnlyList<ResponseHint> Render(FakeFact fact, RenderContext context)
        {
            if (_calls++ > 0)
            {
                throw new InvalidOperationException("boom");
            }

            return [];
        }
    }

    private static HintGap SingleGap(HintGapRecorder recorder)
    {
        var snapshot = recorder.Snapshot();
        Assert.That(snapshot, Has.Count.EqualTo(1));
        return snapshot[0];
    }

    [Test]
    public void ZeroOnActive_HintOnFull_RecordsSurfaceGap()
    {
        var recorder = new HintGapRecorder();
        var dispatcher = new FactRenderDispatcher(new IFactRenderer[] { new ToolAGatedRenderer() }, recorder);

        var hints = dispatcher.Render(new IEngineHint[] { new FakeFact() }, ContextWith(_ => false));

        Assert.That(hints, Is.Empty);
        var gap = SingleGap(recorder);
        Assert.Multiple(() =>
        {
            Assert.That(gap.Kind, Is.EqualTo(HintGapKind.SurfaceGap));
            Assert.That(gap.Tools, Is.EqualTo(new[] { "ToolA" }));
            Assert.That(gap.FactType, Is.EqualTo(nameof(FakeFact)));
            Assert.That(gap.Key, Is.EqualTo(nameof(FakeFact)));
            Assert.That(gap.Count, Is.EqualTo(1));
        });
    }

    [Test]
    public void ZeroOnFull_RecordsMissingHint()
    {
        var recorder = new HintGapRecorder();
        var dispatcher = new FactRenderDispatcher(new IFactRenderer[] { new SilentRenderer() }, recorder);

        var hints = dispatcher.Render(new IEngineHint[] { new FakeFact() }, ContextWith(_ => true));

        Assert.That(hints, Is.Empty);
        var gap = SingleGap(recorder);
        Assert.Multiple(() =>
        {
            Assert.That(gap.Kind, Is.EqualTo(HintGapKind.MissingHint));
            Assert.That(gap.Reason, Is.Null);
            Assert.That(gap.Tools, Is.Empty);
        });
    }

    [Test]
    // The reason text is the behaviour under test: the pending reason is passed through verbatim.
    [Category("MessageTextSubject")]
    public void PendingMarker_RecordsReason()
    {
        var recorder = new HintGapRecorder();
        var dispatcher = new FactRenderDispatcher(new IFactRenderer[] { new PendingRenderer() }, recorder);

        var hints = dispatcher.Render(new IEngineHint[] { new FakeFact() }, ContextWith(_ => true));

        Assert.That(hints, Is.Empty);
        var gap = SingleGap(recorder);
        Assert.Multiple(() =>
        {
            Assert.That(gap.Kind, Is.EqualTo(HintGapKind.MissingHint));
            Assert.That(gap.Reason, Is.EqualTo("sample reason"));
        });
    }

    [Test]
    public void FallbackFact_SuppressedWhenAnotherFactRendered()
    {
        var recorder = new HintGapRecorder();
        var fallbackRenderer = new HintRenderer<FakeFallbackFact>(new ResponseHint(ResponseHintKind.NextCall, "fallback") { Tool = "FallbackTool" });
        var normalRenderer = new HintRenderer<FakeFact>(new ResponseHint(ResponseHintKind.NextCall, "normal") { Tool = "NormalTool" });
        var dispatcher = new FactRenderDispatcher(new IFactRenderer[] { fallbackRenderer, normalRenderer }, recorder);
        IEngineHint[] facts = { new FakeFallbackFact(), new FakeFact() };

        var hints = dispatcher.Render(facts, ContextWith(_ => true));

        Assert.Multiple(() =>
        {
            Assert.That(hints.Select(hint => hint.Tool), Is.EqualTo(new[] { "NormalTool" }));
            Assert.That(fallbackRenderer.Calls, Is.EqualTo(0));
            Assert.That(recorder.Snapshot(), Is.Empty);
        });
    }

    [Test]
    public void FallbackFact_RendersWhenOthersRenderedNothing()
    {
        var fallbackRenderer = new HintRenderer<FakeFallbackFact>(new ResponseHint(ResponseHintKind.NextCall, "fallback") { Tool = "FallbackTool" });
        var dispatcher = new FactRenderDispatcher(new IFactRenderer[] { fallbackRenderer, new SilentRenderer() });
        IEngineHint[] facts = { new FakeFallbackFact(), new FakeFact() };

        var hints = dispatcher.Render(facts, ContextWith(_ => true));

        Assert.That(hints.Select(hint => hint.Tool), Is.EqualTo(new[] { "FallbackTool" }));
    }

    [Test]
    // The reason text is the behaviour under test: the render-failure reason format is specified by the plan.
    [Category("MessageTextSubject")]
    public void ExtraRenderThrows_RecordsRenderFailed()
    {
        var recorder = new HintGapRecorder();
        var dispatcher = new FactRenderDispatcher(new IFactRenderer[] { new FailsAfterFirstRenderer() }, recorder);

        IReadOnlyList<ResponseHint>? hints = null;
        Assert.DoesNotThrow(() => hints = dispatcher.Render(new IEngineHint[] { new FakeFact() }, ContextWith(_ => true)));

        Assert.That(hints, Is.Empty);
        var gap = SingleGap(recorder);
        Assert.Multiple(() =>
        {
            Assert.That(gap.Kind, Is.EqualTo(HintGapKind.MissingHint));
            Assert.That(gap.Reason, Is.EqualTo("render failed: " + nameof(InvalidOperationException)));
        });
    }

    [Test]
    public void NoRecorder_RendersAsBefore()
    {
        var hint = new ResponseHint(ResponseHintKind.NextCall, "x") { Tool = "ToolA" };
        var dispatcher = new FactRenderDispatcher(new IFactRenderer[] { new HintRenderer<FakeFact>(hint) });
        IEngineHint[] facts = { new FakeFact(), new UnrenderedFact() };

        var hints = dispatcher.Render(facts, ContextWith(_ => false));

        Assert.That(hints, Is.EqualTo(new[] { hint }));
    }

    [Test]
    public void FactWithoutRenderer_IsSkippedAndNotRecorded()
    {
        var recorder = new HintGapRecorder();
        var dispatcher = new FactRenderDispatcher(new IFactRenderer[] { new SilentRenderer() }, recorder);

        var hints = dispatcher.Render(new IEngineHint[] { new UnrenderedFact() }, ContextWith(_ => true));

        Assert.Multiple(() =>
        {
            Assert.That(hints, Is.Empty);
            Assert.That(recorder.Snapshot(), Is.Empty);
        });
    }
}
