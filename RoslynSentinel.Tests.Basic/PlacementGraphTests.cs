using System;
using System.Collections.Generic;
using NUnit.Framework;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Tests.Basic;

/// <summary>
/// PlacementGraph over a hand-built project-name dictionary (no workspace). Edges are copied from the
/// ProjectReferences column of docs/generated/architecture_projects.md for the nine projects below, keyed by the
/// doc's full names. The dictionary and name constants are internal so TypePlacementPlannerTests reuses them.
/// </summary>
[TestFixture]
public sealed class PlacementGraphTests
{
    internal const string ProjCommon = "RoslynSentinel.Common";
    internal const string ProjGit = "RoslynSentinel.Git";
    internal const string ProjEngineCore = "RoslynSentinel.Engines.Core";
    internal const string ProjEngineBasic = "RoslynSentinel.Engines.Basic";
    internal const string ProjEngineAdvanced = "RoslynSentinel.Engines.Advanced";
    internal const string ProjToolsBasic = "RoslynSentinel.Tools.Basic";
    internal const string ProjToolsAdvanced = "RoslynSentinel.Tools.Advanced";
    internal const string ProjAgentLoop = "RoslynSentinel.AgentLoop";
    internal const string ProjPlanStepRunner = "RoslynSentinel.Utilities.PlanStepRunner";

    /// <summary>Direct project references of the nine projects, copied from docs/generated/architecture_projects.md.</summary>
    internal static PlacementGraph ArchitectureGraph() => new(new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
    {
        [ProjCommon] = Names(),
        [ProjGit] = Names(ProjCommon),
        [ProjEngineCore] = Names(ProjCommon),
        [ProjEngineBasic] = Names(ProjCommon, ProjEngineCore, ProjGit),
        [ProjEngineAdvanced] = Names(ProjCommon, ProjEngineBasic, ProjEngineCore),
        [ProjToolsBasic] = Names(ProjCommon, ProjEngineBasic, ProjEngineCore, ProjGit),
        [ProjToolsAdvanced] = Names(ProjAgentLoop, ProjCommon, ProjEngineAdvanced, ProjEngineBasic, ProjGit),
        [ProjAgentLoop] = Names(ProjCommon),
        [ProjPlanStepRunner] = Names(ProjAgentLoop, ProjCommon, ProjGit),
    });

    /// <summary>Builds an ordinal set of project or type names.</summary>
    internal static HashSet<string> Names(params string[] names) => new(names, StringComparer.Ordinal);

    [TestCase(new[] { ProjEngineBasic, ProjEngineAdvanced }, new[] { ProjEngineBasic })]
    [TestCase(new[] { ProjToolsBasic, ProjToolsAdvanced }, new[] { ProjEngineBasic })]
    [TestCase(new[] { ProjToolsBasic }, new[] { ProjToolsBasic })]
    [TestCase(new[] { ProjEngineBasic, ProjPlanStepRunner }, new[] { ProjGit })]
    public void Narrowest_ConsumersByCase_ReturnsExpectedCandidates(string[] consumers, string[] expected)
    {
        var result = ArchitectureGraph().Narrowest(consumers, ProjCommon);

        Assert.That(result, Is.EqualTo(expected));
    }

    [Test]
    public void Narrowest_SiblingDiamond_ReturnsBothInOrdinalOrder()
    {
        var graph = new PlacementGraph(new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
        {
            ["Lib.Common"] = Names(),
            ["Lib.Zeta"] = Names("Lib.Common"),
            ["Lib.Alpha"] = Names("Lib.Common"),
            ["App.Left"] = Names("Lib.Zeta", "Lib.Alpha"),
            ["App.Right"] = Names("Lib.Zeta", "Lib.Alpha"),
        });

        var result = graph.Narrowest(new[] { "App.Left", "App.Right" }, "Lib.Common");

        Assert.That(result, Is.EqualTo(new[] { "Lib.Alpha", "Lib.Zeta" }));
    }

    [Test]
    public void Narrowest_NoConsumers_ReturnsEmpty()
    {
        var result = ArchitectureGraph().Narrowest(Array.Empty<string>(), ProjCommon);

        Assert.That(result, Is.Empty);
    }

    [Test]
    public void Narrowest_WithDeclaringProject_ExcludesProjectsThatDoNotReachIt()
    {
        // Engines.Core sees both consumers' shared ground but cannot reach Engines.Basic, so only Engines.Basic remains.
        var result = ArchitectureGraph().Narrowest(new[] { ProjToolsBasic, ProjToolsAdvanced }, ProjEngineBasic);

        Assert.That(result, Is.EqualTo(new[] { ProjEngineBasic }));
    }

    [Test]
    public void Sees_IsReflexiveAndTransitive()
    {
        var chain = new PlacementGraph(new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
        {
            ["Chain.Top"] = Names("Chain.Mid"),
            ["Chain.Mid"] = Names("Chain.Base"),
            ["Chain.Base"] = Names(),
        });
        var graph = ArchitectureGraph();

        Assert.Multiple(() =>
        {
            Assert.That(graph.Sees(ProjCommon, ProjCommon), Is.True, "reflexive");
            Assert.That(chain.Sees("Chain.Top", "Chain.Top"), Is.True, "reflexive on a chain member");
            Assert.That(chain.Sees("Chain.Top", "Chain.Base"), Is.True, "transitive over two edges");
            Assert.That(chain.Sees("Chain.Base", "Chain.Top"), Is.False, "edges are directed");
            Assert.That(graph.Sees(ProjEngineAdvanced, ProjGit), Is.True, "Engines.Advanced reaches Git through Engines.Basic");
            Assert.That(graph.Sees(ProjGit, ProjEngineBasic), Is.False, "Git does not reach Engines.Basic");
        });
    }
}
