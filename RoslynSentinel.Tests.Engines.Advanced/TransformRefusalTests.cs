using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("CodeGenerationEngine")]
public class TransformRefusalTests
{
    private IWorkspaceManager _mgr = null!;

    [SetUp]
    public void SetUp() => _mgr = FakeWorkspaceManager.ReadWrite();

    [TearDown]
    public void TearDown() => _mgr?.Dispose();

    private void SetSource(string source) =>
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { ("Test.cs", source) }));

    [Test]
    public async Task ConvertExpressionBody_DocumentedToExpressionValue_ConvertsToExpression()
    {
        SetSource("class C { int M() { return 1; } }");
        var engine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_mgr);

        var result = await engine.ConvertExpressionBodyAsync("Test.cs", "M", "ToExpression");

        Assert.That(result.UpdatedText, Does.Contain("=> 1"));
    }

    [Test]
    public async Task ConvertExpressionBody_UnknownDirection_ThrowsInvalidArgument()
    {
        SetSource("class C { int M() => 1; }");
        var engine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_mgr);

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await engine.ConvertExpressionBodyAsync("Test.cs", "M", "Sideways"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [TestCase("public interface IThing { event System.Action Changed; }")]
    [TestCase("public interface IBase { void A(); } public interface IThing : IBase { }")]
    [TestCase("public interface IThing { void M(ref int x); }")]
    [TestCase("public interface IThing { void M(params int[] x); }")]
    [TestCase("public interface IThing { void M<T>(T x) where T : class; }")]
    [TestCase("public interface IThing { int Value { get; init; } }")]
    public async Task GenerateDecorator_UnsupportedShape_ThrowsTargetIneligible(string source)
    {
        SetSource(source);
        var engine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.CodeGenerationEngine(_mgr);

        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () => await engine.GenerateDecoratorClassAsync("IThing"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }
}
