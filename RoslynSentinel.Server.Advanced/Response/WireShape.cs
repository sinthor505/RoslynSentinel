using System.Text.Json;
using System.Text.Json.Nodes;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.Utilities;

namespace RoslynSentinel.Server.Advanced.Response;

/// <summary>
/// The key layout of a response body on the wire: an ordered list of transforms run over the finished body. The default
/// shape has none, so its bodies are never parsed or rewritten.
/// </summary>
public abstract class WireShape
{
    private static readonly WireShape DefaultInstance = new DefaultWireShape();
    private static readonly WireShape SingleDataInstance = new SingleDataWireShape();

    /// <summary>The transforms in the order they run; each takes the body and the tool name.</summary>
    public abstract IReadOnlyList<Action<JsonObject, string?>> Transforms { get; }

    /// <summary>The shape for <paramref name="kind"/>.</summary>
    public static WireShape For(WireShapeKind kind) => kind == WireShapeKind.SingleData ? SingleDataInstance : DefaultInstance;

    /// <summary>
    /// Runs the transforms over the first text block of <paramref name="result"/>. A shape without transforms, and a text
    /// that is not a JSON object, leave the result unchanged. The protocol <c>IsError</c> is never touched.
    /// </summary>
    public void Apply(CallToolResult result, string? toolName)
    {
        if (Transforms.Count == 0)
        {
            return;
        }

        var block = result.Content?.OfType<TextContentBlock>().FirstInOrderOrDefault();
        if (block?.Text is not { } text || !text.AsSpan().TrimStart().StartsWith("{"))
        {
            return;
        }

        JsonObject? body;
        try
        {
            body = JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException)
        {
            return;
        }

        if (body is null)
        {
            return;
        }

        foreach (var transform in Transforms)
        {
            transform(body, toolName);
        }

        block.Text = body.ToJsonString(SharedJsonOptions.Compact);
    }

    private sealed class DefaultWireShape : WireShape
    {
        public override IReadOnlyList<Action<JsonObject, string?>> Transforms => [];
    }
}
