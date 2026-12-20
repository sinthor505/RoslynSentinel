// Coverage for plan_json_toolset_definitions.md Step 10c: the startup surface flags (--toolset, --toolset-file, --tools)
// resolve through ToolSurfaceSettings, two surface flags halt the server, the legacy --mode list is a union, and
// excluded names stay locked at runtime. Each test drives StartupSettings.ConfigureAll, which overwrites the
// process-wide statics ToolSurfaceSettings.Resolved and StartupSettings.LastReport, so the fixture is not parallel.
using System.IO.Pipelines;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[NonParallelizable] // ConfigureAll overwrites ToolSurfaceSettings.Resolved and StartupSettings.LastReport (process-wide statics).
[Category("ToolSurfaceArgs")]
public class ToolSurfaceArgsTests
{
    private const string Status = ToolSurfaceNames.StatusTool;
    private const string ToolSearch = ToolSurfaceNames.SearchTool;

    [TearDown]
    public void TearDown()
    {
        // Same reset as McpServerStatusWireSizeTests: an empty ConfigureAll re-runs ResolveSurface with nothing in scope.
        StartupSettings.ConfigureAll([], Array.Empty<StartupSetting>(), SettingScope.None, haltOnErrors: false);
    }

    [Test]
    public async Task Tools_ServesExactlyThoseAndStatus()
    {
        var report = Configure(["--tools=ReadFile,GetFileOutline"]);

        Assert.That(report.Halted, Is.False);
        Assert.That(ToolSurfaceSettings.Resolved, Is.Not.Null);
        var served = await ServedNamesAsync(ResolvedOrHalted());
        Assert.That(served, Is.EquivalentTo(new[] { "ReadFile", "GetFileOutline", Status, ToolSearch }));
    }

    [Test]
    public async Task TwoSurfaceFlags_IsProblem_AndHalts()
    {
        var report = Configure(["--toolset=claude-lean", "--tools=ReadFile"]);

        Assert.That(report.Halted, Is.True);
        Assert.That(report.Problems.Select(p => p.Kind), Has.Some.EqualTo(ConfigurationProblemKind.PostConfigure));
        Assert.That(ToolSurfaceSettings.Resolved, Is.Null);
        var served = await ServedNamesAsync(ResolvedOrHalted());
        Assert.That(served, Is.EquivalentTo(new[] { Status, ToolSearch }));
    }

