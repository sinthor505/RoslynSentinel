using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Rendering;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

// Pins the purpose text through the renderer's public consts, so the fixture carries the message-text category.
[TestFixture]
[Category("MessageTextSubject")]
public class FileNotFoundHintRendererTests
{
    private const string FilePath = "Src/Missing.cs";
    private const string SolutionPath = "Other/Other.sln";

    private static readonly RenderContext CallableContext = new RenderContext(null, _ => true);
    private static readonly RenderContext NotCallableContext = new RenderContext(null, _ => false);

    [Test]
    public void IsDirectory_RendersCall()
    {
        IFactRenderer renderer = new FileNotFoundHintRenderer();

        var hints = renderer.Render(new FileNotFoundHint(FileNotFoundHintKey.IsDirectory), CallableContext);

        Assert.That(hints, Has.Count.EqualTo(1));
        AssertCall(hints[0], ListSolutionItemsCallArgs.ToolName, new Dictionary<string, string> { ["kind"] = "all" },
            FileNotFoundHintRenderer.IsDirectoryPurpose);
    }

    [Test]
    public void NoSimilarName_RendersCall()
    {
        IFactRenderer renderer = new FileNotFoundHintRenderer();

        var hints = renderer.Render(new FileNotFoundHint(FileNotFoundHintKey.NoSimilarName), CallableContext);

        Assert.That(hints, Has.Count.EqualTo(1));
        AssertCall(hints[0], ListSolutionItemsCallArgs.ToolName, new Dictionary<string, string> { ["kind"] = "all" },
            FileNotFoundHintRenderer.NoSimilarNamePurpose);
    }

    [Test]
    public void OutsideSolution_RendersCall()
    {
        IFactRenderer renderer = new FileNotFoundHintRenderer();

        var hints = renderer.Render(new FileNotFoundHint(FileNotFoundHintKey.OutsideSolution, SolutionPath), CallableContext);

        Assert.That(hints, Has.Count.EqualTo(1));
        AssertCall(hints[0], LoadSolutionCallArgs.ToolName, new Dictionary<string, string> { ["solutionPath"] = SolutionPath },
            FileNotFoundHintRenderer.OutsideSolutionPurpose);
    }

    [Test]
    public void MovedByServer_RendersCall()
    {
        IFactRenderer renderer = new FileNotFoundHintRenderer();

        var hints = renderer.Render(new FileNotFoundHint(FileNotFoundHintKey.MovedByServer, FilePath), CallableContext);

        Assert.That(hints, Has.Count.EqualTo(1));
        AssertCall(hints[0], ReadFileCallArgs.ToolName, new Dictionary<string, string> { ["filePath"] = FilePath },
            FileNotFoundHintRenderer.MovedByServerPurpose);
    }

    [Test]
    public void Candidate_RendersCall()
    {
        IFactRenderer renderer = new FileNotFoundHintRenderer();

        var hints = renderer.Render(new FileNotFoundHint(FileNotFoundHintKey.Candidate, FilePath), CallableContext);

        Assert.That(hints, Has.Count.EqualTo(1));
        AssertCall(hints[0], ReadFileCallArgs.ToolName, new Dictionary<string, string> { ["filePath"] = FilePath },
            FileNotFoundHintRenderer.CandidatePurpose);
    }

    [Test]
    public void IsDirectory_NotCallable_RendersNothing()
    {
        IFactRenderer renderer = new FileNotFoundHintRenderer();

        var hints = renderer.Render(new FileNotFoundHint(FileNotFoundHintKey.IsDirectory), NotCallableContext);

        Assert.That(hints, Is.Empty);
    }

    [Test]
    public void NoSimilarName_NotCallable_RendersNothing()
    {
        IFactRenderer renderer = new FileNotFoundHintRenderer();

        var hints = renderer.Render(new FileNotFoundHint(FileNotFoundHintKey.NoSimilarName), NotCallableContext);

        Assert.That(hints, Is.Empty);
    }

    [Test]
    public void OutsideSolution_NotCallable_RendersCaveatWithoutCall()
    {
        IFactRenderer renderer = new FileNotFoundHintRenderer();

        var hints = renderer.Render(new FileNotFoundHint(FileNotFoundHintKey.OutsideSolution, SolutionPath), NotCallableContext);

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Kind, Is.EqualTo(ResponseHintKind.Caveat));
        Assert.That(hints[0].Tool, Is.Null);
    }

    [Test]
    public void MovedByServer_NotCallable_RendersNothing()
    {
        IFactRenderer renderer = new FileNotFoundHintRenderer();

        var hints = renderer.Render(new FileNotFoundHint(FileNotFoundHintKey.MovedByServer, FilePath), NotCallableContext);

        Assert.That(hints, Is.Empty);
    }

    [Test]
    public void Candidate_NotCallable_RendersNothing()
    {
        IFactRenderer renderer = new FileNotFoundHintRenderer();

        var hints = renderer.Render(new FileNotFoundHint(FileNotFoundHintKey.Candidate, FilePath), NotCallableContext);

        Assert.That(hints, Is.Empty);
    }

    [TestCase(FileNotFoundHintKey.OutsideSolution)]
    [TestCase(FileNotFoundHintKey.MovedByServer)]
    [TestCase(FileNotFoundHintKey.Candidate)]
    public void Path_Missing_RendersNothing(FileNotFoundHintKey key)
    {
        IFactRenderer renderer = new FileNotFoundHintRenderer();

        var hints = renderer.Render(new FileNotFoundHint(key, null), CallableContext);

        Assert.That(hints, Is.Empty);
    }

    private static void AssertCall(ResponseHint hint, string tool, Dictionary<string, string> arguments, string purpose)
    {
        Assert.That(hint.Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(hint.Tool, Is.EqualTo(tool));
        Assert.That(hint.Arguments, Is.EqualTo(arguments));
        Assert.That(hint.Text, Is.EqualTo(purpose));
    }
}
