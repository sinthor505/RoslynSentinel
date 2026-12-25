using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Core;

/// <summary>Which symbol a usage search is about: family rule, ambiguity, test-project filter, hidden family hits and not-found.</summary>
[TestFixture]
[Category("SymbolNavigationEngine")]
public class UsageTargetSearchTests
{
    private const string FamilySource = """
        public interface IRunner { void Run(); }
        public class Impl : IRunner { public void Run() { } }
        public class Consumer
        {
            public void ViaInterface(IRunner runner) { runner.Run(); }
            public void ViaImpl(Impl impl) { impl.Run(); }
        }
        """;

    private const string UnrelatedSource = """
        public class Alpha { public void Run() { } }
        public class Beta { public void Run() { } }
        """;

    private const string OwnConstructorSource = """
        public class Svc { public Svc() { } }
        public class User { public Svc Make() => new Svc(); }
        """;

    private const string TestSdkCsproj =
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"18.10.1\" />\n  </ItemGroup>\n</Project>\n";

    private sealed record Harness(IWorkspaceManager Workspace, SymbolNavigationEngine Engine, string? Root = null) : IDisposable
    {
        public void Dispose()
        {
            Workspace.Dispose();
            if (Root != null && Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }

    private static Harness Create(Solution solution, string? root = null)
    {
        var workspace = FakeWorkspaceManager.ReadWrite();
        var engine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(workspace);
        workspace.SetTestSolution(solution);
        return new Harness(workspace, engine, root);
    }

    private static Harness Create(params (string Name, string Content)[] files)
        => Create(TestSolutionBuilder.CreateSolutionWithProject("TestProj", files));

    // A production and a test project declaring same-named methods. TestProjectDetector reads the test csproj from disk.
    private static Harness CreateWithTestProject()
    {
        var root = Path.Combine(Path.GetTempPath(), "UsageTargetSearchTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Tests"));
        File.WriteAllText(Path.Combine(root, "Tests", "Tests.csproj"), TestSdkCsproj);
        var solution = TestSolutionBuilder.CreateSolution(
            root,
            new TestProjectSpec("Prod", [], [new TestSourceFile("Prod.cs", "public class Prod { public void Run() { } }")]),
            new TestProjectSpec("Tests", [], [new TestSourceFile("Spec.cs", "public class Spec { public void Run() { } }")]));
        return Create(solution, root);
    }

    private static IEnumerable<string> Callers(UsageSearchHits<CallerInfo> hits) => hits.Items.Select(c => c.CallerMethod);

