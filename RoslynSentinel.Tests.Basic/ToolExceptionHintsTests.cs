using RoslynSentinel.Common;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Tests.Basic;

[TestFixture]
public class ToolExceptionHintsTests
{
    [Test]
    public void EngineHints_DefaultsEmpty_InitSets()
    {
        var empty = new ToolNotFoundException("m");
        Assert.That(empty.EngineHints.Count, Is.EqualTo(0));

        var fact = new ThreadSafetyHint(ThreadSafetyHintKey.MethodHasNoBlockBody, "F.cs", "M");
        var set = new ToolNotFoundException("m") { EngineHints = [fact] };
        Assert.That(set.EngineHints.Count, Is.EqualTo(1));
        Assert.That(set.EngineHints[0], Is.SameAs(fact));
    }
}
