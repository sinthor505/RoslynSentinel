using System.IO.Pipelines;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Extensions.Tasks;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Harness;
using RoslynSentinel.Tools.Advanced;

namespace RoslynSentinel.Tests.ModelEval;

/// <summary>
/// Covers the lean arm of <see cref="ChainEvalToolSurface"/>, the default (ROSLYNSENTINEL_MODELEVAL_TOOLSET=full opts out).
/// Passes the toolset value as an argument so no environment variable is mutated.
/// </summary>
[TestFixture]
public class ChainEvalToolSurfaceLeanTests
{
    private static readonly string[] FullSurfaceExcludedNames =
    [
        "AnalyzerRules", "McpServerStatus", "McpToolSearch", "WriteFile", "ApplyDiff", "ApplyUnifiedDiff", "Git", "GitRemote",
        "ListWorkspaceSolutions", "LoadSolution", "CreateProject", "SplitProjectByFolder",
    ];

    private static System.Reflection.Assembly[] ToolAssemblies() =>
    [
        typeof(RoslynSentinel.Tools.Basic.WorkspaceTools).Assembly,
        typeof(RoslynSentinel.Tools.Core.ToolCall).Assembly,
        typeof(RoslynSentinel.Server.Advanced.DeclaredToolCatalog).Assembly,
        typeof(RoslynSentinel.Tools.Advanced.AsyncifyTools).Assembly,
        typeof(RoslynSentinel.Tools.SubAgent.SubAgentTools).Assembly,
        typeof(RoslynSentinel.Tools.Experimental.CodeTransformTools).Assembly,
    ];

