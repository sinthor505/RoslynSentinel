using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using NUnit.Framework;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.MemberMove;
using RoslynSentinel.Engines.Core.EditApplication;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Step 24 edge analysis (MoveSetEdgeAnalyzer) over in-memory multi-project solutions.
/// Fixture justification: the rows need three or more projects with explicit ProjectReferences, per-project assembly
/// names and an InternalsVisibleTo grant. TestSolutionBuilder builds at most two projects with relative document paths
/// and keeps its framework references private, so this fixture builds N projects whose documents use the absolute paths
/// the planned moves carry. No disk writes. Asserts are structural only: edge kinds, From/To project names and counts.
/// </summary>
[TestFixture]
public sealed class MoveSetEdgeAnalyzerTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "MoveSetEdgeAnalyzerTests");

    private static readonly MetadataReference[] SharedReferences = BuildFrameworkReferences();

    private sealed record SourceFile(string Name, string Content);

    private sealed record SolutionProject(string Name, string[] References, SourceFile[] Files, string? AssemblyName = null);

    [Test]
    public async Task Analyze_ClusterFromTestsToCore_TestsOnlyDependency_MissingReferenceEdge()
    {
        // Pins: a file moved out of Tests that uses Core gives the destination a ProjectReference to Core, and no other edge.
        var solution = BuildSolution(
            new SolutionProject("Core", [], [new SourceFile("CoreType.cs", "namespace Core { public class CoreType { } }")]),
            new SolutionProject("Tests", ["Core"], [new SourceFile("Cluster.cs", "namespace Tests { public class ClusterWorker { public Core.CoreType Make() => new Core.CoreType(); } }")]),
            new SolutionProject("Dest", [], [new SourceFile("Placeholder.cs", "namespace Dest { public class Placeholder { } }")]));

        var edges = await MoveSetEdgeAnalyzer.AnalyzeAsync(PlanOf(Move("Tests", "Cluster.cs", "Dest")), solution, CancellationToken.None);

        Assert.That(Shape(edges), Is.EquivalentTo(new[] { (ProjectEdgeKind.ProjectReference, "Dest", "Core") }));
    }

    [Test]
    public async Task Analyze_AddedEdgeWouldCloseCycle_NoEdgeAndFact()
    {
        // Pins: the Dest -> Lib edge is withheld by AnalyzeAsync and returned by FindCycleEdgesAsync, which the tool lifts to EdgeWouldCloseCycle.
        var solution = BuildSolution(
            new SolutionProject("Dest", [], [new SourceFile("Placeholder.cs", "namespace Dest { public class Placeholder { } }")]),
            new SolutionProject("Lib", ["Dest"], [new SourceFile("LibType.cs", "namespace Lib { public class LibType { } }")]),
            new SolutionProject("Src", ["Lib"], [new SourceFile("Mover.cs", "namespace Src { public class Mover { public Lib.LibType Make() => new Lib.LibType(); } }")]));
        var plan = PlanOf(Move("Src", "Mover.cs", "Dest"));

        var accepted = await MoveSetEdgeAnalyzer.AnalyzeAsync(plan, solution, CancellationToken.None);
#pragma warning disable CS0618 // This test deliberately pins the obsolete FindCycleEdgesAsync wrapper until it is removed.
        var cyclic = await MoveSetEdgeAnalyzer.FindCycleEdgesAsync(plan, solution, CancellationToken.None);
#pragma warning restore CS0618

        Assert.That(accepted, Is.Empty);
        Assert.That(Shape(cyclic), Is.EquivalentTo(new[] { (ProjectEdgeKind.ProjectReference, "Dest", "Lib") }));
    }

    [Test]
    public async Task Analyze_InternalSymbolAcrossBoundary_InternalsVisibleToEdge()
    {
        // Pins: an internal helper that the moved file uses from a project the destination cannot see yields an InternalsVisibleTo grant from the helper's project plus a ProjectReference.
        var solution = BuildSolution(
            new SolutionProject("Home", [], [new SourceFile("Helpers.cs", "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Src\")]\nnamespace Home { internal static class Helper { public static int Value() => 1; } }")]),
            new SolutionProject("Src", ["Home"], [new SourceFile("Mover.cs", "namespace Src { public class Mover { public int Run() => Home.Helper.Value(); } }")]),
            new SolutionProject("Dest", [], [new SourceFile("Placeholder.cs", "namespace Dest { public class Placeholder { } }")]));

        var edges = await MoveSetEdgeAnalyzer.AnalyzeAsync(PlanOf(Move("Src", "Mover.cs", "Dest")), solution, CancellationToken.None);

        Assert.That(Shape(edges), Is.EquivalentTo(new[]
        {
            (ProjectEdgeKind.ProjectReference, "Dest", "Home"),
            (ProjectEdgeKind.InternalsVisibleTo, "Home", "Dest"),
        }));
    }

    [Test]
    public async Task Analyze_RemainingCodeUsesTypeNowInternalInDestination_DestinationGrantsSource()
    {
        // Pins: a type moved out of A that A's remaining code uses, and that becomes internal, gives B an InternalsVisibleTo grant to A plus a ProjectReference A to B (reverse direction, P12).
        var solution = BuildSolution(
            new SolutionProject("A", [], [
                new SourceFile("Shared.cs", "namespace A { internal class Shared { public static int Value() => 1; } }"),
                new SourceFile("Remaining.cs", "namespace A { public class Remaining { public int Run() => Shared.Value(); } }"),
            ]),
            new SolutionProject("B", [], [new SourceFile("Placeholder.cs", "namespace B { public class Placeholder { } }")]));

        var edges = await MoveSetEdgeAnalyzer.AnalyzeAsync(PlanOf(Move("A", "Shared.cs", "B")), solution, CancellationToken.None);

        Assert.That(Shape(edges), Is.EquivalentTo(new[]
        {
            (ProjectEdgeKind.InternalsVisibleTo, "B", "A"),
            (ProjectEdgeKind.ProjectReference, "A", "B"),
        }));
    }

    [Test]
    public async Task Analyze_AllPairsInOneProject_ReturnsNoEdgesEvenWhenAnotherProjectReferencesTheMovedType()
    {
        // Pins: a move that stays inside one project short-circuits to no edges even though Q consumes the moved type (the analysis cost is not asserted).
        var solution = BuildSolution(
            new SolutionProject("P", [], [new SourceFile("Moved.cs", "namespace P { public class Moved { } }")]),
            new SolutionProject("Q", ["P"], [new SourceFile("Consumer.cs", "namespace Q { public class Consumer { public P.Moved Make() => new P.Moved(); } }")]));
        var move = new PlannedFileMove(
            Path.Combine(Root, "P", "Moved.cs"),
            Path.Combine(Root, "P", "New", "Moved.cs"),
            "P",
            "P",
            false);

        var edges = await MoveSetEdgeAnalyzer.AnalyzeAsync(PlanOf(move), solution, CancellationToken.None);

        Assert.That(edges, Is.Empty);
    }

    [Test]
    public async Task Analyze_DestinationReachesProjectOnlyTransitively_DirectEdgeAdded()
    {
        // Pins (R8, corrected): A references B, B references C, and the destination A uses C only through that chain. A Roslyn workspace compilation
        // resolves types through direct references only, so the direct A to C edge is needed (it was wrongly dropped as "already reachable").
        var solution = BuildSolution(
            new SolutionProject("C", [], [new SourceFile("CType.cs", "namespace C { public class CType { } }")]),
            new SolutionProject("B", ["C"], [new SourceFile("BType.cs", "namespace B { public class BType { } }")]),
            new SolutionProject("A", ["B"], [new SourceFile("Placeholder.cs", "namespace A { public class Placeholder { } }")]),
            new SolutionProject("S", ["C"], [new SourceFile("Mover.cs", "namespace S { public class Mover { public C.CType Make() => new C.CType(); } }")]));

        var edges = await MoveSetEdgeAnalyzer.AnalyzeAsync(PlanOf(Move("S", "Mover.cs", "A")), solution, CancellationToken.None);

        Assert.That(Shape(edges), Is.EquivalentTo(new[] { (ProjectEdgeKind.ProjectReference, "A", "C") }));
    }

    [Test]
    public async Task Analyze_DestinationAlreadyReferencesProjectDirectly_NoRedundantEdge()
    {
        // Pins: when the destination already has a direct ProjectReference to the project the moved file uses, no edge is added.
        var solution = BuildSolution(
            new SolutionProject("C", [], [new SourceFile("CType.cs", "namespace C { public class CType { } }")]),
            new SolutionProject("A", ["C"], [new SourceFile("Placeholder.cs", "namespace A { public class Placeholder { } }")]),
            new SolutionProject("S", ["C"], [new SourceFile("Mover.cs", "namespace S { public class Mover { public C.CType Make() => new C.CType(); } }")]));

        var edges = await MoveSetEdgeAnalyzer.AnalyzeAsync(PlanOf(Move("S", "Mover.cs", "A")), solution, CancellationToken.None);

        Assert.That(edges, Is.Empty);
    }

    [Test]
    public async Task AugmentBaseline_ConsumerReachesDestinationOnlyThroughAnotherProject_ConsumerCompilesAfterMove()
    {
        // Pins (INBOX 2026-11-27): the consumer Cons references the moved type's old project S and reaches the destination D only through M. The analysis must
        // emit the direct Cons to D edge so the augmented baseline (what the edge gate compiles) resolves the moved type; without it Cons fails to compile.
        var solution = BuildSolution(
            new SolutionProject("D", [], [new SourceFile("Placeholder.cs", "namespace D { public class Placeholder { } }")]),
            new SolutionProject("M", ["D"], [new SourceFile("MType.cs", "namespace M { public class MType { } }")]),
            new SolutionProject("S", [], [
                new SourceFile("Moved.cs", "namespace S { public class Moved { } }"),
                new SourceFile("Stay.cs", "namespace S { public class Stay { } }"),
            ]),
            new SolutionProject("Cons", ["M", "S"], [new SourceFile("Consumer.cs", "namespace Cons { public class Consumer { public S.Moved Make() => new S.Moved(); } }")]));
        var plan = PlanOf(Move("S", "Moved.cs", "D"));

        var edges = await MoveSetEdgeAnalyzer.AnalyzeAsync(plan, solution, CancellationToken.None);
        var augmented = MoveSetEdgeAnalyzer.AugmentBaseline(solution, edges, addReferences: true, addInternalsVisibleTo: false);
        var withoutEdge = MoveSetEdgeAnalyzer.AugmentBaseline(solution, [], addReferences: true, addInternalsVisibleTo: false);

        Assert.That(Shape(edges), Is.EquivalentTo(new[] { (ProjectEdgeKind.ProjectReference, "Cons", "D") }));
        Assert.That(await ConsumerErrorsAfterMoveAsync(augmented), Is.Empty);
        Assert.That(await ConsumerErrorsAfterMoveAsync(withoutEdge), Is.Not.Empty, "control: without the direct edge the consumer cannot see the moved type");
    }

    // The solution with Moved.cs taken out of S and put into D, then the error diagnostics of the consumer project Cons.
    private static async Task<IReadOnlyList<Diagnostic>> ConsumerErrorsAfterMoveAsync(Solution baseline)
    {
        var source = baseline.Projects.Single(p => p.Name == "S").Documents.Single(d => d.Name == "Moved.cs");
        var text = await source.GetTextAsync();
        var destination = baseline.Projects.Single(p => p.Name == "D");
        var moved = baseline.RemoveDocument(source.Id)
            .AddDocument(DocumentId.CreateNewId(destination.Id, "Moved.cs"), "Moved.cs", text, filePath: Path.Combine(Root, "D", "Moved.cs"));
        var consumer = moved.Projects.Single(p => p.Name == "Cons");
        var compilation = await consumer.GetCompilationAsync();
        return compilation!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
    }

    [Test]
    public async Task Analyze_StayerCallsExtensionMethodOfMovedPublicType_ProjectReferenceEdge()
    {
        // Pins: an extension call never names the declaring class, and still gives the stayer's project a ProjectReference to the destination.
        var solution = BuildSolution(
            new SolutionProject("A", [], [
                new SourceFile("Ext.cs", "namespace A { public static class Ext { public static int Twice(this int value) => value * 2; } }"),
                new SourceFile("Remaining.cs", "namespace A { public class Remaining { public int Run() => 1.Twice(); } }"),
            ]),
            new SolutionProject("B", [], [new SourceFile("Placeholder.cs", "namespace B { public class Placeholder { } }")]));

        var all = await MoveSetEdgeAnalyzer.AnalyzeAllAsync(PlanOf(Move("A", "Ext.cs", "B")), solution, CancellationToken.None);

        Assert.That(Shape(all.Accepted), Is.EquivalentTo(new[] { (ProjectEdgeKind.ProjectReference, "A", "B") }));
        Assert.That(all.References.Any(r => !r.FromRequested && r.ToRequested && !r.TypeIsInternal), Is.True, "the extension call is a reference row");
    }

    [Test]
    public async Task Analyze_StayerUsesInternalMemberOfMovedPublicType_DestinationGrantsSource()
    {
        // Pins: the type is public but the member used is internal, so the destination grants the stayer's project and the row says internal.
        var solution = BuildSolution(
            new SolutionProject("A", [], [
                new SourceFile("Shared.cs", "namespace A { public class Shared { internal static int Value() => 1; } }"),
                new SourceFile("Remaining.cs", "namespace A { public class Remaining { public int Run() => Shared.Value(); } }"),
            ]),
            new SolutionProject("B", [], [new SourceFile("Placeholder.cs", "namespace B { public class Placeholder { } }")]));

        var all = await MoveSetEdgeAnalyzer.AnalyzeAllAsync(PlanOf(Move("A", "Shared.cs", "B")), solution, CancellationToken.None);

        Assert.That(Shape(all.Accepted), Is.EquivalentTo(new[]
        {
            (ProjectEdgeKind.InternalsVisibleTo, "B", "A"),
            (ProjectEdgeKind.ProjectReference, "A", "B"),
        }));
        Assert.That(all.References.Any(r => r.TypeIsInternal), Is.True);
    }

    [Test]
    public async Task Analyze_MovedFileCallsInternalConstructorOfPublicType_HomeGrantsDestination()
    {
        // Pins: "new Thing()" names a public type but binds an internal constructor.
        var solution = BuildSolution(
            new SolutionProject("Home", [], [new SourceFile("Thing.cs", "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Src\")]\nnamespace Home { public class Thing { internal Thing() { } } }")]),
            new SolutionProject("Src", ["Home"], [new SourceFile("Mover.cs", "namespace Src { public class Mover { public object Run() => new Home.Thing(); } }")]),
            new SolutionProject("Dest", [], [new SourceFile("Placeholder.cs", "namespace Dest { public class Placeholder { } }")]));

        var edges = await MoveSetEdgeAnalyzer.AnalyzeAsync(PlanOf(Move("Src", "Mover.cs", "Dest")), solution, CancellationToken.None);

        Assert.That(Shape(edges), Is.EquivalentTo(new[]
        {
            (ProjectEdgeKind.ProjectReference, "Dest", "Home"),
            (ProjectEdgeKind.InternalsVisibleTo, "Home", "Dest"),
        }));
    }

    [Test]
    public async Task Analyze_DestinationLinksTheNeededFile_NoEdges()
    {
        // Pins: a destination that already compiles the declaring file (linked Compile Include) needs neither a ProjectReference nor a grant.
        const string helper = "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Src\")]\nnamespace Home { internal static class Helper { public static int Value() => 1; } }";
        var solution = BuildSolution(
            new SolutionProject("Home", [], [new SourceFile("Helpers.cs", helper)]),
            new SolutionProject("Src", ["Home"], [new SourceFile("Mover.cs", "namespace Src { public class Mover { public int Run() => Home.Helper.Value(); } }")]),
            new SolutionProject("Dest", [], [new SourceFile("Placeholder.cs", "namespace Dest { public class Placeholder { } }")]));
        var destination = solution.Projects.Single(p => p.Name == "Dest");
        solution = solution.AddDocument(DocumentId.CreateNewId(destination.Id), "Helpers.cs", SourceText.From(helper), filePath: Path.Combine(Root, "Home", "Helpers.cs"));

        var all = await MoveSetEdgeAnalyzer.AnalyzeAllAsync(PlanOf(Move("Src", "Mover.cs", "Dest")), solution, CancellationToken.None);

        Assert.That(all.Accepted, Is.Empty);
        Assert.That(all.References, Is.Empty, "a linked file is not a file the moved one needs from another project");
    }

    [Test]
    public async Task AnalyzeAll_CycleFixture_MatchesTheThreeSingleOutputMethods()
    {
        // Pins: one AnalyzeAllAsync pass returns the same accepted edges, cyclic edges and package facts as AnalyzeAsync, FindCycleEdgesAsync and FindMissingPackageFactsAsync.
        var solution = BuildSolution(
            new SolutionProject("Dest", [], [new SourceFile("Placeholder.cs", "namespace Dest { public class Placeholder { } }")]),
            new SolutionProject("Lib", ["Dest"], [new SourceFile("LibType.cs", "namespace Lib { public class LibType { } }")]),
            new SolutionProject("Src", ["Lib"], [new SourceFile("Mover.cs", "namespace Src { public class Mover { public Lib.LibType Make() => new Lib.LibType(); } }")]));

        var all = await MoveSetEdgeAnalyzer.AnalyzeAllAsync(PlanOf(Move("Src", "Mover.cs", "Dest")), solution, CancellationToken.None);

        await AssertMatchesWrappersAsync(all, PlanOf(Move("Src", "Mover.cs", "Dest")), solution);
        Assert.That(Shape(all.Cyclic), Is.EquivalentTo(new[] { (ProjectEdgeKind.ProjectReference, "Dest", "Lib") }));
    }

    [Test]
    public async Task AnalyzeAll_CrossProjectFixture_MatchesTheThreeSingleOutputMethods()
    {
        // Pins: on a fixture that yields accepted edges (ProjectReference plus InternalsVisibleTo), AnalyzeAllAsync matches the three single-output methods.
        var solution = BuildSolution(
            new SolutionProject("Home", [], [new SourceFile("Helpers.cs", "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Src\")]\nnamespace Home { internal static class Helper { public static int Value() => 1; } }")]),
            new SolutionProject("Src", ["Home"], [new SourceFile("Mover.cs", "namespace Src { public class Mover { public int Run() => Home.Helper.Value(); } }")]),
            new SolutionProject("Dest", [], [new SourceFile("Placeholder.cs", "namespace Dest { public class Placeholder { } }")]));
        var plan = PlanOf(Move("Src", "Mover.cs", "Dest"));

        var all = await MoveSetEdgeAnalyzer.AnalyzeAllAsync(plan, solution, CancellationToken.None);

        await AssertMatchesWrappersAsync(all, plan, solution);
        Assert.That(Shape(all.Accepted), Is.EquivalentTo(new[]
        {
            (ProjectEdgeKind.ProjectReference, "Dest", "Home"),
            (ProjectEdgeKind.InternalsVisibleTo, "Home", "Dest"),
        }));
    }

    [Test]
    public async Task Analyze_TwoReferencingFilesAndOneRequestedReferrer_RecordsEveryReference()
    {
        // Pins: rows in both directions (to a moved type from two outside files and one requested file; from the moved file to a staying type), absolute paths, flags and lines.
        var solution = BuildSolution(
            new SolutionProject("Src", [], [
                new SourceFile("Moved.cs", "namespace Src\n{\n    public class Moved\n    {\n        public Stay.StayType Field;\n    }\n}"),
                new SourceFile("Requested.cs", "namespace Src\n{\n    public class Requested\n    {\n        public Src.Moved Field;\n    }\n}"),
                new SourceFile("StayType.cs", "namespace Stay { public class StayType { } }"),
            ]),
            new SolutionProject("Dest", [], [new SourceFile("Placeholder.cs", "namespace Dest { public class Placeholder { } }")]),
            new SolutionProject("ConsumerA", ["Src"], [new SourceFile("A.cs", "namespace ConsumerA { public class A { public Src.Moved Field; } }")]),
            new SolutionProject("ConsumerB", ["Src"], [new SourceFile("B.cs", "namespace ConsumerB\n{\n    public class B\n    {\n        public Src.Moved Field;\n    }\n}")]));
        var plan = PlanOf(Move("Src", "Moved.cs", "Dest"), Move("Src", "Requested.cs", "Dest"));

        var all = await MoveSetEdgeAnalyzer.AnalyzeAllAsync(plan, solution, CancellationToken.None);

        string Abs(string project, string file) => Path.Combine(Root, project, file);
        var rows = all.References.Select(r => (r.FromFile, r.FromProject, r.FromRequested, r.ToFile, r.ToProject, r.ToRequested, r.TypeName, r.TypeIsInternal, r.Line)).ToArray();
        Assert.That(rows, Is.EquivalentTo(new[]
        {
            (Abs("ConsumerA", "A.cs"), "ConsumerA", false, Abs("Src", "Moved.cs"), "Src", true, "Src.Moved", false, 1),
            (Abs("ConsumerB", "B.cs"), "ConsumerB", false, Abs("Src", "Moved.cs"), "Src", true, "Src.Moved", false, 5),
            (Abs("Src", "Requested.cs"), "Src", true, Abs("Src", "Moved.cs"), "Src", true, "Src.Moved", false, 5),
            (Abs("Src", "Moved.cs"), "Src", true, Abs("Src", "StayType.cs"), "Src", false, "Stay.StayType", false, 5),
        }));
        Assert.That(all.Accepted.Select(e => (e.Kind, e.FromProject, e.ToProject)), Is.SupersetOf(new[]
        {
            (ProjectEdgeKind.ProjectReference, "ConsumerA", "Dest"),
            (ProjectEdgeKind.ProjectReference, "ConsumerB", "Dest"),
        }));
    }

    [Test]
    public async Task AugmentBaseline_ReceiverAssemblyNameDiffersFromProjectName_InternalsVisibleToNamesTheAssembly()
    {
        // Pins: the in-memory InternalsVisibleTo document names the receiving project's AssemblyName, not its project name, and ReceiverAssemblyName returns it.
        var solution = BuildSolution(
            new SolutionProject("Home", [], [new SourceFile("Helpers.cs", "namespace Home { internal static class Helper { public static int Value() => 1; } }")]),
            new SolutionProject("Src", ["Home"], [new SourceFile("Mover.cs", "namespace Src { public class Mover { public int Run() => Home.Helper.Value(); } }")]),
            new SolutionProject("Dest", [], [new SourceFile("Placeholder.cs", "namespace Dest { public class Placeholder { } }")], AssemblyName: "Dest.Assembly"));
        var edges = new[] { new NeededProjectEdge(ProjectEdgeKind.InternalsVisibleTo, "Home", "Dest", "reason") };

        var augmented = MoveSetEdgeAnalyzer.AugmentBaseline(solution, edges, addReferences: false, addInternalsVisibleTo: true);

        var dest = augmented.Projects.Single(p => p.Name == "Dest");
        Assert.That(MoveSetEdgeAnalyzer.ReceiverAssemblyName(dest), Is.EqualTo("Dest.Assembly"));
        var home = augmented.Projects.Single(p => p.Name == "Home");
        var grant = home.Documents.Single(d => d.Name == "MoveSetInternalsVisibleTo.g.cs");
        var text = (await grant.GetTextAsync()).ToString();
        Assert.That(text, Does.Contain("InternalsVisibleTo(\"Dest.Assembly\")"));
        Assert.That(text, Does.Not.Contain("InternalsVisibleTo(\"Dest\")"));
    }

