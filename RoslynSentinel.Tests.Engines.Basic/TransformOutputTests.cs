using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
[Category("MsToolAugmentEngine")]
public class TransformOutputTests
{
    private FakeWorkspaceManager _mgr = null!;

    [SetUp]
    public void SetUp() => _mgr = FakeWorkspaceManager.ReadWrite();

    [TearDown]
    public void TearDown() => _mgr?.Dispose();

    private void SetSource(string source) =>
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", source)]));

    private BasicRefactoringEngine RefactoringEngine() =>
        Support.Basic.TestEngines.BasicRefactoringEngine(_mgr, NullLogger<BasicRefactoringEngine>.Instance, Support.Basic.TestEngines.SentinelConfiguration());

    [Test]
    public async Task PreviewRenameImpact_TextResolvesToALongerName_ThrowsNotFound()
    {
        SetSource("class C { void M() { int CounterTotal = 0; } }");
        var engine = Support.Basic.TestEngines.DiscoveryEngine(_mgr);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await engine.PreviewRenameImpactAsync("Test.cs", "Counter"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task ConvertStringFormat_AlignmentItem_KeepsArgumentAndAlignment()
    {
        SetSource("class C { string M(int x) => string.Format(\"[{0,5}|{0,-3:X}]\", x); }");
        var engine = Support.Basic.TestEngines.MsToolAugmentEngine(_mgr);

        var result = await engine.ConvertStringFormatToInterpolatedSmartAsync("Test.cs", "string.Format(");

        var interpolations = CSharpSyntaxTree.ParseText(result.UpdatedContent!).GetRoot()
            .DescendantNodes().OfType<InterpolationSyntax>().ToList();
        Assert.Multiple(() =>
        {
            Assert.That(interpolations.Select(i => i.Expression.ToString()), Is.EqualTo(new[] { "x", "x" }));
            Assert.That(interpolations.Select(i => i.AlignmentClause?.Value.ToString()), Is.EqualTo(new[] { "5", "-3" }));
            Assert.That(interpolations.Select(i => i.FormatClause?.FormatStringToken.Text), Is.EqualTo(new[] { null, "X" }));
        });
    }

    [Test]
    public async Task SortAndDeduplicateUsings_StaticAndAliasForms_AreNotDuplicates()
    {
        SetSource("using System;\nusing System;\nusing System.Math;\nusing static System.Math;\nusing M = System.Math;\n\nclass C { }\n");
        var engine = Support.Basic.TestEngines.MsToolAugmentEngine(_mgr);

        var result = await engine.SortAndDeduplicateUsingsAsync("Test.cs", writeToFile: false);

        Assert.Multiple(() =>
        {
            Assert.That(result.RemovedDuplicates, Is.EqualTo(1));
            Assert.That(CSharpSyntaxTree.ParseText(result.UpdatedContent).GetCompilationUnitRoot().Usings, Has.Count.EqualTo(4));
        });
    }

    [Test]
    public async Task UpdateXmlDocs_NoDocComment_GeneratesDocCommentTrivia()
    {
        SetSource("class C\r\n{\r\n    // keep\r\n    int Add(int a, int b) => a + b;\r\n}\r\n");

        var result = await RefactoringEngine().UpdateXmlDocsFromSignatureAsync("Test.cs", "Add");

        Assert.That(ParamNames(result.UpdatedText!), Is.EqualTo(new[] { "a", "b" }));
        Assert.That(CSharpSyntaxTree.ParseText(result.UpdatedText!).GetDiagnostics(), Is.Empty);
    }

    [Test]
    public async Task UpdateXmlDocs_StaleAndMissingParams_RewritesDocCommentLines()
    {
        SetSource("class C\r\n{\r\n    /// <summary>Adds.</summary>\r\n    /// <param name=\"old\">Gone.</param>\r\n    int Add(int a) => a;\r\n}\r\n");

        var result = await RefactoringEngine().UpdateXmlDocsFromSignatureAsync("Test.cs", "Add");

        Assert.That(ParamNames(result.UpdatedText!), Is.EqualTo(new[] { "a" }));
        Assert.That(CSharpSyntaxTree.ParseText(result.UpdatedText!).GetDiagnostics(), Is.Empty);
    }

    private static List<string> ParamNames(string source)
    {
        var method = CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
        return method.GetLeadingTrivia()
            .Select(t => t.GetStructure())
            .OfType<DocumentationCommentTriviaSyntax>()
            .SelectMany(d => d.DescendantNodes().OfType<XmlNameAttributeSyntax>())
            .Select(a => a.Identifier.Identifier.Text)
            .ToList();
    }
}
