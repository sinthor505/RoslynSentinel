using NUnit.Framework;

namespace RoslynSentinel.Tests.Support;

// DTO-EXEMPT: static assert helper, not a DTO.
/// <summary>
/// Not-found text checks shared by the two halves of the name-miss and semantic-miss fixtures (engine-direct in
/// Tests.Engines.Basic, tool-level in Tests.Tools.Advanced).
/// </summary>
public static class NotFoundTextAssert
{
    public static void AssertNoCandidateText(string message)
    {
        Assert.That(message, Does.Contain("has a similar name"));
        Assert.That(message, Does.Contain("does not exist"));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
    }

    public static void AssertFactsAndOptionsOnly(string message)
    {
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(message, Does.Not.Contain("not found."), "No bare 'not found.' sentence.");
        Assert.That(message, Does.Not.Contain("Choose a range"), "No instruction sentence.");
    }
}
