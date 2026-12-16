using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoslynSentinel.Common.ToolSurface;

namespace RoslynSentinel.Rendering;

/// <summary>DI registration for the fact rendering pipeline.</summary>
public static class RenderingServiceCollectionExtensions
{
    /// <summary>Registers the fact rendering services. Calling it again on the same collection adds nothing.</summary>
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

            services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(IFactRenderer), type));
        }

        services.TryAddSingleton<IHintGapRecorder, HintGapRecorder>();
        services.TryAddSingleton<FactRenderDispatcher>();
        return services;
    }
}
