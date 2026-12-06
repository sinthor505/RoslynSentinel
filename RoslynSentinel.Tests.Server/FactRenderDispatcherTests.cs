using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Rendering;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class FactRenderDispatcherTests
{
    private static readonly RenderContext CallableContext = new RenderContext("ProjectDoc", _ => true);

    private sealed class FakeFact : IEngineHint
    {
    }

    private sealed class UnrenderedFact : IEngineHint
    {
    }

    private sealed class FakeFactRenderer : FactRenderer<FakeFact>
    {
        protected override IReadOnlyList<ResponseHint> Render(FakeFact fact, RenderContext context)
        {
            return [new ResponseHint(ResponseHintKind.Caveat, "fake caveat")];
        }
    }

    private sealed class SecondFakeFactRenderer : FactRenderer<FakeFact>
    {
        protected override IReadOnlyList<ResponseHint> Render(FakeFact fact, RenderContext context)
        {
            return [new ResponseHint(ResponseHintKind.Caveat, "second fake caveat")];
        }
    }

    private sealed class NamedFact(string name) : IEngineHint
    {
        public string Name { get; } = name;
    }

    private sealed class SeveralHintsRenderer : FactRenderer<NamedFact>
    {
        protected override IReadOnlyList<ResponseHint> Render(NamedFact fact, RenderContext context)
        {
            return
            [
                new ResponseHint(ResponseHintKind.Caveat, fact.Name + " one"),
                new ResponseHint(ResponseHintKind.Caveat, fact.Name + " two"),
                new ResponseHint(ResponseHintKind.Caveat, fact.Name + " three"),
            ];
        }
    }

    private sealed class ProjectDocArgs : IToolCallArgs
    {
        public static string ToolName => "ProjectDoc";
    }

    private static ResponseHint[] CreateCallHints()
    {
        var first = CallBuilder.Call<ProjectDocArgs>(CallableContext, "Read the trailers", new CallArg<ProjectDocArgs>("action", "trailers"));
        var second = CallBuilder.Call<ProjectDocArgs>(CallableContext, "Read the trailers again", new CallArg<ProjectDocArgs>("action", "trailers"));
        return new[] { first!, second! };
    }

    [Test]
    public void DuplicateRenderer_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => _ = new FactRenderDispatcher(new IFactRenderer[]
        {
            new FakeFactRenderer(),
            new SecondFakeFactRenderer(),
        }));
    }

    [Test]
    public void EmptyFacts_ReturnsSharedEmpty()
    {
        var dispatcher = new FactRenderDispatcher(new IFactRenderer[] { new FakeFactRenderer() });

        var first = dispatcher.Render(Array.Empty<IEngineHint>(), CallableContext);
        var second = dispatcher.Render(Array.Empty<IEngineHint>(), CallableContext);

        Assert.That(second, Is.SameAs(first));
        Assert.That(first, Is.Empty);
    }

    [Test]
    public void UnrenderedFact_IsSkipped()
    {
        var dispatcher = new FactRenderDispatcher(new IFactRenderer[] { new FakeFactRenderer() });
        IEngineHint[] facts = { new UnrenderedFact(), new FakeFact() };

        var hints = dispatcher.Render(facts, CallableContext);

        Assert.That(hints.Count, Is.EqualTo(1));
    }

    [Test]
    public void Render_RendererReturnsSeveralHints_AllInFactOrder()
    {
        var dispatcher = new FactRenderDispatcher(new IFactRenderer[] { new SeveralHintsRenderer() });
        IEngineHint[] facts = { new NamedFact("first"), new NamedFact("second") };

        var hints = dispatcher.Render(facts, CallableContext);

        Assert.That(
            hints.Select(hint => hint.Text),
            Is.EqualTo(new[] { "first one", "first two", "first three", "second one", "second two", "second three" }));
    }

    [Test]
    public void AppendSentences_NoHints_ReturnsMessage()
    {
        var result = FactRenderDispatcher.AppendSentences("Base message.", Array.Empty<ResponseHint>());

        Assert.That(result, Is.EqualTo("Base message."));
    }

    [Test]
    public void AppendSentences_EmptyMessage_ReturnsJoinedOnly()
    {
        var hints = CreateCallHints();
        var joined = CallBuilder.Format(hints[0]) + " " + CallBuilder.Format(hints[1]);

        var result = FactRenderDispatcher.AppendSentences(string.Empty, hints);

        Assert.That(result, Is.EqualTo(joined));
    }

    [Test]
    public void AppendSentences_Message_JoinsWithOneSpace()
    {
        var hints = CreateCallHints();
        var joined = CallBuilder.Format(hints[0]) + " " + CallBuilder.Format(hints[1]);

        var result = FactRenderDispatcher.AppendSentences("Base message.", hints);

        Assert.That(result, Is.EqualTo("Base message. " + joined));
    }
}
