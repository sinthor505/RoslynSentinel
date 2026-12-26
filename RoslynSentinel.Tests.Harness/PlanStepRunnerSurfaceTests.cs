using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;
using RoslynSentinel.AgentLoop;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Common.Llm;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Utilities.PlanStepRunner;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Harness;

/// <summary>
/// The PlanStepRunner's options, how it launches its child server and checks the solution loaded, and that the prompts
/// the model reads name no tool outside the shipped planstep-runner toolset.
/// </summary>
[TestFixture]
public class PlanStepRunnerSurfaceTests
{
    private static readonly Regex Identifier = new(@"^[A-Za-z][A-Za-z0-9]*$");

    private static readonly string[] FallbackToolNames =
    [
        "LoadSolution", "ListWorkspaceSolutions", "Git", "GitRemote", "WriteFile", "ApplyDiff", "ApplyUnifiedDiff",
        "ProjectDoc", "FindReferences", "SearchSolutionText", "ListAll", "InspectSymbol", "McpServerStatus",
        "McpServerControl", "McpToolsetControl",
    ];

    [Test]
    public void ServerArguments_UseToolsetAndSolution()
    {
        var arguments = ServerArgumentsFor("--plan-dir", "p", "--repo", "r");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(arguments, Does.Contain("--toolset=" + ToolSurfaceNames.PlanStepRunner));
            Assert.That(arguments, Does.Contain("--solution=s.slnx"));
            Assert.That(arguments, Has.None.StartsWith("--tools="));
        }
    }

    [Test]
    public void ServerArguments_ToolsFlag_SuppressesDefaultToolset()
    {
        var arguments = ServerArgumentsFor("--plan-dir", "p", "--repo", "r", "--tools=ReadFile,Search");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(arguments, Does.Contain("--tools=ReadFile,Search"));
            Assert.That(arguments, Has.None.StartsWith("--toolset="));
        }
    }

    [Test]
    public void Options_ToolsetBesideTools_Throws()
    {
        Assert.Throws<ArgumentException>(() => RunnerOptions.Parse(
            ["--plan-dir", "p", "--repo", "r", "--toolset=" + ToolSurfaceNames.EvalLean, "--tools=ReadFile"]));
    }

    [TestCase("--toolsets")]
    [TestCase("--mode")]
    [TestCase("--modes")]
    [TestCase("--include-tools")]
    [TestCase("--exclude-tools")]
    [TestCase("--hide-tools")]
    public void RemovedFlag_StopsTheRunnerAndNamesTheReplacements(string flag)
    {
        var report = StartupSettings.ConfigureAll(
            [flag + "=x"], StartupSettings.Discover(typeof(RunnerOptions).Assembly), SettingScope.PlanStepRunner, haltOnErrors: false);

        var problem = Utilities.PlanStepRunner.Program.BlockingProblems(report).Single(p => p.Flag == flag);

        Assert.That(problem.Candidates, Is.EqualTo(new[] { "--toolset", "--tools" }));
    }

    [Test]
    public void UnknownFlagWithoutReplacement_DoesNotStopTheRunner()
    {
        var report = StartupSettings.ConfigureAll(
            ["--no-such-flag"], StartupSettings.Discover(typeof(RunnerOptions).Assembly), SettingScope.PlanStepRunner, haltOnErrors: false);

        Assert.That(Utilities.PlanStepRunner.Program.BlockingProblems(report).Where(p => p.Flag == "--no-such-flag"), Is.Empty);
    }

    [Test]
    public async Task SolutionCheck_EmptyProjectList_Fails()
    {
        var empty = await RunnerServerLaunch.WaitForProjectsAsync(
            () => Task.FromResult(ProjectListing()), TimeSpan.FromSeconds(5), CancellationToken.None);
        var loaded = await RunnerServerLaunch.WaitForProjectsAsync(
            () => Task.FromResult(ProjectListing("A")), TimeSpan.FromSeconds(5), CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(empty, Is.False);
            Assert.That(loaded, Is.True);
        }
    }

    [Test]
    public async Task SolutionCheck_LoadTimeout_Retries()
    {
        var calls = 0;
        var loaded = await RunnerServerLaunch.WaitForProjectsAsync(
            () => Task.FromResult(++calls == 1 ? LoadTimeoutReply() : ProjectListing("A")),
            TimeSpan.FromSeconds(30),
            CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(loaded, Is.True);
            Assert.That(calls, Is.EqualTo(2));
        }
    }

    private static IReadOnlyList<string> ServerArgumentsFor(params string[] runnerArgs) =>
        RunnerServerLaunch.BuildServerArguments(
            RunnerOptions.Parse(runnerArgs), "w", "s.slnx", "logs", "run", "step");

    private static CallToolResult ProjectListing(params string[] projectNames) => Reply(
        isError: false,
        WireKeys.SuccessData,
        projectNames.Select(name => new Dictionary<string, object?> { ["name"] = name }).ToList());

    private static CallToolResult LoadTimeoutReply() => Reply(
        isError: true,
        WireKeys.ErrorData,
        new Dictionary<string, object?> { [WireKeys.ErrorCode] = FailureCode.SolutionLoadTimeout });

    private static CallToolResult Reply(bool isError, string dataKey, object data) => new()
    {
        IsError = isError,
        Content =
        [
            new TextContentBlock
            {
                Text = JsonSerializer.Serialize(new Dictionary<string, object?> { [WireKeys.IsError] = isError, [dataKey] = data }),
            },
        ],
    };

    // Mutates the process environment variable ROSLYNSENTINEL_SCRATCH_ROOT, so it must not run in parallel with other tests.
    [Test]
    [NonParallelizable]
    public void Options_RelativeScratchRoot_ThrowsArgumentExceptionNamingTheVariable()
    {
        var previous = Environment.GetEnvironmentVariable(ScratchRoot.EnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(ScratchRoot.EnvironmentVariable, "relative-scratch");
            var ex = Assert.Throws<ArgumentException>(() => RunnerOptions.Parse(["--plan-dir", "p", "--repo", "r"]));
            Assert.That(ex.Message, Is.Not.Empty);
            Assert.That(ex.Message, Does.Contain(ScratchRoot.EnvironmentVariable));
        }
        finally
        {
            Environment.SetEnvironmentVariable(ScratchRoot.EnvironmentVariable, previous);
        }
    }

    [Test]
    public void Prompts_NameNoToolOutsideThePlanStepRunnerToolset()
    {
        var prompts = new (string Label, string Text)[]
        {
            ("StepPrompts.BuildUserPrompt", StepPrompts.BuildUserPrompt(
                PlanStepFile.Parse(1, "01-sample.md", "01-sample.md", "Rename Foo to Bar in Foo.cs."))),
            ("ErrorPolicyWiring.ComposePrompt(CodingAgent)", ErrorPolicyWiring.ComposePrompt(AgentSystemPrompts.CodingAgent)),
            ("ErrorPolicyWiring.ComposePrompt(CodingAgentContract)", ErrorPolicyWiring.ComposePrompt(AgentSystemPrompts.CodingAgentContract)),
        };

        var candidates = new SortedSet<string>(FallbackToolNames, StringComparer.Ordinal);
        var root = FindRepoRoot();
        if (root is not null)
        {
            var doc = Path.Combine(root, "docs", "generated", "architecture_tools.md");
            if (File.Exists(doc))
            {
                foreach (var row in ReadToolRows(doc))
                {
                    if (Identifier.IsMatch(row.Tool))
                    {
                        candidates.Add(row.Tool);
                    }
                }
            }
        }

        var toolset = ToolsetResolver.Resolve(ToolsetFileLoader.LoadShipped(ToolSurfaceNames.PlanStepRunner), ToolSurfaceSource.Shipped,
            ToolsetFileLoader.TryLoadShipped, DeclaredToolCatalog.Instance);
        var surface = new HashSet<string>(toolset.EnabledToolNames, StringComparer.Ordinal);
        Assert.That(surface, Is.Not.Empty);
        var offenders = new List<string>();
        foreach (var (label, text) in prompts)
        {
            foreach (var name in candidates)
            {
                if (name.Length >= 5 && !surface.Contains(name) && Regex.IsMatch(text, @"\b" + Regex.Escape(name) + @"\b"))
                {
                    offenders.Add($"({label}, {name})");
                }
            }
        }

        Assert.That(offenders, Is.Empty, "Prompts name tools outside the planstep-runner toolset: " + string.Join(", ", offenders));
    }

    // ConfigureGroup writes the group's static setting state, so this must not run in parallel with other tests.
    [Test]
    [NonParallelizable]
    public void InvalidSetting_RunnerFlag_YieldsProblemNamingTheSetting()
    {
        var problems = StartupSettings.ConfigureGroup(typeof(RunnerOptions), ["--turn-cap=abc"]);

        Assert.That(problems, Has.Count.EqualTo(1));
        var problem = problems[0];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(problem.Kind, Is.EqualTo(ConfigurationProblemKind.InvalidValue));
            Assert.That(problem.SettingName, Is.EqualTo("RunnerOptions.TurnCap"));
        }
    }

    // ConfigureGroup writes LlmOptions' static state; LlmOptions.Configure in finally restores the defaults for other tests.
    [Test]
    [NonParallelizable]
    public void InvalidSetting_LlmValue_YieldsProblemNamingTheSetting()
    {
        try
        {
            var problems = StartupSettings.ConfigureGroup(typeof(LlmOptions), ["--llm-parallelism=0"]);

            Assert.That(problems, Has.Count.EqualTo(1));
            var problem = problems[0];
            using (Assert.EnterMultipleScope())
            {
                Assert.That(problem.Kind, Is.EqualTo(ConfigurationProblemKind.InvalidValue));
                Assert.That(problem.SettingName, Is.EqualTo("LlmOptions.Parallelism"));
            }
        }
        finally
        {
            LlmOptions.Configure(Array.Empty<string>());
        }
    }

    [Test]
    public void MissingRequiredFlag_Throws()
    {
        // --repo is required and absent; the message names the missing flag.
        var ex = Assert.Throws<ArgumentException>(() => RunnerOptions.Parse(["--plan-dir", "p"]));
        Assert.That(ex.Message, Does.Contain("--repo"));
    }

    [Test]
    public void InvalidBranchMode_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => RunnerOptions.Parse(["--plan-dir", "p", "--repo", "r", "--branch-mode=bogus"]));
        Assert.That(ex.Message, Does.Contain("--branch-mode"));
    }

    /// <summary>Walks up from AppContext.BaseDirectory to the folder holding RoslynSentinel.slnx; null when absent.</summary>
    private static string? FindRepoRoot() => RepoRootLocator.TryFind(AppContext.BaseDirectory);

    /// <summary>Full path of a repo-relative file; Assert.Ignore when the repo or the file is not present.</summary>
    private static string RequireRepoFile(string relativePath)
    {
        var root = FindRepoRoot();
        if (root is null)
        {
            Assert.Ignore("RoslynSentinel.slnx not found above the test directory; this test needs a repo checkout.");
        }

        var path = Path.Combine(root!, relativePath);
        if (!File.Exists(path))
        {
            Assert.Ignore($"{relativePath} is missing; this test needs it.");
        }

        return path;
    }

    /// <summary>
    /// Reads (class, tool) pairs from a markdown table row such as
    /// "| WorkspaceTools | ReadFile | - | description |". Header and separator rows
    /// yield non-matching names and are harmless to callers that look up specific tools.
    /// </summary>
    private static List<(string Class, string Tool)> ReadToolRows(string path)
    {
        var rows = new List<(string Class, string Tool)>();
        foreach (var line in File.ReadLines(path))
        {
            if (!line.StartsWith('|'))
            {
                continue;
            }

            // A row "| A | B | ..." splits to "", "A", "B", ...
            var cells = line.Split('|', StringSplitOptions.TrimEntries);
            if (cells.Length >= 3)
            {
                rows.Add((cells[1], cells[2]));
            }
        }

        return rows;
    }
}
