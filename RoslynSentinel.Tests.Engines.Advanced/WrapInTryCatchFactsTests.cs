#pragma warning disable CS8618
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Tests.Engines.Advanced;

// Typed facts on the refusals of BasicRefactoringEngine.WrapInTryCatchAsync. The model for the tool-level assert is
// WrapRangeTryCatchMissAdvancedTests (Tools.Advanced); this fixture checks the engine's Facts directly.
[TestFixture]
[Category("BasicRefactoringEngine")]
public class WrapInTryCatchFactsTests
{
    private IWorkspaceManager _workspaceManager;
    private TypeStructureEngine _engine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Advanced.TestEnginesAdvanced.TypeStructureEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager.Dispose();
    }

    [Test]
    public async Task WrapInTryCatch_NoBlockBody_CarriesOutlineFact()
    {
        // Line 5 is the Limit property: no block body contains it.
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Widget.cs", "namespace TestProj;\n\npublic class Widget\n{\n    public int Limit { get; set; }\n}\n")]);
        _workspaceManager.SetTestSolution(solution);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _engine.WrapInTryCatchAsync("Widget.cs", 5, 5));

        var hints = ex!.Facts.OfType<DeclarationNotFoundHint>().ToList();
        Assert.That(hints, Has.Count.EqualTo(1), "exactly one DeclarationNotFoundHint");
        Assert.That(hints[0].Key, Is.EqualTo(DeclarationNotFoundHintKey.NoneDeclared));
        Assert.That(hints[0].FilePath, Is.EqualTo("Widget.cs"));
    }
}
