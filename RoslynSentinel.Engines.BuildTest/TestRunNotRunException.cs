using RoslynSentinel.Common;
using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Engines.BuildTest;

/// <summary>
/// The test run did not start: no project file or worktree mapping failed (a busy build gate is <see cref="BuildGateBusyException"/>). A run that ran and had failing tests is a
/// TestRunResult, not this exception. Maps to <see cref="ToolErrorCode.TestRunNotRun"/>.
/// </summary>
public sealed class TestRunNotRunException : ToolException
{
    public override string ErrorCode => ToolErrorCode.TestRunNotRun;

    private readonly IReadOnlyList<object>? _structuredDetail;

    public TestRunNotRunException(string message, IReadOnlyList<object>? structuredDetail = null) : base(message)
    {
        _structuredDetail = structuredDetail;
    }

    public override IReadOnlyList<object>? StructuredDetail => _structuredDetail;
}
