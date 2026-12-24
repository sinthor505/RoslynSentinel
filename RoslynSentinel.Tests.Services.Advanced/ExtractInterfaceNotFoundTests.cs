using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Advanced;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Common.NotFound;

namespace RoslynSentinel.Tests.Services.Advanced;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("MessageTextSubject")]
public sealed class ExtractInterfaceNotFoundTests
{
    private static string SourceFixture() => """
        public class OrderPricingCalculator
        {
            public int Price(int qty) => qty;
        }
        """.ReplaceLineEndings("\r\n");

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ExtractInterface_NearMissClassName_ReturnsNotFoundWithDidYouMean()
    {
        var original = SourceFixture();
        using var workspace = InMemoryWorkspace.Create(("Source.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ExtractMembersTool(reason: "test message", filePath: workspace.PathOf("Source.cs"), className: "OrderPricingCalculater", newType: ExtractAsType.@interface, newTypeName: "IOrderPricingCalculator"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData?.Message, Does.Contain("'OrderPricingCalculator'"));
        var hints = result.Facts.OfType<RetryTargetHint>().Select(h => (h.Selection.Name, h.FailedValue, h.CorrectedValue)).ToList();
        Assert.That(hints, Does.Contain(("OrderPricingCalculator", "OrderPricingCalculater", "OrderPricingCalculator")));
        Assert.That(workspace.ReadText("Source.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ExtractInterface_NoSimilarClassName_StatesTheNoCandidateFact()
    {
        var original = SourceFixture();
        using var workspace = InMemoryWorkspace.Create(("Source.cs", original));
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ExtractMembersTool(reason: "test message", filePath: workspace.PathOf("Source.cs"), className: "ShippingLabelPrinter", newType: ExtractAsType.@interface, newTypeName: "IShippingLabelPrinter"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        DeclarationNotFoundAssert.HasHint(result.Facts, DeclarationNotFoundHintKey.NoSimilarName, workspace.PathOf("Source.cs"));
        var message = result.ErrorData?.Message ?? string.Empty;
        Assert.That(message, Does.Contain("has a similar name"));
        Assert.That(message, Does.Contain("does not exist"));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(workspace.ReadText("Source.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    // An indexer has no name, so there is no candidate (Did you mean) case for ConvertIndexerToMethod: only the no-indexer text.
    [Test]
    [Category("BasicRefactoringEngine")]
    public async Task ConvertIndexerToMethod_NoIndexerDeclared_SaysNoneDeclaredAndNoTellTheUser()
    {
        var original = "public class Plain\r\n{\r\n    public int Value => 1;\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Source.cs", original));
        var engine = Support.Basic.TestTools.Create<BasicRefactoringEngine>(workspace.Manager);
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await engine.ConvertIndexerToMethodAsync(workspace.PathOf("Source.cs")));
        DeclarationNotFoundAssert.HasHint(ex!.Facts, DeclarationNotFoundHintKey.NoneDeclared, workspace.PathOf("Source.cs"));
        Assert.That(ex.Message, Does.Contain("No indexer is declared"));
        Assert.That(ex.Message, Does.Not.Contain("tell the user"));
    }
}
