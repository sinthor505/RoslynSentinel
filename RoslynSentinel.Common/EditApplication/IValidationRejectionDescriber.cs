using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Common.EditApplication;

/// <summary>
/// Default text of a compile-gate rejection, for <see cref="ValidateAndApplyService"/> callers that pass no delegate of their own.
/// Common cannot call an engine, so the implementation lives in Engines.Basic.
/// </summary>
public interface IValidationRejectionDescriber
{
    /// <summary>The compiler-error lookup text of the rejected report; <paramref name="changes"/> names the edited files.</summary>
    Task<ValidationFailureText> DescribeLookupAsync(
        DiagnosticReport report,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        CancellationToken cancellationToken);

    /// <summary>The edit-impact text (null when nothing is attributable) and the structured detail of the rejection.</summary>
    Task<(string? Text, IReadOnlyList<object>? StructuredDetail)> DescribeImpactAsync(
        IWorkspaceManager workspaceManager,
        DiagnosticReport report,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        IReadOnlyCollection<FilePathWrapper>? removePaths,
        IReadOnlyCollection<FilePathWrapper>? deletePaths,
        CancellationToken cancellationToken);
}
