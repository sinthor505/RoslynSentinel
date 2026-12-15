using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Common.Snippets;

/// <summary>
/// A unified diff's hunk could not be applied -> its declared position and content didn't match
/// the file even after <see cref="DiffEngine"/>'s re-anchoring search. The remediation (regenerate
/// the diff against current content) is specific enough to warrant its own code rather than
/// folding into <see cref="ToolErrorCode.NotFound"/>. Maps to <see cref="ToolErrorCode.DiffApplyFailed"/>.
/// </summary>
public sealed class DiffApplyException : ToolException
{
    public override string ErrorCode => ToolErrorCode.DiffApplyFailed;

    public DiffApplyException(string message, IReadOnlyList<DiffHunkFailure>? failedHunks = null) : base(message)
    {
        FailedHunks = failedHunks;
    }

    /// <summary>Hunks that could not be applied, for structured retry hints; null when the throw site did not supply them.</summary>
    public IReadOnlyList<DiffHunkFailure>? FailedHunks
    {
        get;
    }

    /// <summary>Failed hunks as objects; null when there are none.</summary>
    public override IReadOnlyList<object>? StructuredDetail => FailedHunks is { Count: > 0 } hunks ? hunks.Cast<object>().ToList() : null;
}
