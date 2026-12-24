using Microsoft.CodeAnalysis.CSharp;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Tests.Engines.Basic;

public class EolUtilitiesTests
{
       [Test]
    public void DetectDominantEol_ReturnsLf_ForLfDominantText()
    {
        var content = "namespace Scratch;\n\npublic class ScratchCrlf\n{\n    public void DoWork()\n    {\n    }\n}\n";
        var sourceText = Microsoft.CodeAnalysis.Text.SourceText.From(content);
        var dominant = EolUtilities.DetectDominantEol(sourceText);
        Assert.That(dominant, Is.EqualTo("\n"));
    }

    [TestCase("a\rb\rc\r", "\n", TestName = "DetectNormalizableEol_CrOnly_ReturnsLf")]
    [TestCase("a\nb\nc\n", "\n", TestName = "DetectNormalizableEol_Lf_ReturnsLf")]
    [TestCase("a\r\nb\r\nc\r\n", "\r\n", TestName = "DetectNormalizableEol_Crlf_ReturnsCrlf")]
    [TestCase("a\r\nb\r\nc\n", "\r\n", TestName = "DetectNormalizableEol_MixedCrlfDominant_ReturnsCrlf")]
    [TestCase("a\nb\nc\r\n", "\n", TestName = "DetectNormalizableEol_MixedLfDominant_ReturnsLf")]
    public void DetectNormalizableEol_ReturnsOnlyLfOrCrlf(string content, string expected)
    {
        var result = EolUtilities.DetectNormalizableEol(Microsoft.CodeAnalysis.Text.SourceText.From(content));

        Assert.That(result, Is.EqualTo(expected));
        Assert.That(result, Is.AnyOf("\n", "\r\n"));
    }

    [TestCase(0x2028, TestName = "DetectNormalizableEol_LineSeparatorU2028_ReturnsLf")]
    [TestCase(0x0085, TestName = "DetectNormalizableEol_NextLineU0085_ReturnsLf")]
    public void DetectNormalizableEol_UnicodeLineTerminator_ReturnsLf(int terminatorCodePoint)
    {
        // Built from a code point so the terminator cannot be altered by an encoding round trip of this file.
        var terminator = ((char)terminatorCodePoint).ToString();
        var text = Microsoft.CodeAnalysis.Text.SourceText.From("a" + terminator + "b" + terminator + "c" + terminator);

        Assert.That(EolUtilities.DetectDominantEol(text), Is.EqualTo(terminator), "Precondition: the dominant EOL is the unusual terminator.");
        Assert.That(EolUtilities.DetectNormalizableEol(text), Is.EqualTo("\n"));
    }

    [Test]
    public void DetectNormalizableEol_EmptyText_ReturnsAnAcceptedStyle()
    {
        var result = EolUtilities.DetectNormalizableEol(Microsoft.CodeAnalysis.Text.SourceText.From(string.Empty));

        Assert.That(result, Is.EqualTo(Environment.NewLine == "\r\n" ? "\r\n" : "\n"));
    }

    [Test]
    public void DetectDominantEol_String_CrlfLfTie_ReturnsCrlf()
    {
        Assert.That(EolUtilities.DetectDominantEol("a\r\nb\nc"), Is.EqualTo("\r\n"));
    }

    [Test]
    public void DetectDominantEol_String_MoreLoneCrThanLf_ReturnsCr()
    {
        // One LF and three lone CR characters.
        Assert.That(EolUtilities.DetectDominantEol("a\nb\rc\rd\re"), Is.EqualTo("\r"));
    }

    [Test]
    public void DetectDominantEol_String_NoLineBreaks_ReturnsEnvironmentNewLine()
    {
        Assert.That(EolUtilities.DetectDominantEol("no line breaks"), Is.EqualTo(Environment.NewLine));
    }

