using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace RoslynSentinel.Engines.Core.Resolution;

/// <summary>The source line that identifies a declaration, for hints and verification.</summary>
public static class DeclarationLines
{
    /// <summary>
    /// The trimmed line holding the declaration's identifier, never an attribute line. A field, event field or local
    /// declaration statement gives its first variable's line; pass the declarator itself to pick another variable.
    /// Indexers and operators use their <c>this</c> keyword or operator token. Empty for a node that declares nothing.
    /// </summary>
    public static string IdentifierLine(SyntaxNode declaration, SourceText text)
    {
        var identifier = declaration switch
        {
            BaseTypeDeclarationSyntax type => type.Identifier,
            DelegateDeclarationSyntax @delegate => @delegate.Identifier,
            MethodDeclarationSyntax method => method.Identifier,
            ConstructorDeclarationSyntax constructor => constructor.Identifier,
            DestructorDeclarationSyntax destructor => destructor.Identifier,
            OperatorDeclarationSyntax @operator => @operator.OperatorToken,
            ConversionOperatorDeclarationSyntax conversion => conversion.Type.GetFirstToken(),
            PropertyDeclarationSyntax property => property.Identifier,
            IndexerDeclarationSyntax indexer => indexer.ThisKeyword,
            EventDeclarationSyntax @event => @event.Identifier,
            BaseFieldDeclarationSyntax field => field.Declaration.Variables.FirstOrDefault()?.Identifier ?? default,
            LocalDeclarationStatementSyntax local => local.Declaration.Variables.FirstOrDefault()?.Identifier ?? default,
            VariableDeclaratorSyntax declarator => declarator.Identifier,
            EnumMemberDeclarationSyntax enumMember => enumMember.Identifier,
            LocalFunctionStatementSyntax localFunction => localFunction.Identifier,
            ParameterSyntax parameter => parameter.Identifier,
            _ => default,
        };

        return identifier == default ? string.Empty : text.Lines.GetLineFromPosition(identifier.SpanStart).ToString().Trim();
    }
}
