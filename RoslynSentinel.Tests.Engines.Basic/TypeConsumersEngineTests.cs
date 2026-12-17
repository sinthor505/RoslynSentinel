using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using NUnit.Framework;
using RoslynSentinel.Common;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// TypeConsumersEngine (plan_type_consumers_tool Step 10) over in-memory multi-project solutions built by
/// TestSolutionBuilder.CreateSolution. Common declares the types (namespace Contracts); A and B reference Common;
/// T is a test project, named through treatAsTestProjects because in-memory projects have no csproj.
/// Asserts are structural only: placement verdicts, candidate lists, consumer lists and row presence. No disk writes.
/// </summary>
[TestFixture]
public sealed class TypeConsumersEngineTests
{
    private const string CommonModel = """
        namespace Contracts;

        public class Leaf { public int Value => 1; }
        public class Factory { public Token Make() => new Token(); }
        public class Token { }
        public class Api { public static Widget Make() => new Widget(); }
        public class Widget { public int Prop => 1; }
        public class Ping { public Pong? Other { get; set; } }
        public class Pong { public Ping? Other { get; set; } }
        public class Hub { }
        public class Plumbing { public Helper Help() => new Helper(); }
        public class Helper { }
        """;

    private const string AUseModel = """
        using Contracts;

        namespace ProjA;

        public static class AUse
        {
            public static int Run()
            {
                var leaf = new Leaf();
                _ = new Factory().Make();
                _ = new Ping();
                _ = new Hub();
                _ = new Plumbing();
                return leaf.Value;
            }
        }
        """;

    private const string BUseModel = """
        using Contracts;

        namespace ProjB;

        public static class BUse
        {
            public static int Run()
            {
                var x = Api.Make();
                _ = new Hub();
                _ = new Plumbing();
                return x.Prop;
            }
        }
        """;

    [Test]
    public async Task Analyze_MultiProjectSolution_PlacesTypesByConsumers()
    {
        // Pins: single-consumer leaves move to that consumer, types reached only through a var-typed return value count
        // for the consumer, a type inherits the placement of a moving user, a mutual pair shares one placement, a type
        // used by two projects stays, and a type used by a staying type is pinned by it.
        var solution = Build(
            Project("Common", [], "Model.cs", CommonModel),
            Project("A", ["Common"], "Use.cs", AUseModel),
            Project("B", ["Common"], "Use.cs", BUseModel));

        var result = await AnalyzeAsync(solution);

        Assert.That(RowOf(result, "Leaf").Placement, Is.EqualTo(Placement.Moves));
        Assert.That(RowOf(result, "Leaf").PlacementCandidates, Is.EqualTo(new[] { "A" }));
        Assert.That(RowOf(result, "Factory").Placement, Is.EqualTo(Placement.Moves));
        Assert.That(RowOf(result, "Factory").PlacementCandidates, Is.EqualTo(new[] { "A" }));
        Assert.That(RowOf(result, "Token").Placement, Is.EqualTo(Placement.Moves));
        Assert.That(RowOf(result, "Token").PlacementCandidates, Is.EqualTo(new[] { "A" }));
        Assert.That(RowOf(result, "Api").Placement, Is.EqualTo(Placement.Moves));
        Assert.That(RowOf(result, "Api").PlacementCandidates, Is.EqualTo(new[] { "B" }));
        Assert.That(RowOf(result, "Widget").Placement, Is.EqualTo(Placement.Moves));
        Assert.That(RowOf(result, "Widget").PlacementCandidates, Is.EqualTo(new[] { "B" }));
        Assert.That(RowOf(result, "Ping").Placement, Is.EqualTo(Placement.Moves));
        Assert.That(RowOf(result, "Pong").Placement, Is.EqualTo(Placement.Moves));
        Assert.That(RowOf(result, "Pong").PlacementCandidates, Is.EqualTo(RowOf(result, "Ping").PlacementCandidates));
        Assert.That(RowOf(result, "Hub").Placement, Is.EqualTo(Placement.Stays));
        Assert.That(RowOf(result, "Plumbing").Placement, Is.EqualTo(Placement.Stays));
        Assert.That(RowOf(result, "Helper").Placement, Is.EqualTo(Placement.Stays));
        Assert.That(RowOf(result, "Helper").PinnedBy, Does.Contain("Contracts.Plumbing"));
    }