    [Test]
    public void DetectDominantEol_SourceText_LfLineFirst_CrlfTie_ReturnsCrlf()
    {
        var text = Microsoft.CodeAnalysis.Text.SourceText.From("a\nb\r\n");

        Assert.That(EolUtilities.DetectDominantEol(text), Is.EqualTo("\r\n"));
    }

    [Test]
    public void DetectDominantEol_SourceText_CrlfLineFirst_LfTie_ReturnsCrlf()
    {
        var text = Microsoft.CodeAnalysis.Text.SourceText.From("a\r\nb\n");

        Assert.That(EolUtilities.DetectDominantEol(text), Is.EqualTo("\r\n"));
    }

    [Test]
    public void EolCounts_DominantTerminator_NoLineBreaks_ReturnsEnvironmentNewLine()
    {
        Assert.That(new EolCounts(0, 0, 0).DominantTerminator, Is.EqualTo(Environment.NewLine));
    }

    [TestCase(2, 1, 0, "\r\n", TestName = "EolCounts_DominantTerminator_CrlfDominant_ReturnsCrlf")]
    [TestCase(0, 3, 1, "\n", TestName = "EolCounts_DominantTerminator_LfDominant_ReturnsLf")]
    [TestCase(0, 1, 3, "\r", TestName = "EolCounts_DominantTerminator_CrDominant_ReturnsCr")]
    public void EolCounts_DominantTerminator_FollowsDominantStyle(int crlf, int lf, int cr, string expected)
    {
        Assert.That(new EolCounts(crlf, lf, cr).DominantTerminator, Is.EqualTo(expected));
    }

