using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.CopyAndObsolete;
using RoslynSentinel.Engines.Basic.NamespaceEdit;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Tests for <see cref="ChangeNamespaceEngine"/> (plan Step 31, rows T31.1-T31.16): one row per reference form of the namespace change's motivation list,
/// the hazards found in planning (dangling usings, shadowing, partial types, multi-namespace files, overlapping edits) and the refusals. In-memory only:
/// the paths sit under the scratch root but nothing is written there. Applying a plan means writing each changed file's new text into the committed
/// solution and compiling the project.
/// </summary>
[TestFixture]
[Category("ChangeNamespaceEngine")]
public class ChangeNamespaceEngineTests
{
    private static readonly string ProjectDirectory = Path.Combine(ScratchRoot.Resolve(), "ChangeNamespaceEngineTests", "Demo");

    private const string FooRelative = "Models/Foo.cs";

    private static readonly string FooSource = Lf("namespace Demo.Models;", "", "public class Foo { public static int Make() => 1; }");

    // A project-relative path written with '/' becomes an absolute path with the platform's separators.
    private static string Abs(string relativePath) => Path.Combine(ProjectDirectory, Path.Combine(relativePath.Split('/')));

    // The tests spell file text with LF endings, so the expectations do not depend on this file's own line endings.
    private static string Lf(params string[] lines) => string.Join("\n", lines) + "\n";

    private static Solution CreateSolution(params (string Relative, string Content)[] files)
    {
        var documents = files
            .Select(file => (name: Path.GetFileName(file.Relative), content: file.Content, filePath: Abs(file.Relative)))
            .ToArray();
        return TestSolutionBuilder.CreateSolutionWithProject("Demo", Path.Combine(ProjectDirectory, "Demo.csproj"), documents);
    }

    private static NamespaceMove Move(string relative, string oldNamespace, string newNamespace)
        => new(new FilePathWrapper(Abs(relative)), oldNamespace, newNamespace);

    private static Task<CallerRewriteResult> PlanAsync(Solution solution, params NamespaceMove[] moves)
        => ChangeNamespaceEngine.PlanAsync(new ChangeNamespaceRequest(moves), solution, CancellationToken.None);

    private static string NewTextOf(CallerRewriteResult result, string relative)
        => result.Files.Single(file => file.FilePath == Abs(relative)).NewText;

    // The mode the plan applied to one changed caller file.
    private static CallerRewriteMode ModeOf(CallerRewriteResult result, string relative)
        => result.Files.Single(file => file.FilePath == Abs(relative)).Mode;

    // Only these files are changed by the plan; every other document keeps its committed bytes.
    private static void AssertOnlyFiles(CallerRewriteResult result, params string[] relatives)
        => Assert.That(result.Files.Select(file => file.FilePath.Absolute), Is.EquivalentTo(relatives.Select(Abs)).IgnoreCase);

    private static async Task<EditRefusedException> AssertRefused(Func<Task<CallerRewriteResult>> plan, string errorCode)
    {
        var refusal = await Assert.ThrowsAsync<EditRefusedException>(async () => await plan());
        Assert.That(refusal!.ErrorCode, Is.EqualTo(errorCode));
        return refusal;
    }

    // Writes every changed file into the committed solution and returns the error diagnostics of the project.
    private static async Task<string[]> CompileErrorsAfterAsync(Solution committed, CallerRewriteResult result)
    {
        var applied = committed;
        foreach (var file in result.Files)
        {
            applied = applied.WithDocumentText(committed.GetDocumentIdsWithFilePath(file.FilePath.Absolute).Single(), SourceText.From(file.NewText));
        }

        var compilation = await applied.Projects.Single().GetCompilationAsync();
        return compilation!.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Select(diagnostic => diagnostic.ToString()).ToArray();
    }

    // The doc-comment crefs of one file that bind to nothing once the plan is applied (a cref that no longer binds is only a CS1574 warning, so the error list misses it).
    private static async Task<string[]> UnboundCrefsAfterAsync(Solution committed, CallerRewriteResult result, string relative)
    {
        var applied = committed;
        foreach (var file in result.Files)
        {
            applied = applied.WithDocumentText(committed.GetDocumentIdsWithFilePath(file.FilePath.Absolute).Single(), SourceText.From(file.NewText));
        }

        var document = applied.GetDocument(committed.GetDocumentIdsWithFilePath(Abs(relative)).Single())!;
        var root = await document.GetSyntaxRootAsync();
        var model = await document.GetSemanticModelAsync();
        var crefs = root!.DescendantNodes(descendIntoTrivia: true).OfType<Microsoft.CodeAnalysis.CSharp.Syntax.CrefSyntax>().ToList();
        Assert.That(crefs, Is.Not.Empty, "The fixture file was expected to hold a cref (documentation parsing is off otherwise).");
        return crefs.Where(cref => model!.GetSymbolInfo(cref).Symbol is null).Select(cref => cref.ToString()).ToArray();
    }