    [Test]
    public async Task Analyze_ReportsExternalAndEffectiveConsumers()
    {
        // Pins: ExternalConsumers are a type's own production consumers; EffectiveConsumers are the consumers of its
        // component, so a type used only by a moving user reports that user as effective but not as external.
        var solution = Build(
            Project("Common", [], "Model.cs", "namespace Contracts; public class Factory { public void Touch() { var t = new Token(); } } public class Token { }"),
            Project("A", ["Common"], "Use.cs", "using Contracts; namespace ProjA; public static class AUse { public static void Run() { new Factory().Touch(); } }"));

        var result = await AnalyzeAsync(solution);

        Assert.That(RowOf(result, "Factory").ExternalConsumers, Is.EqualTo(new[] { "A" }));
        Assert.That(RowOf(result, "Factory").EffectiveConsumers, Does.Contain("A"));
        Assert.That(RowOf(result, "Token").ExternalConsumers, Is.Empty);
        Assert.That(RowOf(result, "Token").EffectiveConsumers, Does.Contain("A"));
    }

    [Test]
    public async Task Analyze_ConsumerBindsDeclaringProjectThroughRetargetingAssembly_StillCountsAsConsumer()
    {
        // Pins: a consumer whose reference set differs from the declaring project's (live MSBuild projects have
        // different package sets) sees the declaring assembly as a non-source retargeting symbol, so uses must be
        // matched by assembly name, not by symbol equality.
        var solution = Build(
            Project("Common", [], "Model.cs", "namespace Contracts; public class Leaf { public int Value => 1; }"),
            Project("A", ["Common"], "Use.cs", "using Contracts; namespace ProjA; public static class AUse { public static int Run() => new Leaf().Value; }"));
        var common = solution.Projects.Single(p => p.Name == "Common");
        solution = solution.AddMetadataReference(common.Id, MetadataReference.CreateFromFile(typeof(System.Xml.Linq.XDocument).Assembly.Location));
        solution = solution.AddMetadataReference(common.Id, MetadataReference.CreateFromFile(typeof(System.Net.Http.HttpClient).Assembly.Location));

        // Guard: the fixture really reproduces the retargeting, otherwise this test proves nothing.
        var commonCompilation = (await solution.Projects.Single(p => p.Name == "Common").GetCompilationAsync())!;
        var consumerCompilation = (await solution.Projects.Single(p => p.Name == "A").GetCompilationAsync())!;
        var leafSeenByConsumer = consumerCompilation.GetTypeByMetadataName("Contracts.Leaf")!;
        Assert.That(
            SymbolEqualityComparer.Default.Equals(leafSeenByConsumer.ContainingAssembly, commonCompilation.Assembly),
            Is.False,
            "Fixture did not produce a retargeting assembly symbol");

        var result = await AnalyzeAsync(solution);

        Assert.That(RowOf(result, "Leaf").Placement, Is.EqualTo(Placement.Moves));
        Assert.That(RowOf(result, "Leaf").ExternalConsumers, Is.EqualTo(new[] { "A" }));
    }

    [Test]
    public async Task Analyze_TypeWithOnlyTestConsumer_IsTestOnly_AndCarriesTestConsumers()
    {
        // Pins: a type whose only consumer is a test project is TestOnly when includeTests is false, and still lists that
        // test project in TestConsumers.
        var solution = Build(
            Project("Common", [], "Model.cs", "namespace Contracts; public class Fixture { }"),
            Project("T", ["Common"], "Use.cs", "using Contracts; namespace ProjT; public static class TUse { public static Fixture Make() => new Fixture(); }"));

        var result = await AnalyzeAsync(solution, includeTests: false, treatAsTestProjects: ["T"]);

        Assert.That(RowOf(result, "Fixture").Placement, Is.EqualTo(Placement.TestOnly));
        Assert.That(RowOf(result, "Fixture").TestConsumers, Is.EqualTo(new[] { "T" }));
        Assert.That(RowOf(result, "Fixture").ExternalConsumers, Is.Empty);
    }

    [Test]
    public async Task Analyze_IncludeTests_TestProjectCountsAsConsumer()
    {
        // Pins: with includeTests true the test-only type is no longer TestOnly and its candidates include the test project.
        var solution = Build(
            Project("Common", [], "Model.cs", "namespace Contracts; public class Fixture { }"),
            Project("T", ["Common"], "Use.cs", "using Contracts; namespace ProjT; public static class TUse { public static Fixture Make() => new Fixture(); }"));

        var result = await AnalyzeAsync(solution, includeTests: true, treatAsTestProjects: ["T"]);

        Assert.That(RowOf(result, "Fixture").Placement, Is.Not.EqualTo(Placement.TestOnly));
        Assert.That(RowOf(result, "Fixture").PlacementCandidates, Does.Contain("T"));
    }

    [Test]
    public async Task Analyze_UnusedType_IsUnused()
    {
        // Pins: a declared type with no consumer in any project is Unused.
        var solution = Build(
            Project("Common", [], "Model.cs", "namespace Contracts; public class Orphan { }"));

        var result = await AnalyzeAsync(solution);

        Assert.That(RowOf(result, "Orphan").Placement, Is.EqualTo(Placement.Unused));
    }

