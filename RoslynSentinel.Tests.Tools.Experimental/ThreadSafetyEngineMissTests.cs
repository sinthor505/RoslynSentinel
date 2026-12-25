using System.Reflection;
using System.Text.Json;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Server;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Tools.Experimental;

/// <summary>
/// Lookup misses of ThreadSafetyEngine reached through CodeTransformTools (make_method_thread_safe and convert_lock_to_semaphore_slim,
/// plan_not_found_error_orientation Step 5e): a near method name gives the ranked retry, no near name gives the no-similar-name fact and a
/// GetFileOutline option, and an expression-bodied method states the body fact. The code stays NotFound and nothing is transformed.
/// The "containing type not found" sites (:46 and :123) are not reachable: a method declaration always sits inside a type.
/// </summary>
[TestFixture]
[Category("CodeTransformTools")]
[Category("MessageTextSubject")]
public class ThreadSafetyEngineMissTests : CodeTransformMissFixtureBase
{
    private const string Counter = """
        public class Counter
        {
            private readonly object _gate = new();
            private int _n;

            public void Increment() { lock (_gate) { _n++; } }

            public int Read() => _n;
        }
        """;

    // Routes a miss through the rendering decorator (the marshaller the server registers in mode on), over a pass-through inner
    // marshaller so the envelope comes back unserialized.
    private static async Task<SentinelCallToolResult<object>> RenderedAsync(SentinelCallToolResult<object> miss)
    {
        var marshaller = new RenderingResultMarshaller(
            new PassThroughMarshaller(),
            new FactRenderDispatcher(new IFactRenderer[]
            {
                new ThreadSafetyHintRenderer(), new DocHintRenderer(), new DeclarationNotFoundHintRenderer(), new TargetNotFoundHintRenderer(),
            }),
            null);
        var rendered = await marshaller.MarshalAsync(
            "ApplyMethodCodeTransform", null!, miss, typeof(SentinelCallToolResult<object>), SentinelToolFactory.WireSerializerOptions, CancellationToken.None);
        return (SentinelCallToolResult<object>)rendered!;
    }

    private sealed class PassThroughMarshaller : IToolResultMarshaller
    {
        public ValueTask<object?> MarshalAsync(
            string toolName, MethodInfo method, object? result, Type? returnType, JsonSerializerOptions serializerOptions, CancellationToken cancellationToken) =>
            new(result);
    }

    [Test]
    public async Task MakeMethodThreadSafe_NearMethodName_OffersTheRankedRetry()
    {
        var path = SetSource("Counter.cs", Counter);

        var miss = await Tools.ApplyMethodCodeTransform("miss test", path, "Incrment", "make_method_thread_safe");
        var engineMessage = AssertNotFound(miss);
        var rendered = await RenderedAsync(miss);

        Assert.That(rendered.ErrorData?.Message, Is.EqualTo(engineMessage), "the engine message is not rewritten");
        Assert.That(rendered.ErrorData?.Message, Does.Contain("Method 'Incrment' was not found in"));
        await RefusalRetryCallAssertions.AssertRetryCallAsync(miss, "ApplyMethodCodeTransform", "methodName", path, "Incrment", "Increment", "make_method_thread_safe");
        Assert.That(rendered.Hints, Has.Count.EqualTo(1), "the only hint is the fallback Search: no declaration or thread-safety fact renders on this miss");
        Assert.That(rendered.Hints![0].Tool, Is.EqualTo("Search"));
        Assert.That(rendered.Hints[0].Arguments!["query"], Is.EqualTo("Incrment"), "the search query is the missing name");
    }

    [Test]
    public async Task MakeMethodThreadSafe_NoSimilarMethodName_StatesTheFact()
    {
        var path = SetSource("Counter.cs", Counter);

        var miss = await Tools.ApplyMethodCodeTransform("miss test", path, "Qzxvbnm", "make_method_thread_safe");
        var engineMessage = AssertNotFound(miss);
        var rendered = await RenderedAsync(miss);

        Assert.That(rendered.ErrorData?.Message, Is.EqualTo(engineMessage), "the engine message is not rewritten");
        Assert.That(rendered.ErrorData?.Message, Does.Contain("has a similar name to 'Qzxvbnm'"));
        DeclarationNotFoundAssert.HasHint(miss.ErrorData!.Facts, DeclarationNotFoundHintKey.NoSimilarName, path);
        Assert.That(rendered.Hints, Has.Count.EqualTo(1), "the declaration fact renders its GetFileOutline hint, which suppresses the fallback Search");
        Assert.That(rendered.Hints![0].Tool, Is.EqualTo("GetFileOutline"));
        Assert.That(rendered.Hints.Select(h => h.Tool), Has.None.EqualTo("Search"), "no fallback Search duplicate");
    }

