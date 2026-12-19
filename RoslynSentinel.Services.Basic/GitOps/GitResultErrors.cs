using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Git;

namespace RoslynSentinel.Services.Basic.GitOps;

/// <summary>Builds the exception for a failed Git result, carrying its typed facts.</summary>
internal static class GitResultErrors
{
    public static GitFailedException From(GitResult result) =>
        new(result.ErrorKind ?? GitErrorCodes.Fallback, result.Error ?? "Unknown Git error", result.ErrorDetail)
        {
            Facts = result.Facts,
        };

    /// <summary>The exception for a failed repository root lookup: the engine's text, plus a fact when no repository was found.</summary>
    public static GitFailedException RootNotFound(string rootError, GitRootFailure failure) =>
        new(GitErrorCodes.RootNotFound, rootError)
        {
            Facts = failure == GitRootFailure.NoRepositoryFound ? [new GitHint(GitHintKey.RepositoryNotFound)] : [],
        };
}
