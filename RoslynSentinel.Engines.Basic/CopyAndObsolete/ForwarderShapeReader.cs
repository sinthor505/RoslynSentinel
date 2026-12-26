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

/// <summary>ReceiverField is the old class's field the forwarder calls through; null for a static-type receiver.</summary>
public sealed record ForwarderMethod(IMethodSymbol Symbol, INamedTypeSymbol TargetType, ForwarderReceiverKind ReceiverKind, IFieldSymbol? ReceiverField, bool HasObsolete)
{
    public string? ReceiverFieldName => ReceiverField?.Name;
}

/// <summary>A property whose getter (and setter, when present) forward to the same-named member of a holder: <c>X P => _f.P;</c>. HolderName is the private field (null for StaticType).</summary>
public sealed record ForwarderProperty(IPropertySymbol Symbol, INamedTypeSymbol TargetType, ForwarderReceiverKind ReceiverKind, string? HolderName, bool HasGetter, bool HasSetter);

public sealed record ForwarderReadResult(IReadOnlyList<ForwarderMethod> Forwarders, IReadOnlyList<string> RefusedMembers, IReadOnlyList<ForwarderProperty> Properties);

// The cause text of every refused memberNames entry, in one place. Each RefusedMembers string is "Name: cause".
public static class ForwarderRefusal
{
    // A named property whose accessors are not a forwarder shape. Block reason: nothing to retarget callers onto; retry only by naming a property that has the shape.
    public const string Property = "is a property but not a forwarder shape (its getter must be '=> _field.Name', 'this._field.Name' or 'Type.Name' with the same member name as the property, any setter must be '_field.Name = value' on the same holder, and init accessors and initializers are not supported); name a property of that shape or retarget it by hand";

    // A property forwarder with no entry in propertyAccessors: the private holder cannot be named by callers.
    public static string MissingAccessor(string holder) => "is a property forwarder over the private holder '" + holder + "'; callers need a public accessor on the old class to reach it. Retry with propertyAccessors: {\"<this property>\": \"<public accessor path on the old class>\"}";

    // removeForwarders was requested together with a property forwarder.
    public const string PropertyNotRemovable = "is a property forwarder and removeForwarders does not remove properties, so it was not retargeted in this call; retarget it with a separate call naming it in memberNames and removeForwarders false";

    public const string AccessorEntryWithoutProperty = "has a propertyAccessors entry but is not a property forwarder selected by memberNames; name it in memberNames or drop the entry";

    public static string BadAccessorText(string property, string text) => "propertyAccessors entry for '" + property + "' is '" + text + "', which is not a member path; pass identifiers joined by dots, e.g. {\"" + property + "\": \"LoadTracking\"}";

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
        var properties = new List<ForwarderProperty>();
        if (semanticModel.GetDeclaredSymbol(classDeclaration) is not INamedTypeSymbol classSymbol)
        {
            return new ForwarderReadResult(forwarders, refused, properties);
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
            // A property is considered only when named; an omitted memberNames never selects one.
            foreach (var declaration in classDeclaration.Members.OfType<PropertyDeclarationSyntax>())
            {
                var propertyName = declaration.Identifier.ValueText;
                var matched = false;
                for (var i = 0; i < memberNames.Count; i++)
                {
                    if (memberNames[i].Trim() == propertyName)
                    {
                        entryMatched[i] = true;
                        matched = true;
                    }
                }

                if (!matched)
                {
                    continue;
                }

                var property = semanticModel.GetDeclaredSymbol(declaration) is IPropertySymbol propertySymbol ? TryReadPropertyForwarder(semanticModel, declaration, propertySymbol, classSymbol) : null;
                if (property is not null)
                {
                    properties.Add(property);
                }
                else
                {
                    AddRefused(refused, ForwarderRefusal.Describe(propertyName, ForwarderRefusal.Property));
                }
            }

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

        return new ForwarderReadResult(forwarders, refused, properties);
    }

