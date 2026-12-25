using System.Reflection;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Server;

using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.SubAgent;

namespace RoslynSentinel.Tests.Harness;

/// <summary>
/// The two SubAgentTool tool classes against the real production registration path. Adding a tool needs a
/// class, a ToolClassRegistry entry and an explicit DI block; none alone makes it callable, and a
/// missing one fails silently, so each is checked here.
/// </summary>
[TestFixture]
[Category("SubAgentEvalTools")] // sentinel:auto-category
[Category("SubAgentTools")] // sentinel:auto-category
public class SubAgentRegistrationTests
{
    private static ServiceProvider BuildProvider(params string[] modes)
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddRoslynSentinelEnginesBasic();
        services.AddRoslynSentinelEnginesAdvanced();
        services.AddMcpServer().AddRoslynSentinelToolsAdvanced(
            services, LegacyModeToolset.ForModes(new HashSet<string>(modes, StringComparer.OrdinalIgnoreCase)));
        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());
        return services.BuildServiceProvider();
    }

    [Test]
    public void BothToolClasses_ConstructCleanly_UnderRealDi()
    {
        using var provider = BuildProvider("SubAgentEval", "SubAgent");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(provider.GetService<SubAgentEvalTools>(), Is.Not.Null, "SubAgentEvalTools: check its constructor dependencies and DI block");
            Assert.That(provider.GetService<SubAgentTools>(), Is.Not.Null, "SubAgentTools: check its constructor dependencies and DI block");
        }
    }

    [Test]
    public void EachToolClass_IsServedOnlyByItsOwnMode()
    {
        // Every tool class is registered in every mode (ToolRegistry); the mode only decides which names are enabled.
        using var evalOnly = BuildProvider("SubAgentEval");
        using var agentOnly = BuildProvider("SubAgent");
        var evalFilter = evalOnly.GetRequiredService<ToolSurfaceFilter>();
        var agentFilter = agentOnly.GetRequiredService<ToolSurfaceFilter>();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(evalFilter.IsEnabled("SubAgentEval"), Is.True);
            Assert.That(evalFilter.IsEnabled("SubAgent"), Is.False);
            Assert.That(agentFilter.IsEnabled("SubAgent"), Is.True);
            Assert.That(agentFilter.IsEnabled("SubAgentEval"), Is.False);
        }
    }

    [Test]
    public void ClaudeMode_DoesNotServeEitherTool()
    {
        // The Claude mode is what a child server is launched with, so it must never serve the tools.
        using var provider = BuildProvider("Claude");
        var filter = provider.GetRequiredService<ToolSurfaceFilter>();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(filter.IsEnabled("SubAgentEval"), Is.False);
            Assert.That(filter.IsEnabled("SubAgent"), Is.False);
        }
    }

    [Test]
    [Category("ToolClassRegistry")] // sentinel:auto-category
    public void ToolClassRegistry_MapsEachModeToItsClass()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ToolClassRegistry.ModeToToolClasses["SubAgentEval"], Is.EqualTo(new[] { "SubAgentEvalTools" }));
            Assert.That(ToolClassRegistry.ModeToToolClasses["SubAgent"], Is.EqualTo(new[] { "SubAgentTools" }));
        }
    }

    [TestCase(typeof(SubAgentEvalTools), "SubAgentEval")]
    [TestCase(typeof(SubAgentTools), "SubAgent")]
    public void MaxTokensPerTurn_IsARequiredParameter_WithNoDefault(Type toolClass, string toolName)
    {
        // A C# parameter with no default is "required" in the emitted MCP schema. Defaulting it silently
        // re-introduced the truncated-turn false-positive the explicit budget exists to prevent.
        var method = toolClass.GetMethods()
            .Single(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name == toolName);
        var parameter = method.GetParameters().Single(p => p.Name == "maxTokensPerTurn");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(parameter.HasDefaultValue, Is.False);
            Assert.That(parameter.ParameterType, Is.EqualTo(typeof(int)), "must not be nullable either");
        }
    }

    [TestCase(typeof(SubAgentEvalTools), "SubAgentEval")]
    [TestCase(typeof(SubAgentTools), "SubAgent")]
    public void CancellationToken_IsTheLastParameter(Type toolClass, string toolName)
    {
        var method = toolClass.GetMethods()
            .Single(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name == toolName);

        Assert.That(method.GetParameters().Last().ParameterType, Is.EqualTo(typeof(CancellationToken)));
    }
}
