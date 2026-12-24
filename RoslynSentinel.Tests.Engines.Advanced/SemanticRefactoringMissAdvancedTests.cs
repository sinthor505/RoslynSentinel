using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Core;

using static RoslynSentinel.Tests.Support.NotFoundTextAssert;
using RoslynSentinel.Common.NotFound;

namespace RoslynSentinel.Tests.Engines.Advanced;

// Not-found text of the SemanticRefactoringEngine lookups that moved onto the shared helpers (plan_not_found_error_orientation, Step 5e slice 2).
// ConvertPropertyToMethodsAsync(filePath, className, propertyName) is not called by any tool (the ConvertPropertyToMethods transform runs through
// CodeStyleEngine, a different method), so its class and property misses are tested engine-direct: ranked candidates, and the no-similar-name fact.
[TestFixture]
[Parallelizable(ParallelScope.All)]
// Subject is the wording of the message: exempt from the long-message-pin ratchet (MessageTextRatchetTests).
[Category("MessageTextSubject")]
public sealed class SemanticRefactoringMissAdvancedTests
{
    // ---- ConvertPropertyToMethodsAsync: no tool hosts it, so engine-direct ----

    private const string PricingSource = """
        namespace Billing;

        public class OrderPricingCalculator
        {
            public decimal UnitPrice { get; set; }
        }
        """;

    private static async Task<NotFoundException> ConvertMissAsync(string className, string propertyName)
    {
        using var workspace = InMemoryWorkspace.Create(("Pricing.cs", PricingSource));
        var before = workspace.ReadText("Pricing.cs");
        var engine = Support.Advanced.TestEnginesAdvanced.SemanticRefactoringEngine(workspace.Manager);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await engine.ConvertPropertyToMethodsAsync(workspace.PathOf("Pricing.cs"), className, propertyName));

        Assert.That(workspace.ReadText("Pricing.cs"), Is.EqualTo(before), "A refused lookup must not write the file.");
        return ex!;
    }

    [Test]
    [Category("SemanticRefactoringEngine")]
    public async Task ConvertPropertyToMethods_MisspeltClass_OffersTheNearClassAsync()
    {
        var ex = await ConvertMissAsync("OrderPricingCalculatr", "UnitPrice");
        ErrorAssert.Is(ex, FailureCode.NotFound, "'OrderPricingCalculator'");
        var retry = ex.Facts.OfType<RetryTargetHint>().Select(hint => (hint.Selection.Name, hint.FailedValue, hint.CorrectedValue)).ToList();
        Assert.That(retry, Is.EqualTo(new[] { ("OrderPricingCalculator", "OrderPricingCalculatr", "OrderPricingCalculator") }));
        AssertFactsAndOptionsOnly(ex.Message);
    }

    [Test]
    [Category("SemanticRefactoringEngine")]
    public async Task ConvertPropertyToMethods_NoSimilarClass_CarriesTheNoSimilarNameFactAsync()
    {
        var ex = await ConvertMissAsync("Zzzqqq", "UnitPrice");
        Assert.That(ex.Facts.OfType<RetryTargetHint>(), Is.Empty, "no similar name, so no retry fact");
        Assert.That(ex.Message, Does.Contain("has a similar name to 'Zzzqqq'."));
        var hints = ex.Facts.OfType<DeclarationNotFoundHint>().ToList();
        Assert.That(hints.Select(h => h.Key), Is.EqualTo(new[] { DeclarationNotFoundHintKey.NoSimilarName }));
        Assert.That(hints[0].FilePath, Does.EndWith("Pricing.cs"));
        Assert.That(ex.Message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(ex.Message);
    }

    [Test]
    [Category("SemanticRefactoringEngine")]
    public async Task ConvertPropertyToMethods_MisspeltProperty_OffersTheNearPropertyAsync()
    {
        var ex = await ConvertMissAsync("OrderPricingCalculator", "UnitPrce");
        ErrorAssert.Is(ex, FailureCode.NotFound, "'UnitPrice'");
        var retry = ex.Facts.OfType<RetryTargetHint>().Select(hint => (hint.Selection.Name, hint.FailedValue, hint.CorrectedValue)).ToList();
        Assert.That(retry, Is.EqualTo(new[] { ("UnitPrice", "UnitPrce", "UnitPrice") }));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Property));
        Assert.That(ex.MissingTargetName, Is.EqualTo("UnitPrce"));
        AssertFactsAndOptionsOnly(ex.Message);
    }

    [Test]
    [Category("SemanticRefactoringEngine")]
    public async Task ConvertPropertyToMethods_NoSimilarProperty_CarriesTheNoSimilarNameFactAsync()
    {
        var ex = await ConvertMissAsync("OrderPricingCalculator", "Zzzqqq");
        Assert.That(ex.Facts.OfType<RetryTargetHint>(), Is.Empty, "no similar name, so no retry fact");
        Assert.That(ex.Message, Does.Contain("has a similar name to 'Zzzqqq'."));
        var hints = ex.Facts.OfType<DeclarationNotFoundHint>().ToList();
        Assert.That(hints.Select(h => h.Key), Is.EqualTo(new[] { DeclarationNotFoundHintKey.NoSimilarName }));
        Assert.That(hints[0].FilePath, Does.EndWith("Pricing.cs"));
        Assert.That(ex.Message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(ex.Message);
    }
}
