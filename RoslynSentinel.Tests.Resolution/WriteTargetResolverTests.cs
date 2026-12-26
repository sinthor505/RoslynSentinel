using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Resolution;

// plan_resolver_writing_tools Step 1: WriteTargetResolver continues a bare file name that is the only loaded file with
// that name, with a FileResolved finding, and returns every other path as ResolveFromWire built it. Asserts the typed
// Path and Finding fields, never message text.
[TestFixture]
public sealed class WriteTargetResolverTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "WriteTargetResolverRoot");

    private FakeWorkspaceManager _workspaceManager = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _workspaceManager.SolutionPath = Path.Combine(Root, "Test.sln");
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private static string Abs(params string[] segments) => Path.Combine([Root, .. segments]);

    private void LoadFiles(params string[][] relativePaths)
    {
        var documents = relativePaths
            .Select(segments => (name: segments[^1], content: "class C { }", filePath: Abs(segments)))
            .ToArray();
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", Abs("TestProj.csproj"), documents));
    }

    [Test]
    public async Task BareNameOfUniqueFileInSubfolder_ReturnsRealPathAndFinding()
    {
        LoadFiles(["Sub", "Target.cs"], ["Other.cs"]);

        var result = await WriteTargetResolver.ResolveAsync(_workspaceManager, "Target.cs", CancellationToken.None);

        Assert.That(result.Path.Absolute, Is.EqualTo(Abs("Sub", "Target.cs")));
        Assert.That(result.Finding, Is.Not.Null);
        Assert.That(result.Finding!.Source, Is.EqualTo(OtherDataItem.Sources.FileResolved));
        Assert.That(result.Finding.Severity, Is.EqualTo(FindingSeverity.Info));
    }

    [Test]
    public async Task ExactPath_ReturnsSameWithoutFinding()
    {
        LoadFiles(["Sub", "Target.cs"]);

        var result = await WriteTargetResolver.ResolveAsync(_workspaceManager, Abs("Sub", "Target.cs"), CancellationToken.None);

        Assert.That(result.Path.Absolute, Is.EqualTo(Abs("Sub", "Target.cs")));
        Assert.That(result.Finding, Is.Null);
    }

    [Test]
    public async Task BareNameMatchingTwoFiles_IsRefusedWithBothCandidatesAsync()
    {
        LoadFiles(["A", "Dup.cs"], ["B", "Dup.cs"]);

        var refused = await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.AmbiguousTargetException>(
            async () => await WriteTargetResolver.ResolveAsync(_workspaceManager, "Dup.cs", CancellationToken.None));

        var fact = refused!.Facts.OfType<RoslynSentinel.Common.EngineHints.AmbiguousPathHint>().Single();
        Assert.That(fact.RequestedName, Is.EqualTo("Dup.cs"));
        Assert.That(fact.CandidatePaths, Is.EquivalentTo(new[] { Abs("A", "Dup.cs"), Abs("B", "Dup.cs") }));
    }

    [Test]
    public async Task UnknownBareName_ReturnsRequestedPathUnchanged()
    {
        LoadFiles(["Sub", "Target.cs"]);

        var result = await WriteTargetResolver.ResolveAsync(_workspaceManager, "Nope.cs", CancellationToken.None);

        Assert.That(result.Path.Absolute, Is.EqualTo(Abs("Nope.cs")));
        Assert.That(result.Finding, Is.Null);
    }

    [Test]
    public async Task NoSolutionLoaded_ReturnsRequestedPathUnchanged()
    {
        var result = await WriteTargetResolver.ResolveAsync(_workspaceManager, "Target.cs", CancellationToken.None);

        Assert.That(result.Path.FailureReason, Is.EqualTo(FilePathFailureReason.NoSolutionLoaded));
        Assert.That(result.Finding, Is.Null);
    }
}
