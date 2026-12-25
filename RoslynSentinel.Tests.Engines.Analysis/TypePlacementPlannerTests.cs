using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Engines.Core.Vocabulary;

using static RoslynSentinel.Tests.Engines.Analysis.PlacementGraphTests;

namespace RoslynSentinel.Tests.Engines.Analysis;

/// <summary>
/// TypePlacementPlanner over hand-built DeclaredTypeUsage facts. Declaring project is Common; the project graph is the
/// shared ArchitectureGraph from PlacementGraphTests. Asserts are structured fields only (placement, candidates,
/// consumer and PinnedBy lists, counts), never message text.
/// </summary>
[TestFixture]
public sealed class TypePlacementPlannerTests
{
    private static DeclaredTypeUsage Declared(
        string name,
        string[]? production = null,
        string[]? tests = null,
        string[]? usedBy = null,
        bool unattributed = false,
        bool pins = false) =>
        new(
            name,
            "/src/" + name + ".cs",
            ListAllKind.@class,
            Names(production ?? Array.Empty<string>()),
            Names(tests ?? Array.Empty<string>()),
            Names(usedBy ?? Array.Empty<string>()),
            unattributed,
            pins);

    internal static IReadOnlyList<TypePlacement> PlanFor(bool includeTests, params DeclaredTypeUsage[] types) =>
        TypePlacementPlanner.Plan(ArchitectureGraph(), ProjCommon, types, includeTests);

    internal static TypePlacement Find(IReadOnlyList<TypePlacement> rows, string typeName) =>
        rows.Single(r => r.TypeName == typeName);

