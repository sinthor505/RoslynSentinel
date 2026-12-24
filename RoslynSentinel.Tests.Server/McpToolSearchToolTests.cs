using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using ModelContextProtocol.Server;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("McpToolSearchTools")]
[Category("McpDeclaredTool")] // sentinel:auto-category
public class McpToolSearchToolTests
{
    private static readonly string[] ActiveClasses = ["WorkspaceTools"];

    private static ActiveToolSurface Surface(
        IEnumerable<string>? activeClasses = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? classModes = null,
        IEnumerable<string>? excluded = null)
    {
        var none = new HashSet<string>();
        return new ActiveToolSurface("test", none, none, new HashSet<string>(excluded ?? []), new HashSet<string>(activeClasses ?? ActiveClasses), classModes);
    }

    private static ActiveToolSurface NoActiveClasses() => Surface([]);

    private static ToolRegistry Registry() =>
        new(new ServiceCollection().BuildServiceProvider(), [new ToolSurfaceStartupRequest(DeclaredToolCatalog.Instance.ToolClassTypes.ToArray())]);

    private static McpToolSearchResult Call(
        McpToolSearchMode mode,
        string? toolNames = null,
        string? nameFilter = null,
        ToolRegistry? registry = null,
        ActiveToolSurface? surface = null,
        ToolSurfaceController? controller = null,
        ToolsetService? toolsets = null) =>
        new McpToolSearchTools(surface ?? Surface(), registry ?? Registry(), toolsets, controller)
            .McpToolSearchTool("test reason", mode, toolNames, nameFilter);

    private static IReadOnlyList<McpDeclaredTool> Rows(
        ActiveToolSurface surface,
        string? nameFilter = null,
        ToolRegistry? registry = null,
        ToolSurfaceController? controller = null,
        ToolsetService? toolsets = null) =>
        Call(McpToolSearchMode.showList, nameFilter: nameFilter, registry: registry, surface: surface, controller: controller, toolsets: toolsets).Tools!;

