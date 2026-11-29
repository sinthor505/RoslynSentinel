using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace RoslynSentinel.Engines.Basic;

public enum ForwarderReceiverKind
{
    Field,
    ThisField,
    StaticType,
}

public sealed record ForwarderMethod(IMethodSymbol Symbol, INamedTypeSymbol TargetType, ForwarderReceiverKind ReceiverKind, string? ReceiverFieldName, bool HasObsolete);

public sealed record ForwarderReadResult(IReadOnlyList<ForwarderMethod> Forwarders, IReadOnlyList<string> RefusedMembers);

public static class ForwarderShapeReader
{
    public static ForwarderReadResult Read(SemanticModel semanticModel, ClassDeclarationSyntax classDeclaration, IReadOnlyList<string>? memberNames)
    {
        throw new NotImplementedException();
        // TODO implement (Step 7)
    }
}
