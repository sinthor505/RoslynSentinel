using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// Which direct members a whole-type replace drops. Members are compared by kind, name, generic arity and parameter types,
/// syntactically and only over the two declarations given (other parts of a partial type are not looked at). A record's
/// positional parameters count as properties. A nested type that both declare is compared the same way, enum values included.
/// </summary>
internal static class TypeReplaceMemberDiff
{
    /// <summary>"kind signature" of every member of <paramref name="oldType"/> that <paramref name="newType"/> does not declare, in source order.</summary>
    public static IReadOnlyList<string> Dropped(TypeDeclarationSyntax oldType, TypeDeclarationSyntax newType)
    {
        var dropped = new List<string>();
        Collect(oldType, [newType], string.Empty, dropped);
        return dropped;
    }

    private static void Collect(BaseTypeDeclarationSyntax oldType, IReadOnlyList<BaseTypeDeclarationSyntax> newTypes, string prefix, List<string> dropped)
    {
        var declared = newTypes.SelectMany(Describe).ToList();
        foreach (var (kind, signature, nested) in Describe(oldType).DistinctBy(m => (m.Kind, m.Signature)))
        {
            var matches = declared.Where(m => m.Kind == kind && m.Signature == signature).ToList();
            if (matches.Count == 0)
            {
                dropped.Add($"{kind} {prefix}{signature}");
            }
            else if (nested != null)
            {
                Collect(nested, matches.Select(m => m.Nested).OfType<BaseTypeDeclarationSyntax>().ToList(), $"{prefix}{signature}.", dropped);
            }
        }
    }

    private static IEnumerable<(string Kind, string Signature, BaseTypeDeclarationSyntax? Nested)> Describe(BaseTypeDeclarationSyntax type)
    {
        if (type is EnumDeclarationSyntax enumType)
        {
            foreach (var value in enumType.Members)
            {
                yield return ("enum value", value.Identifier.ValueText, null);
            }

            yield break;
        }

        if (type is RecordDeclarationSyntax { ParameterList: { } positional })
        {
            foreach (var parameter in positional.Parameters)
            {
                yield return ("property", parameter.Identifier.ValueText, null);
            }
        }

        foreach (var member in ((TypeDeclarationSyntax)type).Members)
        {
            switch (member)
            {
                case MethodDeclarationSyntax method:
                    yield return ("method", $"{Explicit(method.ExplicitInterfaceSpecifier)}{method.Identifier.ValueText}{Arity(method.TypeParameterList)}({Types(method.ParameterList)})", null);
                    break;
                case ConstructorDeclarationSyntax ctor:
                    var ctorKind = ctor.Modifiers.Any(SyntaxKind.StaticKeyword) ? "static constructor" : "constructor";
                    yield return (ctorKind, $"{ctor.Identifier.ValueText}({Types(ctor.ParameterList)})", null);
                    break;
                case DestructorDeclarationSyntax destructor:
                    yield return ("destructor", $"~{destructor.Identifier.ValueText}()", null);
                    break;
                case PropertyDeclarationSyntax property:
                    yield return ("property", $"{Explicit(property.ExplicitInterfaceSpecifier)}{property.Identifier.ValueText}", null);
                    break;
                case IndexerDeclarationSyntax indexer:
                    yield return ("indexer", $"{Explicit(indexer.ExplicitInterfaceSpecifier)}this[{Types(indexer.ParameterList)}]", null);
                    break;
                case EventDeclarationSyntax evt:
                    yield return ("event", $"{Explicit(evt.ExplicitInterfaceSpecifier)}{evt.Identifier.ValueText}", null);
                    break;
                case BaseFieldDeclarationSyntax field:
                    var fieldKind = field is EventFieldDeclarationSyntax ? "event" : "field";
                    foreach (var variable in field.Declaration.Variables)
                    {
                        yield return (fieldKind, variable.Identifier.ValueText, null);
                    }

                    break;
                case OperatorDeclarationSyntax op:
                    yield return ("operator", $"{Explicit(op.ExplicitInterfaceSpecifier)}{op.OperatorToken.Text}({Types(op.ParameterList)})", null);
                    break;
                case ConversionOperatorDeclarationSyntax conversion:
                    yield return ("conversion operator", $"{conversion.ImplicitOrExplicitKeyword.Text} {TypeText(conversion.Type)}({Types(conversion.ParameterList)})", null);
                    break;
                case DelegateDeclarationSyntax delegateType:
                    yield return ("delegate", $"{delegateType.Identifier.ValueText}{Arity(delegateType.TypeParameterList)}", null);
                    break;
                case BaseTypeDeclarationSyntax nested:
                    var nestedArity = Arity((nested as TypeDeclarationSyntax)?.TypeParameterList);
                    yield return (TypeKindName(nested), $"{nested.Identifier.ValueText}{nestedArity}", nested);
                    break;
            }
        }
    }

    private static string TypeKindName(BaseTypeDeclarationSyntax type) => type.Kind() switch
    {
        SyntaxKind.RecordDeclaration => "record",
        SyntaxKind.RecordStructDeclaration => "record struct",
        SyntaxKind.StructDeclaration => "struct",
        SyntaxKind.InterfaceDeclaration => "interface",
        SyntaxKind.EnumDeclaration => "enum",
        _ => "class"
    };

    private static string Explicit(ExplicitInterfaceSpecifierSyntax? specifier) => specifier == null ? string.Empty : $"{TypeText(specifier.Name)}.";

    private static string Arity(TypeParameterListSyntax? typeParameters) =>
        typeParameters == null ? string.Empty : $"<{new string(',', typeParameters.Parameters.Count - 1)}>";

    private static string Types(BaseParameterListSyntax parameters) => string.Join(", ", parameters.Parameters.Select(ParameterType));

    // ref/out/in are part of a signature; params, this and default values are not.
    private static string ParameterType(ParameterSyntax parameter)
    {
        var passing = parameter.Modifiers
            .Where(m => m.IsKind(SyntaxKind.RefKeyword) || m.IsKind(SyntaxKind.OutKeyword) || m.IsKind(SyntaxKind.InKeyword))
            .Select(m => m.Text + " ");
        var type = parameter.Type == null ? string.Empty : TypeText(parameter.Type);

        // "string?" and "object?" are annotations, not different parameter types.
        // NOTE: a nullable annotation on any other reference type reads as a changed parameter type here (needs a semantic model), so the old signature is also reported as dropped; the written source is unaffected.
        if (type is "string?" or "object?")
        {
            type = type.TrimEnd('?');
        }

        return string.Concat(passing) + type;
    }

    private static string TypeText(TypeSyntax type)
    {
        // Token texts joined so that layout differences compare equal: a space only after a comma and between two words.
        var text = new System.Text.StringBuilder();
        foreach (var token in type.DescendantTokens())
        {
            if (text.Length > 0 && token.Text.Length > 0 && (text[^1] == ',' || (char.IsLetterOrDigit(text[^1]) && char.IsLetterOrDigit(token.Text[0]))))
            {
                text.Append(' ');
            }

            text.Append(token.Text);
        }

        return text.ToString();
    }
}
