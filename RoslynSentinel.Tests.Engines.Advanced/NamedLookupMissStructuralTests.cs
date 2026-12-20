using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

/// <summary>
/// A caller-named file or method that does not exist throws NotFoundException in
/// OutParamRefactoringEngine and in the file-named methods of StructuralRefactoringEngine.
/// </summary>
[TestFixture]
public class NamedLookupMissStructuralTests
{
    private IWorkspaceManager _workspaceManager;
    private OutParamRefactoringEngine _outParamEngine;
    private StructuralRefactoringEngine _structuralEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("C.cs", "public class C { public void M(out int x, out int y) { x=1; y=2; } }")]));
        _outParamEngine = new OutParamRefactoringEngine(_workspaceManager);
        _structuralEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    [Test]
    public async Task ConvertOutParamsToValueTupleAsync_MissingFile_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _outParamEngine.ConvertOutParamsToValueTupleAsync("DoesNotExist.cs", "M"));
    }

    [Test]
    public async Task ConvertOutParamsToValueTupleAsync_MissingMethod_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _outParamEngine.ConvertOutParamsToValueTupleAsync("C.cs", "NonExistentMethod"));
    }

    [Test]
    public async Task ExtractSuperclassAsync_MissingFile_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _structuralEngine.ExtractSuperclassAsync(["DoesNotExist.cs"], ["Dog"], "AnimalBase"));
    }

    [Test]
    public async Task ExtractMembersToPartialWithSourceAsync_MissingFile_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _structuralEngine.ExtractMembersToPartialWithSourceAsync("DoesNotExist.cs", "Dog", ["Bark"]));
    }
}