    private static ForwarderProperty? TryReadPropertyForwarder(SemanticModel semanticModel, PropertyDeclarationSyntax declaration, IPropertySymbol symbol, INamedTypeSymbol classSymbol)
    {
        if (declaration.Initializer is not null)
        {
            return null;
        }

        ExpressionSyntax? getter = null;
        ExpressionSyntax? setter = null;
        var hasGetter = false;
        var hasSetter = false;
        if (declaration.ExpressionBody is { } arrow)
        {
            hasGetter = true;
            getter = arrow.Expression;
        }
        else if (declaration.AccessorList is { } list)
        {
            foreach (var accessor in list.Accessors)
            {
                var expression = GetSingleExpression(accessor.ExpressionBody, accessor.Body);
                if (accessor.IsKind(SyntaxKind.GetAccessorDeclaration) && !hasGetter)
                {
                    hasGetter = true;
                    getter = expression;
                }
                else if (accessor.IsKind(SyntaxKind.SetAccessorDeclaration) && !hasSetter)
                {
                    hasSetter = true;
                    setter = expression;
                }
                else
                {
                    // An init accessor, an event-style accessor or a repeated accessor.
                    return null;
                }
            }
        }

        if (!hasGetter || getter is null || (hasSetter && setter is null))
        {
            return null;
        }

        if (!TryReadHolderAccess(semanticModel, getter, symbol.Name, classSymbol, out var kind, out var holderName, out var targetType))
        {
            return null;
        }

        if (hasSetter)
        {
            if (setter is not AssignmentExpressionSyntax assignment
                || !assignment.IsKind(SyntaxKind.SimpleAssignmentExpression)
                || assignment.Right is not IdentifierNameSyntax { Identifier.ValueText: "value" }
                || !TryReadHolderAccess(semanticModel, assignment.Left, symbol.Name, classSymbol, out var setKind, out var setHolderName, out _)
                || setKind != kind
                || setHolderName != holderName)
            {
                return null;
            }
        }

        return new ForwarderProperty(symbol, targetType!, kind, holderName, hasGetter, hasSetter);
    }

    private static ExpressionSyntax? GetSingleExpression(ArrowExpressionClauseSyntax? arrow, BlockSyntax? block)
    {
        if (arrow is not null)
        {
            return arrow.Expression;
        }

        if (block is { Statements.Count: 1 })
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

    // Reads '_f.Name', 'this._f.Name' or 'Type.Name' where Name is the property's own name and binds to a property or field of the holder.
    private static bool TryReadHolderAccess(SemanticModel semanticModel, ExpressionSyntax expression, string memberName, INamedTypeSymbol classSymbol, out ForwarderReceiverKind kind, out string? holderName, out INamedTypeSymbol? targetType)
    {
        kind = default;
        holderName = null;
        targetType = null;
        if (expression is not MemberAccessExpressionSyntax access
            || !access.IsKind(SyntaxKind.SimpleMemberAccessExpression)
            || access.Name is not IdentifierNameSyntax { Identifier.ValueText: var accessedName }
            || accessedName != memberName
            || semanticModel.GetSymbolInfo(access).Symbol is not { Kind: SymbolKind.Property or SymbolKind.Field } targetSymbol)
        {
            return false;
        }

        var receiver = access.Expression;
        if (receiver is MemberAccessExpressionSyntax thisAccess
            && thisAccess.IsKind(SyntaxKind.SimpleMemberAccessExpression)
            && thisAccess.Expression is ThisExpressionSyntax
            && semanticModel.GetSymbolInfo(thisAccess).Symbol is IFieldSymbol thisField
            && IsInstanceFieldOf(thisField, classSymbol)
            && thisField.Type is INamedTypeSymbol thisFieldType
            && !targetSymbol.IsStatic)
        {
            kind = ForwarderReceiverKind.ThisField;
            holderName = thisField.Name;
            targetType = thisFieldType;
            return true;
        }

        if (receiver is IdentifierNameSyntax or MemberAccessExpressionSyntax or AliasQualifiedNameSyntax)
        {
            var receiverSymbol = semanticModel.GetSymbolInfo(receiver).Symbol;
            if (receiverSymbol is IFieldSymbol field
                && receiver is IdentifierNameSyntax
                && IsInstanceFieldOf(field, classSymbol)
                && field.Type is INamedTypeSymbol fieldType
                && !targetSymbol.IsStatic)
            {
                kind = ForwarderReceiverKind.Field;
                holderName = field.Name;
                targetType = fieldType;
                return true;
            }

            if (receiverSymbol is INamedTypeSymbol staticType
                && targetSymbol.IsStatic
                && !SymbolEqualityComparer.Default.Equals(staticType.OriginalDefinition, classSymbol.OriginalDefinition))
            {
                kind = ForwarderReceiverKind.StaticType;
                targetType = staticType;
                return true;
            }
        }

        return false;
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
            return new ForwarderMethod(symbol, thisFieldType, ForwarderReceiverKind.ThisField, thisField, hasObsolete);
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
                return new ForwarderMethod(symbol, fieldType, ForwarderReceiverKind.Field, field, hasObsolete);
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
