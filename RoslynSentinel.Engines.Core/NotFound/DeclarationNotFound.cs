using System;
using System.Collections.Generic;
using System.Linq;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Snippets;

namespace RoslynSentinel.Engines.Core.NotFound;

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
    /// Returns the nearest of <paramref name="declaredNames"/> to <paramref name="wanted"/> as one
    /// <see cref="RetryTargetHint"/> fact per name; with no similar name, says so and records the fact for <paramref name="filePath"/>.
    /// </summary>
    /// <param name="kindLabel">The kind of declaration looked up, for example "method".</param>
    /// <param name="paramName">Not read any more: the candidates are RetryTargetHint facts, rendered at the tool boundary. Kept until the TODO below is done.</param>
    /// <param name="wanted">The name the caller asked for.</param>
    /// <param name="declaredNames">The names declared in the file.</param>
    /// <param name="filePath">The file the lookup searched.</param>
    /// <param name="includeOutlineCall">Whether the no-similar-name case carries the NoSimilarName fact.</param>
    /// <returns>The message and its facts.</returns>
    public static DeclarationNotFoundText Describe(string kindLabel, string paramName, string wanted, IEnumerable<string> declaredNames, string filePath, bool includeOutlineCall = true)
    {
        // TODO: paramName is unused since candidates became RetryTargetHint facts; remove it (here and in NotFound) and its callers' arguments, including ChangeSignatureEngine.
        var names = declaredNames.Distinct(StringComparer.Ordinal).ToList();
        var candidates = NameCandidates.Rank(wanted, names, name => name);
        if (candidates.Count > 0)
        {
            var facts = candidates
                .Select(candidate => (IEngineHint)new RetryTargetHint(new RoslynSentinel.Common.Resolution.CandidateSelection { Name = candidate.Item }, FailedValue: wanted, CorrectedValue: candidate.Item))
                .ToList();
            var hints = candidates.Select(candidate => $"Did you mean '{candidate.Item}'?");
            return new DeclarationNotFoundText("The list shows the nearest names of the file, nothing more. " + string.Join(" ", hints), facts);
        }

        var message = $"No {kindLabel} declared in '{filePath}' has a similar name to '{wanted}'. " + SpeculativeAdvice.Resolve($"'{wanted}' is not declared in that file, so it does not exist there.");
        IReadOnlyList<IEngineHint> noFacts = includeOutlineCall
            ? [new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, filePath)]
            : [];
        return new DeclarationNotFoundText(message, noFacts);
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
    public static NotFoundException NotFound(string lead, string kindLabel, string paramName, string wanted, IEnumerable<string> declaredNames, string filePath, string? missingTargetKind = null, string? missingTargetName = null, bool includeOutlineCall = true)
    {
        var text = Describe(kindLabel, paramName, wanted, declaredNames, filePath, includeOutlineCall);
        return new NotFoundException(lead.TrimEnd() + " " + text.Message, missingTargetKind, missingTargetName) { Facts = text.Facts };
    }

    /// <summary>Builds a not-found exception for a lookup where the file declares no member of the kind.</summary>
    /// <param name="lead">The opening sentence of the error.</param>
    /// <param name="kindLabel">The kind of declaration looked up, for example "method".</param>
    /// <param name="filePath">The file the lookup searched.</param>
    /// <param name="missingTargetKind">The kind of the missing target, when known.</param>
    /// <param name="missingTargetName">The name of the missing target, when known.</param>
    /// <returns>The exception, with its facts set.</returns>
    public static NotFoundException NoneDeclared(string lead, string kindLabel, string filePath, string? missingTargetKind = null, string? missingTargetName = null)
    {
        var text = DescribeNoneDeclared(kindLabel, filePath);
        return new NotFoundException(lead.TrimEnd() + " " + text.Message, missingTargetKind, missingTargetName) { Facts = text.Facts };
    }
}
