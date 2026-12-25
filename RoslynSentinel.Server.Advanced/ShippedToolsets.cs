using System;
using System.Collections.Generic;
using System.Linq;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Server.Advanced;

/// <summary>Tool surfaces built from the shipped toolset files.</summary>
public static class ShippedToolsets
{
    /// <summary>
    /// The union of the named shipped toolsets: enabled is every tool any of them enables, locked is every tool one of them
    /// locks and none enables. A name given twice counts once; unknown names throw one <see cref="ToolsetValidationException"/>
    /// holding a problem per unknown name.
    /// </summary>
    public static ToolsetResolveResult Resolve(IReadOnlyCollection<string> names)
    {
        var definitions = new List<ToolsetDefinition>();
        var problems = new List<ToolsetProblem>();
        foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                definitions.Add(ToolsetFileLoader.LoadShipped(name));
            }
            catch (ToolsetValidationException ex)
            {
                problems.AddRange(ex.Problems);
            }
        }

        if (problems.Count > 0)
        {
            throw new ToolsetValidationException(problems);
        }

        var results = definitions
            .Select(d => ToolsetResolver.Resolve(d, ToolSurfaceSource.Shipped, ToolsetFileLoader.TryLoadShipped, DeclaredToolCatalog.Instance))
            .ToList();
        var enabled = new HashSet<string>(results.SelectMany(r => r.EnabledToolNames), StringComparer.Ordinal);
        var locked = new HashSet<string>(results.SelectMany(r => r.LockedToolNames), StringComparer.Ordinal);
        locked.ExceptWith(enabled);
        return new ToolsetResolveResult(string.Join(",", definitions.Select(d => d.Name)), ToolSurfaceSource.Shipped, enabled, locked);
    }

    /// <summary>The names in a comma list: split on ',', trimmed, empty entries dropped.</summary>
    public static IReadOnlyList<string> SplitNames(string value) =>
        value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}
