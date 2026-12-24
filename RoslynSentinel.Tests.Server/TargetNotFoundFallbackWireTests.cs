using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// T8 (plan_dead_end_checks Step 7b): a not-found with a symbol kind and no specific fact gets one fallback Search hint,
/// both when it is thrown inside ToolCall.RunAsync (marshalled by RenderingResultMarshaller) and when it escapes a tool call
/// (CallToolFailureHandler.ToFailureResult). A not-found that carries a specific fact that renders a hint gets no fallback.
/// Asserts the hint Tool and argument values only, never wording.
/// </summary>
[TestFixture]
public class TargetNotFoundFallbackWireTests
{
    private const string ToolName = "GetMethodSource";
    private const string MissingName = "Qzxvbnm";
    private const string SourcePath = "Counter.cs";

    private ServiceProvider _provider = null!;
    private FactRenderDispatcher _dispatcher = null!;

    [SetUp]
    public void SetUp()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRendering();
        _provider = services.BuildServiceProvider();
        _dispatcher = _provider.GetRequiredService<FactRenderDispatcher>();
    }

    [TearDown]
    public void TearDown() => _provider.Dispose();

    [Test]
    public async Task ToolCallNotFound_SymbolKind_GetsSearchHint()
    {
        var result = await ToolCall.RunAsync<object>(ToolName, NullLogger.Instance, () => Task.FromException<object>(SymbolMiss()));
        var rendered = await RenderedAsync(result);

        Assert.That(rendered.IsError, Is.True);
        Assert.That(rendered.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(rendered.Hints, Has.Count.EqualTo(1), "the fallback is the only hint");
        Assert.That(rendered.Hints![0].Tool, Is.EqualTo("Search"));
        Assert.That(rendered.Hints[0].Arguments!["query"], Is.EqualTo(MissingName), "the search query is the missing name");
    }

    [Test]
    public async Task NotFoundWithSpecificFact_NoFallback()
    {
        var specific = new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, SourcePath);
        var miss = new NotFoundException("missing", MissingTargetKinds.Method, MissingName) { Facts = [specific] };
        var result = await ToolCall.RunAsync<object>(ToolName, NullLogger.Instance, () => Task.FromException<object>(miss));
        var rendered = await RenderedAsync(result);

        Assert.That(rendered.Hints, Has.Count.EqualTo(1), "the specific fact renders its own hint and suppresses the fallback");
        Assert.That(rendered.Hints![0].Tool, Is.EqualTo("GetFileOutline"));
        Assert.That(rendered.Hints.Select(h => h.Tool), Has.None.EqualTo("Search"), "no fallback duplicate");
    }

    [Test]
    public void EscapingNotFound_GetsFallbackHint()
    {
        CallToolResult result = CallToolFailureHandler.ToFailureResult(SymbolMiss(), ToolName, _provider);

        JsonObject body = JsonNode.Parse(TextOf(result))!.AsObject();
        JsonArray hints = body["hints"]!.AsArray();
        Assert.That(hints, Has.Count.EqualTo(1), "the fallback is the only hint");
        Assert.That(hints[0]!["tool"]!.GetValue<string>(), Is.EqualTo("Search"));
        Assert.That(hints[0]!["arguments"]!["query"]!.GetValue<string>(), Is.EqualTo(MissingName), "the search query is the missing name");
    }

    private static NotFoundException SymbolMiss() => new("missing", MissingTargetKinds.Method, MissingName);

    private static string TextOf(CallToolResult result) =>
        string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text));

    // Routes a returned result through the rendering marshaller over a pass-through inner marshaller, as the other wire tests do,
    // with the dispatcher AddRendering() registers.
    private async Task<SentinelCallToolResult<object>> RenderedAsync(SentinelCallToolResult<object> result)
    {
        var marshaller = new RenderingResultMarshaller(new PassThroughMarshaller(), _dispatcher, null);
        var rendered = await marshaller.MarshalAsync(
            ToolName, null!, result, typeof(SentinelCallToolResult<object>), SentinelToolFactory.WireSerializerOptions, CancellationToken.None);
        return (SentinelCallToolResult<object>)rendered!;
    }

    private sealed class PassThroughMarshaller : IToolResultMarshaller
    {
        public ValueTask<object?> MarshalAsync(
            string toolName, MethodInfo method, object? result, Type? returnType, JsonSerializerOptions serializerOptions, CancellationToken cancellationToken) =>
            new(result);
    }
}
