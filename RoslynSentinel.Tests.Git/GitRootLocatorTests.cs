using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Git;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Git;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Category("GitTools")]
public class GitRootLocatorTests
{
    // A temp folder has no .git entry above it, so it lies outside every repository.
    private readonly string _root = Path.Combine(Path.GetTempPath(), "RoslynSentinelNoRepo_" + Guid.NewGuid());
    private readonly FakeWorkspaceManager _workspaceManager = new(WorkspaceAccess.ReadOnly);

    [SetUp]
    public void SetUp() => Directory.CreateDirectory(_root);

    [TearDown]
    public void TearDown()
    {
        _workspaceManager.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Test]
    public void Locate_RepoPathOutsideARepository_ThrowsRootNotFound()
    {
        var locator = new GitRootLocator(_workspaceManager);

        var error = Assert.Throws<GitFailedException>(() => locator.Locate(_root));

        AssertRootNotFoundWithoutFacts(error);
    }

    [Test]
    public void Locate_SolutionOutsideARepository_ThrowsAndDoesNotFallBack()
    {
        var repository = CreateRepository("fallback");
        _workspaceManager.SolutionPath = Path.Combine(_root, "Fake.sln");
        var locator = new GitRootLocator(_workspaceManager, () => [repository]);

        var error = Assert.Throws<GitFailedException>(() => locator.Locate());

        AssertRootNotFoundWithoutFacts(error);
    }

    [Test]
    public void Locate_NoRepositoryAnywhere_CarriesTheRepositoryNotFoundFact()
    {
        var locator = new GitRootLocator(_workspaceManager, () => [_root]);

        var error = Assert.Throws<GitFailedException>(() => locator.Locate());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error.ErrorCode, Is.EqualTo(GitErrorCodes.RootNotFound));
            Assert.That(error.Facts, Is.EqualTo(new[] { new GitHint(GitHintKey.RepositoryNotFound) }));
        }
    }

    [Test]
    public void Locate_NoSolution_UsesTheFirstFallbackInARepository()
    {
        var plain = Directory.CreateDirectory(Path.Combine(_root, "plain")).FullName;
        var repository = CreateRepository("repo");
        var locator = new GitRootLocator(_workspaceManager, () => [plain, repository]);

        Assert.That(locator.Locate(), Is.EqualTo(repository));
    }

    private static void AssertRootNotFoundWithoutFacts(GitFailedException error)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(error.ErrorCode, Is.EqualTo(GitErrorCodes.RootNotFound));
            Assert.That(error.Facts, Is.Empty);
        }
    }

    private string CreateRepository(string name)
    {
        var folder = Path.GetFullPath(Path.Combine(_root, name));
        Directory.CreateDirectory(Path.Combine(folder, ".git"));
        return folder;
    }
}
