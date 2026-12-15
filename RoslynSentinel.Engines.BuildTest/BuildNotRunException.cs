using RoslynSentinel.Common;
using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Engines.BuildTest;

/// <summary>
/// The build did not run: no projects in the solution, worktree mapping failed, or a competing build (a busy
/// build gate is <see cref="BuildGateBusyException"/>). A build that ran and failed is a BuildResult with BuildOutcome.Failed, not this exception.
/// Maps to <see cref="ToolErrorCode.BuildNotRun"/>.
/// </summary>
public sealed class BuildNotRunException : ToolException
{
    public override string ErrorCode => ToolErrorCode.BuildNotRun;

    private readonly IReadOnlyList<object>? _structuredDetail;

    public BuildNotRunException(string message, IReadOnlyList<object>? structuredDetail = null) : base(message)
    {
        _structuredDetail = structuredDetail;
    }

    public override IReadOnlyList<object>? StructuredDetail => _structuredDetail;
}
