// Coverage for the orientation breaker's next step (HaltHint ListWorkspace): the rendered call follows the callable
// surface, and nothing renders when no listing tool is callable (the block reason stays in the message).
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Rendering;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class SurfaceAwareHintsOrientationNavigationTests
{
    private static IReadOnlyList<ResponseHint> Render(Func<string, bool> isCallable) =>
        new FactRenderDispatcher(new IFactRenderer[] { new HaltHintRenderer() })
            .Render([new HaltHint(HaltHintKey.ListWorkspace)], new RenderContext(null, isCallable));

    [Test]
    public void FullSurface_ListsWithOneCall()
    {
        var hints = Render(_ => true);

        Assert.That(hints.Select(h => h.Tool), Is.EqualTo(new[] { "ListAll" }));
    }

    // The lean claude surface as the fallback sees it: no ListAll (the lean allow-list hides it), ListSolutionItems present.
    private static readonly HashSet<string> LeanCallable = new(StringComparer.Ordinal)
    {
        "ReadFile", "GetFileOutline", "Search", "ListSolutionItems", "GetLargeResult", "ReplaceSnippet", "Member",
        "RenameSymbol", "CreateFile", "DeleteFile", "Build", "RunTest", "GetMethodSource", "UndoChange",
        "ChangeSignature", "ChangeAccessibility", "ModifyModifier", "UsingDirective",
    };

    [Test]
    public void Lean_ListAllHidden_UsesListSolutionItems()
    {
        var hints = Render(name => LeanCallable.Contains(name));

        Assert.That(hints.Select(h => h.Tool), Is.EqualTo(new[] { "ListSolutionItems" }));
    }

    [Test]
    public void NoListingToolCallable_RendersNothing_AndNeverFallsBackToSearch()
    {
        Assert.That(Render(name => name == "Search"), Is.Empty);
    }
}
