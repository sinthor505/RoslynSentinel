using RoslynSentinel.Engines.Modernization;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>Engine-layer DI registration for the modernization engines.</summary>
public static class EngineServiceCollectionExtensionsModernization
{
    public static IServiceCollection AddRoslynSentinelEnginesModernization(this IServiceCollection services)
    {
        services.AddSingleton<SyntaxUpgradeEngine>();
        services.AddSingleton<BackgroundServiceModernizationEngine>();
        services.AddSingleton<PatternConversionAnalysisEngine>();
        return services;
    }
}