    [Test]
    public async Task ReplaceNodeFormattedAsync_PreservesLfDominant_ForLfFixture()
    {
        var lfContent = "namespace Scratch;\n\npublic class ScratchCrlf2\n{\n    public void DoWork()\n    {\n    }\n}\n";
        var workspace = new Microsoft.CodeAnalysis.AdhocWorkspace();
        var projectId = Microsoft.CodeAnalysis.ProjectId.CreateNewId();
        var solution = workspace.CurrentSolution
            .AddProject(projectId, "Test", "Test", Microsoft.CodeAnalysis.LanguageNames.CSharp)
            .AddMetadataReference(projectId, Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(typeof(object).Assembly.Location));
        var documentId = Microsoft.CodeAnalysis.DocumentId.CreateNewId(projectId);
        solution = solution.AddDocument(documentId, "ScratchCrlf2.cs", lfContent);
        var document = solution.GetDocument(documentId)!;
        var root = await document.GetSyntaxRootAsync();
        var classDecl = root!.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>().First();
        var method = classDecl.Members.OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>().First();
        var newMethod = method.WithModifiers(Microsoft.CodeAnalysis.CSharp.SyntaxFactory.TokenList(Microsoft.CodeAnalysis.CSharp.SyntaxFactory.Token(Microsoft.CodeAnalysis.CSharp.SyntaxKind.PrivateKeyword).WithTrailingTrivia(Microsoft.CodeAnalysis.CSharp.SyntaxFactory.Space)));
        var result = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, method, newMethod, EolUtilities.DetectDominantEol(await document.GetTextAsync()));
        var crlfCount = System.Text.RegularExpressions.Regex.Matches(result, "\r\n").Count;
        var bareLfCount = System.Text.RegularExpressions.Regex.Matches(result, "(?<!\r)\n").Count;
        Assert.That(crlfCount, Is.Zero, $"Expected 0 CRLF but found {crlfCount}. Bare LF count: {bareLfCount}. Result: {result}");
    }
       [Test]
    public async Task ReplaceNodeFormattedAsync_WithEditorConfigCrlf_StillPreservesLfDominant()
    {
        var lfContent = "namespace Scratch;\n\npublic class ScratchCrlf3\n{\n    public void DoWork()\n    {\n    }\n}\n";
        var workspace = new Microsoft.CodeAnalysis.AdhocWorkspace();
        var projectId = Microsoft.CodeAnalysis.ProjectId.CreateNewId();
        var solution = workspace.CurrentSolution
            .AddProject(projectId, "Test", "Test", Microsoft.CodeAnalysis.LanguageNames.CSharp)
            .AddMetadataReference(projectId, Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(typeof(object).Assembly.Location))
            .AddAnalyzerConfigDocument(Microsoft.CodeAnalysis.DocumentId.CreateNewId(projectId), ".editorconfig", Microsoft.CodeAnalysis.Text.SourceText.From("root = true\n[*.cs]\nend_of_line = crlf\n"), filePath: "C:/fake/.editorconfig");
        var documentId = Microsoft.CodeAnalysis.DocumentId.CreateNewId(projectId);
        solution = solution.AddDocument(documentId, "ScratchCrlf3.cs", lfContent, filePath: "C:/fake/ScratchCrlf3.cs");
        var document = solution.GetDocument(documentId)!;
        var root = await document.GetSyntaxRootAsync();
        var classDecl = root!.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>().First();
        var method = classDecl.Members.OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>().First();
        var newMethod = method.WithModifiers(Microsoft.CodeAnalysis.CSharp.SyntaxFactory.TokenList(Microsoft.CodeAnalysis.CSharp.SyntaxFactory.Token(Microsoft.CodeAnalysis.CSharp.SyntaxKind.PrivateKeyword).WithTrailingTrivia(Microsoft.CodeAnalysis.CSharp.SyntaxFactory.Space)));
        var result = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, method, newMethod, EolUtilities.DetectDominantEol(await document.GetTextAsync()));
        var crlfCount = System.Text.RegularExpressions.Regex.Matches(result, "\r\n").Count;
        var bareLfCount = System.Text.RegularExpressions.Regex.Matches(result, "(?<!\r)\n").Count;
        Assert.That(crlfCount, Is.Zero, $"Expected 0 CRLF but found {crlfCount}. Bare LF count: {bareLfCount}. Result: {result}");
    }
       [Test]
    public async Task ReplaceNodeFormattedAsync_PreservesCrlfDominant_ForCrlfFixture()
    {
        var crlfContent = "namespace Scratch;\r\n\r\npublic class ScratchCrlf4\r\n{\r\n    public void DoWork()\r\n    {\r\n    }\r\n}\r\n";
        var workspace = new Microsoft.CodeAnalysis.AdhocWorkspace();
        var projectId = Microsoft.CodeAnalysis.ProjectId.CreateNewId();
        var solution = workspace.CurrentSolution
            .AddProject(projectId, "Test", "Test", Microsoft.CodeAnalysis.LanguageNames.CSharp)
            .AddMetadataReference(projectId, Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(typeof(object).Assembly.Location));
        var documentId = Microsoft.CodeAnalysis.DocumentId.CreateNewId(projectId);
        solution = solution.AddDocument(documentId, "ScratchCrlf4.cs", crlfContent);
        var document = solution.GetDocument(documentId)!;
        var root = await document.GetSyntaxRootAsync();
        var classDecl = root!.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>().First();
        var method = classDecl.Members.OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>().First();
        var newMethod = method.WithModifiers(Microsoft.CodeAnalysis.CSharp.SyntaxFactory.TokenList(Microsoft.CodeAnalysis.CSharp.SyntaxFactory.Token(Microsoft.CodeAnalysis.CSharp.SyntaxKind.PrivateKeyword).WithTrailingTrivia(Microsoft.CodeAnalysis.CSharp.SyntaxFactory.Space)));
        var result = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, method, newMethod, EolUtilities.DetectDominantEol(await document.GetTextAsync()));
        var crlfCount = System.Text.RegularExpressions.Regex.Matches(result, "\r\n").Count;
        var bareLfCount = System.Text.RegularExpressions.Regex.Matches(result, "(?<!\r)\n").Count;
        Assert.That(bareLfCount, Is.Zero, $"Expected 0 bare LF but found {bareLfCount}. CRLF count: {crlfCount}. Result: {result}");
    }

    [TestCase("a\r\nb\r\nc\r\n", TestName = "DescribeMixedLineEndings_UniformCrlf_ReturnsNull")]
    [TestCase("a\nb\nc\n", TestName = "DescribeMixedLineEndings_UniformLf_ReturnsNull")]
    [TestCase("", TestName = "DescribeMixedLineEndings_EmptyText_ReturnsNull")]
    [TestCase("no line break", TestName = "DescribeMixedLineEndings_NoLineBreaks_ReturnsNull")]
    public void DescribeMixedLineEndings_SingleStyleOrNoBreaks_ReturnsNull(string text)
    {
        Assert.That(EolUtilities.DescribeMixedLineEndings(text), Is.Null);
    }

    [Test]
    public void DescribeMixedLineEndings_TwoCrlfThenLf_ReportsCountsAndMismatchedLine()
    {
        var message = EolUtilities.DescribeMixedLineEndings("a\r\nb\r\nc\nd\r\n");

        Assert.That(message, Is.Not.Null);
        Assert.That(message!, Does.Contain("3 CRLF, 1 LF"));
        Assert.That(message!, Does.Contain("(CRLF): 3"));
    }

    [Test]
    public void DescribeMixedLineEndings_MoreThanTwentyMismatches_TruncatesListWithMoreSuffix()
    {
        // 30 CRLF lines then 25 LF lines: CRLF dominates, so LF lines 31-55 are the mismatches.
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < 30; i++)
        {
            text.Append("crlf line\r\n");
        }

        for (int i = 0; i < 25; i++)
        {
            text.Append("lf line\n");
        }

        var message = EolUtilities.DescribeMixedLineEndings(text.ToString());

        Assert.That(message, Is.Not.Null);
        Assert.That(
            message!,
            Does.Contain("(CRLF): 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50 (+5 more)."));
    }

    [Test]
    public void DescribeLineEndings_UniformCrlf_ReportsCountUniformStyleAndFinalNewline()
    {
        var text = "a\r\nb\r\nc\r\n";

        var description = EolUtilities.DescribeLineEndings(text);

        Assert.That(description, Does.Contain("CRLF=3"));
        Assert.That(description, Does.Contain("uniform CRLF"));
        Assert.That(description, Does.Contain("final newline: yes"));
    }

    [Test]
    public void DescribeLineEndings_MixedStyles_ReportsCountsDominantStyleAndUnmatchedLine()
    {
        var description = EolUtilities.DescribeLineEndings("a\r\nb\nc\r\n");

        Assert.That(description, Is.EqualTo("Line endings: CRLF=2, LF=1, CR=0; dominant CRLF; final newline: yes; lines not ending in CRLF: 2"));
    }

    [Test]
    public void DescribeLineEndings_NoTrailingNewline_ReportsFinalNewlineNo()
    {
        var description = EolUtilities.DescribeLineEndings("a\r\nb");

        Assert.That(description, Does.Contain("final newline: no"));
    }

    [TestCase("", TestName = "DescribeLineEndings_EmptyText_ReportsNoLineBreaks")]
    [TestCase("no line breaks", TestName = "DescribeLineEndings_NoLineBreaks_ReportsNoLineBreaks")]
    public void DescribeLineEndings_NoLineBreaks_ReportsNone(string text)
    {
        Assert.That(EolUtilities.DescribeLineEndings(text), Is.EqualTo("Line endings: none (no line breaks)"));
    }

    [Test]
    public void AnnotateLineEndings_MixedTerminators_MarksEachLineAndUnterminatedLastLine()
    {
        var newline = Environment.NewLine;

        var annotated = EolUtilities.AnnotateLineEndings("a\r\nb\nc\rd");

        Assert.That(annotated, Is.EqualTo($"a<CRLF>{newline}b<LF>{newline}c<CR>{newline}d<EOF>{newline}"));
        Assert.That(annotated.Replace(newline, string.Empty), Does.Not.Contain("\r").And.Not.Contain("\n"));
    }
}
