using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Resolution;

// plan_resolver_foundation Step 16 (D10, D30): RequireSingle never picks between an interface member and its
// implementation, and every ambiguity carries typed candidates. Asserts exception type, typed candidate fields and
// parsed syntax, never message text.
[TestFixture]
public sealed class PreferenceTests
{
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

    private const string UnrelatedSameSignature = """
        namespace N;

        public class Alpha
        {
            public void Run() { }
        }

        public class Beta
        {
            public void Run() { }
        }
        """;

    private IWorkspaceManager _workspaceManager = null!;
    private StructuralRefinementEngine _engine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestTools.Create<StructuralRefinementEngine>(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private static List<MethodDeclarationSyntax> Methods(string source, string name) =>
        CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == name).ToList();

    [Test]
    public void InterfaceAndImplementation_IsAmbiguousWithBothContainers()
    {
        var methods = Methods(InterfaceAndImplementation, "M");

        var ex = Assert.Throws<AmbiguousTargetException>(() => NameTargetLookup.RequireSingle(methods, "Method", "M"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Candidates, Is.Not.Null);
        Assert.That(ex.Candidates!.Select(c => c.ContainingType), Is.EquivalentTo(new[] { "IFoo", "Foo" }));
    }

    [Test]
    public void ObsoleteHelper_InterfaceAndImplementation_ReturnsFirst()
    {
        var methods = Methods(InterfaceAndImplementation, "M");

        // CS0618: the helper is [Obsolete] on purpose; this test pins that it still keeps the interface-or-implementation pick.
#pragma warning disable CS0618
        var result = NameTargetLookup.RequireSinglePreferringInterfacePair(methods, "Method", "M");
#pragma warning restore CS0618

        Assert.That(result, Is.SameAs(methods[0]));
    }

    [Test]
    public void UnrelatedSameSignature_IsAmbiguous()
    {
        var methods = Methods(UnrelatedSameSignature, "Run");

        var ex = Assert.Throws<AmbiguousTargetException>(() => NameTargetLookup.RequireSingle(methods, "Method", "Run"));

        Assert.That(ex!.Candidates, Is.Not.Null);
        Assert.That(ex.Candidates!.Select(c => c.ContainingType), Is.EquivalentTo(new[] { "Alpha", "Beta" }));
    }

    [Test]
    public async Task SafeDelete_InterfaceAndImplementation_NoSnippet_IsAmbiguous()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", InterfaceAndImplementation)]);
        _workspaceManager.SetTestSolution(solution);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(() =>
            _engine.SafeDeleteSymbolAsync("Test.cs", "M", null, null, null));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var solutionAfter = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var current = solutionAfter.Projects.Single().Documents.Single();
        Assert.That((await current.GetTextAsync()).ToString(), Is.EqualTo(InterfaceAndImplementation));
    }
}
