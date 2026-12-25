using System.Reflection;
using System.Text.Json;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Basic.Snippets;
using RoslynSentinel.Services.Core.Data;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Each search and edit result type that carries an include-tests, hasAttribute or undo fact gets it rendered into the
/// response <c>hints</c>: the renderer reads the returned payload only, so a carrier that does not forward it shows nothing.
/// </summary>
[TestFixture]
public class SearchEditAdviceHintTests
{
    private static readonly ListSummary NoHits = new(0, 0, [], 0);

    private static IEnumerable<TestCaseData> SearchResults()
    {
        IReadOnlyList<IEngineHint> facts = [new RetryInputsHint(new Dictionary<string, string> { ["includeTests"] = "true" }, [])];
        yield return new TestCaseData(new SymbolRelationshipsResult([]) { Facts = facts }).SetArgDisplayNames("Relationships");
        yield return new TestCaseData(new CallersSearchResult([], NoHits) { Facts = facts }).SetArgDisplayNames("Callers");
        yield return new TestCaseData(new ImplementationsSearchResult([], NoHits) { Facts = facts }).SetArgDisplayNames("Implementations");
        yield return new TestCaseData(new ReferencesSearchResult([], [], NoHits) { Facts = facts }).SetArgDisplayNames("References");
        yield return new TestCaseData(new SymbolListResult([], null) { Facts = facts }).SetArgDisplayNames("SymbolList");
        yield return new TestCaseData(new SymbolSearchResult([]) { Facts = facts }).SetArgDisplayNames("SymbolSearch");
    }

    [TestCaseSource(nameof(SearchResults))]
    public async Task IncludeTestsRetry_RendersAsTheCallersOwnCall(object payload)
    {
        var hints = await HintsOfAsync("Search", payload);

        var hint = hints.Single();
        Assert.That(hint.Tool, Is.EqualTo("Search"));
        Assert.That(hint.Arguments!["includeTests"].ToString(), Is.EqualTo("true"));
        Assert.That(hint.Arguments!["query"].ToString(), Is.EqualTo("Probe"));
    }

    [Test]
    public async Task HasAttributeRetry_RendersWithoutHasAttribute()
    {
        var payload = new SymbolRelationshipsResult([]) { Facts = [new RetryInputsHint(new Dictionary<string, string>(), ["hasAttribute"])] };

        var hint = (await HintsOfAsync("Search", payload)).Single();

        Assert.That(hint.Arguments!.Keys, Does.Not.Contain("hasAttribute"));
        Assert.That(hint.Arguments!["query"].ToString(), Is.EqualTo("Probe"));
    }

    [Test]
    public async Task ReplaceSnippetResult_ForwardsTheApplyResultsUndoFact()
    {
        var applied = new ApplyChangesResult(SucceededFiles: [], Summary: "Applied") { Facts = [new UndoChangeHint("1a2b3c4d")] };

        var hint = (await HintsOfAsync("ReplaceSnippet", new ReplaceSnippetResult(applied, null, null, "1a2b3c4d"))).Single();

        Assert.That(hint.Tool, Is.EqualTo("UndoChange"));
        Assert.That(hint.Arguments!.Values.Select(v => v.ToString()), Does.Contain("1a2b3c4d"));
    }

    [Test]
    public async Task TextSearchOverCapRetry_RendersTheRaisedMaxResults()
    {
        var payload = new TextSearchResult(NoHits, [], null) { Facts = [new RetryInputsHint(new Dictionary<string, string> { ["maxResults"] = "7" }, [])] };

        var hint = (await HintsOfAsync("Search", payload)).Single();

        Assert.That(hint.Arguments!["maxResults"].ToString(), Is.EqualTo("7"));
        Assert.That(hint.Arguments!["query"].ToString(), Is.EqualTo("Probe"));
    }

    [Test]
    public async Task SymbolListNameSearchFact_RendersASymbolSearch()
    {
        var payload = new SymbolListResult([], null) { Facts = [new NameSearchHint(SearchMode.symbol, "Widget")] };

        var hint = (await HintsOfAsync("Search", payload)).Single();

        Assert.That(hint.Tool, Is.EqualTo("Search"));
        Assert.That(hint.Arguments!["query"].ToString(), Is.EqualTo("Widget"));
    }

    [Test]
    public async Task ConstructorMemberView_RendersThePreferredTargetClassRetryFromItsItem()
    {
        var member = new SymbolNavigationEngine.MemberSourceInfo("Order", "constructor", "public Order() { }", 1, 1, true) { IsConstructorForTypeName = true };
        var retry = new RetryInputsHint(new Dictionary<string, string> { ["preferredTarget"] = "class" }, []);
        var view = new MemberSourceViewResult(member) { OtherData = [new OtherDataItem("MemberSource", "note") { Fact = retry }] };

        var hint = (await HintsOfAsync("ReadFile", view)).Single();

        Assert.That(hint.Tool, Is.EqualTo("ReadFile"));
        Assert.That(hint.Arguments!["preferredTarget"].ToString(), Is.EqualTo("class"));
    }

    private static async Task<IReadOnlyList<ResponseHint>> HintsOfAsync(string toolName, object payload)
    {
        OperationContext.Set(new ToolCallContext(null, null, toolName, null, 0)
        {
            Arguments = new Dictionary<string, JsonElement>
            {
                ["query"] = JsonSerializer.SerializeToElement("Probe"),
                ["hasAttribute"] = JsonSerializer.SerializeToElement("Marker"),
            },
        });
        var marshaller = new RenderingResultMarshaller(
            new PassThroughMarshaller(),
            new FactRenderDispatcher(new IFactRenderer[] { new RetryInputsHintRenderer(), new UndoChangeHintRenderer(), new NameSearchHintRenderer() }),
            null);

        var rendered = (SentinelCallToolResult<object>)(await marshaller.MarshalAsync(
            toolName, null!, SentinelCallToolResult<object>.Ok(payload), typeof(SentinelCallToolResult<object>), SentinelToolFactory.WireSerializerOptions, CancellationToken.None))!;

        Assert.That(rendered.Hints, Is.Not.Null);
        return rendered.Hints!;
    }

    private sealed class PassThroughMarshaller : IToolResultMarshaller
    {
        public ValueTask<object?> MarshalAsync(
            string toolName, MethodInfo method, object? result, Type? returnType, JsonSerializerOptions serializerOptions, CancellationToken cancellationToken) =>
            new(result);
    }
}
