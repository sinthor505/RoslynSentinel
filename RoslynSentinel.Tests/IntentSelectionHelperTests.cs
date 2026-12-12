using RoslynSentinel.Common.Utilities;

namespace RoslynSentinel.Tests;

[TestFixture]
[Category("IntentSelection")]
public class IntentSelectionHelperTests
{
    private static readonly string[] Abc = ["a", "b", "c"];

    [Test]
    public void AnyOne_ReturnsFirstElement()
    {
        Assert.That(Abc.AnyOne(), Is.EqualTo(Enumerable.First(Abc)));
        Assert.That(Abc.AnyOne(), Is.EqualTo("a"));
    }

    [Test]
    public void AnyOne_Empty_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => Array.Empty<string>().AnyOne());
    }

    [Test]
    public void AnyOneOrDefault_Empty_ReturnsDefault()
    {
        Assert.That(Array.Empty<string>().AnyOneOrDefault(), Is.Null);
    }

    [Test]
    public void AnyOne_Predicate_ReturnsFirstMatch()
    {
        Assert.That(Abc.AnyOne(s => s != "a"), Is.EqualTo(Enumerable.First(Abc, s => s != "a")));
        Assert.That(Abc.AnyOne(s => s != "a"), Is.EqualTo("b"));
    }

    [Test]
    public void AnyOneOrDefault_PredicateNoMatch_ReturnsDefault()
    {
        Assert.That(Abc.AnyOneOrDefault(s => s == "z"), Is.Null);
    }

    [Test]
    public void FirstInOrder_ReturnsFirst()
    {
        Assert.That(Abc.FirstInOrder(), Is.EqualTo(Enumerable.First(Abc)));
        Assert.That(Abc.FirstInOrder(), Is.EqualTo("a"));
    }

    [Test]
    public void FirstInOrder_Predicate_ReturnsFirstMatch()
    {
        Assert.That(Abc.FirstInOrder(s => s != "a"), Is.EqualTo(Enumerable.First(Abc, s => s != "a")));
        Assert.That(Abc.FirstInOrder(s => s != "a"), Is.EqualTo("b"));
    }

    [Test]
    public void FirstInOrder_Empty_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => Array.Empty<string>().FirstInOrder());
    }

    [Test]
    public void FirstInOrderOrDefault_Empty_ReturnsDefault()
    {
        Assert.That(Array.Empty<string>().FirstInOrderOrDefault(), Is.Null);
    }

    [Test]
    public void FirstInOrderOrDefault_PredicateNoMatch_ReturnsDefault()
    {
        Assert.That(Abc.FirstInOrderOrDefault(s => s == "z"), Is.Null);
    }

    [Test]
    public void FirstInOrderBy_ReturnsLowestKey_StableOnTies()
    {
        var items = new[] { ("a", 2), ("b", 1), ("c", 1), ("d", 3) };
        var picked = items.FirstInOrderBy(x => x.Item2);
        Assert.That(picked.Item1, Is.EqualTo("b"));
        Assert.That(picked.Item2, Is.EqualTo(1));
    }

    [Test]
    public void FirstInOrderBy_Empty_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => Array.Empty<string>().FirstInOrderBy(s => s.Length));
    }

    [Test]
    public void FirstInOrderByOrDefault_Empty_ReturnsDefault()
    {
        Assert.That(Array.Empty<string>().FirstInOrderByOrDefault(s => s.Length), Is.Null);
    }

    [Test]
    public void LastInOrder_ReturnsLast()
    {
        Assert.That(Abc.LastInOrder(), Is.EqualTo(Enumerable.Last(Abc)));
        Assert.That(Abc.LastInOrder(), Is.EqualTo("c"));
    }

    [Test]
    public void LastInOrder_Predicate_ReturnsLastMatch()
    {
        Assert.That(Abc.LastInOrder(s => s != "c"), Is.EqualTo(Enumerable.Last(Abc, s => s != "c")));
        Assert.That(Abc.LastInOrder(s => s != "c"), Is.EqualTo("b"));
    }

    [Test]
    public void LastInOrder_Empty_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => Array.Empty<string>().LastInOrder());
    }

    [Test]
    public void LastInOrderOrDefault_Empty_ReturnsDefault()
    {
        Assert.That(Array.Empty<string>().LastInOrderOrDefault(), Is.Null);
    }

    [Test]
    public void LastInOrderOrDefault_PredicateNoMatch_ReturnsDefault()
    {
        Assert.That(Abc.LastInOrderOrDefault(s => s == "z"), Is.Null);
    }

    [Test]
    public void ExactlyOne_One_ReturnsIt()
    {
        var one = new[] { "only" };
        Assert.That(one.ExactlyOne(), Is.EqualTo("only"));
    }

    [Test]
    public void ExactlyOne_Two_Throws()
    {
        var two = new[] { "a", "b" };
        Assert.Throws<InvalidOperationException>(() => two.ExactlyOne());
    }

    [Test]
    public void ExactlyOne_Empty_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => Array.Empty<string>().ExactlyOne());
    }

    [Test]
    public void ExactlyOne_Predicate_OneMatch_ReturnsIt()
    {
        Assert.That(Abc.ExactlyOne(s => s == "b"), Is.EqualTo("b"));
    }

    [Test]
    public void ExactlyOneOrDefault_Empty_ReturnsDefault()
    {
        Assert.That(Array.Empty<string>().ExactlyOneOrDefault(), Is.Null);
    }

    [Test]
    public void ExactlyOneOrDefault_Two_Throws()
    {
        var two = new[] { "a", "b" };
        Assert.Throws<InvalidOperationException>(() => two.ExactlyOneOrDefault());
    }
}
