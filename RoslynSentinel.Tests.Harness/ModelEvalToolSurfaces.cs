using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;

namespace RoslynSentinel.Tests.Harness;

/// <summary>
/// Ready-made <c>configureToolSurface</c> callbacks for <c>ModelEvalMcpEnvironment.CreateAsync</c>, for worlds that
/// need a surface other than the default (<c>AddRoslynSentinelToolsAdvanced</c> with the <c>ChainEvalToolSurface</c>
/// toolset). A caller passes one as is, or calls it from its own callback and then adds request filters.
/// </summary>
public static class ModelEvalToolSurfaces
{
    /// <summary>
    /// The Basic tool surface: <c>AddRoslynSentinelToolsBasic</c> with the shipped <c>eval-lean</c> toolset.
    /// ROSLYNSENTINEL_MODELEVAL_TOOLSET is not read here.
    /// </summary>
    public static void Basic(IMcpServerBuilder mcpBuilder, IServiceCollection services) =>
        BasicWith()(mcpBuilder, services);

    /// <summary><see cref="Basic"/> plus the tools a fixture's prompts, asserts or metrics need.</summary>
    public static Action<IMcpServerBuilder, IServiceCollection> BasicWith(params string[] additions) =>
        (mcpBuilder, services) => mcpBuilder.AddRoslynSentinelToolsBasic(
            services, ModelEvalSurface.Resolve(ToolSurfaceNames.EvalLean, additions));

    /// <summary>
    /// The small Advanced surface the fake-model runner tests use (<see cref="ModelEvalFakeModelEnvironment"/>'s default):
    /// <c>AddRoslynSentinelToolsAdvanced</c> with the shipped <c>workspace</c> and <c>symbolnavigation</c> toolsets
    /// (McpServerStatus, LocateSymbol, GetFileOutline and the rest of those two).
    /// </summary>
    public static void WorkspaceAndSymbolNavigation(IMcpServerBuilder mcpBuilder, IServiceCollection services) =>
        mcpBuilder.AddRoslynSentinelToolsAdvanced(services, ModelEvalSurface.Resolve(["workspace", "symbolnavigation"]));
}
