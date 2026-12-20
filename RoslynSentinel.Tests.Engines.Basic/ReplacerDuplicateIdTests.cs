using Microsoft.CodeAnalysis;

using NUnit.Framework;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.SemanticReplace;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// plan_resolver_writing_tools Steps 12 and 13 (Q15): the construction, invocation, null-forgiving and invertBoolean operations refuse an id that
/// two projects declare (ToolAmbiguousMatchException listing the projects) and, when projectFilter selects one declaration, change only that declaration's sites.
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

    private const string HolderMemberNameId = "P:Dup.Holder.Name";
    private const string HolderFlagId = "P:Dup.Holder.IsOn";

    private const string HolderSourceA = """
        #nullable enable
        namespace Dup;

        public class Holder
        {
            public string Name { get; set; } = "";
            public bool IsOn { get; set; }
        }

        public class UserA
        {
            public int Len(Holder h) => h.Name!.Length;
            public bool Read(Holder h) => h.IsOn;
        }
        """;

    private const string HolderSourceB = """
        #nullable enable
        namespace Dup;

        public class Holder
        {
            public string Name { get; set; } = "";
            public bool IsOn { get; set; }
        }

        public class UserB
        {
            public int Len(Holder h) => h.Name!.Length;
            public bool Read(Holder h) => h.IsOn;
        }
        """;

    // Two unrelated projects that each declare Dup.Holder with a string Name and a bool IsOn, each used in its own project.
    private static Solution CreateDuplicateMemberSolution() => TestSolutionBuilder.CreateSolution(
        Root,
        new TestProjectSpec(ProjectA, [], [new TestSourceFile("HolderA.cs", HolderSourceA)]),
        new TestProjectSpec(ProjectB, [], [new TestSourceFile("HolderB.cs", HolderSourceB)]));

    private static SemanticReplaceEngine CreateEngine(Solution solution)
    {
        var fakeManager = FakeWorkspaceManager.ReadOnly();
        fakeManager.SetTestSolution(solution);
        return new SemanticReplaceEngine(fakeManager);
    }

    private static IEnumerable<string> CandidateProjects(AmbiguousTargetException ex) =>
        (ex.Candidates ?? []).SelectMany(candidate => candidate.ProjectNames ?? []);

    private static IEnumerable<string> RetryProjects(AmbiguousTargetException ex) =>
        ex.Facts.Cast<RoslynSentinel.Common.EngineHints.RetryInputsHint>().Select(retry => retry.Set["projectFilter"]);

    [Test]
    [Description("An id declared in two projects is Ambiguous without projectFilter, and the candidates name both projects")]
    public async Task ReplaceConstruction_DuplicateId_NoFilter_IsAmbiguousWithProjectNames()
    {
        var solution = CreateDuplicateFqnSolution();

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(
            () => ConstructionReplacer.PlanAsync(solution, WidgetTypeId, CreateFactoryId, null, CancellationToken.None));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Candidates, Has.Count.EqualTo(2));
        Assert.That(CandidateProjects(ex), Is.EquivalentTo(new[] { ProjectA, ProjectB }));
        Assert.That(RetryProjects(ex), Is.EquivalentTo(new[] { ProjectA, ProjectB }));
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

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(
            () => InvocationReplacer.PlanAsync(solution, OldMethodId, NewMethodId, null, "Pass a method id.", CancellationToken.None));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(CandidateProjects(ex), Is.EquivalentTo(new[] { ProjectA, ProjectB }));
        Assert.That(RetryProjects(ex), Is.EquivalentTo(new[] { ProjectA, ProjectB }));
    }

    [Test]
    [Description("A member id declared in two projects is Ambiguous for removeNullForgiving without projectFilter")]
    public async Task NullForgivingRemover_DuplicateId_NoFilter_IsAmbiguous()
    {
        var solution = CreateDuplicateMemberSolution();

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(
            () => NullForgivingRemover.PlanAsync(solution, HolderMemberNameId, null, null, CancellationToken.None));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(CandidateProjects(ex), Is.EquivalentTo(new[] { ProjectA, ProjectB }));
        Assert.That(RetryProjects(ex), Is.EquivalentTo(new[] { ProjectA, ProjectB }));
    }

    [Test]
    [Description("projectFilter selects one declaration; only that project's null-forgiving uses change")]
    public async Task NullForgivingRemover_DuplicateId_FilterSelectsDeclaration_OnlyThatProjectChanges()
    {
        var solution = CreateDuplicateMemberSolution();

        var outcome = await NullForgivingRemover.PlanAsync(solution, HolderMemberNameId, ProjectA, null, CancellationToken.None);

        Assert.That(outcome.Error, Is.Null);
        Assert.That(outcome.Sites, Has.Count.EqualTo(1));
        Assert.That(outcome.Sites[0].Role, Is.EqualTo(SemanticReplaceRole.NullForgiving));
        Assert.That(Path.GetFileName(outcome.Sites[0].FilePath), Is.EqualTo("HolderA.cs"));
        Assert.That(outcome.Changes, Has.Count.EqualTo(1));
    }

    [Test]
    [Description("A bool member id declared in two projects is Ambiguous for invertBoolean without projectFilter")]
    public async Task InvertBoolean_DuplicateId_NoFilter_IsAmbiguous()
    {
        var engine = CreateEngine(CreateDuplicateMemberSolution());

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(
            () => engine.InvertBooleanAndRenameAsync(HolderFlagId, "IsOff"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(CandidateProjects(ex), Is.EquivalentTo(new[] { ProjectA, ProjectB }));
        Assert.That(RetryProjects(ex), Is.EquivalentTo(new[] { ProjectA, ProjectB }));
    }

    [Test]
    [Description("projectFilter selects one declaration; only that project's member is renamed and inverted")]
    public async Task InvertBoolean_DuplicateId_WithProjectFilter_RenamesOnlyThatSymbol()
    {
        var engine = CreateEngine(CreateDuplicateMemberSolution());

        var outcome = await engine.InvertBooleanAndRenameAsync(HolderFlagId, "IsOff", [ProjectA]);

        Assert.That(outcome.Error, Is.Null);
        Assert.That(outcome.Sites, Is.Not.Empty);
        Assert.That(outcome.Sites.Select(site => Path.GetFileName(site.FilePath)).Distinct(), Is.EquivalentTo(new[] { "HolderA.cs" }));
    }
}
