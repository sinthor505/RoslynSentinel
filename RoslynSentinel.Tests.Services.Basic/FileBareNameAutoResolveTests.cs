using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// A bare file name (no directory part) that matches exactly one loaded document continues with that document in
/// ReadFile and GetFileOutline and carries a FileResolved finding. Two loaded files with that name are refused
/// as Ambiguous with both paths, and each path succeeds. Every test calls the real tool entry point.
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
        var result = await _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: "Unique.cs");

        Assert.That(ServiceError.IsError(result), Is.False);
        var data = (FileSourceResult)result;
        Assert.That(data.FilePath, Does.EndWith(Path.Combine("Helpers", "Unique.cs")));
        Assert.That(data.Source, Does.Contain("class Unique"));
        Assert.That(data.OtherData, Has.Some.Matches<OtherDataItem>(f => f.Source == "FileResolved" && f.Message.Contains("Unique.cs")));
    }

    [Test]
    public async Task GetFileOutline_UniqueBareName_ResolvesToTheLoadedFileAndCarriesFileResolvedFinding()
    {
        var result = await _tools.WorkspaceReadNavigation.GetFileOutline(reason: "test message", filePath: "Unique.cs", containingType: null, kind: RoslynSentinel.Engines.Core.Vocabulary.ListAllKind.all);

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(result.Types, Is.Not.Empty);
        Assert.That(result.OtherData, Has.Some.Matches<OtherDataItem>(f => f.Source == "FileResolved" && f.Message.Contains("Unique.cs")));
    }

    [Test]
    public async Task GetMethodSource_UniqueBareName_ResolvesToTheLoadedFileAndCarriesFileResolvedFinding()
    {
        var result = await _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: "Unique.cs", methodName: "Value");

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(result.Source, Does.Contain("Value"));
        Assert.That(result.OtherData, Has.Some.Matches<OtherDataItem>(f => f.Source == "FileResolved" && f.Message.Contains("Unique.cs")));
    }

    [Test]
    public async Task ReadFile_AmbiguousBareName_EachCandidateSucceedsAsync()
    {
        await AssertEachCandidateSucceedsAsync(filePath => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: filePath));
    }

    [Test]
    public async Task GetFileOutline_AmbiguousBareName_EachCandidateSucceedsAsync()
    {
        await AssertEachCandidateSucceedsAsync(async filePath => await _tools.WorkspaceReadNavigation.GetFileOutline(reason: "test message", filePath: filePath, containingType: null, kind: RoslynSentinel.Engines.Core.Vocabulary.ListAllKind.all));
    }

    [Test]
    public async Task ReadFileMember_AmbiguousBareName_EachCandidateSucceedsAsync()
    {
        await AssertEachCandidateSucceedsAsync(filePath => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: filePath, memberName: "Dup"));
    }

    [Test]
    public async Task GetMethodSource_AmbiguousBareName_RefusesWithBothCandidatesAsync()
    {
        var refused = await ServiceError.ExpectAsync(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: "Dup.cs", methodName: "Value"));

        AssertCandidates(refused);
    }

    private IReadOnlyList<string> AssertCandidates(ResultError refused)
    {
        Assert.That(refused.ErrorCode, Is.EqualTo(FailureCode.Ambiguous), refused.Message);
        var fact = refused.Facts.OfType<RoslynSentinel.Common.EngineHints.AmbiguousPathHint>().Single();
        Assert.That(fact.RequestedName, Is.EqualTo("Dup.cs"));
        Assert.That(fact.CandidatePaths, Is.EquivalentTo(new[] { Path.Combine(_root, "Helpers", "Dup.cs"), Path.Combine(_root, "Other", "Dup.cs") }));
        return fact.CandidatePaths;
    }

    private async Task AssertEachCandidateSucceedsAsync(Func<string, Task<object>> callAsync)
    {
        var refused = await ServiceError.ExpectAsync(() => callAsync("Dup.cs"));

        foreach (var candidate in AssertCandidates(refused))
        {
            Assert.That(ServiceError.IsError(await callAsync(candidate)), Is.False);
        }
    }
}
