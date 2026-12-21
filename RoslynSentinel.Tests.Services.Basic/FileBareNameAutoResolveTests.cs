using RoslynSentinel.Common;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// A bare file name (no directory part) that matches exactly one loaded document continues with that document in
/// ReadFile and GetFileOutline and carries a FileResolved finding. Two loaded files with that name keep the
/// FileNotFound error, which lists both paths. Every test calls the real tool entry point.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")] // sentinel:auto-category
public class FileBareNameAutoResolveTests
{
    private const string UniqueSource = "class Unique { public int Value() => 1; }";
    private const string DupSource = "class Dup { }";

    private string _root = "";
    private FakeWorkspaceManager _workspaceManager = null!;
    private WorkspaceServiceSet _tools = null!;

    [SetUp]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), "fbn_" + Guid.NewGuid().ToString("N"));
        _workspaceManager = FakeWorkspaceManager.ReadOnly();
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj",
            Path.Combine(_root, "TestProj.csproj"),
            [
                ("Unique.cs", UniqueSource, Path.Combine(_root, "Helpers", "Unique.cs")),
                ("Dup.cs", DupSource, Path.Combine(_root, "Helpers", "Dup.cs")),
                ("Dup.cs", DupSource, Path.Combine(_root, "Other", "Dup.cs")),
            ]));
        _tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    [Test]
    public async Task ReadFile_UniqueBareName_ResolvesToTheLoadedFileAndCarriesFileResolvedFinding()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: "Unique.cs"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var data = (FileSourceResult)result.SuccessData!;
        Assert.That(data.FilePath, Does.EndWith(Path.Combine("Helpers", "Unique.cs")));
        Assert.That(data.Source, Does.Contain("class Unique"));
        Assert.That(data.OtherData, Has.Some.Matches<OtherDataItem>(f => f.Source == "FileResolved" && f.Message.Contains("Unique.cs")));
    }

    [Test]
    public async Task GetFileOutline_UniqueBareName_ResolvesToTheLoadedFileAndCarriesFileResolvedFinding()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetFileOutline(reason: "test message", filePath: "Unique.cs", containingType: null, kind: RoslynSentinel.Common.ListAllKind.all));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData!.Types, Is.Not.Empty);
        Assert.That(result.SuccessData!.OtherData, Has.Some.Matches<OtherDataItem>(f => f.Source == "FileResolved" && f.Message.Contains("Unique.cs")));
    }

    [Test]
    public async Task GetMethodSource_UniqueBareName_ResolvesToTheLoadedFileAndCarriesFileResolvedFinding()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: "Unique.cs", methodName: "Value"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData!.Source, Does.Contain("Value"));
        Assert.That(result.SuccessData!.OtherData, Has.Some.Matches<OtherDataItem>(f => f.Source == "FileResolved" && f.Message.Contains("Unique.cs")));
    }

    [Test]
    public async Task ReadFile_AmbiguousBareName_ReturnsFileNotFoundListingBothPaths()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: "Dup.cs"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo("NotFound"));
        Assert.That(result.ErrorData!.Message, Does.Contain(Path.Combine(_root, "Helpers", "Dup.cs")));
        Assert.That(result.ErrorData!.Message, Does.Contain(Path.Combine(_root, "Other", "Dup.cs")));
    }

    [Test]
    public async Task GetFileOutline_AmbiguousBareName_ReturnsFileNotFoundListingBothPaths()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetFileOutline(reason: "test message", filePath: "Dup.cs", containingType: null, kind: RoslynSentinel.Common.ListAllKind.all));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo("NotFound"));
        Assert.That(result.ErrorData!.Message, Does.Contain(Path.Combine(_root, "Helpers", "Dup.cs")));
        Assert.That(result.ErrorData!.Message, Does.Contain(Path.Combine(_root, "Other", "Dup.cs")));
    }
}
