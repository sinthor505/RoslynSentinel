namespace RoslynSentinel.Common.Lookup;

/// <summary>Resolves symbol handles received over the wire (MCP tool arguments) to Roslyn symbols.</summary>
public interface ISymbolResolver
{
    /// <summary>
    /// Single integration point for all symbol-accepting tools: resolves the doc-comment ID to a symbol. A miss throws
    /// <c>NotFoundException</c> with facts; see <see cref="SymbolWireResolver.ResolveAsync"/>.
    /// </summary>
    Task<SymbolResolution> ResolveFromWireAsync(string projectName, string docCommentId, CancellationToken cancellationToken);
}
