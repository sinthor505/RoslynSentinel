using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Tests.Resolution;

// plan_resolver_foundation Step 12 (D9, D10, D37, D38): summary-comment add, remove and view refuse a container that
// holds no declaration of the name, no longer prefer an implementation over an interface member, and treat a type
// beside its own constructor as ambiguous until preferredTarget, containingTypeName or a snippet selects one.
// Asserts exception type, typed candidate fields and which node carries the doc trivia, never message text.
[TestFixture]
public sealed class SummaryCommentContainerTests
{
    private const string TwoClasses = """
        namespace N;

        public class A
        {
            /// <summary>A's summary.</summary>
            public void M() { }
        }

        public class B
        {
            public void M() { }
        }
        """;

    private const string TypeAndConstructor = """
        namespace N;

        public class Foo
        {
            public Foo(int x) { }
        }
        """;

    private const string TypeAndConstructorBothDocumented = """
        namespace N;

        /// <summary>Class summary.</summary>
        public class Foo
        {
            /// <summary>Ctor summary.</summary>
            public Foo(int x) { }
        }
        """;

    private const string InterfaceAndImplementation = """
        namespace N;

        public interface IFoo
        {
            void M();
        }

        public class Foo : IFoo
        {
            public void M() { }
        }
        """;

    private const string ConstructorlessType = """
        namespace N;

        public class Plain
        {
        }
        """;

    private IWorkspaceManager _workspaceManager = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private static bool HasDoc(SyntaxNode node) =>
        node.GetLeadingTrivia().Any(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia));

    private static SyntaxNode Root(string text) => CSharpSyntaxTree.ParseText(text).GetRoot();

    [Test]
    public async Task Add_WrongContainer_IsNotFound()
    {
        SetSource(TwoClasses);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await new SummaryCommentEditor(_workspaceManager).AddSummaryCommentAsync("Test.cs", "M", "New summary.", containingTypeName: "C"));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Declaration));
        Assert.That(ex.Candidates, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    public async Task Remove_WrongContainer_IsNotFound()
    {
        SetSource(TwoClasses);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await new SummaryCommentEditor(_workspaceManager).RemoveSummaryCommentAsync("Test.cs", "M", containingTypeName: "C"));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Declaration));
        Assert.That(ex.Candidates, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    public async Task View_RightContainer_ReturnsTheSummary()
    {
        SetSource(TwoClasses);

        var viewed = await new SummaryCommentEditor(_workspaceManager).GetSummaryCommentAsync("Test.cs", "M", containingTypeName: "A");

        Assert.That(viewed.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(viewed.SummaryText, Is.EqualTo("A's summary."));
    }

    [Test]
    public async Task Add_ContainerNamesTheInterface_CommentsItsMember()
    {
        SetSource(InterfaceAndImplementation);

        var result = await new SummaryCommentEditor(_workspaceManager).AddSummaryCommentAsync("Test.cs", "M", "Does M.", containingTypeName: "IFoo");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        var methods = Root(result.UpdatedText).DescendantNodes().OfType<MethodDeclarationSyntax>().ToList();
        Assert.That(HasDoc(methods.Single(m => m.Parent is InterfaceDeclarationSyntax)), Is.True);
        Assert.That(HasDoc(methods.Single(m => m.Parent is ClassDeclarationSyntax)), Is.False);
    }

    [Test]
    public async Task Add_ClassTargetContainerNamesTheType_CommentsTheType()
    {
        SetSource(TypeAndConstructor);

        var result = await new SummaryCommentEditor(_workspaceManager).AddSummaryCommentAsync("Test.cs", "Foo", "The Foo.", containingTypeName: "Foo", preferredTarget: PreferredTarget.@class);

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        var root = Root(result.UpdatedText);
        Assert.That(HasDoc(root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single()), Is.True);
        Assert.That(HasDoc(root.DescendantNodes().OfType<ConstructorDeclarationSyntax>().Single()), Is.False);
    }

    [Test]
    public async Task Add_ContainerNamesCtorlessType_CommentsTheType()
    {
        SetSource(ConstructorlessType);

        var result = await new SummaryCommentEditor(_workspaceManager).AddSummaryCommentAsync("Test.cs", "Plain", "The Plain.", containingTypeName: "Plain");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(HasDoc(Root(result.UpdatedText).DescendantNodes().OfType<ClassDeclarationSyntax>().Single()), Is.True);
    }

    [Test]
    public async Task Add_TypeAndOwnConstructor_NoPreference_IsAmbiguousWithBoth()
    {
        SetSource(TypeAndConstructor);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
            await new SummaryCommentEditor(_workspaceManager).AddSummaryCommentAsync("Test.cs", "Foo", "Foo summary."));

        Assert.That(ex!.Candidates, Is.Not.Null);
        Assert.That(ex.Candidates, Has.Count.EqualTo(2));
        Assert.That(ex.Candidates!.Select(c => c.Kind).Distinct().Count(), Is.EqualTo(2));
    }

    [Test]
    public async Task Remove_TypeAndOwnConstructor_NoPreference_IsAmbiguous()
    {
        SetSource(TypeAndConstructorBothDocumented);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
            await new SummaryCommentEditor(_workspaceManager).RemoveSummaryCommentAsync("Test.cs", "Foo"));

        Assert.That(ex!.Candidates, Is.Not.Null);
        Assert.That(ex.Candidates, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task Add_SnippetOnConstructorLine_NoPreference_CommentsTheConstructor()
    {
        SetSource(TypeAndConstructor);

        var result = await new SummaryCommentEditor(_workspaceManager).AddSummaryCommentAsync("Test.cs", "Foo", "Builds a Foo.", contextSnippet: "public Foo(int x)");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        var root = Root(result.UpdatedText);
        Assert.That(HasDoc(root.DescendantNodes().OfType<ConstructorDeclarationSyntax>().Single()), Is.True);
        Assert.That(HasDoc(root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single()), Is.False);
    }

    [Test]
    public async Task View_TypeAndOwnConstructor_NoPreference_ReturnsTheConstructorSummary()
    {
        SetSource(TypeAndConstructorBothDocumented);

        var viewed = await new SummaryCommentEditor(_workspaceManager).GetSummaryCommentAsync("Test.cs", "Foo");

        Assert.That(viewed.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(viewed.SummaryText, Is.EqualTo("Ctor summary."));
    }

    [Test]
    public async Task Add_PreferredTargetConstructor_NoDeclaredConstructor_IsNotFound()
    {
        SetSource(ConstructorlessType);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await new SummaryCommentEditor(_workspaceManager).AddSummaryCommentAsync("Test.cs", "Plain", "The Plain.", preferredTarget: PreferredTarget.constructor));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Constructor));
    }

    [Test]
    public async Task Remove_PreferredTargetConstructor_NoDeclaredConstructor_IsNotFound()
    {
        SetSource(ConstructorlessType);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await new SummaryCommentEditor(_workspaceManager).RemoveSummaryCommentAsync("Test.cs", "Plain", preferredTarget: PreferredTarget.constructor));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Constructor));
    }
}
