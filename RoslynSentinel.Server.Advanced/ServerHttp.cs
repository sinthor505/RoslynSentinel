// ServerHttp.cs v1
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using ModelContextProtocol.Extensions.Tasks;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Tools.Advanced;

namespace RoslynSentinel.Server.Advanced;

public class ServerHttp
{
    // All modes, derived from ToolClassRegistry's own map so
    // "--mode=all" can never drift from what ModeToToolClasses actually registers (it
    // previously omitted Admin/WholeFileWrite because this was a separately hand-maintained
    // literal list).
    private static readonly HashSet<string> AllModes =
        new(ToolClassRegistry.ModeToToolClasses.Keys, StringComparer.OrdinalIgnoreCase);

    public static async Task Startup(string[] args)
    {
        // ── Arg parsing ──────────────────────────────────────────────────────
        ServerStartupHelpers.ParseArgs(args, AllModes, out var modeArg, out var activeModes, out var solutionPath, out var baseRepoDirectory, out var includeTools, out var excludeTools, out var operatingMode);
        var port = ServerStartupHelpers.ParsePort(args, defaultPort: 5100);
        var bind = ServerStartupHelpers.ParseBind(args);
        var respawn = ServerStartupHelpers.ParseRespawn(args, "http");
        // TODO: symbol member inventory untested (plan_error_policy_pointer arm I never reached a container); decide default after an eval that exercises containingType/filePath misses
        StartupSettings.ConfigureAll(args, typeof(ServerHttp).Assembly, SettingScope.Server);

        // A surface that failed to resolve (reported by ConfigureAll) serves McpServerStatus only.
        var surface = ToolSurfaceSettings.Resolved ?? ServerStartupHelpers.HaltedSurface();

        if (ServerStartupHelpers.HandleListTools(
                args,
                surface,
                (mcpBuilder, services, resolved) => mcpBuilder.AddRoslynSentinelToolsAdvanced(services, resolved)))
        {
            return;
        }

        // Before binding a port: a server with no tools can't serve anything, and saying so here
        // names the missing flag instead of accepting connections that expose nothing.
        if (ServerStartupHelpers.HandleNoActiveTools(args, surface))
        {
            return;
        }

        // ── Logging (file + console -> stdout is safe for HTTP transport) ─────
        var logDirectory = ServerStartupHelpers.ParseLogDirectory(args);
        var runId = ServerStartupHelpers.ParseRunId(args);
        var stepId = ServerStartupHelpers.ParseStepId(args);
        var logPath = ServerStartupHelpers.ConfigureHttpLogging(logDirectory: logDirectory, runId: runId, stepId: stepId);
        ServerStartupHelpers.AttachCrashHandlers(logDirectory, runId, stepId);
        var stoppedByScriptDetails = ServerStartupHelpers.ReadAndConsumeStoppedByScriptMarker();

        // ── Host ─────────────────────────────────────────────────────────────
        // Plan startup_configuration_registry Q17: host builders get no args; settings are read through StartupSettings.
        var builder = WebApplication.CreateBuilder([]);
        builder.Host.UseDefaultServiceProvider((_, options) =>
        {
            options.ValidateOnBuild = true;
            options.ValidateScopes = true;
        });

        builder.Logging.ClearProviders();
        ServerStartupHelpers.RegisterSerilogLoggerFactory(builder.Services);
        // Loopback by default: the host has no authentication. --bind=any (script parameter -Bind any) is for remote agents.
        builder.WebHost.ConfigureKestrel(opts => ServerStartupHelpers.ConfigureHttpListener(opts, bind, port));

        builder.Services.AddRoslynSentinelHostOptions(operatingMode, HostTransport.Http, respawn);
        builder.Services.AddRoslynSentinelEnginesBasic();
        builder.Services.AddRoslynSentinelEnginesAdvanced();
        builder.Services.AddCompilationWarmup();
        builder.Services.AddRoslynSentinelLlmClient();
        builder.Services.AddSingleton(new StoppedByScriptMarker(
            WasFound: stoppedByScriptDetails is not null, Details: stoppedByScriptDetails));

        var mcpBuilder = builder.Services.AddMcpServer().WithHttpTransport(McpHttpTransportSetup.Configure);
        mcpBuilder.WithTasks(
            new InMemoryMcpTaskStore(),
            o => o.ExecutionModeSelector = TaskEnabledToolsHelper.SelectExecutionMode);
        mcpBuilder.AddRoslynSentinelToolsAdvanced(builder.Services, surface);

        var app = builder.Build();
        app.MapMcp("/mcp");

        var logger = app.Services.GetRequiredService<ILoggerFactory>()
                        .CreateLogger("RoslynSentinel.HttpHost.Advanced");

        // --toolsets: switch the requested on-demand toolsets on before the host starts, so the client's first tools/list already has them.
        foreach (var warning in ServerStartupHelpers.ApplyStartupToolsets(app.Services, args))
        {
            if (logger.IsEnabled(LogLevel.Warning))
            {
                logger.LogWarning("{ToolsetsWarning}", warning);
            }
        }

        PostStartupActions.Schedule(app.Services, solutionPath, baseRepoDirectory, modeArg, logger);

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation(
                "RoslynSentinel Advanced HTTP Host starting. Port={Port} | Bind={Bind} | Respawn={Respawn} | Modes={Modes} | IncludeTools={IncludeTools} | ExcludeTools={ExcludeTools} | Log={Log}",
                port, bind, respawn, string.Join(", ", activeModes),
                includeTools.Count > 0 ? string.Join(", ", includeTools) : "(none)",
                excludeTools.Count > 0 ? string.Join(", ", excludeTools) : "(none)",
                logPath);
        }

        Console.WriteLine($"[RoslynSentinel.Advanced.HttpHost] PID={Environment.ProcessId} | Log: {logPath}");

        try
        {
            // StartAsync + WaitForShutdownAsync is what RunAsync does; split so the bound address (--port=0)
            // can be read and printed as "listening: <url>" once Kestrel is actually listening.
            await ServerStartupHelpers.StartHttpHostAndAnnounceAsync(app, logger).ConfigureAwait(false);
            await app.WaitForShutdownAsync().ConfigureAwait(false);
        }
        finally
        {
            Serilog.Log.CloseAndFlush();
        }
    }
}
