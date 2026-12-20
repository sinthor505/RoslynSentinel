using System.IO.Pipelines;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Extensions.Tasks;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Harness;
using RoslynSentinel.Tools.Advanced;

namespace RoslynSentinel.Tests.ModelEval;

// Both chain tests and the transcript-resume tests use this so the resume environment matches.
// The shipped eval-lean toolset is the default; ROSLYNSENTINEL_MODELEVAL_TOOLSET=full opts out to eval-full.
// Neither serves the git/project tools or WriteFile/ApplyDiff/ApplyUnifiedDiff: they are useless on a temp
// fixture and cost schema tokens.
public static class ChainEvalToolSurface
{
    /// <summary>Environment variable that selects the tool surface: "full" selects the full surface; unset, empty, "lean" or any other value selects lean.</summary>
    public const string ToolsetEnvVar = "ROSLYNSENTINEL_MODELEVAL_TOOLSET";

    /// <summary>The tools the lean ModelEval surface offers: the resolved <c>eval-lean</c> toolset.</summary>
    public static readonly IReadOnlyList<string> LeanAllowList =
        [.. ModelEvalSurface.Resolve(ToolSurfaceNames.EvalLean).EnabledToolNames];

    /// <summary>True only for "full" (trimmed, case-insensitive). Every other value, including null, selects lean.</summary>
    public static bool IsFullValue(string? value) => value?.Trim().Equals("full", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>True for every value except "full" (so null, empty and unknown values select lean).</summary>
    public static bool IsLeanValue(string? value) =>
        !IsFullValue(value);

    /// <summary>The shipped toolset a <see cref="ToolsetEnvVar"/> value selects: <c>eval-full</c> for "full", else <c>eval-lean</c>.</summary>
    public static string BaseToolsetName(string? value) =>
        IsFullValue(value) ? ToolSurfaceNames.EvalFull : ToolSurfaceNames.EvalLean;

    /// <summary>Writes the run log's "Tool surface:" line for a <see cref="ToolsetEnvVar"/> value.</summary>
    public static void LogSurface(string? value) =>
        TestContext.Out.WriteLine(
            IsFullValue(value)
                ? "Tool surface: full (opted out with ROSLYNSENTINEL_MODELEVAL_TOOLSET=full)"
                : $"Tool surface: lean ({LeanAllowList.Count} tools)");
}

/// <summary>
/// Checks the tool list that <see cref="ChainEvalToolSurface"/> produces, through the real in-process MCP server.
/// No LM Studio needed.
/// </summary>
[TestFixture]
public class ChainEvalToolSurfaceTests
{
    private IHost _host = null!;
    private McpClient _mcpClient = null!;

    [SetUp]
    public async Task SetUp()
    {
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
        var toolsetValue = Environment.GetEnvironmentVariable(ChainEvalToolSurface.ToolsetEnvVar);
        mcpBuilder.AddRoslynSentinelToolsAdvanced(
            services,
            ModelEvalSurface.Resolve(ChainEvalToolSurface.BaseToolsetName(toolsetValue)));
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

        _mcpClient = await McpClient.CreateAsync(
            clientTransport, cancellationToken: TestContext.CurrentContext.CancellationToken);
    }

    [TearDown]
    public async Task TearDown()
    {
        if (_mcpClient is not null)
        {
            await _mcpClient.DisposeAsync();
        }

        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }
    }

    [Test]
    public async Task OfferedTools_HaveNoDeleteFileWriteFileGitOrProjectTools()
    {
        var tools = await _mcpClient.ListToolsAsync(cancellationToken: TestContext.CurrentContext.CancellationToken);
        var names = tools.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(names, Does.Not.Contain("DeleteFile"), "DeleteFile must be hidden");
            Assert.That(names, Does.Contain("ReplaceSnippet"), "ReplaceSnippet must be offered");
            Assert.That(names, Does.Contain("Member"), "Member must be offered");
            Assert.That(names, Does.Contain("GetFileOutline"), "GetFileOutline must be offered");
            Assert.That(names, Does.Contain("RenameSymbol"), "RenameSymbol must be offered");

            Assert.That(names, Does.Not.Contain("WriteFile"), "WriteFile must be hidden");
            Assert.That(names, Does.Not.Contain("ApplyDiff"), "ApplyDiff must be hidden");
            Assert.That(names, Does.Not.Contain("ApplyUnifiedDiff"), "ApplyUnifiedDiff must be hidden");
            Assert.That(names, Does.Not.Contain("Git"), "Git must be hidden");
            Assert.That(names, Does.Not.Contain("GitRemote"), "GitRemote must be hidden");
            Assert.That(names, Does.Not.Contain("ListWorkspaceSolutions"), "ListWorkspaceSolutions must be hidden");
            Assert.That(names, Does.Not.Contain("LoadSolution"), "LoadSolution must be hidden");
            Assert.That(names, Does.Not.Contain("CreateProject"), "CreateProject must be hidden");
            Assert.That(names, Does.Not.Contain("SplitProjectByFolder"), "SplitProjectByFolder must be hidden");
            Assert.That(names, Does.Not.Contain("AnalyzerRules"), "AnalyzerRules must be hidden");
            Assert.That(names, Does.Not.Contain("McpServerStatus"), "McpServerStatus must be hidden");
            Assert.That(names, Does.Not.Contain("McpToolSearch"), "McpToolSearch must be hidden");
        }
    }
}
