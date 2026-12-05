// Coverage for proposal_reduce_tool_schema_token_cost.md Step 4b, slice 4b-1: the opt-in, exclusive
// "claude-lean" mode exposes exactly the proposal's Core tools plus McpToolsetControlTool, slice 4b-2
// (a per-tool allow-list on top of the
// class registry), "claude" keeps its pre-existing tool set, and "all" never expands to claude-lean.
// Counts are never hand-copied: CoreTools below is the one explicit oracle for the claude-lean surface and every
// expected count is derived from it or from the registry. Adding a core tool = edit ToolClassRegistry.ClaudeLeanToolNames
// and CoreTools (McpToolsetControlTests reads CoreTools too).
// Same in-process MCP host shape as SchemaLeanProfileTests.cs; no solution load is needed. Nothing here
// mutates process-wide static state, so the fixture needs no [NonParallelizable].
using System.IO.Pipelines;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("ToolClassRegistry")] // sentinel:auto-category
public class ClaudeLeanModeTests
{
    /// <summary>
    /// The Advanced claude-lean core surface, spelled out independently of ToolClassRegistry.ClaudeLeanToolNames so the
    /// tests catch accidental registry changes. The single oracle: every claude-lean count in this file and in
    /// McpToolsetControlTests is derived from it. Edit it together with ToolClassRegistry.ClaudeLeanToolNames.
    /// </summary>
    internal static readonly string[] CoreTools =
    [
        "LoadSolution", "ReadFile", "GetFileOutline", "GetMethodSource", "GetLargeResult",
        "Search",
        "Build", "RunTest", "Git", "ReplaceSnippet", "ReplaceRange", "Member",
        "RenameSymbol", "ChangeSignature", "CreateFile", "DeleteFile", "MoveFile", "WriteFile",
        "UndoChange", "McpServerControl", "McpServerStatus", "ExternalFileDrift", "SemanticFindReplace", "InspectSymbol", "MoveMember", "UsingDirective", "GetDiagnostics",
        "McpToolsetControl",
    ];

