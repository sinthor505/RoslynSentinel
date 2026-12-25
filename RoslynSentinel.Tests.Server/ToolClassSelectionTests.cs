// Which tool classes a toolset surface activates (what status, hints and the smoke resolve use).
// Only the probed classes are checked; the rest of the table behaves like WorkspaceTools.

using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class ToolClassSelectionTests
{
    private static readonly string[] Probed =
    [
        "ServerStatusTools", "McpToolSearchTools", "ToolsetControlTools", "DeclarationTools", "ParameterEditTools", "WorkspaceTools",
    ];

    // Toolset-flag launches: the classes of the tools the surface serves (what status, hints and the smoke resolve use).
    private static IEnumerable<TestCaseData> LaunchSurfaceCases()
    {
        yield return new TestCaseData(ShippedToolsets.Resolve(["claude-lean"]),
                new[] { "ServerStatusTools", "McpToolSearchTools", "ToolsetControlTools", "WorkspaceTools" })
            .SetName("Toolset_ClaudeLean_ServesItsClasses");
        yield return new TestCaseData(ShippedToolsets.Resolve(["workspace"]),
                new[] { "ServerStatusTools", "McpToolSearchTools", "WorkspaceTools" })
            .SetName("Toolset_Workspace_ServesTheOrdinaryClassOnly");
        yield return new TestCaseData(ToolsetResolver.Resolve(ToolsetFileLoader.FromInlineList("DeclarationTools"),
                    ToolSurfaceSource.Inline, ToolsetFileLoader.TryLoadShipped, DeclaredToolCatalog.Instance),
                new[] { "ServerStatusTools", "McpToolSearchTools", "DeclarationTools" })
            .SetName("Tools_ClassName_ServesThatClass");
    }

    [TestCaseSource(nameof(LaunchSurfaceCases))]
    public void ActiveToolClasses_ToolsetSurface_AreTheExpectedProbedClasses(ToolsetResolveResult surface, string[] expected)
    {
        var active = RoslynSentinelServiceExtensionsBasic.ActiveToolClassesOf(surface);

        Assert.That(active.Where(n => Probed.Contains(n, StringComparer.Ordinal)), Is.EquivalentTo(expected));
    }
}
