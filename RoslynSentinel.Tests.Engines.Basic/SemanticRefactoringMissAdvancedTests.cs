using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;

namespace RoslynSentinel.Tests.Engines.Basic;

// Not-found text of the SemanticRefactoringEngine lookups that moved onto the shared helpers (plan_not_found_error_orientation, Step 5e slice 2).
// ConvertPropertyToMethodsAsync(filePath, className, propertyName) is not called by any tool (the ConvertPropertyToMethods transform runs through
// CodeStyleEngine, a different method), so its class and property misses are tested engine-direct: ranked candidates, and the no-similar-name fact.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class SemanticRefactoringMissAdvancedTests
{
    private static void AssertFactsAndOptionsOnly(string message)
    {
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(message, Does.Not.Contain("not found."), "No bare 'not found.' sentence.");
        Assert.That(message, Does.Not.Contain("Choose a range"), "No instruction sentence.");
    }

    // ---- ConvertPropertyToMethodsAsync: no tool hosts it, so engine-direct ----

    private const string PricingSource = """
        namespace Billing;

        public class OrderPricingCalculator
        {
            public decimal UnitPrice { get; set; }
        }
        """;

    private static async Task<ToolNotFoundException> ConvertMissAsync(string className, string propertyName)
    {
        using var workspace = InMemoryWorkspace.Create(("Pricing.cs", PricingSource));
        var before = workspace.ReadText("Pricing.cs");
        var engine = Support.Basic.TestEngines.SemanticRefactoringEngine(workspace.Manager);

        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(async () => await engine.ConvertPropertyToMethodsAsync(workspace.PathOf("Pricing.cs"), className, propertyName));

        Assert.That(workspace.ReadText("Pricing.cs"), Is.EqualTo(before), "A refused lookup must not write the file.");
        return ex!;
    }

    [Test]
    [Category("SemanticRefactoringEngine")]
    public async Task ConvertPropertyToMethods_MisspeltClass_OffersTheNearClassAsync()
    {
        var ex = await ConvertMissAsync("OrderPricingCalculatr", "UnitPrice");
        ErrorAssert.Is(ex, ToolErrorCode.NotFound, "'OrderPricingCalculator'");
        Assert.That(ex.Message, Does.Contain("Retry with className:"));
        AssertFactsAndOptionsOnly(ex.Message);
    }

    [Test]
    [Category("SemanticRefactoringEngine")]
    public async Task ConvertPropertyToMethods_NoSimilarClass_StatesTheNoCandidateFactAndOffersTheOutlineAsync()
    {
        var ex = await ConvertMissAsync("Zzzqqq", "UnitPrice");
        Assert.That(ex.Message, Does.Contain("has a similar name to 'Zzzqqq'."));
        Assert.That(ex.Message, Does.Contain("GetFileOutline"));
        Assert.That(ex.Message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(ex.Message);
    }

    [Test]
    [Category("SemanticRefactoringEngine")]
    public async Task ConvertPropertyToMethods_MisspeltProperty_OffersTheNearPropertyAndStatesTheSearchedClassAsync()
    {
        var ex = await ConvertMissAsync("OrderPricingCalculator", "UnitPrce");
        ErrorAssert.Is(ex, ToolErrorCode.NotFound, "'UnitPrice'");
        Assert.That(ex.Message, Does.Contain("Retry with propertyName:"));
        Assert.That(ex.Message, Does.Contain("class 'OrderPricingCalculator'"));
        AssertFactsAndOptionsOnly(ex.Message);
    }

    [Test]
    [Category("SemanticRefactoringEngine")]
    public async Task ConvertPropertyToMethods_NoSimilarProperty_StatesTheNoCandidateFactAndOffersTheOutlineAsync()
    {
        var ex = await ConvertMissAsync("OrderPricingCalculator", "Zzzqqq");
        Assert.That(ex.Message, Does.Contain("has a similar name to 'Zzzqqq'."));
        Assert.That(ex.Message, Does.Contain("GetFileOutline"));
        Assert.That(ex.Message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(ex.Message);
    }
}
