using System.Collections.Generic;
using System.Linq;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Common.NotFound;

/// <summary>The situation a <see cref="FileNotFoundHint"/> reports. Names are situations, not wording.</summary>
public enum FileNotFoundHintKey
{
    /// <summary>The path names a directory, not a file.</summary>
    IsDirectory,

    /// <summary>The path lies outside the loaded solution.</summary>
    OutsideSolution,

    /// <summary>The server moved the file, so the path given no longer resolves.</summary>
    MovedByServer,

    /// <summary>A similarly named file exists and can be offered as a candidate.</summary>
    Candidate,

    /// <summary>No similarly named file exists in the solution.</summary>
    NoSimilarName,
}

/// <summary>An engine fact about a missing file; the Services layer renders it into a sentence.</summary>
/// <param name="Key">The situation reported.</param>
/// <param name="Path">The path the fact concerns, when one applies.</param>
public sealed record FileNotFoundHint(FileNotFoundHintKey Key, string? Path = null) : IEngineHint;

/// <summary>A not-found message together with the facts it was built from, returned by one builder.</summary>
/// <param name="Message">The sentence text for the error.</param>
/// <param name="Facts">The typed facts the message was built from.</param>
public sealed record FileNotFoundText(string Message, IReadOnlyList<IEngineHint> Facts);

/// <summary>A type name paired with the file that declares it.</summary>
/// <param name="TypeName">The declared type name.</param>
/// <param name="FilePath">The file that declares the type.</param>
public sealed record DeclaringTypeFile(string TypeName, string FilePath)
{
    /// <summary>Converts (type name, file path) tuples into <see cref="DeclaringTypeFile"/> records; null stays null.</summary>
    /// <param name="tuples">The tuples to convert, or null when there are none.</param>
    /// <returns>The converted list, or null when <paramref name="tuples"/> is null.</returns>
    public static IReadOnlyList<DeclaringTypeFile>? From(IReadOnlyList<(string TypeName, string FilePath)>? tuples)
    {
        if (tuples is null)
        {
            return null;
        }

        return tuples.Select(t => new DeclaringTypeFile(t.TypeName, t.FilePath)).ToList();
    }
}
