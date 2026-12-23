using System.IO.Pipelines;
using System.Reflection;
using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Common.NotFound;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// T6 (plan_navigation_typed_facts Step 3): a plain DTO that implements <see cref="IHasFacts"/>, returned by a tool built
/// through the replicated factory, reaches the wire with its facts rendered as <c>hints</c> (PlainReturn.Wrap,
/// SentinelCallToolResult.Facts, RenderingResultMarshaller). Asserts the structure of the rendered hint, never wording.
/// </summary>
[TestFixture]
[Category("SentinelToolFactory")]
[NonParallelizable] // the result marshaller mode is a process-wide environment variable
public sealed class PlainResultFactsTests
{
    private const string ProbeToolName = "PlainFactsProbe";
    private const string FilePath = "Order.cs";

    private string? _previousMarshallerMode;

    [SetUp]
    public void SetUp()
    {
        _previousMarshallerMode = Environment.GetEnvironmentVariable(ResultMarshallerOptions.EnvVarName);
        Environment.SetEnvironmentVariable(ResultMarshallerOptions.EnvVarName, "on");
    }

    [TearDown]
    public void TearDown() => Environment.SetEnvironmentVariable(ResultMarshallerOptions.EnvVarName, _previousMarshallerMode);

    [Test]
    public async Task PlainResultWithFacts_RendersHints()
    {
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();
        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();
        var mcp = services.AddMcpServer();
        mcp.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcp.AddRoslynSentinelToolsBasic(services, LegacyModeToolset.ForModes(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Workspace" }));
        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        MethodInfo method = typeof(PlainFactsProbeTools).GetMethod(nameof(PlainFactsProbeTools.Probe))!;
        services.AddSingleton<McpServerTool>(sp =>
        {
            McpServerTool tool = McpToolSchemaPatcher.CreateSentinelTool(method, typeof(PlainFactsProbeTools), sp);
            tool.ProtocolTool.Name = ProbeToolName;
            return tool;
        });

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        using var host = hostBuilder.Build();
        _ = host.RunAsync();

        try
        {
            var transport = new StreamClientTransport(
                clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream(), loggerFactory: NullLoggerFactory.Instance);
            await using var client = await McpClient.CreateAsync(transport, cancellationToken: TestContext.CurrentContext.CancellationToken);

            CallToolResult result = await client.CallToolAsync(
                ProbeToolName,
                new Dictionary<string, object?>(),
                cancellationToken: TestContext.CurrentContext.CancellationToken);

            Assert.That(result.IsError, Is.Not.True);
            JsonNode envelope = JsonNode.Parse(result.Content.OfType<TextContentBlock>().Single().Text)!;
            JsonArray? hints = envelope["hints"]?.AsArray();
            Assert.That(hints, Is.Not.Null, "the fact of a plain result is rendered into hints");
            Assert.That(hints!, Has.Count.EqualTo(1));
            Assert.That(hints[0]!["kind"]!.GetValue<string>(), Is.EqualTo("NextCall"));
            Assert.That(hints[0]!["tool"]!.GetValue<string>(), Is.Not.Empty);
            Assert.That(hints[0]!["arguments"]!["filePath"]!.GetValue<string>(), Is.EqualTo(FilePath));
        }
        finally
        {
            await host.StopAsync();
        }
    }

    /// <summary>Plain result with no envelope: its facts are the only way a hint can reach the caller.</summary>
    public sealed class PlainFactsDto : IHasFacts
    {
        public string Text { get; init; } = string.Empty;

        [System.Text.Json.Serialization.JsonIgnore]
        public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
    }

    /// <summary>Probe tool class; carries no tool attribute so McpServerStatus never lists it.</summary>
    public static class PlainFactsProbeTools
    {
        public static PlainFactsDto Probe() => new()
        {
            Text = "plain",
            Facts = [new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, FilePath)],
        };
    }
}
