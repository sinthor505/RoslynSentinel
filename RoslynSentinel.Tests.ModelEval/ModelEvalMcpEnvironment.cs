using System.IO.Pipelines;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Extensions.Tasks;
using ModelContextProtocol.Protocol;

using RoslynSentinel.AgentLoop;
using RoslynSentinel.Common.Llm;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tests.Harness;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Core.WorkspaceManagement;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.ModelEval;

/// <summary>
/// Stages files into a freshly built world. Receives the fixture on disk, the in-process server's workspace manager
/// and the caller's cancellation token.
/// </summary>
internal delegate Task ModelEvalStaging(
    RoslynSentinel.Tests.TestSolutionFixture fixture,
    IWorkspaceManager workspaceManager,
    CancellationToken cancellationToken);

/// <summary>
/// One isolated world for a live-model run: a fixture on disk, an in-process MCP server (Advanced engines, the
/// <see cref="ChainEvalToolSurface"/> tool surface) on two pipes, a generic host carrying the LM Studio agent client and an
/// agent.log in the sample directory, an MCP client on the other end of the pipes, and the agent client from DI.
/// <see cref="DisposeAsync"/> disposes the client, stops and disposes the host, then disposes the fixture (unless the
/// fixture was borrowed, see <see cref="CreateAsync"/>).
/// </summary>
internal sealed class ModelEvalMcpEnvironment : IAsyncDisposable
{
    private IHost? _host;
    private McpClient? _client;
    private RoslynSentinel.Tests.TestSolutionFixture? _fixture;
    private bool _ownsFixture;
    private LmStudioAgentClient? _agentClient;

    private ModelEvalMcpEnvironment()
    {
    }

    public IHost Host => _host!;

    public McpClient Client => _client!;

    /// <summary>Resolved on first use, so a world built only to list tools needs no model name.</summary>
    public LmStudioAgentClient AgentClient => _agentClient ??= _host!.Services.GetRequiredService<LmStudioAgentClient>();

    public RoslynSentinel.Tests.TestSolutionFixture Fixture => _fixture!;

    public string SolutionDirectory => _fixture!.SolutionDirectory;

    /// <summary>
    /// Builds the world. <paramref name="beforeLoad"/> runs after the host is running but before the solution is loaded, so
    /// the server never sees its writes (a golden checkout). <paramref name="afterLoad"/> runs after the solution is loaded,
    /// through the workspace manager (staged files, a baseline test run), and before the MCP client is created.
    /// <paramref name="configureToolSurface"/> replaces the default tool registration
    /// (<c>AddRoslynSentinelToolsAdvanced</c> with the <see cref="ChainEvalToolSurface"/> base toolset) when a run
    /// needs another surface or request filters; it is called at the same point in the builder chain.
    /// <paramref name="borrowedFixture"/>, when non-null, is used instead of a new fixture (<paramref name="restorePackages"/>
    /// is then ignored) and is NOT disposed by <see cref="DisposeAsync"/>: the caller owns it and disposes it itself, so
    /// several worlds can be built in turn over the same on-disk solution.
    /// <paramref name="fullToolSchema"/> false (default) hides validateOnApply from every tool schema the world lists and refuses validateOnApply:false;
    /// true offers the full schema. <c>SchemaOptions.Profile</c> is deliberately untouched.
    /// <paramref name="loadSolution"/> false is for tests that only list tools or exercise request filters: the in-memory fake
    /// manager replaces the real one and no solution is loaded (<paramref name="afterLoad"/> must then be null).
    /// If any step throws, the partly built world is disposed before the exception propagates.
    /// </summary>
    public static async Task<ModelEvalMcpEnvironment> CreateAsync(
        string sampleDirectory,
        bool restorePackages,
        ModelEvalStaging? beforeLoad,
        ModelEvalStaging? afterLoad,
        CancellationToken cancellationToken,
        Action<IMcpServerBuilder, IServiceCollection>? configureToolSurface = null,
        RoslynSentinel.Tests.TestSolutionFixture? borrowedFixture = null,
        bool fullToolSchema = false,
        bool loadSolution = true)
    {
        if (!loadSolution && afterLoad is not null)
        {
            throw new ArgumentException("afterLoad needs a loaded solution (loadSolution: true).", nameof(afterLoad));
        }

        var environment = new ModelEvalMcpEnvironment();
        try
        {
            await environment.InitializeAsync(sampleDirectory, restorePackages, beforeLoad, afterLoad, configureToolSurface, borrowedFixture, fullToolSchema, loadSolution, cancellationToken);
            return environment;
        }
        catch
        {
            await environment.DisposeAsync();
            throw;
        }
    }

