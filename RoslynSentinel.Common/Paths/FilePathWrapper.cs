using System.Text.Json;
using System.Text.Json.Serialization;

namespace RoslynSentinel.Common.Paths;

/// <summary>
/// Why a <see cref="FilePathWrapper"/> failed to validate. <c>Validated == false</c> can mean either
/// the path argument itself was empty/invalid, or no solution was loaded at all (no root to resolve
/// against) -> callers need to tell these apart instead of assuming "path is invalid" when the real
/// problem is "load a solution first."
/// </summary>
public enum FilePathFailureReason
{
    /// <summary>Validation succeeded, or was never attempted.</summary>
    None = 0,

    /// <summary>No solution is loaded, so there was no solution root to resolve against.</summary>
    NoSolutionLoaded,

    /// <summary>A solution is loaded, but the path argument itself was null/empty/whitespace.</summary>
    PathInvalid,
}

[JsonConverter(typeof(FilePathJsonConverter))]
public readonly struct FilePathWrapper : IEquatable<FilePathWrapper>, IComparable<FilePathWrapper>
{
    public readonly bool Validated;  // whether the path has been validated as absolute and normalized

    /// <summary>
    /// Why <see cref="Validated"/> is false. Branch on this instead of assuming the path was bad.
    /// </summary>
    public readonly FilePathFailureReason FailureReason;

    public string Absolute { get; } = string.Empty;
    public string Relative { get; } = string.Empty;

    public FilePathWrapper(string path, string? solutionRoot = "", bool validated = false, FilePathFailureReason failureReason = FilePathFailureReason.None)
    {
        Absolute = string.IsNullOrWhiteSpace(path) ? string.Empty : CanonicalizeSeparators(path);
        Relative = string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(solutionRoot) ? string.Empty : Path.GetRelativePath(solutionRoot, Absolute);
        Validated = validated || File.Exists(Absolute);
        FailureReason = Validated ? FilePathFailureReason.None : failureReason;
    }

    // Models frequently submit forward-slash paths (e.g. "C:/Users/.../Foo.cs") regardless of
    // platform. FileSystemWatcher's e.FullPath always reports backslashes on Windows, so an
    // uncanonicalized forward-slash FilePathWrapper used as a dictionary key (e.g. _internalChanges in
    // PersistentWorkspaceManager) can never match the watcher's own-write-suppression lookup ->
    // a deterministic miss, not a race. Canonicalize here so every construction path (bare
    // constructor, ResolveFromWire, JSON converter) agrees on separators. UNC prefix (\\) is preserved.
    private static string CanonicalizeSeparators(string path)
    {
        bool isUnc = path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal);
        string normalized = path.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        return isUnc ? @"\\" + normalized.TrimStart(Path.DirectorySeparatorChar) : normalized;
    }

    // construct from whatever the wire sent, against the known root
    public static FilePathWrapper ResolveFromWire(string? pathArg, string? solutionRoot)
    {
        var clean = NormalizeWirePath(pathArg ?? string.Empty);

        if (string.IsNullOrWhiteSpace(clean))
        {
            return new FilePathWrapper(string.Empty, solutionRoot);
        }

        if (Path.IsPathRooted(clean))
        {
            return new FilePathWrapper(Path.GetFullPath(clean), solutionRoot, validated: true);
        }

        // PersistentWorkspaceManager.GetSolutionRoot() returns null whenever no solution is
        // loaded, or the loaded solution is in-memory and has no file path. Tools call ResolveFromWire
        // before their own try/catch, so combining against a null root threw a raw
        // ArgumentNullException straight out of the MCP boundary. Keep the caller's relative
        // path instead -> resolving it against the process working directory would silently
        // produce a path that points nowhere near the solution.
        if (string.IsNullOrWhiteSpace(solutionRoot))
        {
            return new FilePathWrapper(clean, solutionRoot);
        }

        return new FilePathWrapper(Path.GetFullPath(Path.Combine(solutionRoot, clean)), solutionRoot, validated: true);
    }

    // Agents sometimes pass path arguments wrapped in stray quotes (straight or smart) or
    // whitespace picked up from shell-quoted examples or markdown, e.g. "'./Foo/Foo.sln'".
    // Strip those iteratively so the literal wrapping characters don't end up baked into a
    // resolved path (and cause File.Exists/Directory.Exists to fail on an otherwise-valid path).
    private static readonly char[] PathWrapChars = ['\'', '"', '‘', '’', '“', '”', ' ', '\t', '\r', '\n'];

    // Collapse repeated backslashes introduced by JSON double-encoding (e.g. c:\\\\foo -> c:\foo),
    // and strip stray wrapping quotes/whitespace. Preserves the leading \\ of UNC paths.
    public static string NormalizeWirePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        var trimmed = path;
        string previous;
        do
        {
            previous = trimmed;
            trimmed = trimmed.Trim(PathWrapChars);
        } while (trimmed.Length != previous.Length);

        bool isUnc = trimmed.StartsWith(@"\\", StringComparison.Ordinal);
        string body = isUnc ? trimmed.Substring(2) : trimmed;
        body = body.Replace(@"\\", @"\");
        return isUnc ? @"\\" + body : body;
    }

    /// <summary>
    /// Wire-boundary construction used by <see cref="FilePathJsonConverter"/>: normalizes the raw string
    /// (<see cref="NormalizeWirePath"/>) and nothing more. Root-less: a relative path stays relative
    /// (unrooted, <see cref="Validated"/> false); a tool resolves it with IWorkspaceManager.ResolveFromWire.
    /// </summary>
    internal static FilePathWrapper FromWirePath(string? raw) => new FilePathWrapper(NormalizeWirePath(raw ?? string.Empty));

    public string RelativeTo(string solutionRoot)
    {
        return Path.GetRelativePath(solutionRoot, this.Absolute);
    }

    public override string ToString() => Absolute ?? string.Empty;
    public override bool Equals(object? obj)
    {
        return obj is FilePathWrapper other && string.Equals(Absolute, other.Absolute, StringComparison.OrdinalIgnoreCase);
    }

    // compare to string for convenience
    public bool Equals(string? other)
    {
        return string.Equals(Absolute, other, StringComparison.OrdinalIgnoreCase);
    }

    // implicit conversion from string to FilePathWrapper for convenience. Root-less: a relative path
    // stays relative (unrooted, Validated == false). A tool boundary must resolve wire paths with
    // IWorkspaceManager.ResolveFromWire, which is the only place a solution root is applied.
    public static implicit operator FilePathWrapper(string path) => new FilePathWrapper(path ?? string.Empty);

    //implicit conversion from filePath to string for convenience
    public static implicit operator string(FilePathWrapper filePath) => filePath.Absolute;

    //Equality operators for convenience
    public static bool operator ==(FilePathWrapper left, FilePathWrapper right) => left.Equals(right);
    public static bool operator !=(FilePathWrapper left, FilePathWrapper right) => !left.Equals(right);

    // string equality operators for Windows
    public static bool operator ==(FilePathWrapper left, string? right) => left.Equals(right);
    public static bool operator !=(FilePathWrapper left, string? right) => !left.Equals(right);
    public static bool operator ==(string? left, FilePathWrapper right) => right.Equals(left);
    public static bool operator !=(string? left, FilePathWrapper right) => !right.Equals(left);

    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Absolute);

    // startswith for convenience
    public bool StartsWith(string value, StringComparison comparisonType = StringComparison.OrdinalIgnoreCase) => this.Absolute.StartsWith(value, comparisonType);

    //endswith for convenience
    public bool EndsWith(string value, StringComparison comparisonType = StringComparison.OrdinalIgnoreCase) => this.Absolute.EndsWith(value, comparisonType);

    public static bool operator <(FilePathWrapper left, string right) => !left.Absolute.StartsWith(right, StringComparison.OrdinalIgnoreCase);

    public static bool operator >(FilePathWrapper left, string right) => left.Absolute.StartsWith(right, StringComparison.OrdinalIgnoreCase);

    // contains operator for convenience
    public bool Contains(string value, StringComparison comparisonType = StringComparison.OrdinalIgnoreCase) => this.Absolute.Contains(value, comparisonType);

    public bool Equals(FilePathWrapper other)
    {
        return StringComparer.OrdinalIgnoreCase.Equals(Absolute, other.Absolute);
    }

    public int CompareTo(FilePathWrapper other)
    {
        return StringComparer.OrdinalIgnoreCase.Compare(Absolute, other.Absolute);
    }
}

/// <summary>
/// Enables System.Text.Json to serialize <see cref="FilePathWrapper"/> both as a plain JSON string
/// and as a dictionary property name (required for Dictionary<FilePathWrapper, ...> serialization).
/// </summary>
public sealed class FilePathJsonConverter : JsonConverter<FilePathWrapper>
{
    public override FilePathWrapper Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException(
                $"A file path parameter must be a string, but got a {reader.TokenType} value.");
        }

        return FilePathWrapper.FromWirePath(reader.GetString());
    }

    public override void Write(Utf8JsonWriter writer, FilePathWrapper value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString());

    // Required for Dictionary<FilePathWrapper, TValue> key serialization
    public override FilePathWrapper ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.PropertyName)
        {
            throw new JsonException(
                $"A file path dictionary key must be a string, but got a {reader.TokenType} value.");
        }

        return FilePathWrapper.FromWirePath(reader.GetString());
    }

    public override void WriteAsPropertyName(Utf8JsonWriter writer, FilePathWrapper value, JsonSerializerOptions options)
        => writer.WritePropertyName(value.ToString());
}