    [Test]
    public async Task Analyze_KindsFilter_LimitsTypes()
    {
        // Pins: a kinds filter limits the Types rows to the named kinds and TypeCount counts the rows returned.
        var solution = Build(
            Project("Common", [], "Model.cs", "namespace Contracts; public interface IThing { } public class Leaf { }"),
            Project("A", ["Common"], "Use.cs", "using Contracts; namespace ProjA; public static class AUse { public static object? Run(IThing? t) { _ = new Leaf(); return t; } }"));

        var result = await AnalyzeAsync(solution, kinds: [ListAllKind.@interface]);

        Assert.That(result.Types, Is.Not.Empty);
        Assert.That(result.Types.All(r => r.Kind == ListAllKind.@interface), Is.True);
        Assert.That(result.Types.Select(r => r.TypeName), Does.Not.Contain("Contracts.Leaf"));
        Assert.That(result.TypeCount, Is.EqualTo(result.Types.Count));
    }

    [Test]
    public async Task Analyze_KindsFilter_DoesNotRemovePinsFromFilteredOutKinds()
    {
        // Pins: planning runs over every kind, so a record pinned by a staying class stays Stays even when the filter
        // lists only records, and the filtered-out class row is absent.
        var solution = Build(
            Project("Common", [], "Model.cs", "namespace Contracts; public class Holder { public Point? P { get; set; } } public record Point(int X);"),
            Project("A", ["Common"], "Use.cs", "using Contracts; namespace ProjA; public static class AUse { public static Holder Run() => new Holder(); }"),
            Project("B", ["Common"], "Use.cs", "using Contracts; namespace ProjB; public static class BUse { public static Holder Run() => new Holder(); }"));

        var result = await AnalyzeAsync(solution, kinds: [ListAllKind.record]);

        Assert.That(RowOf(result, "Point").Placement, Is.EqualTo(Placement.Stays));
        Assert.That(RowOf(result, "Point").PinnedBy, Does.Contain("Contracts.Holder"));
        Assert.That(result.Types.Select(r => r.TypeName), Does.Not.Contain("Contracts.Holder"));
    }

    [Test]
    public async Task Analyze_DelegateUser_PinsUsedType()
    {
        // Pins: a delegate is planned but never listed, and the types its signature uses are pinned by it and stay.
        var solution = Build(
            Project("Common", [], "Model.cs", "namespace Contracts; public class Payload { } public delegate void Handler(Payload payload);"),
            Project("A", ["Common"], "Use.cs", "using Contracts; namespace ProjA; public static class AUse { public static Handler Make() => p => { }; }"));

        var result = await AnalyzeAsync(solution);

        Assert.That(RowOf(result, "Payload").Placement, Is.EqualTo(Placement.Stays));
        Assert.That(result.Types.Select(r => r.TypeName), Does.Not.Contain("Contracts.Handler"));
    }

    [Test]
    public async Task Analyze_UnattributedUse_PinsUsedType()
    {
        // Pins: a use from outside any type (an assembly attribute inside Common) has no enclosing type and pins the used type.
        var solution = Build(
            Project("Common", [], "Model.cs", """
                using System;
                [assembly: Contracts.Tag(typeof(Contracts.Marker))]
                namespace Contracts;
                public sealed class TagAttribute : Attribute { public TagAttribute(Type type) { } }
                public sealed class Marker { }
                """));

        var result = await AnalyzeAsync(solution);

        Assert.That(RowOf(result, "Marker").Placement, Is.EqualTo(Placement.Stays));
    }

    [Test]
    public async Task Analyze_RecordStruct_MapsToRecordKind()
    {
        // Pins: both record struct and record class declarations map to ListAllKind.record.
        var solution = Build(
            Project("Common", [], "Model.cs", "namespace Contracts; public readonly record struct Pair(int A, int B); public record Entry(string Key);"),
            Project("A", ["Common"], "Use.cs", "using Contracts; namespace ProjA; public static class AUse { public static object Run() { _ = new Pair(1, 2); return new Entry(\"k\"); } }"));

        var result = await AnalyzeAsync(solution);

        Assert.That(RowOf(result, "Pair").Kind, Is.EqualTo(ListAllKind.record));
        Assert.That(RowOf(result, "Entry").Kind, Is.EqualTo(ListAllKind.record));
        Assert.That(RowOf(result, "Pair").Placement, Is.EqualTo(Placement.Moves));
    }

