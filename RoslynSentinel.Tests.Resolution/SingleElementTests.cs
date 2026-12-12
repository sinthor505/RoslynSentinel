using RoslynSentinel.Common;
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
    public void TwoElements_ThrowsAmbiguousNamingTheKindAndName()
    {
        var ex = Assert.Throws<ToolAmbiguousMatchException>(() => SingleElement.OrAmbiguous(new[] { new object(), new object() }, "Type", "Widget"));

        Assert.That(ex!.Message, Does.Contain("Type"));
        Assert.That(ex.Message, Does.Contain("Widget"));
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
