using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

public class SymbolResolver : ISymbolResolver
{
    private readonly Func<CancellationToken, Task<Solution>> _getCommittedSolution;
    // TODO: unused after plan_navigation_typed_facts Step 5c; remove with the constructor parameter in Step 13
    private readonly Func<string, bool>? _isCallable;

    public SymbolResolver(Func<CancellationToken, Task<Solution>> getCommittedSolution, Func<string, bool>? isCallable = null)
    {
        _getCommittedSolution = getCommittedSolution;
        _isCallable = isCallable;
    }

    public async Task<ISymbol?> ResolveSymbolAsync(SymbolHandle handle, CancellationToken cancellationToken)
    {
        var solution = await _getCommittedSolution(cancellationToken);
        var project = ProjectLookup.FindProject(solution, handle.ProjectName);
        if (project is null) { return null; }
        var compilation = await project.GetCompilationAsync(cancellationToken);
        if (compilation is null) { return null; }
        ISymbol? resolved = DocumentationCommentId.GetFirstSymbolForDeclarationId(handle.DocCommentId, compilation);
        return resolved;
    }

    public async Task<ISymbol?> ResolveByDocCommentIdAsync(string symbolId, string projectName, CancellationToken cancellationToken = default)
    {
        var solution = await _getCommittedSolution(cancellationToken);
        var project = ProjectLookup.FindProject(solution, projectName);
        if (project is null) { return null; }
        var compilation = await project.GetCompilationAsync(cancellationToken);
        if (compilation is null) { return null; }
        return DocumentationCommentId.GetFirstSymbolForDeclarationId(symbolId, compilation);
    }

    // v1 -> single integration point for all symbol-accepting tools
    public Task<SymbolResolution> ResolveFromWireAsync(
        string projectName,
        string docCommentId,
        CancellationToken cancellationToken) =>
        // The not-found path (shape check, missing-parameter-list fallback, ranked candidates) is shared with the test fake.
        SymbolWireResolver.ResolveAsync(
            this.ResolveSymbolAsync,
            _getCommittedSolution,
            projectName,
            docCommentId,
            cancellationToken);
}
