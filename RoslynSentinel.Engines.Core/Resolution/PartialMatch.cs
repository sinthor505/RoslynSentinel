namespace RoslynSentinel.Engines.Core.Resolution;

/// <summary>
/// A resolved name lookup whose declaration may span several partial parts. Node is the first part in enumeration order; Parts holds every collapsed partial part (one element for a non-partial declaration).
/// </summary>
public sealed record PartialMatch<T>(T Node, System.Collections.Generic.IReadOnlyList<T> Parts) where T : Microsoft.CodeAnalysis.SyntaxNode;
