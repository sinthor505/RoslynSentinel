using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Tools.Basic;

[TestFixture]
public class ToolsBasicProjectContentTests
{
    // A type whose name ends in "Service" belongs in RoslynSentinel.Services.Basic.<Area>. Tools.Basic holds only
    // tool classes, DI registration and types that only tools use; a service declared here drifts out of its layer.
    // NOTE: stays on typeof(WorkspaceTools): the test reflects on the tool assembly content (plan_tool_tests_codemod_retarget)
    [Test]
    public void ToolsBasic_DeclaresNoTypeNamedService()
    {
        var serviceTypes = typeof(WorkspaceTools).Assembly.GetTypes()
            .Where(t => t.Name.EndsWith("Service", StringComparison.Ordinal))
            .Select(t => t.FullName)
            .ToArray();

        Assert.That(serviceTypes, Is.Empty);
    }
}
