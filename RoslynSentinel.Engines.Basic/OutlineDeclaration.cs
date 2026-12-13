using Microsoft.CodeAnalysis;
using RoslynSentinel.Engines.Basic.Data;

namespace RoslynSentinel.Engines.Basic;

/// <summary>One outline entry paired with the syntax node that declares it, so callers that need node-based data (for example a namespace's full docCommentId) can reach the node without widening OutlineItem, which GetFileOutline serializes.</summary>
public sealed record OutlineDeclaration(OutlineItem Item, SyntaxNode Node);