    [Test]
    public void ShowList_ReturnsEveryDeclaredToolWithActiveFlag()
    {
        var result = Call(McpToolSearchMode.showList);

        var tools = result.Tools!;
        var declared = McpToolSchemaPatcher.DiscoverAllDeclaredTools(AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetName().Name?.StartsWith("RoslynSentinel", StringComparison.Ordinal) == true)
            .ToArray()).Count();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(tools, Has.Count.EqualTo(declared));
            var build = tools.Single(t => t.Name == "Build");
            Assert.That(build.ActiveForThisMode, Is.True);
            Assert.That(build.ClassName, Is.EqualTo("WorkspaceTools"));
            Assert.That(tools.Single(t => t.Name == "Git").ActiveForThisMode, Is.False);
            Assert.That(tools.Single(t => t.Name == ToolSurfaceNames.SearchTool).ActiveForThisMode, Is.True);
            Assert.That(result.Schemas, Is.Null);
        }
    }

    [Test]
    public void ShowList_NameFilter_NarrowsRows()
    {
        var tools = Rows(Surface(), nameFilter: "gittools");

        Assert.That(tools, Is.Not.Empty);
        Assert.That(tools.Select(t => t.ClassName), Has.All.EqualTo("GitTools"));
    }

    // McpToolSearch, McpServerStatus, ActiveToolSurface.IsCallable and ToolsetService all map a tool name to ONE declaring
    // class and assume no other class declares the same name; this scan fails the day a second class does.
    [Test]
    public void EveryToolName_IsDeclaredByExactlyOneClass()
    {
        _ = typeof(WorkspaceTools).Assembly; // make sure Tools.Basic is loaded before scanning
        _ = typeof(RoslynSentinel.Tools.Core.ToolCall).Assembly;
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

    [TestCase(ToolSurfaceNames.StatusTool)]
    [TestCase(ToolSurfaceNames.SearchTool)]
    public void ShowList_AlwaysAvailableTool_IsActive_EvenWhenNoClassesAreActive(string name)
    {
        var self = Rows(NoActiveClasses()).Single(t => t.Name == name);

        Assert.That(self.ActiveForThisMode, Is.True);
        Assert.That(self.EnabledBy, Is.Null);
    }

    [Test]
    public void ShowList_EveryInactiveRow_AndOnlyThose_ExplainsHowToEnableIt()
    {
        var modes = new Dictionary<string, IReadOnlyList<string>> { ["GitTools"] = ["Workspace", "Claude"] };
        var tools = Rows(Surface(classModes: modes));

        var inactive = tools.Where(t => !t.ActiveForThisMode).ToList();
        Assert.That(inactive, Is.Not.Empty);
        Assert.That(inactive, Has.All.Matches<McpDeclaredTool>(t => !string.IsNullOrEmpty(t.EnabledBy)));
        Assert.That(tools.Where(t => t.ActiveForThisMode), Has.All.Matches<McpDeclaredTool>(t => t.EnabledBy is null));
        Assert.That(tools.Single(t => t.Name == "Git").EnabledBy, Is.EqualTo("--mode Workspace or Claude, or --include-tools GitTools"));
    }

    [Test]
    public void ExcludedClass_SaysToRemoveItFromExcludeTools()
    {
        var tools = Rows(Surface([], excluded: ["GitTools"]), nameFilter: "Git");

        Assert.That(tools.Single(t => t.Name == "Git").EnabledBy, Does.Contain("--exclude-tools GitTools"));
    }

    [Test]
    public void GitRemote_IsDeclaredByItsOwnClass_AndExplainsHowToEnableIt()
    {
        var modes = new Dictionary<string, IReadOnlyList<string>> { ["GitRemoteTools"] = ["Workspace", "Claude"] };
        var gitRemote = Rows(Surface(["GitTools"], modes), nameFilter: "GitRemote").Single(t => t.Name == "GitRemote");

        Assert.That(gitRemote.ClassName, Is.EqualTo("GitRemoteTools"));
        Assert.That(gitRemote.ActiveForThisMode, Is.False);
        Assert.That(gitRemote.EnabledBy, Is.EqualTo("--mode Workspace or Claude, or --include-tools GitRemoteTools"));
    }

    [Test]
    public void TypedMember_IsDeclaredByItsOwnClass_AndExplainsHowToEnableIt()
    {
        var modes = new Dictionary<string, IReadOnlyList<string>> { ["TypedMemberTools"] = ["Refactor", "Claude"] };
        var typedMember = Rows(Surface(["RefactoringStructuralTools"], modes), nameFilter: "TypedMember").Single(t => t.Name == "TypedMember");

        Assert.That(typedMember.ClassName, Is.EqualTo("TypedMemberTools"));
        Assert.That(typedMember.ActiveForThisMode, Is.False);
        Assert.That(typedMember.EnabledBy, Is.EqualTo("--mode Refactor or Claude, or --include-tools TypedMemberTools"));
    }

    [Test]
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
        var surface = new ActiveToolSurface(
            "claude-lean",
            new HashSet<string> { "claude-lean" },
            none,
            none,
            new HashSet<string> { "WorkspaceTools", "GitTools" },
            modes,
            allowedToolNames: new HashSet<string> { "Build", "Git" });

        var tools = Rows(surface);
        McpDeclaredTool Tool(string name) => tools.Single(t => t.Name == name);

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
        Assert.That(tools.Count(t => !t.ActiveForThisMode), Is.GreaterThan(2));
    }

    [Test]
    public void NoAllowList_InactiveClassKeepsOrdinaryClassLevelHint()
    {
        var modes = new Dictionary<string, IReadOnlyList<string>>
        {
            ["WorkspaceTools"] = ["Workspace", "Claude"],
            ["DocumentationTools"] = ["Workspace", "Claude"],
        };

        var tools = Rows(Surface(classModes: modes));

        Assert.That(
            tools.Single(t => t.Name == "ProjectDoc").EnabledBy,
            Is.EqualTo("--mode Workspace or Claude, or --include-tools DocumentationTools"));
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

    [Test]
    public void ShowList_WithController_RuntimeToolsetToolIsActive_WithExposedBy()
    {
        var row = RowAfterEnabling("testCategories");

        Assert.That(row.ActiveForThisMode, Is.True);
        Assert.That(row.ExposedBy, Is.EqualTo("toolset:testCategories"));
    }

    // Names-overload wiring: the listing row of TagTestCategories after the given SetEnabled(names, true) calls, in order.
    private static McpDeclaredTool RowAfterEnabling(params string[] namesInOrder)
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

        return Rows(NoActiveClasses(), "TagTestCategories", registry, controller, toolsets)
            .Single(t => t.Name == "TagTestCategories");
    }

    [TestCase("TagTestCategories")]
    [TestCase(nameof(TestCategoryTaggingTools))]
    public void ShowList_WithController_ToolEnabledByToolOrClassName_IsExposedByRuntime(string name)
    {
        var row = RowAfterEnabling(name);

        Assert.That(row.ActiveForThisMode, Is.True);
        Assert.That(row.ExposedBy, Is.EqualTo("runtime"));
    }

    [Test]
    public void ShowList_WithController_ToolAlreadyOn_KeepsItsFirstAttribution()
    {
        var row = RowAfterEnabling("TagTestCategories", "testCategories");

        Assert.That(row.ExposedBy, Is.EqualTo("runtime"));
    }

    private static McpDeclaredTool RegisteredButDisabledRow(bool serveControlTool, params string[] lockedNames)
    {
        var options = Options.Create(new McpServerOptions { ToolCollection = CreateCollection() });
        var registry = new ToolRegistry(
            new ServiceCollection().BuildServiceProvider(),
            [new ToolSurfaceStartupRequest([typeof(TestCategoryTaggingTools)])]);
        var startup = serveControlTool ? new[] { ToolSurfaceNames.ControlTool } : Array.Empty<string>();
        var filter = new ToolSurfaceFilter(startup, lockedNames);
        var controller = new ToolSurfaceController(options, registry: registry, filter: filter);

        return Rows(NoActiveClasses(), "TagTestCategories", registry, controller)
            .Single(t => t.Name == "TagTestCategories");
    }

    [Test]
    public void RegisteredButDisabledTool_WhenControlToolServed_HintsMcpToolsetControlByName()
    {
        var row = RegisteredButDisabledRow(serveControlTool: true);

        Assert.That(row.ActiveForThisMode, Is.False);
        Assert.That(row.EnabledBy, Does.StartWith("registered but not enabled; "));
        Assert.That(row.EnabledBy, Does.Contain("names: [\"TagTestCategories\"]"));
        Assert.That(row.EnabledBy, Does.Contain("enables it for this server"));
    }

    [Test]
    public void RegisteredButDisabledTool_WhenControlToolNotServed_PointsAtStartupFixedSet()
    {
        var row = RegisteredButDisabledRow(serveControlTool: false);

        Assert.That(row.ActiveForThisMode, Is.False);
        Assert.That(row.EnabledBy, Does.StartWith("registered but not enabled; this server does not serve "));
        Assert.That(row.EnabledBy, Does.Not.Contain("names:"));
        Assert.That(row.EnabledBy, Does.Not.Contain(ToolSurfaceNames.StatusTool));
    }

    [Test]
    public void ShowList_LockedName_OffersNoEnableCall()
    {
        var row = RegisteredButDisabledRow(serveControlTool: true, "TagTestCategories");

        Assert.That(row.ActiveForThisMode, Is.False);
        Assert.That(row.EnabledBy, Is.Not.Null.And.Not.Contain(ToolSurfaceNames.ControlTool));
    }

    [Test]
    public void ShowList_WithController_AllowedButUnregisteredTool_ReportsMissingRegistration()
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

        var build = Rows(surface, controller: controller).Single(t => t.Name == "Build");

        Assert.That(build.ActiveForThisMode, Is.False);
        Assert.That(build.EnabledBy, Does.Contain("not registered with the server"));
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
    public void ShowList_WithController_LeanProfile_ReportsHiddenParameterGroupWithOrigin()
    {
        var controller = ControllerWithHiddenParameter(
        [
            new ParameterVisibilityRule(null, "validateOnApply", ParameterVisibility.Hide, ParameterRuleSource.Profile, "--schema-profile=lean"),
        ]);

        var result = Call(McpToolSearchMode.showList, surface: NoActiveClasses(), controller: controller);

        var group = result.HiddenParameterGroups?.Single();
        Assert.That(group, Is.Not.Null);
        Assert.That(group!.Parameter, Is.EqualTo("validateOnApply"));
        Assert.That(group.Source, Is.EqualTo(ParameterRuleSource.Profile));
        Assert.That(group.Origin, Is.EqualTo("--schema-profile=lean"));
        Assert.That(group.Tools, Is.EqualTo(new[] { "ReplaceSnippet" }));
        Assert.That(result.UnmatchedHideRules, Is.Null);
    }

    [Test]
    public void ShowSchemas_OmitsParameterProvenance()
    {
        var controller = ControllerWithHiddenParameter(
        [
            new ParameterVisibilityRule(null, "validateOnApply", ParameterVisibility.Hide, ParameterRuleSource.Profile, "--schema-profile=lean"),
            new ParameterVisibilityRule(null, "validateOnAply", ParameterVisibility.Hide, ParameterRuleSource.EnvOrFlag, "--hide-params"),
        ]);

        var result = Call(McpToolSearchMode.showSchemas, "Git", surface: NoActiveClasses(), controller: controller);

        Assert.That(result.HiddenParameterGroups, Is.Null);
        Assert.That(result.UnmatchedHideRules, Is.Null);
    }

    [Test]
    public void ShowList_ReportsUnmatchedRule_ForMisspeltHideParam()
    {
        var controller = ControllerWithHiddenParameter(
        [
            new ParameterVisibilityRule(null, "validateOnAply", ParameterVisibility.Hide, ParameterRuleSource.EnvOrFlag, "--hide-params"),
        ]);

        var result = Call(McpToolSearchMode.showList, surface: NoActiveClasses(), controller: controller);

        var unmatched = result.UnmatchedHideRules?.Single();
        Assert.That(unmatched, Is.Not.Null);
        Assert.That(unmatched!.Parameter, Is.EqualTo("validateOnAply"));
        Assert.That(unmatched.Source, Is.EqualTo(ParameterRuleSource.EnvOrFlag));
        // The misspelt rule won nothing, so the stripped parameter has no winning rule and no group.
        Assert.That(result.HiddenParameterGroups, Is.Null);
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

    [Test]
    public void ShowSchemas_InactiveTool_ReturnsServedSchema()
    {
        var registry = Registry();

        var result = Call(McpToolSearchMode.showSchemas, "Git", registry: registry);

        var schema = result.Schemas!.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(schema.Name, Is.EqualTo("Git"));
            Assert.That(schema.InputSchema.GetRawText(), Is.EqualTo(registry.Find("Git")!.ProtocolTool.InputSchema.GetRawText()));
            Assert.That(schema.Active, Is.False);
            Assert.That(schema.EnabledBy, Is.Not.Null.And.Not.Empty);
            Assert.That(result.UnknownNames, Is.Null);
        }
    }

    [Test]
    public void ShowSchemas_UnknownName_ReturnsSuggestions()
    {
        var result = Call(McpToolSearchMode.showSchemas, "Buidl");

        var unknown = result.UnknownNames!.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(unknown.Name, Is.EqualTo("Buidl"));
            Assert.That(unknown.Suggestions, Does.Contain("Build"));
            Assert.That(result.Schemas, Is.Empty);
        }
    }

    [Test]
    public void ShowSchemas_MoreThanCap_Refuses()
    {
        var names = string.Join(",", Enumerable.Range(0, McpToolSearchTools.MaxSchemaNames + 1).Select(i => "Tool" + i));

        var refusal = Assert.Throws<InvalidArgumentException>(() => Call(McpToolSearchMode.showSchemas, names));

        Assert.That(refusal!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [TestCase(McpToolSearchMode.showList, "Git", null)]
    [TestCase(McpToolSearchMode.showSchemas, "Git", "Git")]
    [TestCase(McpToolSearchMode.showSchemas, null, "Git")]
    [TestCase(McpToolSearchMode.showSchemas, null, null)]
    public void WrongParameterForMode_Refuses(McpToolSearchMode mode, string? toolNames, string? nameFilter)
    {
        var refusal = Assert.Throws<InvalidArgumentException>(() => Call(mode, toolNames, nameFilter));

        Assert.That(refusal!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public void IsCallable_IsTrueForTheSearchTool_WithoutItsClassBeingActive()
    {
        Assert.That(Surface().IsCallable(ToolSurfaceNames.SearchTool), Is.True);
    }
}
