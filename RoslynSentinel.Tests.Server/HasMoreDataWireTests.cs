using System.Text.Json;

using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class HasMoreDataWireTests
{
    // Absence means "no further pages"; only a true flag costs wire characters.
    [Test]
    public void FalseIsOmitted_TrueIsWritten()
    {
        JsonElement complete = Serialize(hasMoreData: false);
        JsonElement partial = Serialize(hasMoreData: true);

        Assert.That(complete.TryGetProperty("isError", out _), Is.True);
        Assert.That(complete.TryGetProperty("hasMoreData", out _), Is.False);
        Assert.That(partial.TryGetProperty("hasMoreData", out JsonElement flag), Is.True);
        Assert.That(flag.GetBoolean(), Is.True);
    }

    private static JsonElement Serialize(bool hasMoreData) =>
        JsonSerializer.SerializeToElement(
            new SentinelCallToolResult<object> { IsError = false, HasMoreData = hasMoreData },
            SentinelToolFactory.WireSerializerOptions);
}
