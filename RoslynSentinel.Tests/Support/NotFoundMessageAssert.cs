using NUnit.Framework;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Engines.Core.NotFound;

namespace RoslynSentinel.Tests.Support;

// Not-found asserts shared by the fixtures of Tests.Tools.Basic and Tests.Engines.Advanced.
public static class NotFoundMessageAssert
{
    public static void FactsAndOptionsOnly(string message)
    {
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(message, Does.Not.Contain("not found."), "No bare 'not found.' sentence.");
    }

    // The near name of a file-wide lookup is a RetryTargetHint fact: FailedValue is the name asked for, CorrectedValue the candidate.
    public static void RetryTarget(string message, IReadOnlyList<IEngineHint>? facts, string wanted, string candidate)
    {
        var retry = facts?.OfType<RetryTargetHint>().SingleOrDefault(hint => hint.CorrectedValue == candidate);
        Assert.That(retry, Is.Not.Null, $"A RetryTargetHint offers '{candidate}'.");
        Assert.That(retry!.FailedValue, Is.EqualTo(wanted));
        Assert.That(retry.Selection.Name, Is.EqualTo(candidate));
        FactsAndOptionsOnly(message);
    }

    public static void NoCandidate(string message, IReadOnlyList<IEngineHint> facts, string filePath)
    {
        var hints = facts.OfType<DeclarationNotFoundHint>().ToList();
        Assert.That(hints, Has.Count.EqualTo(1), "exactly one DeclarationNotFoundHint");
        Assert.That(hints[0].Key, Is.EqualTo(DeclarationNotFoundHintKey.NoSimilarName));
        Assert.That(hints[0].FilePath, Is.EqualTo(filePath));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        FactsAndOptionsOnly(message);
    }
}
