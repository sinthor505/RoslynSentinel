using RoslynSentinel.Rendering;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class CallBuilderTests
{
    private sealed class ProjectDocArgs : IToolCallArgs
    {
        public static string ToolName => "ProjectDoc";
    }

    [Test]
    public void Call_UncallableTool_ReturnsNull()
    {
        var context = new RenderContext("ProjectDoc", _ => false);

        var hint = CallBuilder.Call<ProjectDocArgs>(context, "Read the trailers", new CallArg<ProjectDocArgs>("action", "trailers"));

        Assert.That(hint, Is.Null);
    }

    [Test]
    public void Format_MatchesToolCallHintNext()
    {
        var context = new RenderContext("ProjectDoc", _ => true);

        var hint = CallBuilder.Call<ProjectDocArgs>(context, "Read the trailers", new CallArg<ProjectDocArgs>("action", "trailers"));

        Assert.That(hint, Is.Not.Null);
        var expected = ToolCallHint.Next("ProjectDoc", "Read the trailers", ("action", "trailers"));
        Assert.That(CallBuilder.Format(hint!), Is.EqualTo(expected));
    }
}
