using System.Reflection;
using System.Text.Json;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// A success payload whose OtherData entry carries a typed fact renders that fact as one NextCall hint through the
/// rendering marshaller, and the wire form gains no fact or facts key (the Fact property is not serialized).
/// Asserts structured fields only (Kind, Tool, Arguments) and the property names of the serialized JSON.
/// </summary>
[TestFixture]
public class FactCarrierTests
{
    [Test]
    public async Task OtherDataFact_RendersAsHint()
    {
        var payload = new ApplyChangesResult(
            IsError: false,
            SucceededFiles: new(),
            FailedFiles: new(),
            Summary: "Applied",
            OtherData: [new OtherDataItem("Member", "m") { Fact = new ReadTargetHint("Sample.cs") }]);
        var result = new SentinelCallToolResult<ApplyChangesResult> { SuccessData = payload };

        var rendered = await RenderedAsync(result);

        Assert.That(rendered.IsError, Is.False);
        var hints = rendered.Hints;
        Assert.That(hints, Is.Not.Null);
        Assert.That(hints!, Has.Count.EqualTo(1));
        Assert.That(hints![0].Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(hints[0].Tool, Is.EqualTo("ReadFile"));
        Assert.That(hints[0].Arguments, Has.Count.EqualTo(1));
        Assert.That(hints[0].Arguments!["filePath"], Is.EqualTo("Sample.cs"));

        var names = PropertyNames(JsonSerializer.SerializeToElement(rendered, SentinelToolFactory.WireSerializerOptions)).ToList();
        Assert.That(names, Does.Not.Contain("fact"));
        Assert.That(names, Does.Not.Contain("facts"));
    }

    // Routes a success result through the rendering marshaller over a pass-through inner marshaller, with a null surface
    // (every tool callable) and ReadTargetHintRenderer in the dispatcher.
    private static async Task<SentinelCallToolResult<ApplyChangesResult>> RenderedAsync(SentinelCallToolResult<ApplyChangesResult> result)
    {
        var marshaller = new RenderingResultMarshaller(
            new PassThroughMarshaller(),
            new FactRenderDispatcher(new IFactRenderer[] { new ReadTargetHintRenderer() }),
            null);
        var rendered = await marshaller.MarshalAsync(
            "Member", null!, result, typeof(SentinelCallToolResult<ApplyChangesResult>), SentinelToolFactory.WireSerializerOptions, CancellationToken.None);
        return (SentinelCallToolResult<ApplyChangesResult>)rendered!;
    }

    private static IEnumerable<string> PropertyNames(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                yield return property.Name;
                foreach (var name in PropertyNames(property.Value))
                {
                    yield return name;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                foreach (var name in PropertyNames(item))
                {
                    yield return name;
                }
            }
        }
    }

    private sealed class PassThroughMarshaller : IToolResultMarshaller
    {
        public ValueTask<object?> MarshalAsync(
            string toolName, MethodInfo method, object? result, Type? returnType, JsonSerializerOptions serializerOptions, CancellationToken cancellationToken) =>
            new(result);
    }
}
