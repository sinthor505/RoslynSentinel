using Microsoft.Extensions.DependencyInjection.Extensions;

using RoslynSentinel.Tools.Experimental;
using RoslynSentinel.Tools.Experimental.Meta;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Tool-layer DI registration for the Experimental tool classes (see <c>ToolServiceCollectionExtensionsBasic</c>
/// in Tools.Basic for the shared rationale). No <c>AddRoslynSentinelToolServicesExperimental</c> exists because no
/// Experimental tool class has a registered helper dependency.
/// </summary>
public static class ToolServiceCollectionExtensionsExperimental
{
    /// <summary>
    /// Registers every <c>[McpServerToolType]</c> class in Tools.Experimental (one <c>TryAddSingleton</c> each),
    /// with no mode gating. A new Tools.Experimental tool class must be added here.
    /// </summary>
    public static IServiceCollection AddRoslynSentinelToolClassesExperimental(this IServiceCollection services)
    {
        services.TryAddSingleton<CodeTransformTools>();
        services.TryAddSingleton<MigrationMetaTools>();

        return services;
    }
}
