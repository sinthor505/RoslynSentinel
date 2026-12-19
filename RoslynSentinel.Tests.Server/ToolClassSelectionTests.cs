// ToolClassRegistry.SelectStartupToolTypes pins: which tool classes a launch selects, from DeclaredToolCatalog's lists.
//
// A class is selected when its class is always on (ServerStatusTools, McpToolSearchTools), or when it is in the active class set and is either
// not a claude-lean-only class (ToolsetControlTools, DeclarationTools, ParameterEditTools) or the launch is claude-lean.
// Only those four classes plus WorkspaceTools are probed here: they are the ones the rule treats differently, and the
// rest of the table behaves like WorkspaceTools.

using RoslynSentinel.Server.Advanced;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class ToolClassSelectionTests
{
    private static readonly string[] Probed =
    [
        "ServerStatusTools", "McpToolSearchTools", "ToolsetControlTools", "DeclarationTools", "ParameterEditTools", "WorkspaceTools",
    ];

    private static IEnumerable<TestCaseData> ActiveSetCases()
    {
        string[] everything = ["ToolsetControlTools", "DeclarationTools", "ParameterEditTools", "WorkspaceTools"];

        yield return new TestCaseData(Array.Empty<string>(), false, new[] { "ServerStatusTools", "McpToolSearchTools" })
            .SetName("NothingActive_NotClaudeLean_SelectsOnlyTheAlwaysOnClass");
        yield return new TestCaseData(Array.Empty<string>(), true, new[] { "ServerStatusTools", "McpToolSearchTools" })
            .SetName("NothingActive_ClaudeLean_SelectsOnlyTheAlwaysOnClass");
        yield return new TestCaseData(new[] { "WorkspaceTools" }, false, new[] { "ServerStatusTools", "McpToolSearchTools", "WorkspaceTools" })
            .SetName("OrdinaryClassActive_NotClaudeLean_IsSelected");
        yield return new TestCaseData(new[] { "WorkspaceTools" }, true, new[] { "ServerStatusTools", "McpToolSearchTools", "WorkspaceTools" })
            .SetName("OrdinaryClassActive_ClaudeLean_IsSelected");
        yield return new TestCaseData(everything, false, new[] { "ServerStatusTools", "McpToolSearchTools", "WorkspaceTools" })
            .SetName("ClaudeLeanOnlyClassesActive_NotClaudeLean_AreDropped");
        yield return new TestCaseData(everything, true,
                new[] { "ServerStatusTools", "McpToolSearchTools", "ToolsetControlTools", "DeclarationTools", "ParameterEditTools", "WorkspaceTools" })
            .SetName("ClaudeLeanOnlyClassesActive_ClaudeLean_AreSelected");
        yield return new TestCaseData(new[] { "ToolsetControlTools", "ParameterEditTools", "WorkspaceTools" }, true,
                new[] { "ServerStatusTools", "McpToolSearchTools", "ToolsetControlTools", "ParameterEditTools", "WorkspaceTools" })
            .SetName("ClaudeLean_ClassMissingFromTheActiveSet_IsNotSelected");
        yield return new TestCaseData(new[] { "DeclarationTools" }, true, new[] { "ServerStatusTools", "McpToolSearchTools", "DeclarationTools" })
            .SetName("ClaudeLeanOnlyClassAlone_ClaudeLean_IsSelected");
    }

    [TestCaseSource(nameof(ActiveSetCases))]
    public void SelectStartupToolTypes_ActiveSet_SelectsTheExpectedProbedClasses(string[] active, bool claudeLean, string[] expected)
    {
        var activeSet = new HashSet<string>(active, StringComparer.OrdinalIgnoreCase);

        var selected = ToolClassRegistry.SelectStartupToolTypes(DeclaredToolCatalog.Instance.BasicTypes, activeSet, claudeLean);

        Assert.That(ProbedNames(selected), Is.EquivalentTo(expected));
    }

    private static IEnumerable<TestCaseData> LaunchArgumentCases()
    {
        yield return new TestCaseData(new[] { "--mode=claude-lean" },
                new[] { "ServerStatusTools", "McpToolSearchTools", "ToolsetControlTools", "DeclarationTools", "ParameterEditTools", "WorkspaceTools" })
            .SetName("ClaudeLean_SelectsTheClaudeLeanOnlyClasses");
        yield return new TestCaseData(new[] { "--mode=claude-lean", "--exclude-tools=DeclarationTools" },
                new[] { "ServerStatusTools", "McpToolSearchTools", "ToolsetControlTools", "ParameterEditTools", "WorkspaceTools" })
            .SetName("ClaudeLean_ExcludeDeclarationTools_DropsOnlyThatClass");
        yield return new TestCaseData(new[] { "--mode=claude-lean", "--exclude-tools=ServerStatusTools" },
                new[] { "ServerStatusTools", "McpToolSearchTools", "ToolsetControlTools", "DeclarationTools", "ParameterEditTools", "WorkspaceTools" })
            .SetName("ClaudeLean_ExcludeAlwaysOnClass_StillSelectsIt");
        yield return new TestCaseData(new[] { "--mode=Workspace", "--include-tools=ParameterEditTools" },
                new[] { "ServerStatusTools", "McpToolSearchTools", "WorkspaceTools" })
            .SetName("OutsideClaudeLean_IncludeParameterEditTools_IsDropped");
        yield return new TestCaseData(new[] { "--mode=Workspace", "--include-tools=DeclarationTools,ToolsetControlTools" },
                new[] { "ServerStatusTools", "McpToolSearchTools", "WorkspaceTools" })
            .SetName("OutsideClaudeLean_IncludeClaudeLeanOnlyClasses_AreDropped");
        yield return new TestCaseData(new[] { "--mode=Workspace" },
                new[] { "ServerStatusTools", "McpToolSearchTools", "WorkspaceTools" })
            .SetName("WorkspaceMode_SelectsTheOrdinaryClassOnly");
    }

    [TestCaseSource(nameof(LaunchArgumentCases))]
    public void SelectStartupToolTypes_LaunchArguments_SelectsTheExpectedProbedClasses(string[] args, string[] expected)
    {
        var allModes = new HashSet<string>(ToolClassRegistry.ModeToToolClasses.Keys, StringComparer.OrdinalIgnoreCase);
        ServerStartupHelpers.ParseArgs(
            args, allModes,
            out _, out var activeModes, out _, out _, out var includeTools, out var excludeTools, out _);
        var active = ServerStartupHelpers.ResolveActiveToolClasses(
            activeModes, ToolClassRegistry.ModeToToolClasses, includeTools, excludeTools);

        var selected = ToolClassRegistry.SelectStartupToolTypes(
            DeclaredToolCatalog.Instance.BasicTypes, active, activeModes.Contains(ToolClassRegistry.ClaudeLeanMode));

        Assert.That(ProbedNames(selected), Is.EquivalentTo(expected));
    }

    [Test]
    public void SelectStartupToolTypes_AdvancedClasses_FollowTheSameRule()
    {
        var active = new HashSet<string>(["SubAgentTools", "DeclarationTools"], StringComparer.OrdinalIgnoreCase);

        var selected = ToolClassRegistry.SelectStartupToolTypes(DeclaredToolCatalog.Instance.AdvancedTypes, active, claudeLean: false);

        Assert.That(selected.Select(t => t.Name), Is.EqualTo(new[] { "SubAgentTools" }),
            "ServerStatusTools is not an Advanced class, and DeclarationTools is a Basic class.");
    }

    [Test]
    public void SelectStartupToolTypes_SelectsTheSameClasses_WhateverTheActiveSetOrder()
    {
        var active = new HashSet<string>(DeclaredToolCatalog.Instance.BasicTypes.Reverse().Select(t => t.Name), StringComparer.OrdinalIgnoreCase);

        var selected = ToolClassRegistry.SelectStartupToolTypes(DeclaredToolCatalog.Instance.BasicTypes, active, claudeLean: true);

        // Selection only: the order of the returned types is not pinned here (tools/list order belongs to ToolRegistry).
        Assert.That(selected, Is.EquivalentTo(DeclaredToolCatalog.Instance.BasicTypes));
    }

    private static string[] ProbedNames(IReadOnlyList<Type> selected) =>
        selected.Select(t => t.Name).Where(n => Probed.Contains(n, StringComparer.Ordinal)).ToArray();
}
