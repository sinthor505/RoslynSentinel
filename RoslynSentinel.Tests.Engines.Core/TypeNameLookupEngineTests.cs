using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Core;

// plan_resolver_reads_and_ratchet Step 16: the engine's type-name lookups go through TypeNameLookup. Asserts exception types,
// missing-target kinds and result contents, never message wording.
[TestFixture]
public sealed class TypeNameLookupEngineTests
{
    private const string EmptyType = "IEmpty";

    private static readonly (string Name, Func<SymbolNavigationEngine, string, Task<int>> Run)[] Lookups =
    [
        ("FindAllImplementations", async (engine, name) => (await engine.FindAllImplementationsAsync(name)).Items.Count),
        ("GetTypeMembersDetail", async (engine, name) => (await engine.GetTypeMembersDetailAsync(name)).Items.Count),
        ("VerifyInterfaceCompleteness", async (engine, name) => (await engine.VerifyInterfaceCompletenessAsync(name)).Implementors.Count),
        ("FindExtensionMethods", async (engine, name) => (await engine.FindExtensionMethodsAsync(name)).Items.Count),
        ("GetTypeHierarchy", async (engine, name) =>
        {
            var report = await engine.GetTypeHierarchyAsync(name);
            return report.DerivedTypes.Count + report.ImplementingTypes.Count;
        }),
        ("FindStructuralInterfaceMatches", async (engine, name) => (await engine.FindStructuralInterfaceMatchesAsync(name, 3)).Items.Count),
    ];

    private static IEnumerable<TestCaseData> LookupRows()
        => Lookups.Select((lookup, index) => new TestCaseData(index).SetArgDisplayNames(lookup.Name));

    private FakeWorkspaceManager _workspaceManager = null!;
    private SymbolNavigationEngine _engine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private Solution Load(params (string name, string content)[] files)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", files);
        _workspaceManager.SetTestSolution(solution);
        return solution;
    }

    [Test]
    public async Task Hierarchy_TwoNamespaces_IsAmbiguous()
    {
        Load(("A.cs", "namespace A { public class Foo { } }"), ("B.cs", "namespace B { public class Foo { } }"));

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(() => _engine.GetTypeHierarchyAsync("Foo"));

        Assert.That(ex!.Candidates, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task Hierarchy_MissingType_IsNotFound()
    {
        Load(("A.cs", "public class Foo { }"));

        var ex = await Assert.ThrowsAsync<NotFoundException>(() => _engine.GetTypeHierarchyAsync("Missing"));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Type));
        Assert.That(ex.MissingTargetName, Is.EqualTo("Missing"));
    }

    [TestCaseSource(nameof(LookupRows))]
    public async Task EveryTypeLookup_MissingType_IsNotFound(int row)
    {
        Load(("A.cs", "public interface " + EmptyType + " { }"));

        var ex = await Assert.ThrowsAsync<NotFoundException>(() => Lookups[row].Run(_engine, "IMissing"));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Type));
    }

    [TestCaseSource(nameof(LookupRows))]
    public async Task EveryTypeLookup_FoundEmpty_ReturnsEmpty(int row)
    {
        Load(("A.cs", "public interface " + EmptyType + " { }"));

        var count = await Lookups[row].Run(_engine, EmptyType);

        Assert.That(count, Is.Zero);
    }

    [Test]
    public async Task ArityPick_CarriesTheSelection()
    {
        Load(("A.cs", "public class Box { } public class Box<T> { }"));

        var members = await _engine.GetTypeMembersDetailAsync("Box");

        Assert.That(members.Selection?.Rule, Is.EqualTo(SelectionRules.Arity));
    }

    [Test]
    public async Task CompilerHint_OneClash_KeepsOtherCandidates()
    {
        // The implementer "Alpha" shares its simple name with an unrelated class, so only that candidate drops out.
        var solution = Load(
            ("Pricing.cs", "namespace A { public interface IPricing { } public class Alpha : IPricing { } public class Beta : IPricing { } }"),
            ("Other.cs", "namespace B { public class Alpha { } }"),
            ("Checkout.cs", "namespace A { public class Checkout { private readonly IPricing _calculator = new(); } }"));
        var compilation = await solution.Projects.Single().GetCompilationAsync();
        var diagnostics = compilation!.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.ToInfo())
            .ToList();
        Assert.That(diagnostics.Select(d => d.Id), Does.Contain("CS0144"), "fixture must produce the CS0144");

        var description = (await CompilerErrorLookupHelper.DescribeAsync(new DiagnosticReport(true, diagnostics, null), _engine)).Text;

        Assert.That(description, Does.Contain("Beta"));
        Assert.That(description, Does.Not.Contain("Alpha"));
    }

    [Test]
    public async Task EngineContainerName_FiltersByNamespace()
    {
        Load(
            ("A.cs", "namespace A { public interface IFoo { } public class FromA : IFoo { } }"),
            ("B.cs", "namespace B { public interface IFoo { } public class FromB : IFoo { } }"));

        var found = await _engine.FindAllImplementationsAsync("IFoo", containerName: "B");

        Assert.That(found.Items.Select(i => i.TypeName), Has.Exactly(1).Contains("FromB"));
        Assert.That(found.Items, Has.Count.EqualTo(1));
    }
}
