using System.Reflection;
using System.Text.Json;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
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
        IReadOnlyList<IEngineHint> facts = [WorkspaceReadNavigationService.HiddenTestRetry()];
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
            new FactRenderDispatcher(new IFactRenderer[] { new RetryInputsHintRenderer(), new UndoChangeHintRenderer() }),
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
