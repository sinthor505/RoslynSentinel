using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using ModelContextProtocol.Server;

using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("McpServerStatusDeclaredTool")] // sentinel:auto-category
[Category("McpServerStatusResult")] // sentinel:auto-category
[Category("McpServerStatusToolListing")] // sentinel:auto-category
public class McpServerStatusToolListingTests
{
    private FakeWorkspaceManager _manager = null!;

    [SetUp]
    public void SetUp() =>
        _manager = FakeWorkspaceManager.ReadWrite();

    [TearDown]
    public void TearDown() => _manager.Dispose();

    private McpServerStatusResult Call(
        IEnumerable<string> activeClasses,
        McpServerStatusToolListing listing,
        string? filter = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? classModes = null,
        IEnumerable<string>? excluded = null)
    {
        var active = new HashSet<string>(activeClasses);
        var none = new HashSet<string>();
        var tools = new ServerStatusTools(
            _manager,
            new ActiveToolSurface("test", none, none, new HashSet<string>(excluded ?? []), active, classModes),
            new StoppedByScriptMarker(WasFound: false, Details: null),
            reloadFailureProvider: _manager);

        var result = (SentinelCallToolResult<McpServerStatusResult>)tools.McpServerStatusTool("test reason", listing, filter);
        return result.SuccessData!;
    }

    [Test]
    public void DefaultListing_OmitsTools_ButStillReportsCounts()
    {
        var status = Call(["WorkspaceTools"], McpServerStatusToolListing.none);

        Assert.That(status.AllDeclaredTools, Is.Empty);
        Assert.That(status.DeclaredToolCount, Is.GreaterThan(0));
        Assert.That(status.InactiveToolCount, Is.GreaterThan(0));
    }

    [Test]
    public void Status_ReportsServerBuildIdentity_WithAbsoluteBinaryPath()
    {
        var status = Call([], McpServerStatusToolListing.none);

        Assert.That(status.ServerVersion, Is.EqualTo(ServerBuildInfo.Version));
        Assert.That(status.ServerBuildTimeUtc, Is.EqualTo(ServerBuildInfo.BuildTimeUtc));
        Assert.That(status.ServerBinaryPath, Is.EqualTo(ServerBuildInfo.BinaryPath));
        Assert.That(status.ServerPid, Is.EqualTo(Environment.ProcessId));
    }

    [Test]
    public void McpServerStatus_ReportsSolutionLoadStatusAsString()
    {
        var status = Call([], McpServerStatusToolListing.none);

        Assert.That(status.SolutionLoadStatus, Is.EqualTo(SolutionLoadStatus.NotLoaded));

        var json = JsonSerializer.Serialize(status, SharedJsonOptions.Default);
        using var doc = JsonDocument.Parse(json);
        // SharedJsonOptions.Default has no naming policy (PascalCase on the wire from this serializer),
        // so match the name case-insensitively; the assertion is that the enum is a string, not a number.
        var property = doc.RootElement.EnumerateObject()
            .Single(p => string.Equals(p.Name, "solutionLoadStatus", StringComparison.OrdinalIgnoreCase))
            .Value;

        Assert.That(property.ValueKind, Is.EqualTo(JsonValueKind.String));
        Assert.That(property.GetString(), Is.EqualTo("NotLoaded"));
    }

    [Test]
    public void ResponseEnvelope_DoesNotCarryPerResponseServerInfo()
    {
        // BuildTool identity lives in McpServerStatusTool only, to keep every other response small.
        var envelope = typeof(SentinelCallToolResult<>);
        Assert.That(envelope.GetProperty("ServerInfo"), Is.Null);
    }

    [Test]
    public void AllListing_ReportsBuildOnTheActiveWorkspaceToolsClass()
    {
        var status = Call(["WorkspaceTools"], McpServerStatusToolListing.all);

        var build = status.AllDeclaredTools.Single(t => t.Name == "Build");
        Assert.That(build.ActiveForThisMode, Is.True);
        Assert.That(build.ClassName, Is.EqualTo("WorkspaceTools"));
    }

    // McpServerStatus (ServerStatusTools), ActiveToolSurface.IsCallable and ToolsetService all map a tool name to ONE declaring
    // class and assume no other class declares the same name; this scan fails the day a second class does.
    [Test]
    public void EveryToolName_IsDeclaredByExactlyOneClass()
    {
        _ = typeof(WorkspaceTools).Assembly; // make sure Tools.Basic is loaded before scanning
        // Server.Advanced declares the server-control tools.
        var assemblies = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetName().Name?.StartsWith("RoslynSentinel.Tools.", StringComparison.Ordinal) == true)
            .Append(typeof(ServerStatusTools).Assembly)
            .ToArray();

