using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Rendering;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Tools.Core;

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
        var exception = new InvalidArgumentException("the method has no block body") { Facts = [fact] };

        var result = ToolErrorMapper.ToResultError(exception, null!, "ThreadSafety test");

        Assert.That(result.Facts, Is.EqualTo(new IEngineHint[] { fact }));
        Assert.That(result.Message, Does.Not.Contain(ThreadSafetyHintRenderer.Purpose));
    }

    [Test]
    public void CarriedError_KeepsFactsAndTrace()
    {
        var fact = new ThreadSafetyHint(ThreadSafetyHintKey.MethodHasNoBlockBody, "Order.cs", "Total");
        var trace = new ResolutionTrace("Resolver", "Path", "Criteria", 2, "Outcome", null, []);
        var error = new ResultError(FailureCode.NotFound, "carried error message") { Facts = [fact], Trace = trace };

        var result = ToolErrorMapper.ToResultError(new ResultErrorException(error), "ctx");

        Assert.That(result, Is.SameAs(error));
        Assert.That(result.Facts, Is.EqualTo(new IEngineHint[] { fact }));
        Assert.That(result.Trace, Is.SameAs(trace));
    }
}
