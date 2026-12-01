using System.Reflection;

using ModelContextProtocol.Server;

using RoslynSentinel.Common;
using RoslynSentinel.Common.ToolSurface;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Describes the tools this server build declares: the RoslynSentinel.Tools.* assemblies it references,
/// so test assemblies never appear. Used for toolset wildcard expansion and tool name validation.
/// DTO-EXEMPT: catalog service class, not a data type
/// </summary>
public sealed class DeclaredToolCatalog : IDeclaredToolCatalog
{
    private static readonly Lazy<DeclaredToolCatalog> LazyInstance = new(() => new DeclaredToolCatalog());

    private readonly IReadOnlyList<Type> _toolClassTypes;

    private DeclaredToolCatalog()
    {
        var assemblies = LoadToolAssemblies();
        _toolClassTypes = assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .OrderBy(type => type.Name, StringComparer.Ordinal)
            .ToList();
        ClassByTool = McpToolSchemaPatcher.DiscoverAllDeclaredTools(assemblies)
            .ToDictionary(tool => tool.ToolName, tool => tool.ClassName);
        WildcardClasses = ServerStartupHelpers.AllModeClasses();
    }

    /// <summary>The process-wide catalog, built on first use.</summary>
    public static DeclaredToolCatalog Instance => LazyInstance.Value;

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> ClassByTool { get; }

    /// <inheritdoc />
    public IReadOnlySet<string> WildcardClasses { get; }

    /// <summary>Every [McpServerToolType] class in the tools assemblies, sorted ordinal by type name.</summary>
    public IReadOnlyList<Type> ToolClassTypes => _toolClassTypes;

    /// <summary>The subset of <see cref="ToolClassTypes"/> declared in <paramref name="assemblies"/>.</summary>
    public IReadOnlyList<Type> TypesIn(params Assembly[] assemblies) =>
        _toolClassTypes.Where(type => assemblies.Contains(type.Assembly)).ToList();

    private static Assembly[] LoadToolAssemblies() =>
        typeof(ToolClassRegistry).Assembly.GetReferencedAssemblies()
            .Where(name => name.Name is not null && name.Name.StartsWith("RoslynSentinel.Tools.", StringComparison.Ordinal))
            .Select(name => Assembly.Load(name))
            .ToArray();
}
