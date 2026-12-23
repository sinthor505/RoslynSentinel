using System.Text.Json;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Server.Advanced.Delivery;

/// <summary>
/// Serializes a tool result that the SDK does not handle itself, and records the envelope on the current call so that
/// later stages can read the response without parsing the wire text back.
/// </summary>
public static class EnvelopeWire
{
    /// <summary>
    /// Serializes <paramref name="result"/> with <paramref name="options"/> via <c>GetTypeInfo(typeof(object))</c>, the
    /// SDK's own default branch. When the result is an <see cref="IErrorItemsEnvelope"/> and a <see cref="OperationContext"/>
    /// is current, the envelope is stored on that context first; the last write wins. With no context, it only serializes.
    /// </summary>
    public static string Serialize(object result, JsonSerializerOptions options)
    {
        if (result is IErrorItemsEnvelope envelope && ToolCallContext.Current is { } context)
        {
            context.Response = envelope;
        }

        return JsonSerializer.Serialize(result, options.GetTypeInfo(typeof(object)));
    }
}
