using System.Reflection;

using ModelContextProtocol.Server;

using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Experimental;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Describes the tools this server build declares: the RoslynSentinel.Tools.* assemblies that declare tool classes and this server
/// assembly (see LoadToolAssemblies), so test assemblies never appear. Used for toolset wildcard expansion and tool name validation.
/// DTO-EXEMPT: catalog service class, not a data type
/// </summary>
public sealed class DeclaredToolCatalog : IDeclaredToolCatalog
{
    /// <summary>Namespace of the tool classes this server assembly declares (server control); they count as Basic.</summary>
    public const string ServerControlNamespace = "RoslynSentinel.Server.Advanced.ServerControl";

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
        WildcardClasses = _toolClassTypes
            .Select(type => type.Name)
            .Where(name => !ToolClassRegistry.OptInClasses.Contains(name) && !ToolClassRegistry.AlwaysOnToolClasses.Contains(name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The process-wide catalog, built on first use.</summary>
    public static DeclaredToolCatalog Instance => LazyInstance.Value;

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> ClassByTool { get; }

    /// <inheritdoc />
    public IReadOnlySet<string> WildcardClasses { get; }

    /// <summary>Every [McpServerToolType] class in the tools assemblies, sorted ordinal by type name.</summary>
    public IReadOnlyList<Type> ToolClassTypes => _toolClassTypes;

    /// <summary>
    /// The Basic tool classes: those in the Basic tools assembly (RoslynSentinel.Tools.Basic) and the server-control
    /// classes this server assembly declares in <see cref="ServerControlNamespace"/>.
    /// </summary>
    public IReadOnlyList<Type> BasicTypes => _toolClassTypes.Where(IsBasic).ToList();

    /// <summary>Every tool class that is not in <see cref="BasicTypes"/> (the Advanced, Experimental and SubAgent assemblies).</summary>
    public IReadOnlyList<Type> AdvancedTypes => _toolClassTypes.Where(type => !IsBasic(type)).ToList();

    /// <summary>The subset of <see cref="ToolClassTypes"/> declared in <paramref name="assemblies"/>.</summary>
    public IReadOnlyList<Type> TypesIn(params Assembly[] assemblies) =>
        _toolClassTypes.Where(type => assemblies.Contains(type.Assembly)).ToList();

    /// <summary>The assemblies that may declare tool classes: the tools assemblies and this server assembly.</summary>
    public static IReadOnlyList<Assembly> ToolAssemblies => LoadToolAssemblies();

    // Explicit type anchors, one per tools assembly, plus this server assembly (server-control tool classes). The
    // compiler drops an assembly reference that has no type use, so scanning GetReferencedAssemblies() can miss one.
    // RoslynSentinel.Tools.Core is listed and counts as Basic.
    private static Assembly[] LoadToolAssemblies() =>
        new[]
        {
            typeof(RoslynSentinel.Tools.Core.ToolCall).Assembly,
            typeof(WorkspaceTools).Assembly,
            typeof(IntelligenceTools).Assembly,
            typeof(CodeTransformTools).Assembly,
            typeof(RoslynSentinel.Tools.SubAgent.SubAgentTools).Assembly,
            typeof(DeclaredToolCatalog).Assembly,
        };

    private static bool IsBasic(Type type) =>
        type.Assembly == typeof(WorkspaceTools).Assembly
        || type.Assembly == typeof(RoslynSentinel.Tools.Core.ToolCall).Assembly
        || (type.Assembly == typeof(DeclaredToolCatalog).Assembly && type.Namespace == ServerControlNamespace);
}
