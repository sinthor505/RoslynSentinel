using Microsoft.Extensions.Logging.Abstractions;


using static RoslynSentinel.Tests.Support.FormatKit;

#pragma warning disable CS8618
using RoslynSentinel.Engines.Basic.SmallRefactors;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// C5b-2c characterization tests (docs/current/proposals/closed/proposal_enforce_normalize_whole_subtree_whitespace_rule.md).
/// Byte-exact pins for two span-scoped <c>Formatter.FormatAsync(doc, annotation)</c> sites in
/// <see cref="MsToolAugmentEngine"/> routed onto <c>RoslynFormattingHelper.FormatAnnotatedSpansAsync</c>:
/// <c>SortAndDeduplicateUsingsAsync</c> (called with <c>writeToFile: false</c>)
/// and <c>ExtractMethodSafeAsync</c>. The source carries irregular spacing, comments and blank lines in code the
/// engine does not touch, so a regression that formats the whole document shows up as a diff. Written against
/// the unmodified calls (plain <c>Formatter.FormatAsync(doc, annotation)</c>). The CRLF tests are byte-identical
/// to the pre-routing behaviour; the LF and mixed-EOL tests encode the corrected output (the old code leaked
/// hard-coded or formatter-inserted CRLF into LF documents, or flattened a stray CRLF line to LF).
/// <para>
/// Exception: the <c>ExtractMethod</c> CRLF pin is NOT byte-identical to the pre-routing behaviour. That engine
/// hard-codes LF trivia on the call statement and on the new method, so a CRLF document came back with two bare
/// LF terminators; the pin (and the no-bare-LF test) encode the corrected all-CRLF output. The
/// SortUsings CRLF pins are unchanged by the routing.
/// </para>
/// </summary>
[TestFixture]
[Category("MsToolAugmentEngine")] // sentinel:auto-category
public class MsToolAugmentEngineFormatCharacterizationTests
{
    private FakeWorkspaceManager _workspaceManager;
    private MsToolAugmentEngine _engine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestEngines.MsToolAugmentEngine(_workspaceManager);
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

    // ================================================================ ExtractMethodSafeAsync

    private static string[] ExtractInput() =>
    [
        "public class C",
        "{",
        "    // keep   this   comment",
        "    private   int _n;",
        "",
        "    public void Run(int a)",
        "    {",
        "        // before",
        "        _n  =  a  +  1;",
        "        _n  =  _n * 2;",
        "    }",
        "",
        "    private int   Helper( ) { return  1; }",
        "}",
        "",
    ];

    // Pre-existing quirk pinned as-is (not part of this slice): the new method lands after the last member behind
    // two blank lines; only the call statement and the new method are re-spaced, untouched code keeps its spacing.
    private static string[] ExtractExpected() =>
    [
        "public class C",
        "{",
        "    // keep   this   comment",
        "    private   int _n;",
        "",
        "    public void Run(int a)",
        "    {",
        "        // before",
        "        Step(a);",
        "        _n  =  _n * 2;",
        "    }",
        "",
        "    private int   Helper( ) { return  1; }",
        "",
        "",
        "    private void Step(int a)",
        "    {",
        "        _n = a + 1;",
        "    }",
        "}",
        "",
    ];

