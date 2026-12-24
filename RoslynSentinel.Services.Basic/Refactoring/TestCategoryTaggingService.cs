using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.TestCategorization;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Services.Basic.FileEdits;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>
/// Backs TestCategoryTaggingTools: validates the tool arguments, runs the read-only
/// <see cref="TestCategoryTaggingEngine"/> planner and either shapes its plan into a paged report (dryRun: solution-wide
/// summary, or one test project's detail) or applies it through <see cref="TestCategoryApplyEngine"/> (one validated
/// write batch per test project). Every refusal throws an error that names the parameter; where a value that would be
/// accepted is known, it carries a <see cref="RetryInputsHint"/>.
/// </summary>
public class TestCategoryTaggingService
{
    private const string ToolName = "TagTestCategories";

    private readonly TestCategoryTaggingEngine _engine;
    private readonly TestCategoryApplyEngine _applyEngine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ILogger _logger;

    public TestCategoryTaggingService(
        TestCategoryTaggingEngine engine,
        TestCategoryApplyEngine applyEngine,
        IWorkspaceManager workspaceManager,
        ILogger logger)
    {
        _engine = engine;
        _applyEngine = applyEngine;
        _workspaceManager = workspaceManager;
        _logger = logger;
    }

    /// <summary>
    /// Plans, then (dryRun) returns the summary or, when <paramref name="reportProject"/> is set, that project's detail, or
    /// (dryRun: false) applies the plan and returns the applied-change summary with per-project counts.
    /// </summary>
    public async Task<object> TagAsync(
        string? targets,
        string? testScope,
        string? excludedTargets,
        string? excludedTests,
        double maxTestShare,
        double classLevelThreshold,
        TestCategoryFramework framework,
        bool dryRun,
        string? reportProject,
        string? applyProjects,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(targets))
        {
            // No retry: which projects or namespaces become categories is the caller's choice.
            throw Error(
                "targets is required: a comma-separated list of project names or namespace prefixes whose types become categories, e.g. \"RoslynSentinel.Engines.Basic,RoslynSentinel.Common\".");
        }

        var shareInvalid = double.IsNaN(maxTestShare) || maxTestShare < 0 || maxTestShare > 1;
        var thresholdInvalid = double.IsNaN(classLevelThreshold) || classLevelThreshold < 0 || classLevelThreshold > 1;
        if (shareInvalid)
        {
            throw Error(
                $"maxTestShare must be between 0 and 1 (a fraction of all scanned tests, i.e. of the testScope set); got {maxTestShare}. The default is 0.25.",
                DefaultsRetry(shareInvalid, thresholdInvalid, dryRun));
        }

        if (thresholdInvalid)
        {
            throw Error(
                $"classLevelThreshold must be between 0 and 1 (a fraction of a fixture's tests); got {classLevelThreshold}. The default is 0.5.",
                DefaultsRetry(shareInvalid, thresholdInvalid, dryRun));
        }

        var plan = await _engine.PlanAsync(
            new TestCategoryPlanOptions(
                targets,
                NullIfBlank(testScope),
                NullIfBlank(excludedTargets),
                NullIfBlank(excludedTests),
                maxTestShare,
                classLevelThreshold,
                framework),
            cancellationToken);

        if (plan.Error is not null)
        {
            throw WriteRefusal.ToException(plan.Error);
        }

        // Planning above always ran over the full testScope, so shares and exclusions do not depend on applyProjects.
        // applyProjects only narrows what is applied and reported (the boundary), never the plan itself.
        var selected = ResolveApplyProjects(plan, applyProjects, reportProject, dryRun);

        if (!dryRun)
        {
            return await ApplyPlanAsync(plan with { Projects = selected }, cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(reportProject))
        {
            return BuildSummary(plan, selected, string.IsNullOrWhiteSpace(applyProjects) ? null : selected.Select(p => p.ProjectName).ToList());
        }

        var project = plan.Projects.FirstInOrderOrDefault(p => string.Equals(p.ProjectName, reportProject.Trim(), StringComparison.OrdinalIgnoreCase));
        if (project is null)
        {
            var valid = plan.Projects.Count == 0
                ? "none (no test project was scanned; check testScope and targets)"
                : string.Join(", ", plan.Projects.Select(p => p.ProjectName));
            throw Error(
                $"reportProject '{reportProject}' is not a scanned test project. Valid values: {valid}.",
                new RetryInputsHint(new Dictionary<string, string>(), ["reportProject"]));
        }

        if (!selected.Contains(project))
        {
            throw Error(
                $"reportProject '{reportProject}' is outside applyProjects ({string.Join(", ", selected.Select(p => p.ProjectName))}); it has to name a listed project.",
                new RetryInputsHint(new Dictionary<string, string>(), ["reportProject"]));
        }

        return BuildDetail(plan, project);
    }

