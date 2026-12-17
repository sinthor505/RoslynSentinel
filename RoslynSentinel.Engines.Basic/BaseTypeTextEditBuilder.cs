using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Engines.Basic.DeclarationEdit;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// Builds minimal text-span edits for adding/removing a base type or interface on a type declaration. Like
/// <see cref="AttributeTextEditBuilder"/>, every edit is expressed against ONE original source text, so edits on a
/// nested type and its containing type compose by construction (their base lists never overlap), and nothing outside
/// the edited base list is re-formatted. Compose with <see cref="AttributeTextEditBuilder.TryApply"/>.
/// </summary>
public static class BaseTypeTextEditBuilder
{
    /// <summary>Builds the insertion of <paramref name="baseTypeName"/> into the type's base list (creating the list when absent).</summary>
    public static AttributeTextEditBuilder.TextEdit BuildAddEdit(int editIndex, BaseTypeDeclarationSyntax type, string baseTypeName)
    {
        var baseList = type.BaseList;
        if (baseList != null && baseList.Types.Count > 0)
        {
            var end = baseList.Types[baseList.Types.Count - 1].Span.End;
            return new AttributeTextEditBuilder.TextEdit(end, end, ", " + baseTypeName, editIndex);
        }

        if (baseList != null)
        {
            var afterColon = baseList.ColonToken.Span.End;
            return new AttributeTextEditBuilder.TextEdit(afterColon, afterColon, " " + baseTypeName, editIndex);
        }

        var anchor = GetBaseListAnchorEnd(type);
        return new AttributeTextEditBuilder.TextEdit(anchor, anchor, " : " + baseTypeName, editIndex);
    }

    /// <summary>
    /// Builds the edit that removes every base type matched by <see cref="FindMatches"/> for <paramref name="baseTypeName"/>.
    /// Removing all of them removes the whole base list (including the colon); otherwise only the kept types are rewritten in place.
    /// Returns null when no base type matched.
    /// </summary>
    public static AttributeTextEditBuilder.TextEdit? BuildRemoveEdit(int editIndex, BaseTypeDeclarationSyntax type, string baseTypeName)
    {
        var baseList = type.BaseList;
        if (baseList == null || baseList.Types.Count == 0)
        {
            return null;
        }

        var matches = FindMatches(baseList, baseTypeName);
        if (matches.Count == 0)
        {
            return null;
        }

        var remaining = baseList.Types.Where(t => !matches.Contains(t)).ToList();
        if (remaining.Count == 0)
        {
            return new AttributeTextEditBuilder.TextEdit(GetBaseListAnchorEnd(type), baseList.Span.End, string.Empty, editIndex);
        }

        var start = baseList.Types[0].SpanStart;
        var end = baseList.Types[baseList.Types.Count - 1].Span.End;
        return new AttributeTextEditBuilder.TextEdit(start, end, string.Join(", ", remaining.Select(t => t.ToString())), editIndex);
    }

    /// <summary>
    /// The shared matcher for base types, used by REMOVE. Tier 1 is <see cref="FindExactMatches"/>. Only when tier 1 is empty, a loose candidate counts: an entry whose text ends with
    /// "." + name (the caller omitted the namespace), or, for a bare name, a generic entry with the same simple name
    /// (IComparable matches IComparable&lt;int&gt;). Loose candidates are returned only when there is exactly one.
    /// </summary>
    public static IReadOnlyList<BaseTypeSyntax> FindMatches(BaseListSyntax? baseList, string baseTypeName)
    {
        if (baseList == null)
        {
            return Array.Empty<BaseTypeSyntax>();
        }

        var exact = FindExactMatches(baseList, baseTypeName);
        if (exact.Count > 0)
        {
            return exact;
        }

        var wantedSyntax = SyntaxFactory.ParseTypeName(baseTypeName.Trim());
        var wanted = NormalizeTypeText(wantedSyntax);
        var loose = baseList.Types.Where(t => IsLooseMatch(t.Type, wantedSyntax, wanted)).ToList();
        return loose.Count == 1 ? loose : Array.Empty<BaseTypeSyntax>();
    }

