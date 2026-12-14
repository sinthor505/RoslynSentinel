using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class StartupDumpNameTests
{
    // A toolset launch has an empty ModeArg.
    [Test]
    public void StartupDump_ToolsetLaunch_UsesToolsetName()
    {
        Assert.That(
            ConsoleMode.StartupDumpFileName(string.Empty, ToolSurfaceNames.SubAgentChild),
            Is.EqualTo(ToolSurfaceNames.SubAgentChild));
        Assert.That(ConsoleMode.StartupDumpFileName(null, "all"), Is.EqualTo("all"));
        Assert.That(ConsoleMode.StartupDumpFileName("Refactor, Workspace", null), Is.EqualTo("refactor_workspace"));
        Assert.That(ConsoleMode.StartupDumpFileName(null, null), Is.EqualTo("custom"));
    }
}
