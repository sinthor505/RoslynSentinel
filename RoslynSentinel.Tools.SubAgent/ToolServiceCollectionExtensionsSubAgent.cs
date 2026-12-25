using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Services.SubAgent;
using RoslynSentinel.SubAgent.Harness;
using RoslynSentinel.Tools.SubAgent;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// DI registration for the sub-agent tools, for test containers (see <c>ToolServiceCollectionExtensionsAdvanced</c>).
/// All <c>TryAdd*</c>; mode gating and MCP exposure stay in the Server project.
/// </summary>
public static class ToolServiceCollectionExtensionsSubAgent
{
    /// <summary>
    /// Registers both <c>[McpServerToolType]</c> classes of Tools.SubAgent and the harness their services run a model through.
    /// A host registers only its active classes itself; a test calls this to get all of them.
    /// </summary>
    public static IServiceCollection AddRoslynSentinelToolClassesSubAgent(this IServiceCollection services)
    {
        services.TryAddSingleton<ISubAgentHarness>(sp => new AgentLoopSubAgentHarness(sp.GetRequiredService<ILogger<SubAgentTools>>()));
        services.TryAddSingleton<SubAgentEvalTools>();
        services.TryAddSingleton<SubAgentTools>();

        return services;
    }
}