    /// <summary>
    /// Resolves the applyProjects CSV (case-insensitive, trimmed) against the scanned test projects. Null/blank selects every
    /// scanned project. An unknown name is an InvalidArgument error listing the valid names. The returned projects keep plan order.
    /// </summary>
    private static IReadOnlyList<TestProjectPlan> ResolveApplyProjects(
        TestCategoryPlan plan,
        string? applyProjects,
        string? reportProject,
        bool dryRun)
    {
        var names = (applyProjects ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (names.Length == 0)
        {
            return plan.Projects;
        }

        var selected = new List<TestProjectPlan>();
        var unknown = new List<string>();
        foreach (var name in names)
        {
            var match = plan.Projects.FirstInOrderOrDefault(p => string.Equals(p.ProjectName, name, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                unknown.Add(name);
            }
            else if (!selected.Contains(match))
            {
                selected.Add(match);
            }
        }

        var ordered = plan.Projects.Where(selected.Contains).ToList();
        if (unknown.Count == 0)
        {
            return ordered;
        }

        var valid = plan.Projects.Count == 0
            ? "none (no test project was scanned; check testScope and targets)"
            : string.Join(", ", plan.Projects.Select(p => p.ProjectName));

        // The retry keeps the names that did resolve. With none, it drops applyProjects, which covers every project, so a
        // call that asked to write only plans.
        var set = new Dictionary<string, string>();
        var remove = new List<string>();
        if (ordered.Count > 0)
        {
            set["applyProjects"] = string.Join(",", ordered.Select(p => p.ProjectName));
        }
        else
        {
            remove.Add("applyProjects");
            if (!dryRun)
            {
                set["dryRun"] = "true";
            }
        }

        // A retry that plans also has to pass the reportProject check.
        var retryPlans = dryRun || ordered.Count == 0;
        var reachable = ordered.Count > 0 ? ordered : plan.Projects;
        if (retryPlans
            && !string.IsNullOrWhiteSpace(reportProject)
            && !reachable.Any(p => string.Equals(p.ProjectName, reportProject.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            remove.Add("reportProject");
        }

        throw Error(
            $"applyProjects '{unknown[0]}' is not a scanned test project. Valid values: {valid}.",
            new RetryInputsHint(set, remove));
    }

    private async Task<object> ApplyPlanAsync(TestCategoryPlan plan, CancellationToken cancellationToken)
    {
        var result = await _applyEngine.ApplyAsync(plan, _logger, cancellationToken);
        var summary = TestCategoryApplyReport.Build(plan, result, _workspaceManager.WorkspaceVersion);

        if (TestCategoryApplyReport.AllFailed(result))
        {
            var failures = summary.Projects.Where(p => p.Status == "failed").ToList();
            var message = "No test project's batch could be applied; every file is unchanged. " +
                string.Join(" ", failures.Select(f => $"{f.Project}: {f.Error}"));
            throw WriteRefusal.ToException(new ResultError(
                failures[0].ErrorCode ?? FailureCode.Exception,
                message,
                StructuredDetail: failures.Cast<object>().ToList()));
        }

        return WithNextSteps(summary);
    }

    private static object BuildSummary(TestCategoryPlan plan, IReadOnlyList<TestProjectPlan> shownProjects, IReadOnlyList<string>? applyProjects) => new
    {
        mode = "dryRun",
        view = "summary",
        parametersUsed = ShapeParameters(plan.Parameters),
        applyProjects,
        totalTestsScanned = plan.TotalTestsScanned,
        autoExcludedTypes = plan.AutoExcludedTypes.Select(u => new
        {
            category = u.CategoryName,
            type = u.TypeFullName,
            testsTouching = u.TestsTouching,
            totalTests = u.TotalTests,
            share = Round(u.Share),
        }).ToList(),
        collisionGroups = plan.CollisionGroups.Select(g => new
        {
            simpleName = g.SimpleName,
            members = g.Members.Select(m => new { type = m.TypeFullName, category = m.CategoryName }).ToList(),
        }).ToList(),
        warnings = plan.Warnings,
        projects = shownProjects.Select(p => new
        {
            project = p.ProjectName,
            framework = p.Framework.ToString(),
            testsScanned = p.TestsScanned,
            fixtures = p.Fixtures.Count,
            classLevelAdds = p.ClassLevelAdds,
            methodLevelAdds = p.MethodLevelAdds,
            ambiguousFixtures = p.AmbiguousFixtures,
            uncategorized = p.UncategorizedTests.Count,
            staleToRemove = p.StaleToRemove,
            skippedExisting = p.SkippedExisting,
        }).ToList(),
        next = "Pass reportProject: <project name> to page in one project's fixtures, uncategorized tests, stale attributes and planned edits.",
    };

    private static object BuildDetail(TestCategoryPlan plan, TestProjectPlan project) => new
    {
        mode = "dryRun",
        view = "project",
        project = project.ProjectName,
        framework = project.Framework.ToString(),
        testsScanned = project.TestsScanned,
        classLevelAdds = project.ClassLevelAdds,
        methodLevelAdds = project.MethodLevelAdds,
        ambiguousFixtures = project.AmbiguousFixtures,
        staleToRemove = project.StaleToRemove,
        skippedExisting = project.SkippedExisting,
        fixtures = project.Fixtures.Select(f => new
        {
            fixture = f.FixtureName,
            file = f.FilePath,
            line = f.Line,
            testCount = f.TestCount,
            isAmbiguous = f.IsAmbiguous,
            classLevelCategories = f.ClassLevelCategories,
            typeShares = f.TypeShares.Select(s => new
            {
                category = s.CategoryName,
                type = s.TypeFullName,
                testsTouching = s.TestsTouching,
                share = Round(s.Share),
            }).ToList(),
        }).ToList(),
        uncategorizedTests = project.UncategorizedTests
            .Select(t => new { fixture = t.FixtureName, method = t.MethodName, file = t.FilePath, line = t.Line })
            .ToList(),
        staleAttributes = project.Edits
            .Where(e => e.Kind == TestCategoryEditKind.RemoveStale)
            .Select(ShapeEdit)
            .ToList(),
        plannedEdits = project.Edits
            .Where(e => e.Kind == TestCategoryEditKind.Add)
            .Select(ShapeEdit)
            .ToList(),
        warnings = plan.Warnings,
    };

    private static object ShapeEdit(PlannedCategoryEdit e) => new
    {
        kind = e.Kind.ToString(),
        level = e.Level.ToString(),
        file = e.FilePath,
        line = e.Line,
        fixture = e.FixtureName,
        method = e.MethodName,
        category = e.CategoryName,
        attribute = e.AttributeText,
        staleReason = e.StaleReason?.ToString(),
    };

    private static object? ShapeParameters(TestCategoryParametersUsed? p) => p is null
        ? null
        : new
        {
            targets = p.Targets,
            testScope = p.TestScope,
            excludedTargets = p.ExcludedTargets,
            excludedTests = p.ExcludedTests,
            maxTestShare = p.MaxTestShare,
            classLevelThreshold = p.ClassLevelThreshold,
            framework = p.Framework.ToString(),
        };

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static double Round(double value) => Math.Round(value, 3);

    private static InvalidArgumentException Error(string message, params IEngineHint[] facts) =>
        new(message) { Facts = facts };

    // Drops the out-of-range fractions so their defaults apply. A call that asked to write only plans on the retry: the
    // default is not the value the caller meant, and reportProject (ignored by a write) is dropped so the plan is accepted.
    private static RetryInputsHint DefaultsRetry(bool dropMaxTestShare, bool dropClassLevelThreshold, bool dryRun)
    {
        var set = new Dictionary<string, string>();
        var remove = new List<string>();
        if (dropMaxTestShare)
        {
            remove.Add("maxTestShare");
        }

        if (dropClassLevelThreshold)
        {
            remove.Add("classLevelThreshold");
        }

        if (!dryRun)
        {
            set["dryRun"] = "true";
            remove.Add("reportProject");
        }

        return new RetryInputsHint(set, remove);
    }

    // One revert per written batch; after a write that had nothing to do, the way to see the plan.
    private static TestCategoryAppliedSummary WithNextSteps(TestCategoryAppliedSummary summary)
    {
        var items = new List<OtherDataItem>();
        foreach (var project in summary.Projects.Where(p => p.ChangeId is not null))
        {
            items.Add(new OtherDataItem(ToolName, $"Change {project.ChangeId} ({project.Project}) can be reverted on its own.")
            {
                Fact = new UndoChangeHint(project.ChangeId!),
            });
        }

        if (summary.ChangeIds.Count == 0 && summary.Failed == 0 && !summary.Projects.Any(p => p.IsError))
        {
            // reportProject was ignored by the write and may name nothing, so the dry run drops it.
            items.Add(new OtherDataItem(ToolName, "A dry run reports the plan without writing.")
            {
                Fact = new RetryInputsHint(new Dictionary<string, string> { ["dryRun"] = "true" }, ["reportProject"]),
            });
        }

        return items.Count == 0 ? summary : (TestCategoryAppliedSummary)summary.WithOtherData(items);
    }
}
