using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.EditApplication;

/// <summary>
/// A batch of edits was rejected because one or more of its edits failed. Carries each failed edit in
/// <see cref="Failures"/>. Maps to the shared failure code when every failed edit has the same one, otherwise
/// <see cref="FailureCode.InvalidArgument"/>.
/// </summary>
public sealed class BatchEditException : EditRefusedException
{
    public override string ErrorCode
        => Failures.Count > 0 && Failures.Select(f => f.ErrorCode).Distinct().Count() == 1
            ? Failures[0].ErrorCode
            : FailureCode.InvalidArgument;

    public BatchEditException(string message, IReadOnlyList<BatchEditFailure> failures) : base(FailureCode.InvalidArgument, message)
    {
        Failures = failures;
    }

    /// <summary>The failed edits, in batch order.</summary>
    public IReadOnlyList<BatchEditFailure> Failures
    {
        get;
    }

    /// <summary>The failed edits as objects; null when there are none.</summary>
    public override IReadOnlyList<object>? StructuredDetail => Failures.Count == 0 ? null : Failures.Cast<object>().ToList();
}
