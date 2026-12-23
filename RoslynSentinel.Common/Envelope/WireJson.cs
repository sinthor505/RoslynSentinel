using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RoslynSentinel.Common.Envelope;

/// <summary>
/// The one definition of the wire serializer settings that need no SDK type. <c>SentinelToolFactory</c> copies these
/// settings onto the SDK's default options, and <c>ContentBudget.WireLength</c> measures with <see cref="Options"/>.
/// </summary>
public static class WireJson
{
    /// <summary>
    /// Null properties are omitted, and the encoder is relaxed so a quote reaches the model literally instead of as an
    /// escape. Read-only.
    /// </summary>
    public static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        JsonSerializerOptions options = new()
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
        };
        // The SDK's McpJsonUtilities.DefaultOptions carries exactly one converter: a plain JsonStringEnumConverter (no naming
        // policy, so enum names keep their declared casing). Same here, so enums are strings on the wire and in WireLength.
        options.Converters.Add(new JsonStringEnumConverter());
        options.MakeReadOnly();
        return options;
    }
}
