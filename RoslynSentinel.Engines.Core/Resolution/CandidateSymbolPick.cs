using Microsoft.CodeAnalysis;

namespace RoslynSentinel.Engines.Core.Resolution;

/// <summary>Picks one symbol from a SymbolInfo only when the resolution is unambiguous about its containing type.</summary>
public static class CandidateSymbolPick
{
    /// <summary>Returns the bound symbol, or the first candidate when every candidate shares its containing type; otherwise null.</summary>
    public static ISymbol? FromSymbolInfo(SymbolInfo info)
    {
        if (info.Symbol is not null)
        {
            return info.Symbol;
        }

        if (info.CandidateSymbols is [var first, ..])
        {
            foreach (var candidate in info.CandidateSymbols)
            {
                if (!SymbolEqualityComparer.Default.Equals(candidate.ContainingType, first.ContainingType))
                {
                    return null;
                }
            }

            return first;
        }

        return null;
    }
}
