using RoslynSentinel.Tools.Advanced;

namespace RoslynSentinel.Tests.Tools.Advanced;

[TestFixture]
public class ToolsAdvancedProjectContentTests
{
    // A type whose name ends in "Service" belongs in RoslynSentinel.Services.Advanced.<Area>. Tools.Advanced holds only
    // tool classes, DI registration and types that only tools use; a service declared here drifts out of its layer.
    // NOTE: stays on typeof(ScanTools): the test reflects on the tool assembly (plan_tool_tests_codemod_retarget)
    [Test]
    public void ToolsAdvanced_DeclaresNoTypeNamedService()
    {
        var serviceTypes = typeof(ScanTools).Assembly.GetTypes()
            .Concat(typeof(RoslynSentinel.Tools.SubAgent.SubAgentTools).Assembly.GetTypes())
            .Where(t => t.Name.EndsWith("Service", StringComparison.Ordinal))
            .Select(t => t.FullName)
            .ToArray();

        Assert.That(serviceTypes, Is.Empty);
    }
}
