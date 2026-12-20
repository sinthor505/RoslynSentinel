using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.MemberMove;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// MoveMember decides static versus instance by symbol in one place (MoveMemberStaticness): a batch of static helpers plus a const
/// field moves to a brand-new class by the static direct rewrite (bare references and nameof included), a nameof in an attribute
/// argument is refused with a typed signal, and a genuine instance member moved to a not-yet-existing class gets the typed
/// DestinationNotCreatedYet status. Assertions are on typed fields and codes, not message text.
/// </summary>
[TestFixture]
[Category("MemberRefactoringEngine")]
[Category("MoveMemberStaticness")]
public class MoveMemberStaticnessTests
{
    private const string Eol = "\r\n";

    private static string Lines(params string[] lines) => string.Join(Eol, lines) + Eol;

    private static (MemberMoveEngine Engine, ValidationEngine Validation) CreateEngine(InMemoryWorkspace workspace)
    {
        var provider = Support.Basic.TestTools.ToolContainer(workspace.Manager);
        return (provider.GetRequiredService<MemberMoveEngine>(), provider.GetRequiredService<ValidationEngine>());
    }

    private static string FileName(FilePathWrapper path) => Path.GetFileName(path.ToString());

    private static string TextOf(MoveMemberResult result, string fileName) => result.Changes.Single(c => FileName(c.Key) == fileName).Value;

    private static Task<MoveMemberResult> MoveAsync(MemberMoveEngine engine, InMemoryWorkspace workspace, string[] memberNames, string targetClassName, Dictionary<string, string>? callSiteFixups = null)
        => engine.MoveMemberAsync(workspace.PathOf("Source.cs"), "Source", memberNames, targetClassName, workspace.PathOf(targetClassName + ".cs"), CancellationToken.None, callSiteFixups: callSiteFixups);

    /// <summary>Replays the recorded edits on the originals, then runs the real apply through the compile gate and collateral guard.</summary>
    private static async Task AssertAppliesCleanlyAsync(InMemoryWorkspace workspace, ValidationEngine validation, (string Name, string Content)[] originals, MoveMemberResult result)
    {
        Assert.That(result.AppliedEdits, Is.Not.Null, "The route must report the edits it applied");
        foreach (var (path, edits) in result.AppliedEdits!)
        {
            var original = originals.Single(f => f.Name == FileName(path)).Content;
            Assert.That(CollateralChangeGuard.ApplyEdits(original, edits), Is.EqualTo(result.Changes[path]), $"Replaying the recorded edits on {FileName(path)} must reproduce the engine's text");
        }

        var outcome = await Support.Basic.TestEngines.ValidateAndApplyService(workspace.Manager).ValidateAndApplyAsync(validation, workspace.Manager, NullLogger.Instance, result.Changes, "MoveMember", dryRun: false, expectedEdits: result.AppliedEdits);
        Assert.That(outcome.Error, Is.Null, outcome.Error?.Message);
    }

    private static void AssertNothingWritten(InMemoryWorkspace workspace, (string Name, string Content)[] originals)
    {
        foreach (var (name, content) in originals)
        {
            Assert.That(workspace.ReadText(name), Is.EqualTo(content), $"{name} must be unchanged after a refused move");
        }
    }

