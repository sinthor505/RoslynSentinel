using NUnit.Framework;

using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.MemberMove;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>The movable-subset planner (plan M.3, M.6) on in-memory rows: no solution, no disk.</summary>
[TestFixture]
public sealed class MoveSetSubsetPlannerTests
{
    private const string Source = "Src";
    private const string Destination = "Dst";

    private static MoveSetReference Row(string from, string fromProject, bool fromRequested, string to, string toProject, bool toRequested, string type = "T", bool isInternal = false, int line = 1)
        => new(from, fromProject, fromRequested, to, toProject, toRequested, type, isInternal, line);

    private static MoveSetSubsetPlan Plan(string[] requested, string[] sees, string[] cyclic, params MoveSetReference[] rows)
        => MoveSetSubsetPlanner.Plan(new MoveSetSubsetInput(
            requested,
            Source,
            Destination,
            new HashSet<string>(sees, StringComparer.Ordinal) { Destination },
            new HashSet<string>(cyclic, StringComparer.Ordinal),
            rows));

    [Test]
    public void FixedPoint_DropsPinnedFilesUntilStable()
    {
        // Stay.cs (source project, cannot see Dst) uses B; B uses A. B is pinned, so A is needed by a staying file too; C is free.
        var plan = Plan(
            ["A.cs", "B.cs", "C.cs"],
            sees: [],
            cyclic: [],
            Row("Stay.cs", Source, false, "B.cs", Source, true, "B", line: 3),
            Row("B.cs", Source, true, "A.cs", Source, true, "A", line: 7));

        Assert.That(plan.MovedFiles, Is.EqualTo(new[] { "C.cs" }));
        Assert.That(plan.LeftBehind.Select(l => l.File), Is.EqualTo(new[] { "A.cs", "B.cs" }));
        var blockerOfA = plan.LeftBehind.Single(l => l.File == "A.cs").Blockers.Single();
        Assert.That(blockerOfA.Kind, Is.EqualTo(MoveBlockerKind.ReferencedFrom));
        Assert.That(blockerOfA.OtherFile, Is.EqualTo("B.cs"));
        Assert.That(plan.LeftBehind.Single(l => l.File == "B.cs").Blockers.Single().OtherFile, Is.EqualTo("Stay.cs"));
    }

    [Test]
    public void ReferencedFromProjectThatCannotSeeDestination_IsLeftBehind()
    {
        // The Git case: an acyclic project outside Sees(D) uses a moved type, so the move would need an edge from that project; subset mode adds none.
        var plan = Plan(
            ["Moved.cs", "Free.cs"],
            sees: [Source],
            cyclic: [],
            Row("Git/GitEngine.cs", "Git", false, "Moved.cs", Source, true, "Common.Workspace", line: 12));

        Assert.That(plan.MovedFiles, Is.EqualTo(new[] { "Free.cs" }));
        var left = plan.LeftBehind.Single();
        Assert.That(left.File, Is.EqualTo("Moved.cs"));
        Assert.That(left.BlockerCount, Is.EqualTo(1));
        Assert.That(left.Blockers.Single(), Is.EqualTo(new MoveBlocker(MoveBlockerKind.ReferencedFrom, "Moved.cs", "Git/GitEngine.cs", "Common.Workspace", 12)));
    }

    [Test]
    public void MovedFileNeedingCyclicProject_IsLeftBehind()
    {
        // Rule (b): Mover.cs uses a type declared in a file that stays, whose project depends on Dst, so Dst cannot reference it.
        var plan = Plan(
            ["Mover.cs", "Plain.cs"],
            sees: [Source],
            cyclic: ["Top"],
            Row("Mover.cs", Source, true, "Top/Needed.cs", "Top", false, "Needed", line: 5));

        Assert.That(plan.MovedFiles, Is.EqualTo(new[] { "Plain.cs" }));
        var blocker = plan.LeftBehind.Single().Blockers.Single();
        Assert.That(blocker.Kind, Is.EqualTo(MoveBlockerKind.Needs));
        Assert.That(blocker.MovedFile, Is.EqualTo("Mover.cs"));
        Assert.That(blocker.OtherFile, Is.EqualTo("Top/Needed.cs"));
    }

    [Test]
    public void InternalTypeReferencedFromOtherProject_IsLeftBehind()
    {
        // Other sees Dst, but an internal type that moves becomes cross-assembly and no grant is added; a referrer inside Dst itself keeps access.
        var plan = Plan(
            ["Internal.cs", "InternalInDst.cs"],
            sees: [Source, "Other"],
            cyclic: [],
            Row("Other/User.cs", "Other", false, "Internal.cs", Source, true, "Hidden", isInternal: true, line: 9),
            Row("Dst/User.cs", Destination, false, "InternalInDst.cs", Source, true, "Shown", isInternal: true, line: 2));

        Assert.That(plan.MovedFiles, Is.EqualTo(new[] { "InternalInDst.cs" }));
        Assert.That(plan.LeftBehind.Single().Blockers.Single().Kind, Is.EqualTo(MoveBlockerKind.InternalAccess));
    }
}
