using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// Parsed MoveMember callSiteFixups. Per unresolved call site, precedence is: an exact
/// "FilePath:Line" key, then "FilePath:*" (every unresolved site in that file), then "*" (every
/// unresolved site anywhere). Paths match case-insensitively after Path.GetFullPath normalization;
/// solution-relative paths resolve against the solution root. Keys and values are trimmed. The
/// "new" shorthand is matched case-SENSITIVELY on purpose: "new" is a reserved keyword and can never
/// be an identifier, whereas "New"/"NEW" are legal C# identifiers that could name a real field.
/// </summary>
internal sealed class CallSiteFixupMap
{
    public const string NewKeyword = "new";
    private readonly Dictionary<string, (string Key, string Value)> _exact = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string Key, string Value)> _perFile = new(StringComparer.OrdinalIgnoreCase);
    private (string Key, string Value)? _global;
    public static CallSiteFixupMap Parse(Dictionary<string, string>? fixups, string? solutionRoot)
    {
        var map = new CallSiteFixupMap();
        if (fixups == null)
        {
            return map;
        }

        var unusable = new List<string>();
        foreach (var (rawKey, rawValue) in fixups)
        {
            var key = (rawKey ?? string.Empty).Trim();
            var value = (rawValue ?? string.Empty).Trim();
            if (value.Length == 0)
            {
                unusable.Add($"\"{rawKey}\" (empty value)");
                continue;
            }

            if (key == "*")
            {
                map._global = (key, value);
                continue;
            }

            // Split on the LAST ':' - the first one is usually a drive letter.
            int colon = key.LastIndexOf(':');
            var fullPath = colon > 0 ? NormalizePath(key[..colon], solutionRoot) : null;
            var linePart = colon > 0 ? key[(colon + 1)..].Trim() : string.Empty;
            if (fullPath == null)
            {
                unusable.Add($"\"{rawKey}\"");
            }
            else if (linePart == "*")
            {
                map._perFile[fullPath] = (key, value);
            }
            else if (int.TryParse(linePart, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var line) && line > 0)
            {
                map._exact[$"{fullPath}:{line}"] = (key, value);
            }
            else
            {
                unusable.Add($"\"{rawKey}\"");
            }
        }

        if (unusable.Count > 0)
        {
            const int maxShown = 5;
            throw new ToolInvalidArgumentException($"{unusable.Count} callSiteFixups entr{(unusable.Count == 1 ? "y is" : "ies are")} unusable: {string.Join(", ", unusable.Take(maxShown))}" + (unusable.Count > maxShown ? $" (+{unusable.Count - maxShown} more)" : "") + ". Each key must be \"FilePath:Line\" (1-based line), \"FilePath:*\" (every unresolved call site in that file) or \"*\" (every unresolved call site), " + "and each value a non-empty receiver expression or \"new\". No changes were made.");
        }

        return map;
    }

    /// <summary>The fixup for an unresolved call site, by precedence, or null if none applies.</summary>
    public (string Key, string Value)? Match(string filePath, int line)
    {
        var fullPath = NormalizePath(filePath, null) ?? filePath;
        if (_exact.TryGetValue($"{fullPath}:{line}", out var exact))
        {
            return exact;
        }

        if (_perFile.TryGetValue(fullPath, out var perFile))
        {
            return perFile;
        }

        return _global;
    }

    /// <summary>The normalized "{fullPath}:{line}" form <see cref="Match"/> looks exact keys up by.</summary>
    public static string SiteKey(string filePath, int line) => $"{NormalizePath(filePath, null) ?? filePath}:{line}";

    /// <summary>
    /// Exact "FilePath:Line" entries (spelled as the caller wrote them) whose normalized key is not in
    /// <paramref name="siteKeys"/> - i.e. keys that name no real call site, almost always a typo or a stale line.
    /// </summary>
    public IReadOnlyList<string> ExactKeysMatchingNoSite(ISet<string> siteKeys) =>
        _exact.Where(kv => !siteKeys.Contains(kv.Key)).Select(kv => kv.Value.Key).ToList();

    private static string? NormalizePath(string path, string? solutionRoot)
    {
        try
        {
            var wrapped = FilePathWrapper.ResolveFromWire(path, solutionRoot);
            return string.IsNullOrEmpty(wrapped.Absolute) ? null : Path.GetFullPath(wrapped.Absolute);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}