    [Test]
    public async Task Change_UsingForm_AddsTheNewUsingAndRemovesTheOldOneWhenUnused()
    {
        var caller = ("Consumers/User.cs", Lf("using System;", "using Demo.Models;", "", "namespace Demo.Consumers;", "", "public class User { public Foo F = new Foo(); }"));
        var solution = CreateSolution((FooRelative, FooSource), caller);

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(NewTextOf(result, "Consumers/User.cs"), Does.Contain("using Demo.Other;").And.Not.Contain("using Demo.Models;"));
        AssertOnlyFiles(result, FooRelative, "Consumers/User.cs");
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    [Test]
    public async Task Change_CallerAlreadyInTheNewNamespace_GetsNoSelfUsing()
    {
        var caller = ("Consumers/User.cs", Lf("using Demo.Models;", "", "namespace Demo.Other;", "", "public class User { public Foo F = new Foo(); }"));
        var solution = CreateSolution((FooRelative, FooSource), caller);

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(NewTextOf(result, "Consumers/User.cs"), Does.Not.Contain("using Demo.Other;").And.Not.Contain("using Demo.Models;"));
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    [Test]
    public async Task Change_FullyQualifiedForm_IsRewritten()
    {
        var caller = ("Consumers/User.cs", Lf("namespace Demo.Consumers;", "", "public class User { public Demo.Models.Foo F = new Demo.Models.Foo(); }"));
        var solution = CreateSolution((FooRelative, FooSource), caller);

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(NewTextOf(result, "Consumers/User.cs"), Does.Contain("Demo.Other.Foo").And.Not.Contain("Demo.Models.Foo"));
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    [Test]
    public async Task Change_PartiallyQualifiedForm_IsRewritten()
    {
        var caller = ("Consumers/User.cs", Lf("namespace Demo.Consumers;", "", "public class User { public Models.Foo F; }"));
        var solution = CreateSolution((FooRelative, FooSource), caller);

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(NewTextOf(result, "Consumers/User.cs"), Does.Contain("Other.Foo").And.Not.Contain("Models.Foo"));
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    [Test]
    public async Task Change_GlobalQualifiedForm_IsRewritten()
    {
        var caller = ("Consumers/User.cs", Lf("namespace Demo.Consumers;", "", "public class User { public global::Demo.Models.Foo F; }"));
        var solution = CreateSolution((FooRelative, FooSource), caller);

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(NewTextOf(result, "Consumers/User.cs"), Does.Contain("global::Demo.Other.Foo"));
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    [Test]
    public async Task Change_AliasDirectiveForm_IsWrittenOut()
    {
        var caller = ("Consumers/User.cs", Lf("using F = Demo.Models.Foo;", "", "namespace Demo.Consumers;", "", "public class User { public F Field; }"));
        var solution = CreateSolution((FooRelative, FooSource), caller);

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(NewTextOf(result, "Consumers/User.cs"), Does.Contain("using F = Demo.Other.Foo;"));
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    [Test]
    public async Task Change_CrefForm_FullyQualifiedCrefIsRewritten()
    {
        var caller = ("Consumers/User.cs", Lf(
            "using Demo.Models;",
            "",
            "namespace Demo.Consumers;",
            "",
            "/// <summary>See <see cref=\"Demo.Models.Foo\"/>.</summary>",
            "public class User { public Foo F; }"));
        var solution = CreateSolution((FooRelative, FooSource), caller);

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(NewTextOf(result, "Consumers/User.cs"), Does.Contain("cref=\"Demo.Other.Foo\""));
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    // Foo's own doc comment names the moved set member Bar through the partial qualification 'Sub.Bar' (Sub resolves from Demo.Models, not from Demo.Other):
    // the plan is not refused for it, the qualifier is rewritten and the cref still binds to Bar afterwards.
    [Test]
    public async Task Change_CrefPartiallyQualifiedToASetMember_IsNotRefused_AndStillBinds()
    {
        var foo = (FooRelative, Lf(
            "namespace Demo.Models;",
            "",
            "/// <summary>See <see cref=\"Sub.Bar\"/>.</summary>",
            "public class Foo { }"));
        var bar = ("Models/Sub/Bar.cs", Lf("namespace Demo.Models.Sub;", "", "public class Bar { }"));
        var solution = CreateSolution(foo, bar);

        var result = await PlanAsync(solution,
            Move(FooRelative, "Demo.Models", "Demo.Other"),
            Move("Models/Sub/Bar.cs", "Demo.Models.Sub", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(NewTextOf(result, FooRelative), Does.Contain("namespace Demo.Other;").And.Contain("cref=\"Demo.Other.Bar\"").And.Not.Contain("Sub.Bar"));
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
        Assert.That(await UnboundCrefsAfterAsync(solution, result, FooRelative), Is.Empty);
    }

    [Test]
    public async Task Change_NameofAndTypeofForms_KeepTheSimpleNameAndGetTheNewUsing()
    {
        var caller = ("Consumers/User.cs", Lf(
            "using Demo.Models;",
            "",
            "namespace Demo.Consumers;",
            "",
            "public class User { public System.Type T = typeof(Foo); public string N = nameof(Foo); }"));
        var solution = CreateSolution((FooRelative, FooSource), caller);

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(NewTextOf(result, "Consumers/User.cs"), Does.Contain("using Demo.Other;").And.Contain("typeof(Foo)").And.Contain("nameof(Foo)"));
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    [Test]
    public async Task Change_AttributeBaseListAndGenericArgumentForms_GetTheNewUsing()
    {
        var shapes = ("Consumers/Shapes.cs", Lf(
            "namespace Demo.Consumers;",
            "",
            "public class Base<T> { }",
            "",
            "public class MarkerAttribute : System.Attribute { public MarkerAttribute(System.Type type) { } }"));
        var caller = ("Consumers/User.cs", Lf(
            "using Demo.Models;",
            "",
            "namespace Demo.Consumers;",
            "",
            "[Marker(typeof(Foo))]",
            "public class User : Base<Foo> { }"));
        var solution = CreateSolution((FooRelative, FooSource), shapes, caller);

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(NewTextOf(result, "Consumers/User.cs"), Does.Contain("using Demo.Other;").And.Not.Contain("using Demo.Models;"));
        AssertOnlyFiles(result, FooRelative, "Consumers/User.cs");
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    [Test]
    public async Task Change_GlobalUsingOfTheOldNamespace_NoDanglingUsing_AndCompiles()
    {
        var helper = ("Models/Helper.cs", Lf("namespace Demo.Models;", "", "public class Helper { }"));
        var globals = ("Consumers/Globals.cs", Lf("global using Demo.Models;"));
        var caller = ("Consumers/User.cs", Lf("namespace Demo.Consumers;", "", "public class User { public Foo F = new Foo(); }"));
        var solution = CreateSolution((FooRelative, FooSource), helper, globals, caller);

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(result.DanglingUsings ?? Enumerable.Empty<DanglingUsing>(), Is.Empty, "Demo.Models still holds Helper, so the global using still resolves.");
        Assert.That(ModeOf(result, "Consumers/User.cs"), Is.EqualTo(CallerRewriteMode.Using), "The old types are gone, so a using of the new namespace is safe beside the global using.");
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    // Moved mode: a global using of the old namespace explains the missing 'using Old;', so the caller gets 'using New;' instead of qualification and the global using stays.
    [Test]
    public async Task Change_GlobalUsingOfTheOldNamespace_CallerGetsTheNewUsing_NotQualification_GlobalUsingUntouched()
    {
        var helper = ("Models/Helper.cs", Lf("namespace Demo.Models;", "", "public class Helper { }"));
        var globals = ("Consumers/Globals.cs", Lf("global using Demo.Models;"));
        var caller = ("Consumers/User.cs", Lf("namespace Demo.Consumers;", "", "public class User { public Foo F = new Foo(); public Helper H = new Helper(); }"));
        var solution = CreateSolution((FooRelative, FooSource), helper, globals, caller);

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(ModeOf(result, "Consumers/User.cs"), Is.EqualTo(CallerRewriteMode.Using));
        Assert.That(NewTextOf(result, "Consumers/User.cs"), Does.Contain("using Demo.Other;").And.Not.Contain("Demo.Other.Foo"));
        AssertOnlyFiles(result, FooRelative, "Consumers/User.cs");
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    // Moved mode: other types of the old namespace are still used, so 'using Old;' stays and 'using New;' is added beside it (the old types are gone, so no CS0104).
    [Test]
    public async Task Change_CallerAlsoUsesAnotherTypeOfTheOldNamespace_KeepsBothUsings_NoQualification()
    {
        var helper = ("Models/Helper.cs", Lf("namespace Demo.Models;", "", "public class Helper { }"));
        var caller = ("Consumers/User.cs", Lf("using Demo.Models;", "", "namespace Demo.Consumers;", "", "public class User { public Foo F = new Foo(); public Helper H = new Helper(); }"));
        var solution = CreateSolution((FooRelative, FooSource), helper, caller);

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(ModeOf(result, "Consumers/User.cs"), Is.EqualTo(CallerRewriteMode.Using));
        Assert.That(NewTextOf(result, "Consumers/User.cs"), Does.Contain("using Demo.Models;").And.Contain("using Demo.Other;").And.Not.Contain("Demo.Other.Foo"));
        AssertOnlyFiles(result, FooRelative, "Consumers/User.cs");
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    // Moved mode still qualifies when a used type shares its name with a different type of the new namespace (the added using would make it ambiguous).
    [Test]
    public async Task Change_SimpleNameConflictInTheNewNamespace_StillQualifies()
    {
        var keep = ("Models/Keep.cs", Lf("namespace Demo.Models;", "", "public class Keep { }"));
        var lib = ("Lib/Helper.cs", Lf("namespace Demo.Lib;", "", "public class Helper { }"));
        var clash = ("Other/Helper.cs", Lf("namespace Demo.Other;", "", "public class Helper { }"));
        var caller = ("Consumers/User.cs", Lf("using Demo.Lib;", "using Demo.Models;", "", "namespace Demo.Consumers;", "", "public class User { public Foo F = new Foo(); public Helper H = new Helper(); }"));
        var solution = CreateSolution((FooRelative, FooSource), keep, lib, clash, caller);

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(ModeOf(result, "Consumers/User.cs"), Is.EqualTo(CallerRewriteMode.Qualify));
        Assert.That(NewTextOf(result, "Consumers/User.cs"), Does.Contain("public Demo.Other.Foo F = new Demo.Other.Foo();").And.Not.Contain("using Demo.Other;"));
        Assert.That(result.Notes, Has.Some.Contain("'Helper'").And.Contain("ambiguous"));
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    // Moved mode still qualifies when the old using appears in two scopes: which one binds the simple name is not decided here.
    [Test]
    public async Task Change_OldUsingInTwoScopes_StillQualifies()
    {
        var keep = ("Models/Keep.cs", Lf("namespace Demo.Models;", "", "public class Keep { }"));
        var caller = ("Consumers/User.cs", Lf("using Demo.Models;", "", "namespace Demo.Consumers", "{", "    using Demo.Models;", "", "    public class User { public Foo F = new Foo(); }", "}"));
        var solution = CreateSolution((FooRelative, FooSource), keep, caller);

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(ModeOf(result, "Consumers/User.cs"), Is.EqualTo(CallerRewriteMode.Qualify));
        Assert.That(NewTextOf(result, "Consumers/User.cs"), Does.Contain("public Demo.Other.Foo F = new Demo.Other.Foo();").And.Not.Contain("using Demo.Other;"));
        Assert.That(result.Notes, Has.Some.Contain("more than one scope"));
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    [Test]
    public async Task Change_PartialTypeInThreeFiles_AllPartsInSet_Works()
    {
        var part1 = ("Models/Big1.cs", Lf("namespace Demo.Models;", "", "public partial class Big { public int A; }"));
        var part2 = ("Models/Big2.cs", Lf("namespace Demo.Models;", "", "public partial class Big { public int B; }"));
        var part3 = ("Models/Big3.cs", Lf("namespace Demo.Models;", "", "public partial class Big { public int C; }"));
        var solution = CreateSolution(part1, part2, part3);

        var result = await PlanAsync(solution,
            Move("Models/Big1.cs", "Demo.Models", "Demo.Other"),
            Move("Models/Big2.cs", "Demo.Models", "Demo.Other"),
            Move("Models/Big3.cs", "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    [Test]
    public async Task Change_PartialTypeInThreeFiles_PartOutsideSet_Refuses()
    {
        var part1 = ("Models/Big1.cs", Lf("namespace Demo.Models;", "", "public partial class Big { public int A; }"));
        var part2 = ("Models/Big2.cs", Lf("namespace Demo.Models;", "", "public partial class Big { public int B; }"));
        var part3 = ("Models/Big3.cs", Lf("namespace Demo.Models;", "", "public partial class Big { public int C; }"));
        var solution = CreateSolution(part1, part2, part3);

        await AssertRefused(() => PlanAsync(solution,
            Move("Models/Big1.cs", "Demo.Models", "Demo.Other"),
            Move("Models/Big2.cs", "Demo.Models", "Demo.Other")), FailureCode.TargetIneligible);
    }

    [Test]
    public async Task Change_CallerInsideOldNamespace_GetsTheUsing_NotQualification()
    {
        var uses = ("Models/Uses.cs", Lf("namespace Demo.Models;", "", "public class Uses { public Foo F = new Foo(); }"));
        var solution = CreateSolution((FooRelative, FooSource), uses);

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(NewTextOf(result, "Models/Uses.cs"), Does.Contain("using Demo.Other;").And.Not.Contain("Demo.Other.Foo"));
        AssertOnlyFiles(result, FooRelative, "Models/Uses.cs");
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    [Test]
    public async Task Change_SetMembersReferenceEachOther_NoUsingBetweenThem()
    {
        var foo = ("Models/Foo.cs", Lf("namespace Demo.Models;", "", "public class Foo { public Bar B; }"));
        var bar = ("Models/Bar.cs", Lf("namespace Demo.Models;", "", "public class Bar { public Foo F; }"));
        var solution = CreateSolution(foo, bar);

        var result = await PlanAsync(solution,
            Move("Models/Foo.cs", "Demo.Models", "Demo.Other"),
            Move("Models/Bar.cs", "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(NewTextOf(result, "Models/Foo.cs"), Does.Not.Contain("using Demo.Other;"));
        Assert.That(NewTextOf(result, "Models/Bar.cs"), Does.Not.Contain("using Demo.Other;"));
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    [Test]
    public async Task Change_OldNamespaceEmptied_DanglingUsingIsRemoved()
    {
        // The dangling-using sweep only reports a using that nothing else touched: a file that uses a moved type has its 'using Old;' replaced by the caller pass,
        // so it never dangles (see the next test). The directive that dangles belongs to a file that uses no moved type at all and sits outside the reference sites.
        var unused = ("Consumers/Unused.cs", Lf("using Demo.Models;", "", "namespace Demo.Consumers;", "", "public class Unused { }"));
        var solution = CreateSolution((FooRelative, FooSource), unused);

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(result.DanglingUsings, Has.Some.Property(nameof(DanglingUsing.Resolution)).EqualTo(DanglingUsingResolution.Removed));
        Assert.That(NewTextOf(result, "Consumers/Unused.cs"), Does.Not.Contain("using Demo.Models;"));
        AssertOnlyFiles(result, FooRelative, "Consumers/Unused.cs");
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    [Test]
    public async Task Change_OldNamespaceEmptied_UsingOfAFileThatUsesAMovedTypeIsSwitchedNotReportedDangling()
    {
        var caller = ("Consumers/User.cs", Lf("using Demo.Models;", "", "namespace Demo.Consumers;", "", "public class User { public Foo F = new Foo(); }"));
        var solution = CreateSolution((FooRelative, FooSource), caller);

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(result.DanglingUsings ?? Enumerable.Empty<DanglingUsing>(), Is.Empty, "The caller pass already replaced 'using Demo.Models;', so nothing is left to dangle.");
        Assert.That(NewTextOf(result, "Consumers/User.cs"), Does.Contain("using Demo.Other;").And.Not.Contain("using Demo.Models;"));
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    [Test]
    public async Task Change_NameShadowing_FactReported()
    {
        // A type Demo.Other sits where the new namespace Demo.Other would also be declared: the namespace segment would shadow it.
        var shadow = ("Shadow/Other.cs", Lf("namespace Demo;", "", "public class Other { }"));
        var solution = CreateSolution((FooRelative, FooSource), shadow);

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(result.Notes, Has.Some.StartWith("Name shadowing:"));
    }

    [Test]
    public async Task PlanAsync_SeveralTargets_ReportsShadowingForEachTarget()
    {
        // Two files go to two namespaces; each namespace also has a same-named type in Demo, so each target shadows one.
        var bar = ("Models/Bar.cs", Lf("namespace Demo.Models;", "", "public class Bar { }"));
        var other = ("Shadow/Other.cs", Lf("namespace Demo;", "", "public class Other { }"));
        var another = ("Shadow/Another.cs", Lf("namespace Demo;", "", "public class Another { }"));
        var solution = CreateSolution((FooRelative, FooSource), bar, other, another);
        var request = new ChangeNamespaceRequest([Move(FooRelative, "Demo.Models", "Demo.Other"), Move("Models/Bar.cs", "Demo.Models", "Demo.Another")]) { AllowSeveralTargets = true };

        var result = await ChangeNamespaceEngine.PlanAsync(request, solution, CancellationToken.None);

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(result.Notes, Has.Some.StartWith("Name shadowing: 'Demo.Other'"));
        Assert.That(result.Notes, Has.Some.StartWith("Name shadowing: 'Demo.Another'"));
    }

    [Test]
    public async Task PlanAsync_SeveralTargets_WithoutAllowSeveralTargets_RefusesAsync()
    {
        var bar = ("Models/Bar.cs", Lf("namespace Demo.Models;", "", "public class Bar { }"));
        var solution = CreateSolution((FooRelative, FooSource), bar);

        await AssertRefused(() => PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.One"), Move("Models/Bar.cs", "Demo.Models", "Demo.Two")), FailureCode.InvalidArgument);
    }

    [Test]
    public async Task PlanAsync_SeveralTargets_ShadowingExcludesTypesDeclaredInOtherGroupsFilesAsync()
    {
        // Foo moves to Demo.Another while Shadow/Another.cs (a type Demo.Another) moves to Demo.Other. The type that would clash with the segment 'Another'
        // leaves Demo with the change, so no group's target shadows it: the type of another group's file is excluded too.
        var another = ("Shadow/Another.cs", Lf("namespace Demo;", "", "public class Another { }"));
        var solution = CreateSolution((FooRelative, FooSource), another);
        var request = new ChangeNamespaceRequest([Move(FooRelative, "Demo.Models", "Demo.Another"), Move("Shadow/Another.cs", "Demo", "Demo.Other")]) { AllowSeveralTargets = true };

        var result = await ChangeNamespaceEngine.PlanAsync(request, solution, CancellationToken.None);

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(result.Notes, Has.None.StartWith("Name shadowing:"));
    }

    [Test]
    public async Task Change_FolderMatchFolder_FilesExpectingDifferentNamespaces_PlannedAsSeveralTargetsAsync()
    {
        // Flipped contract: a matchFolder set whose files expect different namespaces used to be refused (InvalidArgument); it now plans each file to its own namespace.
        var foo = ("Area/Foo.cs", Lf("namespace Demo.Old;", "", "public class Foo { }"));
        var bar = ("Area/Sub/Bar.cs", Lf("namespace Demo.Old;", "", "public class Bar { }"));
        var solution = CreateSolution(foo, bar);

        var result = await ChangeNamespaceEngine.PlanAsync(new FilePathWrapper(Abs("Area")), newNamespace: null, matchFolder: true, solution, CancellationToken.None);

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(NewTextOf(result, "Area/Foo.cs"), Does.Contain("namespace Demo.Area;"));
        Assert.That(NewTextOf(result, "Area/Sub/Bar.cs"), Does.Contain("namespace Demo.Area.Sub;"));
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    [Test]
    public async Task PlanAsync_Mappings_OverThreeFiles_GiveThreeNamespacesInOnePlanAsync()
    {
        var one = ("Models/One.cs", Lf("namespace Demo.Models;", "", "public class One { }"));
        var two = ("Models/Two.cs", Lf("namespace Demo.Models;", "", "public class Two { public One O; }"));
        var three = ("Models/Three.cs", Lf("namespace Demo.Models;", "", "public class Three { public Two T; }"));
        var solution = CreateSolution(one, two, three);

        var result = await ChangeNamespaceEngine.PlanAsync(
            [(new FilePathWrapper(Abs("Models/One.cs")), "Demo.A"), (new FilePathWrapper(Abs("Models/Two.cs")), "Demo.B"), (new FilePathWrapper(Abs("Models/Three.cs")), "Demo.C")],
            solution, CancellationToken.None);

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(NewTextOf(result, "Models/One.cs"), Does.Contain("namespace Demo.A;"));
        Assert.That(NewTextOf(result, "Models/Two.cs"), Does.Contain("namespace Demo.B;"));
        Assert.That(NewTextOf(result, "Models/Three.cs"), Does.Contain("namespace Demo.C;"));
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    [Test]
    public async Task PlanAsync_Mappings_FileAndFolderHoldingIt_RefusesAsync()
    {
        var one = ("Models/One.cs", Lf("namespace Demo.Models;", "", "public class One { }"));
        var solution = CreateSolution(one);

        await AssertRefused(() => ChangeNamespaceEngine.PlanAsync(
            [(new FilePathWrapper(Abs("Models")), "Demo.A"), (new FilePathWrapper(Abs("Models/One.cs")), "Demo.B")],
            solution, CancellationToken.None), FailureCode.InvalidArgument);
    }

    [Test]
    public async Task Change_MultiNamespaceFile_Refuses()
    {
        var two = ("Models/Two.cs", Lf("namespace Demo.A", "{", "    public class X { }", "}", "namespace Demo.B", "{", "    public class Y { }", "}"));
        var solution = CreateSolution(two);

        await AssertRefused(() => PlanAsync(solution, Move("Models/Two.cs", "Demo.A", "Demo.Other")), FailureCode.TargetIneligible);
    }

    [Test]
    public async Task Change_OverlappingEdits_RefusesWithEditOverlap_NotSkipped()
    {
        // Through ChangeNamespaceEngine this cannot happen: one call has one target namespace (D7), so a set member's simple names for other members are never edited
        // (they land in the same namespace) and a qualified name only has its qualifier replaced, a span the namespace swap and the using edits never touch (see the next
        // test). The overlap-refusing path of the shared core is reachable with two targets, so it is driven through the set overload of the core directly:
        // Foo carries a redundant 'using Demo.Models;' and moves to Alpha while Bar moves to Beta. As a caller Foo drops that using (nothing else of Demo.Models is used)
        // and adds 'using Beta;'; as a declaration owner it needs 'using Demo;' for Base, which Demo.Models saw implicitly and Alpha does not. Both roles anchor at the
        // start of the 'using Demo.Models;' line, and the caller role's removal is ordered ahead of the owner role's insertion, which then falls inside the removed span.
        var foo = ("Models/Foo.cs", Lf("using Demo.Models;", "", "namespace Demo.Models;", "", "public class Foo { public Bar B; public Base X; }"));
        var bar = ("Models/Bar.cs", Lf("namespace Demo.Models;", "", "public class Bar { }"));
        var baseType = ("Base.cs", Lf("namespace Demo;", "", "public class Base { }"));
        var solution = CreateSolution(foo, bar, baseType);

        var result = await CopyAndObsoleteCallerRewrite.RewriteAsync(solution,
            [Move("Models/Foo.cs", "Demo.Models", "Alpha"), Move("Models/Bar.cs", "Demo.Models", "Beta")],
            cancellationToken: CancellationToken.None);

        Assert.That(result.IsRefusal, Is.True, "The pass was expected to be refused.");
        Assert.That(result.Files, Is.Empty);
        Assert.That(result.Refusal!.ErrorCode, Is.EqualTo(FailureCode.PreconditionNotMet));
        Assert.That(result.Refusal!.StructuredDetail, Has.Some.InstanceOf<EditOverlap>());
    }

    [Test]
    public void Change_ApplyStrict_RefusesAnOverlapWhereApplySkipsIt()
    {
        // The shared Apply keeps skipping an edit that starts inside an earlier one (the live copyAndObsolete path relies on it); ApplyStrict reports the pair instead.
        const string text = "0123456789";
        var edits = new List<(int Position, int Length, string Text)> { (2, 4, "X"), (4, 0, "Y") };
        var overlaps = new List<EditOverlap>();

        Assert.That(CopyAndObsoleteEdits.Apply(text, edits), Is.EqualTo("01X6789"));
        Assert.That(CopyAndObsoleteEdits.ApplyStrict("file.cs", text, edits, overlaps), Is.Null);
        Assert.That(overlaps, Is.EqualTo(new[] { new EditOverlap("file.cs", 2, 4, 4, 0) }));
        Assert.That(CopyAndObsoleteEdits.OverlapRefusal(overlaps).ErrorCode, Is.EqualTo(FailureCode.PreconditionNotMet));
    }

    [Test]
    public async Task Change_SetMemberNamedByItsQualifiedName_IsRewrittenOnceWithoutOverlap()
    {
        // Foo is moved and names Bar, which is moved too, by its qualified name: the qualifier edit and Foo's own namespace swap are disjoint spans, so there is no overlap.
        var foo = ("Models/Foo.cs", Lf("namespace Demo.Models;", "", "public class Foo { public Demo.Models.Bar B; }"));
        var bar = ("Models/Bar.cs", Lf("namespace Demo.Models;", "", "public class Bar { }"));
        var solution = CreateSolution(foo, bar);

        var result = await PlanAsync(solution,
            Move("Models/Foo.cs", "Demo.Models", "Demo.Other"),
            Move("Models/Bar.cs", "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(NewTextOf(result, "Models/Foo.cs"), Does.Contain("namespace Demo.Other;").And.Contain("Demo.Other.Bar").And.Not.Contain("Demo.Models"));
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    [Test]
    public async Task Change_ExtensionMethodCalledUnqualified_CallerGetsTheNewUsing()
    {
        // The caller never names the static class (x.Twice()), so no type reference exists; it still needs the new using or the extension no longer binds (CS1061).
        var ext = ("Models/IntExtensions.cs", Lf("namespace Demo.Models;", "", "public static class IntExtensions { public static int Twice(this int value) => value * 2; }"));
        var caller = ("Consumers/User.cs", Lf("using System;", "using Demo.Models;", "", "namespace Demo.Consumers;", "", "public class User { public int Run(int x) => x.Twice(); }"));
        var solution = CreateSolution(ext, caller);

        var result = await PlanAsync(solution, Move("Models/IntExtensions.cs", "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        AssertOnlyFiles(result, "Models/IntExtensions.cs", "Consumers/User.cs");
        Assert.That(NewTextOf(result, "Consumers/User.cs"), Does.Contain("using Demo.Other;").And.Not.Contain("using Demo.Models;"));
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    [Test]
    public async Task Change_ExtensionMethodCalledFromTheOldNamespace_CallerGetsTheNewUsing()
    {
        // The caller sits in the old namespace, so it never had a using for it; once the class moves it needs one.
        var ext = ("Models/IntExtensions.cs", Lf("namespace Demo.Models;", "", "public static class IntExtensions { public static int Twice(this int value) => value * 2; }"));
        var caller = ("Models/Sibling.cs", Lf("namespace Demo.Models;", "", "public class Sibling { public int Run(int x) => x.Twice(); }"));
        var solution = CreateSolution(ext, caller);

        var result = await PlanAsync(solution, Move("Models/IntExtensions.cs", "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        AssertOnlyFiles(result, "Models/IntExtensions.cs", "Models/Sibling.cs");
        Assert.That(NewTextOf(result, "Models/Sibling.cs"), Does.Contain("using Demo.Other;"));
        Assert.That(await CompileErrorsAfterAsync(solution, result), Is.Empty);
    }

    // Demo declares Foo.cs; project "Linked" compiles the same file through a linked Compile item (no project reference), so it has its own Foo symbol.
    private static Solution CreateLinkedFileSolution(string fooSource, string linkedCallerSource)
    {
        var root = Path.GetDirectoryName(ProjectDirectory)!;
        return TestSolutionBuilder.CreateSolution(root,
            new TestProjectSpec("Demo", [], [new TestSourceFile("Foo.cs", fooSource, Abs(FooRelative))]),
            new TestProjectSpec("Linked", [],
            [
                new TestSourceFile("Foo.cs", fooSource, Abs(FooRelative)),
                new TestSourceFile("User.cs", linkedCallerSource, Abs("LinkedConsumers/User.cs")),
            ]));
    }

    // Writes every changed file into every document that has its path and returns the error diagnostics of all projects.
    private static async Task<string[]> AllProjectErrorsAfterAsync(Solution committed, CallerRewriteResult result)
    {
        var applied = committed;
        foreach (var file in result.Files)
        {
            foreach (var id in committed.GetDocumentIdsWithFilePath(file.FilePath.Absolute))
            {
                applied = applied.WithDocumentText(id, SourceText.From(file.NewText));
            }
        }

        var errors = new List<string>();
        foreach (var project in applied.Projects)
        {
            var compilation = await project.GetCompilationAsync();
            errors.AddRange(compilation!.GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(diagnostic => $"{project.Name}: {diagnostic}"));
        }

        return errors.ToArray();
    }

    [Test]
    public async Task Change_FileLinkedIntoASecondProject_UsingStaticThereIsRewritten()
    {
        var foo = Lf("namespace Demo.Models;", "", "public static class Foo { public static int Make() => 1; }");
        var caller = Lf("using static Demo.Models.Foo;", "", "namespace Linked;", "", "public class User { public int Run() => Make(); }");
        var solution = CreateLinkedFileSolution(foo, caller);
        Assert.That(await AllProjectErrorsAfterAsync(solution, new CallerRewriteResult([], [], null)), Is.Empty, "Fixture precondition.");

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(await AllProjectErrorsAfterAsync(solution, result), Is.Empty);
        Assert.That(NewTextOf(result, "LinkedConsumers/User.cs"), Does.Contain("using static Demo.Other.Foo;"));
    }

    [Test]
    public async Task Change_FileLinkedIntoASecondProject_PlainUsingThereFollows()
    {
        var caller = Lf("using Demo.Models;", "", "namespace Linked;", "", "public class User { public Foo F = new Foo(); }");
        var solution = CreateLinkedFileSolution(FooSource, caller);
        Assert.That(await AllProjectErrorsAfterAsync(solution, new CallerRewriteResult([], [], null)), Is.Empty, "Fixture precondition.");

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Other"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(await AllProjectErrorsAfterAsync(solution, result), Is.Empty);
        Assert.That(NewTextOf(result, "LinkedConsumers/User.cs"), Does.Contain("using Demo.Other;"));
    }

    [Test]
    public async Task Change_FolderMatchFolder_FileInTheGlobalNamespaceStaysThere()
    {
        // An assembly-wide setup class is in the global namespace on purpose; a folder run must not put it in the folder's namespace.
        var setUp = ("Setup/AssemblySetUp.cs", Lf("public class AssemblySetUp { }"));
        var helper = ("Setup/Helper.cs", Lf("namespace Demo.Old;", "", "public class Helper { }"));
        var solution = CreateSolution(setUp, helper);

        var result = await ChangeNamespaceEngine.PlanAsync(new FilePathWrapper(Abs("Setup")), newNamespace: null, matchFolder: true, solution, CancellationToken.None);

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        AssertOnlyFiles(result, "Setup/Helper.cs");
        Assert.That(NewTextOf(result, "Setup/Helper.cs"), Does.Contain("namespace Demo.Setup;"));
    }

    [Test]
    public async Task Change_FolderNewNamespace_FileInTheGlobalNamespaceStaysThere()
    {
        var setUp = ("Setup/AssemblySetUp.cs", Lf("public class AssemblySetUp { }"));
        var helper = ("Setup/Helper.cs", Lf("namespace Demo.Old;", "", "public class Helper { }"));
        var solution = CreateSolution(setUp, helper);

        var result = await ChangeNamespaceEngine.PlanAsync(new FilePathWrapper(Abs("Setup")), newNamespace: "Demo.Other", matchFolder: false, solution, CancellationToken.None);

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        AssertOnlyFiles(result, "Setup/Helper.cs");
        Assert.That(NewTextOf(result, "Setup/Helper.cs"), Does.Contain("namespace Demo.Other;"));
    }

    [Test]
    public async Task StaleNames_AreTheSuffixesThatKeepANamespaceSegmentAndTheVacatedNamespace()
    {
        var parser = ("Util/Parser.cs", Lf("namespace Acme.Core.Util;", "", "public class Parser { }"));
        var solution = CreateSolution(parser);

        var result = await PlanAsync(solution, Move("Util/Parser.cs", "Acme.Core.Util", "Acme.Text"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(result.StaleNames, Is.EquivalentTo(new[]
        {
            new QualifiedNameChange("Acme.Core.Util", "Acme.Text"),
            new QualifiedNameChange("Acme.Core.Util.Parser", "Acme.Text.Parser"),
            new QualifiedNameChange("Core.Util.Parser", "Acme.Text.Parser"),
            new QualifiedNameChange("Util.Parser", "Acme.Text.Parser"),
        }));
    }

    [Test]
    public async Task StaleNames_LeaveOutSuffixesStillValidAndANamespaceThatKeepsATypeBelowIt()
    {
        var parser = ("Util/Parser.cs", Lf("namespace Acme.Lib.Util;", "", "public class Parser { }"));
        var nested = ("Util/Deep/Other.cs", Lf("namespace Acme.Lib.Util.Deep;", "", "public class Other { }"));
        var solution = CreateSolution(parser, nested);

        var result = await PlanAsync(solution, Move("Util/Parser.cs", "Acme.Lib.Util", "Zeta.Lib.Util"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(result.StaleNames.Select(change => change.OldName), Is.EqualTo(new[] { "Acme.Lib.Util.Parser" }));
    }

    [Test]
    public async Task StaleNames_AreEmptyWhenNoNamespaceChanges()
    {
        var solution = CreateSolution((FooRelative, FooSource));

        var result = await PlanAsync(solution, Move(FooRelative, "Demo.Models", "Demo.Models"));

        Assert.That(result.IsRefusal, Is.False, result.Refusal?.Message);
        Assert.That(result.StaleNames, Is.Empty);
    }
}