    private async Task<string> ExtractAsync()
    {
        var result = await _engine.ExtractMethodSafeAsync("Test.cs", "Step", "_n  =  a  +  1;");
        Assert.That(result.IsError, Is.False, result.Error);
        return result.UpdatedContent!;
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ExtractMethod_UntouchedCodeKeepsIrregularSpacing_ByteExact(bool crlf)
    {
        SetFiles(("Test.cs", Src(crlf, ExtractInput())));

        Assert.That(await ExtractAsync(), Is.EqualTo(Src(crlf, ExtractExpected())));
    }

    [Test]
    public async Task ExtractMethod_LfDocument_ResultHasNoCarriageReturn()
    {
        SetFiles(("Test.cs", Src(false, ExtractInput())));

        Assert.That(await ExtractAsync(), Does.Not.Contain("\r"));
    }

    [Test]
    public async Task ExtractMethod_CrlfDocument_ResultHasNoBareLineFeed()
    {
        SetFiles(("Test.cs", Src(true, ExtractInput())));

        Assert.That((await ExtractAsync()).Replace("\r\n", ""), Does.Not.Contain("\n"));
    }

    // Stray CRLF on: a field line far from the edit, the method signature line before the annotated block, a
    // comment line inside the block, and an untouched member after the new method.
    [TestCase("    private   int _n;\n")]
    [TestCase("    public void Run(int a)\n")]
    [TestCase("        // before\n")]
    [TestCase("    private int   Helper( ) { return  1; }\n")]
    public async Task ExtractMethod_MixedEol_StrayCrlfLineKeepsItsTerminator(string anchor)
    {
        // Changed lines take the resolved EOL, not the majority one; Lf keeps this LF-majority mixed source's pinned expectation.
        _workspaceManager.EolModeOverride = EolMode.Lf;

        SetFiles(("Test.cs", WithStrayCrlf(Src(false, ExtractInput()), anchor)));

        Assert.That(await ExtractAsync(), Is.EqualTo(WithStrayCrlf(Src(false, ExtractExpected()), anchor)));
    }

    // ================================================================ Stray bare LF in a CRLF document

    private static string WithStrayBareLf(string crlfText, string anchor)
    {
        Assert.That(crlfText.Split(anchor + "\r\n").Length, Is.EqualTo(2), "Precondition: the anchor line is unique.");
        var mixed = crlfText.Replace(anchor + "\r\n", anchor + "\n");
        Assert.That(mixed.Count(c => c == '\n') - mixed.Count(c => c == '\r'), Is.EqualTo(1), "Precondition: exactly one stray bare LF.");
        return mixed;
    }

    // Pinned as-is (known limitation): a stray bare LF on an unchanged field line of a CRLF document survives, and the
    // appended method keeps CRLF.
    [Test]
    public async Task ExtractMethod_CrlfDocument_StrayBareLf_LineKeepsItsTerminator()
    {
        // Changed lines take the resolved EOL, not the majority one; Crlf keeps this CRLF-majority mixed source's pinned expectation.
        _workspaceManager.EolModeOverride = EolMode.Crlf;

        SetFiles(("Test.cs", WithStrayBareLf(Src(true, ExtractInput()), "    private   int _n;")));

        Assert.That(await ExtractAsync(), Is.EqualTo(WithStrayBareLf(Src(true, ExtractExpected()), "    private   int _n;")));
    }

    // ================================================================ Stray CRLF on a blank line inside the selection

    // Pinned as-is (helper-level behaviour, accepted 2026-10-25, finding #12): the formatter helper pairs blank lines by
    // text, so a stray CRLF on the blank line between two selected statements can land on a different blank line. This
    // only matters for a mixed-EOL input; under plan_eol_policy_and_write_chokepoint Step 5 the chokepoint converts the
    // whole file to the resolved EOL before writing, so the placement never reaches disk. Do not re-investigate.
    [Test]
    public async Task ExtractMethod_MixedEol_StrayCrlfOnBlankLineInsideSelection_MovesWithAppendedMethod()
    {
        // Changed lines take the resolved EOL, not the majority one; Lf keeps this LF-majority mixed source's pinned expectation.
        _workspaceManager.EolModeOverride = EolMode.Lf;

        var lines = new[]
        {
            "public class C",
            "{",
            "    public void Run(int a)",
            "    {",
            "        _n  =  a  +  1;",
            "",
            "        _n  =  _n * 2;",
            "    }",
            "}",
            "",
        };
        var text = Src(false, lines).Replace("        _n  =  a  +  1;\n\n", "        _n  =  a  +  1;\n\r\n");
        Assert.That(text.Count(c => c == '\r'), Is.EqualTo(1), "Precondition: exactly one stray CRLF on the blank line.");
        SetFiles(("Test.cs", text));

        var result = await _engine.ExtractMethodSafeAsync("Test.cs", "Step", "_n  =  a  +  1;\n\n        _n  =  _n * 2;");

        var expected = Src(false, new[]
        {
            "public class C",
            "{",
            "    public void Run(int a)",
            "    {",
            "        Step(a);",
            "    }",
            "\r",
            "",
            "    private void Step(int a)",
            "    {",
            "        _n = a + 1;",
            "",
            "        _n = _n * 2;",
            "    }",
            "}",
            "",
        });
        Assert.That(result.IsError, Is.False, result.Error);
        Assert.That(result.UpdatedContent, Is.EqualTo(expected));
    }

    // ================================================================ CR-only and U+2028 line endings

    // Separator name "CR" = carriage return only; anything else = U+2028 LINE SEPARATOR.
    private static string Separator(string name) => name == "CR" ? ((char)0x0D).ToString() : ((char)0x2028).ToString();

    // CR-only and U+2028 separators: untouched lines keep their separator, changed lines take the resolved line ending
    // (CRLF here, including the appended method); the chokepoint converts the whole file on write.
    [TestCase("CR")]
    [TestCase("LS")]
    public async Task ExtractMethod_NonLfSeparator_ChangedLinesTakeResolvedEol(string separator)
    {
        _workspaceManager.EolModeOverride = EolMode.Crlf;
        SetFiles(("Test.cs", string.Join(Separator(separator), ExtractInput())));

        var expected = new[]
        {
            "public class C",
            "{",
            "    // keep   this   comment",
            "    private   int _n;",
            "",
            "    public void Run(int a)",
            "    {",
            "        // before",
            "        Step(a);",
            "        _n  =  _n * 2;",
            "    }",
            "",
            "    private int   Helper( ) { return  1; }",
            "",
            "",
            "    private void Step(int a)",
            "    {",
            "        _n = a + 1;",
            "    }",
            "}",
            "",
        };
        var actual = await ExtractAsync();
        Assert.That(actual.Replace("\r\n", Separator(separator)), Is.EqualTo(string.Join(Separator(separator), expected)), "content unchanged apart from the terminators of the changed lines");
        Assert.That(actual, Does.Contain("\r\n"), "changed lines take the resolved line ending");
    }

    [Test]
    public async Task ExtractMethod_CommentBetweenSelectedStatements_IsKept()
    {
        var lines = new[]
        {
            "public class C",
            "{",
            "    public void Run(int a)",
            "    {",
            "        _n  =  a  +  1;",
            "        // between   the   statements",
            "        _n  =  _n * 2;",
            "    }",
            "}",
            "",
        };
        SetFiles(("Test.cs", Src(false, lines)));

        var result = await _engine.ExtractMethodSafeAsync("Test.cs", "Step", "_n  =  a  +  1;\n        // between   the   statements\n        _n  =  _n * 2;");

        Assert.That(result.IsError, Is.False, result.Error);
        Assert.That(result.UpdatedContent, Is.EqualTo(Src(false, new[]
        {
            "public class C",
            "{",
            "    public void Run(int a)",
            "    {",
            "        Step(a);",
            "    }",
            "",
            "",
            "    private void Step(int a)",
            "    {",
            "        _n = a + 1;",
            "        // between   the   statements",
            "        _n = _n * 2;",
            "    }",
            "}",
            "",
        })));
    }
}
