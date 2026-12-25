// Coverage for proposal_reduce_tool_schema_token_cost.md Step 4b: the shipped "claude-lean" toolset serves exactly the
// proposal's Core tools plus McpToolsetControlTool, the other tools stay available on demand, and "claude" keeps its
// pre-existing tool set.
// Counts are never hand-copied: CoreTools below is the one explicit oracle for the claude-lean surface and every
// expected count is derived from it. Adding a core tool = edit Shipped/claude-lean.json and CoreTools
// (McpToolsetControlTests reads CoreTools too).
// Same in-process MCP host shape as SchemaLeanProfileTests.cs; no solution load is needed. Nothing here
// mutates process-wide static state, so the fixture needs no [NonParallelizable].
using System.IO.Pipelines;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tools.Basic;

using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Rendering;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tools.SubAgent;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("ToolClassRegistry")] // sentinel:auto-category
public class ClaudeLeanModeTests
{
    /// <summary>
    /// The Advanced claude-lean core surface, spelled out independently of Shipped/claude-lean.json so the
    /// tests catch accidental toolset changes. The single oracle: every claude-lean count in this file and in
    /// McpToolsetControlTests is derived from it. Edit it together with that file.
    /// </summary>
    internal static readonly string[] CoreTools =
    [
        "LoadSolution", "ReadFile", "GetFileOutline", "GetMethodSource", "GetLargeResult",
        "Search",
        "Build", "RunTest", "Git", "ReplaceSnippet", "ReplaceRange", "Member",
        "RenameSymbol", "ChangeSignature", "CreateFile", "DeleteFile", "MoveFile", "WriteFile",
        "UndoChange", "McpServerControl", "McpServerStatus", "McpToolSearch", "ExternalFileDrift", "SemanticFindReplace", "InspectSymbol", "MoveMember", "UsingDirective", "GetDiagnostics",
        "ListSolutionItems", "QuerySymbolRelationships",
        "McpToolsetControl",
    ];

    /// <summary>The Advanced server's tool set for the claude toolset, captured before claude-lean existed.</summary>
    private static readonly string[] ClaudeAdvancedBaseline =
    [
        "ApplyDiff", "ApplyUnifiedDiff", "Build", "ChangeAccessibility",
        "ChangeNamespace", "ChangeSignature", "ConstructorParameter", "ConvertAnonymousToNamed", "CreateFile", "CreateProject",
        "DeleteFile", "ExtractClassWithForwarders",
        "ExtractLocalVariable", "ExtractMembers", "ExtractMethod", "ExternalFileDrift", "AnalyzerRules",
        "FindReferences", "GetBestInsertionPoint", "GetDiagnostics", "GetFileOutline", "GetLargeResult",
        "GetMethodSource", "GetOperationDetail", "GetTypeInfo", "GetWorkspaceHealth", "Git", "GitRemote",
        "Inline", "InlineClass", "InspectSymbol", "Introduce", "IntroduceParameterObject",
        "InvertAssignments", "ListAll", "ListProjectFrameworkTargets",
        "ListSolutionItems", "ListWorkspaceSolutions", "LoadSolution", "LocateSymbol", "McpServerControl",
        "McpServerStatus", "McpToolSearch", "Member", "MethodSignature", "ModifyAttribute", "ModifyBaseType",
        "ModifyEnum", "ModifyModifier", "MoveAllTypesToFiles", "MoveFile", "MoveMember", "MoveType",
        "PreviewRenameImpact", "ProjectDoc", "QuerySymbolRelationships", "ReadFile", "RenameSymbol",
        "ReplaceRange", "ReplaceSnippet", "RetargetForwarderCallers", "RetryFailedChanges", "RunTest", "DeleteUnusedSymbol", "Search",
        "SplitProjectByFolder", "SummaryComment", "SyncInterface", "SyncTypeAndFilename", "TypedMember", "UndoChange",
        "UsingDirective", "WrapRange", "WriteFile",
    ];

