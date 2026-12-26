using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests;

/// <summary>
/// The typed facts of the file-not-found builders (<see cref="FileNotFoundMessage.Compose"/>, <see cref="DocumentLookupResult.DescribeWithFacts"/>,
/// <see cref="DocumentLookup.RequireDocument"/>): each situation carries a <see cref="FileNotFoundHint"/> with its key and path, an
/// ambiguous bare name carries an <see cref="AmbiguousPathHint"/>, and the branches that name no next step carry none. Assertions are
/// on keys and paths, never on the sentence wording.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")] // sentinel:auto-category
public class FileNotFoundFactTests
{
    private static readonly IReadOnlyList<FileCandidate> NoCandidates = [];

    private string _root = "";

    [SetUp]
    public void CreateTempRoot()
    {
        _root = Path.Combine(Path.GetTempPath(), "fnff_" + Guid.NewGuid().ToString("N"));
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

    private static FileNotFoundHint[] Hints(FileNotFoundText result) => result.Facts.Cast<FileNotFoundHint>().ToArray();

    private static FileNotFoundHintKey[] Keys(FileNotFoundText result) => Hints(result).Select(h => h.Key).ToArray();

    // Two loaded documents with the same file name in different folders, so the bare name is ambiguous.
    private static Solution BuildSolution(params string[] documentPaths)
    {
        var project = new AdhocWorkspace().AddProject("P", LanguageNames.CSharp);
        foreach (var path in documentPaths)
        {
            project = project.AddDocument(Path.GetFileName(path), "class C {}", filePath: path).Project;
        }

        return project.Solution;
    }

    [Test]
    public void RequireDocument_Missing_ThrowsWithFact()
    {
        var solution = new AdhocWorkspace().CurrentSolution;
        var missing = Path.Combine(_root, "NoSuchDir", "Thing.cs");

        var ex = Assert.Throws<NotFoundException>(() => DocumentLookup.RequireDocument(solution, new FilePathWrapper(missing)));

        Assert.That(ex.Facts.Cast<FileNotFoundHint>().Select(h => h.Key), Is.EqualTo(new[] { FileNotFoundHintKey.NoSimilarName }));
        Assert.That(ex.Facts.Cast<FileNotFoundHint>().Single().Path, Is.Null);
    }

    [Test]
    public void Compose_DirectoryPassed_IsDirectoryKeyWithNoPath()
    {
        var directory = Path.Combine(_root, "src");
        Directory.CreateDirectory(directory);

        var result = FileNotFoundMessage.Compose(directory, NoCandidates, 2);

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.IsDirectory }));
        Assert.That(Hints(result)[0].Path, Is.Null);
    }

    [Test]
    public void Compose_FileOutsideSolutionWithLoadTarget_OutsideSolutionKeyCarriesTheTarget()
    {
        var project = MakeFile("Proj", "Proj.csproj");
        var source = MakeFile("Proj", "sub", "Thing.cs");

        var result = FileNotFoundMessage.Compose(source, NoCandidates, 2);

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.OutsideSolution }));
        Assert.That(Hints(result)[0].Path, Is.EqualTo(project));
    }

    [Test]
    public void Compose_MovedByServer_KeyCarriesTheNewPath()
    {
        var moved = Path.Combine(_root, "StandardCalc.cs");

        var result = FileNotFoundMessage.Compose(Path.Combine(_root, "Calc.cs"), NoCandidates, 3, movedToPath: moved, movedByTool: "RenameSymbol");

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.MovedByServer }));
        Assert.That(Hints(result)[0].Path, Is.EqualTo(moved));
    }

    [Test]
    public void Compose_TwoCandidates_OneCandidateKeyPerPath()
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
    }

    [Test]
    public void Compose_NoCandidates_NoSimilarNameKeyWithNoPath()
    {
        var missing = Path.Combine(_root, "NoSuchDir", "Thing.cs");

        var result = FileNotFoundMessage.Compose(missing, NoCandidates, 3);

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.NoSimilarName }));
        Assert.That(Hints(result)[0].Path, Is.Null);
    }

    [Test]
    public void DescribeWithFacts_ProjectFilePassed_NoFacts()
    {
        var project = MakeFile("App", "App.csproj");

        var result = DocumentLookup.TryGetDocument(new AdhocWorkspace().CurrentSolution, new FilePathWrapper(project)).DescribeWithFacts();

        Assert.That(result.Facts, Is.Empty);
    }

    [Test]
    public void DescribeWithFacts_CurrentWorkspaceNoCandidates_NoFacts()
    {
        var missing = Path.Combine(_root, "NoSuchDir", "Thing.cs");
        try
        {
            OperationContext.Set(new OperationContext(null, null, "ReadFile", null, 0) { WorkspaceCurrent = true, SolutionRoot = _root });

            var result = DocumentLookup.TryGetDocument(new AdhocWorkspace().CurrentSolution, new FilePathWrapper(missing)).DescribeWithFacts();

            Assert.That(result.Facts, Is.Empty);
        }
        finally
        {
            OperationContext.Set(null);
        }
    }

    [Test]
    public void ToResultError_Missing_SetsFacts()
    {
        var missing = Path.Combine(_root, "NoSuchDir", "Thing.cs");
        var lookup = DocumentLookup.TryGetDocument(new AdhocWorkspace().CurrentSolution, new FilePathWrapper(missing));

        var error = lookup.ToResultError();

        ErrorAssert.Is(error, FailureCode.NotFound);
        Assert.That(error.Facts.Cast<FileNotFoundHint>().Select(h => h.Key), Is.EqualTo(new[] { FileNotFoundHintKey.NoSimilarName }));
    }

    [Test]
    public void Describe_Ambiguous_NoFacts()
    {
        var first = @"C:\repo\A\Thing.cs";
        var second = @"C:\repo\B\Thing.cs";
        var lookup = DocumentLookup.TryGetDocument(BuildSolution(first, second), new FilePathWrapper("Thing.cs"));

        Assert.That(lookup.Status, Is.EqualTo(DocumentLookupStatus.Ambiguous));
        Assert.That(lookup.Describe(), Does.Contain(first).And.Contain(second));
        Assert.That(lookup.Describe(), Is.EqualTo(lookup.DescribeWithFacts().Message));
    }

    [Test]
    public void DescribeWithFacts_Ambiguous_CarriesNameAndCandidatePaths()
    {
        var first = @"C:\repo\A\Thing.cs";
        var second = @"C:\repo\B\Thing.cs";
        var lookup = DocumentLookup.TryGetDocument(BuildSolution(first, second), new FilePathWrapper("Thing.cs"));

        Assert.That(lookup.Status, Is.EqualTo(DocumentLookupStatus.Ambiguous));
        var hint = lookup.DescribeWithFacts().Facts.OfType<AmbiguousPathHint>().Single();
        Assert.That(hint.RequestedName, Is.EqualTo("Thing.cs"));
        Assert.That(hint.CandidatePaths, Is.EquivalentTo(new[] { first, second }));
    }
}
