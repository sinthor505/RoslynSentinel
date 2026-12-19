using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Queries;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>Snippet and row picks: symbol info, blast radius, attribute rows and the constructor view never take the first of several.</summary>
[TestFixture]
public sealed class SnippetPickTests
{
    private const string FileName = "Probe.cs";

    private const string Calc = """
        public class Calc
        {
            public int Add(int left, int right)
            {
                return left + right;
            }

            public void Stop()
            {
                return;
            }
        }
        """;

    [Test]
    public async Task SymbolInfo_TwoNamesInAReturn_IsAmbiguousAndEachRowSelectsItsName()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Calc));
        var engine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(workspace.Manager);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(
            () => engine.GetSymbolInfoAsync(workspace.PathOf(FileName), "return left + right;"));

        Assert.That(ex!.Candidates, Has.Count.EqualTo(2));
        var picked = new List<string>();
        foreach (var candidate in ex.Candidates!)
        {
            var info = await engine.GetSymbolInfoAsync(workspace.PathOf(FileName), candidate.Selections!.Single().ContextSnippet!);
            picked.Add(info!.Name);
        }

        Assert.That(picked, Is.EqualTo(new[] { "left", "right" }));
    }

    [Test]
    public async Task BlastRadius_KeywordOnlySnippet_DoesNotClimbToTheEnclosingMethod()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Calc));
        var analyzer = Support.Basic.TestTools.Create<ImpactAnalyzer>(workspace.Manager);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await analyzer.AnalyzeImpactAsync(workspace.PathOf(FileName), "return;"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Symbol));
    }

    [Test]
    public async Task AttributeRows_Overloads_CarryTheirOwnSymbolIds()
    {
        const string source = """
            public class Calc
            {
                [System.Obsolete]
                public void Run() { }

                [System.Obsolete]
                public void Run(int count) { }
            }
            """;
        using var workspace = InMemoryWorkspace.Create((FileName, source));
        var usages = Support.Basic.TestTools.Create<UsageQueryEngine>(workspace.Manager);

        var rows = await usages.FindAttributeUsagesAsync("Obsolete");

        Assert.That(rows.Select(r => r.SymbolId), Is.EqualTo(new[] { "M:Calc.Run", "M:Calc.Run(System.Int32)" }));
    }

    [Test]
    public async Task AttributeRows_TwoSameNamedDeclarationsOnOneLine_LeaveSymbolFactsNull()
    {
        const string source = """
            public class Calc
            {
                [System.Obsolete] public void Run() { } public void Run(int count) { }
            }
            """;
        using var workspace = InMemoryWorkspace.Create((FileName, source));
        var usages = Support.Basic.TestTools.Create<UsageQueryEngine>(workspace.Manager);

        var row = (await usages.FindAttributeUsagesAsync("Obsolete")).Single();

        Assert.That(row.SymbolId, Is.Null);
        Assert.That(row.ContainingNamespace, Is.Null);
        Assert.That(row.ProjectName, Is.Null);
    }

    [Test]
    public async Task AttributeRows_ConstructorParameterAndMultiVariableField_CarryDeclaredSymbolFacts()
    {
        const string source = """
            namespace Ns;

            public class Calc
            {
                [System.Obsolete]
                public int a, b;

                [System.Obsolete]
                public Calc([System.Obsolete] int seed) { }
            }
            """;
        using var workspace = InMemoryWorkspace.Create((FileName, source));
        var usages = Support.Basic.TestTools.Create<UsageQueryEngine>(workspace.Manager);

        var rows = await usages.FindAttributeUsagesAsync("Obsolete");

        Assert.That(rows.Select(r => r.SymbolId), Is.EqualTo(new[] { "F:Ns.Calc.a", "M:Ns.Calc.#ctor(System.Int32)", null }));
        Assert.That(rows.Select(r => r.ContainingNamespace), Is.All.EqualTo("Ns"));
        Assert.That(rows.Select(r => r.ProjectName), Is.All.Not.Null);
    }

    private const string Widget = """
        public class Widget
        {
            static Widget()
            {
            }

            public Widget(int size)
            {
            }

            public Widget(string label)
            {
                var kept = label;
            }
        }

        public class Single
        {
            static Single()
            {
            }

            public Single(int only)
            {
            }
        }
        """;

    [Test]
    public async Task ConstructorView_TwoInstanceConstructors_IsAmbiguous()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Widget));
        var engine = Support.Basic.TestTools.Create<SignatureEditEngine>(workspace.Manager);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(
            () => engine.GetConstructorParametersAsync(workspace.PathOf(FileName), "Widget"));

        Assert.That(ex!.Candidates, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task ConstructorView_SnippetInsideAConstructor_SelectsIt()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Widget));
        var engine = Support.Basic.TestTools.Create<SignatureEditEngine>(workspace.Manager);

        var parameters = await engine.GetConstructorParametersAsync(workspace.PathOf(FileName), "Widget", "var kept = label;");

        Assert.That(parameters.Select(p => p.ParamName), Is.EqualTo(new[] { "label" }));
    }

    [Test]
    public async Task ConstructorView_StaticConstructorFirst_IsSkipped()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Widget));
        var engine = Support.Basic.TestTools.Create<SignatureEditEngine>(workspace.Manager);

        var parameters = await engine.GetConstructorParametersAsync(workspace.PathOf(FileName), "Single");

        Assert.That(parameters.Select(p => p.ParamName), Is.EqualTo(new[] { "only" }));
    }
}
