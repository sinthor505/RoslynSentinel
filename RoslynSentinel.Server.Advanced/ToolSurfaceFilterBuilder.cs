using System.Collections.Concurrent;
using System.Reflection;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Accumulates, across the Basic and Advanced registration methods, the tool names a host serves today (the legacy
/// mode / include / exclude / hide resolution) and the names that stay locked, then builds the one
/// <see cref="ToolSurfaceFilter"/>. DTO-EXEMPT: registration helper, not a data type.
/// </summary>
internal sealed class ToolSurfaceFilterBuilder
{
    private static readonly ConcurrentDictionary<Assembly, ILookup<Type, string>> NamesByAssembly = new();

    private readonly HashSet<string> _startup = new(StringComparer.Ordinal);
    private readonly HashSet<string> _locked = new(StringComparer.Ordinal);

    /// <summary>The per-tool allowed names of the legacy path (set by the Basic registration), or null for no narrowing.</summary>
    public IReadOnlySet<string>? AllowedNames
    {
        get; set;
    }

    /// <summary>Returns the builder registered in <paramref name="services"/>, registering it and the filter factory on first use.</summary>
    public static ToolSurfaceFilterBuilder GetOrAdd(IServiceCollection services)
    {
        var existing = services.FirstInOrderOrDefault(d => d.ServiceType == typeof(ToolSurfaceFilterBuilder))?.ImplementationInstance as ToolSurfaceFilterBuilder;
        if (existing is not null)
        {
            return existing;
        }

        var builder = new ToolSurfaceFilterBuilder();
        services.AddSingleton(builder);
        services.TryAddSingleton(sp => sp.GetRequiredService<ToolSurfaceFilterBuilder>().Build());
        return builder;
    }

    /// <summary>
    /// Adds today's served names (the tools of <paramref name="selectedTypes"/> the allow list keeps) and the locked names:
    /// the <paramref name="hideTools"/> names and the tools of the <paramref name="registeredTypes"/> whose class
    /// <paramref name="excludeTools"/> names (never the always-on classes).
    /// </summary>
    public void AddSurface(IReadOnlyList<Type> registeredTypes, IReadOnlyList<Type> selectedTypes, IReadOnlySet<string>? excludeTools, IReadOnlySet<string>? hideTools)
    {
        foreach (var type in selectedTypes)
        {
            foreach (var name in ToolNamesOf(type))
            {
                if (AllowedNames is null || AllowedNames.Contains(name))
                {
                    _startup.Add(name);
                }
            }
        }

        if (hideTools is not null)
        {
            _locked.UnionWith(hideTools);
        }

        if (excludeTools is { Count: > 0 })
        {
            foreach (var type in registeredTypes)
            {
                if (excludeTools.Contains(type.Name) && !ToolClassRegistry.AlwaysOnToolClasses.Contains(type.Name))
                {
                    _locked.UnionWith(ToolNamesOf(type));
                }
            }
        }
    }

    /// <summary>Builds the filter from the names gathered so far.</summary>
    public ToolSurfaceFilter Build() => new(_startup, _locked);

    private static IEnumerable<string> ToolNamesOf(Type type)
    {
        var lookup = NamesByAssembly.GetOrAdd(
            type.Assembly,
            assembly => McpToolSchemaPatcher.DiscoverToolMethods([assembly]).ToLookup(t => t.ToolType, t => t.ToolName));
        return lookup[type];
    }
}
