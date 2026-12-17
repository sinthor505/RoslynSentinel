using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace RoslynSentinel.Engines.Basic.CopyAndObsolete;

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
        var forwarders = new List<ForwarderMethod>();
        var refused = new List<string>();
        if (semanticModel.GetDeclaredSymbol(classDeclaration) is not INamedTypeSymbol classSymbol)
        {
            return new ForwarderReadResult(forwarders, refused);
        }

        var obsoleteType = semanticModel.Compilation.GetTypeByMetadataName("System.ObsoleteAttribute");
        var declarations = classDeclaration.Members.OfType<MethodDeclarationSyntax>().ToList();
        var entryMatched = new bool[memberNames?.Count ?? 0];

        foreach (var declaration in declarations)
        {
            if (semanticModel.GetDeclaredSymbol(declaration) is not IMethodSymbol symbol)
            {
                continue;
            }

            var hasObsolete = HasObsolete(symbol, obsoleteType);
            var forwarder = TryReadForwarder(semanticModel, declaration, symbol, classSymbol, hasObsolete);

            bool selected;
            if (memberNames is null)
            {
                // Null selection: every delegating method and every [Obsolete] method is selected.
                selected = forwarder is not null || hasObsolete;
            }
            else
            {
                selected = false;
                for (var i = 0; i < memberNames.Count; i++)
                {
                    if (EntryMatches(memberNames[i], semanticModel, declaration, symbol))
                    {
                        entryMatched[i] = true;
                        selected = true;
                    }
                }
            }

            if (!selected)
            {
                continue;
            }

            if (forwarder is not null)
            {
                forwarders.Add(forwarder);
            }
            else
            {
                AddRefused(refused, DescribeMember(semanticModel, declaration, symbol, declarations));
            }
        }

        if (memberNames is not null)
        {
            // A named entry that matched no method cannot be retargeted either; surface it rather than dropping it.
            for (var i = 0; i < memberNames.Count; i++)
            {
                if (!entryMatched[i])
                {
                    AddRefused(refused, memberNames[i].Trim());
                }
            }
        }

        return new ForwarderReadResult(forwarders, refused);
    }

    private static void AddRefused(List<string> refused, string text)
    {
        if (!refused.Contains(text, StringComparer.Ordinal))
        {
            refused.Add(text);
        }
    }

    private static string DescribeMember(SemanticModel semanticModel, MethodDeclarationSyntax declaration, IMethodSymbol symbol, List<MethodDeclarationSyntax> declarations)
    {
        var name = declaration.Identifier.ValueText;
        var overloaded = declarations.Count(d => d.Identifier.ValueText == name) > 1;
        if (!overloaded)
        {
            return name;
        }

        var parameters = string.Join(", ", symbol.Parameters.Select(p => p.Type.ToMinimalDisplayString(semanticModel, declaration.SpanStart)));
        return name + "(" + parameters + ")";
    }

    private static bool HasObsolete(IMethodSymbol symbol, INamedTypeSymbol? obsoleteType)
    {
        if (obsoleteType is null)
        {
            return false;
        }

        // Matched by attribute class symbol, never by text: any message and any DiagnosticId qualifies.
        return symbol.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, obsoleteType));
    }

    private static bool IsInstanceFieldOf(IFieldSymbol field, INamedTypeSymbol classSymbol)
    {
        return !field.IsStatic
            && !field.IsConst
            && SymbolEqualityComparer.Default.Equals(field.ContainingType.OriginalDefinition, classSymbol.OriginalDefinition);
    }

    private static ExpressionSyntax? GetSingleExpression(MethodDeclarationSyntax declaration)
    {
        if (declaration.ExpressionBody is not null)
        {
            return declaration.ExpressionBody.Expression;
        }

        if (declaration.Body is { Statements.Count: 1 } block)
        {
            return block.Statements[0] switch
            {
                ReturnStatementSyntax returnStatement => returnStatement.Expression,
                ExpressionStatementSyntax expressionStatement => expressionStatement.Expression,
                _ => null,
            };
        }

        return null;
    }

    private static bool ArgumentsAreOwnParameters(SemanticModel semanticModel, InvocationExpressionSyntax invocation, IMethodSymbol symbol)
    {
        var arguments = invocation.ArgumentList.Arguments;
        if (arguments.Count != symbol.Parameters.Length)
        {
            return false;
        }

        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            if (argument.NameColon is not null
                || argument.Expression is not IdentifierNameSyntax
                || semanticModel.GetSymbolInfo(argument.Expression).Symbol is not IParameterSymbol parameter
                || !SymbolEqualityComparer.Default.Equals(parameter, symbol.Parameters[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static List<string> SplitTopLevel(string text)
    {
        var parts = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return parts;
        }

        var depth = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '<' or '(' or '[')
            {
                depth++;
            }
            else if (c is '>' or ')' or ']')
            {
                depth--;
            }
            else if (c == ',' && depth == 0)
            {
                parts.Add(text.Substring(start, i - start));
                start = i + 1;
            }
        }

        parts.Add(text.Substring(start));
        return parts;
    }

    private static string StripWhitespace(string text)
    {
        return new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray());
    }

    private static bool EntryMatches(string entry, SemanticModel semanticModel, MethodDeclarationSyntax declaration, IMethodSymbol symbol)
    {
        var trimmed = entry.Trim();
        var open = trimmed.IndexOf('(');
        var namePart = open >= 0 ? trimmed.Substring(0, open).Trim() : trimmed;

        // Tolerate a generic arity suffix such as Save<T>.
        var angle = namePart.IndexOf('<');
        if (angle >= 0)
        {
            namePart = namePart.Substring(0, angle).Trim();
        }

        if (namePart != declaration.Identifier.ValueText)
        {
            return false;
        }

        if (open < 0)
        {
            // Bare name: every overload.
            return true;
        }

        var close = trimmed.LastIndexOf(')');
        if (close < open)
        {
            return false;
        }

        var wanted = SplitTopLevel(trimmed.Substring(open + 1, close - open - 1));
        if (wanted.Count != symbol.Parameters.Length)
        {
            return false;
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            var wantedText = StripWhitespace(wanted[i]).Replace("global::", string.Empty);
            var type = symbol.Parameters[i].Type;
            var forms = new[]
            {
                type.ToMinimalDisplayString(semanticModel, declaration.SpanStart),
                type.ToDisplayString(),
                type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                type.WithNullableAnnotation(NullableAnnotation.None).ToMinimalDisplayString(semanticModel, declaration.SpanStart),
                type.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString(),
            };
            if (!forms.Any(f => StripWhitespace(f).Replace("global::", string.Empty) == wantedText))
            {
                return false;
            }
        }

        return true;
    }

    private static ForwarderMethod? TryReadForwarder(SemanticModel semanticModel, MethodDeclarationSyntax declaration, IMethodSymbol symbol, INamedTypeSymbol classSymbol, bool hasObsolete)
    {
        if (declaration.Modifiers.Any(m => m.IsKind(SyntaxKind.AsyncKeyword)))
        {
            return null;
        }

        var bodyExpression = GetSingleExpression(declaration);
        if (bodyExpression is not InvocationExpressionSyntax invocation
            || invocation.Expression is not MemberAccessExpressionSyntax access
            || !access.IsKind(SyntaxKind.SimpleMemberAccessExpression))
        {
            return null;
        }

        // A generic name M<T> counts as the same name as M.
        if (access.Name.Identifier.ValueText != declaration.Identifier.ValueText)
        {
            return null;
        }

        if (!ArgumentsAreOwnParameters(semanticModel, invocation, symbol))
        {
            return null;
        }

        if (semanticModel.GetSymbolInfo(invocation).Symbol is not IMethodSymbol invoked
            || invoked.ReducedFrom is not null)
        {
            // Unresolved, or an extension method called with instance syntax: not a delegation to a member of the target type.
            return null;
        }

        var receiver = access.Expression;

        // this._f.M(...)
        if (receiver is MemberAccessExpressionSyntax thisAccess
            && thisAccess.IsKind(SyntaxKind.SimpleMemberAccessExpression)
            && thisAccess.Expression is ThisExpressionSyntax
            && semanticModel.GetSymbolInfo(thisAccess).Symbol is IFieldSymbol thisField
            && IsInstanceFieldOf(thisField, classSymbol)
            && thisField.Type is INamedTypeSymbol thisFieldType
            && !invoked.IsStatic)
        {
            return new ForwarderMethod(symbol, thisFieldType, ForwarderReceiverKind.ThisField, thisField.Name, hasObsolete);
        }

        // _f.M(...) or Type.M(...)
        if (receiver is IdentifierNameSyntax or MemberAccessExpressionSyntax or AliasQualifiedNameSyntax)
        {
            var receiverSymbol = semanticModel.GetSymbolInfo(receiver).Symbol;
            if (receiverSymbol is IFieldSymbol field
                && receiver is IdentifierNameSyntax
                && IsInstanceFieldOf(field, classSymbol)
                && field.Type is INamedTypeSymbol fieldType
                && !invoked.IsStatic)
            {
                return new ForwarderMethod(symbol, fieldType, ForwarderReceiverKind.Field, field.Name, hasObsolete);
            }

            if (receiverSymbol is INamedTypeSymbol staticType
                && invoked.IsStatic
                && !SymbolEqualityComparer.Default.Equals(staticType.OriginalDefinition, classSymbol.OriginalDefinition))
            {
                return new ForwarderMethod(symbol, staticType, ForwarderReceiverKind.StaticType, null, hasObsolete);
            }
        }

        return null;
    }
}
