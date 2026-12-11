using RoslynSentinel.Git;
using RoslynSentinel.Services.Basic.GitOps;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("GitHint")]
public class GitResultErrorsTests
{
    private const string RootError = "root lookup failed";

    [Test]
    public void RootNotFound_NoRepositoryFound_CarriesFact()
    {
        var error = GitResultErrors.RootNotFound(RootError, GitRootFailure.NoRepositoryFound);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error.ErrorCode, Is.EqualTo(GitErrorCodes.RootNotFound));
            Assert.That(error.Message, Is.EqualTo(RootError));
            Assert.That(error.Facts, Is.EqualTo(new[] { new GitHint(GitHintKey.RepositoryNotFound) }));
        }
    }

    [Test]
    public void RootNotFound_OtherFailure_CarriesNoFact()
    {
        using (Assert.EnterMultipleScope())
        {
            foreach (var failure in Enum.GetValues<GitRootFailure>().Where(f => f != GitRootFailure.NoRepositoryFound))
            {
                var error = GitResultErrors.RootNotFound(RootError, failure);

                Assert.That(error.ErrorCode, Is.EqualTo(GitErrorCodes.RootNotFound), $"{failure}");
                Assert.That(error.Message, Is.EqualTo(RootError), $"{failure}");
                Assert.That(error.Facts, Is.Empty, $"{failure}");
            }
        }
    }
}
