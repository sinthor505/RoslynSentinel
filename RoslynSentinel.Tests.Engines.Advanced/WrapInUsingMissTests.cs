using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.SmallRefactors;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Engines.Advanced;

/// <summary>Refusals of SemanticRefactoringEngine.WrapInUsingAsync.</summary>
[TestFixture]
[Category("MemberRefactoringEngine")] // sentinel:auto-category
public class WrapInUsingMissTests
{
    private IWorkspaceManager _workspaceManager;

    private const string SnippetMissSource = """
        public class Holder
        {
            public void Run()
            {
                var x = 1;
                System.Console.WriteLine(x);
            }
        }
        """;

    [SetUp]
    public void Setup() => _workspaceManager = FakeWorkspaceManager.ReadWrite();

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    public async Task WrapInUsing_SnippetMatchesNothing_ThrowsNotFound()
    {
        SetSource(SnippetMissSource, "WrapUsingMiss.cs");
        var semanticEngine = Support.Advanced.TestEnginesAdvanced.SemanticRefactoringEngine(_workspaceManager);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await semanticEngine.WrapInUsingAsync("WrapUsingMiss.cs", "no such text anywhere", null, null, "d"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task WrapInUsing_SnippetOnNonStatement_MessageNamesFoundKind()
    {
        SetSource(@"public class WrapUsingHdr
{
    public int X;
}", "WrapUsingHdr.cs");
        var semanticEngine = Support.Advanced.TestEnginesAdvanced.SemanticRefactoringEngine(_workspaceManager);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await semanticEngine.WrapInUsingAsync("WrapUsingHdr.cs", "public int X;", null, null, "d"));

        Assert.That(ex!.Message, Does.Contain("no statement is there"));
        Assert.That(ex.Message, Does.Contain("FieldDeclaration"));
    }

    [TestCase(0, 1)]
    [TestCase(1, 999)]
    [TestCase(3, 2)]
    public async Task WrapInUsing_LineRangeOutsideTheFile_ThrowsInvalidArgument(int startLine, int endLine)
    {
        SetSource(SnippetMissSource, "WrapUsingRange.cs");
        var semanticEngine = Support.Advanced.TestEnginesAdvanced.SemanticRefactoringEngine(_workspaceManager);

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () =>
            await semanticEngine.WrapInUsingAsync("WrapUsingRange.cs", startLine, endLine, "d"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }
}
