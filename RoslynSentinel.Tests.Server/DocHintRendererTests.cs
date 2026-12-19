using RoslynSentinel.Common;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Rendering;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class DocHintRendererTests
{
    private static readonly RenderContext CallableContext = new RenderContext(ProjectDocCallArgs.ToolName, _ => true);

    [TestCase(DocHintKey.IdNotFound, DocHintRenderer.TrailersPurpose)]
    [TestCase(DocHintKey.InvalidDocId, DocHintRenderer.TrailersPurpose)]
    [TestCase(DocHintKey.CloseIdNotFound, DocHintRenderer.DocsPurpose)]
    public void Render_Callable(DocHintKey key, string purpose)
    {
        IFactRenderer renderer = new DocHintRenderer();

        var hints = renderer.Render(new DocHint(key), CallableContext);

        Assert.That(hints, Has.Count.EqualTo(1));
        var hint = hints[0];
        Assert.That(hint.Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(hint.Tool, Is.EqualTo(ProjectDocCallArgs.ToolName));
        Assert.That(hint.Arguments, Is.EqualTo(new Dictionary<string, string> { ["action"] = "trailers", ["docType"] = "plan" }));
        Assert.That(hint.Text, Is.EqualTo(purpose));
    }

    [Test]
    public void Render_ToolNotCallable_ReturnsEmpty()
    {
        IFactRenderer renderer = new DocHintRenderer();
        var context = new RenderContext(ProjectDocCallArgs.ToolName, _ => false);

        var hints = renderer.Render(new DocHint(DocHintKey.IdNotFound), context);

        Assert.That(hints, Is.Empty);
    }
}
