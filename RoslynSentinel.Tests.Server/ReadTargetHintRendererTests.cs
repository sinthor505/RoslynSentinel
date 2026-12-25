using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Rendering;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Server;

// Asserts the ReadFile tool and its arguments only, never the purpose wording.
[TestFixture]
public class ReadTargetHintRendererTests
{
    private const string FilePath = "Src/Sample.cs";

    private static readonly RenderContext CallableContext = new RenderContext(null, _ => true);
    private static readonly RenderContext NotCallableContext = new RenderContext(null, _ => false);

    [Test]
    public void Member_And_Lines_AreReadFileArguments()
    {
        IFactRenderer renderer = new ReadTargetHintRenderer();

        var member = renderer.Render(new ReadTargetHint(FilePath, "Run", "Worker"), CallableContext);

        Assert.That(member, Has.Count.EqualTo(1));
        AssertCall(member[0], ReadFileCallArgs.ToolName, new Dictionary<string, string>
        {
            ["filePath"] = FilePath,
            ["memberName"] = "Run",
            ["containerName"] = "Worker",
        });

        var lines = renderer.Render(new ReadTargetHint(FilePath, StartLine: 12, EndLine: 40), CallableContext);

        Assert.That(lines, Has.Count.EqualTo(1));
        AssertCall(lines[0], ReadFileCallArgs.ToolName, new Dictionary<string, string>
        {
            ["filePath"] = FilePath,
            ["startLine"] = "12",
            ["endLine"] = "40",
        });

        var notCallable = renderer.Render(new ReadTargetHint(FilePath, "Run"), NotCallableContext);

        Assert.That(notCallable, Is.Empty);
    }

    private static void AssertCall(ResponseHint hint, string tool, Dictionary<string, string> arguments)
    {
        Assert.That(hint.Kind, Is.EqualTo(ResponseHintKind.NextCall));
        Assert.That(hint.Tool, Is.EqualTo(tool));
        Assert.That(hint.Arguments, Is.EqualTo(arguments));
    }
}
