using RoslynSentinel.Engines.Analysis;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>Engine-layer DI registration for the analysis engines.</summary>
public static class EngineServiceCollectionExtensionsAnalysis
{
    public static IServiceCollection AddRoslynSentinelEnginesAnalysis(this IServiceCollection services)
    {
        services.AddSingleton<InventoryEngine>();
        services.AddSingleton<TypeConsumersEngine>();
        services.AddSingleton<ControlFlowEngine>();
        services.AddSingleton<MetricsEngine>();
        services.AddSingleton<UsageQueryEngine>();
        return services;
    }
}
