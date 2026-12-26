using System.Text;
using System.Text.RegularExpressions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Services.Core.Navigation;

public static class SearchGlob
{
    // Globs without a path separator (e.g. "*.cs", "OrderService.cs") are matched against the
    // bare filename so callers can filter by name without knowing the file's directory. Globs
    // with a separator (e.g. "**/OrderService.cs", "ContosoOrders.Core/*.cs") are matched against
    // the path relative to the solution root instead -> matching them against Path.GetFileName()
    // would strip the very directory segment the glob is testing for, so a glob like "**/*.cs"
    // could never match anything.
    // Braces are expanded first and each plain glob is matched on its own: translated in place, an
    // alternative ending in "**" ("{A/**,B/**}/*.cs") would require a folder below A.
    public static bool Matches(FilePathWrapper filePath, string glob)
    {
        var normalizedGlob = glob.Replace('\\', '/');
        EnsureValid(normalizedGlob);
        return ExpandBraceAlternatives(normalizedGlob).Any(alternative => Regex.IsMatch(
            alternative.Contains('/') ? filePath.Relative.Replace('\\', '/') : Path.GetFileName(filePath.Absolute),
            "^" + GlobToRegex(alternative) + "$",
            RegexOptions.IgnoreCase));
    }

    /// <summary>Throws GlobSyntaxException for a malformed glob, naming the glob as written.</summary>
    public static void EnsureValid(string glob) => _ = GlobToRegex(glob.Replace('\\', '/'));

    // Expands the {a,b} groups of a glob (recursively) into plain alternatives: "{A,B}/x" gives "A/x" and "B/x".
    // A '{' inside a [...] class is literal. A glob with no terminated '{' group comes back unchanged, so
    // GlobToRegex still reports a malformed glob.
    internal static IEnumerable<string> ExpandBraceAlternatives(string glob)
    {
        int depth = 0;
        int groupStart = -1;
        for (int i = 0; i < glob.Length; i++)
        {
            if (glob[i] == '[' && glob.IndexOf(']', i + 1) is var close && close >= 0)
            {
                i = close;
            }
            else if (glob[i] == '{')
            {
                if (depth++ == 0)
                {
                    groupStart = i;
                }
            }
            else if (glob[i] == '}' && depth > 0 && --depth == 0)
            {
                var prefix = glob[..groupStart];
                var suffix = glob[(i + 1)..];
                return SplitTopLevelCommas(glob[(groupStart + 1)..i])
                    .SelectMany(alternative => ExpandBraceAlternatives(prefix + alternative + suffix));
            }
        }

        return [glob];
    }

    // Translates glob syntax to a regex fragment: "**/" matches any depth (including none),
    // a lone "**" matches anything, a single "*"/"?" stay within one path segment so they don't
    // accidentally cross a "/" boundary, "{a,b,...}" becomes alternation (each alternative
    // translated recursively, so nested wildcards/classes inside a brace group still work), and
    // "[abc]"/"[!abc]" become a (possibly negated) regex character class. Any other unsupported
    // construct - or a "{"/"[" with no matching close - throws GlobSyntaxException naming the
    // offending character and index, rather than silently Regex.Escape-ing it into a literal that
    // will never match any real file (see docs/current/blockers/
    // blocking_error_search_fileglob_brace_pattern_silently_matches_nothing.md).
    internal static string GlobToRegex(string glob)
    {
        var sb = new StringBuilder();
        int i = 0;
        while (i < glob.Length)
        {
            if (glob[i] == '*' && i + 1 < glob.Length && glob[i + 1] == '*')
            {
                if (i + 2 < glob.Length && glob[i + 2] == '/')
                {
                    sb.Append("(?:.*/)?");
                    i += 3;
                }
                else
                {
                    sb.Append(".*");
                    i += 2;
                }
            }
            else if (glob[i] == '*')
            {
                sb.Append("[^/]*");
                i++;
            }
            else if (glob[i] == '?')
            {
                sb.Append("[^/]");
                i++;
            }
            else if (glob[i] == '{')
            {
                int depth = 1;
                int j = i + 1;
                while (j < glob.Length && depth > 0)
                {
                    if (glob[j] == '{')
                    {
                        depth++;
                    }
                    else if (glob[j] == '}')
                    {
                        depth--;
                    }
                    j++;
                }

                if (depth != 0)
                {
                    throw new GlobSyntaxException(
                        $"fileGlob '{glob}' has an unterminated '{{' starting at index {i}. " +
                        "Close it with '}', e.g. '{Foo,Bar}'.");
                }

                var inner = glob[(i + 1)..(j - 1)];
                var alternatives = SplitTopLevelCommas(inner);
                if (alternatives.Count < 2)
                {
                    throw new GlobSyntaxException(
                        $"fileGlob '{glob}' has a '{{...}}' group at index {i} with no top-level ',' " +
                        "separator. Brace alternation needs at least two comma-separated options, e.g. '{Foo,Bar}'.");
                }

                sb.Append("(?:").Append(string.Join('|', alternatives.Select(GlobToRegex))).Append(')');
                i = j;
            }
            else if (glob[i] == '}')
            {
                throw new GlobSyntaxException(
                    $"fileGlob '{glob}' has an unmatched '}}' at index {i} with no preceding '{{'.");
            }
            else if (glob[i] == '[')
            {
                int j = glob.IndexOf(']', i + 1);
                if (j < 0)
                {
                    throw new GlobSyntaxException(
                        $"fileGlob '{glob}' has an unterminated '[' starting at index {i}. " +
                        "Close it with ']', e.g. '[abc]' or '[!abc]'.");
                }

                var body = glob[(i + 1)..j];
                var negate = body.StartsWith('!');
                if (negate)
                {
                    body = body[1..];
                }

                if (body.Length == 0)
                {
                    throw new GlobSyntaxException(
                        $"fileGlob '{glob}' has an empty '[...]' character class at index {i}. " +
                        "List at least one character, e.g. '[abc]' or '[!abc]'.");
                }

                var escapedBody = Regex.Escape(body).Replace("\\-", "-");
                sb.Append('[').Append(negate ? "^" : "").Append(escapedBody).Append(']');
                i = j + 1;
            }
            else if (glob[i] == ']')
            {
                throw new GlobSyntaxException(
                    $"fileGlob '{glob}' has an unmatched ']' at index {i} with no preceding '['.");
            }
            else
            {
                sb.Append(Regex.Escape(glob[i].ToString()));
                i++;
            }
        }

        return sb.ToString();
    }

    // Splits a "{...}" group's inner text on top-level commas only - a comma inside a nested
    // "{...}" (e.g. "{a,{b,c}}") stays part of that nested group instead of splitting the outer one.
    internal static List<string> SplitTopLevelCommas(string inner)
    {
        var parts = new List<string>();
        int depth = 0;
        int start = 0;
        for (int k = 0; k < inner.Length; k++)
        {
            if (inner[k] == '{')
            {
                depth++;
            }
            else if (inner[k] == '}')
            {
                depth--;
            }
            else if (inner[k] == ',' && depth == 0)
            {
                parts.Add(inner[start..k]);
                start = k + 1;
            }
        }

        parts.Add(inner[start..]);
        return parts;
    }
}
