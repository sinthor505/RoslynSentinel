using System.Reflection;
using System.Text.Json;

using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Rendering;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Lookup misses of ThreadSafetyEngine reached through CodeTransformTools (make_method_thread_safe and convert_lock_to_semaphore_slim,
/// plan_not_found_error_orientation Step 5e): a near method name gives the ranked retry, no near name gives the no-similar-name fact and a
/// GetFileOutline option, and an expression-bodied method states the body fact. The code stays NotFound and nothing is transformed.
/// The "containing type not found" sites (:46 and :123) are not reachable: a method declaration always sits inside a type.
/// </summary>
[TestFixture]
[Category("CodeTransformTools")]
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
            new FactRenderDispatcher(new IFactRenderer[] { new ThreadSafetyHintRenderer(), new DocHintRenderer() }),
            null);
        var rendered = await marshaller.MarshalAsync(
            "ApplyMethodCodeTransform", null!, miss, typeof(SentinelCallToolResult<object>), SentinelToolFactory.WireSerializerOptions, CancellationToken.None);
        return (SentinelCallToolResult<object>)rendered!;
    }

    // The sentence the thread-safety fact for this method renders to, built from the renderer's own output.
    private static string Sentence(string path, string methodName) => CallBuilder.Format(
        ((IFactRenderer)new ThreadSafetyHintRenderer()).Render(
            new ThreadSafetyHint(ThreadSafetyHintKey.MethodHasNoBlockBody, path, methodName),
            new RenderContext("ApplyMethodCodeTransform", _ => true)).Single());

    private static int Occurrences(string text, string value) => text.Split(value, StringSplitOptions.None).Length - 1;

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

        var message = AssertNotFound(await RenderedAsync(await Tools.ApplyMethodCodeTransform("miss test", path, "Incrment", "make_method_thread_safe")));

        Assert.That(message, Does.Contain("Method 'Incrment' was not found in"));
        Assert.That(message, Does.Contain("Did you mean 'Increment'? Retry with methodName: 'Increment'."));
    }

    [Test]
    public async Task MakeMethodThreadSafe_NoSimilarMethodName_StatesTheFactAndOffersTheOutline()
    {
        var path = SetSource("Counter.cs", Counter);

        var message = AssertNotFound(await RenderedAsync(await Tools.ApplyMethodCodeTransform("miss test", path, "Qzxvbnm", "make_method_thread_safe")));

        Assert.That(message, Does.Contain("has a similar name to 'Qzxvbnm'"));
        Assert.That(message, Does.Contain("GetFileOutline("));
    }

    [Test]
    public async Task ConvertLockToSemaphoreSlim_NearMethodName_OffersTheRankedRetry()
    {
        var path = SetSource("Counter.cs", Counter);

        var message = AssertNotFound(await RenderedAsync(await Tools.ApplyMethodCodeTransform("miss test", path, "Incrment", "convert_lock_to_semaphore_slim")));

        Assert.That(message, Does.Contain("Method 'Incrment' was not found in"));
        Assert.That(message, Does.Contain("Did you mean 'Increment'? Retry with methodName: 'Increment'."));
    }

    [Test]
    public async Task ConvertLockToSemaphoreSlim_NoSimilarMethodName_StatesTheFactAndOffersTheOutline()
    {
        var path = SetSource("Counter.cs", Counter);

        var message = AssertNotFound(await RenderedAsync(await Tools.ApplyMethodCodeTransform("miss test", path, "Qzxvbnm", "convert_lock_to_semaphore_slim")));

        Assert.That(message, Does.Contain("has a similar name to 'Qzxvbnm'"));
        Assert.That(message, Does.Contain("GetFileOutline("));
    }

    [Test]
    public async Task ConvertLockToSemaphoreSlim_ExpressionBodiedMethod_StatesTheBodyFactAndOffersTheSource()
    {
        var path = SetSource("Counter.cs", Counter);

        var message = AssertNotFound(await RenderedAsync(await Tools.ApplyMethodCodeTransform("miss test", path, "Read", "convert_lock_to_semaphore_slim")));

        Assert.That(message, Does.Contain("Method 'Read' in"));
        Assert.That(message, Does.Contain("has no block body"));
        Assert.That(message, Does.Contain("GetMethodSource("));
    }

    [Test]
    public async Task ConvertLockToSemaphoreSlim_ExpressionBodiedMethod_PinsFullSentence()
    {
        var path = SetSource("Counter.cs", Counter);

        var message = AssertNotFound(await RenderedAsync(await Tools.ApplyMethodCodeTransform("miss test", path, "Read", "convert_lock_to_semaphore_slim")));

        Assert.That(message, Does.Contain("holds no lock statement to convert."));
        Assert.That(message, Does.EndWith(Sentence(path, "Read")));
        Assert.That(Occurrences(message, Sentence(path, "Read")), Is.EqualTo(1), "the sentence is appended exactly once");
    }
}
