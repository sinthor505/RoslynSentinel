using System.Collections.Concurrent;
using System.Diagnostics;

using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced.Data;
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Common.Lookup;

namespace RoslynSentinel.Engines.Advanced;

public enum HealthEngineType
{
    Structure,
    Modernization,
    Performance,
    Safety,
    Architecture
}

public class HealthOrchestrationEngine
{
    private readonly AntiPatternEngine _antiPatternEngine;
    private readonly PerformanceEngine _performanceEngine;
    private readonly IWorkspaceReader _workspaceManager;
    private readonly SolutionStructureEngine _solutionStructureEngine;
    private readonly SentinelConfiguration _config;
    public HealthOrchestrationEngine(IWorkspaceReader workspaceManager, SolutionStructureEngine solutionStructureEngine, SentinelConfiguration config, PerformanceEngine performanceEngine, AntiPatternEngine antiPatternEngine)
    {
        _workspaceManager = workspaceManager;
        _solutionStructureEngine = solutionStructureEngine;
        _config = config;
        _performanceEngine = performanceEngine;
        _antiPatternEngine = antiPatternEngine;
    }

    public async Task<ComprehensiveHealthReport> GenerateComprehensiveHealthReportAsync(List<HealthEngineType>? engines = null, string? projectName = null, string? filePath = null, int offset = 0, int limit = 10, int timeoutSeconds = 25, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var sw = Stopwatch.StartNew();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (timeoutSeconds <= 0)
        {
            cts.Cancel();
        }
        else
        {
            cts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        }
        var projectSummaries = new ConcurrentBag<ProjectHealthSummary>();
        var targetEngines = engines ?? Enum.GetValues<HealthEngineType>().ToList();
        var allProjects = solution.Projects.OrderBy(p => p.Name).ToList();
        if (!string.IsNullOrEmpty(projectName))
        {
            allProjects = allProjects.Where(p => p.Name.Contains(projectName, StringComparison.OrdinalIgnoreCase)).ToList();
            if (allProjects.Count == 0)
            {
                throw ProjectLookup.NotFound(projectName, solution, "projectName");
            }
        }
        if (!string.IsNullOrEmpty(filePath))
        {
            DocumentLookup.RequireDocument(solution, filePath);
        }

        var pagedProjects = allProjects.Skip(offset).Take(limit).ToList();
        bool hasMorePages = allProjects.Count > (offset + limit);
        _ = Task.WhenAll(pagedProjects.Select(p => p.GetCompilationAsync(cancellationToken)));
        try
        {
            var projectTasks = pagedProjects.Select(async project =>
            {
                if (cts.IsCancellationRequested)
                {
                    return;
                }

                var projectCategoryCounts = new ConcurrentDictionary<string, int>();
                var engineTasks = new List<Task>();
                // 1. Structure
                if (targetEngines.Contains(HealthEngineType.Structure))
                {
                    engineTasks.Add(Task.Run(async () =>
                    {
                        var smells = await _solutionStructureEngine.FindStructuralSmellsAsync(projectName: project.Name, filePath: filePath, cancellationToken: cts.Token);
                        foreach (var smell in smells)
                        {
                            IncrementCount(projectCategoryCounts, ExtractCategory(smell));
                        }
                    }, cts.Token));
                }

                // 2. Architecture
                if (targetEngines.Contains(HealthEngineType.Architecture))
                {
                    engineTasks.Add(Task.Run(async () =>
                    {
                        var items = await _antiPatternEngine.FindLargeTypesAsync(projectName: project.Name, cancellationToken: cts.Token);
                        IncrementCount(projectCategoryCounts, "LargeType", items.Count);
                    }, cts.Token));
                    engineTasks.Add(Task.Run(async () =>
                    {
                        var items = await _antiPatternEngine.FindLargeMethodsAsync(projectName: project.Name, cancellationToken: cts.Token);
                        IncrementCount(projectCategoryCounts, "LargeMethod", items.Count);
                    }, cts.Token));
                }

                // 3. Performance (Respect Toggles)
                if (targetEngines.Contains(HealthEngineType.Performance))
                {
                    if (_config.IsRuleEnabled("BoxingAllocation") && !string.IsNullOrEmpty(filePath))
                    {
                        engineTasks.Add(Task.Run(async () =>
                        {
                            var items = await _performanceEngine.FindBoxingAllocationsAsync(filePath: filePath, cancellationToken: cts.Token);
                            IncrementCount(projectCategoryCounts, "BoxingAllocation", items.Count);
                        }, cts.Token));
                    }

                    if (_config.IsRuleEnabled("InefficientStringComparison") && !string.IsNullOrEmpty(filePath))
                    {
                        engineTasks.Add(Task.Run(async () =>
                        {
                            var items = await _performanceEngine.DetectInefficientStringComparisonsAsync(filePath: filePath, cancellationToken: cts.Token);
                            IncrementCount(projectCategoryCounts, "InefficientStringComparison", items.Count);
                        }, cts.Token));
                    }
                }

                // 4. Safety (Respect Toggles)
                if (targetEngines.Contains(HealthEngineType.Safety))
                {
                    engineTasks.Add(Task.Run(async () =>
                    {
                        var count = await _antiPatternEngine.CountAsyncVoidMethodsAsync(filePath: filePath, projectName: project.Name, cancellationToken: cts.Token);
                        IncrementCount(projectCategoryCounts, "AsyncVoidUsage", count);
                    }, cts.Token));

                    if (_config.IsRuleEnabled("EmptyCatchBlocks"))
                    {
                        engineTasks.Add(Task.Run(async () =>
                        {
                            var items = await _antiPatternEngine.CheckForEmptyCatchBlocksAsync(filePath: filePath, projectName: project.Name, cancellationToken: cts.Token);
                            IncrementCount(projectCategoryCounts, "EmptyCatchBlock", items.Count);
                        }, cts.Token));
                    }
                }

                await Task.WhenAll(engineTasks);
                var projectTotal = projectCategoryCounts.Values.Sum();
                if (projectTotal > 0)
                {
                    projectSummaries.Add(new ProjectHealthSummary(project.Name, projectTotal, projectCategoryCounts.Select(kvp => new IssueCategoryCount(kvp.Key, kvp.Value)).OrderByDescending(c => c.Count).ToList()));
                }
            });
            await Task.WhenAll(projectTasks);
        }
        catch (OperationCanceledException)
        {
        }

        var totalCategoryCounts = new Dictionary<string, int>();
        int grandTotalIssues = 0;
        foreach (var summary in projectSummaries)
        {
            grandTotalIssues += summary.TotalIssues;
            foreach (var cat in summary.IssuesByCategory)
            {
                if (!totalCategoryCounts.ContainsKey(cat.Category))
                {
                    totalCategoryCounts[cat.Category] = 0;
                }

                totalCategoryCounts[cat.Category] += cat.Count;
            }
        }

        var status = cts.IsCancellationRequested ? $"Analysis timed out after {timeoutSeconds}s. Returning partial results." : $"Completed analysis of {pagedProjects.Count} projects in {sw.Elapsed.TotalSeconds:F1}s.";
        return new ComprehensiveHealthReport(grandTotalIssues, totalCategoryCounts.Select(kvp => new IssueCategoryCount(kvp.Key, kvp.Value)).OrderByDescending(c => c.Count).ToList(), projectSummaries.OrderByDescending(p => p.TotalIssues).ToList(), hasMorePages, hasMorePages ? offset + limit : null, _config.GetRuleStatuses().Where(rule => !rule.Enabled).Select(rule => rule.Name).ToList(), [new OtherDataItem(OtherDataItem.Sources.ComprehensiveHealth, status)]);
    }

    private string ExtractCategory(string smell)
    {
        if (smell.StartsWith("["))
        {
            var endBracket = smell.IndexOf(']');
            if (endBracket > 0)
            {
                return smell.Substring(1, endBracket - 1);
            }
        }

        return "Unknown";
    }

    private void IncrementCount(ConcurrentDictionary<string, int> counts, string category, int amount = 1)
    {
        if (amount == 0)
        {
            return;
        }

        counts.AddOrUpdate(category, amount, (key, old) => old + amount);
    }
}