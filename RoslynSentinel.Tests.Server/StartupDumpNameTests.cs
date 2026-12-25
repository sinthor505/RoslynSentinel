using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class StartupDumpNameTests
{
    [Test]
    public void StartupDump_ToolsetLaunch_UsesToolsetName()
    {
        Assert.That(
            ConsoleMode.StartupDumpFileName(ToolSurfaceNames.SubAgentChild),
            Is.EqualTo(ToolSurfaceNames.SubAgentChild));
        Assert.That(ConsoleMode.StartupDumpFileName("all"), Is.EqualTo("all"));
        Assert.That(ConsoleMode.StartupDumpFileName("claude-lean,subagenteval"), Is.EqualTo("claude-lean_subagenteval"));
        Assert.That(ConsoleMode.StartupDumpFileName(null), Is.EqualTo("custom"));
        Assert.That(ConsoleMode.StartupDumpFileName(string.Empty), Is.EqualTo("custom"));
    }
}
