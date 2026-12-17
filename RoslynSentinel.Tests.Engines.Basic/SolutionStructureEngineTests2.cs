using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ErrorVocabulary;

using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
[Category("SolutionStructureEngine")] // sentinel:auto-category
public class SolutionStructureEngineTests2
{
    private FakeWorkspaceManager _mgr = null!;
    private SolutionStructureEngine _engine = null!;

    [SetUp]
    public void SetUp()
    {
        _mgr = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestTools.Create<SolutionStructureEngine>(_mgr);
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj",
            [("Other.cs", "public class Other {}")]));
    }

    [TearDown]
    public void TearDown()
    {
        _mgr?.Dispose();
    }

    [Test]
    public async Task FixMismatchedNamespaces_UnknownFile_ThrowsFileNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(
            async () => await _engine.FixMismatchedNamespacesAsync("NoSuchFile.cs"));
    }

    [Test]
    public async Task FindStructuralSmells_UnknownFile_Throws_ToolNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.FindStructuralSmellsAsync(filePath: "NoSuchFile.cs"));
    }

    [Test]
    public async Task FindStructuralSmells_MultipleTypesInOneFile_DetectsMultiTypeSmell()
    {
        // MultiType smell: more than one type declared in a single file
        const string source = @"
public class ClassA {}
public class ClassB {}
";
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj",
            [("TwoTypes.cs", source)]));

        var smells = await _engine.FindStructuralSmellsAsync(filePath: "TwoTypes.cs");

        Assert.That(smells.Select(s => s.ToString()), Has.Some.Contains("MULTI_TYPE"), "two types in one file should trigger a MultiType structural smell");
    }
}