    [Test]
    public async Task StaticHelpersAndConstField_ToNewClass_UseTheStaticRouteAndRewriteEverySiteAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    internal const string Prefix = \"p-\";", "    internal static int Twice(int v) => v * 2;", "    internal static string Tag(int v) => Prefix + Twice(v);", "    public string Name => nameof(Twice);", "    public int Run() => Twice(3) + Prefix.Length + Tag(1).Length;", "}")),
            ("Caller.cs", Lines("namespace Example;", "", "public static class Caller", "{", "    public static int Run() => Source.Twice(2) + Source.Prefix.Length;", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        var result = await MoveAsync(engine, workspace, ["Prefix", "Twice", "Tag"], "Helpers");

        Assert.That(result.PendingLedgerEntries, Is.Null.Or.Empty, "A static move leaves no unresolved call site");
        Assert.That(result.SkippedCallSites, Is.Empty);
        Assert.That(result.MovedMembers!.Select(m => (m.MemberName, m.IsStatic, m.Route)), Is.EquivalentTo(new[]
        {
            ("Prefix", true, MoveMemberRoute.StaticDirectRewrite),
            ("Twice", true, MoveMemberRoute.StaticDirectRewrite),
            ("Tag", true, MoveMemberRoute.StaticDirectRewrite),
        }), "The const field counts as static, and every member takes the static direct rewrite");
        Assert.That(TextOf(result, "Source.cs"), Does.Contain("Helpers.Twice(3)"), "A bare call in the source class is qualified");
        Assert.That(TextOf(result, "Source.cs"), Does.Contain("Helpers.Prefix.Length"), "A bare const reference in the source class is qualified");
        Assert.That(TextOf(result, "Caller.cs"), Does.Contain("Helpers.Twice(2)"));
        await AssertAppliesCleanlyAsync(workspace, validation, files.Append(("Helpers.cs", string.Empty)).ToArray(), result);
    }

    [Test]
    public async Task BareNameofOfMovedStaticMethod_IsQualifiedAndCompilesAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    internal static int Twice(int v) => v * 2;", "    public string Name => nameof(Twice);", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        var result = await MoveAsync(engine, workspace, ["Twice"], "Helpers");

        Assert.That(TextOf(result, "Source.cs"), Does.Contain("nameof(Helpers.Twice)"));
        await AssertAppliesCleanlyAsync(workspace, validation, files.Append(("Helpers.cs", string.Empty)).ToArray(), result);
    }

    [Test]
    public async Task NameofInNonNUnitAttribute_IsRefusedWithCorrectedTextClassificationAndAVerifiedRetryAsync()
    {
        const string attributeLine = "    [CaseSource(nameof(Twice))]";
        var sourceLines = new[] { "namespace Example;", "", "public sealed class CaseSourceAttribute : System.Attribute", "{", "    public CaseSourceAttribute(string name) { }", "}", "", "public class Source", "{", "    internal static int Twice(int v) => v * 2;", attributeLine, "    public void Check() { }", "}" };
        var files = new (string Name, string Content)[] { ("Source.cs", Lines(sourceLines)) };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        var error = await Assert.ThrowsAsync<TargetIneligibleException>(async () => await MoveAsync(engine, workspace, ["Twice"], "Helpers"));

        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        var site = error.StructuredDetail!.Cast<MoveMemberBlockedSite>().Single();
        Assert.That(site.Line, Is.EqualTo(Array.IndexOf(sourceLines, attributeLine) + 1), "The refusal names the attribute line");
        Assert.That(FileName(site.FilePath), Is.EqualTo("Source.cs"));
        Assert.That(site.CorrectedText, Is.Not.Null, "The refusal carries the corrected attribute text");
        Assert.That(site.RetryMemberName, Is.EqualTo("Check"), "The attributed member is the one to move along");
        Assert.That(error.AttachedDetail.OfType<MovedMemberClassification>().Select(m => (m.MemberName, m.IsStatic, m.Route)), Is.EquivalentTo(new[] { ("Twice", true, MoveMemberRoute.StaticDirectRewrite) }), "The refusal carries the per-member classification");
        AssertNothingWritten(workspace, files);

        // The named option: the same call with the attributed member added moves the attribute along, so the bare nameof still resolves.
        var retry = await MoveAsync(engine, workspace, ["Twice", site.RetryMemberName!], "Helpers");
        await AssertAppliesCleanlyAsync(workspace, validation, files.Append(("Helpers.cs", string.Empty)).ToArray(), retry);
    }

    [Test]
    public async Task TestCaseSourceNameof_OnStayingTest_IsRewrittenToTypeFirstFormAndCompilesAsync()
    {
        // Stand-in for NUnit's attribute: the same name and the (string) and (Type, string) constructors.
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public sealed class TestCaseSourceAttribute : System.Attribute", "{", "    public TestCaseSourceAttribute(string name) { }", "    public TestCaseSourceAttribute(System.Type type, string name) { }", "}", "", "public class Source", "{", "    internal static int Twice(int v) => v * 2;", "    [TestCaseSource(nameof(Twice))]", "    public void Check() { }", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        var result = await MoveAsync(engine, workspace, ["Twice"], "Helpers");

        Assert.That(TextOf(result, "Source.cs"), Does.Contain("[TestCaseSource(typeof(Example.Helpers), nameof(Example.Helpers.Twice))]"));
        await AssertAppliesCleanlyAsync(workspace, validation, files.Append(("Helpers.cs", string.Empty)).ToArray(), result);
    }

    [Test]
    public async Task MixedBatch_StaticAndInstance_ToNewClass_RewritesStaticSitesAndLeavesOnlyInstanceSitesUnresolvedAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    internal static int Twice(int v) => v * 2;", "    public int Thrice(int v) => v * 3;", "    public int Run() => Twice(1) + nameof(Twice).Length;", "}")),
            ("Caller.cs", Lines("namespace Example;", "", "public static class Caller", "{", "    public static int Go(Source s)", "    {", "        var a = Source.Twice(2);", "        return a + s.Thrice(2);", "    }", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        var result = await MoveAsync(engine, workspace, ["Twice", "Thrice"], "Helpers");

        var entry = result.PendingLedgerEntries!.Single();
        Assert.That(entry.Status, Is.EqualTo(CallSiteStatus.DestinationNotCreatedYet), "Only the instance site is unresolved");
        Assert.That(entry.Line, Is.EqualTo(8), "It is the s.Thrice(2) line");
        Assert.That(result.MovedMembers!.Select(m => (m.MemberName, m.Route)), Is.EquivalentTo(new[] { ("Twice", MoveMemberRoute.StaticDirectRewrite), ("Thrice", MoveMemberRoute.InstanceCallSiteRewrite) }));
        Assert.That(TextOf(result, "Source.cs"), Does.Contain("Helpers.Twice(1)"), "A bare same-class reference is qualified");
        Assert.That(TextOf(result, "Source.cs"), Does.Contain("nameof(Helpers.Twice)"));
        Assert.That(TextOf(result, "Caller.cs"), Does.Contain("Helpers.Twice(2)"));

        // The suggested retry for the instance site resolves it.
        var retry = await MoveAsync(engine, workspace, ["Twice", "Thrice"], "Helpers", new Dictionary<string, string> { [$"{workspace.PathOf("Caller.cs")}:8"] = "new" });
        Assert.That(retry.PendingLedgerEntries, Is.Null.Or.Empty);
        await AssertAppliesCleanlyAsync(workspace, validation, files.Append(("Helpers.cs", string.Empty)).ToArray(), retry);
    }

    [Test]
    public async Task OperatorInMemberNames_IsRefusedByKindWithARowAndTheOtherMembersStillMoveAsync()
    {
        var sourceLines = new[] { "namespace Example;", "", "public class Source", "{", "    public static Source operator +(Source a, Source b) => a;", "    internal static int Twice(int v) => v * 2;", "}" };
        var files = new (string Name, string Content)[] { ("Source.cs", Lines(sourceLines)) };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        var error = await Assert.ThrowsAsync<TargetIneligibleException>(async () => await MoveAsync(engine, workspace, ["operator +", "Twice"], "Helpers"));

        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        var row = error.StructuredDetail!.Cast<MoveMemberBlockedSite>().Single();
        Assert.That(row.Line, Is.EqualTo(5), "The row names the operator's declaration line");
        Assert.That(error.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>().Single().Set["memberNames"], Is.EqualTo("[\"Twice\"]"), "The retry lists the other members");
        AssertNothingWritten(workspace, files);

        // The named option: the same list without the operator moves the other member.
        var retry = await MoveAsync(engine, workspace, ["Twice"], "Helpers");
        await AssertAppliesCleanlyAsync(workspace, validation, files.Append(("Helpers.cs", string.Empty)).ToArray(), retry);
    }

    [Test]
    public async Task MoveType_NestedDelegate_IsNotSelectableSoTheDelegateRefusalDoesNotOfferItAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    public delegate int Op(int x);", "    internal static int Twice(int v) => v * 2;", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var provider = Support.Basic.TestTools.ToolContainer(workspace.Manager);
        var refactoring = provider.GetRequiredService<BasicRefactoringEngine>();

        DocumentChangeSet? changes = null;
        NotFoundException? notFound = null;
        try
        {
            changes = await refactoring.MoveTypeToFileAsync(workspace.PathOf("Source.cs"), "Op");
        }
        catch (NotFoundException ex)
        {
            notFound = ex;
        }

        Assert.That(notFound != null || changes!.Count == 0, Is.True, "MoveType neither selects nor moves a delegate declaration");
        AssertNothingWritten(workspace, files);

        // The refusal for a delegate entry in MoveMember names no MoveType call; it is a TargetIneligible row naming the declaration line.
        var (engine, _) = CreateEngine(workspace);
        var error = await Assert.ThrowsAsync<TargetIneligibleException>(async () => await MoveAsync(engine, workspace, ["Op", "Twice"], "Helpers"));
        Assert.That(error!.StructuredDetail!.Cast<MoveMemberBlockedSite>().Single().Line, Is.EqualTo(5));
    }

    [Test]
    public async Task StatelessInstanceMethod_NewClassUnresolved_ButAnExistingStaticClassConvertsItAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    public int Twice(int v) => v * 2;", "}")),
            ("Caller.cs", Lines("namespace Example;", "", "public static class Caller", "{", "    public static int Run(Source s) => s.Twice(2);", "}")),
            ("Helpers.cs", Lines("namespace Example;", "", "public static class Helpers", "{", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        var refused = await MoveAsync(engine, workspace, ["Twice"], "Fresh");
        Assert.That(refused.PendingLedgerEntries!.Single().Status, Is.EqualTo(CallSiteStatus.DestinationNotCreatedYet));

        // The fact the row states: the same members move into an EXISTING static class by the conversion route.
        var converted = await MoveAsync(engine, workspace, ["Twice"], "Helpers");
        Assert.That(converted.PendingLedgerEntries, Is.Null.Or.Empty, "No unresolved call site");
        Assert.That(converted.MovedMembers!.Single().Route, Is.EqualTo(MoveMemberRoute.StaticTargetConversion));
        await AssertAppliesCleanlyAsync(workspace, validation, files, converted);
    }

    [Test]
    public async Task InstanceMethodUsingThis_NewClassUnresolved_AndAnExistingStaticClassRefusesItAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    public Source Self() => this;", "}")),
            ("Caller.cs", Lines("namespace Example;", "", "public static class Caller", "{", "    public static Source Run(Source s) => s.Self();", "}")),
            ("Helpers.cs", Lines("namespace Example;", "", "public static class Helpers", "{", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, _) = CreateEngine(workspace);

        var refused = await MoveAsync(engine, workspace, ["Self"], "Fresh");
        Assert.That(refused.PendingLedgerEntries!.Single().Status, Is.EqualTo(CallSiteStatus.DestinationNotCreatedYet));

        // Not convertible: the static-class route refuses it, so the row offers it no static conversion.
        var error = await Assert.ThrowsAsync<TargetIneligibleException>(async () => await MoveAsync(engine, workspace, ["Self"], "Helpers"));
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        AssertNothingWritten(workspace, files);
    }

    [Test]
    public async Task InstanceMethod_ToNewClass_ReportsInstanceAndDestinationNotCreatedYetAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    public int Twice(int v) => v * 2;", "}")),
            ("Caller.cs", Lines("namespace Example;", "", "public static class Caller", "{", "    public static int Run(Source s) => s.Twice(2);", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, _) = CreateEngine(workspace);

        var result = await MoveAsync(engine, workspace, ["Twice"], "Helpers");

        var member = result.MovedMembers!.Single();
        Assert.That((member.MemberName, member.IsStatic, member.Route), Is.EqualTo(("Twice", false, MoveMemberRoute.InstanceCallSiteRewrite)));
        var entry = result.PendingLedgerEntries!.Single();
        Assert.That(entry.Status, Is.EqualTo(CallSiteStatus.DestinationNotCreatedYet), "The call site is blocked because its destination class does not exist yet");
        Assert.That(entry.SuggestedFix, Is.Not.Null.And.Contain("Caller.cs:5"), "The retry names the concrete callSiteFixups key");
    }

    [Test]
    public async Task InstanceMethod_ToNewClass_RetryWithNewFixupAppliesCleanlyAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    public int Twice(int v) => v * 2;", "}")),
            ("Caller.cs", Lines("namespace Example;", "", "public static class Caller", "{", "    public static int Run(Source s) => s.Twice(2);", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        // The suggested retry: one callSiteFixups entry keyed "FilePath:Line" with the value "new".
        var result = await MoveAsync(engine, workspace, ["Twice"], "Helpers", new Dictionary<string, string> { [$"{workspace.PathOf("Caller.cs")}:5"] = "new" });

        Assert.That(result.PendingLedgerEntries, Is.Null.Or.Empty, "The fixup resolves the only call site");
        Assert.That(TextOf(result, "Caller.cs"), Does.Contain("new Helpers().Twice(2)"));
        await AssertAppliesCleanlyAsync(workspace, validation, files.Append(("Helpers.cs", string.Empty)).ToArray(), result);
    }

    [Test]
    public void IsStatic_ClassifiesBySymbolForEveryMemberKind()
    {
        const string code = """
            using System;
            public class C
            {
                public const int K = 1;
                public static int S;
                public int I;
                public static void SM() { }
                public void IM() { }
                public int this[int i] => i;
                public static event Action? SE;
                public event Action? IE;
                public static C operator +(C a, C b) => a;
                public delegate void D();
                public enum E { A }
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(code);
        var compilation = CSharpCompilation.Create("t", [tree], [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), MetadataReference.CreateFromFile(typeof(Action).Assembly.Location)], new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var model = compilation.GetSemanticModel(tree);
        var members = tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Single().Members;

        bool IsStatic(Func<MemberDeclarationSyntax, bool> pick) => MoveMemberStaticness.IsStatic(members.Single(pick), model);
        bool Named(MemberDeclarationSyntax m, string name) => MoveMemberStaticness.Names(m).Contains(name);

        Assert.Multiple(() =>
        {
            Assert.That(IsStatic(m => Named(m, "K")), Is.True, "const has no static keyword but is static");
            Assert.That(IsStatic(m => Named(m, "S")), Is.True);
            Assert.That(IsStatic(m => Named(m, "I")), Is.False);
            Assert.That(IsStatic(m => Named(m, "SM")), Is.True);
            Assert.That(IsStatic(m => Named(m, "IM")), Is.False);
            Assert.That(IsStatic(m => m is IndexerDeclarationSyntax), Is.False, "An indexer is an instance member");
            Assert.That(IsStatic(m => Named(m, "SE")), Is.True, "A static event field");
            Assert.That(IsStatic(m => Named(m, "IE")), Is.False, "An instance event field");
            Assert.That(IsStatic(m => m is OperatorDeclarationSyntax), Is.True, "An operator has no receiver");
            Assert.That(IsStatic(m => m is DelegateDeclarationSyntax), Is.True, "A delegate type has no receiver");
            Assert.That(IsStatic(m => m is EnumDeclarationSyntax), Is.True, "A nested type has no receiver");
        });
    }

    private static int CountOf(string text, string part) => (text.Length - text.Replace(part, string.Empty).Length) / part.Length;

    [Test]
    public void Describe_ThreeStaticRowsOnOneRoute_NamesEachMemberOnceAndTheRouteOnce()
    {
        var text = MoveMemberStaticness.Describe(
        [
            new MovedMemberClassification("Alpha", true, MoveMemberRoute.StaticDirectRewrite),
            new MovedMemberClassification("Beta", true, MoveMemberRoute.StaticDirectRewrite),
            new MovedMemberClassification("Gamma", true, MoveMemberRoute.StaticDirectRewrite),
        ]);

        Assert.That(CountOf(text, "Alpha"), Is.EqualTo(1));
        Assert.That(CountOf(text, "Beta"), Is.EqualTo(1));
        Assert.That(CountOf(text, "Gamma"), Is.EqualTo(1));
        Assert.That(CountOf(text, "(StaticDirectRewrite)"), Is.EqualTo(1));
    }

    [Test]
    public void Describe_StaticAndInstanceRows_GiveOneClauseEach()
    {
        var text = MoveMemberStaticness.Describe(
        [
            new MovedMemberClassification("Helper", true, MoveMemberRoute.StaticDirectRewrite),
            new MovedMemberClassification("Worker", false, MoveMemberRoute.InstanceCallSiteRewrite),
        ]);

        Assert.That(CountOf(text, "static (StaticDirectRewrite)"), Is.EqualTo(1));
        Assert.That(CountOf(text, "instance (InstanceCallSiteRewrite)"), Is.EqualTo(1));
        Assert.That(CountOf(text, "Helper"), Is.EqualTo(1));
        Assert.That(CountOf(text, "Worker"), Is.EqualTo(1));
    }

    [Test]
    public void Describe_TwoRowsWidenedPrivateToInternal_GiveOneWideningClauseListingBoth()
    {
        var text = MoveMemberStaticness.Describe(
        [
            new MovedMemberClassification("First", true, MoveMemberRoute.StaticDirectRewrite, "private", "internal"),
            new MovedMemberClassification("Second", true, MoveMemberRoute.StaticDirectRewrite, "private", "internal"),
        ]);

        Assert.That(CountOf(text, "accessibility widened private -> internal"), Is.EqualTo(1));
        var clause = text[text.IndexOf("accessibility widened", StringComparison.Ordinal)..];
        Assert.That(clause, Does.Contain("First"));
        Assert.That(clause, Does.Contain("Second"));
    }

    [Test]
    public async Task PrivateStaticHelpersUsedByStayingCode_ToNewClass_AreWidenedToInternalAndReportedAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    private const string Prefix = \"p-\";", "    private static int Twice(int v) => v * 2;", "    private static string Tag(int v) => Prefix + Twice(v);", "    public int Run() => Twice(3) + Prefix.Length + Tag(1).Length;", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        var result = await MoveAsync(engine, workspace, ["Prefix", "Twice", "Tag"], "Helpers");

        Assert.That(result.MovedMembers!.Where(m => m.WidenedTo != null).Select(m => (m.MemberName, m.WidenedFrom, m.WidenedTo)), Is.EquivalentTo(new[]
        {
            ("Prefix", "private", "internal"),
            ("Twice", "private", "internal"),
            ("Tag", "private", "internal"),
        }), "Every moved member the staying Run still uses is widened and reported with its from and to accessibility");
        var helpers = TextOf(result, "Helpers.cs");
        Assert.That(helpers, Does.Contain("internal const string Prefix"));
        Assert.That(helpers, Does.Contain("internal static int Twice"));
        Assert.That(helpers, Does.Contain("internal static string Tag"));
        Assert.That(result.Notes!.Any(n => n.Contains("widened")), Is.True, "The classification Notes line mentions the widening");
        await AssertAppliesCleanlyAsync(workspace, validation, files.Append(("Helpers.cs", string.Empty)).ToArray(), result);
    }

    [Test]
    public async Task PrivateMovedMemberOnlyUsedByAnotherMovedMember_StaysPrivateAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    private static int Twice(int v) => v * 2;", "    private static int Quad(int v) => Twice(Twice(v));", "    public int Run() => Quad(1);", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        var result = await MoveAsync(engine, workspace, ["Twice", "Quad"], "Helpers");

        Assert.That(result.MovedMembers!.Where(m => m.WidenedTo != null).Select(m => m.MemberName), Is.EquivalentTo(new[] { "Quad" }), "Only the member the staying Run uses is widened");
        var helpers = TextOf(result, "Helpers.cs");
        Assert.That(helpers, Does.Contain("private static int Twice"), "A member used only by moved members keeps its declared accessibility");
        Assert.That(helpers, Does.Contain("internal static int Quad"));
        await AssertAppliesCleanlyAsync(workspace, validation, files.Append(("Helpers.cs", string.Empty)).ToArray(), result);
    }

    [Test]
    public async Task PrivateStaticHelper_ToExistingClass_IsWidenedToInternalAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    static int Twice(int v) => v * 2;", "    protected static int Thrice(int v) => v * 3;", "    public int Run() => Twice(3) + Thrice(1);", "}")),
            ("Helpers.cs", Lines("namespace Example;", "", "public static class Helpers", "{", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        var result = await MoveAsync(engine, workspace, ["Twice", "Thrice"], "Helpers");

        Assert.That(result.MovedMembers!.Select(m => (m.MemberName, m.WidenedFrom, m.WidenedTo)), Is.EquivalentTo(new[]
        {
            ("Twice", "private", "internal"),
            ("Thrice", "protected", "internal"),
        }), "An implicit-private and a protected member are both widened to internal");
        var helpers = TextOf(result, "Helpers.cs");
        Assert.That(helpers, Does.Contain("internal static int Twice"));
        Assert.That(helpers, Does.Contain("internal static int Thrice"));
        await AssertAppliesCleanlyAsync(workspace, validation, files, result);
    }

    [Test]
    public async Task PrivateStaticHelpersAndConst_WithTestCaseSourceNameof_MovedInOneBatch_CompileAfterWideningAsync()
    {
        // Mirrors the ArchitectureDocFreshnessTests repro: private static helpers plus a const, used by staying tests,
        // one of which names a moved helper in [TestCaseSource(nameof(...))].
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public sealed class TestCaseSourceAttribute : System.Attribute", "{", "    public TestCaseSourceAttribute(string name) { }", "    public TestCaseSourceAttribute(System.Type type, string name) { }", "}", "", "public class Source", "{", "    private const string UpdateEnvVar = \"UPDATE\";", "    private static string RegenerateHint() => \"set \" + UpdateEnvVar;", "    private static System.Collections.Generic.IEnumerable<string> FindModes() { yield return \"a\"; }", "    [TestCaseSource(nameof(FindModes))]", "    public void Check(string mode) { var hint = RegenerateHint(); }", "    public int Other() => UpdateEnvVar.Length;", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        var result = await MoveAsync(engine, workspace, ["UpdateEnvVar", "RegenerateHint", "FindModes"], "GeneratedDocFile");

        Assert.That(result.MovedMembers!.Select(m => (m.MemberName, m.WidenedTo)), Is.EquivalentTo(new[]
        {
            ("UpdateEnvVar", "internal"),
            ("RegenerateHint", "internal"),
            ("FindModes", "internal"),
        }));
        Assert.That(TextOf(result, "Source.cs"), Does.Contain("[TestCaseSource(typeof(Example.GeneratedDocFile), nameof(Example.GeneratedDocFile.FindModes))]"));
        await AssertAppliesCleanlyAsync(workspace, validation, files.Append(("GeneratedDocFile.cs", string.Empty)).ToArray(), result);
    }

    private static Task<MoveMemberResult> MoveWithStaticTargetAsync(MemberMoveEngine engine, InMemoryWorkspace workspace, string[] memberNames, string targetClassName, bool createStaticTarget)
        => engine.MoveMemberAsync(workspace.PathOf("Source.cs"), "Source", memberNames, targetClassName, workspace.PathOf(targetClassName + ".cs"), CancellationToken.None, createStaticTarget: createStaticTarget);

    [Test]
    public async Task CreateStaticTarget_StatelessInstanceMethodAndStaticHelper_EmitStaticClassConvertAndRewriteCallersAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    public int Twice(int v) => v * 2;", "    internal static int Helper(int v) => v + 1;", "    public int Run() => Twice(3) + Helper(1);", "}")),
            ("Caller.cs", Lines("namespace Example;", "", "public static class Caller", "{", "    public static int Run(Source s) => s.Twice(2) + Source.Helper(1);", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        var result = await MoveWithStaticTargetAsync(engine, workspace, ["Twice", "Helper"], "Helpers", createStaticTarget: true);

        Assert.That(result.MovedMembers!.Select(m => (m.MemberName, m.IsStatic, m.Route)), Is.EquivalentTo(new[]
        {
            ("Twice", false, MoveMemberRoute.StaticTargetConversion),
            ("Helper", true, MoveMemberRoute.StaticDirectRewrite),
        }));
        Assert.That(result.PendingLedgerEntries, Is.Null.Or.Empty, "Every caller is rewritten, none is left unresolved");
        var helpers = TextOf(result, "Helpers.cs");
        Assert.That(helpers, Does.Contain("public static class Helpers"));
        Assert.That(helpers, Does.Contain("public static int Twice"), "The instance member gets the static modifier");
        Assert.That(TextOf(result, "Caller.cs"), Does.Contain("Helpers.Twice(2)").And.Contain("Helpers.Helper(1)"));
        Assert.That(TextOf(result, "Source.cs"), Does.Contain("Helpers.Twice(3)"));
        await AssertAppliesCleanlyAsync(workspace, validation, files.Append(("Helpers.cs", string.Empty)).ToArray(), result);
    }

    [Test]
    public async Task CreateStaticTarget_InstanceMemberUsingInstanceState_IsRefusedWithRowsAndTheNamedRetryWorksAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    private int _n;", "    public int Add(int v) => _n + v;", "    public int Twice(int v) => v * 2;", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        var error = await Assert.ThrowsAsync<TargetIneligibleException>(async () => await MoveWithStaticTargetAsync(engine, workspace, ["Add", "Twice"], "Helpers", createStaticTarget: true));

        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(error.AttachedDetail.OfType<MovedMemberClassification>().Select(m => (m.MemberName, m.IsStatic)), Is.EquivalentTo(new[] { ("Add", false), ("Twice", false) }), "The refusal carries the per-member classification");
        Assert.That(error.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>().Where(r => r.Set.ContainsKey("memberNames")).Select(r => r.Set["memberNames"]), Is.EqualTo(new[] { "[\"Twice\"]" }), "The retry lists the members that use no instance state");
        AssertNothingWritten(workspace, files);

        // The retry the refusal names: the same call without the member that uses instance state.
        var retry = await MoveWithStaticTargetAsync(engine, workspace, ["Twice"], "Helpers", createStaticTarget: true);
        Assert.That(retry.MovedMembers!.Single().Route, Is.EqualTo(MoveMemberRoute.StaticTargetConversion));
        await AssertAppliesCleanlyAsync(workspace, validation, files.Append(("Helpers.cs", string.Empty)).ToArray(), retry);
    }

    [Test]
    public async Task CreateStaticTarget_WithAnExistingTargetClass_IsRefusedAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    internal static int Twice(int v) => v * 2;", "}")),
            ("Helpers.cs", Lines("namespace Example;", "", "public class Helpers", "{", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, _) = CreateEngine(workspace);

        var error = await Assert.ThrowsAsync<TargetIneligibleException>(async () => await MoveWithStaticTargetAsync(engine, workspace, ["Twice"], "Helpers", createStaticTarget: true));

        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(error.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>().Single().Remove, Is.EqualTo(new[] { "createStaticTarget" }));
        AssertNothingWritten(workspace, files);
    }

    [Test]
    public async Task DestinationNotCreatedYetRow_NamesCreateStaticTarget_AndReplayingThatCallSucceedsAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    public int Twice(int v) => v * 2;", "}")),
            ("Caller.cs", Lines("namespace Example;", "", "public static class Caller", "{", "    public static int Run(Source s) => s.Twice(2);", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        var refused = await MoveWithStaticTargetAsync(engine, workspace, ["Twice"], "Fresh", createStaticTarget: false);
        var row = refused.PendingLedgerEntries!.Single();
        Assert.That(row.Status, Is.EqualTo(CallSiteStatus.DestinationNotCreatedYet));
        // The call text comes from ToolCallHint, whose parameter list depends on the tool catalog loaded in this process, so only the tool name is asserted here; the replay below is the behavioural check.
        Assert.That(row.SuggestedFix, Does.Contain("MoveMember"), "The row names the MoveMember retry");

        // The named retry: the same call with createStaticTarget true.
        var replay = await MoveWithStaticTargetAsync(engine, workspace, ["Twice"], "Fresh", createStaticTarget: true);
        Assert.That(replay.PendingLedgerEntries, Is.Null.Or.Empty);
        Assert.That(replay.MovedMembers!.Single().Route, Is.EqualTo(MoveMemberRoute.StaticTargetConversion));
        await AssertAppliesCleanlyAsync(workspace, validation, files.Append(("Fresh.cs", string.Empty)).ToArray(), replay);
    }

    [Test]
    public async Task PrivateInstanceMethodUsedByStayingCode_ToExistingStaticClass_IsMadeStaticAndWidenedAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    private int Twice(int v) => v * 2;", "    public int Run() => Twice(3);", "}")),
            ("Helpers.cs", Lines("namespace Example;", "", "public static class Helpers", "{", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        var result = await MoveAsync(engine, workspace, ["Twice"], "Helpers");

        Assert.That(result.MovedMembers!.Single(), Is.EqualTo(new MovedMemberClassification("Twice", false, MoveMemberRoute.StaticTargetConversion, "private", "internal")));
        Assert.That(TextOf(result, "Helpers.cs"), Does.Contain("internal static int Twice"));
        await AssertAppliesCleanlyAsync(workspace, validation, files, result);
    }

    [Test]
    public async Task PrivateInstanceMethodUsedByStayingCode_ToExistingInstanceClass_IsWidenedToInternalAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    private readonly Target _target = new Target();", "    private int Twice(int v) => v * 2;", "    public int Run() => Twice(3);", "}")),
            ("Target.cs", Lines("namespace Example;", "", "public class Target", "{", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        var result = await MoveAsync(engine, workspace, ["Twice"], "Target");

        Assert.That(result.MovedMembers!.Single().WidenedTo, Is.EqualTo("internal"));
        Assert.That(TextOf(result, "Target.cs"), Does.Contain("internal int Twice"));
        await AssertAppliesCleanlyAsync(workspace, validation, files, result);
    }

    [Test]
    public async Task MultiVariableConstField_UsedOutsideByTheSecondVariable_IsRequalifiedAndWidenedForEveryVariableAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    private const string A = \"a\", B = \"b\";", "    public string Run() => A + B;", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        var result = await MoveAsync(engine, workspace, ["A", "B"], "Helpers");

        Assert.That(result.MovedMembers!.Select(m => (m.MemberName, m.WidenedTo)), Is.EquivalentTo(new[] { ("A", "internal"), ("B", "internal") }));
        Assert.That(TextOf(result, "Source.cs"), Does.Contain("Helpers.A + Helpers.B"), "Every declarator's references are requalified");
        await AssertAppliesCleanlyAsync(workspace, validation, files.Append(("Helpers.cs", string.Empty)).ToArray(), result);
    }

    [Test]
    public async Task StaticCompanionUsedByStayingMember_IsRefusedWithTheFullRetryListAndTheReplayWorksAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    private const string Env = \"X\";", "    public static string Root() => Env + \"r\";", "    public string Run() => Env;", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, validation) = CreateEngine(workspace);

        var error = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await MoveAsync(engine, workspace, ["Root"], "Helpers"));

        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        var retry = error.StructuredDetail!.OfType<MoveMemberCompanionRetry>().Single();
        Assert.That(retry.MemberNames, Is.EqualTo(new[] { "Root", "Env" }), "The suggested list is the requested member plus its companion");
        Assert.That(error.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>().Single().Set["memberNames"], Is.EqualTo("[\"Root\",\"Env\"]"), "The retry fact carries the same list");
        AssertNothingWritten(workspace, files);

        // The retry the refusal names: the same call with exactly that list. The staying user is requalified and the companion widened.
        var result = await MoveAsync(engine, workspace, retry.MemberNames.ToArray(), "Helpers");
        Assert.That(result.MovedMembers!.Where(m => m.WidenedTo != null).Select(m => (m.MemberName, m.WidenedTo)), Is.EquivalentTo(new[] { ("Env", "internal") }));
        Assert.That(TextOf(result, "Source.cs"), Does.Contain("Helpers.Env"));
        await AssertAppliesCleanlyAsync(workspace, validation, files.Append(("Helpers.cs", string.Empty)).ToArray(), result);
    }

    [Test]
    public async Task InstanceCompanionUsedByStayingMember_IsRefusedWithoutARetryListAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    private int _n;", "    public int Add(int v) => _n + v;", "    public int Get() => _n;", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var (engine, _) = CreateEngine(workspace);

        var error = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await MoveAsync(engine, workspace, ["Add"], "Helpers"));

        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(error.StructuredDetail ?? [], Has.None.InstanceOf<MoveMemberCompanionRetry>(), "No retry list is offered: the staying member would lose its field");
        Assert.That(error.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>(), Is.Empty, "No retry call is offered either");
        AssertNothingWritten(workspace, files);
    }
}
