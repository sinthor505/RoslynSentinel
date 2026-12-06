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
}