    [Test]
    public async Task Analyze_TreatAsTestProjects_ReclassifiesProject()
    {
        // Pins: without treatAsTestProjects the project is an ordinary production consumer; with it the project is
        // reported only in TestConsumers.
        var solution = Build(
            Project("Common", [], "Model.cs", "namespace Contracts; public class Probe { }"),
            Project("T", ["Common"], "Use.cs", "using Contracts; namespace ProjT; public static class TUse { public static Probe Make() => new Probe(); }"));

        var plain = await AnalyzeAsync(solution);
        Assert.That(RowOf(plain, "Probe").ExternalConsumers, Does.Contain("T"));
        Assert.That(RowOf(plain, "Probe").TestConsumers, Is.Empty);

        var reclassified = await AnalyzeAsync(solution, treatAsTestProjects: ["T"]);
        Assert.That(RowOf(reclassified, "Probe").ExternalConsumers, Does.Not.Contain("T"));
        Assert.That(RowOf(reclassified, "Probe").TestConsumers, Is.EqualTo(new[] { "T" }));
    }

    [Test]
    public async Task Analyze_NestedType_ConsumersFoldedIntoContainer()
    {
        // Pins: a use of Outer.Inner is recorded against the Outer row; no row is produced for the nested type.
        var solution = Build(
            Project("Common", [], "Model.cs", "namespace Contracts; public class Outer { public class Inner { } }"),
            Project("A", ["Common"], "Use.cs", "using Contracts; namespace ProjA; public static class AUse { public static object Run() => new Outer.Inner(); }"));

        var result = await AnalyzeAsync(solution);

        Assert.That(RowOf(result, "Outer").Placement, Is.EqualTo(Placement.Moves));
        Assert.That(RowOf(result, "Outer").ExternalConsumers, Does.Contain("A"));
        Assert.That(result.Types.Any(r => r.TypeName.EndsWith("Inner", StringComparison.Ordinal)), Is.False);
    }

    [Test]
    public async Task Analyze_UnknownProject_ThrowsToolNotFound()
    {
        // Pins: an unknown project name fails with ToolNotFoundException naming the bad project.
        var solution = Build(
            Project("Common", [], "Model.cs", "namespace Contracts; public class Leaf { }"));

        var ex = await Assert.ThrowsAsync<NotFoundException>(() =>
            TypeConsumersEngine.AnalyzeSolutionAsync(solution, "Missing", null, false, null, null, CancellationToken.None));

        Assert.That(ex.MissingTargetName, Is.EqualTo("Missing"));
    }

    [Test]
    public void SuggestPlacementForSolution_TwoProjectsReferencingShared_ReturnsShared()
    {
        // Pins: two projects that both reference Shared get Shared as their narrowest home; project names are returned ordinal-sorted.
        var solution = Build(
            Project("Shared", [], "Model.cs", "namespace Lib; public class S { }"),
            Project("A", ["Shared"], "Use.cs", "namespace ProjA; public static class AUse { }"),
            Project("B", ["Shared"], "Use.cs", "namespace ProjB; public static class BUse { }"));

        var result = TypeConsumersEngine.SuggestPlacementForSolution(solution, new[] { "B", "A" });

        Assert.That(result.Projects, Is.EqualTo(new[] { "A", "B" }));
        Assert.That(result.PlacementCandidates, Is.EqualTo(new[] { "Shared" }));
    }

    private static Solution Build(params TestProjectSpec[] projects) =>
        TestSolutionBuilder.CreateSolution(Path.Combine(Path.GetTempPath(), "TypeConsumersEngineTests", Guid.NewGuid().ToString("N")), projects);

    private static TestProjectSpec Project(string name, string[] references, string fileName, string content) =>
        new(name, references, [new TestSourceFile(fileName, content)]);

    private static async Task<TypeConsumersResult> AnalyzeAsync(
        Solution solution,
        bool includeTests = false,
        IReadOnlyCollection<ListAllKind>? kinds = null,
        IReadOnlyCollection<string>? treatAsTestProjects = null)
    {
        await AssertCompilesAsync(solution);
        return await TypeConsumersEngine.AnalyzeSolutionAsync(solution, "Common", kinds, includeTests, treatAsTestProjects, null, CancellationToken.None);
    }

    // Fails with the compiler errors rather than a mis-placed verdict, so a broken fixture is attributable.
    private static async Task AssertCompilesAsync(Solution solution)
    {
        foreach (var project in solution.Projects)
        {
            var compilation = await project.GetCompilationAsync();
            var errors = compilation!.GetDiagnostics()
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .Select(d => d.ToString())
                .ToList();
            Assert.That(errors, Is.Empty, $"Project {project.Name} does not compile");
        }
    }

    private static TypePlacement RowOf(TypeConsumersResult result, string simpleName)
    {
        var key = "Contracts." + simpleName;
        var row = result.Types.SingleOrDefault(r => string.Equals(r.TypeName, key, StringComparison.Ordinal));
        Assert.That(row, Is.Not.Null, $"No row for {key}; rows: {string.Join(", ", result.Types.Select(r => r.TypeName))}");
        return row!;
    }
}
