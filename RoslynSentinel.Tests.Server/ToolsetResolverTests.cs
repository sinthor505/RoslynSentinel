using System.Linq;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Tests.Server;

// Fake catalog: AlphaTools (Alpha1, Alpha2) is the only wildcard class; BetaTools (Beta1, Beta2) is not.
// StatusTools holds McpServerStatus so that the status tool can be excluded by name.
[TestFixture]
public class ToolsetResolverTests
{
    private const string StatusTool = "McpServerStatus";
    private const string SearchTool = "McpToolSearch";

    [Test]
    public void ClassShorthand_ExpandsToItsTools()
    {
        var result = ResolveRoot(Def("root", tools: ["AlphaTools"]), Loader());

        Assert.That(result.EnabledToolNames, Is.EquivalentTo(new[] { "Alpha1", "Alpha2", StatusTool, SearchTool }));
    }

    [Test]
    public void ClassName_IsCaseInsensitive()
    {
        var result = ResolveRoot(Def("root", tools: ["alphatools"]), Loader());

        Assert.That(result.EnabledToolNames, Is.EquivalentTo(new[] { "Alpha1", "Alpha2", StatusTool, SearchTool }));
    }

    [Test]
    public void Wildcard_ExpandsToWildcardClasses()
    {
        var result = ResolveRoot(Def("root", tools: ["*"]), Loader());

        Assert.That(result.EnabledToolNames, Is.EquivalentTo(new[] { "Alpha1", "Alpha2", StatusTool, SearchTool }));
    }

    [Test]
    public void Wildcard_InExclude_IsAProblem()
    {
        var ex = Assert.Throws<ToolsetValidationException>(() => ResolveRoot(Def("root", exclude: ["*"]), Loader()));

        Assert.That(ex!.Problems.Select(p => p.Kind), Is.EqualTo(new[] { ToolsetProblemKind.WildcardOutsideTools }));
    }

    [Test]
    public void Extends_UnionsThenExcludesAcrossChain()
    {
        var baseSet = Def("base", tools: ["Alpha1", "Beta1"]);
        var mid = Def("mid", extends: ["base"], tools: ["Alpha2"], exclude: ["Beta1"]);

        var result = ResolveRoot(Def("root", extends: ["mid"]), Loader(baseSet, mid));

        Assert.That(result.EnabledToolNames, Is.EquivalentTo(new[] { "Alpha1", "Alpha2", StatusTool, SearchTool }));
        Assert.That(result.LockedToolNames, Is.EquivalentTo(new[] { "Beta1" }));
    }

    [Test]
    public void Extends_UnknownToolset_IsAProblem()
    {
        var ex = Assert.Throws<ToolsetValidationException>(() =>
            ResolveRoot(Def("root", extends: ["missing"]), Loader()));

        Assert.That(ex!.Problems.Select(p => (p.Kind, p.Name)),
            Is.EqualTo(new[] { (ToolsetProblemKind.UnknownToolset, "missing") }));
    }

    [Test]
    public void Cycle_IsAProblem()
    {
        var a = Def("a", extends: ["b"]);
        var b = Def("b", extends: ["a"]);

        var ex = Assert.Throws<ToolsetValidationException>(() => ResolveRoot(a, Loader(a, b)));

        Assert.That(ex!.Problems.Select(p => p.Kind), Does.Contain(ToolsetProblemKind.Cycle));
    }

    [Test]
    public void UnknownNames_AllReportedWithCandidates()
    {
        var ex = Assert.Throws<ToolsetValidationException>(() =>
            ResolveRoot(Def("root", tools: ["Alpha9", "Beta3"]), Loader()));

        Assert.That(ex!.Problems.Count, Is.EqualTo(2));
        Assert.That(ex.Problems.All(p => p.Kind == ToolsetProblemKind.UnknownName), Is.True);
        Assert.That(ex.Problems.Single(p => p.Name == "Alpha9").Candidates, Does.Contain("Alpha1"));
        Assert.That(ex.Problems.Single(p => p.Name == "Beta3").Candidates, Does.Contain("Beta1"));
    }

