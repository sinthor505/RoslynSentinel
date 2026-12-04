using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core;

namespace RoslynSentinel.Tests.Server;

// Step 7 (D29): ToResultError copies a ToolException's facts onto the ResultError. Only Facts is asserted here; the mapper still
// renders the message until Step 8, which adds the message assert.
[TestFixture]
public class ToolErrorMapperFactsTests
{
    [Test]
    public void ToResultError_CopiesFactsWithoutRendering()
    {
        var fact = new ThreadSafetyHint(ThreadSafetyHintKey.MethodHasNoBlockBody, "Order.cs", "Total");
        var exception = new ToolInvalidArgumentException("the method has no block body") { Facts = [fact] };

        var result = ToolErrorMapper.ToResultError(exception, null!, "ThreadSafety test");

        Assert.That(result.Facts, Is.EqualTo(new IEngineHint[] { fact }));
    }
}
