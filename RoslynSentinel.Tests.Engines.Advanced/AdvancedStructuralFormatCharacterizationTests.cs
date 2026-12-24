using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Advanced;

using static RoslynSentinel.Tests.Support.FormatKit;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Tests.Support;

#pragma warning disable CS8618
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Advanced;

/// <summary>
/// C5b-2a characterization tests (docs/current/proposals/closed/proposal_enforce_normalize_whole_subtree_whitespace_rule.md).
/// Byte-exact pins for <c>StructuralRefactoringEngine.IntroduceParameterObjectAsync</c>: the main path (rewritten method
/// plus appended record) and the interface-cascade path (class method, the interface it implements and the record, all in one
/// document), the
/// two annotated-container sites routed onto <c>RoslynFormattingHelper.FormatAnnotatedSpansAsync</c>. The source
/// carries irregular spacing, comments and blank lines in code the engine does not touch, so a regression that formats
/// the whole document shows up as a diff. Written against the unmodified call (plain
/// <c>Formatter.FormatAsync(doc, annotation)</c>). The CRLF tests are byte-identical to the pre-routing behaviour; the
/// LF and mixed-EOL tests encode the corrected output (the old code leaked formatter-inserted CRLF).
/// </summary>
[TestFixture]
[Category("StructuralRefactoringEngine")] // sentinel:auto-category
public class AdvancedStructuralFormatCharacterizationTests
{
    private FakeWorkspaceManager _workspaceManager;
    private ParameterObjectEngine _parameterObjectEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _parameterObjectEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.ParameterObjectEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // The text the engine returned for one file of a multi-file change (the target file included).
    private static string ChangedText(DocumentEditResult result, string fileName)
    {
        var matches = result.Changes.Where(kv => kv.Key.Absolute.EndsWith(fileName, StringComparison.Ordinal)).ToList();
        Assert.That(matches, Has.Count.EqualTo(1), $"Precondition: exactly one changed file ends with {fileName}; changed: {string.Join(", ", result.Changes.Keys.Select(k => k.Absolute))}");
        return matches[0].Value;
    }

