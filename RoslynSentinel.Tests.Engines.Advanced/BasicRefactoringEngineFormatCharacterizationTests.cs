using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Paths;

using static RoslynSentinel.Tests.Support.FormatKit;

#pragma warning disable CS8618
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

/// <summary>
/// Whitespace initiative C5c-3 characterization tests for the raw format sites of <c>BasicRefactoringEngine</c>
/// (ChangeSignatureAsync, MoveTypeToFileAsync, MoveAllTypesToFilesAsync, ExtractInterfaceAsync and the
/// simplifyExisting tail of AddUsingDirectiveAsync). Each site is pinned byte-exact for LF, CRLF and an LF document with
/// one stray CRLF. The CRLF expectations were captured against the unrouted code and are unchanged by the routing; the
/// tests whose names say "Preserves" or "Stray" encode behaviour the routing fixed (untouched code no longer re-spaced,
/// formatter-added CRLF no longer leaked into LF files). The legitimate format-document tools stay unrouted.
/// </summary>
[TestFixture]
[Category("BasicRefactoringEngine")] // sentinel:auto-category
public class BasicRefactoringEngineFormatCharacterizationTests
{
    private FakeWorkspaceManager _workspaceManager;
    private BasicRefactoringEngine _engine;
    private TypeStructureEngine _typeStructureEngine;
    private ChangeSignatureEngine _changeSignatureEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestTools.Create<BasicRefactoringEngine>(_workspaceManager);
        _typeStructureEngine = Support.Advanced.TestEnginesAdvanced.TypeStructureEngine(_workspaceManager);
        _changeSignatureEngine = global::RoslynSentinel.Tests.Support.Basic.TestTools.Create<ChangeSignatureEngine>(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", source)]);
        _workspaceManager.SetTestSolution(solution);
    }



    private static string ValueOfKeyContaining(Dictionary<FilePathWrapper, string> changes, string fragment)
    {
        var matches = changes.Where(kv => kv.Key.Contains(fragment)).ToList();
        Assert.That(matches, Has.Count.EqualTo(1), $"Expected exactly one changed file containing '{fragment}'.");
        return matches[0].Value;
    }

    // ---- ChangeSignatureAsync ----

    private const string CalcStray = "    private int _other;";

    private static string[] CalcInput(string other = CalcStray) =>
    [
        "public class Calc",
        "{",
        "    // keep this comment",
        other,
        "",
        "    public int Add(int a, int b)",
        "    {",
        "        return a - b;",
        "    }",
        "",
        "    public int Use()",
        "    {",
        "        return Add(1, 2);",
        "    }",
        "}",
        "",
    ];

    private static string[] CalcExpected(string other = CalcStray) =>
    [
        "public class Calc",
        "{",
        "    // keep this comment",
        other,
        "",
        "    public int Add(int b, int a)",
        "    {",
        "        return a - b;",
        "    }",
        "",
        "    public int Use()",
        "    {",
        "        return Add(2, 1);",
        "    }",
        "}",
        "",
    ];

