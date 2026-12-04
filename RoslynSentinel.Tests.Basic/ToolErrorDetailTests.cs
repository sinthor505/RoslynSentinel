using NUnit.Framework;
using RoslynSentinel.Common;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
public class ToolErrorDetailTests
{
    [Test]
    public void ToStructuredDetail_NullOrEmpty_ReturnsNull()
    {
        Assert.That(ToolErrorDetail.ToStructuredDetail(null), Is.Null);
        Assert.That(ToolErrorDetail.ToStructuredDetail(new List<AmbiguousCandidate>()), Is.Null);
    }

    [Test]
    public void ToStructuredDetail_NonEmpty_ReturnsCandidatesInOrder()
    {
        var first = new AmbiguousCandidate("A/Service.cs", 10, "Method", "void Run()", "A.Service", "public void Run()", null, true);
        var second = new AmbiguousCandidate("B/Service.cs", 22, "Method", "void Stop()", "B.Service", "public void Stop()", "// stop", true);
        var third = new AmbiguousCandidate("C/Service.cs", 31, "Property", "int Count", "C.Service", "public int Count", null, false);
        var candidates = new List<AmbiguousCandidate> { first, second, third };

        var result = ToolErrorDetail.ToStructuredDetail(candidates);

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Count, Is.EqualTo(candidates.Count));
        for (var i = 0; i < candidates.Count; i++)
        {
            Assert.That(result[i], Is.SameAs(candidates[i]));
        }
    }
}