    private async Task InitializeAsync(
        string sampleDirectory,
        bool restorePackages,
        ModelEvalStaging? beforeLoad,
        ModelEvalStaging? afterLoad,
        Action<IMcpServerBuilder, IServiceCollection>? configureToolSurface,
        RoslynSentinel.Tests.TestSolutionFixture? borrowedFixture,
        bool fullToolSchema,
        bool loadSolution,
        CancellationToken cancellationToken)
    {
        // restorePackages: ContosoOrders.Tests needs restore assets or a solution-scope build reports CS0246 for every Xunit file
        _ownsFixture = borrowedFixture is null;
        _fixture = borrowedFixture ?? new RoslynSentinel.Tests.TestSolutionFixture(restorePackages);

        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();
        services.AddRoslynSentinelEnginesAdvanced();
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.WithTasks(
            new InMemoryMcpTaskStore(),
            o => o.ExecutionModeSelector = TaskEnabledToolsHelper.SelectExecutionMode);
        // Hidden-parameter rules (the ParameterSurface registered below), the hint catalog's hidden map and the validator
        // schema cache are per host or per tool-surface snapshot, so a later world needs no reset; SchemaOptions is still
        // process-static. Tools are built lazily at host start, so these registrations stay before the host starts.
        // ConfigureHiddenParameters used to replace the explicit (--hide-params) set, so the EnvOrFlag layer is dropped and
        // the Profile layer kept; fullToolSchema adds no rule. Exactly the old effective list (R6).
        var rules = RoslynSentinel.Server.Advanced.ToolSurface.ToolParameterSurfaceOptions.FromStartup().Visibility
            .Where(r => r.Source != RoslynSentinel.Server.Advanced.ToolSurface.ParameterRuleSource.EnvOrFlag).ToList();
        if (!fullToolSchema)
            rules.Add(new RoslynSentinel.Server.Advanced.ToolSurface.ParameterVisibilityRule(null, "validateOnApply", RoslynSentinel.Server.Advanced.ToolSurface.ParameterVisibility.Hide, RoslynSentinel.Server.Advanced.ToolSurface.ParameterRuleSource.Harness, "ModelEvalMcpEnvironment"));
        // Deliberately not restored afterwards: a toolset enabled later in the same world builds tools with the same setting (this singleton lives as long as the world's host).
        services.AddSingleton(new RoslynSentinel.Server.Advanced.ToolSurface.ParameterSurface(new RoslynSentinel.Server.Advanced.ToolSurface.ToolParameterSurfaceOptions(rules)));

        if (configureToolSurface is null)
        {
            var toolsetValue = Environment.GetEnvironmentVariable(ChainEvalToolSurface.ToolsetEnvVar);
            ChainEvalToolSurface.LogSurface(toolsetValue);
            mcpBuilder.AddRoslynSentinelToolsAdvanced(
                services, ModelEvalSurface.Resolve(ChainEvalToolSurface.BaseToolsetName(toolsetValue)));
        }
        else
        {
            configureToolSurface(mcpBuilder, services);
        }

        if (!loadSolution)
        {
            // Registered after the tool surface: the last registration wins.
            services.AddWorkspaceRoles(RoslynSentinel.Tests.Fakes.FakeWorkspaceManager.ReadWrite());
        }

        var hostBuilder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        hostBuilder.Services.AddLmStudioAgentClient(client =>
        {
            client.BaseAddress = new Uri(LlmOptions.BaseUrl.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(Math.Max(LlmOptions.TimeoutSeconds * 4, 600));
        });
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        hostBuilder.Logging.AddProvider(new FlushingFileLoggerProvider(Path.Combine(sampleDirectory, "agent.log")));

        _host = hostBuilder.Build();
        _ = _host.RunAsync(CancellationToken.None); // stopped by DisposeAsync, not by the test's token

        var workspaceManager = _host.Services.GetRequiredService<IWorkspaceManager>();
        if (beforeLoad is not null)
        {
            await beforeLoad(_fixture, workspaceManager, cancellationToken);
        }

        if (loadSolution)
        {
            await workspaceManager.LoadSolutionAsync(_fixture.SolutionPath, cancellationToken);
            await RecordedRestore.ForAsync(_fixture.SolutionPath);
        }

        if (afterLoad is not null)
        {
            await afterLoad(_fixture, workspaceManager, cancellationToken);
        }

        var clientTransport = new StreamClientTransport(
            serverInput: clientToServer.Writer.AsStream(),
            serverOutput: serverToClient.Reader.AsStream(),
            loggerFactory: NullLoggerFactory.Instance);
        _client = await McpClient.CreateAsync(clientTransport, cancellationToken: cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_client is not null)
        {
            await _client.DisposeAsync();
        }

        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }

        if (_ownsFixture)
        {
            _fixture?.Dispose();
        }
    }
}
