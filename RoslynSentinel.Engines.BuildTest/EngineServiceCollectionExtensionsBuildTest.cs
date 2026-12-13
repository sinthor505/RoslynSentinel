using RoslynSentinel.Engines.BuildTest;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Engine-layer DI registration for the build and test engines.</summary>
public static class EngineServiceCollectionExtensionsBuildTest
{
    public static IServiceCollection AddRoslynSentinelEnginesBuildTest(this IServiceCollection services)
    {
        services.AddSingleton<BuildEngine>();
        services.AddSingleton<TestRunEngine>();
        services.AddSingleton<TestInstanceLauncher>();

        return services;
    }
}