    [TestCase(null)]
    [TestCase("A.cs")]
    public async Task SameNameUnrelatedTypes_IsAmbiguousAndEachRowSelectsOne(string? filePath)
    {
        using var h = Create(("A.cs", UnrelatedSource));

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(() => h.Engine.FindCallersWithTargetAsync(filePath, "Run"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Candidates!.Count(c => c.Counted), Is.EqualTo(2));
        foreach (var candidate in ex.Candidates!)
        {
            var selection = candidate.Selections![0];
            var retry = await h.Engine.FindCallersWithTargetAsync(selection.FilePath ?? filePath, "Run", selection.ContextSnippet, containingType: selection.ContainerName);

            Assert.That(retry.Target.Symbol!.Locations[0].GetLineSpan().StartLinePosition.Line + 1, Is.EqualTo(candidate.Line));
        }
    }

    [TestCase(null)]
    [TestCase("A.cs")]
    public async Task InterfaceAndImplementer_Callers_ResolvesFamilyRoot(string? filePath)
    {
        using var h = Create(("A.cs", FamilySource));

        var hits = await h.Engine.FindCallersWithTargetAsync(filePath, "Run");

        Assert.That(hits.Target.Symbol!.ContainingType.Name, Is.EqualTo("IRunner"));
        Assert.That(hits.Target.Selection!.Rule, Is.EqualTo(SelectionRules.Family));
        Assert.That(hits.Target.Selection.Others.Select(o => o.ContainingType), Is.EqualTo(new[] { "Impl" }));
        Assert.That(hits.Target.ExplicitlySelected, Is.False);
        Assert.That(Callers(hits), Is.EquivalentTo(new[] { "ViaInterface", "ViaImpl" }));
        Assert.That(hits.HiddenCount, Is.Zero);
        Assert.That(hits.HiddenMembers, Is.Empty);
    }

    [Test]
    public async Task ByName_VirtualAndOverride_References_ResolvesFamilyRoot()
    {
        using var h = Create(("A.cs", """
            public class Root { public virtual void Run() { } }
            public class Derived : Root { public override void Run() { } }
            """));

        var callers = await h.Engine.FindCallersWithTargetAsync(null, "Run");
        var implementations = await h.Engine.FindImplementationsWithTargetAsync(null, "Run", familyAsOneTarget: true);

        Assert.That(callers.Target.Symbol!.ContainingType.Name, Is.EqualTo("Root"));
        Assert.That(callers.Target.Selection!.Rule, Is.EqualTo(SelectionRules.Family));
        Assert.That(implementations.Target.Symbol!.ContainingType.Name, Is.EqualTo("Root"));
        Assert.That(implementations.Items, Has.Count.EqualTo(1));
        Assert.That(implementations.Items[0].TypeName, Does.StartWith("Derived."));
    }

    [Test]
    public async Task ByName_TwoInterfacesSameMemberName_IsAmbiguous()
    {
        using var h = Create(("A.cs", """
            public interface IA { void Run(); }
            public interface IB { void Run(); }
            public class Both : IA, IB { public void Run() { } }
            """));

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(() => h.Engine.FindCallersWithTargetAsync(null, "Run"));

        Assert.That(ex!.Candidates!.Where(c => c.Counted).Select(c => c.ContainingType), Is.EquivalentTo(new[] { "IA", "IB", "Both" }));
    }

    [Test]
    public async Task ByName_TestProjectCandidate_ExcludedWhenIncludeTestsFalse()
    {
        using var h = CreateWithTestProject();

        var hits = await h.Engine.FindCallersWithTargetAsync(null, "Run", includeTests: false);

        Assert.That(hits.Target.Symbol!.ContainingType.Name, Is.EqualTo("Prod"));
        Assert.That(hits.Target.Selection!.Rule, Is.EqualTo(SelectionRules.IncludeTests));
        Assert.That(hits.Target.Selection.Trace!.Excluded.Select(e => e.Rule), Is.EqualTo(new[] { SelectionRules.IncludeTests }));
    }

    [Test]
    public async Task ByName_TestProjectCandidate_CountsWhenIncludeTestsTrue()
    {
        using var h = CreateWithTestProject();

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(() => h.Engine.FindCallersWithTargetAsync(null, "Run", includeTests: true));

        Assert.That(ex!.Candidates!.Count(c => c.Counted), Is.EqualTo(2));
    }

    [TestCase("Impl", "ViaImpl", "IRunner")]
    [TestCase("IRunner", "ViaInterface", "Impl")]
    public async Task ByName_ContainerNarrowsFamily_KeepsOwnCallSitesAndCountsHidden(string container, string ownCaller, string hiddenType)
    {
        using var h = Create(("A.cs", FamilySource));

        var hits = await h.Engine.FindCallersWithTargetAsync(null, "Run", containingType: container);

        Assert.That(hits.Target.ExplicitlySelected, Is.True);
        Assert.That(Callers(hits), Is.EqualTo(new[] { ownCaller }));
        Assert.That(hits.HiddenCount, Is.EqualTo(1));
        Assert.That(hits.HiddenMembers, Has.Count.EqualTo(1));
        Assert.That(hits.HiddenMembers[0], Does.Contain(hiddenType));
    }

    [Test]
    public async Task ByName_ContainerWithNothingElseToHide_HasZeroHidden()
    {
        using var h = Create(("A.cs", """
            public interface IRunner { void Run(); }
            public class Impl : IRunner { public void Run() { } }
            public class Consumer { public void ViaInterface(IRunner runner) { runner.Run(); } }
            """));

        var hits = await h.Engine.FindCallersWithTargetAsync(null, "Run", containingType: "IRunner");

        Assert.That(Callers(hits), Is.EqualTo(new[] { "ViaInterface" }));
        Assert.That(hits.HiddenCount, Is.Zero);
        Assert.That(hits.HiddenMembers, Is.Empty);
    }

    [Test]
    public async Task ByName_InterfaceAndImplementer_Implementations_Resolves()
    {
        using var h = Create(("A.cs", FamilySource));

        var hits = await h.Engine.FindImplementationsWithTargetAsync(null, "Run");

        Assert.That(hits.Target.Symbol!.ContainingType.Name, Is.EqualTo("IRunner"));
        Assert.That(hits.Items, Has.Count.EqualTo(1));
        Assert.That(hits.Items[0].TypeName, Does.StartWith("Impl."));
    }

    [Test]
    public async Task ByName_DottedContainer_MatchesTheExactChain()
    {
        using var h = Create(("A.cs", """
            namespace N1 { public class Outer { public void Run() { } } }
            namespace N2 { public class Outer { public void Run() { } } }
            """));

        var hits = await h.Engine.FindCallersWithTargetAsync(null, "Run", containingType: "N1.Outer");
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => h.Engine.FindCallersWithTargetAsync(null, "Run", containingType: "N3.Outer"));

        Assert.That(hits.Target.Symbol!.ContainingNamespace.Name, Is.EqualTo("N1"));
        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Symbol));
        Assert.That(ex.Candidates, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task ByName_SnippetMatchingTwoDocuments_IsAmbiguous()
    {
        using var h = Create(
            ("A.cs", "public class Alpha\n{\n    public void Run() { }\n}"),
            ("B.cs", "public class Beta\n{\n    public void Run() { }\n}"));

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(() => h.Engine.FindCallersWithTargetAsync(null, "Run", contextSnippet: "public void Run() { }"));

        Assert.That(ex!.Candidates!.Where(c => c.Counted).Select(c => c.ContainingType), Is.EquivalentTo(new[] { "Alpha", "Beta" }));
    }

    [Test]
    public async Task ByName_LinkedFile_CountsOnce()
    {
        var root = Path.Combine(Path.GetTempPath(), "UsageTargetSearchTests_linked");
        var shared = new TestSourceFile("Shared.cs", "public class Shared { public void Run() { } }", Path.Combine(root, "Shared.cs"));
        using var h = Create(TestSolutionBuilder.CreateSolution(root, new TestProjectSpec("One", [], [shared]), new TestProjectSpec("Two", [], [shared])));

        var hits = await h.Engine.FindCallersWithTargetAsync(null, "Run");

        Assert.That(hits.Target.Symbol!.ContainingType.Name, Is.EqualTo("Shared"));
    }

    [TestCase(null)]
    [TestCase("A.cs")]
    public async Task TypeWithOwnConstructor_ResolvesTypeWithSelection(string? filePath)
    {
        using var h = Create(("A.cs", OwnConstructorSource));

        var callers = await h.Engine.FindCallersWithTargetAsync(filePath, "Svc");
        var implementations = await h.Engine.FindImplementationsWithTargetAsync(filePath, "Svc");

        foreach (var target in new[] { callers.Target, implementations.Target })
        {
            Assert.That(target.Symbol, Is.InstanceOf<INamedTypeSymbol>());
            Assert.That(target.Selection!.Rule, Is.EqualTo(SelectionRules.TypeOverOwnConstructor));
            Assert.That(target.Selection.Others, Has.Count.EqualTo(1));
        }
    }

    [Test]
    public async Task FileScoped_ExplicitImplementation_SnippetSelectsIt()
    {
        using var h = Create(("A.cs", """
            public interface IFoo { void M(); }
            public class Foo : IFoo
            {
                void IFoo.M() { }
            }
            public class Consumer { public void Use(IFoo foo) { foo.M(); } }
            """));

        var hits = await h.Engine.FindCallersWithTargetAsync("A.cs", "M", contextSnippet: "void IFoo.M() { }");

        Assert.That(hits.Target.Symbol!.ContainingType.Name, Is.EqualTo("Foo"));
        Assert.That(((IMethodSymbol)hits.Target.Symbol).ExplicitInterfaceImplementations, Has.Length.EqualTo(1));
        Assert.That(hits.Items, Is.Empty, "the only call binds to the interface member");
    }

    [TestCase(null)]
    [TestCase("A.cs")]
    public async Task UnresolvedTarget_IsNotFoundNotEmpty(string? filePath)
    {
        using var h = Create(("A.cs", UnrelatedSource));

        var callers = await Assert.ThrowsAsync<NotFoundException>(() => h.Engine.FindCallersWithTargetAsync(filePath, "Missing"));
        var implementations = await Assert.ThrowsAsync<NotFoundException>(() => h.Engine.FindImplementationsWithTargetAsync(filePath, "Missing"));

        foreach (var ex in new[] { callers!, implementations! })
        {
            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
            Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Symbol));
        }
    }

    [Test]
    public async Task UnresolvedTarget_KeepsFacts()
    {
        using var h = Create(("A.cs", UnrelatedSource));

        var ex = await Assert.ThrowsAsync<NotFoundException>(() => h.Engine.FindImplementationsWithTargetAsync("A.cs", "Missing"));

        Assert.That(ex!.Facts.OfType<DeclarationNotFoundHint>().Select(f => f.Key), Does.Contain(DeclarationNotFoundHintKey.NoSimilarName));
    }

    [Test]
    public async Task Implementations_ZeroResults_ReturnsTarget()
    {
        using var h = Create(("A.cs", "public interface IFoo { void M(); }"));

        var hits = await h.Engine.FindImplementationsWithTargetAsync(null, "M");

        Assert.That(hits.Target.Symbol!.ContainingType.Name, Is.EqualTo("IFoo"));
        Assert.That(hits.Items, Is.Empty);
    }

    [Test]
    public async Task ByName_SnippetMissForAType_OffersTheCallWithoutTheSnippet()
    {
        using var h = Create(("A.cs", OwnConstructorSource));

        var callers = await Assert.ThrowsAsync<NotFoundException>(() => h.Engine.FindCallersWithTargetAsync(null, "Svc", contextSnippet: "no such line"));
        var implementations = await Assert.ThrowsAsync<NotFoundException>(() => h.Engine.FindImplementationsWithTargetAsync(null, "Svc", contextSnippet: "no such line"));

        foreach (var ex in new[] { callers!, implementations! })
        {
            var retry = ex.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>().Single();
            Assert.That(retry.Set, Is.Empty);
            Assert.That(retry.Remove, Is.EqualTo(new[] { "contextSnippet", "lineBefore", "lineAfter" }));
        }
    }
}
