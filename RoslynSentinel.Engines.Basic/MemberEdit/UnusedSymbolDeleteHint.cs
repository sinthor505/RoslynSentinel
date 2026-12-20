using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Basic.MemberEdit;

/// <summary>A declaration can be deleted by the route that first checks it has no usages.</summary>
/// <param name="FilePath">The file that declares the symbol.</param>
/// <param name="SymbolName">The symbol's name.</param>
public sealed record UnusedSymbolDeleteHint(string FilePath, string SymbolName) : IEngineHint;
