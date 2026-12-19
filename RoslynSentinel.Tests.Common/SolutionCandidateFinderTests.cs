using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests.Common;

/// <summary>Order, cap, depth, skipped folders and the drive-root guard of <see cref="SolutionCandidateFinder"/>, over a temp directory.</summary>
[TestFixture]
public class SolutionCandidateFinderTests
{
    private string _root = null!;

    [SetUp]
    public void SetUp() => _root = Directory.CreateTempSubdirectory("solution-candidates-").FullName;

    [TearDown]
    public void TearDown() => Directory.Delete(_root, recursive: true);

    private string Write(params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Empty);
        return path;
    }

    [Test]
    public void Candidates_AreShallowestFirst_AndCappedAtThree()
    {
        var deep = Write("a", "b", "Deep.sln");
        var middle = Write("a", "Middle.slnx");
        var top = Write("Top.sln");
        Write("Other.csproj");
        Write("z", "y", "Second.sln");

        var result = SolutionCandidateFinder.Find(null, _root, _root);

        Assert.That(result.SearchDirectory, Is.EqualTo(_root));
        Assert.That(result.Paths, Is.EqualTo(new[] { top, middle, deep }));
    }

    [Test]
    public void LastRequestedPath_ComesFirst_AndIsNotRepeated()
    {
        var top = Write("Top.sln");
        var requested = Write("a", "Requested.sln");

        var result = SolutionCandidateFinder.Find(requested, _root, _root);

        Assert.That(result.Paths, Is.EqualTo(new[] { requested, top }));
    }

    [Test]
    public void LastRequestedPath_ThatNoLongerExists_IsNotOffered()
    {
        var top = Write("Top.sln");

        var result = SolutionCandidateFinder.Find(Path.Combine(_root, "Gone.sln"), _root, _root);

        Assert.That(result.Paths, Is.EqualTo(new[] { top }));
    }

    [Test]
    public void DeeperThanTwoLevels_BinObjAndHiddenFolders_AreNotSearched()
    {
        Write("a", "b", "c", "TooDeep.sln");
        Write("bin", "InBin.sln");
        Write("obj", "InObj.sln");
        Write(".hidden", "Dotted.sln");
        Write("secret", "Hidden.sln");
        var secret = new DirectoryInfo(Path.Combine(_root, "secret"));
        secret.Attributes |= FileAttributes.Hidden;
        Assume.That(!OperatingSystem.IsWindows() || secret.Attributes.HasFlag(FileAttributes.Hidden));

        var result = SolutionCandidateFinder.Find(null, _root, _root);

        Assert.That(result.Paths, OperatingSystem.IsWindows() ? Is.Empty : Has.Count.EqualTo(1));
    }

    [Test]
    public void MissingBaseDirectory_FallsBackToTheCurrentDirectory()
    {
        var top = Write("Top.sln");

        var result = SolutionCandidateFinder.Find(null, Path.Combine(_root, "nowhere"), _root);

        Assert.That(result.SearchDirectory, Is.EqualTo(_root));
        Assert.That(result.Paths, Is.EqualTo(new[] { top }));
    }

    [Test]
    public void DriveRoot_IsNeverSearched()
    {
        var requested = Write("Requested.sln");

        var result = SolutionCandidateFinder.Find(requested, Path.GetPathRoot(_root), _root);

        Assert.That(result.SearchDirectory, Is.Null);
        Assert.That(result.Paths, Is.EqualTo(new[] { requested }));
    }
}
