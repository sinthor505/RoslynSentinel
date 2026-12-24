using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

// Step 4 (plan_resolver_write_residue, Q4, Q24, Q32; T5): a selector that picks one part of a partial type deletes that
// part only; several parts in one file with no selector are Ambiguous. Cases 1-3 and 6 are expected red until Step 4
// lands; case 4 (handle path) and 5 (single part) are regression guards expected green today.
[TestFixture]
[Category("StructuralRefinementEngine")]
[Category("SafeDeletePartial")]
public class SafeDeletePartialTests
{
    private const string TwoPartsOneFile =
        @"public partial class Widget
{
    public int KeepA() => 1;
}

public partial class Widget
{
    public int DropB() => 2;
}";

    private IWorkspaceManager _workspaceManager;
    private StructuralRefinementEngine _engine;
    private MemberEditEngine _memberEditEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        _engine = provider.GetRequiredService<StructuralRefinementEngine>();
        _memberEditEngine = provider.GetRequiredService<MemberEditEngine>();
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }

    private async Task<ISymbol> TypeSymbolAsync(string filePath, string typeName)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var document = solution.GetDocumentIdsWithFilePath(filePath).Select(solution.GetDocument).Single()!;
        var root = await document.GetSyntaxRootAsync();
        var model = await document.GetSemanticModelAsync();
        var declaration = root!.DescendantNodes().OfType<TypeDeclarationSyntax>().First(t => t.Identifier.Text == typeName);
        return model!.GetDeclaredSymbol(declaration)!;
    }

    [Test]
    public async Task SafeDeleteByName_SnippetSelectsPartTwo_DeletesOnlyPartTwo()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Widget.cs", TwoPartsOneFile)]);
        _workspaceManager.SetTestSolution(solution);

        var result = await _engine.SafeDeleteSymbolAsync("Widget.cs", "Widget", "public int DropB() => 2;", null, null);

        Assert.That(result.UpdatedText, Does.Contain("KeepA"));
        Assert.That(result.UpdatedText, Does.Not.Contain("DropB"));
    }

    [Test]
    public async Task SafeDeleteByName_TwoPartsInOneFileNoSelector_IsAmbiguousWithTwoCandidates()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Widget.cs", TwoPartsOneFile)]);
        _workspaceManager.SetTestSolution(solution);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(() =>
            _engine.SafeDeleteSymbolAsync("Widget.cs", "Widget", null, null, null));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Candidates!, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task SafeDeleteByPosition_PositionInsidePartTwo_DeletesOnlyPartTwo()
    {
        // Line 6, column 22 is the name Widget on part two's class line.
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Widget.cs", TwoPartsOneFile)]);
        _workspaceManager.SetTestSolution(solution);

        var result = await _engine.SafeDeleteSymbolAsync("Widget.cs", 6, 22, CancellationToken.None);

        Assert.That(result.UpdatedText, Does.Contain("KeepA"));
        Assert.That(result.UpdatedText, Does.Not.Contain("DropB"));
    }

    [Test]
    public async Task SafeDeleteByHandle_PartTwoFilePath_DeletesOnlyPartTwo()
    {
        var partOne = "public partial class Widget\n{\n    public int KeepA() => 1;\n}\n";
        var partTwo = "public partial class Widget\n{\n    public int DropB() => 2;\n}\n";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("WidgetPart1.cs", partOne), ("WidgetPart2.cs", partTwo)]);
        _workspaceManager.SetTestSolution(solution);
        var symbol = await TypeSymbolAsync("WidgetPart2.cs", "Widget");

        var result = await _engine.SafeDeleteSymbolAsync("WidgetPart2.cs", symbol, CancellationToken.None);

        Assert.That(result.FilePath.ToString(), Does.Contain("WidgetPart2.cs"));
        Assert.That(result.UpdatedText, Does.Not.Contain("DropB"));
        Assert.That(result.UpdatedText, Does.Not.Contain("class Widget"));
    }

    [Test]
    public async Task SafeDeleteByName_SinglePartType_DeletesTheType()
    {
        var code = "public class Widget\n{\n    public int Keep() => 1;\n}\n";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Widget.cs", code)]);
        _workspaceManager.SetTestSolution(solution);

        var result = await _engine.SafeDeleteSymbolAsync("Widget.cs", "Widget", "public class Widget", null, null);

        Assert.That(result.UpdatedText, Does.Not.Contain("class Widget"));
        Assert.That(result.UpdatedText, Does.Not.Contain("Keep"));
    }

    [Test]
    public async Task MemberRemove_TypeTwoPartsInOneFileNoSelector_IsAmbiguousWithTwoCandidates()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Widget.cs", TwoPartsOneFile)]);
        _workspaceManager.SetTestSolution(solution);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(() =>
            _memberEditEngine.RemoveMemberAsync("Widget.cs", "Widget"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Candidates!, Has.Count.EqualTo(2));
    }
}
