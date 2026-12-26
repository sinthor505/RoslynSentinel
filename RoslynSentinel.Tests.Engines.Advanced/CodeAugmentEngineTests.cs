using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ErrorVocabulary;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("MsAugmentResult")] // sentinel:auto-category
[Category("MsToolAugmentEngine")] // sentinel:auto-category
public class MsToolAugmentEngineTests
{
    private FakeWorkspaceManager _mgr = null!;
    private CodeAugmentEngine _engine = null!;

    [SetUp]
    public void SetUp()
    {
        _mgr = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Advanced.TestEnginesAdvanced.CodeAugmentEngine(_mgr);
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj",
            [("Other.cs", "public class Other {}")]));
    }

    [TearDown]
    public void TearDown()
    {
        _mgr?.Dispose();
    }

    [Test]
    public async Task FormatDocumentSafe_UnknownFile_ThrowsNotFound()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.FormatDocumentSafeAsync("NoSuchFile.cs"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task SortAndDeduplicateUsings_UnknownFile_ThrowsNotFound()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.SortAndDeduplicateUsingsAsync("NoSuchFile.cs"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task SortAndDeduplicateUsings_BareFileName_WritesTheRealFileAsync()
    {
        using var workspace = InMemoryWorkspace.Create(("Sub/Target.cs", "using System;\r\nusing System;\r\n\r\npublic class Target { }\r\n"));
        workspace.Manager.SolutionPath = workspace.PathOf("Test.sln");
        var engine = Support.Advanced.TestEnginesAdvanced.CodeAugmentEngine(workspace.Manager);

        var result = await engine.SortAndDeduplicateUsingsAsync("Target.cs");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.WrittenToDisk, Is.True, result.ErrorCode);
            Assert.That(workspace.ReadText("Sub/Target.cs"), Is.EqualTo(result.UpdatedContent));
            Assert.That(workspace.Manager.CurrentSolution!.GetDocumentIdsWithFilePath(workspace.PathOf("Target.cs")), Is.Empty);
            Assert.That(result.OtherData, Has.Some.Matches<RoslynSentinel.Common.ResultContract.OtherDataItem>(item => item.Source == RoslynSentinel.Common.ResultContract.OtherDataItem.Sources.FileResolved));
        }
    }

    [Test]
    public async Task ExtractConstantSafe_SnippetMatchesNothing_ThrowsNotFound()
    {
        var path = Path.Combine(Path.GetTempPath(), $"extract-constant-miss-{Guid.NewGuid():N}.cs");
        await File.WriteAllTextAsync(path, "public class Holder\n{\n    public void Run()\n    {\n        var x = 1;\n        System.Console.WriteLine(x);\n    }\n}\n");
        try
        {
            var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.ExtractConstantSafeAsync(path, "no such text anywhere", "MyConst"));
            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task SortAndDeduplicateUsings_StaticAndAliasForms_AreNotDuplicates()
    {
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj",
            [("Test.cs", "using System;\nusing System;\nusing System.Math;\nusing static System.Math;\nusing M = System.Math;\n\nclass C { }\n")]));

        var result = await _engine.SortAndDeduplicateUsingsAsync("Test.cs", writeToFile: false);
        var root = (Microsoft.CodeAnalysis.CSharp.Syntax.CompilationUnitSyntax)Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(result.UpdatedContent).GetRoot();

        Assert.Multiple(() =>
        {
            Assert.That(result.RemovedDuplicates, Is.EqualTo(1));
            Assert.That(root.Usings, Has.Count.EqualTo(4));
        });
    }

    [Test]
    public async Task ExtractConstantSafe_InvalidIdentifier_ReturnsInvalidArgument()
    {
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj",
            [("Entity.cs", "public class Entity\n{\n    public string Name() { return \"hello\"; }\n}\n")]));

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await _engine.ExtractConstantSafeAsync("Entity.cs", "\"hello\"", "1bad"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }
}
