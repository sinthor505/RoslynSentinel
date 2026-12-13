using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Rendering;
using RoslynSentinel.Services.Core;

namespace RoslynSentinel.Tests.Server;

// Step 7 (D29): ToResultError copies a ToolException's facts onto the ResultError. Step 8: the mapper no longer renders, so the
// message carries no hint sentence.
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
        Assert.That(result.Message, Does.Not.Contain(ThreadSafetyHintRenderer.Purpose));
    }
}
