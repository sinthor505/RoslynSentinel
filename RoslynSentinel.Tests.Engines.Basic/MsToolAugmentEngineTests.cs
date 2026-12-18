using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ErrorVocabulary;

using RoslynSentinel.Engines.Basic.SmallRefactors;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
[Category("MsAugmentResult")] // sentinel:auto-category
[Category("MsToolAugmentEngine")] // sentinel:auto-category
public class MsToolAugmentEngineTests
{
    private FakeWorkspaceManager _mgr = null!;
    private MsToolAugmentEngine _engine = null!;

    [SetUp]
    public void SetUp()
    {
        _mgr = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestEngines.MsToolAugmentEngine(_mgr);
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj",
            [("Other.cs", "public class Other {}")]));
    }

    [TearDown]
    public void TearDown()
    {
        _mgr?.Dispose();
    }

    [Test]
    public async Task EncapsulateFieldSafe_UnknownFile_ThrowsNotFound()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.EncapsulateFieldSafeAsync("NoSuchFile.cs", "MyClass", "_field"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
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
    public async Task EncapsulateFieldSafeAsync_NonExistentFile_ThrowsNotFound()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.EncapsulateFieldSafeAsync("NonExistent.cs", "MyField"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound), "error should be NotFound code");
    }

    [Test]
    public async Task SortAndDeduplicateUsings_BareFileName_WritesTheRealFileAsync()
    {
        using var workspace = InMemoryWorkspace.Create(("Sub/Target.cs", "using System;\r\nusing System;\r\n\r\npublic class Target { }\r\n"));
        workspace.Manager.SolutionPath = workspace.PathOf("Test.sln");
        var engine = Support.Basic.TestEngines.MsToolAugmentEngine(workspace.Manager);

        var result = await engine.SortAndDeduplicateUsingsAsync("Target.cs");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.WrittenToDisk, Is.True, result.ErrorCode);
            Assert.That(workspace.ReadText("Sub/Target.cs"), Is.EqualTo(result.UpdatedContent));
            Assert.That(workspace.Manager.CurrentSolution!.GetDocumentIdsWithFilePath(workspace.PathOf("Target.cs")), Is.Empty);
            Assert.That(result.OtherData, Has.Some.Matches<RoslynSentinel.Common.OtherDataItem>(item => item.Source == RoslynSentinel.Common.OtherDataItem.Sources.FileResolved));
        }
    }
}
