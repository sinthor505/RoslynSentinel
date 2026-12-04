using RoslynSentinel.Common;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Rendering;
using RoslynSentinel.Tools.Basic;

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

        var hint = renderer.Render(fact, CallableContext);

        Assert.That(hint, Is.Not.Null);
        Assert.That(hint!.Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(hint.Tool, Is.EqualTo(GetMethodSourceCallArgs.ToolName));
        Assert.That(hint.Arguments, Is.EqualTo(new Dictionary<string, string>
        {
            ["filePath"] = fact.FilePath,
            ["methodName"] = fact.MethodName,
        }));
        Assert.That(hint.Text, Is.EqualTo(ThreadSafetyHintRenderer.Purpose));
    }

    [Test]
    public void Render_ToolNotCallable_ReturnsNull()
    {
        IFactRenderer renderer = new ThreadSafetyHintRenderer();
        var context = new RenderContext(GetMethodSourceCallArgs.ToolName, _ => false);

        var hint = renderer.Render(new ThreadSafetyHint(ThreadSafetyHintKey.MethodHasNoBlockBody, "Src/Sample.cs", "Run"), context);

        Assert.That(hint, Is.Null);
    }
}