        var duplicates = McpToolSchemaPatcher.DiscoverAllDeclaredTools(assemblies)
            .GroupBy(t => t.ToolName, StringComparer.Ordinal)
            .Select(g => (Name: g.Key, Classes: g.Select(t => t.ClassName).Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal).ToArray()))
            .Where(t => t.Classes.Length > 1)
            .Select(t => $"{t.Name} <- {string.Join(", ", t.Classes)}")
            .ToArray();

        Assert.That(duplicates, Is.Empty, "Each tool name must be declared by exactly one class; declared more than once: " + string.Join("; ", duplicates));
    }

    [Test]
    public void McpServerStatus_IsReportedActive_EvenWhenNoClassesAreActive()
    {
        var status = Call([], McpServerStatusToolListing.all);

        var self = status.AllDeclaredTools.Single(t => t.Name == "McpServerStatus");
        Assert.That(self.ActiveForThisMode, Is.True);
        Assert.That(self.EnabledBy, Is.Null);
    }

    [Test]
    public void InactiveListing_ExcludesActiveTools_AndEachEntryExplainsHowToEnableIt()
    {
        var modes = new Dictionary<string, IReadOnlyList<string>> { ["GitTools"] = ["Workspace", "Claude"] };
        var status = Call(["WorkspaceTools"], McpServerStatusToolListing.inactive, classModes: modes);

        Assert.That(status.AllDeclaredTools, Is.Not.Empty);
        Assert.That(status.AllDeclaredTools, Has.None.Matches<McpServerStatusDeclaredTool>(t => t.ActiveForThisMode));
        Assert.That(status.AllDeclaredTools, Has.All.Matches<McpServerStatusDeclaredTool>(t => !string.IsNullOrEmpty(t.EnabledBy)));
        var git = status.AllDeclaredTools.Single(t => t.Name == "Git");
        Assert.That(git.EnabledBy, Is.EqualTo("--mode Workspace or Claude, or --include-tools GitTools"));
    }

    [Test]
    public void ExcludedClass_SaysToRemoveItFromExcludeTools()
    {
        var status = Call([], McpServerStatusToolListing.inactive, filter: "Git", excluded: ["GitTools"]);

        Assert.That(status.AllDeclaredTools.Single(t => t.Name == "Git").EnabledBy,
            Does.Contain("--exclude-tools GitTools"));
    }

    [Test]
    [Category("ServerStatusTools")]
    public void GitRemote_IsDeclaredByItsOwnClass_AndExplainsHowToEnableIt()
    {
        var modes = new Dictionary<string, IReadOnlyList<string>> { ["GitRemoteTools"] = ["Workspace", "Claude"] };
        var status = Call(["GitTools"], McpServerStatusToolListing.inactive, filter: "GitRemote", classModes: modes);

        var gitRemote = status.AllDeclaredTools.Single(t => t.Name == "GitRemote");
        Assert.That(gitRemote.ClassName, Is.EqualTo("GitRemoteTools"));
        Assert.That(gitRemote.ActiveForThisMode, Is.False);
        Assert.That(gitRemote.EnabledBy, Is.EqualTo("--mode Workspace or Claude, or --include-tools GitRemoteTools"));
    }

    [Test]
    [Category("ServerStatusTools")]
    public void TypedMember_IsDeclaredByItsOwnClass_AndExplainsHowToEnableIt()
    {
        var modes = new Dictionary<string, IReadOnlyList<string>> { ["TypedMemberTools"] = ["Refactor", "Claude"] };
        var status = Call(["RefactoringStructuralTools"], McpServerStatusToolListing.inactive, filter: "TypedMember", classModes: modes);

        var typedMember = status.AllDeclaredTools.Single(t => t.Name == "TypedMember");
        Assert.That(typedMember.ClassName, Is.EqualTo("TypedMemberTools"));
        Assert.That(typedMember.ActiveForThisMode, Is.False);
        Assert.That(typedMember.EnabledBy, Is.EqualTo("--mode Refactor or Claude, or --include-tools TypedMemberTools"));
    }

    [Test]
    public void ToolNameFilter_MatchesToolOrClassName_CaseInsensitively()
    {
        var status = Call([], McpServerStatusToolListing.all, filter: "gittools");

        Assert.That(status.AllDeclaredTools, Is.Not.Empty);
        Assert.That(status.AllDeclaredTools.Select(t => t.ClassName), Has.All.EqualTo("GitTools"));
    }

    [Test]
    [Category("ServerStatusTools")] // sentinel:auto-category
    public void ClaudeLeanAllowList_MarksToolsOutsideItInactive_AndHintsAtWiderModes()
    {
        // claude-lean activates WorkspaceTools/GitTools/... as classes, but only the allow-listed tools.
        var modes = new Dictionary<string, IReadOnlyList<string>>
        {
            ["WorkspaceTools"] = ["Workspace", "Claude", "claude-lean"],
            ["GitTools"] = ["Workspace", "Claude", "claude-lean"],
            ["DocumentationTools"] = ["Workspace", "Claude"],
        };
        var none = new HashSet<string>();
        var tools = new ServerStatusTools(
            _manager,
            new ActiveToolSurface(
                "claude-lean",
                new HashSet<string> { "claude-lean" },
                none,
                none,
                new HashSet<string> { "WorkspaceTools", "GitTools" },
                modes,
                allowedToolNames: new HashSet<string> { "Build", "Git" }),
            new StoppedByScriptMarker(WasFound: false, Details: null),
            reloadFailureProvider: _manager);

        var status = ((SentinelCallToolResult<McpServerStatusResult>)tools.McpServerStatusTool("test reason", McpServerStatusToolListing.all, null)).SuccessData!;
        McpServerStatusDeclaredTool Tool(string name) => status.AllDeclaredTools.Single(t => t.Name == name);

        Assert.That(Tool("Build").ActiveForThisMode, Is.True);
        Assert.That(Tool("Git").ActiveForThisMode, Is.True);

        var createProject = Tool("CreateProject");
        Assert.That(createProject.ActiveForThisMode, Is.False, "Class is active but the tool is not allow-listed.");
        Assert.That(createProject.EnabledBy, Does.Contain("claude-lean").And.Contain("--mode Workspace or Claude"));
        Assert.That(createProject.EnabledBy, Does.Not.Contain("--include-tools"));

        // Under an allow-list every non-listed tool gets the claude-lean hint, even if its class is not active,
        // because --include-tools cannot widen an allow-list.
        Assert.That(Tool("ProjectDoc").EnabledBy, Does.Contain("claude-lean").And.Contain("--mode Workspace or Claude"));
        Assert.That(Tool("ProjectDoc").EnabledBy, Does.Not.Contain("--include-tools"));
        Assert.That(status.InactiveToolCount, Is.GreaterThan(2));
    }

    [Test]
    [Category("ServerStatusTools")] // sentinel:auto-category
    public void NoAllowList_InactiveClassKeepsOrdinaryClassLevelHint()
    {
        var modes = new Dictionary<string, IReadOnlyList<string>>
        {
            ["WorkspaceTools"] = ["Workspace", "Claude"],
            ["DocumentationTools"] = ["Workspace", "Claude"],
        };
        var none = new HashSet<string>();
        var tools = new ServerStatusTools(
            _manager,
            new ActiveToolSurface(
                "Workspace",
                new HashSet<string> { "Workspace" },
                none,
                none,
                new HashSet<string> { "WorkspaceTools" },
                modes),
            new StoppedByScriptMarker(WasFound: false, Details: null),
            reloadFailureProvider: _manager);

        var status = ((SentinelCallToolResult<McpServerStatusResult>)tools.McpServerStatusTool("test reason", McpServerStatusToolListing.all, null)).SuccessData!;

        Assert.That(
            status.AllDeclaredTools.Single(t => t.Name == "ProjectDoc").EnabledBy,
            Is.EqualTo("--mode Workspace or Claude, or --include-tools DocumentationTools"));
    }

    private McpServerStatusResult CallWithSurface(
        ActiveToolSurface surface,
        ToolSurfaceController? controller,
        ToolsetService? toolsets,
        McpServerStatusToolListing listing,
        string? filter = null)
    {
        var tools = new ServerStatusTools(
            _manager,
            surface,
            new StoppedByScriptMarker(WasFound: false, Details: null),
            toolsets: toolsets,
            surface: controller,
            reloadFailureProvider: _manager);

        var result = (SentinelCallToolResult<McpServerStatusResult>)tools.McpServerStatusTool("test reason", listing, filter);
        return result.SuccessData!;
    }

    private static McpServerPrimitiveCollection<McpServerTool> CreateCollection(params string[] toolNames)
    {
        var collection = new McpServerPrimitiveCollection<McpServerTool>();
        foreach (var name in toolNames)
        {
            collection.TryAdd(McpServerTool.Create((string reason) => reason, new McpServerToolCreateOptions { Name = name }));
        }

        return collection;
    }

    private static ActiveToolSurface NoActiveClasses()
    {
        var none = new HashSet<string>();
        return new ActiveToolSurface("test", none, none, none, new HashSet<string>(), null);
    }

    [Test]
    public void Listing_WithController_RuntimeToolsetToolIsActive_WithExposedBy()
    {
        var row = RowAfterEnabling("testCategories");

        Assert.That(row.ActiveForThisMode, Is.True);
        Assert.That(row.ExposedBy, Is.EqualTo("toolset:testCategories"));
    }

    // Names-overload wiring: the status row of TagTestCategories after the given SetEnabled(names, true) calls, in order.
    private McpServerStatusDeclaredTool RowAfterEnabling(params string[] namesInOrder)
    {
        var options = Options.Create(new McpServerOptions { ToolCollection = CreateCollection("McpServerStatus") });
        var registry = new ToolRegistry(
            new ServiceCollection().BuildServiceProvider(),
            [new ToolSurfaceStartupRequest([typeof(TestCategoryTaggingTools)])]);
        var filter = new ToolSurfaceFilter(Array.Empty<string>(), Array.Empty<string>());
        var controller = new ToolSurfaceController(options, registry: registry, filter: filter);
        var toolsets = new ToolsetService(
            controller,
            new TestDeclaredToolCatalog());
        foreach (var name in namesInOrder)
        {
            toolsets.SetEnabled([name], true);
        }

        var status = CallWithSurface(NoActiveClasses(), controller, toolsets, McpServerStatusToolListing.all, "TagTestCategories");
        return status.AllDeclaredTools.Single(t => t.Name == "TagTestCategories");
    }

    [TestCase("TagTestCategories")]
    [TestCase(nameof(TestCategoryTaggingTools))]
    public void Listing_WithController_ToolEnabledByToolOrClassName_IsExposedByRuntime(string name)
    {
        var row = RowAfterEnabling(name);

        Assert.That(row.ActiveForThisMode, Is.True);
        Assert.That(row.ExposedBy, Is.EqualTo("runtime"));
    }

    [Test]
    public void Listing_WithController_ToolAlreadyOn_KeepsItsFirstAttribution()
    {
        var row = RowAfterEnabling("TagTestCategories", "testCategories");

        Assert.That(row.ExposedBy, Is.EqualTo("runtime"));
    }

    private McpServerStatusResult CallRegisteredButDisabled(bool serveControlTool, string toolName, params string[] lockedNames)
    {
        var options = Options.Create(new McpServerOptions { ToolCollection = CreateCollection() });
        var registry = new ToolRegistry(
            new ServiceCollection().BuildServiceProvider(),
            [new ToolSurfaceStartupRequest([typeof(TestCategoryTaggingTools)])]);
        var startup = serveControlTool ? new[] { ToolSurfaceNames.ControlTool } : Array.Empty<string>();
        var filter = new ToolSurfaceFilter(startup, lockedNames);
        var controller = new ToolSurfaceController(options, registry: registry, filter: filter);
        var tools = new ServerStatusTools(
            _manager,
            NoActiveClasses(),
            new StoppedByScriptMarker(WasFound: false, Details: null),
            surface: controller,
            registry: registry,
            reloadFailureProvider: _manager);

        var result = (SentinelCallToolResult<McpServerStatusResult>)tools.McpServerStatusTool("test reason", McpServerStatusToolListing.all, toolName);
        return result.SuccessData!;
    }

    [Test]
    [Category("ServerStatusTools")]
    public void RegisteredButDisabledTool_WhenControlToolServed_HintsMcpToolsetControlByName()
    {
        var status = CallRegisteredButDisabled(serveControlTool: true, toolName: "TagTestCategories");

        var row = status.AllDeclaredTools.Single(t => t.Name == "TagTestCategories");
        Assert.That(row.ActiveForThisMode, Is.False);
        Assert.That(row.EnabledBy, Does.StartWith("registered but not enabled; "));
        Assert.That(row.EnabledBy, Does.Contain("names: [\"TagTestCategories\"]"));
        Assert.That(row.EnabledBy, Does.Contain("enables it for this server"));
    }

    [Test]
    [Category("ServerStatusTools")]
    public void RegisteredButDisabledTool_WhenControlToolNotServed_PointsAtStartupFixedSet()
    {
        var status = CallRegisteredButDisabled(serveControlTool: false, toolName: "TagTestCategories");

        var row = status.AllDeclaredTools.Single(t => t.Name == "TagTestCategories");
        Assert.That(row.ActiveForThisMode, Is.False);
        Assert.That(row.EnabledBy, Does.StartWith("registered but not enabled; this server does not serve "));
        Assert.That(row.EnabledBy, Does.Not.Contain("names:"));
    }

    [Test]
    [Category("ServerStatusTools")]
    public void Status_LockedName_OffersNoEnableCall()
    {
        var status = CallRegisteredButDisabled(serveControlTool: true, toolName: "TagTestCategories", lockedNames: "TagTestCategories");

        var row = status.AllDeclaredTools.Single(t => t.Name == "TagTestCategories");
        Assert.That(row.ActiveForThisMode, Is.False);
        Assert.That(row.EnabledBy, Is.Not.Null.And.Not.Contain(ToolSurfaceNames.ControlTool));
    }

    [Test]
    [Category("ServerStatusTools")]
    public void Status_ToolsetLaunch_ReportsNameAndSource()
    {
        var none = new HashSet<string>();
        var surface = new ActiveToolSurface(string.Empty, none, none, none, none,
            toolsetName: ToolSurfaceNames.SubAgentChild, source: ToolSurfaceSource.Shipped);

        var status = CallWithSurface(surface, null, null, McpServerStatusToolListing.none);

        Assert.That(status.ToolSurface.Toolset, Is.EqualTo(ToolSurfaceNames.SubAgentChild));
        Assert.That(status.ToolSurface.Source, Is.EqualTo(ToolSurfaceSource.Shipped));
    }

    [Test]
    public void Listing_WithController_AllowedButUnregisteredTool_ReportsMissingRegistration()
    {
        var collection = CreateCollection("McpServerStatus", "Git");
        var controller = new ToolSurfaceController(Options.Create(new McpServerOptions { ToolCollection = collection }));
        controller.Refresh("test");
        var none = new HashSet<string>();
        var surface = new ActiveToolSurface(
            "test",
            none,
            none,
            none,
            new HashSet<string> { "WorkspaceTools" },
            null,
            allowedToolNames: new HashSet<string> { "Build" });

        var status = CallWithSurface(surface, controller, null, McpServerStatusToolListing.inactive);

        var build = status.AllDeclaredTools.Single(t => t.Name == "Build");
        Assert.That(build.ActiveForThisMode, Is.False);
        Assert.That(build.EnabledBy, Does.Contain("not registered with the server"));
    }

    [Test]
    public void Listing_WithController_ReportsSurfaceVersionAndTrigger()
    {
        var collection = CreateCollection("McpServerStatus", "Git");
        var controller = new ToolSurfaceController(Options.Create(new McpServerOptions { ToolCollection = collection }));
        controller.Refresh("test");

        var status = CallWithSurface(NoActiveClasses(), controller, null, McpServerStatusToolListing.none);

        Assert.That(status.ToolSurface.SurfaceVersion, Is.EqualTo(1));
        Assert.That(status.ToolSurface.SurfaceTrigger, Is.EqualTo("test"));
        Assert.That(status.ToolSurface.SchemaPatches, Is.Not.Empty);
    }

    [Test]
    public void Listing_WithoutController_KeepsLegacyAnswer()
    {
        var status = Call(["WorkspaceTools"], McpServerStatusToolListing.all);

        var build = status.AllDeclaredTools.Single(t => t.Name == "Build");
        Assert.That(build.ActiveForThisMode, Is.True);
        Assert.That(status.ToolSurface.SurfaceVersion, Is.Null);
        Assert.That(status.ToolSurface.SurfaceTrigger, Is.Null);
    }

    // Controller over hand-made tools: ReplaceSnippet is recorded as stripped of validateOnApply (what the schema patch does on a
    // real host), and the given hide rules decide which rule wins and which win nothing.
    private static ToolSurfaceController ControllerWithHiddenParameter(IReadOnlyList<ParameterVisibilityRule> rules)
    {
        var collection = CreateCollection("McpServerStatus", "ReplaceSnippet");
        var replaceSnippet = collection.Single(t => t.ProtocolTool.Name == "ReplaceSnippet");
        StrippedToolParameters.Record(replaceSnippet, ["validateOnApply"]);
        var controller = new ToolSurfaceController(
            Options.Create(new McpServerOptions { ToolCollection = collection }),
            parameters: new ParameterSurface(new ToolParameterSurfaceOptions(rules)));
        controller.Refresh("test");
        return controller;
    }

    [Test]
    public void Listing_WithController_LeanProfile_ReportsHiddenParameterGroupWithOrigin()
    {
        var controller = ControllerWithHiddenParameter(
        [
            new ParameterVisibilityRule(null, "validateOnApply", ParameterVisibility.Hide, ParameterRuleSource.Profile, "--schema-profile=lean"),
        ]);

        var status = CallWithSurface(NoActiveClasses(), controller, null, McpServerStatusToolListing.inactive);

        var group = status.ToolSurface.HiddenParameterGroups?.Single();
        Assert.That(group, Is.Not.Null);
        Assert.That(group!.Parameter, Is.EqualTo("validateOnApply"));
        Assert.That(group.Source, Is.EqualTo(ParameterRuleSource.Profile));
        Assert.That(group.Origin, Is.EqualTo("--schema-profile=lean"));
        Assert.That(group.Tools, Is.EqualTo(new[] { "ReplaceSnippet" }));
        Assert.That(status.ToolSurface.UnmatchedHideRules, Is.Null);
    }

    [Test]
    public void Listing_ToolListingNone_OmitsParameterProvenance()
    {
        var controller = ControllerWithHiddenParameter(
        [
            new ParameterVisibilityRule(null, "validateOnApply", ParameterVisibility.Hide, ParameterRuleSource.Profile, "--schema-profile=lean"),
            new ParameterVisibilityRule(null, "validateOnAply", ParameterVisibility.Hide, ParameterRuleSource.EnvOrFlag, "--hide-params"),
        ]);

        var status = CallWithSurface(NoActiveClasses(), controller, null, McpServerStatusToolListing.none);

        Assert.That(status.ToolSurface.HiddenParameterGroups, Is.Null);
        Assert.That(status.ToolSurface.UnmatchedHideRules, Is.Null);
    }

    [Test]
    public void Listing_ReportsUnmatchedRule_ForMisspeltHideParam()
    {
        var controller = ControllerWithHiddenParameter(
        [
            new ParameterVisibilityRule(null, "validateOnAply", ParameterVisibility.Hide, ParameterRuleSource.EnvOrFlag, "--hide-params"),
        ]);

        var status = CallWithSurface(NoActiveClasses(), controller, null, McpServerStatusToolListing.all);

        var unmatched = status.ToolSurface.UnmatchedHideRules?.Single();
        Assert.That(unmatched, Is.Not.Null);
        Assert.That(unmatched!.Parameter, Is.EqualTo("validateOnAply"));
        Assert.That(unmatched.Source, Is.EqualTo(ParameterRuleSource.EnvOrFlag));
        // The misspelt rule won nothing, so the stripped parameter has no winning rule and no group.
        Assert.That(status.ToolSurface.HiddenParameterGroups, Is.Null);
    }

    [Test]
    public void ParameterProvenanceEnums_SerializeAsStrings_UnderMcpDefaultOptions()
    {
        var group = new HiddenParameterGroup("validateOnApply", ParameterRuleSource.Profile, "--schema-profile=lean", ["ReplaceSnippet"]);
        var rule = new ParameterVisibilityRule("Search", "nope", ParameterVisibility.Hide, ParameterRuleSource.EnvOrFlag, "--hide-params");

        var groupJson = JsonSerializer.Serialize(group, ModelContextProtocol.McpJsonUtilities.DefaultOptions);
        var ruleJson = JsonSerializer.Serialize(rule, ModelContextProtocol.McpJsonUtilities.DefaultOptions);

        Assert.That(groupJson, Does.Contain("\"source\":\"Profile\""));
        Assert.That(ruleJson, Does.Contain("\"source\":\"EnvOrFlag\""));
        Assert.That(ruleJson, Does.Contain("\"action\":\"Hide\""));
    }
}
