using RoslynSentinel.Common;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Rendering;

namespace RoslynSentinel.Tests.Server;

// Asserts typed fields only: hint Tool and Arguments. The purpose text is not pinned.
[TestFixture]
public class SymbolListHintRendererTests
{
    private const string Kind = "class";
    private const string ProjectName = "MyProject";

    [Test]
    public void ListAllCallable_UsesListAll()
    {
        IFactRenderer renderer = new SymbolListHintRenderer();
        var context = new RenderContext(null, _ => true);
        var fact = new SymbolListHint(Kind, ProjectName);

        var hints = renderer.Render(fact, context);

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Tool, Is.EqualTo("ListAll"));
        Assert.That(
            hints[0].Arguments,
            Is.EqualTo(new Dictionary<string, string> { ["kind"] = Kind, ["projectName"] = ProjectName }));
    }

    [Test]
    public void ListAllNotCallable_UsesSearch()
    {
        IFactRenderer renderer = new SymbolListHintRenderer();
        var context = new RenderContext(null, name => name != "ListAll");
        var fact = new SymbolListHint(Kind, ProjectName);

        var hints = renderer.Render(fact, context);

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Tool, Is.EqualTo("Search"));
        Assert.That(
            hints[0].Arguments,
            Is.EqualTo(new Dictionary<string, string> { ["mode"] = Kind, ["projectName"] = ProjectName }));
    }
}