    [Test]
    public async Task ToolsetFile_ExtendsAndExclude()
    {
        var path = Path.Combine(Path.GetTempPath(), $"toolset-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{"name":"surface-test","extends":["claude-lean"],"exclude":["GetDiagnostics"]}""");

            var report = Configure([$"--toolset-file={path}"]);

            Assert.That(report.Halted, Is.False);
            var served = await ServedNamesAsync(ResolvedOrHalted());
            Assert.That(served, Is.EquivalentTo(ClaudeLeanModeTests.CoreTools.Where(n => n != "GetDiagnostics")));
            Assert.That(served, Does.Not.Contain("GetDiagnostics"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task ModeList_IsUnion()
    {
        var report = Configure(["--mode=claude-lean,subagenteval"]);

        Assert.That(report.Halted, Is.False);
        var served = await ServedNamesAsync(ResolvedOrHalted());
        Assert.That(served, Is.SupersetOf(ClaudeLeanModeTests.CoreTools));
        Assert.That(served, Does.Contain("SubAgentEval"));
    }

    [Test]
    public void ModeList_WithClaudeLean_RegistersToolsetControlDependencies()
    {
        // IKnownToolClassNames is registered by the same claude-lean block as the tab toolset store, which itself needs
        // --tab-state-dir on the real process command line, so this service is the observable proxy.
        var report = Configure(["--mode=claude-lean, subagenteval"]);
        Assert.That(report.Halted, Is.False);
        var services = new ServiceCollection();

        services.AddMcpServer().AddRoslynSentinelToolsAdvanced(services, ResolvedOrHalted());

        Assert.That(services.Any(d => d.ServiceType == typeof(IKnownToolClassNames)), Is.True);
    }

    [Test]
    public void UnknownToolset_HasCandidates()
    {
        var report = Configure(["--toolset=claude-lea"]);

        Assert.That(report.Halted, Is.True);
        Assert.That(report.Problems.SelectMany(p => p.Candidates ?? []), Does.Contain("claude-lean"));
    }

    [Test]
    public void UnknownMode_StaysAWarning()
    {
        var report = Configure(["--mode=Refactoring"]);

        // Q26: an unknown --mode name is a warning on the legacy path, not a configuration problem.
        Assert.That(report.Halted, Is.False);
        Assert.That(ToolSurfaceSettings.Resolved, Is.Not.Null);
    }

    [Test]
    public async Task SubAgentChildToolset_LocksSubAgent()
    {
        Configure(["--toolset=subagent-child"]);

        var change = ControllerFor(ResolvedOrHalted()).ApplyNames(["SubAgent", "WriteFile"], true);

        Assert.That(change.Refused, Is.EquivalentTo(new[] { "SubAgent", "WriteFile" }));
        Assert.That(change.Changed, Is.False);
        await Task.CompletedTask;
    }

    [Test]
    public void LegacyExcludeAndHide_AreLocked()
    {
        Configure(["--mode=claude-lean", "--exclude-tools=SubAgentTools,SubAgentEvalTools", "--hide-tools=WriteFile"]);

        var change = ControllerFor(ResolvedOrHalted()).ApplyNames(["SubAgent", "WriteFile"], true);

        Assert.That(change.Refused, Is.EquivalentTo(new[] { "SubAgent", "WriteFile" }));
        Assert.That(change.Changed, Is.False);
    }

    [TestCase(SettingScope.Server | SettingScope.ServerStdio)]
    [TestCase(SettingScope.Server)]
    public async Task ResolveSurface_RunsUnderStdioAndHttpScopes(SettingScope scope)
    {
        var report = Configure(["--toolset=claude-lean"], scope);

        Assert.That(report.Halted, Is.False);
        Assert.That(ToolSurfaceSettings.Resolved, Is.Not.Null, "ResolveSurface must run for each host's scope");
        var served = await ServedNamesAsync(ResolvedOrHalted());
        Assert.That(served, Is.EquivalentTo(ClaudeLeanModeTests.CoreTools));
    }

    // Same call as the hosts (ServerStdio.Startup and ServerHttp.Startup) with the given scope.
    private static ConfigurationReport Configure(IReadOnlyList<string> args, SettingScope scope = SettingScope.Server | SettingScope.ServerStdio)
        => StartupSettings.ConfigureAll(args, typeof(ServerStdio).Assembly, scope);

    // The hosts serve the halted surface when resolution failed (ServerStdio.cs:46).
    private static ToolsetResolveResult ResolvedOrHalted() => ToolSurfaceSettings.Resolved ?? ServerStartupHelpers.HaltedSurface();

    // A controller over the resolved surface's enabled and locked names, as the startup registration builds it.
    private static ToolSurfaceController ControllerFor(ToolsetResolveResult surface)
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var registry = new ToolRegistry(services, [new ToolSurfaceStartupRequest(DeclaredToolCatalog.Instance.ToolClassTypes.ToArray())]);
        var filter = new ToolSurfaceFilter(surface.EnabledToolNames, surface.LockedToolNames);
        var collection = new McpServerPrimitiveCollection<McpServerTool>();
        var options = Options.Create(new McpServerOptions { ToolCollection = collection });
        return new ToolSurfaceController(options, registry: registry, filter: filter);
    }

    // Builds an in-process host from the surface and lists its tools over the MCP wire (ClaudeLeanModeTests.ListToolNamesAsync shape).
    private static async Task<string[]> ServedNamesAsync(ToolsetResolveResult surface)
    {
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();
        services.AddRoslynSentinelEnginesAdvanced();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsAdvanced(services, surface);

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        using var host = hostBuilder.Build();
        var hostRun = host.RunAsync();

        var clientTransport = new StreamClientTransport(
            serverInput: clientToServer.Writer.AsStream(),
            serverOutput: serverToClient.Reader.AsStream(),
            loggerFactory: NullLoggerFactory.Instance);

        await using var client = await McpClient.CreateAsync(clientTransport, cancellationToken: TestContext.CurrentContext.CancellationToken);
        var tools = await client.ListToolsAsync(cancellationToken: TestContext.CurrentContext.CancellationToken);
        var names = tools.Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        await host.StopAsync();
        await hostRun;
        return names;
    }
}
