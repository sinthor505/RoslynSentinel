using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Rendering;

/// <summary>DI registration for the fact rendering pipeline.</summary>
public static class RenderingServiceCollectionExtensions
{
    // TODO: not idempotent: calling AddRendering twice on one collection registers duplicate renderers and the dispatcher throws.
    /// <summary>Registers the fact rendering services.</summary>
    /// <param name="services">The service collection to add to.</param>
    /// <returns>The same service collection, for chaining.</returns>
    public static IServiceCollection AddRendering(this IServiceCollection services)
    {
        foreach (var type in typeof(RenderingServiceCollectionExtensions).Assembly.GetTypes())
        {
            if (type.IsAbstract || type.IsInterface || type.ContainsGenericParameters || !typeof(IFactRenderer).IsAssignableFrom(type))
            {
                continue;
            }

            services.AddSingleton(typeof(IFactRenderer), type);
        }

        services.AddSingleton<FactRenderDispatcher>();
        return services;
    }
}
