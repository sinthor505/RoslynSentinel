using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Common.NotFound;

namespace RoslynSentinel.Tests.Services.Basic;

// Not-found hints for declaration lookups (DeclarationNotFound). Each refused call must name the nearest
// declared name, or carry the no-similar-name fact, and must write nothing.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class BasicRefactoringNotFoundTests
{
    private const string CalculatorSource = "public class OrderPricingCalculator\r\n{\r\n    public decimal CalcDisc(decimal total) => total * 0.9m;\r\n\r\n    public decimal OrderCheckout(decimal total) => CalcDisc(total);\r\n\r\n    public decimal GetTotal(decimal total) => total;\r\n}\r\n";

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_NearMissMethodName_SuggestsTheNearestMethodAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create(("Calculator.cs", CalculatorSource));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Calculator.cs"), methodName: "CalcDsc", parameters: new[] { new ChangeSignatureParameterInput(OriginalIndex: 0) }));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(RoslynSentinel.Common.ResultContract.FailureCode.NotFound));
        Assert.That(result.ErrorData?.Message, Does.Contain("Did you mean 'CalcDisc'"));
        Assert.That(workspace.ReadText("Calculator.cs"), Is.EqualTo(CalculatorSource), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_NoSimilarMethodName_SaysItDoesNotExistInTheFileAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create(("Calculator.cs", CalculatorSource));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Calculator.cs"), methodName: "ApplyLoyaltyBonus", parameters: new[] { new ChangeSignatureParameterInput(OriginalIndex: 0) }));
        Assert.That(result.IsError, Is.True);
        DeclarationNotFoundAssert.HasHint(result.Facts, DeclarationNotFoundHintKey.NoSimilarName, workspace.PathOf("Calculator.cs"));
        Assert.That(result.ErrorData?.Message, Does.Not.Contain("tell the user"));
        Assert.That(result.ErrorData?.Message, Does.Not.Contain("Did you mean").And.Not.Contain("You MUST"));
        Assert.That(workspace.ReadText("Calculator.cs"), Is.EqualTo(CalculatorSource), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ChangeSignature_NoSimilarMethodName_KeepsFacts()
    {
        using var workspace = InMemoryWorkspace.Create(("Calculator.cs", CalculatorSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ChangeSignatureTool(reason: "test facts on the error", filePath: workspace.PathOf("Calculator.cs"), methodName: "ApplyLoyaltyBonus", parameters: new[] { new ChangeSignatureParameterInput(OriginalIndex: 0) }));
        Assert.That(result.IsError, Is.True);
        DeclarationNotFoundAssert.HasHint(result.ErrorData!.Facts, DeclarationNotFoundHintKey.NoSimilarName, workspace.PathOf("Calculator.cs"));
    }
}
