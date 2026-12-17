using RoslynSentinel.Engines.BuildTest;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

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
