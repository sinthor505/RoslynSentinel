using System.IO.Pipelines;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.ErrorPolicy;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Pipeline check for the error-policy side channel: a real <c>InspectSymbol</c> miss over the
/// MCP client/server pair gets the <c>SymbolNotFound.Lookup</c> pointer as a trailing text block in
/// pointer mode, and no trailing block in off mode. Uses <c>FakeWorkspaceManager</c>
/// with an in-memory Probe.cs project, no tasks and no LLM client.
/// </summary>
// ErrorPolicyOptions is static process state: Configure() runs in SetUp and resets to off in TearDown,
// so this fixture must not run in parallel with other tests that depend on it.
[TestFixture]
[NonParallelizable]
public class ErrorPolicySymbolNotFoundPipelineTests
{
    private IHost _host = null!;
    private McpClient _client = null!;
    private bool _hostRunning;

    // "Workspace" enables SymbolNavigationTools, which declares the real InspectSymbol tool.
    private static readonly HashSet<string> ActiveModes = new(StringComparer.OrdinalIgnoreCase) { "Workspace" };

    [SetUp]
    public async Task SetUp()
    {
        // Per-test temp directory standing in for the solution directory; no MSBuild load, no sample copy.
        _solutionDirectory = Path.Combine(Path.GetTempPath(), "ErrorPolicySymbolNotFoundPipelineTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_solutionDirectory, "ContosoOrders.Core"));
        File.WriteAllText(Path.Combine(_solutionDirectory, "ContosoOrders.Core", "Probe.cs"), ProbeSource);
        await StartHostAsync("pointer");
    }

    // Minimal in-memory document; Run's arrow clause is the node the symbol lookup misses on.
    private static readonly string ProbeSource = "namespace ContosoOrders.Core;" + Environment.NewLine + "public class Probe { public int Run() => 1; }" + Environment.NewLine;

    private string _solutionDirectory = null!;

    [TearDown]
    public async Task TearDown()
    {
        await StopHostAsync();
        ErrorPolicyOptions.Configure(new[] { "--error-policy-mode=off" });
        try
        {
            Directory.Delete(_solutionDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort temp cleanup; a lingering handle must not fail the test.
        }
    }

    [Test]
    public async Task InspectSymbol_MissingSymbol_InPointerMode_AppendsSymbolNotFoundLookupPointer()
    {
        var result = await CallMissingSymbolInspectAsync();

        Assert.That(result.IsError, Is.True, "A missing symbol must come back as an error result.");

        var textBlocks = result.Content.OfType<TextContentBlock>().ToList();
        Assert.That(result.Content.Count, Is.EqualTo(2), "Pointer mode should add exactly one trailing text block to the error.");
        Assert.That(textBlocks, Has.Count.EqualTo(2));

        using var first = JsonDocument.Parse(textBlocks[0].Text);
        Assert.That(first.RootElement.GetProperty("errorData").GetProperty("errorCode").GetString(), Is.EqualTo(FailureCode.NotFound));

        Assert.That(
            textBlocks[1].Text,
            Is.EqualTo(ErrorPolicyFilter.PointerText(ErrorPolicyKey.SymbolNotFoundLookup)),
            "The trailing block should be the SymbolNotFound.Lookup pointer text.");
    }

    [Test]
    public async Task InspectSymbol_MissingSymbol_InOffMode_HasNoTrailingBlock()
    {
        await StopHostAsync();
        await StartHostAsync("off");

        var result = await CallMissingSymbolInspectAsync();

        Assert.That(result.IsError, Is.True, "A missing symbol must come back as an error result.");
        Assert.That(result.Content.Count, Is.EqualTo(1), "Off mode must not add a trailing text block.");

        // The error must be the real symbol miss, not some other failure that also yields one block.
        using var body = JsonDocument.Parse(result.Content.OfType<TextContentBlock>().Single().Text);
        Assert.That(body.RootElement.GetProperty("errorData").GetProperty("errorCode").GetString(), Is.EqualTo(FailureCode.NotFound));
    }

    private async Task StartHostAsync(string errorPolicyMode)
    {
        // Configure before the services are built: the error-policy filter is registered at build time, based on Mode.
        ErrorPolicyOptions.Configure(new[] { $"--error-policy-mode={errorPolicyMode}" });

        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();
        services.AddRoslynSentinelEnginesAdvanced();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsAdvanced(services, LegacyModeToolset.ForModes(ActiveModes));
        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        _host = hostBuilder.Build();
        var workspaceManager = _host.Services.GetRequiredService<IWorkspaceManager>();
        var projectDirectory = Path.Combine(_solutionDirectory, "ContosoOrders.Core");
        workspaceManager.SolutionPath = Path.Combine(_solutionDirectory, "ContosoOrders.sln");
        workspaceManager.SetTestSolution(RoslynSentinel.Tests.TestSolutionBuilder.CreateSolutionWithProject(
            "ContosoOrders.Core", Path.Combine(projectDirectory, "ContosoOrders.Core.csproj"),
            new[] { ("Probe.cs", ProbeSource, Path.Combine(projectDirectory, "Probe.cs")) }));
        _ = _host.RunAsync();
        _hostRunning = true;

        var clientTransport = new StreamClientTransport(
            serverInput: clientToServer.Writer.AsStream(),
            serverOutput: serverToClient.Reader.AsStream(),
            loggerFactory: NullLoggerFactory.Instance);

        _client = await McpClient.CreateAsync(clientTransport, cancellationToken: TestContext.CurrentContext.CancellationToken);
    }

    private async Task StopHostAsync()
    {
        if (!_hostRunning)
        {
            return;
        }

        _hostRunning = false;
        await _client.DisposeAsync();
        await _host.StopAsync();
        _host.Dispose();
    }

    // "=> 1" matches the arrow clause of Run, which has no symbol: InspectSymbol answers NotFound with the "symbol" missing-target kind.
    private async Task<CallToolResult> CallMissingSymbolInspectAsync()
    {
        var arguments = new Dictionary<string, object?>
        {
            ["reason"] = "error-policy pipeline check for a missing symbol",
            ["filePath"] = Path.Combine(_solutionDirectory, "ContosoOrders.Core", "Probe.cs"),
            ["contextSnippet"] = "=> 1",
            ["aspect"] = "info",
        };

        return await _client.CallToolAsync(
            "InspectSymbol",
            arguments!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);
    }
}