#pragma warning disable CS0618 // the obsolete single-output wrappers are the comparison baseline
    private static async Task AssertMatchesWrappersAsync(MoveSetEdgeAnalysis all, MoveSetPlanResult plan, Solution solution)
    {
        var accepted = await MoveSetEdgeAnalyzer.AnalyzeAsync(plan, solution, CancellationToken.None);
        var cyclic = await MoveSetEdgeAnalyzer.FindCycleEdgesAsync(plan, solution, CancellationToken.None);
        var facts = await MoveSetEdgeAnalyzer.FindMissingPackageFactsAsync(plan, solution, CancellationToken.None);

        Assert.That(all.Accepted, Is.EqualTo(accepted));
        Assert.That(all.Cyclic, Is.EqualTo(cyclic));
        Assert.That(all.PackageFacts, Is.EqualTo(facts));
    }

    private static MoveSetPlanResult PlanOf(params PlannedFileMove[] moves)
        => new(moves, new DocumentChangeSet(), [], [], []);

    private static PlannedFileMove Move(string fromProject, string fileName, string toProject)
        => new(Path.Combine(Root, fromProject, fileName), Path.Combine(Root, toProject, fileName), fromProject, toProject, false);

    private static (ProjectEdgeKind Kind, string From, string To)[] Shape(IEnumerable<NeededProjectEdge> edges)
        => edges.Select(e => (e.Kind, e.FromProject, e.ToProject)).ToArray();

    private static Solution BuildSolution(params SolutionProject[] projects)
    {
        var solution = new AdhocWorkspace().CurrentSolution;
        var ids = new Dictionary<string, ProjectId>(StringComparer.Ordinal);
        foreach (var project in projects)
        {
            var id = ProjectId.CreateNewId();
            ids[project.Name] = id;
            var info = ProjectInfo.Create(id, VersionStamp.Default, project.Name, project.AssemblyName ?? project.Name, LanguageNames.CSharp)
                .WithMetadataReferences(SharedReferences)
                .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
                .WithFilePath(Path.Combine(Root, project.Name, project.Name + ".csproj"));
            solution = solution.AddProject(info);
        }

        foreach (var project in projects)
        {
            var id = ids[project.Name];
            solution = solution.AddProjectReferences(id, project.References.Select(r => new ProjectReference(ids[r])));
            foreach (var file in project.Files)
            {
                solution = solution.AddDocument(
                    DocumentId.CreateNewId(id, file.Name),
                    file.Name,
                    SourceText.From(file.Content),
                    filePath: Path.Combine(Root, project.Name, file.Name));
            }
        }

        return solution;
    }

    private static MetadataReference[] BuildFrameworkReferences()
    {
        var coreDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var names = new[] { "System.Runtime.dll", "System.Collections.dll", "System.Linq.dll" };
        return names
            .Select(name => Path.Combine(coreDir, name))
            .Where(File.Exists)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(object).Assembly.Location))
            .ToArray();
    }
}