    private static HashSet<string> DiscoveredToolNames() =>
        McpToolSchemaPatcher.DiscoverToolMethods(ToolAssemblies())
            .Select(t => t.ToolName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static ToolsetResolveResult Surface(string? value) =>
        ModelEvalSurface.Resolve(ChainEvalToolSurface.BaseToolsetName(value));

    [Test]
    public void Default_UnsetEmptyLeanAndUnknownValues_SelectEvalLean()
    {
        foreach (var value in new string?[] { null, "", "lean", "bogus" })
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(ChainEvalToolSurface.BaseToolsetName(value), Is.EqualTo(ToolSurfaceNames.EvalLean), $"value '{value}'");
                Assert.That(ChainEvalToolSurface.IsLeanValue(value), Is.True, $"value '{value}'");
            }
        }
    }

    [Test]
    public void Full_ValuesSelectEvalFull_WhichLocksTheExcludedNames()
    {
        foreach (var value in new[] { "full", "FULL", " full " })
        {
            var surface = Surface(value);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(ChainEvalToolSurface.BaseToolsetName(value), Is.EqualTo(ToolSurfaceNames.EvalFull), $"value '{value}'");
                Assert.That(surface.LockedToolNames, Is.EquivalentTo(FullSurfaceExcludedNames), $"value '{value}'");
                Assert.That(surface.EnabledToolNames.Intersect(FullSurfaceExcludedNames), Is.Empty, $"value '{value}'");
            }
        }
    }

    [Test]
    public void LeanAllowList_HasExactly18DistinctNames_AllDiscovered()
    {
        var allow = ChainEvalToolSurface.LeanAllowList;
        var discovered = DiscoveredToolNames();

        Assert.That(allow, Has.Count.EqualTo(18));
        Assert.That(allow.Distinct(StringComparer.OrdinalIgnoreCase).Count(), Is.EqualTo(18));
        Assert.That(allow.Where(n => !discovered.Contains(n)), Is.Empty, "allow-list names not discovered");
    }

    [Test]
    public void Resolve_AddsTheAdditionsAndLocksTheExcludes()
    {
        var surface = ModelEvalSurface.Resolve(ToolSurfaceNames.EvalLean, ["EditSnippets"], ["ReplaceSnippet"]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                surface.EnabledToolNames,
                Is.EquivalentTo(ChainEvalToolSurface.LeanAllowList.Except(["ReplaceSnippet"]).Append("EditSnippets")));
            Assert.That(surface.LockedToolNames, Does.Contain("ReplaceSnippet"));
        }
    }

    [Test]
    public void Resolve_UnknownToolName_Throws()
    {
        var ex = Assert.Throws<ToolsetValidationException>(
            () => ModelEvalSurface.Resolve(ToolSurfaceNames.EvalLean, ["NoSuchTool"]));

        Assert.That(ex!.Problems.Select(p => (p.Kind, p.Name)), Is.EqualTo(new[] { (ToolsetProblemKind.UnknownName, "NoSuchTool") }));
    }

    [Test]
    public async Task Lean_InProcessServerOffersExactlyTheAllowList()
    {
        var tools = await ListOfferedToolsAsync(Surface("lean"));
        var names = tools.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var allow = ChainEvalToolSurface.LeanAllowList;

        TestContext.Out.WriteLine($"Allow-listed but not offered: {string.Join(", ", allow.Where(n => !names.Contains(n)))}");
        TestContext.Out.WriteLine($"Offered but not allow-listed: {string.Join(", ", names.Where(n => !allow.Contains(n, StringComparer.OrdinalIgnoreCase)))}");

        Assert.That(names, Is.EquivalentTo(allow));
    }

    [Test]
    public async Task EditSnippetsArm_UnderLean_OffersEditSnippetsInsteadOfTheOtherEditTools()
    {
        var tools = await ListOfferedToolsAsync(EditArmToolSurface.Resolve(EditArm.EditSnippets, "lean"));
        var names = tools.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var expected = ChainEvalToolSurface.LeanAllowList
            .Except(["ReplaceSnippet", "ReplaceRange"])
            .Append("EditSnippets")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.That(names, Is.EquivalentTo(expected));
    }

    [Test]
    public async Task EditSnippetsArm_OnFullSurface_StillOffersEditSnippets()
    {
        var tools = await ListOfferedToolsAsync(EditArmToolSurface.Resolve(EditArm.EditSnippets, "full"));
        var names = tools.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(names, Does.Contain("EditSnippets"));
            Assert.That(names, Does.Not.Contain("ReplaceSnippet"));
            Assert.That(names, Does.Not.Contain("ReplaceRange"));
        }
    }

    [Test]
    public async Task SchemaSize_LeanIsSmallerThanFull_AndIsLogged()
    {
        var full = await ListOfferedToolsAsync(Surface("full"));
        var lean = await ListOfferedToolsAsync(Surface("lean"));
        var fullChars = SchemaChars(full);
        var leanChars = SchemaChars(lean);

        TestContext.Out.WriteLine(
            $"schema chars full={fullChars} tools={full.Count}; lean={leanChars} tools={lean.Count}; approx tokens = chars/4");

        Assert.That(leanChars, Is.LessThan(fullChars));
    }

    private static int SchemaChars(IEnumerable<McpClientTool> tools) =>
        tools.Sum(t => JsonSerializer.Serialize(t.ProtocolTool).Length);

    // Same in-process server wiring as ChainEvalToolSurfaceTests.SetUp, with the surface supplied by the caller.
    private static async Task<IList<McpClientTool>> ListOfferedToolsAsync(ToolsetResolveResult surface)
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
        mcpBuilder.AddRoslynSentinelToolsAdvanced(services, surface);
        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        var host = hostBuilder.Build();
        _ = host.RunAsync();

        McpClient? client = null;
        try
        {
            var clientTransport = new StreamClientTransport(
                serverInput: clientToServer.Writer.AsStream(),
                serverOutput: serverToClient.Reader.AsStream(),
                loggerFactory: NullLoggerFactory.Instance);

            client = await McpClient.CreateAsync(
                clientTransport, cancellationToken: TestContext.CurrentContext.CancellationToken);
            return await client.ListToolsAsync(cancellationToken: TestContext.CurrentContext.CancellationToken);
        }
        finally
        {
            if (client is not null)
            {
                await client.DisposeAsync();
            }

            await host.StopAsync();
            host.Dispose();
        }
    }
}