    private static async Task<string[]> ListToolNamesAsync(string mode)
    {
        // A comma list ("Workspace,EditSnippetsExperiment") activates several modes at once.
        var activeModes = new HashSet<string>(mode.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();
        services.AddRoslynSentinelEnginesAdvanced();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsAdvanced(services, ShippedToolsets.Resolve(activeModes));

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

    // ---- exposed tool set ----

    [Test]
    public async Task ClaudeLean_ExposesExactlyTheCoreTools()
    {
        // SubAgent is on demand: McpToolsetControl enables it.
        var expected = CoreTools;
        var names = await ListToolNamesAsync("claude-lean");

        Assert.That(names, Has.Length.EqualTo(expected.Length), "Shipped/claude-lean.json and ClaudeLeanModeTests.CoreTools must agree; edit both");
        Assert.That(names, Is.EquivalentTo(expected), "Shipped/claude-lean.json and ClaudeLeanModeTests.CoreTools must agree; edit both");
    }

    [Test]
    public async Task Claude_Mode_StillExposesItsPreExistingToolSet()
    {
        var names = await ListToolNamesAsync("claude");

        Assert.That(names, Is.EquivalentTo(ClaudeAdvancedBaseline));
    }

    // ---- shipped claude-lean definition ----

    [Test]
    [Category("ServerStatusTools")] // sentinel:auto-category
    public void EveryCoreToolName_IsDeclaredByAToolMethod()
    {
        // Guards against a typo in claude-lean.json silently dropping a tool from the surface.
        var declared = McpToolSchemaPatcher
            .DiscoverAllDeclaredTools(typeof(WorkspaceTools).Assembly, typeof(RoslynSentinel.Tools.Core.ToolCall).Assembly, typeof(RoslynSentinel.Tools.Advanced.AdvancedRefactoringTools).Assembly, typeof(SubAgentTools).Assembly, typeof(RoslynSentinel.Server.Advanced.DeclaredToolCatalog).Assembly)
            .Select(t => t.ToolName)
            .ToHashSet(StringComparer.Ordinal);

        Assert.That(declared, Is.SupersetOf(CoreTools));
    }

    [TestCase("TagTestCategories", "TestCategoryTaggingTools")]
    [TestCase("QualifyCrefs", "QualifyCrefsTools")]
    [TestCase("ChangeNamespace", "CoreRefactoringTools")]
    [TestCase("RetargetForwarderCallers", "CoreRefactoringTools")]
    [TestCase("SubAgent", "SubAgentTools")]
    public void ClaudeLean_OnDemandTool_IsNeitherServedNorLocked(string tool, string className)
    {
        var surface = ShippedToolsets.Resolve(["claude-lean"]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(DeclaredToolCatalog.Instance.ClassByTool[tool], Is.EqualTo(className));
            Assert.That(surface.EnabledToolNames, Does.Not.Contain(tool));
            Assert.That(surface.LockedToolNames, Does.Not.Contain(tool), "McpToolsetControl must be able to enable it");
        }
    }

    [Test]
    public void SemanticFindReplace_IsServedByAll_AndByClaudeLean()
    {
        // Regression: the class once lived only in the claude-lean lists, so "all" never listed the tool.
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ShippedToolsets.Resolve(["all"]).EnabledToolNames, Does.Contain("SemanticFindReplace"));
            Assert.That(ShippedToolsets.Resolve(["claude-lean"]).EnabledToolNames, Does.Contain("SemanticFindReplace"));
        }
    }

    // ---- escape-hatch advice must not name tools the allow-list removed ----

    [Test]
    public void WriteToolAdvice_UnderAllowList_NamesOnlyAllowedTools()
    {
        using var provider = BuildProvider("claude-lean");
        var surface = provider.GetRequiredService<ActiveToolSurface>();

        // WriteFile is a claude-lean core tool (WholeFileWriteTools is active and allow-listed), so advice may name it.
        Assert.That(surface.IsCallable("WriteFile"), Is.True);
        // ApplyDiff is on demand (not allow-listed), so claude-lean advice must not name it.
        Assert.That(surface.IsCallable("ApplyDiff"), Is.False);
        Assert.That(surface.IsCallable("ApplyUnifiedDiff"), Is.False);
        var advised = AdvisedTools(surface);
        Assert.That(advised, Does.Not.Contain("ApplyDiff"));
        // WriteFile is the least surgical route, so the advice names it last.
        Assert.That(advised, Does.Contain("WriteFile"));
        Assert.That(advised.Last(), Is.EqualTo("WriteFile"));
    }

