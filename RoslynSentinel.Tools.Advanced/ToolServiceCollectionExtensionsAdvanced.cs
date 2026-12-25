
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Advanced.Migration;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Services.Advanced.Asyncify;
using RoslynSentinel.Services.Core;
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
    /// Registers the dependencies of the Advanced tool classes: the analysis engines and <c>AsyncifyService</c>.
    /// </summary>
    public static IServiceCollection AddRoslynSentinelToolServicesAdvanced(this IServiceCollection services)
    {
        // ScanTools takes the flow and coverage engines.
        services.AddRoslynSentinelEnginesAnalysis();

        // A factory: the service takes a plain ILogger and logs under the tool class's category.
        // TODO: the other Tools.Advanced and Tools.Basic classes still build their *Service in the constructor; register and inject them the same way
        services.TryAddSingleton(sp => new AsyncifyService(
            sp.GetRequiredService<AntiPatternEngine>(),
            sp.GetRequiredService<AsyncOptimizationEngine>(),
            sp.GetRequiredService<AsyncBatchEngine>(),
            sp.GetRequiredService<IMethodExtractor>(),
            sp.GetRequiredService<IWorkspaceManager>(),
            sp.GetRequiredService<ValidationEngine>(),
            sp.GetRequiredService<MigrationLedger>(),
            sp.GetRequiredService<ILogger<AsyncifyTools>>()));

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

        return services;
    }
}