    private async Task<string> SwapAddParametersAsync()
    {
        var result = await _changeSignatureEngine.ChangeSignatureAsync("Test.cs", "Add", new SignatureParameterSpec[] { new ExistingParameterSpec(1), new ExistingParameterSpec(0) });
        Assert.That(result.Changes, Is.Not.Empty, "ChangeSignature returned no changes.");
        return result.Changes["Test.cs"];
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ChangeSignature_FormattedSource_ByteExact(bool crlf)
    {
        SetSource(Src(crlf, CalcInput()));

        var content = await SwapAddParametersAsync();

        Assert.That(content, Is.EqualTo(Src(crlf, CalcExpected())));
    }

    [Test]
    public async Task ChangeSignature_StrayCrlfOnUntouchedLine_KeepsItsTerminator()
    {
        // Changed lines take the resolved EOL, not the majority one; Lf keeps this LF-majority mixed source's pinned expectation.
        _workspaceManager.EolModeOverride = EolMode.Lf;

        SetSource(WithStrayCrlf(Src(false, CalcInput()), CalcStray));

        var content = await SwapAddParametersAsync();

        Assert.That(content, Is.EqualTo(WithStrayCrlf(Src(false, CalcExpected()), CalcStray)));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ChangeSignature_Preserves_IrregularSpacingInUntouchedCode(bool crlf)
    {
        const string irregular = "    private   int   _other ;";
        SetSource(Src(crlf, CalcInput(irregular)));

        var content = await SwapAddParametersAsync();

        Assert.That(content, Is.EqualTo(Src(crlf, CalcExpected(irregular))));
    }

    // ---- MoveTypeToFileAsync / MoveAllTypesToFilesAsync ----

    private const string KeepStray = "        private int _other;";

    private static string[] SplitInput() =>
    [
        "using System;",
        "",
        "namespace Demo",
        "{",
        "    public class Keep",
        "    {",
        KeepStray,
        "    }",
        "",
        "    public class Moved",
        "    {",
        "        public Int32 Value;",
        "    }",
        "}",
        "",
    ];

    private static string[] SplitOrigExpected() =>
    [
        "using System;",
        "",
        "namespace Demo",
        "{",
        "    public class Keep",
        "    {",
        KeepStray,
        "    }",
        "}",
        "",
    ];

    private static string[] SplitNewExpected() =>
    [
        "using System;",
        "",
        "namespace Demo",
        "{",
        "    public class Moved",
        "    {",
        "        public Int32 Value;",
        "    }",
        "}",
        "",
    ]; // trailing "" element: the scaffolded file ends with exactly one EOL after the closing brace

    [TestCase(false)]
    [TestCase(true)]
    public async Task MoveTypeToFile_ByteExact(bool crlf)
    {
        SetSource(Src(crlf, SplitInput()));

        var result = await _typeStructureEngine.MoveTypeToFileAsync("Test.cs", "Moved");

        Assert.That(ValueOfKeyContaining(result, "Test.cs"), Is.EqualTo(Src(crlf, SplitOrigExpected())), "original file");
        Assert.That(ValueOfKeyContaining(result, "Moved.cs"), Is.EqualTo(Src(crlf, SplitNewExpected())), "new file");
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SplitTools_LeaveUntouchedSourceLayoutAsIs(bool allTypes)
    {
        const string irregular = "        public   int   Odd{get;set;}";
        SetSource(Src(false, SplitInput().Select(line => line == KeepStray ? irregular : line).ToArray()));

        var result = allTypes ? (await _engine.MoveAllTypesToFilesAsync("Test.cs")).Changes : await _typeStructureEngine.MoveTypeToFileAsync("Test.cs", "Moved");

        var expected = SplitOrigExpected().Select(line => line == KeepStray ? irregular : line).ToArray();
        Assert.That(ValueOfKeyContaining(result, "Test.cs"), Is.EqualTo(Src(false, expected)));
    }

    // The positional parameter list is the only use of both usings; neither may be dropped from the new file.
    [TestCase(false)]
    [TestCase(true)]
    public async Task SplitTools_PositionalRecord_KeepsUsingsOfItsParameterList(bool allTypes)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj",
        [
            ("Test.cs", Src(false,
            [
                "using Marks;",
                "using Kinds;",
                "",
                "namespace Demo",
                "{",
                "    public class Keep",
                "    {",
                "    }",
                "",
                "    public record Moved([property: Mark] Kind Value);",
                "}",
                "",
            ])),
            ("Support.cs", Src(false,
            [
                "namespace Marks { public sealed class MarkAttribute : System.Attribute { } }",
                "namespace Kinds { public enum Kind { A } }",
                "",
            ])),
        ]);
        _workspaceManager.SetTestSolution(solution);

        var result = allTypes ? (await _engine.MoveAllTypesToFilesAsync("Test.cs")).Changes : await _typeStructureEngine.MoveTypeToFileAsync("Test.cs", "Moved");

        var newText = ValueOfKeyContaining(result, "Moved.cs");
        Assert.That(newText, Does.Contain("using Marks;").And.Contain("using Kinds;"));
    }

    [Test]
    public async Task MoveTypeToFile_TargetFolder_PlacesNewFileThere()
    {
        SetSource(Src(false, SplitInput()));

        var result = await _typeStructureEngine.MoveTypeToFileAsync("Test.cs", "Moved", @"C:\proj\Sub");

        var newKeys = result.Keys.Select(k => (string)k).Where(k => k.Contains("Sub") && k.EndsWith("Moved.cs", StringComparison.Ordinal)).ToList();
        Assert.That(newKeys, Has.Count.EqualTo(1), "new file key under the target folder");
        Assert.That(ValueOfKeyContaining(result, "Test.cs"), Is.EqualTo(Src(false, SplitOrigExpected())), "original file");
    }

    [Test]
    public async Task MoveTypeToFile_KeepsDocComment()
    {
        SetSource(Src(false,
        [
            "using System;",
            "",
            "namespace Demo",
            "{",
            "    public class Keep",
            "    {",
            "    }",
            "",
            "    /// <summary>Moved type.</summary>",
            "    public class Moved",
            "    {",
            "        public int Value;",
            "    }",
            "}",
            "",
        ]));

        var result = await _typeStructureEngine.MoveTypeToFileAsync("Test.cs", "Moved");

        Assert.That(ValueOfKeyContaining(result, "Moved.cs"), Does.Match(@"/// <summary>Moved type\.</summary>\r?\n\s*public class Moved"), "new file keeps doc comment");
        Assert.That(ValueOfKeyContaining(result, "Test.cs"), Does.Not.Contain("/// <summary>Moved type.</summary>"), "original file");
    }

    [Test]
    public async Task MoveTypeToFile_KeepsAdjacentPlainCommentBlock()
    {
        SetSource(Src(false,
        [
            "using System;",
            "",
            "namespace Demo",
            "{",
            "    public class Keep",
            "    {",
            "    }",
            "",
            "    // First line of the block comment.",
            "    // Second line of the block comment.",
            "    public class Moved",
            "    {",
            "        public int Value;",
            "    }",
            "}",
            "",
        ]));

        var result = await _typeStructureEngine.MoveTypeToFileAsync("Test.cs", "Moved");

        Assert.That(ValueOfKeyContaining(result, "Moved.cs"), Does.Contain("// First line of the block comment."), "new file keeps the first comment line");
        Assert.That(ValueOfKeyContaining(result, "Moved.cs"), Does.Contain("// Second line of the block comment."), "new file keeps the second comment line");
        Assert.That(ValueOfKeyContaining(result, "Test.cs"), Does.Not.Contain("// First line of the block comment."), "original file");
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task MoveTypeToFile_DetachedPlainComment_StaysInSource(bool crlf, bool withFollowingType)
    {
        const string divider = "    // Detached comment, separated by a blank line.";
        SetSource(Src(crlf, DividerInput(divider, withFollowingType)));

        var result = await _typeStructureEngine.MoveTypeToFileAsync("Test.cs", "Moved");

        Assert.That(ValueOfKeyContaining(result, "Test.cs"), Is.EqualTo(Src(crlf, DividerKept(divider, withFollowingType))), "original file");
        Assert.That(ValueOfKeyContaining(result, "Moved.cs"), Does.Not.Contain(divider.Trim()), "new file");
    }

    // Keep, a detached comment, Moved and (when withFollowingType) Other.
    private static string[] DividerInput(string divider, bool withFollowingType)
    {
        List<string> lines =
        [
            "namespace Demo",
            "{",
            "    public class Keep",
            "    {",
            "    }",
            "",
            divider,
            "",
            "    public class Moved",
            "    {",
            "    }",
        ];
        if (withFollowingType)
        {
            lines.AddRange(["", "    public class Other", "    {", "    }"]);
        }

        lines.AddRange(["}", ""]);
        return [.. lines];
    }

    private static string[] DividerKept(string divider, bool withFollowingType)
    {
        List<string> lines = ["namespace Demo", "{", "    public class Keep", "    {", "    }", "", divider];
        if (withFollowingType)
        {
            lines.AddRange(["", "    public class Other", "    {", "    }"]);
        }

        lines.AddRange(["}", ""]);
        return [.. lines];
    }

    [TestCase("    // Section divider")]
    [TestCase("    /* Section divider */")]
    public async Task MoveAllTypesToFiles_DetachedComment_StaysInSource(string divider)
    {
        SetSource(Src(false, DividerInput(divider, withFollowingType: true)));

        var result = (await _engine.MoveAllTypesToFilesAsync("Test.cs")).Changes;

        Assert.That(ValueOfKeyContaining(result, "Test.cs"), Does.Contain(divider.Trim()), "original file");
        Assert.That(ValueOfKeyContaining(result, "Moved.cs"), Does.Not.Contain(divider.Trim()), "moved type file");
        Assert.That(ValueOfKeyContaining(result, "Other.cs"), Does.Not.Contain(divider.Trim()), "following type file");
    }

    [Test]
    public async Task MoveTypeToFile_AdjacentBlockComment_Moves()
    {
        SetSource(Src(false,
        [
            "namespace Demo;",
            "",
            "public class Keep",
            "{",
            "}",
            "",
            "/* About the moved type. */",
            "public class Moved",
            "{",
            "}",
            "",
        ]));

        var result = await _typeStructureEngine.MoveTypeToFileAsync("Test.cs", "Moved");

        Assert.That(ValueOfKeyContaining(result, "Moved.cs"), Does.Contain("/* About the moved type. */"), "new file");
        Assert.That(ValueOfKeyContaining(result, "Test.cs"), Does.Not.Contain("/* About the moved type. */"), "original file");
    }

    [Test]
    public async Task MoveTypeToFile_OnlyTypeBelowDetachedHeader_CommentStaysInSource()
    {
        SetSource(Src(false,
        [
            "namespace Demo;",
            "",
            "// Detached header note.",
            "",
            "public class Moved",
            "{",
            "}",
            "",
        ]));

        var result = await _typeStructureEngine.MoveTypeToFileAsync("Test.cs", "Moved");

        Assert.That(ValueOfKeyContaining(result, "Test.cs"), Does.Contain("// Detached header note."), "original file");
        Assert.That(ValueOfKeyContaining(result, "Moved.cs"), Does.Not.Contain("// Detached header note."), "new file");
    }

    [Test]
    public async Task MoveTypeToFile_DropsRegionDirective()
    {
        SetSource(Src(false,
        [
            "using System;",
            "",
            "namespace Demo",
            "{",
            "    public class Keep",
            "    {",
            "    }",
            "",
            "    #region X",
            "    public class Moved",
            "    {",
            "        public int Value;",
            "    }",
            "    #endregion",
            "}",
            "",
        ]));

        var result = await _typeStructureEngine.MoveTypeToFileAsync("Test.cs", "Moved");

        Assert.That(ValueOfKeyContaining(result, "Moved.cs"), Does.Not.Contain("#region X"), "new file drops the region directive");
    }

    [Test]
    public async Task MoveTypeToFile_UnusedUsings_AreNotCopied()
    {
        SetSource(Src(false,
        [
            "using System;",
            "using System.Collections.Generic;",
            "",
            "namespace Demo",
            "{",
            "    public class Keep",
            "    {",
            "    }",
            "",
            "    public class Moved",
            "    {",
            "        public Int32 Value;",
            "    }",
            "}",
            "",
        ]));

        var result = await _typeStructureEngine.MoveTypeToFileAsync("Test.cs", "Moved");

        var newText = ValueOfKeyContaining(result, "Moved.cs");
        Assert.That(newText, Does.Contain("using System;"), "used using is copied");
        Assert.That(newText, Does.Not.Contain("System.Collections.Generic"), "unused using is not copied");
        var origText = ValueOfKeyContaining(result, "Test.cs");
        Assert.That(origText, Does.Contain("using System;"), "original keeps System");
        Assert.That(origText, Does.Contain("using System.Collections.Generic;"), "original keeps Generic");
    }

    [Test]
    public async Task MoveTypeToFile_StrayCrlfOnUntouchedLine_KeepsItsTerminatorAndNewFileTakesDominantEol()
    {
        // Changed lines take the resolved EOL, not the majority one; Lf keeps this LF-majority mixed source's pinned expectation.
        _workspaceManager.EolModeOverride = EolMode.Lf;

        SetSource(WithStrayCrlf(Src(false, SplitInput()), KeepStray));

        var result = await _typeStructureEngine.MoveTypeToFileAsync("Test.cs", "Moved");

        Assert.That(ValueOfKeyContaining(result, "Test.cs"), Is.EqualTo(WithStrayCrlf(Src(false, SplitOrigExpected()), KeepStray)), "original file");
        Assert.That(ValueOfKeyContaining(result, "Moved.cs"), Is.EqualTo(Src(false, SplitNewExpected())), "new file");
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task MoveAllTypesToFiles_ByteExact(bool crlf)
    {
        SetSource(Src(crlf, SplitInput()));

        var result = (await _engine.MoveAllTypesToFilesAsync("Test.cs")).Changes;

        Assert.That(ValueOfKeyContaining(result, "Test.cs"), Is.EqualTo(Src(crlf, SplitOrigExpected())), "original file");
        Assert.That(ValueOfKeyContaining(result, "Moved.cs"), Is.EqualTo(Src(crlf, SplitNewExpected())), "new file");
    }

    [Test]
    public async Task MoveAllTypesToFiles_StrayCrlfOnUntouchedLine_KeepsItsTerminatorAndNewFileTakesDominantEol()
    {
        // Changed lines take the resolved EOL, not the majority one; Lf keeps this LF-majority mixed source's pinned expectation.
        _workspaceManager.EolModeOverride = EolMode.Lf;

        SetSource(WithStrayCrlf(Src(false, SplitInput()), KeepStray));

        var result = (await _engine.MoveAllTypesToFilesAsync("Test.cs")).Changes;

        Assert.That(ValueOfKeyContaining(result, "Test.cs"), Is.EqualTo(WithStrayCrlf(Src(false, SplitOrigExpected()), KeepStray)), "original file");
        Assert.That(ValueOfKeyContaining(result, "Moved.cs"), Is.EqualTo(Src(false, SplitNewExpected())), "new file");
    }

    // ---- ExtractInterfaceAsync (original file) ----

    private const string SvcStray = "        private int _other;";

    private static string[] SvcInput(string other = SvcStray) =>
    [
        "using System;",
        "",
        "namespace Demo",
        "{",
        "    public class Svc",
        "    {",
        other,
        "",
        "        public int Value { get; set; }",
        "",
        "        public void Run()",
        "        {",
        "        }",
        "    }",
        "}",
        "",
    ];

    private static string[] SvcExpected(string other = SvcStray) =>
    [
        "using System;",
        "",
        "namespace Demo",
        "{",
        "    public class Svc : ISvc",
        "    {",
        other,
        "",
        "        public int Value { get; set; }",
        "",
        "        public void Run()",
        "        {",
        "        }",
        "    }",
        "}",
        "",
    ];

    [TestCase(false)]
    [TestCase(true)]
    public async Task ExtractInterface_OriginalFile_ByteExact(bool crlf)
    {
        SetSource(Src(crlf, SvcInput()));

        var result = await _typeStructureEngine.ExtractInterfaceAsync("Test.cs", "Svc", "ISvc");

        Assert.That(ValueOfKeyContaining(result, "Test.cs"), Is.EqualTo(Src(crlf, SvcExpected())));
    }

    [Test]
    public async Task ExtractInterface_StrayCrlfOnUntouchedLine_KeepsItsTerminator()
    {
        // Changed lines take the resolved EOL, not the majority one; Lf keeps this LF-majority mixed source's pinned expectation.
        _workspaceManager.EolModeOverride = EolMode.Lf;

        SetSource(WithStrayCrlf(Src(false, SvcInput()), SvcStray));

        var result = await _typeStructureEngine.ExtractInterfaceAsync("Test.cs", "Svc", "ISvc");

        Assert.That(ValueOfKeyContaining(result, "Test.cs"), Is.EqualTo(WithStrayCrlf(Src(false, SvcExpected()), SvcStray)));
    }

    // ---- AddUsingDirectiveAsync with simplifyExisting (whole-document tail) ----

    [Test]
    public async Task AddUsingDirective_SimplifyExisting_StrayCrlfOnUntouchedLine_KeepsItsTerminator()
    {
        const string anchor = "        private int _other;";
        var source = WithStrayCrlf(Src(false, SvcInput()), anchor);
        // Changed lines take the resolved EOL, not the majority one; Lf keeps this LF-majority mixed source's pinned expectation.
        _workspaceManager.EolModeOverride = EolMode.Lf;

        SetSource(source);

        var result = await _engine.AddUsingDirectiveAsync("Test.cs", "System.Linq", simplifyExisting: true);

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        var expected = WithStrayCrlf(Src(false,
            "using System;",
            "using System.Linq;",
            "",
            "namespace Demo",
            "{",
            "    public class Svc",
            "    {",
            anchor,
            "",
            "        public int Value { get; set; }",
            "",
            "        public void Run()",
            "        {",
            "        }",
            "    }",
            "}",
            ""), anchor);
        Assert.That(result.UpdatedText, Is.EqualTo(expected));
    }
}
