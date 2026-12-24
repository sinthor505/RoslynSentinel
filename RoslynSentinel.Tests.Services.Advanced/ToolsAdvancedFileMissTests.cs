using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Advanced;

// File-not-found text of the advanced tools that take a file path. A near-miss file name gets the "Did you mean"
// candidate; an unrelated name gets the no-similar-name fact. Facts and options only: no policy wording.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class ToolsAdvancedFileMissTests
{
    private const string Fixture = "public class OrderPricingCalculator\r\n{\r\n    public int Price(int qty) => qty;\r\n}\r\n";

    public enum FileMissTool
    {
        GenerateHttpClient,
        InterpolateStringSafe,
        IntroduceParameterObject,
        SyncInterfaceImplement,
    }

    [TestCase(FileMissTool.GenerateHttpClient)]
    [TestCase(FileMissTool.InterpolateStringSafe)]
    [TestCase(FileMissTool.IntroduceParameterObject)]
    [TestCase(FileMissTool.SyncInterfaceImplement)]
    public async Task NearMissFileName_ReturnsNotFoundWithDidYouMean(FileMissTool tool)
    {
        using var workspace = InMemoryWorkspace.Create(("OrderPricingCalculator.cs", Fixture));
        var result = await CallAsync(tool, workspace, workspace.PathOf("OrderPricingCalculater.cs"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData?.Message ?? string.Empty;
        Assert.That(message, Does.Contain("Did you mean"));
        Assert.That(message, Does.Contain("OrderPricingCalculator.cs"));
    }

    [TestCase(FileMissTool.GenerateHttpClient)]
    [TestCase(FileMissTool.InterpolateStringSafe)]
    [TestCase(FileMissTool.IntroduceParameterObject)]
    [TestCase(FileMissTool.SyncInterfaceImplement)]
    public async Task NoSimilarFileName_ReturnsNotFoundWithTheNoCandidateFact(FileMissTool tool)
    {
        using var workspace = InMemoryWorkspace.Create(("OrderPricingCalculator.cs", Fixture));
        var result = await CallAsync(tool, workspace, workspace.PathOf("ShippingLabelPrinter.cs"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData?.Message ?? string.Empty;
        Assert.That(message, Does.Contain("No file in the solution has a similar name"));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("Verify the path"));
        Assert.That(message, Does.Not.Contain("You MUST"));
    }

    [Test]
    public async Task GenerateDefaultConfigJsonProjectNameMisspelt_ReturnsNotFoundWithDidYouMean()
    {
        using var workspace = InMemoryWorkspace.Create(("OrderPricingCalculator.cs", Fixture));
        var result = await TestCall.Run(() => RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Generation.GenerationService>(workspace.Manager).GenerateDefaultConfigJsonTool(reason: "test message", projectName: "InMemoryProjct"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData?.Message ?? string.Empty;
        Assert.That(message, Does.Contain("Did you mean 'InMemoryProject'"));
        Assert.That(message, Does.Contain("projectName"));
    }

    [Test]
    public async Task GenerateDefaultConfigJsonProjectNameWithNoSimilarName_StatesNoSimilarNameAndListsProjects()
    {
        using var workspace = InMemoryWorkspace.Create(("OrderPricingCalculator.cs", Fixture));
        var result = await TestCall.Run(() => RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Generation.GenerationService>(workspace.Manager).GenerateDefaultConfigJsonTool(reason: "test message", projectName: "Zzz.Missing"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData?.Message ?? string.Empty;
        Assert.That(message, Does.Contain("No loaded project has a similar name to 'Zzz.Missing'"));
        Assert.That(message, Does.Contain("Loaded projects:"));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
    }

    // Step 24 (GenerationService.GenerateHttpClientTool): the miss keeps its typed facts on the error.
    [Test]
    public async Task GenerateHttpClient_NoSimilarFileName_KeepsNoSimilarNameFact()
    {
        using var workspace = InMemoryWorkspace.Create(("OrderPricingCalculator.cs", Fixture));
        var result = await CallAsync(FileMissTool.GenerateHttpClient, workspace, workspace.PathOf("ShippingLabelPrinter.cs"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.Facts.OfType<FileNotFoundHint>().Select(h => h.Key), Does.Contain(FileNotFoundHintKey.NoSimilarName));
    }

    // Step 24 (AdvancedRefactoringService.GetFileNotInSolutionError): the miss keeps its typed facts on the error.
    [Test]
    public async Task IntroduceParameterObject_NoSimilarFileName_KeepsNoSimilarNameFact()
    {
        using var workspace = InMemoryWorkspace.Create(("OrderPricingCalculator.cs", Fixture));
        var result = await CallAsync(FileMissTool.IntroduceParameterObject, workspace, workspace.PathOf("ShippingLabelPrinter.cs"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.Facts.OfType<FileNotFoundHint>().Select(h => h.Key), Does.Contain(FileNotFoundHintKey.NoSimilarName));
    }

    private static Task<SentinelCallToolResult<object>> CallAsync(FileMissTool tool, InMemoryWorkspace workspace, string path) => tool switch
    {
        FileMissTool.GenerateHttpClient => TestCall.Run(() => RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Generation.GenerationService>(workspace.Manager).GenerateHttpClientTool(reason: "test message", filePath: path, controllerName: "OrderPricingCalculator")),
        FileMissTool.InterpolateStringSafe => TestCall.Run(() => RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Generation.GenerationService>(workspace.Manager).InterpolateStringSafeTool(reason: "test message", filePath: path, contextSnippet: "string.Format(")),
        FileMissTool.IntroduceParameterObject => TestCall.Run(() => RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager).IntroduceParameterObjectTool(reason: "test message", filePath: path, methodName: "Price")),
        _ => TestCall.Run(() => RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager).SyncInterfaceTool(reason: "test message", filePath: path, interfaceName: "IOrderPricingCalculator", action: SyncInterfaceAction.implement, className: "OrderPricingCalculator")),
    };
}