    [Test]
    public void StatusTool_AddedUnlessExcluded()
    {
        var added = ResolveRoot(Def("root", tools: ["Alpha1"]), Loader());
        var excluded = ResolveRoot(Def("root", tools: ["Alpha1"], exclude: [StatusTool]), Loader());

        Assert.That(added.EnabledToolNames, Does.Contain(StatusTool));
        Assert.That(excluded.EnabledToolNames, Does.Not.Contain(StatusTool));
    }

    [Test]
    public void Resolve_EveryShippedToolset_HasAlwaysAvailableToolsUnlessExcluded()
    {
        Assert.That(ToolsetFileLoader.ShippedNames, Is.Not.Empty);
        foreach (var toolsetName in ToolsetFileLoader.ShippedNames)
        {
            var result = ToolsetResolver.Resolve(ToolsetFileLoader.LoadShipped(toolsetName), ToolSurfaceSource.Shipped,
                ToolsetFileLoader.TryLoadShipped, DeclaredToolCatalog.Instance);

            foreach (var tool in ToolSurfaceNames.AlwaysAvailable)
            {
                Assert.That(result.EnabledToolNames.Contains(tool), Is.EqualTo(!result.LockedToolNames.Contains(tool)),
                    $"{toolsetName}: {tool}");
            }
        }
    }

    [Test]
    public void Excluded_AreLocked()
    {
        var result = ResolveRoot(Def("root", tools: ["AlphaTools"], exclude: ["Alpha2"]), Loader());

        Assert.That(result.LockedToolNames, Is.EquivalentTo(new[] { "Alpha2" }));
        Assert.That(result.EnabledToolNames, Is.EquivalentTo(new[] { "Alpha1", StatusTool, SearchTool }));
    }

    [Test]
    public void ResolveNames_ToolsetEntry_ExpandsItsChain()
    {
        var baseSet = Def("base", tools: ["Beta1"]);
        var toolset = Def("ts", extends: ["base"], tools: ["Alpha1"]);

        var names = ToolsetResolver.ResolveNames(["ts"], Loader(baseSet, toolset), new FakeCatalog());

        Assert.That(names, Is.EquivalentTo(new[] { "Alpha1", "Beta1" }));
    }

    [Test]
    public void ResolveNames_ToolBeatsToolsetOfSameName()
    {
        var shadow = Def("Alpha1", tools: ["Beta1"]);

        var names = ToolsetResolver.ResolveNames(["Alpha1"], Loader(shadow), new FakeCatalog());

        Assert.That(names, Is.EquivalentTo(new[] { "Alpha1" }));
    }

    [Test]
    public void ResolveNames_NeverAddsStatusTool()
    {
        var names = ToolsetResolver.ResolveNames(["Alpha1", "AlphaTools"], Loader(), new FakeCatalog());

        Assert.That(names, Is.EquivalentTo(new[] { "Alpha1", "Alpha2" }));
        Assert.That(names, Does.Not.Contain(StatusTool));
    }

    private static ToolsetResolveResult ResolveRoot(ToolsetDefinition root, Func<string, ToolsetDefinition?> loader) =>
        ToolsetResolver.Resolve(root, ToolSurfaceSource.Inline, loader, new FakeCatalog());

    private static ToolsetDefinition Def(string name, string[]? tools = null, string[]? exclude = null,
        string[]? extends = null) =>
        new(name, null, extends ?? [], tools ?? [], exclude ?? []);

    private static Func<string, ToolsetDefinition?> Loader(params ToolsetDefinition[] definitions)
    {
        var byName = definitions.ToDictionary(d => d.Name, StringComparer.OrdinalIgnoreCase);
        return name => byName.TryGetValue(name, out var found) ? found : null;
    }

    private sealed class FakeCatalog : IDeclaredToolCatalog
    {
        public IReadOnlyDictionary<string, string> ClassByTool { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Alpha1"] = "AlphaTools",
            ["Alpha2"] = "AlphaTools",
            ["Beta1"] = "BetaTools",
            ["Beta2"] = "BetaTools",
            [StatusTool] = "StatusTools",
        };

        public IReadOnlySet<string> WildcardClasses { get; } = new HashSet<string>(StringComparer.Ordinal) { "AlphaTools" };
    }
}
