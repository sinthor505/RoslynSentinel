using System.Collections.Generic;
using System.Linq;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Common.NotFound;

namespace RoslynSentinel.Tests.Tools.Advanced;

// Structured asserts for the declaration not-found fact (DeclarationNotFoundHint) carried on a failure's Facts. The fact is the
// signal; the shared builder sentence is not pinned here.
internal static class DeclarationNotFoundAssert
{
    public static void HasHint(IReadOnlyList<IEngineHint> facts, DeclarationNotFoundHintKey key, string filePath)
    {
        var hints = facts.OfType<DeclarationNotFoundHint>().ToList();
        Assert.That(hints, Has.Count.EqualTo(1), "exactly one DeclarationNotFoundHint");
        Assert.That(hints[0].Key, Is.EqualTo(key));
        Assert.That(hints[0].FilePath, Is.EqualTo(filePath));
    }
}
