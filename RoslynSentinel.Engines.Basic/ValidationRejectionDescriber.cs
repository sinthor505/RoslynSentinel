using RoslynSentinel.Common;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// <see cref="IValidationRejectionDescriber"/> over <see cref="CompilerErrorLookupHelper"/> and <see cref="EditImpactGate"/>.
/// </summary>
/// <param name="activeToolSurface">Decides which tools the text may name; null (unit tests, hosts without a surface) is passed on as "no surface".</param>
public sealed class ValidationRejectionDescriber(SymbolNavigationEngine symbolNavigationEngine, ActiveToolSurface? activeToolSurface)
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
            changes.Keys.Select(k => (string)k).ToList(),
            isToolActive: activeToolSurface is null ? null : activeToolSurface.IsCallable);

    public Task<(string? Text, IReadOnlyList<object>? StructuredDetail)> DescribeImpactAsync(
        IWorkspaceManager workspaceManager,
        DiagnosticReport report,
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        IReadOnlyCollection<FilePathWrapper>? removePaths,
        IReadOnlyCollection<FilePathWrapper>? deletePaths,
        CancellationToken cancellationToken)
        => EditImpactGate.Describer(workspaceManager, changes, activeToolSurface, removePaths, deletePaths)(report, cancellationToken);
}
