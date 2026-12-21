using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Tests;

/// <summary>
/// One test per branch of <see cref="FileNotFoundMessage.Compose"/>: directory, project file, file on disk outside the
/// loaded solution (with and without a LoadSolution target above it), loaded same-name candidates, nothing at all
/// (current workspace or not), and a non-rooted path that skips the disk checks. Each test asserts the typed facts
/// (the next steps) and the diagnosis data (paths, project count), not the sentence wording.
/// </summary>
[TestFixture]
[Category("MessageTextSubject")] // the shared message builder's wording is the subject under test (ratchet exemption)
[Category("WorkspaceTools")] // sentinel:auto-category
public class FileNotFoundMessageTests
{
    private static readonly IReadOnlyList<FileCandidate> NoCandidates = [];

    private string _root = "";

    [SetUp]
    public void CreateTempRoot()
    {
        _root = Path.Combine(Path.GetTempPath(), "fnfm_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void DeleteTempRoot()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string MakeFile(params string[] relativeParts)
    {
        var path = Path.Combine([_root, .. relativeParts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "class C { }");
        return path;
    }

    private static FileNotFoundHintKey[] Keys(FileNotFoundText result) =>
        result.Facts.Cast<FileNotFoundHint>().Select(h => h.Key).ToArray();

    private static FileNotFoundHint[] Hints(FileNotFoundText result) => result.Facts.Cast<FileNotFoundHint>().ToArray();

    // Composes the no-candidate text with the ambient ToolCallContext carrying the given WorkspaceCurrent (null = no context at all). The slot is
    // an AsyncLocal that other tests may set, so it is always cleared afterwards.
    private FileNotFoundText ComposeNoCandidates(bool? workspaceCurrent, IReadOnlyList<DeclaringTypeFile>? declaringTypeFiles = null)
    {
        var missing = Path.Combine(_root, "NoSuchDir", "Thing.cs");
        try
        {
            OperationContext.Set(workspaceCurrent is null
                ? null
                : new OperationContext(null, null, "ReadFile", null, 0) { WorkspaceCurrent = workspaceCurrent, SolutionRoot = _root });
            return FileNotFoundMessage.Compose(missing, NoCandidates, 3, declaringTypeFiles);
        }
        finally
        {
            OperationContext.Set(null);
        }
    }

    [Test]
    public void Compose_DirectoryPassed_IsDirectoryFactOnly()
    {
        var directory = Path.Combine(_root, "src");
        Directory.CreateDirectory(directory);

        var result = FileNotFoundMessage.Compose(directory, NoCandidates, 2);

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.IsDirectory }));
        Assert.That(Hints(result)[0].Path, Is.Null);
        Assert.That(result.Message, Does.Contain(directory));
    }

    [Test]
    public void Compose_ProjectFilePassed_NoFact()
    {
        var project = MakeFile("App", "App.csproj");

        var result = FileNotFoundMessage.Compose(project, NoCandidates, 2);

        Assert.That(result.Facts, Is.Empty);
        Assert.That(result.Message, Does.Contain(project));
    }

