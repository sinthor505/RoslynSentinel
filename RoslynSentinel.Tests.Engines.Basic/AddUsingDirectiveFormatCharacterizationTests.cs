using Microsoft.Extensions.Logging.Abstractions;


using static RoslynSentinel.Tests.Support.FormatKit;

#pragma warning disable CS8618
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// C5b-1 characterization tests (docs/current/proposals/closed/proposal_enforce_normalize_whole_subtree_whitespace_rule.md).
/// Byte-exact pins for <c>BasicRefactoringEngine.AddUsingDirectiveAsync</c>, an annotated-container site routed onto
/// <c>RoslynFormattingHelper.FormatAnnotatedSpansAsync</c>. The source carries irregular spacing, comments and blank
/// lines in code the engine does not touch, so a regression that formats the whole document shows up as a diff.
/// Written against the unmodified call (plain <c>Formatter.FormatAsync(doc, annotation)</c>). The CRLF tests are
/// byte-identical to the pre-routing behaviour; the LF and mixed-EOL tests encode the corrected output (the old code
/// leaked formatter-inserted CRLF).
/// The <c>simplifyExisting: true</c> tests pin that the shortening pass formats only the spans it changed: no
/// whole-document format runs, so misindented lines outside the edit come back byte-identical.
/// </summary>
[TestFixture]
[Category("BasicRefactoringEngine")] // sentinel:auto-category
public class AddUsingDirectiveFormatCharacterizationTests
{
    private FakeWorkspaceManager _workspaceManager;
    private BasicRefactoringEngine _engine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestTools.Create<BasicRefactoringEngine>(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }


    private static string WithStrayCrlf(string lfText)
    {
        var mixed = lfText.Replace("using System;\n", "using System;\r\n");
        Assert.That(mixed.Count(c => c == '\r'), Is.EqualTo(1), "Precondition: exactly one stray CRLF, on the `using System;` line.");
        Assert.That(mixed, Does.StartWith("using System;\r\n"));
        return mixed;
    }

    private static string[] WithUsingsInput() =>
    [
        "using System;",
        "",
        "namespace Demo",
        "{",
        "    // keep   this   comment",
        "    public class   Foo",
        "    {",
        "        private int   _x=1;",
        "",
        "",
        "        public void  M( ) { }",
        "    }",
        "}",
    ];

    private static string[] WithUsingsExpected() =>
    [
        "using System;",
        "using System.Linq;",
        "",
        "namespace Demo",
        "{",
        "    // keep   this   comment",
        "    public class   Foo",
        "    {",
        "        private int   _x=1;",
        "",
        "",
        "        public void  M( ) { }",
        "    }",
        "}",
    ];

    private static string[] NoUsingsInput() =>
    [
        "// header   comment",
        "public class   Foo",
        "{",
        "    private int   _x=1;",
        "",
        "    public void  M( ) { }",
        "}",
    ];

    private static string[] NoUsingsExpected() =>
    [
        "using System.Linq;",
        "// header   comment",
        "public class   Foo",
        "{",
        "    private int   _x=1;",
        "",
        "    public void  M( ) { }",
        "}",
    ];

    [TestCase(false)]
    [TestCase(true)]
    public async Task AddUsingDirective_ExistingUsings_UntouchedCodeKeepsIrregularSpacing_ByteExact(bool crlf)
    {
        SetSource(Src(crlf, WithUsingsInput()));

        var result = await _engine.AddUsingDirectiveAsync("Test.cs", "System.Linq");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Is.EqualTo(Src(crlf, WithUsingsExpected())));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task AddUsingDirective_NoExistingUsings_UntouchedCodeKeepsIrregularSpacing_ByteExact(bool crlf)
    {
        SetSource(Src(crlf, NoUsingsInput()));

        var result = await _engine.AddUsingDirectiveAsync("Test.cs", "System.Linq");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Is.EqualTo(Src(crlf, NoUsingsExpected())));
    }

    [Test]
    public async Task AddUsingDirective_LfDocument_ResultHasNoCarriageReturn()
    {
        SetSource(Src(false, WithUsingsInput()));

        var result = await _engine.AddUsingDirectiveAsync("Test.cs", "System.Linq");

        Assert.That(result.UpdatedText, Does.Not.Contain("\r"));
    }

    [Test]
    public async Task AddUsingDirective_CrlfDocument_ResultHasNoBareLineFeed()
    {
        SetSource(Src(true, WithUsingsInput()));

        var result = await _engine.AddUsingDirectiveAsync("Test.cs", "System.Linq");

        Assert.That(result.UpdatedText.Replace("\r\n", ""), Does.Not.Contain("\n"));
    }

    [Test]
    public async Task AddUsingDirective_MixedEol_StrayCrlfLineOutsideTheEditKeepsItsTerminator()
    {
        // An LF document with one CRLF terminator, on the `using System;` line directly above the inserted using
        // (the line the edit sits next to, but does not change). Mixed documents are the only case whose bytes can
        // differ across the routing: the old tail normalized only single-style documents.
        // Changed lines take the resolved EOL, not the majority one; Lf keeps this LF-majority mixed source's pinned expectation.
        _workspaceManager.EolModeOverride = EolMode.Lf;

        var source = WithStrayCrlf(Src(false, WithUsingsInput()));
        SetSource(source);

        var result = await _engine.AddUsingDirectiveAsync("Test.cs", "System.Linq");

        Assert.That(result.UpdatedText, Is.EqualTo(WithStrayCrlf(Src(false, WithUsingsExpected()))));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task AddUsingDirective_SimplifyExisting_MisindentedLinesOutsideTheEdit_StayByteIdentical_ByteExact(bool crlf)
    {
        SetSource(Src(crlf, WithUsingsInput()));

        var result = await _engine.AddUsingDirectiveAsync("Test.cs", "System.Linq", simplifyExisting: true);

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Is.EqualTo(Src(crlf, WithUsingsExpected())));
    }

    [Test]
    public async Task AddUsingDirective_SimplifyExisting_ShortensQualifiedNameIntoAddedNamespace()
    {
        SetSource(Src(false,
            "using System;",
            "",
            "namespace Demo",
            "{",
            "    public class Foo",
            "    {",
            "        System.Collections.Generic.List<int> _items;",
            "    }",
            "}"));

        var result = await _engine.AddUsingDirectiveAsync("Test.cs", "System.Collections.Generic", simplifyExisting: true);

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Is.EqualTo(Src(false,
            "using System;",
            "using System.Collections.Generic;",
            "",
            "namespace Demo",
            "{",
            "    public class Foo",
            "    {",
            "        List<int> _items;",
            "    }",
            "}")));
    }
}