    [Test]
    public async Task ConvertLockToSemaphoreSlim_NearMethodName_OffersTheRankedRetry()
    {
        var path = SetSource("Counter.cs", Counter);

        var miss = await Tools.ApplyMethodCodeTransform("miss test", path, "Incrment", "convert_lock_to_semaphore_slim");
        var engineMessage = AssertNotFound(miss);
        var rendered = await RenderedAsync(miss);

        Assert.That(rendered.ErrorData?.Message, Is.EqualTo(engineMessage), "the engine message is not rewritten");
        Assert.That(rendered.ErrorData?.Message, Does.Contain("Method 'Incrment' was not found in"));
        await RefusalRetryCallAssertions.AssertRetryCallAsync(miss, "ApplyMethodCodeTransform", "methodName", path, "Incrment", "Increment", "convert_lock_to_semaphore_slim");
        Assert.That(rendered.Hints, Has.Count.EqualTo(1), "the only hint is the fallback Search: no declaration or thread-safety fact renders on this miss");
        Assert.That(rendered.Hints![0].Tool, Is.EqualTo("Search"));
        Assert.That(rendered.Hints[0].Arguments!["query"], Is.EqualTo("Incrment"), "the search query is the missing name");
    }

    [Test]
    public async Task ConvertLockToSemaphoreSlim_NoSimilarMethodName_StatesTheFact()
    {
        var path = SetSource("Counter.cs", Counter);

        var miss = await Tools.ApplyMethodCodeTransform("miss test", path, "Qzxvbnm", "convert_lock_to_semaphore_slim");
        var engineMessage = AssertNotFound(miss);
        var rendered = await RenderedAsync(miss);

        Assert.That(rendered.ErrorData?.Message, Is.EqualTo(engineMessage), "the engine message is not rewritten");
        Assert.That(rendered.ErrorData?.Message, Does.Contain("has a similar name to 'Qzxvbnm'"));
        DeclarationNotFoundAssert.HasHint(miss.ErrorData!.Facts, DeclarationNotFoundHintKey.NoSimilarName, path);
        Assert.That(rendered.Hints, Has.Count.EqualTo(1), "the declaration fact renders its GetFileOutline hint, which suppresses the fallback Search");
        Assert.That(rendered.Hints![0].Tool, Is.EqualTo("GetFileOutline"));
        Assert.That(rendered.Hints.Select(h => h.Tool), Has.None.EqualTo("Search"), "no fallback Search duplicate");
    }

    [Test]
    public async Task ConvertLockToSemaphoreSlim_ExpressionBodiedMethod_StatesTheBodyFactAndOffersTheSource()
    {
        var path = SetSource("Counter.cs", Counter);

        var miss = await Tools.ApplyMethodCodeTransform("miss test", path, "Read", "convert_lock_to_semaphore_slim");
        var engineMessage = AssertNotFound(miss);
        var rendered = await RenderedAsync(miss);

        Assert.That(rendered.ErrorData?.Message, Is.EqualTo(engineMessage), "the engine message is not rewritten");
        Assert.That(rendered.ErrorData?.Message, Does.Contain("Method 'Read' in"));
        Assert.That(rendered.ErrorData?.Message, Does.Contain("has no block body"));
        Assert.That(rendered.Hints, Has.Count.EqualTo(1));
        var call = rendered.Hints![0];
        Assert.That(call.Tool, Is.EqualTo("GetMethodSource"));
        Assert.That(call.Arguments!["filePath"], Is.EqualTo(path));
        Assert.That(call.Arguments["methodName"], Is.EqualTo("Read"));
    }

    [Test]
    public async Task ConvertLockToSemaphoreSlim_ExpressionBodiedMethod_CarriesTheBodyCallOnceInHints()
    {
        var path = SetSource("Counter.cs", Counter);

        var miss = await Tools.ApplyMethodCodeTransform("miss test", path, "Read", "convert_lock_to_semaphore_slim");
        var engineMessage = AssertNotFound(miss);
        var rendered = await RenderedAsync(miss);

        Assert.That(rendered.ErrorData?.Message, Is.EqualTo(engineMessage), "the engine message is not rewritten");
        Assert.That(rendered.ErrorData?.Message, Does.Contain("holds no lock statement to convert."));
        Assert.That(rendered.Hints, Has.Count.EqualTo(1), "the body fact is carried once, in hints");
        Assert.That(rendered.Hints![0].Tool, Is.EqualTo("GetMethodSource"));
        Assert.That(rendered.Hints[0].Arguments!["methodName"], Is.EqualTo("Read"));
    }
}