    [Test]
    public void UsedByStayingType_IsPinnedAndReportsPinnedBy()
    {
        var rows = PlanFor(
            includeTests: false,
            Declared("Ns.Staying", production: new[] { ProjCommon }),
            Declared("Ns.Used", production: new[] { ProjEngineBasic }, usedBy: new[] { "Ns.Staying" }));

        var used = Find(rows, "Ns.Used");
        var staying = Find(rows, "Ns.Staying");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(used.Placement, Is.EqualTo(Placement.Stays));
            Assert.That(used.PlacementCandidates, Is.EqualTo(new[] { ProjCommon }));
            Assert.That(used.PinnedBy, Is.EqualTo(new[] { "Ns.Staying" }));
            Assert.That(used.ExternalConsumers, Is.EqualTo(new[] { ProjEngineBasic }));
            Assert.That(used.EffectiveConsumers, Is.EqualTo(new[] { ProjCommon, ProjEngineBasic }));
            Assert.That(staying.Placement, Is.EqualTo(Placement.Stays));
            Assert.That(staying.PinnedBy, Is.Empty);
        }
    }

    [Test]
    public void UsedByMovingType_InheritsUsersPlacement()
    {
        var rows = PlanFor(
            includeTests: false,
            Declared("Ns.Mover", production: new[] { ProjEngineBasic }),
            Declared("Ns.Used", usedBy: new[] { "Ns.Mover" }));

        var used = Find(rows, "Ns.Used");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Find(rows, "Ns.Mover").Placement, Is.EqualTo(Placement.Moves));
            Assert.That(used.Placement, Is.EqualTo(Placement.Moves));
            Assert.That(used.PlacementCandidates, Is.EqualTo(new[] { ProjEngineBasic }));
            Assert.That(used.EffectiveConsumers, Is.EqualTo(new[] { ProjEngineBasic }));
            Assert.That(used.PinnedBy, Is.Empty);
        }
    }

    [Test]
    public void MutuallyUsingTypes_ShareOnePlacement()
    {
        var rows = PlanFor(
            includeTests: false,
            Declared("Ns.A", production: new[] { ProjEngineBasic }, usedBy: new[] { "Ns.B" }),
            Declared("Ns.B", production: new[] { ProjToolsBasic }, usedBy: new[] { "Ns.A" }));

        var a = Find(rows, "Ns.A");
        var b = Find(rows, "Ns.B");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(a.Placement, Is.EqualTo(Placement.Moves));
            Assert.That(b.Placement, Is.EqualTo(Placement.Moves));
            Assert.That(a.PlacementCandidates, Is.EqualTo(new[] { ProjEngineBasic }));
            Assert.That(b.PlacementCandidates, Is.EqualTo(a.PlacementCandidates));
            Assert.That(a.EffectiveConsumers, Is.EqualTo(new[] { ProjEngineBasic, ProjToolsBasic }));
            Assert.That(b.EffectiveConsumers, Is.EqualTo(a.EffectiveConsumers));
            Assert.That(a.PinnedBy, Is.Empty);
            Assert.That(b.PinnedBy, Is.Empty);
            Assert.That(a.ExternalConsumers, Is.EqualTo(new[] { ProjEngineBasic }));
            Assert.That(b.ExternalConsumers, Is.EqualTo(new[] { ProjToolsBasic }));
        }
    }

    [Test]
    public void HubWithManyConsumersAndCommonUser_Stays()
    {
        var rows = PlanFor(
            includeTests: false,
            Declared("Ns.CommonUser", production: new[] { ProjCommon }),
            Declared(
                "Ns.Hub",
                production: new[] { ProjEngineBasic, ProjToolsBasic, ProjEngineAdvanced },
                usedBy: new[] { "Ns.CommonUser" }));

        var hub = Find(rows, "Ns.Hub");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(hub.Placement, Is.EqualTo(Placement.Stays));
            Assert.That(hub.PlacementCandidates, Is.EqualTo(new[] { ProjCommon }));
            Assert.That(hub.PinnedBy, Is.EqualTo(new[] { "Ns.CommonUser" }));
        }
    }

    [Test]
    public void NoConsumers_IsUnused()
    {
        var rows = PlanFor(includeTests: false, Declared("Ns.Orphan"));

        var orphan = Find(rows, "Ns.Orphan");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(orphan.Placement, Is.EqualTo(Placement.Unused));
            Assert.That(orphan.PlacementCandidates, Is.Empty);
            Assert.That(orphan.EffectiveConsumers, Is.Empty);
            Assert.That(orphan.PinnedBy, Is.Empty);
        }
    }

    [Test]
    public void OnlyTestConsumers_IsTestOnly_WhenIncludeTestsFalse()
    {
        var rows = PlanFor(includeTests: false, Declared("Ns.TestOnly", tests: new[] { ProjToolsBasic }));

        var testOnly = Find(rows, "Ns.TestOnly");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(testOnly.Placement, Is.EqualTo(Placement.TestOnly));
            Assert.That(testOnly.PlacementCandidates, Is.Empty);
            Assert.That(testOnly.EffectiveConsumers, Is.Empty);
            Assert.That(testOnly.TestConsumers, Is.EqualTo(new[] { ProjToolsBasic }));
        }
    }

    [Test]
    public void IncludeTests_TestProjectsCountAsConsumers()
    {
        var rows = PlanFor(includeTests: true, Declared("Ns.TestOnly", tests: new[] { ProjToolsBasic }));

        var row = Find(rows, "Ns.TestOnly");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(row.Placement, Is.EqualTo(Placement.Moves));
            Assert.That(row.PlacementCandidates, Is.EqualTo(new[] { ProjToolsBasic }));
            Assert.That(row.EffectiveConsumers, Is.EqualTo(new[] { ProjToolsBasic }));
            Assert.That(row.TestConsumers, Is.EqualTo(new[] { ProjToolsBasic }));
            Assert.That(row.ExternalConsumers, Is.Empty);
        }
    }

    [Test]
    public void ConsumersSharingNoProjectAboveDeclaring_Stays_WithEmptyPinnedBy()
    {
        // Git and AgentLoop share only Common, the declaring project, so the type stays.
        var rows = PlanFor(
            includeTests: false,
            Declared("Ns.Split", production: new[] { ProjGit, ProjAgentLoop }));

        var split = Find(rows, "Ns.Split");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(split.Placement, Is.EqualTo(Placement.Stays));
            Assert.That(split.PlacementCandidates, Is.EqualTo(new[] { ProjCommon }));
            Assert.That(split.EffectiveConsumers, Is.EqualTo(new[] { ProjAgentLoop, ProjGit }));
            Assert.That(split.PinnedBy, Is.Empty);
        }
    }

    [Test]
    public void UnusedUser_PinsUsedType()
    {
        var rows = PlanFor(
            includeTests: false,
            Declared("Ns.Idle"),
            Declared("Ns.Used", production: new[] { ProjEngineBasic }, usedBy: new[] { "Ns.Idle" }));

        var used = Find(rows, "Ns.Used");
        var idle = Find(rows, "Ns.Idle");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(idle.Placement, Is.EqualTo(Placement.Unused));
            Assert.That(idle.PinnedBy, Is.Empty);
            Assert.That(used.Placement, Is.EqualTo(Placement.Stays));
            Assert.That(used.PinnedBy, Is.EqualTo(new[] { "Ns.Idle" }));
            Assert.That(used.EffectiveConsumers, Is.EqualTo(new[] { ProjCommon, ProjEngineBasic }));
        }
    }

    [Test]
    public void TestOnlyUser_PinsUsedType()
    {
        var rows = PlanFor(
            includeTests: false,
            Declared("Ns.TestUser", tests: new[] { ProjToolsBasic }),
            Declared("Ns.Used", production: new[] { ProjEngineBasic }, usedBy: new[] { "Ns.TestUser" }));

        var used = Find(rows, "Ns.Used");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Find(rows, "Ns.TestUser").Placement, Is.EqualTo(Placement.TestOnly));
            Assert.That(used.Placement, Is.EqualTo(Placement.Stays));
            Assert.That(used.PinnedBy, Is.EqualTo(new[] { "Ns.TestUser" }));
            Assert.That(used.EffectiveConsumers, Is.EqualTo(new[] { ProjCommon, ProjEngineBasic }));
        }
    }

    [Test]
    public void UnattributedUse_PinsUsedType_WithEmptyPinnedBy()
    {
        // Used from code the walker could not attribute to a type: the declaring project is a consumer, nothing to name in PinnedBy.
        var rows = PlanFor(includeTests: false, Declared("Ns.Ambient", unattributed: true));

        var ambient = Find(rows, "Ns.Ambient");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ambient.Placement, Is.EqualTo(Placement.Stays));
            Assert.That(ambient.PlacementCandidates, Is.EqualTo(new[] { ProjCommon }));
            Assert.That(ambient.EffectiveConsumers, Is.EqualTo(new[] { ProjCommon }));
            Assert.That(ambient.PinnedBy, Is.Empty);
        }
    }

    [Test]
    public void PinningUser_PinsUsedTypeEvenWhenItsOwnPlacementIsMoves()
    {
        var rows = PlanFor(
            includeTests: false,
            Declared("Ns.Pinner", production: new[] { ProjEngineBasic }, pins: true),
            Declared("Ns.Used", production: new[] { ProjToolsBasic }, usedBy: new[] { "Ns.Pinner" }));

        var pinner = Find(rows, "Ns.Pinner");
        var used = Find(rows, "Ns.Used");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(pinner.Placement, Is.EqualTo(Placement.Moves));
            Assert.That(pinner.PlacementCandidates, Is.EqualTo(new[] { ProjEngineBasic }));
            Assert.That(used.Placement, Is.EqualTo(Placement.Stays));
            Assert.That(used.PinnedBy, Is.EqualTo(new[] { "Ns.Pinner" }));
            Assert.That(used.EffectiveConsumers, Is.EqualTo(new[] { ProjCommon, ProjToolsBasic }));
        }
    }

    [Test]
    public void CycleWithStayingUser_AllMembersStay()
    {
        // CycleA and CycleB use each other; StayUser (Stays) uses CycleA only. The component shares one
        // EffectiveConsumers and PinnedBy, so CycleB's PinnedBy lists StayUser even though StayUser is a user of CycleA alone.
        var rows = PlanFor(
            includeTests: false,
            Declared("Ns.StayUser", production: new[] { ProjCommon }),
            Declared("Ns.CycleA", production: new[] { ProjEngineBasic }, usedBy: new[] { "Ns.CycleB", "Ns.StayUser" }),
            Declared("Ns.CycleB", production: new[] { ProjToolsBasic }, usedBy: new[] { "Ns.CycleA" }));

        var cycleA = Find(rows, "Ns.CycleA");
        var cycleB = Find(rows, "Ns.CycleB");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(cycleA.Placement, Is.EqualTo(Placement.Stays));
            Assert.That(cycleB.Placement, Is.EqualTo(Placement.Stays));
            Assert.That(cycleA.PlacementCandidates, Is.EqualTo(new[] { ProjCommon }));
            Assert.That(cycleB.PlacementCandidates, Is.EqualTo(new[] { ProjCommon }));
            Assert.That(cycleA.EffectiveConsumers, Is.EqualTo(new[] { ProjCommon, ProjEngineBasic, ProjToolsBasic }));
            Assert.That(cycleB.EffectiveConsumers, Is.EqualTo(cycleA.EffectiveConsumers));
            Assert.That(cycleA.PinnedBy, Is.EqualTo(new[] { "Ns.StayUser" }));
            Assert.That(cycleB.PinnedBy, Is.EqualTo(cycleA.PinnedBy));
            Assert.That(cycleA.ExternalConsumers, Is.EqualTo(new[] { ProjEngineBasic }));
            Assert.That(cycleB.ExternalConsumers, Is.EqualTo(new[] { ProjToolsBasic }));
        }
    }

    [Test]
    public void Plan_ReportsExternalAndEffectiveConsumers()
    {
        var rows = PlanFor(
            includeTests: false,
            Declared("Ns.Staying", production: new[] { ProjCommon }),
            Declared(
                "Ns.Used",
                production: new[] { ProjEngineBasic },
                tests: new[] { ProjToolsBasic },
                usedBy: new[] { "Ns.Staying" }));

        var used = Find(rows, "Ns.Used");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(used.Placement, Is.EqualTo(Placement.Stays));
            Assert.That(used.ExternalConsumers, Is.EqualTo(new[] { ProjEngineBasic }));
            Assert.That(used.TestConsumers, Is.EqualTo(new[] { ProjToolsBasic }));
            Assert.That(used.EffectiveConsumers, Is.EqualTo(new[] { ProjCommon, ProjEngineBasic }));
            Assert.That(used.PinnedBy, Is.EqualTo(new[] { "Ns.Staying" }));
        }
    }

    [Test]
    public void Summarize_GroupsRowsByPlacementAndCandidates_InStableOrder()
    {
        var rows = PlanFor(
            includeTests: false,
            Declared("Ns.MoveEngineBasic1", production: new[] { ProjEngineBasic }),
            Declared("Ns.MoveEngineBasic2", production: new[] { ProjEngineBasic }),
            Declared("Ns.MoveToolsBasic", production: new[] { ProjToolsBasic }),
            Declared("Ns.Stay", production: new[] { ProjCommon }),
            Declared("Ns.Unused"),
            Declared("Ns.TestOnly", tests: new[] { ProjToolsBasic }));

        var groups = TypePlacementPlanner.Summarize(rows);

        Assert.That(groups.Count, Is.EqualTo(5));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(groups[0].Placement, Is.EqualTo(Placement.Moves));
            Assert.That(groups[0].PlacementCandidates, Is.EqualTo(new[] { ProjEngineBasic }));
            Assert.That(groups[0].TypeCount, Is.EqualTo(2));
            Assert.That(groups[1].Placement, Is.EqualTo(Placement.Moves));
            Assert.That(groups[1].PlacementCandidates, Is.EqualTo(new[] { ProjToolsBasic }));
            Assert.That(groups[1].TypeCount, Is.EqualTo(1));
            Assert.That(groups[2].Placement, Is.EqualTo(Placement.Stays));
            Assert.That(groups[2].PlacementCandidates, Is.EqualTo(new[] { ProjCommon }));
            Assert.That(groups[2].TypeCount, Is.EqualTo(1));
            Assert.That(groups[3].Placement, Is.EqualTo(Placement.Unused));
            Assert.That(groups[3].PlacementCandidates, Is.Empty);
            Assert.That(groups[3].TypeCount, Is.EqualTo(1));
            Assert.That(groups[4].Placement, Is.EqualTo(Placement.TestOnly));
            Assert.That(groups[4].PlacementCandidates, Is.Empty);
            Assert.That(groups[4].TypeCount, Is.EqualTo(1));
        }
    }
}
