using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.Snippets;

/// <summary>
/// A unified diff's hunk could not be applied -> its declared position and content didn't match
/// the file even after <see cref="DiffEngine"/>'s re-anchoring search. The remediation (regenerate
/// the diff against current content) is specific enough to warrant its own code rather than
/// folding into <see cref="FailureCode.NotFound"/>. Maps to <see cref="FailureCode.DiffApplyFailed"/>.
/// </summary>
public sealed class DiffApplyException : EditRefusedException
{
    public override string ErrorCode => FailureCode.DiffApplyFailed;

    public DiffApplyException(string message, IReadOnlyList<DiffHunkFailure>? failedHunks = null) : base(FailureCode.DiffApplyFailed, message)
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
