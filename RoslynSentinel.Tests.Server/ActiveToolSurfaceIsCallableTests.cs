using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// ActiveToolSurface.IsCallable is the callable check the renderers apply to next-step hints. It needs the real
/// tool name to declaring class map, which the server hooks provide, so it lives here and not in Tests.Services.Basic
/// (moved from CallableToolHintTests there; the assertions are unchanged).
/// </summary>
[TestFixture]
[Category("WorkspaceTools")] // sentinel:auto-category
public class ActiveToolSurfaceIsCallableTests
{
    // The tool map comes from the server hooks (idempotent; the hook tests that clear them are NonParallelizable
    // and never run beside this fixture).
    [OneTimeSetUp]
    public void InstallToolSurfaceHooks() => RoslynSentinel.Server.Advanced.ToolSurfaceHooks.Install();

    private static ActiveToolSurface Surface(IReadOnlySet<string>? allowedToolNames, params string[] activeClasses)
        => new("test", new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), new HashSet<string>(activeClasses), null, allowedToolNames);

    [Test]
    public void IsCallable_UsesTheMcpServerStatusRule_ClassActiveAndNameAllowed()
    {
        // ActiveToolSurface.DeclaringClassByTool reflects only over RoslynSentinel assemblies already loaded in the
        // process. Tools.Basic is referenced only transitively here, so nothing loads it when this test runs alone.
        System.Reflection.Assembly.Load("RoslynSentinel.Tools.Basic");
        System.Reflection.Assembly.Load("RoslynSentinel.Tools.Core");

        // The test's tools span three declaring classes (ListSolutionItems is in WorkspaceManagementTools; the old two-class list was stale before the test moved here).
        var classes = new[] { "WorkspaceTools", "WorkspaceManagementTools", "WorkspaceReadNavigationTools" };
        var allowList = new HashSet<string> { "ReadFile", "GetFileOutline" };

        var restricted = Surface(allowList, classes);
        Assert.That(restricted.IsCallable("ReadFile"), Is.True, "on the allow-list and its class is active");
        Assert.That(restricted.IsCallable("GetFileOutline"), Is.True);
        Assert.That(restricted.IsCallable("ListSolutionItems"), Is.False, "class is active but the name is not on the allow-list");
        Assert.That(restricted.IsCallable("ListAll"), Is.False);

        var open = Surface(null, classes);
        Assert.That(open.IsCallable("ListSolutionItems"), Is.True, "no allow-list: every tool of an active class");
        Assert.That(open.IsCallable("NoSuchTool"), Is.False, "a name no class declares is not callable");

        var noClasses = Surface(null);
        Assert.That(noClasses.IsCallable("ReadFile"), Is.False, "name allowed but no declaring class is active");
    }
}
