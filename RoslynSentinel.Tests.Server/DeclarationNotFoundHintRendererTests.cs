using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Rendering;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tests.Server;

// Pins the purpose text through the renderer's public const, so the fixture carries the message-text category.
[TestFixture]
[Category("MessageTextSubject")]
public class DeclarationNotFoundHintRendererTests
{
    private const string FilePath = "Src/Sample.cs";

    private static readonly RenderContext CallableContext = new RenderContext(null, _ => true);
    private static readonly RenderContext NotCallableContext = new RenderContext(null, _ => false);

    [Test]
    public void NoSimilarName_RendersCall()
    {
        IFactRenderer renderer = new DeclarationNotFoundHintRenderer();

        var hints = renderer.Render(new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, FilePath), CallableContext);

        Assert.That(hints, Has.Count.EqualTo(1));
        AssertCall(hints[0], GetFileOutlineCallArgs.ToolName, new Dictionary<string, string> { ["filePath"] = FilePath });
    }

    [Test]
    public void NoneDeclared_RendersCall()
    {
        IFactRenderer renderer = new DeclarationNotFoundHintRenderer();

        var hints = renderer.Render(new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoneDeclared, FilePath), CallableContext);

        Assert.That(hints, Has.Count.EqualTo(1));
        AssertCall(hints[0], GetFileOutlineCallArgs.ToolName, new Dictionary<string, string> { ["filePath"] = FilePath });
    }

    [Test]
    public void NoSimilarName_NotCallable_RendersNothing()
    {
        IFactRenderer renderer = new DeclarationNotFoundHintRenderer();

        var hints = renderer.Render(new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, FilePath), NotCallableContext);

        Assert.That(hints, Is.Empty);
    }

    [Test]
    public void NoneDeclared_NotCallable_RendersNothing()
    {
        IFactRenderer renderer = new DeclarationNotFoundHintRenderer();

        var hints = renderer.Render(new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoneDeclared, FilePath), NotCallableContext);

        Assert.That(hints, Is.Empty);
    }

    private static void AssertCall(ResponseHint hint, string tool, Dictionary<string, string> arguments)
    {
        Assert.That(hint.Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(hint.Tool, Is.EqualTo(tool));
        Assert.That(hint.Arguments, Is.EqualTo(arguments));
        Assert.That(hint.Text, Is.EqualTo(DeclarationNotFoundHintRenderer.Purpose));
    }
}
