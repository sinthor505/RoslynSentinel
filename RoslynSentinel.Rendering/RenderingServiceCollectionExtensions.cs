using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Rendering;

/// <summary>DI registration for the fact rendering pipeline.</summary>
public static class RenderingServiceCollectionExtensions
{
    /// <summary>Registers the fact rendering services.</summary>
    /// <param name="services">The service collection to add to.</param>
    /// <returns>The same service collection, for chaining.</returns>
    public static IServiceCollection AddRendering(this IServiceCollection services) => throw new NotImplementedException(); // TODO implement (Step 5b)
}
