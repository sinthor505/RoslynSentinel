using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Resolution;

namespace RoslynSentinel.Engines.Core.Resolution;

/// <summary>
/// Signature entries such as <c>Run(int)</c>: splitting one from a member name, matching it against a method or
/// constructor declaration, and printing the entry that selects a declaration.
/// </summary>
public static class SignatureEntries
{
    private const string TightCharacters = "<>,[]?.()";

    /// <summary>True when the entry is a signature (contains '('), false when it is a bare name.</summary>
    public static bool IsSignatureEntry(string entry) => entry.Contains('(');

    /// <summary>
    /// Collapses whitespace runs to one space and removes whitespace adjacent to any of <c>&lt; &gt; , [ ] ? . ( )</c>;
    /// the result is trimmed. Idempotent. Applied to both the caller's text and declaration text before comparing.
    /// </summary>
    public static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace && !TightCharacters.Contains(c) && !TightCharacters.Contains(builder[builder.Length - 1]))
            {
                builder.Append(' ');
            }

            pendingSpace = false;
            builder.Append(c);
        }

        return builder.ToString();
    }

    /// <summary>
    /// The bare-name part of a member entry or printed signature: the text before '(' and before any type-parameter list.
    /// <c>Run(int x)</c>, <c>Run&lt;T&gt;(T)</c> and <c>Run</c> all give <c>Run</c>.
    /// </summary>
    public static string NameOf(string text)
    {
        var end = text.IndexOfAny(new[] { '(', '<' });
        return (end < 0 ? text : text.Substring(0, end)).Trim();
    }

    /// <summary>
    /// Loose match of a signature entry against a method or constructor declaration. The text before '(' is
    /// ignored (the caller already matched the bare name). Each parameter is compared as a key: its significant modifiers
    /// (ref, out, in, params, this) plus its whitespace-normalized type text as written. Parameter names, default values and
    /// the type parameters of a generic method are not compared, so <c>Run(int x)</c> and <c>Run(int)</c> both match
    /// <c>int Run(int x)</c>, and <c>Run&lt;T&gt;(T)</c> or <c>Run(T)</c> match <c>void Run&lt;T&gt;(T value)</c>.
    /// Operators, conversion operators, destructors and entries without both '(' and ')' never match.
    /// </summary>
    public static bool MatchesSignature(BaseMethodDeclarationSyntax declaration, string signatureEntry)
    {
        if (declaration is OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax or DestructorDeclarationSyntax)
        {
            return false;
        }

        var open = signatureEntry.IndexOf('(');
        var close = signatureEntry.LastIndexOf(')');
        if (open < 0 || close < open)
        {
            return false;
        }

        var inner = signatureEntry.Substring(open + 1, close - open - 1);
        var entryParameters = SyntaxFactory.ParseParameterList("(" + inner + ")").Parameters;
        var entryKeys = entryParameters.Select(ParameterKey).ToList();
        var declaredKeys = declaration.ParameterList.Parameters.Select(ParameterKey).ToList();
        return entryKeys.SequenceEqual(declaredKeys, StringComparer.Ordinal);
    }

    /// <summary>
    /// The candidates a signature entry selects. Those whose declaration matches as written
    /// (<see cref="MatchesSignature"/>) win; only when none does, those that differ from the entry in nullable reference
    /// annotations alone, at any depth (<c>Run(Action&lt;string&gt;)</c> selects <c>Run(Action&lt;string&gt;?)</c>).
    /// <c>int</c> and <c>int?</c> are different types and never select each other. The second tier needs the candidate's
    /// symbol; a candidate whose <paramref name="symbol"/> is null can only match as written.
    /// </summary>
    public static List<T> SelectBySignature<T>(
        IReadOnlyList<T> candidates, string signatureEntry, Func<T, BaseMethodDeclarationSyntax?> declaration, Func<T, IMethodSymbol?> symbol)
    {
        var exact = candidates.Where(c => declaration(c) is { } node && MatchesSignature(node, signatureEntry)).ToList();
        if (exact.Count > 0)
        {
            return exact;
        }

        return candidates
            .Where(c => declaration(c) is { } node && symbol(c) is { } method && MatchesIgnoringNullableAnnotations(node, method, signatureEntry))
            .ToList();
    }

    /// <summary>
    /// The row with every retry selection naming the declaration's own signature entry, so a retry keeps the parameter types.
    /// A row without a selection gets the entry alone when no other declaration in <paramref name="all"/> matches it.
    /// </summary>
    public static AmbiguousCandidate NameBySignature(AmbiguousCandidate row, BaseMethodDeclarationSyntax declaration, IReadOnlyList<BaseMethodDeclarationSyntax> all)
    {
        if (SignatureEntryOf(declaration) is not { } entry)
        {
            return row;
        }

        if (row.Selections is { Count: > 0 } selections)
        {
            return row with { Selections = selections.Select(selection => selection with { Name = entry }).ToList() };
        }

        return all.Count(other => MatchesSignature(other, entry)) == 1
            ? row with
            {
                Selections = new List<CandidateSelection> { new() { Name = entry } }
            }
            : row;
    }

    private static bool MatchesIgnoringNullableAnnotations(BaseMethodDeclarationSyntax declaration, IMethodSymbol method, string signatureEntry)
    {
        var open = signatureEntry.IndexOf('(');
        var close = signatureEntry.LastIndexOf(')');
        if (declaration is not (MethodDeclarationSyntax or ConstructorDeclarationSyntax) || open < 0 || close < open)
        {
            return false;
        }

        var written = SyntaxFactory.ParseParameterList("(" + signatureEntry.Substring(open + 1, close - open - 1) + ")").Parameters;
        var declared = declaration.ParameterList.Parameters;
        if (written.Count != declared.Count || method.Parameters.Length != declared.Count)
        {
            return false;
        }

        for (var i = 0; i < declared.Count; i++)
        {
            if (written[i].Type is not { } writtenType || declared[i].Type is not { } declaredType
                || ModifierKey(written[i]) != ModifierKey(declared[i])
                || !SameType(writtenType, declaredType, method.Parameters[i].Type))
            {
                return false;
            }
        }

        return true;
    }

    // Walks the written and declared type syntax together; the declared symbol says whether a '?' is an annotation
    // (reference type or type parameter not constrained to a value type) or makes another type (Nullable<T>).
    private static bool SameType(TypeSyntax written, TypeSyntax declared, ITypeSymbol symbol)
    {
        var writtenNullable = written as NullableTypeSyntax;
        var declaredNullable = declared as NullableTypeSyntax;
        if (writtenNullable is not null || declaredNullable is not null)
        {
            if (symbol.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
            {
                return writtenNullable is not null && declaredNullable is not null
                    && SameType(writtenNullable.ElementType, declaredNullable.ElementType, ((INamedTypeSymbol)symbol).TypeArguments[0]);
            }

            var annotationOnly = symbol.IsReferenceType || symbol is ITypeParameterSymbol { IsValueType: false };
            if ((writtenNullable is null || declaredNullable is null) && !annotationOnly)
            {
                return false;
            }

            return SameType(writtenNullable?.ElementType ?? written, declaredNullable?.ElementType ?? declared, symbol);
        }

        switch (written, declared, symbol)
        {
            case (ArrayTypeSyntax writtenArray, ArrayTypeSyntax declaredArray, IArrayTypeSymbol array):
                return Normalize(writtenArray.RankSpecifiers[0].ToString()) == Normalize(declaredArray.RankSpecifiers[0].ToString())
                    && SameType(ElementOf(writtenArray), ElementOf(declaredArray), array.ElementType);
            case (GenericNameSyntax writtenGeneric, GenericNameSyntax declaredGeneric, INamedTypeSymbol generic):
                var writtenArguments = writtenGeneric.TypeArgumentList.Arguments;
                var declaredArguments = declaredGeneric.TypeArgumentList.Arguments;
                return writtenGeneric.Identifier.Text == declaredGeneric.Identifier.Text
                    && writtenArguments.Count == declaredArguments.Count
                    && generic.TypeArguments.Length == declaredArguments.Count
                    && Enumerable.Range(0, declaredArguments.Count).All(i => SameType(writtenArguments[i], declaredArguments[i], generic.TypeArguments[i]));
            case (QualifiedNameSyntax writtenQualified, QualifiedNameSyntax declaredQualified, _):
                return Normalize(writtenQualified.Left.ToString()) == Normalize(declaredQualified.Left.ToString())
                    && SameType(writtenQualified.Right, declaredQualified.Right, symbol);
            case (TupleTypeSyntax writtenTuple, TupleTypeSyntax declaredTuple, INamedTypeSymbol { IsTupleType: true } tuple):
                return writtenTuple.Elements.Count == declaredTuple.Elements.Count
                    && tuple.TupleElements.Length == declaredTuple.Elements.Count
                    && Enumerable.Range(0, declaredTuple.Elements.Count).All(i =>
                        writtenTuple.Elements[i].Identifier.Text == declaredTuple.Elements[i].Identifier.Text
                        && SameType(writtenTuple.Elements[i].Type, declaredTuple.Elements[i].Type, tuple.TupleElements[i].Type));
            default:
                return Normalize(written.ToString()) == Normalize(declared.ToString());
        }
    }

    // The type one array level down: string[]?[] gives string[]?, and string[][] gives string[].
    private static TypeSyntax ElementOf(ArrayTypeSyntax array) =>
        array.RankSpecifiers.Count == 1 ? array.ElementType : array.WithRankSpecifiers(array.RankSpecifiers.RemoveAt(0));

    private static string ModifierKey(ParameterSyntax parameter) =>
    string.Join(" ", parameter.Modifiers.Where(m => m.Text is "ref" or "out" or "in" or "params" or "this").Select(m => m.Text));

    /// <summary>
    /// The printed signature of a method or constructor in the form retry hints and not-found lists use:
    /// <c>Name(key, key, ...)</c>, where Name is the identifier without type parameters and each key is built as in
    /// <see cref="MatchesSignature"/>. Null for operators, conversion operators and destructors.
    /// </summary>
    public static string? SignatureEntryOf(BaseMethodDeclarationSyntax declaration)
    {
        string name;
        switch (declaration)
        {
            case MethodDeclarationSyntax method:
                name = method.Identifier.Text;
                break;
            case ConstructorDeclarationSyntax constructor:
                name = constructor.Identifier.Text;
                break;
            default:
                return null;
        }

        var keys = declaration.ParameterList.Parameters.Select(ParameterKey);
        return name + "(" + string.Join(", ", keys) + ")";
    }

    /// <summary>
    /// Splits a member entry: <paramref name="bareName"/> receives <see cref="NameOf"/> of the entry; the return value is
    /// the entry itself when it is a signature (contains '('), otherwise null.
    /// </summary>
    public static string? TrySplitSignature(string memberName, out string bareName)
    {
        bareName = NameOf(memberName);
        return IsSignatureEntry(memberName) ? memberName : null;
    }

    // Significant modifiers (ref, out, in, params, this) plus the whitespace-normalised type text of one parameter.
    private static string ParameterKey(ParameterSyntax parameter)
    {
        var modifiers = parameter.Modifiers
            .Where(m => m.Text is "ref" or "out" or "in" or "params" or "this")
            .Select(m => m.Text);
        var type = Normalize(parameter.Type?.ToString() ?? parameter.Identifier.Text);
        var prefix = string.Join(" ", modifiers);
        return prefix.Length == 0 ? type : prefix + " " + type;
    }
}
