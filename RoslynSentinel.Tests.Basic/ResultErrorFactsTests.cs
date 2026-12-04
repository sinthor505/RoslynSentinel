using System.Text.Json;
using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Tests.Engines.Basic;

// Step 7 (D24, D27): ResultError.Facts is engine-side only. Its wire shape must stay exactly the four pre-existing properties.
[TestFixture]
public class ResultErrorFactsTests
{
    [Test]
    public void Facts_AreNotSerialized()
    {
        var error = new ResultError(
            ToolErrorCode.InvalidArgument,
            "message text",
            "detail text",
            new List<object> { "candidate" })
        {
            Facts = [new StubFact()],
        };
        Assert.That(error.Facts, Is.Not.Empty, "the fixture must carry a fact, or the test proves nothing");

        var json = JsonSerializer.Serialize(error, SentinelToolFactory.WireSerializerOptions);
        using var doc = JsonDocument.Parse(json);
        var names = doc.RootElement.EnumerateObject().Select(property => property.Name).ToList();

        Assert.That(names, Is.EquivalentTo(new[] { "errorCode", "message", "detail", "structuredDetail" }), json);
    }

    private sealed record StubFact : IEngineHint;
}