    private void SetSources(params (string name, string content)[] files)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", files);
        _workspaceManager.SetTestSolution(solution);
    }


    // An LF document with exactly one CRLF terminator, the last character of the anchor. Two placements: the opening
    // brace of the method the engine rewrites (inside the annotated node), and the `_count` field line right before
    // the rewritten method (the line break there is formatter-owned: the formatter may re-space the whitespace in
    // front of an annotated node). The expected bytes are the LF expectation with that same one terminator kept.
    private const string MethodBraceAnchor = "\n    {\n";
    private const string PreMethodLineAnchor = "    private   int _count;\n";

    private static string WithStrayCrlf(string lfText, string anchor)
    {
        Assert.That(lfText, Does.Contain(anchor), "Precondition: the anchor line is present.");
        var mixed = lfText.Replace(anchor, anchor.Substring(0, anchor.Length - 1) + "\r\n");
        Assert.That(mixed.Count(c => c == '\r'), Is.EqualTo(1), "Precondition: exactly one stray CRLF.");
        return mixed;
    }

    // ---- main path: no interface involved; the method is rewritten and the record appended ----

    private static string[] MainInput() =>
    [
        "using System;",
        "",
        "public class Worker",
        "{",
        "    // keep   this   comment",
        "    private   int _count;",
        "",
        "",
        "    public void  Run( int  a, string b )",
        "    {",
        "        // inner comment",
        "        _count += a;",
        "",
        "        Console.WriteLine( b );",
        "    }",
        "",
        "    private int   Helper( ) { return  1; }",
        "}",
    ];

    private static string[] MainExpected() =>
    [
        "using System;",
        "",
        "public class Worker",
        "{",
        "    // keep   this   comment",
        "    private   int _count;",
        "",
        "",
        "    public void Run(RunParameters request)",
        "    {",
        "        // TODO: Update call sites to use RunParameters",
        "        // inner comment",
        "        _count += request.A;",
        "",
        "        Console.WriteLine(request.B);",
        "    }",
        "",
        "    private int   Helper( ) { return  1; }",
        "}",
        "",
        "public record RunParameters(int A, string B);",
        "",
    ];

    [TestCase(false)]
    [TestCase(true)]
    public async Task IntroduceParameterObject_MainPath_UntouchedCodeKeepsIrregularSpacing_ByteExact(bool crlf)
    {
        SetSource(Src(crlf, MainInput()));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.Message, Is.EqualTo("Introduced parameter object 'RunParameters'."));
        Assert.That(result.UpdatedText, Is.EqualTo(Src(crlf, MainExpected())));
    }

    [Test]
    public async Task IntroduceParameterObject_MainPath_LfDocument_ResultHasNoCarriageReturn()
    {
        SetSource(Src(false, MainInput()));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run");

        Assert.That(result.UpdatedText, Does.Not.Contain("\r"));
    }

    [Test]
    public async Task IntroduceParameterObject_MainPath_CrlfDocument_ResultHasNoBareLineFeed()
    {
        SetSource(Src(true, MainInput()));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run");

        Assert.That(result.UpdatedText.Replace("\r\n", ""), Does.Not.Contain("\n"));
    }

    [TestCase(MethodBraceAnchor)]
    [TestCase(PreMethodLineAnchor)]
    public async Task IntroduceParameterObject_MainPath_MixedEol_StrayCrlfLineKeepsItsTerminator(string anchor)
    {
        // Changed lines take the resolved EOL, not the majority one; Lf keeps this LF-majority mixed source's pinned expectation.
        _workspaceManager.EolModeOverride = EolMode.Lf;

        SetSource(WithStrayCrlf(Src(false, MainInput()), anchor));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run");

        Assert.That(result.UpdatedText, Is.EqualTo(WithStrayCrlf(Src(false, MainExpected()), anchor)));
    }

    // ---- empty body: the engine puts the TODO comment on the method's closing brace trivia ----

    private static string[] EmptyBodyInput() =>
    [
        "using System;",
        "",
        "public class Worker",
        "{",
        "    private   int _count;",
        "",
        "    public void  Run( int  a, string b )",
        "    {",
        "    }",
        "}",
    ];

    private static string[] EmptyBodyExpected() =>
    [
        "using System;",
        "",
        "public class Worker",
        "{",
        "    private   int _count;",
        "",
        "    public void Run(RunParameters request)",
        "    {",
        "        // TODO: Update call sites to use RunParameters",
        "    }",
        "}",
        "",
        "public record RunParameters(int A, string B);",
        "",
    ];

    [TestCase(false)]
    [TestCase(true)]
    public async Task IntroduceParameterObject_EmptyBody_ByteExact(bool crlf)
    {
        SetSource(Src(crlf, EmptyBodyInput()));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Is.EqualTo(Src(crlf, EmptyBodyExpected())));
    }

    // ---- warning path: the method implements an interface, so only the method is rewritten ----
    // The interface is declared after the class so that the by-name lookup finds the class method first.

    private static string[] WarnInput() =>
    [
        "using System;",
        "",
        "public class Worker : IWorker",
        "{",
        "    // keep   this   comment",
        "    private   int _count;",
        "",
        "",
        "    public void  Run( int  a, string b )",
        "    {",
        "        // inner comment",
        "        _count += a;",
        "",
        "        Console.WriteLine( b );",
        "    }",
        "",
        "    private int   Helper( ) { return  1; }",
        "}",
        "",
        "public interface IWorker",
        "{",
        "    void Run(int a, string b);",
        "}",
    ];

    private static string[] WarnExpected() =>
    [
        "using System;",
        "",
        "public class Worker : IWorker",
        "{",
        "    // keep   this   comment",
        "    private   int _count;",
        "",
        "",
        "    public void Run(RunParameters request)",
        "    {",
        "        // TODO: Update call sites to use RunParameters",
        "        // inner comment",
        "        _count += request.A;",
        "",
        "        Console.WriteLine(request.B);",
        "    }",
        "",
        "    private int   Helper( ) { return  1; }",
        "}",
        "",
        "public interface IWorker",
        "{",
        "    void Run(RunParameters request);",
        "}",
        "",
        "public record RunParameters(int A, string B);",
        "",
    ];

    [TestCase(false)]
    [TestCase(true)]
    public async Task IntroduceParameterObject_InterfaceCascadePath_UntouchedCodeKeepsIrregularSpacing_ByteExact(bool crlf)
    {
        SetSource(Src(crlf, WarnInput()));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.Message, Does.Not.Contain("WARNING"));
        Assert.That(result.UpdatedText, Is.EqualTo(Src(crlf, WarnExpected())));
    }

    [Test]
    public async Task IntroduceParameterObject_InterfaceCascadePath_LfDocument_ResultHasNoCarriageReturn()
    {
        SetSource(Src(false, WarnInput()));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run");

        Assert.That(result.Message, Does.Not.Contain("WARNING"));
        Assert.That(result.UpdatedText, Does.Not.Contain("\r"));
    }

    [Test]
    public async Task IntroduceParameterObject_InterfaceCascadePath_CrlfDocument_ResultHasNoBareLineFeed()
    {
        SetSource(Src(true, WarnInput()));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run");

        Assert.That(result.Message, Does.Not.Contain("WARNING"));
        Assert.That(result.UpdatedText.Replace("\r\n", ""), Does.Not.Contain("\n"));
    }

    [TestCase(MethodBraceAnchor)]
    [TestCase(PreMethodLineAnchor)]
    public async Task IntroduceParameterObject_InterfaceCascadePath_MixedEol_StrayCrlfLineKeepsItsTerminator(string anchor)
    {
        // Changed lines take the resolved EOL, not the majority one; Lf keeps this LF-majority mixed source's pinned expectation.
        _workspaceManager.EolModeOverride = EolMode.Lf;

        SetSource(WithStrayCrlf(Src(false, WarnInput()), anchor));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run");

        Assert.That(result.Message, Does.Not.Contain("WARNING"));
        Assert.That(result.UpdatedText, Is.EqualTo(WithStrayCrlf(Src(false, WarnExpected()), anchor)));
    }

    // ---- generic interface member: a grouped parameter typed with the interface's type parameter is refused ----

    [TestCase("T", "int")]
    [TestCase("System.Collections.Generic.List<T>", "System.Collections.Generic.List<int>")]
    [TestCase("T[]", "int[]")]
    public async Task IntroduceParameterObject_GenericInterfaceMemberWithTypeParameterArgument_IsRefused_NothingWritten(string interfaceParamType, string classParamType)
    {
        SetSource($"public interface I<T> {{ void Run({interfaceParamType} x, int y); }}\npublic class W : I<int> {{ public void Run({classParamType} x, int y) {{ }} }}\n");

        var ex = await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.TargetIneligibleException>(() => _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run"));

        Assert.That(ex!.Message, Does.Contain("'x'"));
        Assert.That(ex.Message, Does.Contain(interfaceParamType));
    }

    [Test]
    public async Task IntroduceParameterObject_GenericInterfaceMemberWithoutTypeParameterArgument_Succeeds()
    {
        SetSource("public interface I<T> { void Run(int a, string b, T c); }\npublic class W : I<int> { public void Run(int a, string b, int c) { } }\n");

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run", parameterNames: new[] { "a", "b" });

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("record RunParameters(int A, string B)"));
    }

    // ---- overloads: two methods named Run in one class (D1: never take the first match silently) ----

    private static string[] OverloadInput() =>
    [
        "using System;",
        "",
        "public class Worker",
        "{",
        "    private int _count;",
        "",
        "    public void Run(int a, int b)",
        "    {",
        "        Console.WriteLine(a + b);",
        "    }",
        "",
        "    public void Run(string s, string t)",
        "    {",
        "        Console.WriteLine(s + t);",
        "    }",
        "}",
    ];

    [Test]
    public async Task IntroduceParameterObject_TwoOverloadsNoSnippet_ThrowsAmbiguousMatch()
    {
        SetSource(Src(false, OverloadInput()));

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(
            async () => await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Candidates!.Select(c => c.Line), Is.EqualTo(new[] { 7, 12 }));
        Assert.That(ex.Candidates!.All(c => c.Selections is { Count: > 0 }), Is.True);
    }

    [TestCase("    public void Run(string s, string t)")]
    [TestCase("public void Run(string s, string t)")]
    public async Task IntroduceParameterObject_TwoOverloadsWithContextSnippet_ChangesOnlyTheMatchedOverload(string contextSnippet)
    {
        SetSource(Src(false, OverloadInput()));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run", contextSnippet: contextSnippet);

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("    public void Run(int a, int b)\n    {\n        Console.WriteLine(a + b);\n    }"));
        Assert.That(result.UpdatedText, Does.Contain("    public void Run(RunParameters request)"));
        Assert.That(result.UpdatedText, Does.Contain("request.S + request.T"));
        Assert.That(result.UpdatedText, Does.Not.Contain("public void Run(string s, string t)"));
    }

    [Test]
    public async Task IntroduceParameterObject_ContextSnippetOutsideEveryOverload_ThrowsNotFound()
    {
        SetSource(Src(false, OverloadInput()));

        var ex = await Assert.ThrowsAsync<NotFoundException>(
            async () => await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run",
                contextSnippet: "    private int _count;"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Does.Contain("not inside any method named 'Run'"));
    }

    [Test]
    public async Task IntroduceParameterObject_SnippetMatchesNothingInFamily_IsNotFound()
    {
        SetSource(Src(false, InterfaceFirstInput()));

        var ex = await Assert.ThrowsAsync<NotFoundException>(
            async () => await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run",
                contextSnippet: "no such line anywhere"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task IntroduceParameterObject_ParameterNameMatchesNothing_IsNotFound()
    {
        SetSource(Src(false, InterfaceFirstInput()));

        var ex = await Assert.ThrowsAsync<NotFoundException>(
            async () => await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run",
                parameterNames: new[] { "nope" }));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task IntroduceParameterObject_OnePartiallyWrongName_IsNotFound()
    {
        SetSource(Src(false, InterfaceFirstInput()));

        var ex = await Assert.ThrowsAsync<NotFoundException>(
            async () => await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run",
                parameterNames: new[] { "x", "nope" }));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    // One file, interface declared BEFORE its implementing class: a bare name edits the class (never the first declaration).
    private static string[] InterfaceFirstInput() =>
    [
        "public interface IWorker",
        "{",
        "    void Run(int a, string b);",
        "}",
        "",
        "public class Worker : IWorker",
        "{",
        "    public void Run(int x, string y)",
        "    {",
        "        System.Console.WriteLine(y);",
        "    }",
        "}",
    ];

    [Test]
    public async Task IntroduceParameterObject_SnippetOnInterfaceMethodInSharedFile_UpdatesInterfaceAndImplementer_ByteExact()
    {
        SetSource(Src(false, InterfaceFirstInput()));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run", contextSnippet: "void Run(int a, string b);");

        Assert.That(result.Message, Is.EqualTo("Introduced parameter object 'RunParameters'. Updated 1 implementation(s) in 1 file(s)."));
        Assert.That(result.Changes, Is.Empty, "Only the target file changed, so the result carries just UpdatedText.");
        Assert.That(result.UpdatedText, Is.EqualTo(Src(false,
            "public interface IWorker",
            "{",
            "    void Run(RunParameters request);",
            "}",
            "",
            "public class Worker : IWorker",
            "{",
            "    public void Run(RunParameters request)",
            "    {",
            "        // TODO: Update call sites to use RunParameters",
            "        System.Console.WriteLine(request.B);",
            "    }",
            "}",
            "",
            "public record RunParameters(int A, string B);",
            "")));
    }

    [Test]
    public async Task IntroduceParameterObject_InterfaceDeclaredBeforeClass_ClassTarget_UpdatesInterfaceAndClass_ByteExact()
    {
        SetSource(Src(false, InterfaceFirstInput()));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run");

        // The exact success wording (it once read "// Local variable introduced."); no interface warning any more.
        Assert.That(result.Message, Is.EqualTo("Introduced parameter object 'RunParameters'. Updated 1 implementation(s) in 1 file(s)."));
        Assert.That(result.Changes, Is.Empty);
        // The class is targeted, so the interface declared first is edited too, and the record takes the interface's parameter
        // names (a, b), not the class's (x, y); the class body maps its own y onto the property B by position.
        Assert.That(result.UpdatedText, Is.EqualTo(Src(false,
            "public interface IWorker",
            "{",
            "    void Run(RunParameters request);",
            "}",
            "",
            "public class Worker : IWorker",
            "{",
            "    public void Run(RunParameters request)",
            "    {",
            "        // TODO: Update call sites to use RunParameters",
            "        System.Console.WriteLine(request.B);",
            "    }",
            "}",
            "",
            "public record RunParameters(int A, string B);",
            "")));
    }

    [Test]
    public async Task IntroduceParameterObject_InterfaceWithoutImplementers_WarnsAndChangesOnlyTheInterfaceFile()
    {
        SetSource(Src(false,
            "public interface IProcessor",
            "{",
            "    void Process(string name, int age);",
            "}",
            ""));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Process");

        Assert.That(result.Message, Is.EqualTo("Introduced parameter object 'ProcessParameters'. WARNING: The interface method was updated, but no implementations of it were found in the solution. Update any implementations outside the solution manually."));
        Assert.That(result.Changes, Is.Empty);
        Assert.That(result.UpdatedText, Is.EqualTo(Src(false,
            "public interface IProcessor",
            "{",
            "    void Process(ProcessParameters request);",
            "}",
            "",
            "public record ProcessParameters(string Name, int Age);",
            "")));
    }

    [Test]
    public async Task IntroduceParameterObject_PartialClassImplementer_OnlyThePartHoldingTheMethodChanges()
    {
        SetSources(
            ("A.cs", Src(false,
                "namespace Contracts;",
                "",
                "public interface IProcessor",
                "{",
                "    void Process(string name, int age);",
                "}",
                "")),
            // The part that names the interface does not hold the method.
            ("B.cs", Src(false,
                "namespace Contracts.Impl;",
                "",
                "public partial class Worker : IProcessor",
                "{",
                "    public int Other() => 1;",
                "}",
                "")),
            ("C.cs", Src(false,
                "namespace Contracts.Impl;",
                "",
                "public partial class Worker",
                "{",
                "    public void Process(string name, int age)",
                "    {",
                "        Other();",
                "    }",
                "}",
                "")));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("A.cs", "Process");

        Assert.That(result.Changes, Has.Count.EqualTo(2));
        // Contracts.Impl is nested inside the record's namespace (Contracts): no using needed.
        Assert.That(ChangedText(result, "C.cs"), Is.EqualTo(Src(false,
            "namespace Contracts.Impl;",
            "",
            "public partial class Worker",
            "{",
            "    public void Process(ProcessParameters request)",
            "    {",
            "        // TODO: Update call sites to use ProcessParameters",
            "        Other();",
            "    }",
            "}",
            "")));
    }

    [Test]
    public async Task IntroduceParameterObject_TwoImplementersInOneFile_ExpressionBodyAndExistingUsing_ByteExact()
    {
        SetSources(
            ("A.cs", Src(false,
                "namespace Contracts;",
                "",
                "public interface IProcessor",
                "{",
                "    int Process(string name, int age);",
                "}",
                "")),
            ("B.cs", Src(false,
                "using Contracts;",
                "",
                "namespace Impl;",
                "",
                "public class First : IProcessor",
                "{",
                "    public int Process(string name, int age) => name.Length + age;",
                "}",
                "",
                "public class Second : IProcessor",
                "{",
                "    public int Process(string text, int count)",
                "    {",
                "        return text.Length * count;",
                "    }",
                "}",
                "")));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("A.cs", "Process");

        Assert.That(result.Message, Is.EqualTo("Introduced parameter object 'ProcessParameters'. Updated 2 implementation(s) in 1 file(s)."));
        // Both implementers are edited in one pass over B.cs; the using it already has is not duplicated. The expression-bodied
        // method has no statement to carry the TODO, so it is its own line above the declaration.
        Assert.That(ChangedText(result, "B.cs"), Is.EqualTo(Src(false,
            "using Contracts;",
            "",
            "namespace Impl;",
            "",
            "public class First : IProcessor",
            "{",
            "    // TODO: Update call sites to use ProcessParameters",
            "    public int Process(ProcessParameters request) => request.Name.Length + request.Age;",
            "}",
            "",
            "public class Second : IProcessor",
            "{",
            "    public int Process(ProcessParameters request)",
            "    {",
            "        // TODO: Update call sites to use ProcessParameters",
            "        return request.Name.Length * request.Age;",
            "    }",
            "}",
            "")));
    }

    // ---- interface-targeted: the interface and every implementer take the record (call sites stay manual) ----

    [Test]
    public async Task IntroduceParameterObject_InterfaceInOtherFile_UpdatesImplementerAndExplicitImplementer_ByteExact()
    {
        SetSources(
            ("A.cs", Src(false,
                "namespace Contracts;",
                "",
                "public interface IProcessor",
                "{",
                "    void Process(string name, int age);",
                "}",
                "")),
            ("B.cs", Src(false,
                "using System;",
                "",
                "namespace Impl;",
                "",
                "public class Processor : Contracts.IProcessor",
                "{",
                "    public void Process(string fullName, int years)",
                "    {",
                "        Console.WriteLine(fullName + years);",
                "    }",
                "}",
                "")),
            ("C.cs", Src(false,
                "namespace Impl;",
                "",
                "public class ExplicitProcessor : Contracts.IProcessor",
                "{",
                "    void Contracts.IProcessor.Process(string name, int age)",
                "    {",
                "        System.Console.WriteLine(name);",
                "    }",
                "}",
                "")));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("A.cs", "Process");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.Message, Is.EqualTo("Introduced parameter object 'ProcessParameters'. Updated 2 implementation(s) in 2 file(s)."));
        Assert.That(result.Changes, Has.Count.EqualTo(3));
        var expectedA = Src(false,
            "namespace Contracts;",
            "",
            "public interface IProcessor",
            "{",
            "    void Process(ProcessParameters request);",
            "}",
            "",
            "public record ProcessParameters(string Name, int Age);",
            "");
        Assert.That(result.UpdatedText, Is.EqualTo(expectedA));
        Assert.That(ChangedText(result, "A.cs"), Is.EqualTo(expectedA));
        // Implementer parameters are mapped by position: fullName/years land on the record's Name/Age. B.cs is in another namespace: using added.
        Assert.That(ChangedText(result, "B.cs"), Is.EqualTo(Src(false,
            "using System;",
            "using Contracts;",
            "",
            "namespace Impl;",
            "",
            "public class Processor : Contracts.IProcessor",
            "{",
            "    public void Process(ProcessParameters request)",
            "    {",
            "        // TODO: Update call sites to use ProcessParameters",
            "        Console.WriteLine(request.Name + request.Age);",
            "    }",
            "}",
            "")));
        // C.cs had no usings at all: the new one is followed by a blank line.
        Assert.That(ChangedText(result, "C.cs"), Is.EqualTo(Src(false,
            "using Contracts;",
            "",
            "namespace Impl;",
            "",
            "public class ExplicitProcessor : Contracts.IProcessor",
            "{",
            "    void Contracts.IProcessor.Process(ProcessParameters request)",
            "    {",
            "        // TODO: Update call sites to use ProcessParameters",
            "        System.Console.WriteLine(request.Name);",
            "    }",
            "}",
            "")));
    }

    [Test]
    public void IntroduceParameterObject_NullSyntaxRoot_ErrorNamesThePath()
    {
        var ex = Assert.Throws<InvalidArgumentException>(
            () => ParameterObjectEngine.RequireSyntaxRoot(null, "Some/Dir/Missing.cs"));

        Assert.That(ex!.Message, Does.Contain("Some/Dir/Missing.cs"));
    }

    [Test]
    public async Task IntroduceParameterObject_MemberNameLabelAndInitializerTarget_LeftUnchanged_ValueUsesRewritten()
    {
        SetSource(Src(false,
            "using System;",
            "",
            "public class Other { public string name; }",
            "public class Foo { public string name { get; set; } }",
            "",
            "public class Worker",
            "{",
            "    public void Run(string name, int count)",
            "    {",
            "        var other = new Other();",
            "        Console.WriteLine(other.name);",
            "        Log(name: name);",
            "        var foo = new Foo { name = name };",
            "        Console.WriteLine(name);",
            "    }",
            "",
            "    private void Log(string name) { }",
            "}"));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run", parameterNames: new[] { "name" });

        Assert.That(result.UpdatedText, Does.Contain("public void Run(RunParameters request, int count)"));
        Assert.That(result.UpdatedText, Does.Contain("Console.WriteLine(other.name);"), "A member access on another object is not a parameter use.");
        Assert.That(result.UpdatedText, Does.Contain("Log(name: request.Name);"), "The named-argument label stays; only its value is a use.");
        Assert.That(result.UpdatedText, Does.Contain("new Foo { name = request.Name }"), "The object-initializer member target stays; the value is a use.");
        Assert.That(result.UpdatedText, Does.Contain("Console.WriteLine(request.Name);"));
        Assert.That(result.UpdatedText, Does.Not.Contain("Log(name: name)"));
    }

    [Test]
    public async Task IntroduceParameterObject_InterfaceTargetRenamedImplementer_BindsByPosition_OtherMemberLeftUnchanged()
    {
        SetSource(Src(false,
            "using System;",
            "",
            "public interface IWorker",
            "{",
            "    void Run(string name, int count);",
            "}",
            "",
            "public class Other { public string n; }",
            "",
            "public class Worker : IWorker",
            "{",
            "    public void Run(string n, int c)",
            "    {",
            "        var other = new Other();",
            "        Console.WriteLine(other.n);",
            "        Console.WriteLine(n);",
            "    }",
            "}"));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run", parameterNames: new[] { "name" }, contextSnippet: "void Run(string name, int count);");

        Assert.That(result.UpdatedText, Does.Contain("void Run(RunParameters request, int count);"));
        Assert.That(result.UpdatedText, Does.Contain("public void Run(RunParameters request, int c)"), "The implementer's renamed parameter is rewritten by position.");
        Assert.That(result.UpdatedText, Does.Contain("Console.WriteLine(other.n);"), "other.n is a member access on another object, not the parameter.");
        Assert.That(result.UpdatedText, Does.Contain("Console.WriteLine(request.Name);"));
        Assert.That(result.UpdatedText, Does.Not.Contain("Console.WriteLine(n);"));
    }

    // ---- class-targeted: a method that implements an interface cascades to the interface and every implementer ----

    private static int CountOf(string text, string needle) => text.Split(needle).Length - 1;

    [Test]
    public async Task IntroduceParameterObject_ClassTarget_TwoClassesAndInterfaceInOneDocument_UpdatesAllAndAppendsRecordOnce_ByteExact()
    {
        SetSource(Src(false,
            "public interface IProcessor",
            "{",
            "    void Process(string a, int b);",
            "}",
            "",
            "public class First : IProcessor",
            "{",
            "    public void Process(string a, int b)",
            "    {",
            "        System.Console.WriteLine(a + b);",
            "    }",
            "}",
            "",
            "public class Second : IProcessor",
            "{",
            "    public void Process(string x, int y)",
            "    {",
            "        System.Console.WriteLine(x + y);",
            "    }",
            "}",
            ""));

        // The call names the first class's method (the class is the entry point, not the interface).
        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Process", contextSnippet: "public void Process(string a, int b)");

        Assert.That(result.Message, Is.EqualTo("Introduced parameter object 'ProcessParameters'. Updated 2 implementation(s) in 1 file(s)."));
        Assert.That(result.Changes, Is.Empty, "Everything lives in the named file, so the result carries just UpdatedText.");
        Assert.That(result.UpdatedText, Is.EqualTo(Src(false,
            "public interface IProcessor",
            "{",
            "    void Process(ProcessParameters request);",
            "}",
            "",
            "public class First : IProcessor",
            "{",
            "    public void Process(ProcessParameters request)",
            "    {",
            "        // TODO: Update call sites to use ProcessParameters",
            "        System.Console.WriteLine(request.A + request.B);",
            "    }",
            "}",
            "",
            "public class Second : IProcessor",
            "{",
            "    public void Process(ProcessParameters request)",
            "    {",
            "        // TODO: Update call sites to use ProcessParameters",
            "        System.Console.WriteLine(request.A + request.B);",
            "    }",
            "}",
            "",
            "public record ProcessParameters(string A, int B);",
            "")));
        Assert.That(CountOf(result.UpdatedText, "record ProcessParameters"), Is.EqualTo(1), "The record is appended exactly once.");
    }

    [Test]
    public async Task IntroduceParameterObject_ClassTarget_InterfaceInOtherDocument_RecordBesideInterface_UsingAddedToClassDocuments_ByteExact()
    {
        SetSources(
            ("A.cs", Src(false,
                "namespace Contracts;",
                "",
                "public interface IProcessor",
                "{",
                "    void Process(string name, int age);",
                "}",
                "")),
            ("B.cs", Src(false,
                "using System;",
                "",
                "namespace Impl;",
                "",
                "public class Processor : Contracts.IProcessor",
                "{",
                "    public void Process(string fullName, int years)",
                "    {",
                "        Console.WriteLine(fullName + years);",
                "    }",
                "}",
                "")),
            ("C.cs", Src(false,
                "namespace Impl;",
                "",
                "public class ExplicitProcessor : Contracts.IProcessor",
                "{",
                "    void Contracts.IProcessor.Process(string name, int age)",
                "    {",
                "        System.Console.WriteLine(name);",
                "    }",
                "}",
                "")));

        // The call names the class method in B.cs; the interface is in A.cs and a sibling (explicit) implementer in C.cs.
        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("B.cs", "Process");

        Assert.That(result.Message, Is.EqualTo("Introduced parameter object 'ProcessParameters'. Updated 2 implementation(s) in 2 file(s)."));
        Assert.That(result.Changes, Has.Count.EqualTo(3));
        var expectedB = Src(false,
            "using System;",
            "using Contracts;",
            "",
            "namespace Impl;",
            "",
            "public class Processor : Contracts.IProcessor",
            "{",
            "    public void Process(ProcessParameters request)",
            "    {",
            "        // TODO: Update call sites to use ProcessParameters",
            "        Console.WriteLine(request.Name + request.Age);",
            "    }",
            "}",
            "");
        // The record sits beside the interface (A.cs), once, and takes the interface's parameter names.
        Assert.That(ChangedText(result, "A.cs"), Is.EqualTo(Src(false,
            "namespace Contracts;",
            "",
            "public interface IProcessor",
            "{",
            "    void Process(ProcessParameters request);",
            "}",
            "",
            "public record ProcessParameters(string Name, int Age);",
            "")));
        // The class document is in another namespace than the interface: it gets the using; UpdatedText is the named file (B.cs).
        Assert.That(ChangedText(result, "B.cs"), Is.EqualTo(expectedB));
        Assert.That(result.UpdatedText, Is.EqualTo(expectedB));
        Assert.That(ChangedText(result, "C.cs"), Is.EqualTo(Src(false,
            "using Contracts;",
            "",
            "namespace Impl;",
            "",
            "public class ExplicitProcessor : Contracts.IProcessor",
            "{",
            "    void Contracts.IProcessor.Process(ProcessParameters request)",
            "    {",
            "        // TODO: Update call sites to use ProcessParameters",
            "        System.Console.WriteLine(request.Name);",
            "    }",
            "}",
            "")));
        Assert.That(result.Changes.Values.Sum(text => CountOf(text, "record ProcessParameters")), Is.EqualTo(1), "The record is appended exactly once across all documents.");
    }

    [Test]
    public async Task IntroduceParameterObject_ClassTarget_ExplicitImplementationNamed_CascadesToInterface()
    {
        SetSources(
            ("A.cs", Src(false,
                "namespace Contracts;",
                "",
                "public interface IProcessor",
                "{",
                "    void Process(string name, int age);",
                "}",
                "")),
            ("C.cs", Src(false,
                "namespace Contracts;",
                "",
                "public class ExplicitProcessor : IProcessor",
                "{",
                "    void IProcessor.Process(string name, int age)",
                "    {",
                "    }",
                "}",
                "")));

        var result = await _parameterObjectEngine.IntroduceParameterObjectAsync("C.cs", "Process");

        Assert.That(result.Changes, Has.Count.EqualTo(2));
        Assert.That(ChangedText(result, "A.cs"), Does.Contain("void Process(ProcessParameters request);").And.Contain("record ProcessParameters(string Name, int Age);"));
        Assert.That(ChangedText(result, "C.cs"), Does.Contain("void IProcessor.Process(ProcessParameters request)").And.Not.Contain("record "));
    }

    [Test]
    public async Task IntroduceParameterObject_ClassTarget_MetadataInterfaceMember_IsRefusedBeforeAnyEdit()
    {
        SetSource(Src(false,
            "public class ByLength : System.Collections.Generic.IComparer<string>",
            "{",
            "    public int Compare(string x, string y)",
            "    {",
            "        return x.Length - y.Length;",
            "    }",
            "}",
            ""));

        // The engine only returns edits, so a throw means nothing is written.
        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(
            async () => await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Compare"));

        ErrorAssert.Is(ex, FailureCode.TargetIneligible, "IComparer<T>.Compare");
        Assert.That(ex.Message, Does.Contain("Nothing was changed"));
    }

    [Test]
    public async Task IntroduceParameterObject_ClassTarget_ImplementsMembersOfTwoSourceInterfaces_IsRefusedNamingBoth()
    {
        SetSource(Src(false,
            "public interface IFirst",
            "{",
            "    void Run(int a, string b);",
            "}",
            "",
            "public interface ISecond",
            "{",
            "    void Run(int a, string b);",
            "}",
            "",
            "public class Both : IFirst, ISecond",
            "{",
            "    public void Run(int a, string b)",
            "    {",
            "    }",
            "}",
            ""));

        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(
            async () => await _parameterObjectEngine.IntroduceParameterObjectAsync("Test.cs", "Run", contextSnippet: "public void Run(int a, string b)"));

        Assert.That(ex.Message, Does.Contain("IFirst.Run").And.Contain("ISecond.Run").And.Contain("Nothing was changed"));
    }
}
