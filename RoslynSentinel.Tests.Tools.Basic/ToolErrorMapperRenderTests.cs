using RoslynSentinel.Common;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core;

namespace RoslynSentinel.Tests.Tools.Basic;

// Not parallel: both test assemblies set Parallelizable(ParallelScope.Fixtures), and HintRenderContext.Current is an AsyncLocal.
// SetUp saves the previous value and clears it; each test sets its own value; TearDown restores the saved value.
[TestFixture]
[NonParallelizable]
public class ToolErrorMapperRenderTests
{
    private const string Context = "Test call";

    private Func<string, bool>? _previousRenderContext;

    [SetUp]
    public void SaveRenderContext()
    {
        _previousRenderContext = HintRenderContext.Current;
        HintRenderContext.Current = null;
    }

    [TearDown]
    public void RestoreRenderContext()
    {
        HintRenderContext.Current = _previousRenderContext;
    }

    [Test]
    public void ToResultError_AppendsRenderedFact()
    {
        var ex = new ToolNotFoundException("m") { EngineHints = [MethodHasNoBlockBodyFact()] };
        var kernel = ToolErrorDetail.ToResultError(ex, Context);

        var mapped = ToolErrorMapper.ToResultError(ex, null!, Context);

        var sentence = HintDiscovery.RenderHints(ex.EngineHints)[0];
        Assert.That(mapped.Message, Is.EqualTo(kernel.Message + " " + sentence), "the rendered fact is appended to the kernel message after one space");
        Assert.That(mapped.ErrorCode, Is.EqualTo(ex.ErrorCode), "the code is the exception's code");
    }

    [Test]
    public void ToResultError_NoHints_EqualsKernel()
    {
        var ex = new ToolNotFoundException("m");
        var kernel = ToolErrorDetail.ToResultError(ex, Context);

        var mapped = ToolErrorMapper.ToResultError(ex, null!, Context);

        Assert.That(mapped.ErrorCode, Is.EqualTo(kernel.ErrorCode), "code");
        Assert.That(mapped.Message, Is.EqualTo(kernel.Message), "message");
        Assert.That(mapped.Detail, Is.EqualTo(kernel.Detail), "detail");
    }

    [Test]
    public void ToResultError_RestrictedSurface_OmitsSentence()
    {
        HintRenderContext.Current = toolName => toolName != "GetMethodSource";
        var ex = new ToolNotFoundException("m") { EngineHints = [MethodHasNoBlockBodyFact()] };
        var kernel = ToolErrorDetail.ToResultError(ex, Context);

        var mapped = ToolErrorMapper.ToResultError(ex, null!, Context);

        Assert.That(mapped.Message, Is.EqualTo(kernel.Message), "a not-callable tool drops its sentence, so the message is the kernel message");
    }

    [Test]
    public void ToErrorMessage_AppendsRenderedFact()
    {
        var ex = new ToolNotFoundException("m") { EngineHints = [MethodHasNoBlockBodyFact()] };
        var kernel = ToolErrorDetail.ToErrorMessage(ex, Context);

        var message = ToolErrorMapper.ToErrorMessage(ex, null!, Context);

        var sentence = HintDiscovery.RenderHints(ex.EngineHints)[0];
        Assert.That(message, Is.EqualTo(kernel + " " + sentence), "the string form appends the rendered fact the same way");
    }

    private static ThreadSafetyHint MethodHasNoBlockBodyFact() =>
        new(ThreadSafetyHintKey.MethodHasNoBlockBody, "Sample.cs", "Run");
}
