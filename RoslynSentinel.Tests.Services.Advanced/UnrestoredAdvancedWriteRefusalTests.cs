using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Advanced.Refactoring;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Services.Advanced;

/// <summary>
/// The Advanced writes that rewrite uses found by a reference search refuse while a project of the loaded solution is
/// unrestored. The ContosoOrders fixture copy has no obj/, so it is unrestored as loaded. The Basic writes are covered by
/// UnrestoredWriteRefusalTests in RoslynSentinel.Tests.Services.Basic.
/// </summary>
[TestFixture]
public class UnrestoredAdvancedWriteRefusalTests
{
    private const string ShelfPath = "ContosoOrders.Core/Gate/Shelf.cs";

    private const string ShelfSource =
        "namespace Gate;\r\n\r\npublic class Shelf\r\n{\r\n    private const int Size = 3;\r\n\r\n    public class Inner\r\n    {\r\n    }\r\n\r\n    public int Stock(int first, int second) => first - second + Size;\r\n\r\n    public int Use() => Stock(2, 1);\r\n}\r\n";

    private PersistentWorkspaceManager _workspaceManager = null!;
    private TestSolutionFixture _fixture = null!;

    [SetUp]
    public async Task Setup()
    {
        _workspaceManager = RoslynSentinel.Tests.Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        _fixture = new TestSolutionFixture();
        await _fixture.AddFileToSolution(_workspaceManager, ShelfPath, ShelfSource, reloadSolution: false);
        await _workspaceManager.LoadSolutionAsync(_fixture.SolutionPath);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager.Dispose();
        _fixture.Dispose();
    }

    private string ShelfFile => Path.Combine(_fixture.SolutionDirectory, ShelfPath);

    private async Task<object> Operation(string operation, bool dryRun)
    {
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<AdvancedRefactoringService>(_workspaceManager);
        return operation switch
        {
            "InlineClass" => await tools.InlineClassTool("inline the class", ShelfFile, ShelfFile, "Shelf", dryRun: dryRun),
            "IntroduceParameterObject" => await tools.IntroduceParameterObjectTool("group the parameters", ShelfFile, "Stock", dryRun: dryRun),
            "InlineSymbol method" => await tools.InlineSymbolTool("inline the method", ShelfFile, "Stock", InlineKind.method, dryRun: dryRun),
            "InlineSymbol field" => await tools.InlineSymbolTool("inline the field", ShelfFile, "Size", InlineKind.field, dryRun: dryRun),
            "InlineSymbol parameter" => await tools.InlineSymbolTool("inline the parameter", ShelfFile, "first", InlineKind.parameter, methodName: "Stock", dryRun: dryRun),
            "MoveType outerScope" => await tools.MoveTypeTool("unnest the type", ShelfFile, "Inner", "outerScope", dryRun: dryRun),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "unknown operation"),
        };
    }

    [TestCase("InlineClass", false)]
    [TestCase("IntroduceParameterObject", false)]
    [TestCase("IntroduceParameterObject", true)]
    [TestCase("InlineSymbol method", false)]
    [TestCase("InlineSymbol method", true)]
    [TestCase("InlineSymbol field", false)]
    [TestCase("InlineSymbol parameter", false)]
    [TestCase("MoveType outerScope", false)]
    public async Task ReferenceDependentWrite_UnrestoredSolution_IsRefused(string operation, bool dryRun)
    {
        var refusal = await Assert.ThrowsAsync<PreconditionNotMetException>(async () => await Operation(operation, dryRun));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal!.ErrorCode, Is.EqualTo(FailureCode.PreconditionNotMet));
            Assert.That(refusal.Facts, Is.EqualTo(new[] { new WorkspaceReloadHint(_fixture.SolutionPath) }));
            Assert.That(await File.ReadAllTextAsync(ShelfFile), Is.EqualTo(ShelfSource));
        }
    }
}
