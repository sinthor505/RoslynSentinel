using RoslynSentinel.Server.Advanced;

namespace RoslynSentinel.Tests.Server;

// Coverage for LegacyModeToolset.ForModes, the resolved-surface form of the legacy mode-set registration.
// ForModes must build the same surface as LegacyModeToolset.Build with empty include, exclude and hide sets,
// and must forward its hide, include and exclude inputs. Assertions are on tool-name sets and the toolset name only.
[TestFixture]
[Category("ToolClassRegistry")]
public class LegacyModeToolsetForModesTests
{
    private const string ClaudeLeanMode = "claude-lean";
    private const string WorkspaceMode = "Workspace";
    private const string AllKeysSelector = "AllKeys";

    [TestCase(ClaudeLeanMode)]
    [TestCase(WorkspaceMode)]
    [TestCase(AllKeysSelector)]
    public void ForModes_ModeSet_ServesTheNamesBuildServes(string selector)
    {
        var served = LegacyModeToolset.ForModes(ModesFor(selector));
        var built = LegacyModeToolset.Build(ModesFor(selector), NoNames(), NoNames(), NoHidden(), DeclaredToolCatalog.Instance);

        Assert.That(served.EnabledToolNames, Is.Not.Empty);
        Assert.That(served.EnabledToolNames, Is.EquivalentTo(built.EnabledToolNames));
        Assert.That(served.LockedToolNames, Is.EquivalentTo(built.LockedToolNames));
        Assert.That(served.ToolsetName, Is.EqualTo(built.ToolsetName));
    }

    [Test]
    public void ForModes_HideTools_ExcludesTheHiddenTool()
    {
        var baseline = LegacyModeToolset.ForModes(ModesFor(WorkspaceMode));
        var hiddenTool = baseline.EnabledToolNames.OrderBy(n => n, StringComparer.Ordinal).First();
        var hide = new HashSet<string>([hiddenTool], StringComparer.Ordinal);

        var withHide = LegacyModeToolset.ForModes(ModesFor(WorkspaceMode), hideTools: hide);

        Assert.That(baseline.EnabledToolNames, Does.Contain(hiddenTool));
        Assert.That(withHide.EnabledToolNames, Does.Not.Contain(hiddenTool));
    }

    [Test]
    public void ForModes_IncludeAndExclude_AreForwarded()
    {
        var baseline = LegacyModeToolset.ForModes(ModesFor(WorkspaceMode));
        var workspaceClasses = ToolClassRegistry.ModeToToolClasses[WorkspaceMode];

        // Exclude: the first Workspace class that serves at least one tool in the baseline.
        var excludeClass = workspaceClasses.First(c => ServesAnyOf(c, baseline.EnabledToolNames));

        // Include: the first class of another mode (never a Workspace class) that serves a tool once included.
        var includeClass = ToolClassRegistry.ModeToToolClasses
            .Where(kv => !string.Equals(kv.Key, WorkspaceMode, StringComparison.OrdinalIgnoreCase))
            .SelectMany(kv => kv.Value)
            .Where(c => !workspaceClasses.Contains(c))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(c => c, StringComparer.Ordinal)
            .First(c => ServesAnyOf(c, EnabledWithInclude(c)));

        var include = new HashSet<string>([includeClass], StringComparer.OrdinalIgnoreCase);
        var exclude = new HashSet<string>([excludeClass], StringComparer.OrdinalIgnoreCase);

        var served = LegacyModeToolset.ForModes(ModesFor(WorkspaceMode), include, exclude);
        var built = LegacyModeToolset.Build(ModesFor(WorkspaceMode), include, exclude, NoHidden(), DeclaredToolCatalog.Instance);

        Assert.That(served.EnabledToolNames, Is.EquivalentTo(built.EnabledToolNames));
        Assert.That(ToolsOfClass(includeClass).Where(t => served.EnabledToolNames.Contains(t)), Is.Not.Empty);
        Assert.That(ToolsOfClass(excludeClass).Where(t => served.EnabledToolNames.Contains(t)), Is.Empty);
        Assert.That(served.EnabledToolNames, Is.Not.EquivalentTo(baseline.EnabledToolNames));
    }

    private static HashSet<string> ModesFor(string selector) => selector == AllKeysSelector
        ? new HashSet<string>(ToolClassRegistry.ModeToToolClasses.Keys, StringComparer.OrdinalIgnoreCase)
        : new HashSet<string>([selector], StringComparer.OrdinalIgnoreCase);

    private static HashSet<string> NoNames() => new(StringComparer.OrdinalIgnoreCase);

    private static HashSet<string> NoHidden() => new(StringComparer.Ordinal);

    private static IReadOnlyList<string> ToolsOfClass(string className) => DeclaredToolCatalog.Instance.ClassByTool
        .Where(kv => string.Equals(kv.Value, className, StringComparison.Ordinal))
        .Select(kv => kv.Key)
        .OrderBy(n => n, StringComparer.Ordinal)
        .ToList();

    private static bool ServesAnyOf(string className, IReadOnlySet<string> enabled) =>
        ToolsOfClass(className).Any(tool => enabled.Contains(tool));

    private static IReadOnlySet<string> EnabledWithInclude(string className) => LegacyModeToolset.ForModes(
        ModesFor(WorkspaceMode),
        new HashSet<string>([className], StringComparer.OrdinalIgnoreCase)).EnabledToolNames;
}
