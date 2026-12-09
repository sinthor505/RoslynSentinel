using Microsoft.CodeAnalysis;
using NUnit.Framework;
using RoslynSentinel.Common;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// plan_resolver_writing_tools Step 12 (Q15): the construction and invocation replacers refuse an id that two projects declare
/// (ToolAmbiguousMatchException listing the projects) and, when projectFilter selects one declaration, rewrite only that declaration's sites.
/// Fixture justification: the duplicate needs two real projects declaring one FQN, built in memory by TestSolutionBuilder.CreateSolution
/// (no disk writes). Asserts are structural only: exception type, error code, candidate ProjectNames, site roles and files.
/// </summary>
[TestFixture]
public sealed class ReplacerDuplicateIdTests
{
    internal const string ProjectA = "DupProjA";
    internal const string ProjectB = "DupProjB";
    internal const string WidgetTypeId = "T:Dup.Widget";
    internal const string CreateFactoryId = "M:Dup.Factories.Create(System.Int32)";
    internal const string OldMethodId = "M:Dup.Util.Old(System.Int32)";
    internal const string NewMethodId = "M:Dup.Util.New(System.Int32)";

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "rs-replacer-dup-tests");

    private const string DeclSourceA = """
        namespace Dup;

        public class Widget
        {
            public Widget(int a) { }
        }

        public static class Util
        {
            public static int Old(int a) => a;
            public static int New(int a) => a;
        }

        public static class Factories
        {
            public static Widget Create(int a) => new Widget(a);
        }
        """;

    private const string DeclSourceB = """
        namespace Dup;

        public class Widget
        {
            public Widget(int a) { }
        }

        public static class Util
        {
            public static int Old(int a) => a;
            public static int New(int a) => a;
        }
        """;

    private const string UserSourceA = """
        namespace Dup;

        public class UserA
        {
            public Widget Make() => new Widget(1);

            public int Call() => Util.Old(2);
        }
        """;

    private const string UserSourceB = """
        namespace Dup;

        public class UserB
        {
            public Widget Make() => new Widget(3);

            public int Call() => Util.Old(4);
        }
        """;

    // Two unrelated projects that each declare Dup.Widget and Dup.Util; only ProjA declares Dup.Factories. Reused by the Step 13 tests.
    internal static Solution CreateDuplicateFqnSolution() => TestSolutionBuilder.CreateSolution(
        Root,
        new TestProjectSpec(ProjectA, [], [new TestSourceFile("DeclA.cs", DeclSourceA), new TestSourceFile("UserA.cs", UserSourceA)]),
        new TestProjectSpec(ProjectB, [], [new TestSourceFile("DeclB.cs", DeclSourceB), new TestSourceFile("UserB.cs", UserSourceB)]));

    private static IEnumerable<string> CandidateProjects(ToolAmbiguousMatchException ex) =>
        (ex.Candidates ?? []).SelectMany(candidate => candidate.ProjectNames ?? []);

    [Test]
    [Description("An id declared in two projects is Ambiguous without projectFilter, and the candidates name both projects")]
    public async Task ReplaceConstruction_DuplicateId_NoFilter_IsAmbiguousWithProjectNames()
    {
        var solution = CreateDuplicateFqnSolution();

        var ex = await Assert.ThrowsAsync<ToolAmbiguousMatchException>(
            () => ConstructionReplacer.PlanAsync(solution, WidgetTypeId, CreateFactoryId, null, CancellationToken.None));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ToolErrorCode.Ambiguous));
        Assert.That(ex.Candidates, Has.Count.EqualTo(2));
        Assert.That(CandidateProjects(ex), Is.EquivalentTo(new[] { ProjectA, ProjectB }));
    }

    [Test]
    [Description("projectFilter selects one declaration; only that project's creations are rewritten")]
    public async Task ReplaceConstruction_DuplicateId_FilterSelectsDeclaration_RewritesOnlyThatProject()
    {
        var solution = CreateDuplicateFqnSolution();

        var outcome = await ConstructionReplacer.PlanAsync(solution, WidgetTypeId, CreateFactoryId, ProjectA, CancellationToken.None);

        Assert.That(outcome.Error, Is.Null);
        var rewritten = outcome.Sites.Where(site => site.Role == SemanticReplaceRole.Construction).ToList();
        Assert.That(rewritten, Has.Count.EqualTo(1));
        Assert.That(Path.GetFileName(rewritten[0].FilePath), Is.EqualTo("UserA.cs"));
        Assert.That(outcome.Sites.Select(site => Path.GetFileName(site.FilePath)), Does.Not.Contain("UserB.cs"));
        Assert.That(outcome.Changes, Has.Count.EqualTo(1));
    }

    [Test]
    [Description("An id declared in two projects is Ambiguous for replaceInvocation without projectFilter")]
    public async Task ReplaceInvocation_DuplicateId_NoFilter_IsAmbiguous()
    {
        var solution = CreateDuplicateFqnSolution();

        var ex = await Assert.ThrowsAsync<ToolAmbiguousMatchException>(
            () => InvocationReplacer.PlanAsync(solution, OldMethodId, NewMethodId, null, "Pass a method id.", (symbol, factory) => $"{symbol}->{factory}", CancellationToken.None));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ToolErrorCode.Ambiguous));
        Assert.That(CandidateProjects(ex), Is.EquivalentTo(new[] { ProjectA, ProjectB }));
    }
}
