using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Tests.Support.Basic;

/// <summary>
/// The rows of <see cref="SymbolNavigationEngine.FindCallersWithTargetAsync"/> and
/// <see cref="SymbolNavigationEngine.FindImplementationsWithTargetAsync"/> as plain lists, for tests that only assert on the rows.
/// </summary>
public static class SymbolNavigationTestExtensions
{
    public static async Task<List<CallerInfo>> FindCallersAsync(
        this SymbolNavigationEngine engine, string? filePath, string symbolName, string? contextSnippet = null,
        string? containingType = null) =>
        (await engine.FindCallersWithTargetAsync(filePath, symbolName, contextSnippet, containingType: containingType)).Items.ToList();

    public static async Task<List<ImplementationInfo>> FindImplementationsForMemberAsync(
        this SymbolNavigationEngine engine, string? filePath, string symbolName, string? contextSnippet = null,
        string? containingType = null) =>
        (await engine.FindImplementationsWithTargetAsync(filePath, symbolName, contextSnippet, containingType: containingType)).Items.ToList();
}
