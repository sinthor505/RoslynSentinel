using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Rendering;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class ThreadSafetyHintRendererTests
{
    private static readonly RenderContext CallableContext = new RenderContext(GetMethodSourceCallArgs.ToolName, _ => true);

    [Test]
    public void Render_Callable()
    {
        IFactRenderer renderer = new ThreadSafetyHintRenderer();
        var fact = new ThreadSafetyHint(ThreadSafetyHintKey.MethodHasNoBlockBody, "Src/Sample.cs", "Run");

        var hints = renderer.Render(fact, CallableContext);

        Assert.That(hints, Has.Count.EqualTo(1));
        var hint = hints[0];
        Assert.That(hint.Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(hint.Tool, Is.EqualTo(GetMethodSourceCallArgs.ToolName));
        Assert.That(hint.Arguments, Is.EqualTo(new Dictionary<string, string>
        {
            ["filePath"] = fact.FilePath,
            ["methodName"] = fact.MethodName,
        }));
        Assert.That(hint.Text, Is.EqualTo(ThreadSafetyHintRenderer.Purpose));
    }

    [Test]
    public void Render_ToolNotCallable_ReturnsEmpty()
    {
        IFactRenderer renderer = new ThreadSafetyHintRenderer();
        var context = new RenderContext(GetMethodSourceCallArgs.ToolName, _ => false);

        var hints = renderer.Render(new ThreadSafetyHint(ThreadSafetyHintKey.MethodHasNoBlockBody, "Src/Sample.cs", "Run"), context);

        Assert.That(hints, Is.Empty);
    }
}
