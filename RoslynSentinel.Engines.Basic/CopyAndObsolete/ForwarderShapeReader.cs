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

// The cause text of every refused memberNames entry, in one place. Each RefusedMembers string is "Name: cause".
public static class ForwarderRefusal
{
    // Property mode is not built yet; this is the one spot to change when it lands.
    public const string Property = "is a property; this tool retargets method forwarders only";

    public const string NotForwarderShape = "is a method but not a recognised forwarder shape (its body must be a single call '_field.M(...)', 'this._field.M(...)' or 'Type.M(...)' passing its own parameters, and it must not be async)";

    public static string NonMethod(string kind) => "is a " + kind + ", not a method; this tool retargets method forwarders only";

    public static string NoOverloadMatches(string name) => "is a method but no overload matches that parameter list; the bare name '" + name + "' covers every overload";

    public static string NotAMember(string className, IReadOnlyList<string> methodNames)
    {
        var listed = methodNames.Count > 0 ? "methods of '" + className + "' that can be named: " + string.Join(", ", methodNames) : "'" + className + "' declares no methods";
        return "is not a member of class '" + className + "' (" + listed + ")";
    }

    public static string Describe(string member, string cause) => member + ": " + cause;
}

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
                AddRefused(refused, ForwarderRefusal.Describe(DescribeMember(semanticModel, declaration, symbol, declarations), ForwarderRefusal.NotForwarderShape));
            }
        }

        if (memberNames is not null)
        {
            // A named entry that matched no method cannot be retargeted either; surface it rather than dropping it.
            for (var i = 0; i < memberNames.Count; i++)
            {
                if (!entryMatched[i])
                {
                    var entry = memberNames[i].Trim();
                    AddRefused(refused, ForwarderRefusal.Describe(entry, CauseForUnmatchedEntry(entry, classDeclaration, classSymbol)));
                }
            }
        }

        return new ForwarderReadResult(forwarders, refused);
    }

    private static string CauseForUnmatchedEntry(string entry, ClassDeclarationSyntax classDeclaration, INamedTypeSymbol classSymbol)
    {
        var open = entry.IndexOf('(');
        var namePart = open >= 0 ? entry.Substring(0, open).Trim() : entry;
        var angle = namePart.IndexOf('<');
        if (angle >= 0)
        {
            namePart = namePart.Substring(0, angle).Trim();
        }

        foreach (var member in classDeclaration.Members)
        {
            switch (member)
            {
                case MethodDeclarationSyntax method when method.Identifier.ValueText == namePart:
                    return ForwarderRefusal.NoOverloadMatches(namePart);
                case PropertyDeclarationSyntax property when property.Identifier.ValueText == namePart:
                    return ForwarderRefusal.Property;
                case FieldDeclarationSyntax field when field.Declaration.Variables.Any(v => v.Identifier.ValueText == namePart):
                    return ForwarderRefusal.NonMethod("field");
                case EventDeclarationSyntax eventDeclaration when eventDeclaration.Identifier.ValueText == namePart:
                    return ForwarderRefusal.NonMethod("event");
                case EventFieldDeclarationSyntax eventField when eventField.Declaration.Variables.Any(v => v.Identifier.ValueText == namePart):
                    return ForwarderRefusal.NonMethod("event");
                case BaseTypeDeclarationSyntax nested when nested.Identifier.ValueText == namePart:
                    return ForwarderRefusal.NonMethod("nested type");
                case DelegateDeclarationSyntax nestedDelegate when nestedDelegate.Identifier.ValueText == namePart:
                    return ForwarderRefusal.NonMethod("nested delegate type");
                case ConstructorDeclarationSyntax when namePart == classDeclaration.Identifier.ValueText:
                    return ForwarderRefusal.NonMethod("constructor");
            }
        }

        // Named methods of this declaration, from the same symbol the reader scans: the names a caller can pass.
        var methodNames = classDeclaration.Members.OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.ValueText).Distinct(StringComparer.Ordinal).ToList();
        return ForwarderRefusal.NotAMember(classSymbol.Name, methodNames);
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
