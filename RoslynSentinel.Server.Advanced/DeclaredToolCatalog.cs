using System.Reflection;

using ModelContextProtocol.Server;

using RoslynSentinel.Common;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Experimental;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Describes the tools this server build declares: the RoslynSentinel.Tools.* assemblies that declare tool classes (see LoadToolAssemblies),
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

    /// <summary>The tool classes in the Basic tools assembly (RoslynSentinel.Tools.Basic).</summary>
    public IReadOnlyList<Type> BasicTypes => TypesIn(typeof(ServerStatusTools).Assembly);

    /// <summary>The tool classes in every tools assembly other than the Basic one (Advanced and Experimental).</summary>
    public IReadOnlyList<Type> AdvancedTypes =>
        _toolClassTypes.Where(type => type.Assembly != typeof(ServerStatusTools).Assembly).ToList();

    /// <summary>The subset of <see cref="ToolClassTypes"/> declared in <paramref name="assemblies"/>.</summary>
    public IReadOnlyList<Type> TypesIn(params Assembly[] assemblies) =>
        _toolClassTypes.Where(type => assemblies.Contains(type.Assembly)).ToList();

    // Explicit type anchors, one per tools assembly. The compiler drops an assembly reference that has no
    // type use, so scanning GetReferencedAssemblies() can miss one. RoslynSentinel.Tools.Core declares no
    // tool class, so it is not listed.
    private static Assembly[] LoadToolAssemblies() =>
        new[]
        {
            typeof(ServerStatusTools).Assembly,
            typeof(IntelligenceTools).Assembly,
            typeof(CodeTransformTools).Assembly,
        };
}
