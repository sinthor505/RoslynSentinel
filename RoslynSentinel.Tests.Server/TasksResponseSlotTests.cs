using System.IO.Pipelines;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Extensions.Tasks;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Tests.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Pins that on the MCP tasks-extension path the call-tool filters see the typed response envelope:
/// a probe filter registered innermost (after <c>AddRoslynSentinelToolsAdvanced</c>) reads
/// <c>ToolCallContext.Current?.Response</c> once <c>next</c> returns. Setup mirrors
/// <see cref="McpTasksHarnessTests"/>; the call goes through <c>CallToolAsTaskAsync</c> and is polled to completion with <c>GetTaskAsync</c>,
/// so the probe runs on the real tasks path.
/// </summary>
[TestFixture]
public class TasksResponseSlotTests
{
    private IHost _host = null!;
    private McpClient _client = null!;

    private bool _probeRan;
    private string? _probeToolName;
    private IErrorItemsEnvelope? _probeEnvelope;

    private static readonly HashSet<string> ActiveModes = new(StringComparer.OrdinalIgnoreCase) { "Workspace" };

    [SetUp]
    public async Task SetUp()
    {
        _probeRan = false;
        _probeToolName = null;
        _probeEnvelope = null;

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
        mcpBuilder.AddRoslynSentinelToolsAdvanced(services, LegacyModeToolset.ForModes(ActiveModes));

        // Probe filter registered after the server's own filters, so it lands innermost (inside the
        // server's stage pipeline, where ToolCallContext.Current is set). It only reads state after next.
        mcpBuilder.WithRequestFilters(filters =>
            filters.AddCallToolFilter(next => new McpRequestHandler<CallToolRequestParams, CallToolResult>(
                async (context, cancellationToken) =>
                {
                    var result = await next(context, cancellationToken);
                    _probeRan = true;
                    _probeToolName = OperationContext.Current?.OperationName;
                    _probeEnvelope = ToolCallContext.Current?.Response;
                    return result;
                })));

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        _host = hostBuilder.Build();
        _ = _host.RunAsync();

        var clientTransport = new StreamClientTransport(
            serverInput: clientToServer.Writer.AsStream(),
            serverOutput: serverToClient.Reader.AsStream(),
            loggerFactory: NullLoggerFactory.Instance);

        _client = await McpClient.CreateAsync(clientTransport, cancellationToken: TestContext.CurrentContext.CancellationToken);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _client.DisposeAsync();
        await _host.StopAsync();
        _host.Dispose();

        _probeRan = false;
        _probeToolName = null;
        _probeEnvelope = null;
    }

    [Test]
    public async Task TaskRun_StagesSeeTheEnvelope()
    {
        // AnalyzerRules is task-eligible (TaskEnabledToolsHelper.Names). The IsTask assert below is what
        // proves this call really took the tasks path, not a synchronous one.
        Assert.That(TaskEnabledToolsHelper.Names, Contains.Item("AnalyzerRules"));

        var requestParams = new CallToolRequestParams
        {
            Name = "AnalyzerRules",
            Arguments = ToArguments(new Dictionary<string, object?> { ["reason"] = "test message", ["action"] = "list", ["delaySeconds"] = 1 }),
        };

        // Exactly one tool call. The probe fields are only read once the task reports completed.
        var augmented = await _client.CallToolAsTaskAsync(requestParams, TestContext.CurrentContext.CancellationToken);
        Assert.That(augmented.IsTask, Is.True);

        var taskId = augmented.TaskCreated!.TaskId;

        // Poll until the task reaches a terminal state, with a 20 s deadline. The probe filter sets its
        // fields before the task is reported completed, so reading them after CompletedTaskResult is safe.
        var deadline = DateTime.UtcNow.AddSeconds(20);
        GetTaskResult status;
        do
        {
            status = await _client.GetTaskAsync(taskId, TestContext.CurrentContext.CancellationToken);
            if (status is CompletedTaskResult or FailedTaskResult or CancelledTaskResult)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), TestContext.CurrentContext.CancellationToken);
        }
        while (DateTime.UtcNow < deadline);

        Assert.That(status, Is.InstanceOf<CompletedTaskResult>());

        Assert.That(_probeRan, Is.True);
        Assert.That(_probeToolName, Is.EqualTo("AnalyzerRules"));
        Assert.That(_probeEnvelope, Is.Not.Null);
        Assert.That(_probeEnvelope!.IsError, Is.False);
    }

    private static IDictionary<string, JsonElement> ToArguments(IDictionary<string, object?> arguments) =>
        arguments.ToDictionary(kvp => kvp.Key, kvp => JsonSerializer.SerializeToElement(kvp.Value));
}
