using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.BuildTest;

/// <summary>
/// The build did not run: no projects in the solution, worktree mapping failed, or a competing build (a busy
/// build gate is <see cref="BuildGateBusyException"/>). A build that ran and failed throws <see cref="BuildFailedException"/>, not this exception.
/// Maps to <see cref="FailureCode.BuildNotRun"/>.
/// </summary>
public sealed class BuildNotRunException : SentinelException
{
    public override string ErrorCode => FailureCode.BuildNotRun;

    private readonly IReadOnlyList<object>? _structuredDetail;

    public BuildNotRunException(string message, IReadOnlyList<object>? structuredDetail = null) : base(message)
    {
        _structuredDetail = structuredDetail;
    }

    public override IReadOnlyList<object>? StructuredDetail => _structuredDetail;
}