    /// <summary>
    /// Tier 1 matcher for base types: the entries whose type text equals the name (whitespace and a leading "global::"
    /// ignored). ADD goes through IsAlreadyListed, which tries this first, so a bare IComparable is not treated as present when only IComparable&lt;T&gt; is listed.
    /// Returns an empty list when no entry matches exactly.
    /// </summary>
    public static IReadOnlyList<BaseTypeSyntax> FindExactMatches(BaseListSyntax? baseList, string baseTypeName)
    {
        if (baseList == null)
        {
            return Array.Empty<BaseTypeSyntax>();
        }

        var wanted = NormalizeTypeText(SyntaxFactory.ParseTypeName(baseTypeName.Trim()));
        return baseList.Types.Where(t => NormalizeTypeText(t.Type) == wanted).ToList();
    }

    /// <summary>
    /// ADD's idempotency check: true when the base list already holds <paramref name="baseTypeName"/>.
    /// Tier 1 is <see cref="FindExactMatches"/>. Otherwise the name is bound in the type's scope, so System.IDisposable
    /// matches a listed IDisposable and the reverse; different types (A.IFoo and B.IFoo, IComparable and IComparable&lt;int&gt;) do not.
    /// A name that does not bind there counts as present only when exactly one entry ends with "." + name.
    /// </summary>
    public static bool IsAlreadyListed(SemanticModel model, BaseTypeDeclarationSyntax type, string baseTypeName)
    {
        var baseList = type.BaseList;
        if (baseList == null)
        {
            return false;
        }

        if (FindExactMatches(baseList, baseTypeName).Count > 0)
        {
            return true;
        }

        var wantedSyntax = SyntaxFactory.ParseTypeName(baseTypeName.Trim());
        var wanted = model.GetSpeculativeTypeInfo(baseList.Types[0].SpanStart, wantedSyntax, SpeculativeBindingOption.BindAsTypeOrNamespace).Type;
        if (wanted is not null && wanted.TypeKind != TypeKind.Error)
        {
            return baseList.Types.Any(t => SymbolEqualityComparer.Default.Equals(model.GetTypeInfo(t.Type).Type, wanted));
        }

        var wantedText = NormalizeTypeText(wantedSyntax);
        return baseList.Types.Count(t => NormalizeTypeText(t.Type).EndsWith("." + wantedText, StringComparison.Ordinal)) == 1;
    }

    private static bool IsLooseMatch(TypeSyntax entry, TypeSyntax wantedSyntax, string wanted)
    {
        if (NormalizeTypeText(entry).EndsWith("." + wanted, StringComparison.Ordinal))
        {
            return true;
        }

        return wantedSyntax is IdentifierNameSyntax identifier
            && RightmostName(entry) is GenericNameSyntax generic
            && generic.Identifier.ValueText == identifier.Identifier.ValueText;
    }

    private static SimpleNameSyntax? RightmostName(TypeSyntax type) => type switch
    {
        QualifiedNameSyntax qualified => qualified.Right,
        AliasQualifiedNameSyntax alias => alias.Name,
        SimpleNameSyntax simple => simple,
        _ => null,
    };

    private static string NormalizeTypeText(TypeSyntax type)
    {
        var text = string.Concat(type.DescendantTokens().Select(t => t.Text));
        return text.StartsWith("global::", StringComparison.Ordinal) ? text.Substring("global::".Length) : text;
    }

    /// <summary>The end of whatever syntax a base list directly follows: primary-constructor parameters, type parameters, or the identifier.</summary>
    private static int GetBaseListAnchorEnd(BaseTypeDeclarationSyntax type)
    {
        if (type is TypeDeclarationSyntax typeDeclaration)
        {
            if (typeDeclaration.ParameterList != null)
            {
                return typeDeclaration.ParameterList.Span.End;
            }

            if (typeDeclaration.TypeParameterList != null)
            {
                return typeDeclaration.TypeParameterList.Span.End;
            }
        }

        return type.Identifier.Span.End;
    }
}
