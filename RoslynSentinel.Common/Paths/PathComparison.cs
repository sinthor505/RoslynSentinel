using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Common.Paths;

/// <summary>
/// The one path comparer for file-path identity in this server: ordinal, ignoring case, on every
/// OS. It matches <see cref="FilePathWrapper"/> (whose Equals/GetHashCode/CompareTo already ignore
/// case) and Roslyn's own document map (which ignores case on every OS), so a collection or
/// comparison keyed by a path string agrees with both. Use this instead of a default-comparer
/// <c>Dictionary&lt;string,...&gt;</c>/<c>HashSet&lt;string&gt;</c> or a bare <c>string ==</c> whenever the
/// string is a file path. Disk I/O should keep passing the path through unchanged and let the OS
/// decide. See docs/current/blockers/blocking_error_path_lookup_case_sensitive_drive_letter_replacesnippet_file_not_found.md.
/// </summary>
public static class PathComparison
{
    /// <summary>Comparer for path-keyed collections and LINQ operators (Distinct, GroupBy, ToDictionary, ...).</summary>
    public static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

    /// <summary>Comparison for <c>string.Equals/StartsWith/EndsWith/Contains</c> on paths.</summary>
    public const StringComparison Comparison = StringComparison.OrdinalIgnoreCase;
}
