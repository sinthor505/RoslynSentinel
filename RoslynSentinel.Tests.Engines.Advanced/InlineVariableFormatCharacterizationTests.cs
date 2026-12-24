using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Tests.Fakes;

using static RoslynSentinel.Tests.Support.FormatKit;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Engines.Advanced;

/// <summary>
/// Byte-exact pins for the usage-replacement format in <c>SemanticRefactoringEngine.InlineVariableAsync</c>
/// (C5b-2b characterization; the sibling sites are pinned by RefactoringEngineFormatCharacterizationTests).
/// </summary>
[TestFixture]
[Category("MemberRefactoringEngine")] // sentinel:auto-category
public class InlineVariableFormatCharacterizationTests
{
    private FakeWorkspaceManager _workspaceManager;
    private SemanticRefactoringEngine _semanticEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _semanticEngine = Support.Advanced.TestEnginesAdvanced.SemanticRefactoringEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetFiles(params (string name, string content)[] files) =>
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", files));

    /// <summary>An LF text with exactly one CRLF terminator: the last character of <paramref name="anchor"/>.</summary>
    private static string WithStrayCrlf(string lfText, string anchor)
    {
        Assert.That(lfText, Does.Contain(anchor), "Precondition: the anchor line is present.");
        Assert.That(lfText.Split(anchor).Length, Is.EqualTo(2), "Precondition: the anchor line is unique.");
        var mixed = lfText.Replace(anchor, anchor.Substring(0, anchor.Length - 1) + "\r\n");
        Assert.That(mixed.Count(c => c == '\r'), Is.EqualTo(1), "Precondition: exactly one stray CRLF.");
        return mixed;
    }

    private static string[] InlineInput() =>
    [
        "public class C",
        "{",
        "    // keep   this   comment",
        "    private   int _count;",
        "",
        "",
        "    int M()",
        "    {",
        "        var total = Calc(() => { return 1; });",
        "",
        "        // before use",
        "        return",
        "",
        "",
        "                    total * _count;",
        "    }",
        "",
        "    private int   Helper( ) { return  1; }",
        "}",
        "",
    ];

    private static string[] InlineExpected() =>
    [
        "public class C",
        "{",
        "    // keep   this   comment",
        "    private   int _count;",
        "",
        "",
        "    int M()",
        "    {",
        "",
        "        // before use",
        "        return",
        "",
        "",
        "                    (Calc(() => { return 1; })) * _count;",
        "    }",
        "",
        "    private int   Helper( ) { return  1; }",
        "}",
        "",
    ];

    [TestCase(false)]
    [TestCase(true)]
    public async Task InlineVariable_UsageReplacement_UntouchedCodeKeepsIrregularSpacing_ByteExact(bool crlf)
    {
        SetFiles(("Test.cs", Src(crlf, InlineInput())));

        var result = await _semanticEngine.InlineVariableAsync("Test.cs", "total");

        Assert.That(result, Is.EqualTo(Src(crlf, InlineExpected())));
    }

    [Test]
    public async Task InlineVariable_UsageReplacement_LfDocument_ResultHasNoCarriageReturn()
    {
        SetFiles(("Test.cs", Src(false, InlineInput())));

        var result = await _semanticEngine.InlineVariableAsync("Test.cs", "total");

        Assert.That(result, Does.Not.Contain("\r"));
    }

    [Test]
    public async Task InlineVariable_UsageReplacement_CrlfDocument_ResultHasNoBareLineFeed()
    {
        SetFiles(("Test.cs", Src(true, InlineInput())));

        var result = await _semanticEngine.InlineVariableAsync("Test.cs", "total");

        Assert.That(result.Replace("\r\n", ""), Does.Not.Contain("\n"));
    }

    // Stray CRLF on: the field line before the method, the `return` line whose break precedes the replaced usage
    // (formatter-owned), a comment line, and an untouched member.
    [TestCase("    private   int _count;\n")]
    [TestCase("        return\n")]
    [TestCase("        // before use\n")]
    [TestCase("    private int   Helper( ) { return  1; }\n")]
    public async Task InlineVariable_UsageReplacement_MixedEol_StrayCrlfLineKeepsItsTerminator(string anchor)
    {
        // Changed lines take the resolved EOL, not the majority one; Lf keeps this LF-majority mixed source's pinned expectation.
        _workspaceManager.EolModeOverride = EolMode.Lf;
        SetFiles(("Test.cs", WithStrayCrlf(Src(false, InlineInput()), anchor)));

        var result = await _semanticEngine.InlineVariableAsync("Test.cs", "total");

        Assert.That(result, Is.EqualTo(WithStrayCrlf(Src(false, InlineExpected()), anchor)));
    }
}
