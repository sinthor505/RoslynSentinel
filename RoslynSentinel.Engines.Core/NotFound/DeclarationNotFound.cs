using System;
using System.Collections.Generic;
using System.Linq;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Snippets;

namespace RoslynSentinel.Engines.Core.NotFound;

/// <summary>The situation a <see cref="DeclarationNotFoundHint"/> reports. Names are situations, not wording.</summary>
public enum DeclarationNotFoundHintKey
{
    /// <summary>The wanted name has no similar declared name in the file, so the file outline is the next lookup.</summary>
    NoSimilarName,

    /// <summary>The file declares no member of the wanted kind at all.</summary>
    NoneDeclared,
}

/// <summary>An engine fact about a declaration lookup; the Services layer renders it into a sentence.</summary>
/// <param name="Key">The situation reported.</param>
/// <param name="FilePath">The file the lookup searched.</param>
public sealed record DeclarationNotFoundHint(DeclarationNotFoundHintKey Key, string FilePath) : IEngineHint;

/// <summary>A declaration not-found message together with the facts it was built from.</summary>
/// <param name="Message">The sentence text for the error.</param>
/// <param name="Facts">The typed facts the message was built from.</param>
public sealed record DeclarationNotFoundText(string Message, IReadOnlyList<IEngineHint> Facts);

/// <summary>
/// Builds the tail of a not-found error for a declaration lookup (Decision 2 standard): the nearest declared names
/// with a retry hint, or, when none is similar, the fact that the name is not declared in the file.
/// Ranking is delegated to <see cref="NameCandidates.Rank{T}"/>.
/// </summary>
public static class DeclarationNotFound
{
    /// <summary>
    /// Returns the nearest of <paramref name="declaredNames"/> to <paramref name="wanted"/> as retry hints that name
    /// <paramref name="paramName"/>; with no similar name, says so and records the fact for <paramref name="filePath"/>.
    /// </summary>
    /// <param name="kindLabel">The kind of declaration looked up, for example "method".</param>
    /// <param name="paramName">The parameter a retry should set.</param>
    /// <param name="wanted">The name the caller asked for.</param>
    /// <param name="declaredNames">The names declared in the file.</param>
    /// <param name="filePath">The file the lookup searched.</param>
    /// <param name="includeOutlineCall">Whether the no-similar-name case carries the NoSimilarName fact.</param>
    /// <returns>The message and its facts.</returns>
    public static DeclarationNotFoundText Describe(string kindLabel, string paramName, string wanted, IEnumerable<string> declaredNames, string filePath, bool includeOutlineCall = true)
    {
        var names = declaredNames.Distinct(StringComparer.Ordinal).ToList();
        var candidates = NameCandidates.Rank(wanted, names, name => name);
        if (candidates.Count > 0)
        {
            var hints = candidates.Select(candidate => $"Did you mean '{candidate.Item}'? Retry with {paramName}: '{candidate.Item}'.");
            return new DeclarationNotFoundText("The list shows the nearest names of the file, nothing more. " + string.Join(" ", hints), []);
        }

        var message = $"No {kindLabel} declared in '{filePath}' has a similar name to '{wanted}'. " + SpeculativeAdvice.Resolve($"'{wanted}' is not declared in that file, so it does not exist there.");
        IReadOnlyList<IEngineHint> facts = includeOutlineCall
            ? [new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, filePath)]
            : [];
        return new DeclarationNotFoundText(message, facts);
    }

    /// <summary>
    /// Returns the text for a lookup where the file declares no <paramref name="kindLabel"/> at all.
    /// </summary>
    /// <param name="kindLabel">The kind of declaration looked up, for example "method".</param>
    /// <param name="filePath">The file the lookup searched.</param>
    /// <returns>The message and its facts.</returns>
    public static DeclarationNotFoundText DescribeNoneDeclared(string kindLabel, string filePath)
    {
        var message = $"No {kindLabel} is declared in '{filePath}'.";
        return new DeclarationNotFoundText(message, [new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoneDeclared, filePath)]);
    }

    /// <summary>Builds a not-found exception for a declaration lookup, with the nearest-name tail as its facts.</summary>
    /// <param name="lead">The opening sentence of the error.</param>
    /// <param name="kindLabel">The kind of declaration looked up, for example "method".</param>
    /// <param name="paramName">The parameter a retry should set.</param>
    /// <param name="wanted">The name the caller asked for.</param>
    /// <param name="declaredNames">The names declared in the file.</param>
    /// <param name="filePath">The file the lookup searched.</param>
    /// <param name="missingTargetKind">The kind of the missing target, when known.</param>
    /// <param name="missingTargetName">The name of the missing target, when known.</param>
    /// <param name="includeOutlineCall">Whether the no-similar-name case carries the NoSimilarName fact.</param>
    /// <returns>The exception, with its facts set.</returns>
    public static ToolNotFoundException NotFound(string lead, string kindLabel, string paramName, string wanted, IEnumerable<string> declaredNames, string filePath, string? missingTargetKind = null, string? missingTargetName = null, bool includeOutlineCall = true)
    {
        var text = Describe(kindLabel, paramName, wanted, declaredNames, filePath, includeOutlineCall);
        return new ToolNotFoundException(lead.TrimEnd() + " " + text.Message, missingTargetKind, missingTargetName) { Facts = text.Facts };
    }

    /// <summary>Builds a not-found exception for a lookup where the file declares no member of the kind.</summary>
    /// <param name="lead">The opening sentence of the error.</param>
    /// <param name="kindLabel">The kind of declaration looked up, for example "method".</param>
    /// <param name="filePath">The file the lookup searched.</param>
    /// <param name="missingTargetKind">The kind of the missing target, when known.</param>
    /// <param name="missingTargetName">The name of the missing target, when known.</param>
    /// <returns>The exception, with its facts set.</returns>
    public static ToolNotFoundException NoneDeclared(string lead, string kindLabel, string filePath, string? missingTargetKind = null, string? missingTargetName = null)
    {
        var text = DescribeNoneDeclared(kindLabel, filePath);
        return new ToolNotFoundException(lead.TrimEnd() + " " + text.Message, missingTargetKind, missingTargetName) { Facts = text.Facts };
    }
}
