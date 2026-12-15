namespace RoslynSentinel.Common.EditApplication;

/// <summary>One edit of a batch that failed (rejected batch) or had no effect (reported on a successful batch): its position in the batch, the target it named, and the failure.</summary>
public sealed record BatchEditFailure(int Index, string Target, string ErrorCode, string Message);
