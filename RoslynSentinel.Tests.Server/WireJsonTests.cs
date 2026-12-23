using System.Text.Json;

using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// <see cref="WireJson.Options"/> must serialize exactly like the SDK-built <see cref="SentinelToolFactory.WireSerializerOptions"/>,
/// so the wire JSON does not change when a caller moves between the two.
/// </summary>
[TestFixture]
[Category("WireJson")]
public class WireJsonTests
{
    private sealed record EnvelopeLike(string Status, int Count, string? Hint, IReadOnlyList<string> Lines);

    private sealed record NullHeavy(string? A, int? B, string? C, bool? D, EnvelopeLike? Nested);

    private enum SampleKind { Info, NeedsAttention }

    private sealed record EnumBearing(SampleKind Kind, SampleKind? OptionalKind, SampleKind? Missing, IReadOnlyList<SampleKind> Kinds);

    private static void AssertSameWire<T>(T value)
    {
        string ours = JsonSerializer.Serialize(value, WireJson.Options);
        string sdk = JsonSerializer.Serialize(value, SentinelToolFactory.WireSerializerOptions);

        Assert.That(ours, Is.EqualTo(sdk));
    }

    [Test]
    public void SerializesLikeSdkWireOptions()
    {
        AssertSameWire(new EnvelopeLike("ok", 2, null, new[] { "a", "b" }));
        AssertSameWire(new NullHeavy(null, null, null, null, null));
        AssertSameWire(new NullHeavy("x", 3, null, false, new EnvelopeLike("error", 0, "retry", Array.Empty<string>())));
        AssertSameWire("caf\u00e9 <b> & \u4e2d\u6587 \u0027");
        AssertSameWire(new EnumBearing(SampleKind.Info, SampleKind.NeedsAttention, null, new[] { SampleKind.NeedsAttention }));
    }

    [Test]
    public void EnumsAreStrings_KeepingDeclaredCasing()
    {
        string json = JsonSerializer.Serialize(new EnumBearing(SampleKind.Info, SampleKind.NeedsAttention, null, Array.Empty<SampleKind>()), WireJson.Options);

        Assert.That(json, Is.EqualTo("{\"kind\":\"Info\",\"optionalKind\":\"NeedsAttention\",\"kinds\":[]}"));
    }
}
