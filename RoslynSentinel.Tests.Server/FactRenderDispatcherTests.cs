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

    // Builds a NextCall hint for Search carrying the given arguments (the shape ToolCallHint emits).
    private static ResponseHint NextSearchHint(params (string Name, string Value)[] arguments)
    {
        return new ResponseHint(ResponseHintKind.NextCall, "purpose")
        {
            Tool = "Search",
            Arguments = arguments.ToDictionary(argument => argument.Name, argument => argument.Value),
        };
    }

    // Runs RecordGuidance under its own collector and returns what it recorded. The collector is AsyncLocal, so this
    // test does not share state with parallel tests and needs no NonParallelizable marker.
    private static (string ToolName, string? Operation)[] RecordedBy(params ResponseHint[] hints)
    {
        using var collector = ToolGuidanceCollector.Open();
        FactRenderDispatcher.RecordGuidance(hints);
        return collector.Suggestions.ToArray();
    }

    [Test]
    public void RecordGuidance_OnlyModeSupplied_RecordsModeAsTheOperation()
    {
        var recorded = RecordedBy(NextSearchHint(("mode", "symbol")));

        Assert.That(recorded, Is.EqualTo(new[] { ("Search", "symbol") }));
    }

    [Test]
    public void RecordGuidance_OnlyActionSupplied_RecordsActionAsTheOperation()
    {
        var recorded = RecordedBy(NextSearchHint(("action", "trailers")));

        Assert.That(recorded, Is.EqualTo(new[] { ("Search", "trailers") }));
    }

    [Test]
    public void RecordGuidance_OperationAndActionSupplied_OperationWins()
    {
        var recorded = RecordedBy(NextSearchHint(("operation", "read"), ("action", "trailers")));

        Assert.That(recorded, Is.EqualTo(new[] { ("Search", "read") }));
    }

    [Test]
    public void RecordGuidance_BlankOperationAndNonBlankAction_RecordsAction()
    {
        var recorded = RecordedBy(NextSearchHint(("operation", "   "), ("action", "trailers")));

        Assert.That(recorded, Is.EqualTo(new[] { ("Search", "trailers") }));
    }
}
