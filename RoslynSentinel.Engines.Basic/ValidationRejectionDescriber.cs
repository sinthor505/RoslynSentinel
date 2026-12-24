using RoslynSentinel.Common;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.EditValidation;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// <see cref="IValidationRejectionDescriber"/> over <see cref="CompilerErrorLookupHelper"/> and <see cref="EditImpactGate"/>.
/// </summary>
public sealed class ValidationRejectionDescriber(SymbolNavigationEngine symbolNavigationEngine)
    : IValidationRejectionDescriber
{
    public Task<ValidationFailureText> DescribeLookupAsync(
        DiagnosticReport report,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        CancellationToken cancellationToken)
        => CompilerErrorLookupHelper.DescribeAsync(
            report,
            symbolNavigationEngine,
            cancellationToken,
            changes.Keys.Select(k => (string)k).ToList());

    public Task<ImpactDescription> DescribeImpactAsync(
        IWorkspaceManager workspaceManager,
        DiagnosticReport report,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        IReadOnlyCollection<FilePathWrapper>? removePaths,
        IReadOnlyCollection<FilePathWrapper>? deletePaths,
        CancellationToken cancellationToken)
        => EditImpactGate.Describer(workspaceManager, changes, removePaths, deletePaths)(report, cancellationToken);
}
