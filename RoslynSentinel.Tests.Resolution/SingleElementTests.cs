using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Tests.Resolution;

// plan_resolver_write_residue Step 1: reduces a sequence to its single element. Null for none, the element for one,
// ToolAmbiguousMatchException for two or more. Asserts instance identity and exception type; the message check names the kind and the name only.
[TestFixture]
public sealed class SingleElementTests
{
    [Test]
    public void NoElements_ReturnsNull()
    {
        var result = SingleElement.OrAmbiguous(new List<object>(), "Type", "Widget");

        Assert.That(result, Is.Null);
    }

    [Test]
    public void OneElement_ReturnsThatExactInstance()
    {
        var only = new object();

        var result = SingleElement.OrAmbiguous(new[] { only }, "Type", "Widget");

        Assert.That(result, Is.SameAs(only));
    }

    [Test]
    public void TwoElements_ThrowsAmbiguousMatch()
    {
        // Exception type only: the wording is not the behaviour under test (message-text ratchet, Q35).
        Assert.Throws<ToolAmbiguousMatchException>(() => SingleElement.OrAmbiguous(new[] { new object(), new object() }, "Type", "Widget"));
    }

    [Test]
    public void LazySequence_IsEnumeratedOnce()
    {
        var only = new object();
        var enumerations = 0;
        IEnumerable<object> Items()
        {
            enumerations++;
            yield return only;
        }

        var result = SingleElement.OrAmbiguous(Items(), "Type", "Widget");

        Assert.That(result, Is.SameAs(only));
        Assert.That(enumerations, Is.EqualTo(1));
    }
}
