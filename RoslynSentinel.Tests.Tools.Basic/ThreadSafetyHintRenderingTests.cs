using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Tests.Tools.Basic;

// Not parallel: both test assemblies set Parallelizable(ParallelScope.Fixtures), and HintRenderContext.Current is an AsyncLocal.
// SetUp saves the previous value; each test sets its own value; TearDown restores the saved value.
[TestFixture]
[NonParallelizable]
public class ThreadSafetyHintRenderingTests
{
    private Func<string, bool>? _previousRenderContext;

    [SetUp]
    public void SaveRenderContext()
    {
        _previousRenderContext = HintRenderContext.Current;
    }

    [TearDown]
    public void RestoreRenderContext()
    {
        HintRenderContext.Current = _previousRenderContext;
    }

    [Test]
    public void Render_Callable_StartsWithCallFragment()
    {
        HintRenderContext.Current = _ => true;
        var fact = new ThreadSafetyHint(ThreadSafetyHintKey.MethodHasNoBlockBody, "Sample.cs", "Run");
        var callFragment = ToolCallHint.Call("GetMethodSource", ("filePath", "Sample.cs"), ("methodName", "Run"));

        var rendered = new ThreadSafetyHintRendering().Render(fact);

        Assert.That(rendered, Does.StartWith(callFragment), "the sentence begins with the GetMethodSource call");
        Assert.That(rendered!.Length, Is.GreaterThan(callFragment.Length), "the sentence carries a tail after the call");
    }

    [Test]
    public void Render_NotCallable_ReturnsNull()
    {
        HintRenderContext.Current = toolName => toolName != "GetMethodSource";
        var fact = new ThreadSafetyHint(ThreadSafetyHintKey.MethodHasNoBlockBody, "Sample.cs", "Run");

        var rendered = new ThreadSafetyHintRendering().Render(fact);

        Assert.That(rendered, Is.Null, "the renderer returns null when GetMethodSource is not callable");
    }

    [Test]
    public void Render_UnknownKey_ReturnsNull()
    {
        HintRenderContext.Current = _ => true;
        var fact = new ThreadSafetyHint((ThreadSafetyHintKey)999, "Sample.cs", "Run");

        var rendered = new ThreadSafetyHintRendering().Render(fact);

        Assert.That(rendered, Is.Null, "a key the renderer does not handle yields no sentence");
    }
}
