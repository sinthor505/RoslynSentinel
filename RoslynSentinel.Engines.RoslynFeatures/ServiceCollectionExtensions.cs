using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Engines.RoslynFeatures;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddRoslynSentinelRoslynFeatures(this IServiceCollection services)
    {
        services.AddSingleton(RoslynFeatureHost.Instance);
        services.AddSingleton<RoslynFeatureRunner>();
        return services;
    }
}
