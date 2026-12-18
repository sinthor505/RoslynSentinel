using RoslynSentinel.Common;
using RoslynSentinel.Git;

namespace RoslynSentinel.Services.Basic.GitOps;

/// <summary>Builds the tool error for a failed Git result, carrying its typed facts.</summary>
internal static class GitResultErrors
{
    public static ResultError From(GitResult result) =>
        new(ErrorCode: result.ErrorKind ?? GitErrorCodes.Fallback, Message: result.Error ?? "Unknown Git error", Detail: result.ErrorDetail)
        {
            Facts = result.Facts,
        };

    /// <summary>The tool error for a failed repository root lookup: the engine's text, plus a fact when no repository was found.</summary>
    public static ResultError RootNotFound(string rootError, GitRootFailure failure) =>
        new(ErrorCode: GitErrorCodes.RootNotFound, Message: rootError, Detail: null)
        {
            Facts = failure == GitRootFailure.NoRepositoryFound ? [new GitHint(GitHintKey.RepositoryNotFound)] : [],
        };
}
