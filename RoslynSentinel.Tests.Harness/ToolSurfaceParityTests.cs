// Parity oracle: the tool surface a registration serves, pinned in golden files (ToolSurfaceGolden/ beside this file) so a
// change to tool registration cannot silently change what a client sees.
// Update the goldens with ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1 (see ToolSurfaceGolden); that run writes them and fails.
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Engines.Core.Snippets;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Tests.Harness;

[TestFixture]
[Category("Ratchet")]
[NonParallelizable] // mutates the process-wide SchemaOptions and ReplaceSnippetOptions and the ROSLYNSENTINEL_* environment
public class ToolSurfaceParityTests
{
    // Environment variables that feed the process statics reset below; saved in SetUp and restored in TearDown.
    private readonly Dictionary<string, string?> _savedEnvironment = new(StringComparer.Ordinal);

    [SetUp]
    public void SetUp()
    {
        _savedEnvironment.Clear();
        foreach (var name in ControlledEnvironmentVariables())
        {
            _savedEnvironment[name] = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, null);
        }

        ResetStatics();
    }

    [TearDown]
    public void TearDown()
    {
        // Statics first, while the variables are still cleared, so they return to their defaults rather than to the caller's environment.
        ResetStatics();
        foreach (var (name, value) in _savedEnvironment)
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        _savedEnvironment.Clear();
    }

    private static IEnumerable<string> ControlledEnvironmentVariables()
    {
        var names = new HashSet<string>(StringComparer.Ordinal) { "ROSLYNSENTINEL_SCHEMA_PROFILE", "ROSLYNSENTINEL_HIDE_PARAMS" };
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key && key.StartsWith("ROSLYNSENTINEL_REPLACE_SNIPPET_", StringComparison.Ordinal))
            {
                names.Add(key);
            }
        }

        return names;
    }

    private static void ResetStatics()
    {
        // Same reset as HiddenParametersParityTests, plus ReplaceSnippetOptions (its limits appear in the ReplaceSnippet schema text).
        // Both Configure calls read the environment, which SetUp has cleared, so they land on the built-in defaults.
        SchemaOptions.Configure([]);
        ReplaceSnippetOptions.Configure([]);
    }

    /// <summary>
    /// Serves the tools of one launch: <paramref name="argv"/> (space-separated, e.g. <c>--mode=all</c>) goes through
    /// <see cref="StartupSettings.ConfigureAll(IReadOnlyList{string}, System.Reflection.Assembly, SettingScope)"/> as in ServerStdio.Startup,
    /// then the resolved surface goes through <c>AddRoslynSentinelToolsAdvanced</c> (or <c>AddRoslynSentinelToolsBasic</c> when
    /// <paramref name="basic"/>). The settings are reconfigured with no arguments afterwards. No case may use the static-setting
    /// flags (--schema-profile, --hide-params).
    /// </summary>
    internal static Task<IReadOnlyList<Tool>> ListToolsForArgvAsync(string argv, bool basic = false)
    {
        var args = argv.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var surface = ResolveSurfaceForArgv(args);

        return ToolSurfaceGolden.ListToolsAsync((mcpBuilder, services) =>
        {
            if (basic)
            {
                mcpBuilder.AddRoslynSentinelToolsBasic(services, surface);
            }
            else
            {
                mcpBuilder.AddRoslynSentinelToolsAdvanced(services, surface);
            }
        });
    }

    private static ToolsetResolveResult ResolveSurfaceForArgv(string[] args)
    {
        const SettingScope scopes = SettingScope.Server | SettingScope.ServerStdio;
        var serverAssembly = typeof(DeclaredToolCatalog).Assembly;
        try
        {
            var report = StartupSettings.ConfigureAll(args, serverAssembly, scopes);
            Assert.That(report.Problems, Is.Empty);
            return ToolSurfaceSettings.Resolved!;
        }
        finally
        {
            // The settings are process-wide statics: put the flag values back to their defaults.
            StartupSettings.ConfigureAll([], serverAssembly, scopes);
        }
    }

    [Test]
    public async Task ModeAll_Advanced_MatchesGolden()
    {
        var tools = await ListToolsForArgvAsync("--mode=all");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(tools, Is.Not.Empty);
            Assert.That(tools.Select(t => t.Name).GroupBy(n => n, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key),
                Is.Empty, "tool names must be unique");
        }

        ToolSurfaceGolden.AssertMatchesGolden("mode-all-advanced", tools);
    }

    // --mode=WholeFileWrite alone starts: ValidateOnBuild constructs every selected class, and the registration serves its tools.
    [Test]
    public async Task Mode_WholeFileWrite_Alone_Starts()
    {
        var tools = await ListToolsForArgvAsync("--mode=WholeFileWrite");

        Assert.That(tools, Is.Not.Empty);
    }

    /// <summary>
    /// The case matrix. Each case name is also the golden file name.
    /// One case per <see cref="ToolClassRegistry.ModeToToolClasses"/> key (ordinal order), then the Basic, child,
    /// PlanStepRunner, edge and transcript-replay surfaces. <c>--include-tools=RefactoringTools</c> is deliberately absent.
    /// </summary>
    private static IEnumerable<TestCaseData> Cases()
    {
        foreach (var mode in ToolClassRegistry.ModeToToolClasses.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            yield return Case("mode-" + mode, "--mode=" + mode);
        }

        yield return Case("basic-mode-all", "--mode=all", basic: true);
        yield return Case("basic-mode-Refactor+Workspace", "--mode=Refactor,Workspace", basic: true);
        yield return Case("basic-claude-lean", "--mode=claude-lean", basic: true);

        yield return Case("claude-lean+subagenteval", "--mode=claude-lean,subagenteval");
        yield return Case("claude-lean-exclude-AdminTools", "--mode=claude-lean --exclude-tools=AdminTools,ServerControlTools");
        yield return Case("mode-Workspace-hide-Git-ReadFile", "--mode=Workspace --hide-tools=Git,ReadFile");

        // SubAgent child: pins the legacy flags the sub-agent child used before the subagent-child toolset.
        yield return Case("subagent-child", "--mode=Claude-Lean --exclude-tools=SubAgentTools,SubAgentEvalTools --hide-tools=WriteFile");

        yield return Case(
            "planstep-default-include",
            "--include-tools=WorkspaceTools,WorkspaceManagementTools,WorkspaceReadNavigationTools,SearchTools,LargeResultTools,WholeFileWriteTools,RefactoringStructuralTools,"
            + "RefactoringSignatureTools,RefactoringExtractionDocsTools,CoreRefactoringTools");

        // Edge pins: a claude-lean-only class outside claude-lean registers nothing today; a single include class.
        yield return Case("mode-Workspace-include-DeclarationTools", "--mode=Workspace --include-tools=DeclarationTools");
        yield return Case("include-WorkspaceTools", "--include-tools=WorkspaceTools");

        // Transcript replay: TranscriptReplayTests.ActiveModes, expressed as --mode.
        yield return Case("transcript-replay", "--mode=Generation,Refactor,Workspace");
    }

    [TestCaseSource(nameof(Cases))]
    public async Task Case_MatchesGolden(string caseName, string argv, bool basic)
    {
        var tools = await ListToolsForArgvAsync(argv, basic);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(tools, Is.Not.Empty);
            Assert.That(tools.Select(t => t.Name).GroupBy(n => n, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key),
                Is.Empty, "tool names must be unique");
        }

        ToolSurfaceGolden.AssertMatchesGolden(caseName, tools);
    }

    private static TestCaseData Case(string caseName, string argv, bool basic = false) =>
        new TestCaseData(caseName, argv, basic).SetName(caseName);
}
