using System.Reflection;

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Advanced.Migration;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Services.Advanced.Asyncify;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.SubAgent;
using RoslynSentinel.SubAgent.Harness;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Engines.Core.Support;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Tool-layer DI registration for the Advanced flavor (see <c>ToolServiceCollectionExtensionsBasic</c> in
/// Tools.Basic for the shared rationale). All <c>TryAdd*</c>; mode gating and MCP exposure stay in the Server project.
/// </summary>
public static class ToolServiceCollectionExtensionsAdvanced
{
    /// <summary>
    /// Registers the dependencies of the Advanced tool classes: <see cref="ToolGraph"/> (scanned from
    /// <see cref="AsyncifyTools"/>'s <c>[Produces]</c> attributes), <see cref="FailureRouter"/> and
    /// <c>AsyncifyService</c>.
    /// </summary>
    public static IServiceCollection AddRoslynSentinelToolServicesAdvanced(this IServiceCollection services)
    {
        // ScanTools takes the flow and coverage engines.
        services.AddRoslynSentinelEnginesAnalysis();

        // ToolGraph + FailureRouter -> pilot: scans AsyncifyTools for [Produces] attributes.
        services.TryAddSingleton(BuildToolGraph(new[] { typeof(AsyncifyTools) }));
        services.TryAddSingleton<FailureRouter>();

        // A factory: the service takes a plain ILogger and logs under the tool class's category.
        // TODO: the other Tools.Advanced and Tools.Basic classes still build their *Service in the constructor; register and inject them the same way
        services.TryAddSingleton(sp => new AsyncifyService(
            sp.GetRequiredService<AntiPatternEngine>(),
            sp.GetRequiredService<AsyncOptimizationEngine>(),
            sp.GetRequiredService<AsyncBatchEngine>(),
            sp.GetRequiredService<IMethodExtractor>(),
            sp.GetRequiredService<IWorkspaceManager>(),
            sp.GetRequiredService<ValidationEngine>(),
            sp.GetRequiredService<FailureRouter>(),
            sp.GetRequiredService<MigrationLedger>(),
            sp.GetRequiredService<ILogger<AsyncifyTools>>()));

        services.TryAddSingleton<ISubAgentHarness>(sp => new AgentLoopSubAgentHarness(sp.GetRequiredService<ILogger<SubAgentTools>>()));

        return services;
    }

    /// <summary>
    /// Registers every <c>[McpServerToolType]</c> class in Tools.Advanced (one <c>TryAddSingleton</c> each), with
    /// no mode gating. A host registers only its active classes itself; a test calls this to get all of them.
    /// A new Tools.Advanced tool class must be added here.
    /// </summary>
    public static IServiceCollection AddRoslynSentinelToolClassesAdvanced(this IServiceCollection services)
    {
        services.TryAddSingleton<AdvancedRefactoringTools>();
        services.TryAddSingleton<AsyncifyTools>();
        services.TryAddSingleton<CommentingTools>();
        services.TryAddSingleton<GenerationTools>();
        services.TryAddSingleton<IntelligenceTools>();
        services.TryAddSingleton<QualityTools>();
        services.TryAddSingleton<ScanTools>();
        services.TryAddSingleton<SubAgentEvalTools>();
        services.TryAddSingleton<SubAgentTools>();

        return services;
    }

    private static ToolGraph BuildToolGraph(IEnumerable<Type> toolTypes)
    {
        List<(DataTag Tag, ToolDescriptor Descriptor)> registrations = new List<(DataTag, ToolDescriptor)>();

        foreach (Type toolType in toolTypes)
        {
            foreach (MethodInfo method in toolType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                McpServerToolAttribute? toolAttr = method.GetCustomAttribute<McpServerToolAttribute>();
                if (toolAttr == null)
                {
                    continue;
                }

                string toolName = toolAttr.Name ?? method.Name;

                List<string> allParams = new List<string>();
                List<string> requiredParams = new List<string>();

                foreach (ParameterInfo p in method.GetParameters())
                {
                    Type pt = p.ParameterType;
                    if (pt == typeof(CancellationToken))
                    {
                        continue;
                    }
                    if (pt.IsGenericType && (pt.GetGenericTypeDefinition().Name.StartsWith("RequestContext", StringComparison.Ordinal)
                                          || pt.GetGenericTypeDefinition().FullName?.Contains("RequestContext", StringComparison.Ordinal) == true))
                    {
                        continue;
                    }

                    string paramName = p.Name ?? "";
                    allParams.Add(paramName);
                    if (!p.HasDefaultValue)
                    {
                        requiredParams.Add(paramName);
                    }
                }

                foreach (ProducesAttribute produces in method.GetCustomAttributes<ProducesAttribute>())
                {
                    ToolDescriptor descriptor = new ToolDescriptor
                    {
                        Name = toolName,
                        AllParameterNames = allParams,
                        RequiredParameterNames = requiredParams,
                        PreferenceWeight = produces.Preference,
                    };
                    registrations.Add((produces.Tag, descriptor));
                }
            }
        }

        return ToolGraph.Build(registrations);
    }
}
