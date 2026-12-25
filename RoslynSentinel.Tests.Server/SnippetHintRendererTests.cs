using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Rendering;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Server;

// Pins the purpose text through the renderer's public consts, so the fixture carries the message-text category.
[TestFixture]
[Category("MessageTextSubject")]
public class SnippetHintRendererTests
{
    private static readonly RenderContext CallableContext = new RenderContext(null, _ => true);
    private static readonly RenderContext NotCallableContext = new RenderContext(null, _ => false);

    [Test]
    public void EditContentNoMatch_RendersCall()
    {
        IFactRenderer renderer = new SnippetHintRenderer();

        var hints = renderer.Render(new SnippetHint(SnippetHintKey.EditContentNoMatch), CallableContext);

        Assert.That(hints, Has.Count.EqualTo(2));
        AssertCall(hints[0], MemberCallArgs.ToolName, new Dictionary<string, string> { ["operation"] = "replace" },
            SnippetHintRenderer.ReplaceMemberPurpose);
        AssertCall(hints[1], MemberCallArgs.ToolName, new Dictionary<string, string> { ["operation"] = "remove" },
            SnippetHintRenderer.RemoveMemberPurpose);
    }

    [Test]
    public void CandidateTruncated_RendersCall()
    {
        IFactRenderer renderer = new SnippetHintRenderer();

        var hints = renderer.Render(new SnippetHint(SnippetHintKey.CandidateTruncated), CallableContext);

        Assert.That(hints, Has.Count.EqualTo(1));
        AssertCall(hints[0], ReadFileCallArgs.ToolName, new Dictionary<string, string>(), SnippetHintRenderer.ReadRemainderPurpose);
    }

    [Test]
    public void EditContentNoMatch_NotCallable_RendersNothing()
    {
        IFactRenderer renderer = new SnippetHintRenderer();

        var hints = renderer.Render(new SnippetHint(SnippetHintKey.EditContentNoMatch), NotCallableContext);

        Assert.That(hints, Is.Empty);
    }

    [Test]
    public void CandidateTruncated_NotCallable_RendersNothing()
    {
        IFactRenderer renderer = new SnippetHintRenderer();

        var hints = renderer.Render(new SnippetHint(SnippetHintKey.CandidateTruncated), NotCallableContext);

        Assert.That(hints, Is.Empty);
    }

    private static void AssertCall(ResponseHint hint, string tool, Dictionary<string, string> arguments, string purpose)
    {
        Assert.That(hint.Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(hint.Tool, Is.EqualTo(tool));
        Assert.That(hint.Arguments, Is.EqualTo(arguments));
        Assert.That(hint.Text, Is.EqualTo(purpose));
    }
}
