using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.CompilationWarmup;
using RoslynSentinel.Engines.Core.WorkspaceManagement;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Registers the background compilation warm-up services (engine and coordinator as IWorkspaceWarmup).
/// Registered by the production hosts only (ServerStdio and ServerHttp), not by test hosts.
/// </summary>
public static class CompilationWarmupServiceExtensions
{
    /// <summary>Adds the compilation warm-up engine and its IWorkspaceWarmup coordinator, configured from CompilationWarmupOptions.</summary>
    public static IServiceCollection AddCompilationWarmup(this IServiceCollection services)
    {
        services.AddSingleton<CompilationWarmupEngine>();
        services.AddSingleton<IWorkspaceWarmup>(sp => new CompilationWarmupCoordinator(
            sp.GetRequiredService<CompilationWarmupEngine>(),
            new CompilationWarmupSettings(CompilationWarmupOptions.Depth, CompilationWarmupOptions.OnReload, CompilationWarmupOptions.ReloadDebounceMs),
            (ILogger<CompilationWarmupCoordinator>?)sp.GetService(typeof(ILogger<CompilationWarmupCoordinator>)) ?? NullLogger<CompilationWarmupCoordinator>.Instance));
        return services;
    }
}
