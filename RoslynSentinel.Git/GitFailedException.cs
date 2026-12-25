using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Git;

/// <summary>
/// A Git operation failed or found no repository; the operation did not complete. The throw site names the failure code and,
/// for a classified failure, the next step carried in <see cref="SentinelException.ErrorDataDetail"/>.
/// </summary>
public sealed class GitFailedException : OperationBlockedException
{
    private readonly string? _errorDataDetail;

    public override string? ErrorDataDetail => _errorDataDetail;

    public GitFailedException(string errorCode, string message, string? errorDataDetail = null) : base(errorCode, message)
    {
        _errorDataDetail = errorDataDetail;
    }
}
