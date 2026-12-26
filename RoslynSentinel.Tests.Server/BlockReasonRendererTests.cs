using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Rendering;

namespace RoslynSentinel.Tests.Server;

// The renderer's whole behaviour is its sentence, so these tests read the wording.
[TestFixture]
[Category("MessageTextSubject")]
public class BlockReasonRendererTests
{
    private static IReadOnlyList<ResponseHint> Render(BlockReason fact)
        => ((IFactRenderer)new BlockReasonRenderer()).Render(fact, new RenderContext("Member", _ => true, null));

    [Test]
    public void CauseAndDetail_GiveOneCaveatWithoutACall()
    {
        var hints = Render(new BlockReason("the target is generated code.", "  Edit the generator input instead.  "));

        Assert.That(hints, Has.Count.EqualTo(1));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(hints[0].Kind, Is.EqualTo(ResponseHintKind.Caveat));
            Assert.That(hints[0].Tool, Is.Null);
            Assert.That(hints[0].Text, Is.EqualTo("Blocked: the target is generated code. Edit the generator input instead."));
        }
    }

    [TestCase(null)]
    [TestCase(" ")]
    public void NoDetail_EndsAfterTheCause(string? detail)
    {
        var hints = Render(new BlockReason("the target is generated code", detail));

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Text, Is.EqualTo("Blocked: the target is generated code."));
    }
}
