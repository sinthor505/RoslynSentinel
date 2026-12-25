// Absolute size budget for the claude-lean core tool surface (the tools/list payload an agent pays for every session).
// Existing relative checks (ParameterEdit_EmittedSchema_IsSmallerThanTheTwoToolsItMerges and its DeclarationTool twin) only
// guard one merged tool against its sources; nothing else stopped the whole surface growing. Sizes here are the
// serialized JSON character count of each emitted ProtocolTool, from a real claude-lean host (core tools only, no
// on-demand toolsets). Each budget is the measured value rounded UP to the next 500 characters, so a small description
// tweak passes and real bloat fails.
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

using ModelContextProtocol.Server;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Server.Advanced;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("ToolClassRegistry")]
[Category("Ratchet")]
public class ClaudeLeanSchemaBudgetTests
{
    // Measured on 2026-10-18 (core claude-lean surface, after the trim in proposal_trim_claude_lean_core_surface.md):
    // Advanced and Basic both 19 tools, 27752 chars total on 2026-10-18, now about 28117 after the RunTest environment parameter (TODO #39); largest tool Git at 4157 chars. Raised to 29000 on 2026-10-24: measured 28868 after the optional GetMethodSource containerName parameter (~330 chars; plan_unknown_parameter_rejection_reduction.md Step 4) on top of other additions since 2026-10-18. Raised to 29500 on 2026-10-25: measured 29229 after the optional Search contextLines parameter (~361 chars, commit 36e51f0c). Each constant is the
    // measurement rounded up to the next 500. Raise a constant only when the growth is intended. Lowered on 2026-11-05 (W8 Search schema trim): total 27996 chars, Search 3815 -> 2329 chars (inputSchema 3215 -> 1729); total budget now 28500 (28000 left 4 chars headroom), Search budget 2450 (5% headroom). Raised to 29000 on 2026-11-05: measured 28877 after the McpServerStatus operatingMode, operatingModeSource and callerAgentId result fields plus a description clause (plan_edit_attribution_ledger.md Step 6) and a ReadFile showLineEndings parameter added by another session. Raised to 29500 on 2026-11-06: measured 29291 chars after CreateFile gained the optional content parameter and a longer description (plan_claude_lean_core_write_tools step 1). Raised to 32000 (Advanced) and 30500 (Basic) on 2026-11-06: measured 31964 and 30075 chars after WriteFile (~782 chars) and ChangeSignature (~1868 chars) were promoted into the claude-lean core (plan_claude_lean_core_write_tools step 4). Advanced raised to 32500 on 2026-11-08: measured 32298 chars after the required parameters (reason, resultId, paths) were added to the Build, RunTest, ProjectName, DocCommentId and Git hunkIds descriptions (proposal_tool_hint_builder.md decision 2026-11-08).
    // 2026-11-08: +~440 for batch-item field descriptions/required (finding_batch_edit_item_schema_hides_required_fields)
    // Raised on 2026-11-10 (todo punchlist #9): measured 44948 chars (Advanced; Basic was 39703 until the core split moved ChangeSignature and MoveMember into it, then also 44948), largest tool SemanticFindReplace 5450, after SemanticFindReplace, InspectSymbol, MoveMember, UsingDirective and GetDiagnostics joined the claude-lean startup surface (~12k chars; SemanticFindReplace alone ~5.4k).
    // Trimmed 2026-11-10 (proposal_reduce_tool_schema_token_cost.md): SemanticFindReplace 5450 -> 3864, MoveMember 3356 -> 3112; both flavors now measure 43118 total, largest tool Git 4261. Budgets are measured + at least 300 rounded up to the next 500: total 43500, per tool 5000 (Git sets it).
    // Raised 43500 -> 44000 on 2026-11-12: measured 43519 after GitRemoteOperation.config and the GitAction get/set/unset
    // values (plan_libgit2sharp_followups.md Step 20: GitRemote +514 chars).
    // Raised 44000 -> 44100 on 2026-11-13 (owner): measured 44089 (Advanced and Basic) after 4de54d93 (Search
    // containingType description).
    // Raised 44100 -> 45000 on 2026-11-15: measured 44838 after the D2 Member replace-with-additions text, Git nameOnly on log and McpServerControl toolsets/includeTools descriptions (plan_tool_experience_journal_fixes Steps 6, 10, 14).
    // Raised 45000 -> 45200 on 2026-11-15: measured 45135 after plan_tool_experience_journal_fixes wire-text steps (RunTest timeoutSeconds description, CreateFile typeKind/typeName wording, Git maxBytes paging note, ReplaceSnippet batch cap sentence); each is a deliberate fact an agent needed.
    // Raised 45200 -> 45500 on 2026-11-15 (owner approved): McpServerControl +180 for StopServer keepToolsets/toolsets (plan_tab_scoped_toolset_persistence Step 5); measured 45315.
    // Raised 45500 -> 46500 on 2026-11-20 (TODO punchlist #15): Build and RunTest gained the optional repoPath parameter (~200 chars each) and a longer useScratchDir text; measured 45975 (headroom 525; measured + 300 rounded up to 500 gives 46500).
    // Raised 46500 -> 47500 on 2026-11-22 (TODO punchlist #10): the ReplaceRange tool joined the claude-lean core; measured 46833 (headroom 667).
    // Raised 47500 -> 48000 on 2026-11-22 (TODO punchlist #11): the MoveFile tool joined the claude-lean core; measured 47688 (headroom 312).
    // Raised 48000 -> 48400: the growth is the readOnlyHint annotation added by punchlist #14 (ReadOnly = true on 37 read tools).
    // Raised 48400 -> 48500 (plan_tool_surface_controller A5): McpServerStatus description clause for toolSurface.surfaceVersion.
    // Raised 48500 -> 49000 on 2026-11-24 (owner approved, plan_member_local_function_targets Step 5): Member memberName/containerName descriptions name the local-function target (~95 chars); headroom was 8.
    // Raised 49000 -> 49500 on 2026-11-25 (D15, plan_multi_file_movefile_and_namespace_change_tool Step 13): MoveFile took the moves list and dryRun; measured 49136 (growth about 536 from about 48600; measured + 300 rounded up to 500).
    // Raised 49500 -> 50000 on 2026-11-25 (D15, plan_multi_file_movefile_and_namespace_change_tool Step 26): MoveFile gained the addProjectReferences and addInternalsVisibleTo booleans; measured 49677 (growth about 541 from 49136; measured + 300 rounded up to 500).
    // Raised 50000 -> 51000 on 2026-11-29 (plan_get_file_outline_nesting_filters_signatures Step 11): GetFileOutline gained the optional containingType and kind parameters and a longer description; measured 50530 (measured + 300 rounded up to 500).
    // Raised by plan_parameter_rename (owner decision D9: measured + 200, an exception to the round-up-to-500
    // convention at :5): measured 51685 (Advanced and Basic) after RenameSymbol gained the snippet-route parameters.
    // Raised 51885 -> 52166 (plan_toolset_consumers_and_parameters Step 7, D8: measured + 200): McpServerControl took toolset, tools and additionalTools; measured 51966 (Advanced and Basic).
    // Raised 52166 -> 52454 on 2026-12-14 (TODO items 34 and 92, D9 convention measured + 200): Member gained memberNames and
    // a newMemberSource clause (+288 chars; computed 52254, Advanced and Basic).
    // Raised 52454 -> 52508 on 2026-12-14 (RunTest sequential parameter and rerun description).
    // Raised 52508 -> 52874 on 2026-12-15 (owner approved): Search schema grew with the Search-probe work (misplaced-parameter retry, fileGlob); measured 52674 (D9 convention measured + 200).
    // Raised 52874 -> 53782 on 2026-12-18 (MoveMember unresolvedSites): measured 53582 plus 200.
    // Raised 53782 -> 54499 on 2026-12-19 (McpToolSearchTool): measured 54299 plus 200.
    // Raised 56515 -> 56731 on 2026-12-25 (McpServerControl toolset takes a comma list): measured 56531 plus 200.
    private const int AdvancedTotalBudget = 56731;
    // Basic raised 40000 -> 45000 on 2026-11-10 (core split slice 1): ChangeSignature (~1.9k) and MoveMember (3356) moved from Tools.Advanced to Tools.Basic (CoreRefactoringTools), so the Basic flavor now serves them and measures 44948 chars, the same as Advanced.
    // Raised 48000 -> 48400: the growth is the readOnlyHint annotation added by punchlist #14 (ReadOnly = true on 37 read tools).
    // Raised 48400 -> 48500 (plan_tool_surface_controller A5): McpServerStatus description clause for toolSurface.surfaceVersion.
    // Raised 48500 -> 49000 on 2026-11-24 with AdvancedTotalBudget (plan_member_local_function_targets Step 5).
    // Raised 49000 -> 49500 on 2026-11-25 with AdvancedTotalBudget (D15, MoveFile Step 13); Basic measures the same 49136.
    // Raised 49500 -> 50000 on 2026-11-25 with AdvancedTotalBudget (D15, MoveFile Step 26); Basic measures the same 49677.
    // Raised 50000 -> 51000 on 2026-11-29 with AdvancedTotalBudget (GetFileOutline Step 11); Basic measures the same 50530.
    // Raised 51885 -> 52166 with AdvancedTotalBudget (plan_toolset_consumers_and_parameters Step 7); Basic measures the same 51966.
    // Raised 52508 -> 52874 on 2026-12-15 with AdvancedTotalBudget; Basic measures the same 52674.
    // Raised 52874 -> 53782 on 2026-12-18 (MoveMember unresolvedSites): measured 53582 plus 200.
    // Raised 54499 -> 56515 on 2026-12-21 (owner): ListSolutionItems and QuerySymbolRelationships joined the claude-lean core; both flavors measured 56315, plus 200.
    private const int BasicTotalBudget = 56731; // raised with AdvancedTotalBudget on 2026-11-15 (three times) and 2026-11-20 and 2026-11-22 (#10, #11), and by plan_parameter_rename (D9)
    private const int AdvancedMaxToolBudget = 5000;
    private const int BasicMaxToolBudget = 5000;
    // Search per-tool budget.
    // Raised 2450 -> 2550: the growth is the readOnlyHint annotation added by punchlist #14 (ReadOnly = true on 37 read tools).
    // Raised 2550 -> 2901 on 2026-12-15 (owner approved): Search description and parameters grew with the Search-probe work; measured 2701 (measured + 200).
    private const int AdvancedSearchToolBudget = 2901;
    // Raised 2450 -> 2550: the growth is the readOnlyHint annotation added by punchlist #14 (ReadOnly = true on 37 read tools).
    // Raised 2550 -> 2901 on 2026-12-15 with AdvancedSearchToolBudget.
    private const int BasicSearchToolBudget = 2901;

