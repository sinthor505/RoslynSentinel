// Coverage for EnvelopePageResult.DisplayPath: paths that differ only in numeric [i] indexes collapse to [*],
// unrelated paths stay joined, and a single path is returned unchanged.

using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.Navigation;

namespace RoslynSentinel.Tests.Battery.Basic;

[TestFixture]
[Category("WorkspaceTools")]
public class EnvelopePageResultDisplayPathTests
{
    [Test]
    public void CollapsesIndexedSiblings_LeavesOthersJoined()
    {
        const string template = OutlineGrouper.TypesMembersPathTemplate;

        Assert.That(
            EnvelopePageResult.DisplayPath(new[] { string.Format(template, 0), string.Format(template, 3) }),
            Is.EqualTo(string.Format(template, "*")));

        Assert.That(
            EnvelopePageResult.DisplayPath(new[] { "successData.a", "successData.b" }),
            Is.EqualTo("successData.a, successData.b"));

        Assert.That(
            EnvelopePageResult.DisplayPath(new[] { string.Format(template, 0) }),
            Is.EqualTo(string.Format(template, 0)));
    }
}
