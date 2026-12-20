using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Common.NotFound;

namespace RoslynSentinel.Tests.Engines.Core;

// Direct tests of the shared DeclarationNotFound factories (Engines.Core). Each case asserts the exception type, the missing target and the
// typed facts only: the fact says which situation was reported, so no message wording is pinned here.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class DeclarationNotFoundFactoryTests
{
    private const string FilePath = "Calc.cs";

    private const string AlienName = "Zzzqqq";

    private static readonly string[] DeclaredNames = ["CalcDisc", "OrderCheckout"];

    private static void AssertFact(IEnumerable<IEngineHint> facts, DeclarationNotFoundHintKey key)
    {
        var hints = facts.OfType<DeclarationNotFoundHint>().Select(h => (h.Key, h.FilePath)).ToList();
        Assert.That(hints, Is.EqualTo(new[] { (key, FilePath) }));
    }

    [Test]
    public void NearName_RetryTargetHintFact()
    {
        var ex = DeclarationNotFound.NotFound("Lead.", "method", "methodName", "CalcDsc", DeclaredNames, FilePath, "method", "CalcDsc");

        Assert.That(ex, Is.TypeOf<NotFoundException>());
        Assert.That(ex.MissingTargetKind, Is.EqualTo("method"));
        Assert.That(ex.MissingTargetName, Is.EqualTo("CalcDsc"));
        var hints = ex.Facts.OfType<RetryTargetHint>().Select(h => (h.Selection.Name, h.FailedValue, h.CorrectedValue)).ToList();
        Assert.That(hints, Is.EqualTo(new[] { ("CalcDisc", "CalcDsc", "CalcDisc") }));
        Assert.That(ex.Facts.OfType<DeclarationNotFoundHint>(), Is.Empty);
    }

    [Test]
    public void NoNearName_Fact()
    {
        var ex = DeclarationNotFound.NotFound("Lead.", "method", "methodName", AlienName, DeclaredNames, FilePath, "method", AlienName);

        Assert.That(ex, Is.TypeOf<NotFoundException>());
        Assert.That(ex.MissingTargetKind, Is.EqualTo("method"));
        Assert.That(ex.MissingTargetName, Is.EqualTo(AlienName));
        AssertFact(ex.Facts, DeclarationNotFoundHintKey.NoSimilarName);
    }

    [Test]
    public void NoneDeclared_Fact()
    {
        var ex = DeclarationNotFound.NoneDeclared("Lead.", "method", FilePath, "method", AlienName);

        Assert.That(ex, Is.TypeOf<NotFoundException>());
        Assert.That(ex.MissingTargetKind, Is.EqualTo("method"));
        Assert.That(ex.MissingTargetName, Is.EqualTo(AlienName));
        AssertFact(ex.Facts, DeclarationNotFoundHintKey.NoneDeclared);
    }

    [Test]
    public void OutlineOff_NoFact()
    {
        var ex = DeclarationNotFound.NotFound("Lead.", "method", "methodName", AlienName, DeclaredNames, FilePath, "method", AlienName, includeOutlineCall: false);

        Assert.That(ex, Is.TypeOf<NotFoundException>());
        Assert.That(ex.MissingTargetKind, Is.EqualTo("method"));
        Assert.That(ex.MissingTargetName, Is.EqualTo(AlienName));
        Assert.That(ex.Facts, Is.Empty);
    }
}