    private const string RaiseHint = "if this growth is intended, raise the constant in ClaudeLeanSchemaBudgetTests and note why in the commit message";

    private static List<(string Name, int Chars, int InputSchemaChars)> Measure(bool advanced)
    {
        var services = new ServiceCollection();
        if (advanced)
        {
            services.AddRoslynSentinelEnginesBasic();
            services.AddRoslynSentinelEnginesAdvanced();
        }
        else
        {
            services.AddRoslynSentinelEnginesBasic();
        }

        var activeModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "claude-lean" };
        var mcpBuilder = services.AddMcpServer();
        if (advanced)
        {
            mcpBuilder.AddRoslynSentinelToolsAdvanced(services, ShippedToolsets.Resolve(activeModes));
        }
        else
        {
            mcpBuilder.AddRoslynSentinelToolsBasic(services, ShippedToolsets.Resolve(activeModes));
        }

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        using var host = hostBuilder.Build();
        var collection = host.Services.GetRequiredService<IOptions<McpServerOptions>>().Value.ToolCollection!;
        return collection
            .Select(tool => (
                Name: tool.ProtocolTool.Name,
                Chars: JsonSerializer.Serialize(tool.ProtocolTool, ModelContextProtocol.McpJsonUtilities.DefaultOptions).Length,
                InputSchemaChars: JsonSerializer.Serialize(tool.ProtocolTool.InputSchema, ModelContextProtocol.McpJsonUtilities.DefaultOptions).Length))
            .OrderByDescending(t => t.Chars)
            .ThenBy(t => t.Name, StringComparer.Ordinal)
            .ToList();
    }

    // RunTest keeps output only for failed tests, so this file is how headroom is read after a passing run.
    private static void WriteSizeReport(bool advanced, int total, int budget, List<(string Name, int Chars, int InputSchemaChars)> tools)
    {
        try
        {
            var root = RepoRootLocator.TryFind(AppContext.BaseDirectory);
            if (root == null)
            {
                return;
            }

            var outDir = System.IO.Path.Combine(root, ".roslynsentinel", "schema-sizes");
            System.IO.Directory.CreateDirectory(outDir);
            var lines = new List<string> { $"total={total} budget={budget} headroom={budget - total} tools={tools.Count}" };
            lines.AddRange(tools.Select(t => $"{t.Name} {t.Chars} inputSchema={t.InputSchemaChars}"));
            System.IO.File.WriteAllLines(System.IO.Path.Combine(outDir, advanced ? "claude-lean-Advanced.txt" : "claude-lean-Basic.txt"), lines);
        }
        catch (System.IO.IOException)
        {
            // Best effort: a report problem must never fail the budget test.
        }
        catch (UnauthorizedAccessException)
        {
            // Best effort: a report problem must never fail the budget test.
        }
    }

    private static string Failure(string what, bool advanced, int measured, int budget, List<(string Name, int Chars, int InputSchemaChars)> tools) =>
        $"claude-lean ({(advanced ? "Advanced" : "Basic")}) {what} is {measured} chars, budget {budget}. Five largest tools: "
        + string.Join(", ", tools.Take(5).Select(t => $"{t.Name}={t.Chars}"))
        + $". {RaiseHint}";

    [TestCase(true, AdvancedTotalBudget)]
    [TestCase(false, BasicTotalBudget)]
    public void CoreSurface_TotalSchemaSize_IsWithinBudget(bool advanced, int budget)
    {
        var tools = Measure(advanced);
        int total = tools.Sum(t => t.Chars);
        WriteSizeReport(advanced, total, budget, tools);
        TestContext.Out.WriteLine($"claude-lean {(advanced ? "Advanced" : "Basic")}: {tools.Count} tools, total {total} chars, largest {tools[0].Name}={tools[0].Chars}");

        Assert.That(total, Is.LessThanOrEqualTo(budget), Failure("total schema size", advanced, total, budget, tools));
    }

    [TestCase(true, AdvancedMaxToolBudget)]
    [TestCase(false, BasicMaxToolBudget)]
    public void CoreSurface_LargestToolSchema_IsWithinBudget(bool advanced, int budget)
    {
        var tools = Measure(advanced);
        var largest = tools[0];
        TestContext.Out.WriteLine($"claude-lean {(advanced ? "Advanced" : "Basic")}: largest tool {largest.Name}={largest.Chars} chars");

        Assert.That(largest.Chars, Is.LessThanOrEqualTo(budget), Failure($"largest tool ({largest.Name}) schema size", advanced, largest.Chars, budget, tools));
    }

    [TestCase(true, AdvancedSearchToolBudget)]
    [TestCase(false, BasicSearchToolBudget)]
    public void CoreSurface_SearchToolSchema_IsWithinBudget(bool advanced, int budget)
    {
        var tools = Measure(advanced);
        var search = tools.FirstOrDefault(t => t.Name == "Search");
        Assert.That(search.Name, Is.EqualTo("Search"), $"claude-lean ({(advanced ? "Advanced" : "Basic")}) surface has no Search tool. Tools: {string.Join(", ", tools.Select(t => t.Name))}");
        TestContext.Out.WriteLine($"claude-lean {(advanced ? "Advanced" : "Basic")}: Search entry {search.Chars} chars, inputSchema {search.InputSchemaChars} chars");

        Assert.That(search.Chars, Is.LessThanOrEqualTo(budget), Failure($"Search tool schema (entry {search.Chars} chars, inputSchema {search.InputSchemaChars} chars)", advanced, search.Chars, budget, tools));
    }
}
