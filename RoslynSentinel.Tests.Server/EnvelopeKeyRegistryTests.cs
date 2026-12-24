using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

// Locks the wire key set of the call-tool envelope and of the stamps that splice keys into it. A new top-level key
// must be added to ExpectedKeys on purpose. A new envelope key needs an explicit owner decision
// (docs/current/references/reference_design_review_checklist.md).
[TestFixture]
public sealed class EnvelopeKeyRegistryTests
{
    // Owner-decided top-level keys. Add a key here only after the owner has approved it.
    private static readonly string[] ExpectedKeys =
    [
        "isError",
        "successData",
        "errorData",
        "errorCode",
        "hints",
        "hasMoreData",
        "nextOffset",
        "workspaceVersion",
        "isServerBinaryStale",
        "launchWarning",
        "isSessionHalted",
        "sessionHaltKind",
        "sessionHaltReason",
        "sessionHaltRecovery",
        "message",
        "workspaceStale",
        "workspaceStaleReason",
        "workspaceStaleRecovery",
        "toolCall",
        "ReplaceSnippetLimits",
    ];

    private static readonly Assembly ServerAssembly = typeof(TransportStamp).Assembly;

    [Test]
    public void SerializedKeys_MatchRegistry()
    {
        var keys = SerializedEnvelopeKeys()
            .Concat(ConstKeyValues(typeof(TransportStamp), BindingFlags.Public))
            .Concat(ConstKeyValues(StampType("HaltStamp"), BindingFlags.NonPublic))
            .Concat(ConstKeyValues(StampType("WorkspaceStaleStamp"), BindingFlags.NonPublic))
            .Concat(ConstKeyValues(typeof(ToolCallEcho), BindingFlags.NonPublic))
            .Distinct()
            .ToList();

        Assert.That(keys, Is.EquivalentTo(ExpectedKeys));
    }

    [Test]
    public void OtherDataKey_MatchesCamelCasedPayloadMember()
    {
        Assert.That(
            JsonNamingPolicy.CamelCase.ConvertName(nameof(ResultError.OtherData)),
            Is.EqualTo(WireKeys.OtherData));
    }

    [Test]
    public void WireKeys_EveryValueIsAnEnvelopeOrErrorKey()
    {
        var wireValues = typeof(WireKeys)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();
        Assert.That(wireValues, Is.Not.Empty, "fixture sanity: WireKeys declares string constants");

        // WireKeys.LargeResult is the pointer key the marshaller writes, through WireKeys. It is not an envelope
        // property, so it is excluded from the envelope key check below.
        var envelopeValues = wireValues.Where(v => v != WireKeys.LargeResult).ToList();

        var error = new ResultError(FailureCode.NotFound, "m") { OtherData = [new OtherDataItem("s", "m")] };
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(error, SentinelToolFactory.WireSerializerOptions));
        var topLevelNames = document.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet();

        var unexplained = envelopeValues
            .Where(v => !ExpectedKeys.Contains(v) && !topLevelNames.Contains(v))
            .ToList();
        Assert.That(unexplained, Is.Empty, "every WireKeys value must be an envelope key or an error key");
    }

    // Serialized names of the envelope: [JsonPropertyName] wins, [JsonIgnore] with Condition Always is skipped,
    // everything else is camelCase. Reads the open generic so the base record's members are covered.
    private static IEnumerable<string> SerializedEnvelopeKeys() =>
        typeof(SentinelCallToolResult<>)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p =>
            {
                var ignore = p.GetCustomAttribute<JsonIgnoreAttribute>();
                return ignore is null || ignore.Condition != JsonIgnoreCondition.Always;
            })
            .Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
                ?? JsonNamingPolicy.CamelCase.ConvertName(p.Name));

    // Every literal string field whose name ends in "Key", at the given visibility. Int constants are excluded by type.
    private static IEnumerable<string> ConstKeyValues(Type type, BindingFlags visibility) =>
        type.GetFields(visibility | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string) && f.Name.EndsWith("Key", StringComparison.Ordinal))
            .Select(f => (string)f.GetRawConstantValue()!);

    // The stamp classes are internal, so they are looked up by name in the server assembly.
    private static Type StampType(string simpleName) =>
        ServerAssembly.GetType($"RoslynSentinel.Server.Advanced.{simpleName}", throwOnError: true)!;
}
