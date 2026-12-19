using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace RoslynSentinel.Engines.Advanced.Meta;

/// <summary>
/// Symbol and trivia checks shared by <see cref="ResultUnwrapEngine"/> and <see cref="ToolForwarderUnwrapEngine"/>. The envelope and
/// the runner are matched by name: an engine must not reference Common's envelope or Tools.Core.
/// </summary>
internal static class EnvelopeShapes
{
    internal const string EnvelopeNamespace = "RoslynSentinel.Common";
    internal const string EnvelopeTypeName = "SentinelCallToolResult";
    internal const string RunnerNamespace = "RoslynSentinel.Tools.Core";

    internal static bool IsComment(SyntaxTrivia trivia) =>
        trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
        || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

    internal static bool IsEnvelope(ITypeSymbol? type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.Name == EnvelopeTypeName && current.ContainingNamespace?.ToDisplayString() == EnvelopeNamespace)
            {
                return true;
            }
        }

        return false;
    }

    internal static bool ReturnsEnvelope(ITypeSymbol type) =>
        IsEnvelope(type)
        || (type is INamedTypeSymbol { Name: "Task" or "ValueTask", TypeArguments: [var result] } && IsEnvelope(result));

    internal static bool IsSingleArgumentEnvelope(ITypeSymbol type) =>
        type is INamedTypeSymbol { Name: EnvelopeTypeName, Arity: 1 } && IsEnvelope(type);

    internal static bool IsTaskOfSingleArgumentEnvelope(ITypeSymbol type) =>
        type is INamedTypeSymbol { Name: "Task", TypeArguments: [var result] } && IsSingleArgumentEnvelope(result);

    internal static bool IsTaskOfSingleArgumentEnvelope(ITypeSymbol type, out INamedTypeSymbol envelope)
    {
        if (type is INamedTypeSymbol { Name: "Task", TypeArguments: [INamedTypeSymbol result] } && IsSingleArgumentEnvelope(result))
        {
            envelope = result;
            return true;
        }

        envelope = null!;
        return false;
    }

    internal static bool ImplementsInterfaceMember(IMethodSymbol method) =>
        method.ContainingType.AllInterfaces
            .SelectMany(i => i.GetMembers(method.Name))
            .Any(m => SymbolEqualityComparer.Default.Equals(method.ContainingType.FindImplementationForInterfaceMember(m), method));

    internal static bool IsLogger(ITypeSymbol? type) => type is { Name: "ILogger", TypeKind: TypeKind.Interface };

    internal static int LineOf(SyntaxToken token) => token.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
}