    [Test]
    public void Compose_FileOutsideSolutionWithSolutionFileAbove_OutsideSolutionFactNamesSolution()
    {
        MakeFile("Sol", "A.csproj"); // a .csproj beside the .slnx must lose to the solution file
        var solution = MakeFile("Sol", "B.slnx");
        var source = MakeFile("Sol", "src", "Thing.cs");

        var result = FileNotFoundMessage.Compose(source, NoCandidates, 2);

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.OutsideSolution }));
        Assert.That(Hints(result)[0].Path, Is.EqualTo(solution));
        Assert.That(result.Message, Does.Contain(source));
    }

    [Test]
    public void Compose_FileOutsideSolutionWithOnlyCsprojAbove_OutsideSolutionFactNamesTheProject()
    {
        var project = MakeFile("Proj", "Proj.csproj");
        var source = MakeFile("Proj", "sub", "Thing.cs");

        var result = FileNotFoundMessage.Compose(source, NoCandidates, 2);

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.OutsideSolution }));
        Assert.That(Hints(result)[0].Path, Is.EqualTo(project));
    }

    [Test]
    public void Compose_FileOutsideSolutionWithNothingAbove_NoDirectoryOrNoMatchFact()
    {
        // The temp folder has no project above it, but the walk-up may reach real ancestors, so only the set of possible keys is asserted:
        // no target means no fact at all, a target means OutsideSolution.
        var source = MakeFile("Lonely", "Thing.cs");

        var result = FileNotFoundMessage.Compose(source, NoCandidates, 2);

        Assert.That(Keys(result), Is.SubsetOf(new[] { FileNotFoundHintKey.OutsideSolution }));
        Assert.That(result.Message, Does.Contain(source));
    }

    [Test]
    public void Compose_FileOutsideSolutionWithSameNameCandidate_OutsideSolutionFactAndCandidatePathInMessage()
    {
        var solution = MakeFile("Sol", "B.sln");
        var source = MakeFile("Sol", "Thing.cs");
        IReadOnlyList<FileCandidate> candidates = [new FileCandidate(@"C:\loaded\src\Thing.cs", 0, true)];

        var result = FileNotFoundMessage.Compose(source, candidates, 2);

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.OutsideSolution, FileNotFoundHintKey.Candidate }));
        Assert.That(Hints(result)[0].Path, Is.EqualTo(solution));
        Assert.That(Hints(result)[1].Path, Is.EqualTo(@"C:\loaded\src\Thing.cs"));
    }

    [Test]
    public void Compose_FileOutsideSolutionWithSameNameCandidatesAndNoLoadTarget_OneCandidateFactPerSameNamePath()
    {
        // The walk-up may reach a real project above the temp folder, so OutsideSolution is optional; the Candidate facts must be there either way.
        var source = MakeFile("Lonely", "Thing.cs");
        IReadOnlyList<FileCandidate> candidates =
        [
            new FileCandidate(@"C:\loaded\src\Thing.cs", 0, true),
            new FileCandidate(@"C:\loaded\other\Thing.cs", 0, true),
            new FileCandidate(@"C:\loaded\Similar.cs", 1, false),
        ];

        var result = FileNotFoundMessage.Compose(source, candidates, 2);

        var candidatePaths = Hints(result).Where(h => h.Key == FileNotFoundHintKey.Candidate).Select(h => h.Path).ToList();
        Assert.That(candidatePaths, Is.EqualTo(new[] { @"C:\loaded\src\Thing.cs", @"C:\loaded\other\Thing.cs" }));
        Assert.That(Keys(result).Except([FileNotFoundHintKey.OutsideSolution, FileNotFoundHintKey.Candidate]), Is.Empty);
    }

    [Test]
    public void Compose_MissingFileWithCandidates_OneCandidateFactPerCandidate()
    {
        var missing = Path.Combine(_root, "NoSuchDir", "Thing.cs");
        IReadOnlyList<FileCandidate> candidates =
        [
            new FileCandidate(@"C:\loaded\a\Thing.cs", 0, true),
            new FileCandidate(@"C:\loaded\b\Thing.cs", 0, true),
        ];

        var result = FileNotFoundMessage.Compose(missing, candidates, 3);

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.Candidate, FileNotFoundHintKey.Candidate }));
        Assert.That(Hints(result).Select(h => h.Path), Is.EqualTo(new[] { @"C:\loaded\a\Thing.cs", @"C:\loaded\b\Thing.cs" }));
        Assert.That(result.Message, Does.Contain(missing));
        Assert.That(result.Message, Does.Contain("searched 3 project(s)"));
        Assert.That(result.Message, Does.Contain(@"C:\loaded\a\Thing.cs"));
        Assert.That(result.Message, Does.Contain(@"C:\loaded\b\Thing.cs"));
        Assert.That(result.Message, Does.Not.Contain("tell the user"));
        Assert.That(result.Message, Does.Not.Contain("You MUST"));
    }

    [Test]
    public void Compose_MissingFileNoCandidates_NoSimilarNameFactAndNoRetiredListingTool()
    {
        var missing = Path.Combine(_root, "NoSuchDir", "Thing.cs");

        var result = FileNotFoundMessage.Compose(missing, NoCandidates, 3);

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.NoSimilarName }));
        Assert.That(Hints(result)[0].Path, Is.Null);
        Assert.That(result.Message, Does.Contain(missing));
        Assert.That(result.Message, Does.Contain("searched 3 project(s)"));
        Assert.That(result.Message, Does.Not.Contain("ListSolutionItems"), "the listing call travels as data, never as text");
        Assert.That(result.Message, Does.Not.Contain("CreateFile"), "CreateFile is never offered in the no-candidate text");
    }

    [Test]
    public void Compose_CurrentWorkspaceNoCandidates_NoFactAndSearchDataInMessage()
    {
        var result = ComposeNoCandidates(workspaceCurrent: true);

        Assert.That(result.Facts, Is.Empty);
        Assert.That(result.Message, Does.Contain(Path.Combine("NoSuchDir", "Thing.cs")));
        Assert.That(result.Message, Does.Contain("3 project(s)"));
        Assert.That(result.Message, Does.Not.Contain(_root), "the requested path is shown solution-relative");
        Assert.That(result.Message, Does.Not.Contain("ListSolutionItems"));
    }

    [Test]
    public void Compose_CurrentWorkspaceNoCandidatesWithDeclaringType_NoFactAndDeclaringDataInMessage()
    {
        var result = ComposeNoCandidates(workspaceCurrent: true, [new DeclaringTypeFile("Thing", "Core/Other.cs")]);

        Assert.That(result.Facts, Is.Empty);
        Assert.That(result.Message, Does.Contain("Thing"));
        Assert.That(result.Message, Does.Contain("Core/Other.cs"));
    }

    [Test]
    public void Compose_CurrentWorkspaceNoCandidatesWithRecordedFileDelete_KeepsTheEditEffectInMessage()
    {
        var missing = Path.Combine(_root, "NoSuchDir", "Thing.cs");
        var index = new EditEffectIndex();
        var writer = new OperationContext("agent-1", null, "DeleteFile", "delete", 0) { SessionId = "s1" };
        writer.AssignOperationId("d41f7a02");
        writer.RecordEffect(EditEffectKind.FileDeleted, "NoSuchDir/Thing.cs", null, "Thing", null, null, "NoSuchDir/Thing.cs");
        writer.CommitPendingEffects(index);
        try
        {
            OperationContext.Set(new OperationContext("agent-1", null, "ReadFile", "look", 0)
            {
                SessionId = "s1",
                TargetFilePath = missing,
                EditEffects = index,
                WorkspaceCurrent = true,
                SolutionRoot = _root,
            });
            var result = FileNotFoundMessage.Compose(missing, NoCandidates, 3);

            Assert.That(result.Facts, Is.Empty);
            Assert.That(result.Message, Does.Contain("d41f7a02"));
            Assert.That(result.Message, Does.Contain("NoSuchDir/Thing.cs"));
            Assert.That(OperationContext.Current!.HasEditEffectFact, Is.True);
        }
        finally
        {
            OperationContext.Set(null);
        }
    }

    [Test]
    public void Compose_NotCurrentWorkspaceNoCandidates_SameMessageAsUnknownState()
    {
        var stale = ComposeNoCandidates(workspaceCurrent: false);
        var unknown = ComposeNoCandidates(workspaceCurrent: null);

        Assert.That(stale.Message, Is.EqualTo(unknown.Message));
        Assert.That(Keys(stale), Is.EqualTo(new[] { FileNotFoundHintKey.NoSimilarName }));
        Assert.That(Keys(unknown), Is.EqualTo(new[] { FileNotFoundHintKey.NoSimilarName }));
    }

    [Test]
    public void Compose_CurrentWorkspaceNoCandidates_FactsDifferFromUnknownStateOnlyInMessage()
    {
        var current = ComposeNoCandidates(workspaceCurrent: true);
        var unknown = ComposeNoCandidates(workspaceCurrent: null);

        Assert.That(current.Message, Is.Not.EqualTo(unknown.Message));
        Assert.That(current.Facts, Is.Empty);
        Assert.That(Keys(unknown), Is.EqualTo(new[] { FileNotFoundHintKey.NoSimilarName }));
    }

    [Test]
    public void Compose_NonRootedPath_SkipsTheDiskBranches()
    {
        // "." and ".." exist relative to any working directory; a non-rooted path must not be probed, so they get the no-match fact
        // (the process working directory is deliberately left alone: tests run in parallel).
        foreach (var relative in new[] { ".", ".." })
        {
            var result = FileNotFoundMessage.Compose(relative, NoCandidates, 1);

            Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.NoSimilarName }), relative);
        }
    }
}
