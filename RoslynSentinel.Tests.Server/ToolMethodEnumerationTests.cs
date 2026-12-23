using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Server;
using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Pins the one [McpServerTool] method enumeration (<c>McpToolSchemaPatcher.ToolMethodsOf</c>) that both the startup
/// population and <c>McpToolSchemaPatcher.DiscoverToolMethods</c> use: a tool method belongs to the type that declares
/// it, so a base class's tool method is not listed again for each derived type. No shipped tool class inherits tool
/// methods, so the probe types below are test-only.
/// </summary>
[TestFixture]
[Category("ToolSurface")]
public class ToolMethodEnumerationTests
{
    private const string BaseToolName = "ToolMethodEnumerationBaseProbe";
    private const string FirstToolName = "ToolMethodEnumerationFirstProbe";
    private const string SecondToolName = "ToolMethodEnumerationSecondProbe";

    /// <summary>Test-only abstract tool class declaring one tool method that derived classes inherit.</summary>
    [McpServerToolType]
    public abstract class ProbeBase
    {
        [McpServerTool(Name = BaseToolName)]
        [System.ComponentModel.Description("Test-only tool declared on a base class, for the tool method enumeration tests.")]
        public string BaseProbe() => "base";
    }

    /// <summary>Test-only tool class deriving the base and declaring its own tool method.</summary>
    [McpServerToolType]
    public class ProbeFirst : ProbeBase
    {
        [McpServerTool(Name = FirstToolName)]
        [System.ComponentModel.Description("Test-only tool declared on the first derived class, for the tool method enumeration tests.")]
        public string FirstProbe() => "first";
    }

    /// <summary>Test-only tool class deriving the base and declaring its own tool method.</summary>
    [McpServerToolType]
    public class ProbeSecond : ProbeBase
    {
        [McpServerTool(Name = SecondToolName)]
        [System.ComponentModel.Description("Test-only tool declared on the second derived class, for the tool method enumeration tests.")]
        public string SecondProbe() => "second";
    }

    private static IReadOnlyList<string> StartupToolNames(params Type[] toolTypes)
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var requests = new[] { new ToolSurfaceStartupRequest(toolTypes) };

        return new RoslynSentinel.Server.Advanced.ToolSurface.ToolRegistry(services, requests).Tools.Select(t => t.ProtocolTool.Name).ToList();
    }

    [Test]
    public void StartupRegistry_OverTwoDerivedTypes_YieldsOneToolPerDeclaredMethod_AndNeverTheInheritedBaseMethod()
    {
        var names = StartupToolNames(typeof(ProbeFirst), typeof(ProbeSecond));

        Assert.That(names, Is.EqualTo(new[] { FirstToolName, SecondToolName }));
        Assert.That(names, Does.Not.Contain(BaseToolName), "the base method belongs to the base type, not to each derived type");
    }

    [Test]
    public void StartupRegistry_OverTheBaseAndItsDerivedTypes_ListsTheBaseMethodExactlyOnce()
    {
        var names = StartupToolNames(typeof(ProbeBase), typeof(ProbeFirst), typeof(ProbeSecond));

        Assert.That(names, Is.EqualTo(new[] { BaseToolName, FirstToolName, SecondToolName }));
    }

    [Test]
    public void DiscoverToolMethods_ReportsTheBaseClassAsToolType_ForTheBaseMethod_ExactlyOnce()
    {
        var discovered = McpToolSchemaPatcher.DiscoverToolMethods(new[] { typeof(ToolMethodEnumerationTests).Assembly });

        var forBase = discovered.Where(d => d.ToolName == BaseToolName).ToList();
        Assert.That(forBase, Has.Count.EqualTo(1), "the inherited base method must not be reported once per derived type");
        Assert.That(forBase[0].ToolType, Is.EqualTo(typeof(ProbeBase)));
        Assert.That(discovered.Single(d => d.ToolName == FirstToolName).ToolType, Is.EqualTo(typeof(ProbeFirst)));
        Assert.That(discovered.Single(d => d.ToolName == SecondToolName).ToolType, Is.EqualTo(typeof(ProbeSecond)));
    }
}