    /// <summary>The Advanced server's tool set for --mode claude, captured before claude-lean existed.</summary>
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
        "McpServerStatus", "Member", "MethodSignature", "ModifyAttribute", "ModifyBaseType",
        "ModifyEnum", "ModifyModifier", "MoveAllTypesToFiles", "MoveFile", "MoveMember", "MoveType",
        "PreviewRenameImpact", "ProjectDoc", "QuerySymbolRelationships", "ReadFile", "RenameSymbol",
        "ReplaceRange", "ReplaceSnippet", "RetargetForwarderCallers", "RetryFailedChanges", "RunTest", "DeleteUnusedSymbol", "Search",
        "SplitProjectByFolder", "SummaryComment", "SyncInterface", "SyncTypeAndFilename", "TypedMember", "UndoChange",
        "UsingDirective", "WrapRange", "WriteFile",
    ];

    private static async Task<string[]> ListToolNamesAsync(string mode, IReadOnlySet<string>? hideTools = null)
    {
        // A comma list ("Workspace,EditSnippetsExperiment") activates several modes at once.
        var activeModes = new HashSet<string>(mode.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesAdvanced();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsAdvanced(services, activeModes, hideTools: hideTools);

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
        // SubAgent is on demand via the modelEval toolset.
        var expected = CoreTools;
        var names = await ListToolNamesAsync("claude-lean");

        Assert.That(names, Has.Length.EqualTo(expected.Length), "ToolClassRegistry.ClaudeLeanToolNames and ClaudeLeanModeTests.CoreTools must agree; edit both");
        Assert.That(names, Is.EquivalentTo(expected), "ToolClassRegistry.ClaudeLeanToolNames and ClaudeLeanModeTests.CoreTools must agree; edit both");
    }

    [Test]
    public async Task Claude_Mode_StillExposesItsPreExistingToolSet()
    {
        var names = await ListToolNamesAsync("claude");

        Assert.That(names, Is.EquivalentTo(ClaudeAdvancedBaseline));
    }

    [Test]
    public async Task ClaudeLean_HideTools_RemovesOnlyTheNamedTool()
    {
        var baseline = await ListToolNamesAsync("claude-lean");
        var names = await ListToolNamesAsync("claude-lean", new HashSet<string>(["DeleteFile"], StringComparer.OrdinalIgnoreCase));

        Assert.That(names, Does.Not.Contain("DeleteFile"));
        Assert.That(names, Is.EquivalentTo(baseline.Where(n => n != "DeleteFile")));
    }

    [Test]
    public async Task ClaudeLean_HideTools_UnknownName_ChangesNothing()
    {
        // A name may be passed before it is a core tool (WriteFile today), so an unknown name must be a no-op.
        var names = await ListToolNamesAsync("claude-lean", new HashSet<string>(["NoSuchTool"], StringComparer.OrdinalIgnoreCase));

        Assert.That(names, Is.EquivalentTo(CoreTools));
    }

    [Test]
    public async Task HideTools_OutsideClaudeLean_RemovesOnlyTheNamedTool()
    {
        // Outside claude-lean, --hide-tools builds an allow-list of every discovered tool minus the hidden names.
        // ReadFile and ReplaceSnippet are both on WorkspaceTools, so only a per-tool hide separates them.
        var baseline = await ListToolNamesAsync("Workspace");
        var names = await ListToolNamesAsync("Workspace,EditSnippetsExperiment", new HashSet<string>(["ReplaceSnippet"], StringComparer.OrdinalIgnoreCase));

        Assert.That(baseline, Does.Contain("ReplaceSnippet"));
        Assert.That(baseline, Does.Not.Contain("EditSnippets"));
        Assert.That(names, Does.Not.Contain("ReplaceSnippet"));
        Assert.That(names, Does.Contain("ReadFile"));
        Assert.That(names, Does.Contain("EditSnippets"));
        Assert.That(names, Does.Contain("McpServerStatus"));
    }

    // ---- registry and startup parsing ----

    [Test]
    public void Registry_ListsClaudeLean_AndCoreSetMatches()
    {
        Assert.That(ToolClassRegistry.ModeToToolClasses.ContainsKey("claude-lean"), Is.True);
        Assert.That(ToolClassRegistry.ClaudeLeanToolNames, Is.EquivalentTo(CoreTools), "ToolClassRegistry.ClaudeLeanToolNames and ClaudeLeanModeTests.CoreTools must agree; edit both");
    }

    [Test]
    [Category("ServerStatusTools")] // sentinel:auto-category
    public void Registry_EveryCoreToolName_IsDeclaredByAToolMethod()
    {
        // Guards against a typo in the allow-list silently dropping a tool from the surface.
        var declared = McpToolSchemaPatcher
            .DiscoverAllDeclaredTools(typeof(ServerStatusTools).Assembly, typeof(SubAgentTools).Assembly)
            .Select(t => t.ToolName)
            .ToHashSet(StringComparer.Ordinal);

        Assert.That(declared, Is.SupersetOf(CoreTools));
    }

    [TestCase("all")]
    [TestCase("ALL")]
    [Category("ServerStartupHelpers")] // sentinel:auto-category
    public void ParseArgs_All_DoesNotExpandToClaudeLean(string all)
    {
        var allModes = new HashSet<string>(ToolClassRegistry.ModeToToolClasses.Keys, StringComparer.OrdinalIgnoreCase);

        ServerStartupHelpers.ParseArgs([$"--mode={all}"], allModes, out _, out var activeModes, out _, out _, out _, out _, out _);

        Assert.That(activeModes, Does.Not.Contain("claude-lean"));
        Assert.That(activeModes, Does.Contain("Claude"));
    }

    [TestCase("claude-lean")]
    [TestCase("all,claude-lean")]
    [Category("ServerStartupHelpers")] // sentinel:auto-category
    public void ParseArgs_NamedExplicitly_ActivatesClaudeLean(string modeArg)
    {
        var allModes = new HashSet<string>(ToolClassRegistry.ModeToToolClasses.Keys, StringComparer.OrdinalIgnoreCase);

        ServerStartupHelpers.ParseArgs([$"--mode={modeArg}"], allModes, out _, out var activeModes, out _, out _, out _, out _, out _);

        Assert.That(activeModes, Does.Contain("claude-lean"));
    }

    [Test]
    [Category("ServerStartupHelpers")] // sentinel:auto-category
    public void ParseHideTools_SplitsTrimsDropsEmptyEntries_AndIsCaseInsensitive()
    {
        var hidden = ServerStartupHelpers.ParseHideTools(["--hide-tools=A, b ,,C"]);

        Assert.That(hidden, Is.EquivalentTo(new[] { "A", "b", "C" }));
        var ignoresCase = hidden.Contains("a");
        Assert.That(ignoresCase, Is.True);
    }

    [Test]
    [Category("ServerStartupHelpers")] // sentinel:auto-category
    public void ParseHideTools_NoArgument_IsEmpty()
    {
        Assert.That(ServerStartupHelpers.ParseHideTools([]), Is.Empty);
    }

    [Test]
    [Category("ServerStartupHelpers")] // sentinel:auto-category
    public void ResolveActiveToolClasses_ClaudeLeanAlone_YieldsExactlyTheRegistryClaudeLeanClasses()
    {
        var classes = ServerStartupHelpers.ResolveActiveToolClasses(
            new HashSet<string>(["claude-lean"], StringComparer.OrdinalIgnoreCase),
            ToolClassRegistry.ModeToToolClasses,
            new HashSet<string>(),
            new HashSet<string>());

        var registered = ToolClassRegistry.ModeToToolClasses["claude-lean"];
        Assert.That(classes, Has.Count.EqualTo(registered.Length), "claude-lean alone must resolve to exactly ToolClassRegistry.ModeToToolClasses[claude-lean]; edit ClaudeLeanToolClasses");
        Assert.That(classes, Is.EquivalentTo(registered));
        Assert.That(classes, Does.Contain("ToolsetControlTools"));
        Assert.That(classes, Does.Contain("DeclarationTools"));
        Assert.That(classes, Does.Contain("ParameterEditTools"));
        Assert.That(classes, Does.Contain("SemanticFindReplaceTools"));
        Assert.That(classes, Does.Contain("NamedArgumentsTools"));
        Assert.That(classes, Does.Contain("TestCategoryTaggingTools"));
        Assert.That(classes, Does.Contain("SubAgentTools")); // on demand via the modelEval toolset
        Assert.That(classes.Count(name => name == "SubAgentTools"), Is.EqualTo(1), "SubAgentTools must appear exactly once in the claude-lean resolution");
        // ChangeSignature (core) is declared on AdvancedRefactoringTools; the per-tool allow-list hides its other tools.
        Assert.That(classes, Does.Contain("AdvancedRefactoringTools"));
        Assert.That(classes, Does.Not.Contain("DocumentationTools"));
    }

    [Test]
    public void TagTestCategories_IsRegisteredInModeMap_AndOnDemandOnlyInClaudeLean()
    {
        Assert.That(ToolClassRegistry.ModeToToolClasses["TestCategories"], Is.EqualTo(new[] { "TestCategoryTaggingTools" }));
        Assert.That(ToolClassRegistry.ClaudeLeanOnDemandToolClasses, Does.Contain("TestCategoryTaggingTools"));

        // Off by default in claude-lean: the class is active but the tool is not allow-listed; the toolset switches it on.
        Assert.That(ToolClassRegistry.ClaudeLeanToolNames, Does.Not.Contain("TagTestCategories"));
        Assert.That(ToolsetCatalog.FindSet("TagTestCategories"), Is.EqualTo(ToolSetName.testCategories));
        Assert.That(ToolsetCatalog.AllToolNames, Does.Contain("TagTestCategories"));
    }

    [Test]
    public void QualifyCrefs_IsRegisteredInModeMap_AndOnDemandOnlyInClaudeLean()
    {
        Assert.That(ToolClassRegistry.ModeToToolClasses["QualifyCrefs"], Is.EqualTo(new[] { "QualifyCrefsTools" }));
        Assert.That(ToolClassRegistry.ClaudeLeanOnDemandToolClasses, Does.Contain("QualifyCrefsTools"));

        // Off by default in claude-lean: the class is active but the tool is not allow-listed; the toolset switches it on.
        Assert.That(ToolClassRegistry.ClaudeLeanToolNames, Does.Not.Contain("QualifyCrefs"));
        Assert.That(ToolsetCatalog.FindSet("QualifyCrefs"), Is.EqualTo(ToolSetName.moveExtract));
        Assert.That(ToolsetCatalog.AllToolNames, Does.Contain("QualifyCrefs"));
    }

    [Test]
    public void ChangeNamespace_IsRegisteredInModeMap_AndOnDemandOnlyInClaudeLean()
    {
        // In the Claude advanced baseline (the pre-existing tool set) and in the moveExtract toolset, never in the claude-lean core.
        Assert.That(ClaudeAdvancedBaseline, Does.Contain("ChangeNamespace"));
        Assert.That(CoreTools, Does.Not.Contain("ChangeNamespace"));

        // Off by default in claude-lean: the class is on demand, the tool is not allow-listed, and the toolset switches it on.
        Assert.That(ToolClassRegistry.ClaudeLeanOnDemandToolClasses, Does.Contain("CoreRefactoringTools"));
        Assert.That(ToolClassRegistry.ClaudeLeanToolNames, Does.Not.Contain("ChangeNamespace"));
        Assert.That(ToolsetCatalog.FindSet("ChangeNamespace"), Is.EqualTo(ToolSetName.moveExtract));
        Assert.That(ToolsetCatalog.AllToolNames, Does.Contain("ChangeNamespace"));
    }

    [Test]
    public void RetargetForwarderCallers_IsOnDemandOnlyInClaudeLean()
    {
        // In the Claude advanced baseline (the pre-existing tool set) and in the moveExtract toolset, never in the claude-lean core.
        Assert.That(ClaudeAdvancedBaseline, Does.Contain("RetargetForwarderCallers"));
        Assert.That(CoreTools, Does.Not.Contain("RetargetForwarderCallers"));

        // Off by default in claude-lean: the class is on demand, the tool is not allow-listed, and the toolset switches it on.
        Assert.That(ToolClassRegistry.ClaudeLeanOnDemandToolClasses, Does.Contain("CoreRefactoringTools"));
        Assert.That(ToolClassRegistry.ClaudeLeanToolNames, Does.Not.Contain("RetargetForwarderCallers"));
        Assert.That(ToolsetCatalog.FindSet("RetargetForwarderCallers"), Is.EqualTo(ToolSetName.moveExtract));
        Assert.That(ToolsetCatalog.AllToolNames, Does.Contain("RetargetForwarderCallers"));
    }

    [Test]
    public void SemanticFindReplace_IsInModeMap_SoAllIncludesIt_AndIsOnTheClaudeLeanStartupSurface()
    {
        // Regression: the class once lived only in the claude-lean lists, so --mode=all (which excludes claude-lean) never listed the tool.
        Assert.That(ToolClassRegistry.ModeToToolClasses["SemanticFindReplace"], Is.EqualTo(new[] { "SemanticFindReplaceTools" }));
        Assert.That(ToolClassRegistry.ClaudeLeanOnDemandToolClasses, Does.Contain("SemanticFindReplaceTools"));

        var allModes = new HashSet<string>(ToolClassRegistry.ModeToToolClasses.Keys, StringComparer.OrdinalIgnoreCase);
        ServerStartupHelpers.ParseArgs(["--mode=all"], allModes, out _, out var activeModes, out _, out _, out _, out _, out _);
        var classes = ServerStartupHelpers.ResolveActiveToolClasses(activeModes, ToolClassRegistry.ModeToToolClasses, [], []);
        Assert.That(classes, Does.Contain("SemanticFindReplaceTools"));

        // Core in claude-lean: the tool is allow-listed at startup and is in no toolset.
        Assert.That(ToolClassRegistry.ClaudeLeanToolNames, Does.Contain("SemanticFindReplace"));
        Assert.That(ToolsetCatalog.FindSet("SemanticFindReplace"), Is.Null);
    }

    [Test]
    public void SubAgent_IsOnDemandOnlyInClaudeLean_ViaTheModelEvalToolset()
    {
        Assert.That(ToolClassRegistry.ModeToToolClasses["SubAgent"], Is.EqualTo(new[] { "SubAgentTools" }));
        Assert.That(ToolClassRegistry.ModeToToolClasses["claude-lean"], Does.Contain("SubAgentTools"), "the class must stay hosted in Advanced claude-lean so enabling modelEval works");
        Assert.That(ToolClassRegistry.ClaudeLeanOnDemandToolClasses, Does.Contain("SubAgentTools"));
        Assert.That(ToolClassRegistry.ClaudeLeanToolNames, Does.Not.Contain("SubAgent"));
        Assert.That(ToolsetCatalog.FindSet("SubAgent"), Is.EqualTo(ToolSetName.modelEval));
    }

    // ---- escape-hatch advice must not name tools the allow-list removed ----

    [Test]
    public void WriteToolAdvice_UnderAllowList_NamesOnlyAllowedTools()
    {
        var classes = ToolClassRegistry.ModeToToolClasses["claude-lean"];
        var helper = new WriteToolAdviceHelper(classes, ToolClassRegistry.ClaudeLeanToolNames);

        // WriteFile is a claude-lean core tool (WholeFileWriteTools is active and allow-listed), so advice may name it.
        Assert.That(helper.IsExposed("WriteFile"), Is.True);
        // ApplyDiff is on demand (not allow-listed), so claude-lean advice must not name it.
        Assert.That(helper.IsExposed("ApplyDiff"), Is.False);
        Assert.That(helper.IsExposed("ApplyUnifiedDiff"), Is.False);
        var advice = helper.AdviseForOversizedEdit("ReplaceSnippet");
        Assert.That(advice.ToolNames, Does.Not.Contain("ApplyDiff"));
        // WriteFile is the least surgical route, so the advice names it last.
        Assert.That(advice.ToolNames, Does.Contain("WriteFile"));
        Assert.That(advice.ToolNames.Last(), Is.EqualTo("WriteFile"));
    }

    [Test]
    public void WriteToolAdvice_WithoutAllowList_StillNamesWholeClass()
    {
        var helper = new WriteToolAdviceHelper(ToolClassRegistry.ModeToToolClasses["Claude"]);

        Assert.That(helper.IsExposed("ApplyDiff"), Is.True);
    }

    [Test]
    public void WriteToolAdvice_HiddenMember_IsNotNamedByTheRegisteredHelper()
    {
        // Resolve the DI-registered helper so the test covers the claude-lean hideTools wiring, not a hand-built set.
        var baseline = ResolveClaudeLeanAdviceHelper(hideTools: null);
        Assert.That(baseline.AdviseForOversizedEdit("ReplaceSnippet").ToolNames, Does.Contain("Member"), "baseline must name Member, or the test proves nothing");

        var hidden = ResolveClaudeLeanAdviceHelper(new HashSet<string>(["Member"], StringComparer.OrdinalIgnoreCase));
        Assert.That(hidden.IsExposed("Member"), Is.False);
        Assert.That(hidden.AdviseForOversizedEdit("ReplaceSnippet").ToolNames, Does.Not.Contain("Member"));
    }

    private static WriteToolAdviceHelper ResolveClaudeLeanAdviceHelper(IReadOnlySet<string>? hideTools)
    {
        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesAdvanced();
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.AddRoslynSentinelToolsAdvanced(services, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "claude-lean" }, hideTools: hideTools);

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<WriteToolAdviceHelper>();
    }

    // ---- non-claude-lean modes: the allow-list and write advice are per-tool too ----

    [Test]
    public void AllowedToolNames_NonLeanMode_ArePerTool()
    {
        // Admin selects AdminTools only: ExternalFileDrift (declared there) is allowed, Build (WorkspaceTools) is not.
        var surface = ResolveActiveToolSurfaceForModes("Admin");

        Assert.That(surface.AllowedToolNames, Is.Not.Null, "a non-claude-lean mode now carries a per-tool allow-list");
        Assert.That(surface.AllowedToolNames, Does.Contain("ExternalFileDrift"));
        Assert.That(surface.AllowedToolNames, Does.Not.Contain("Build"));
    }

    [Test]
    public void WriteAdvice_NonLeanMode_FollowsServedTools()
    {
        // WholeFileWrite is selected alongside Admin, so WriteFile is served and may be named (positive control).
        // Member lives in a class that is not selected, so the advice must not name it.
        var helper = ResolveWriteToolAdviceHelperForModes("Admin", "WholeFileWrite");

        Assert.That(helper.IsExposed("WriteFile"), Is.True, "positive control: WriteFile's class is selected");
        Assert.That(helper.IsExposed("Member"), Is.False);
        var advice = helper.AdviseForOversizedEdit("ReplaceSnippet");
        Assert.That(advice.ToolNames, Does.Contain("WriteFile"));
        Assert.That(advice.ToolNames, Does.Not.Contain("Member"));
    }

    private static ActiveToolSurface ResolveActiveToolSurfaceForModes(params string[] modes)
    {
        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesAdvanced();
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.AddRoslynSentinelToolsAdvanced(services, new HashSet<string>(modes, StringComparer.OrdinalIgnoreCase), hideTools: null);

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<ActiveToolSurface>();
    }

    private static WriteToolAdviceHelper ResolveWriteToolAdviceHelperForModes(params string[] modes)
    {
        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesAdvanced();
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.AddRoslynSentinelToolsAdvanced(services, new HashSet<string>(modes, StringComparer.OrdinalIgnoreCase), hideTools: null);

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<WriteToolAdviceHelper>();
    }
}
