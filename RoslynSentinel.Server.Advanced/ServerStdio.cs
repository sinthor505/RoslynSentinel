// ServerStdio.cs v1
using System.Diagnostics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using ModelContextProtocol.Extensions.Tasks;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Server.Advanced
{
    public class ServerStdio
    {
        // All modes, derived from ToolClassRegistry's own map
        // so "--mode=all" can never drift from what ModeToToolClasses actually registers
        // (it previously omitted Admin/WholeFileWrite because this was a separately
        // hand-maintained literal list).
        private static readonly HashSet<string> AllModes =
            new(ToolClassRegistry.ModeToToolClasses.Keys, StringComparer.OrdinalIgnoreCase);

        // Advanced tool types eligible for the DEBUG smoke-resolve check.
        // Extend this list as new tool classes are activated in AddRoslynSentinelToolsAdvanced.
        // SentinelAugmentTools is deliberately excluded -> it declares zero [McpServerTool] methods.
        // Types here are only resolved when the run's --mode/--include-tools actually activated
        // them, so a narrower selection no longer crashes at startup on a type it never asked for;
        // adding a conditionally-registered class to this list is now safe.
        private static readonly Type[] ActiveToolTypes =
        [
            typeof(WorkspaceTools),
        typeof(DocumentationTools),
        typeof(SymbolNavigationTools),
        typeof(RefactoringStructuralTools),
    ];

        public static async Task Startup(string[] args)
        {
            // ── Arg parsing ──────────────────────────────────────────────────────
            ServerStartupHelpers.ParseArgs(args, AllModes, out var modeArg, out var activeModes, out var solutionPath, out var baseRepoDirectory, out var includeTools, out var excludeTools, out var operatingMode);
            // TODO: symbol member inventory untested (plan_error_policy_pointer arm I never reached a container); decide default after an eval that exercises containingType/filePath misses
            StartupSettings.ConfigureAll(args, typeof(ServerStdio).Assembly, SettingScope.Server | SettingScope.ServerStdio);

            // A surface that failed to resolve (reported by ConfigureAll) serves McpServerStatus only.
            var surface = ToolSurfaceSettings.Resolved ?? ServerStartupHelpers.HaltedSurface();

            if (ServerStartupHelpers.HandleListTools(
                    args,
                    surface,
                    (mcpBuilder, services, resolved) => mcpBuilder.AddRoslynSentinelToolsAdvanced(services, resolved)))
            {
                return;
            }

            // Before any host is built: a server with no tools can't serve anything, and saying so
            // here names the missing flag instead of failing later inside DI.
            if (ServerStartupHelpers.HandleNoActiveTools(args, surface))
            {
                return;
            }

            Debug.WriteLine($"--- BUILD STAMP: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC ---");

            // ── Interactive pipe setup (must precede host build) ─────────────────
            var isInteractive = ServerHostSettings.InteractiveSetting.Read(StartupArgs.Parse(args), StartupSettings.EnvironmentReader).Value;
            System.IO.Pipelines.Pipe? c2sPipe = null;
            System.IO.Pipelines.Pipe? s2cPipe = null;
            Stream? interactiveServerInput = null;
            Stream? interactiveServerOutput = null;
            Stream? replWriteStream = null;
            Stream? replReadStream = null;
            if (isInteractive)
            {
                c2sPipe = new System.IO.Pipelines.Pipe();
                s2cPipe = new System.IO.Pipelines.Pipe();
                interactiveServerInput = c2sPipe.Reader.AsStream();
                interactiveServerOutput = s2cPipe.Writer.AsStream();
                replWriteStream = c2sPipe.Writer.AsStream();
                replReadStream = s2cPipe.Reader.AsStream();
            }

            // ── Logging (file-only -> stdout must stay clean for stdio transport) ─
            var logDirectory = ServerStartupHelpers.ParseLogDirectory(args);
            var runId = ServerStartupHelpers.ParseRunId(args);
            var stepId = ServerStartupHelpers.ParseStepId(args);
            var logPath = ServerStartupHelpers.ConfigureStdioLogging(logDirectory: logDirectory, runId: runId, stepId: stepId);
            ServerStartupHelpers.AttachCrashHandlers(logDirectory, runId, stepId);
            var stoppedByScriptDetails = ServerStartupHelpers.ReadAndConsumeStoppedByScriptMarker();

            // ── Host ─────────────────────────────────────────────────────────────
            // Plan startup_configuration_registry Q17: host builders get no args; settings are read through StartupSettings.
            var builder = Host.CreateApplicationBuilder([]);
            ServerStartupHelpers.EnableValidateOnBuild(builder);

            builder.Logging.ClearProviders();
            ServerStartupHelpers.RegisterSerilogLoggerFactory(builder.Services);

            try
            {
                builder.Services.AddRoslynSentinelHostOptions(operatingMode, HostTransport.Stdio, ServerStartupHelpers.ParseRespawn(args, "stdio"));
                builder.Services.AddRoslynSentinelEnginesBasic();
                builder.Services.AddRoslynSentinelEnginesAdvanced();
                builder.Services.AddCompilationWarmup();
                builder.Services.AddHostedService<IdleRestartMonitor>();
                builder.Services.AddRoslynSentinelLlmClient();
                builder.Services.AddSingleton(new StoppedByScriptMarker(
                    WasFound: stoppedByScriptDetails is not null, Details: stoppedByScriptDetails));

                var mcpBuilder = builder.Services.AddMcpServer();
                if (isInteractive)
                {
                    mcpBuilder.WithStreamServerTransport(interactiveServerInput!, interactiveServerOutput!);
                }
                else
                {
                    mcpBuilder.WithStdioServerTransport();
                }

                mcpBuilder.WithTasks(
                    new InMemoryMcpTaskStore(),
                    o => o.ExecutionModeSelector = TaskEnabledToolsHelper.SelectExecutionMode);

                mcpBuilder.AddRoslynSentinelToolsAdvanced(builder.Services, surface);

                using var host = builder.Build();
                var logger = host.Services.GetRequiredService<ILogger<ServerStdio>>();

                // --toolsets: switch the requested on-demand toolsets on before the host starts, so the client's first tools/list already has them.
                foreach (var warning in ServerStartupHelpers.ApplyStartupToolsets(host.Services, args))
                {
                    if (logger.IsEnabled(LogLevel.Warning))
                    {
                        logger.LogWarning("{ToolsetsWarning}", warning);
                    }
                }

                ServerStartupHelpers.SmokeResolveToolTypes(
                    host.Services,
                    ActiveToolTypes,
                    ServerStartupHelpers.ResolveActiveToolClasses(
                        activeModes, ToolClassRegistry.ModeToToolClasses, includeTools, excludeTools));

                PostStartupActions.Schedule(host.Services, solutionPath, baseRepoDirectory, modeArg, logger);
                ServerStartupHelpers.LogStartup<ServerStdio>(logger, logPath, activeModes, modeArg, includeTools, excludeTools, operatingMode);

                try
                {
                    if (isInteractive)
                    {
                        using var lifetimeCts = new CancellationTokenSource();
                        var hostTask = host.RunAsync(lifetimeCts.Token);
                        await ConsoleMode.RunReplAsync(
                            replWriteStream!, replReadStream!, lifetimeCts).ConfigureAwait(false);
                        await hostTask.ConfigureAwait(false);
                    }
                    else
                    {
                        await host.RunAsync().ConfigureAwait(false);
                    }

                    if (logger.IsEnabled(LogLevel.Information))
                    {
                        logger.LogInformation("Host shut down cleanly.");
                    }
                }
                catch (Exception runEx)
                {
                    if (logger.IsEnabled(LogLevel.Critical))
                    {
                        logger.LogCritical(runEx, "Host.RunAsync terminated with exception: {Message}", runEx.Message);
                    }
                    Debug.WriteLine($"[RoslynSentinel] FATAL: {runEx.Message}");
                    Debug.WriteLine(runEx.StackTrace);
                    throw;
                }
            }
            catch (Exception ex)
            {
                Serilog.Log.Fatal(ex, "Roslyn Sentinel failed to start.");
                Debug.WriteLine($"FATAL STARTUP ERROR: {ex.Message}");
                Debug.WriteLine(ex.StackTrace);
                throw;
            }
            finally
            {
                Serilog.Log.CloseAndFlush();
            }
        }
    }
}