    [Test]
    public void WriteToolAdvice_WithoutAllowList_StillNamesWholeClass()
    {
        using var provider = BuildProvider("Claude");
        var surface = provider.GetRequiredService<ActiveToolSurface>();

        Assert.That(surface.IsCallable("ApplyDiff"), Is.True);
    }

    [Test]
    public void WriteToolAdvice_HiddenMember_IsNotNamedFromTheRegisteredSurface()
    {
        // Resolve the DI-registered surface so the test covers the claude-lean exclusion wiring, not a hand-built set.
        using var baselineProvider = BuildProvider("claude-lean");
        var baseline = baselineProvider.GetRequiredService<ActiveToolSurface>();
        Assert.That(AdvisedTools(baseline), Does.Contain("Member"), "baseline must name Member, or the test proves nothing");

        // The shipped claude-lean definition under its own name (claude-lean-only registrations key on it) with Member excluded.
        var shipped = ToolsetFileLoader.LoadShipped("claude-lean");
        var withoutMember = shipped with { Exclude = [.. shipped.Exclude, "Member"] };
        using var hiddenProvider = BuildProvider(ToolsetResolver.Resolve(withoutMember, ToolSurfaceSource.Inline, ToolsetFileLoader.TryLoadShipped, DeclaredToolCatalog.Instance));
        var hidden = hiddenProvider.GetRequiredService<ActiveToolSurface>();
        Assert.That(hidden.IsCallable("Member"), Is.False);
        Assert.That(AdvisedTools(hidden), Does.Not.Contain("Member"));
    }

    // The tools the oversized-edit hints name on this surface, in hint order.
    private static string[] AdvisedTools(ActiveToolSurface surface)
    {
        IFactRenderer renderer = new OversizedEditHintRenderer();
        var hints = renderer.Render(new OversizedEditHint(RejectedContentShape.Unspecified), new RenderContext(null, surface.IsCallable));
        return hints.Where(hint => hint.Tool is not null).Select(hint => hint.Tool!).ToArray();
    }

    // The caller owns the provider and must keep it alive while asking the surface: IsCallable reads the
    // live tool surface from the container.
    private static ServiceProvider BuildProvider(params string[] modes) =>
        BuildProvider(ShippedToolsets.Resolve(new HashSet<string>(modes, StringComparer.OrdinalIgnoreCase)));

    private static ServiceProvider BuildProvider(ToolsetResolveResult surface)
    {
        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();
        services.AddRoslynSentinelEnginesAdvanced();
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.AddRoslynSentinelToolsAdvanced(services, surface);

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        return services.BuildServiceProvider();
    }

    // ---- non-claude-lean modes: the allow-list and write advice are per-tool too ----

    [Test]
    public void AllowedToolNames_NonLeanMode_ArePerTool()
    {
        // Admin selects AdminTools and ServerControlTools: their tools are allowed, Build (WorkspaceTools) is not.
        var surface = ResolveActiveToolSurface("Admin");

        Assert.That(surface.AllowedToolNames, Is.Not.Null, "a non-claude-lean mode now carries a per-tool allow-list");
        Assert.That(surface.AllowedToolNames, Does.Contain("ExternalFileDrift"));
        Assert.That(surface.AllowedToolNames, Does.Contain("McpServerControl"));
        Assert.That(surface.AllowedToolNames, Does.Not.Contain("Build"));
    }

    [Test]
    public void WriteAdvice_NonLeanMode_FollowsServedTools()
    {
        // WholeFileWrite is selected alongside Admin, so WriteFile is served and may be named (positive control).
        // Member lives in a class that is not selected, so the advice must not name it.
        using var provider = BuildProvider("Admin", "WholeFileWrite");
        var surface = provider.GetRequiredService<ActiveToolSurface>();

        Assert.That(surface.IsCallable("WriteFile"), Is.True, "positive control: WriteFile's class is selected");
        Assert.That(surface.IsCallable("Member"), Is.False);
        var advised = AdvisedTools(surface);
        Assert.That(advised, Does.Contain("WriteFile"));
        Assert.That(advised, Does.Not.Contain("Member"));
    }

    private static ActiveToolSurface ResolveActiveToolSurface(params string[] modes)
    {
        using var provider = BuildProvider(modes);
        return provider.GetRequiredService<ActiveToolSurface>();
    }
}
