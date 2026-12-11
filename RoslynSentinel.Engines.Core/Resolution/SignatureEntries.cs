using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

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
