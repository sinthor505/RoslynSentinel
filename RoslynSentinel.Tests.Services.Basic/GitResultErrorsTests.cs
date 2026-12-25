using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Git;
using RoslynSentinel.Services.Basic.GitOps;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("GitHint")]
public class GitResultErrorsTests
{
    [Test]
    public void From_ClassifiedResult_CodeDetailAndFactsReachTheError()
    {
        var result = new GitResult
        {
            IsError = true,
            ErrorKind = GitErrorCodes.PathNotFound,
            Error = "no such path",
            ErrorDetail = "next step",
            Facts = [new GitHint(GitHintKey.RepositoryNotFound)],
        };

        var error = ToolErrorDetail.ToResultError(GitResultErrors.From(result), "Git");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error.ErrorCode, Is.EqualTo(GitErrorCodes.PathNotFound));
            Assert.That(error.Message, Is.EqualTo(result.Error));
            Assert.That(error.Detail, Is.EqualTo(result.ErrorDetail));
            Assert.That(error.Facts, Is.EqualTo(result.Facts));
            Assert.That(error.StructuredDetail, Is.Null);
        }
    }

    [Test]
    public void From_UnclassifiedResult_UsesFallbackCodeAndNoDetail()
    {
        var error = ToolErrorDetail.ToResultError(GitResultErrors.From(new GitResult { IsError = true }), "Git");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error.ErrorCode, Is.EqualTo(GitErrorCodes.Fallback));
            Assert.That(error.Detail, Is.Null);
            Assert.That(error.Facts, Is.Empty);
        }
    }
}
