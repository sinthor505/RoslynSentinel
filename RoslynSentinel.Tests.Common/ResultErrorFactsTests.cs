using System.Text.Json;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Common;

// Step 7 (D24, D27): ResultError.Facts is engine-side only. Its wire shape must stay exactly the four pre-existing properties.
[TestFixture]
public class ResultErrorFactsTests
{
    [Test]
    public void Facts_AreNotSerialized()
    {
        var error = new ResultError(
            FailureCode.InvalidArgument,
            "message text",
            "detail text",
            new List<object> { "candidate" })
        {
            Facts = [new StubFact()],
        };
        Assert.That(error.Facts, Is.Not.Empty, "the fixture must carry a fact, or the test proves nothing");

        var json = JsonSerializer.Serialize(error, RoslynSentinel.Common.Envelope.WireJson.Options);
        using var doc = JsonDocument.Parse(json);
        var names = doc.RootElement.EnumerateObject().Select(property => property.Name).ToList();

        Assert.That(names, Is.EquivalentTo(new[] { "errorCode", "message", "detail", "structuredDetail" }), json);
    }

    private sealed record StubFact : IEngineHint;
}
