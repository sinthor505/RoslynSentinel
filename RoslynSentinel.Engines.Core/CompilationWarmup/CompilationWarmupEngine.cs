using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.CompilationWarmup;

/// <summary>Roslyn-backed compilation warm-up engine that compiles projects in dependency order.</summary>
public sealed class CompilationWarmupEngine : ICompilationWarmupPass
{
    /// <summary>Default stage-2 parallelism: half the logical processors, never below 2.</summary>
    public static int DefaultStage2Parallelism => Math.Max(2, Environment.ProcessorCount / 2);

    /// <summary>Runs one warm-up pass over the solution at the requested depth.</summary>
    public async Task<CompilationWarmupResult> RunAsync(Solution solution, CompilationWarmupDepth depth, Action<CompilationWarmupState> onStageStarted, CancellationToken cancellationToken)
    {
        if (depth == CompilationWarmupDepth.Off)
        {
            return new CompilationWarmupResult(0, 0, 0, 0);
        }

        var csharpProjects = new List<Project>();
        foreach (var project in solution.Projects)
        {
            if (project.Language == LanguageNames.CSharp)
            {
                csharpProjects.Add(project);
            }
        }

        onStageStarted(CompilationWarmupState.RunningCompilations);
        var projectsCompiled = 0;
        var compilationsWatch = Stopwatch.StartNew();
        await Parallel.ForEachAsync(csharpProjects, new ParallelOptions { CancellationToken = cancellationToken }, async (project, ct) =>
        {
            var compilation = await project.GetCompilationAsync(ct);
            if (compilation is not null)
            {
                Interlocked.Increment(ref projectsCompiled);
            }
        });
        compilationsWatch.Stop();

        var treesBound = 0;
        var modelsWatch = Stopwatch.StartNew();
        if (depth == CompilationWarmupDepth.Models)
        {
            onStageStarted(CompilationWarmupState.RunningModels);
            foreach (var projectId in OrderProjects(solution))
            {
                var project = solution.GetProject(projectId);
                if (project is null)
                {
                    continue;
                }

                var compilation = await project.GetCompilationAsync(cancellationToken);
                if (compilation is null)
                {
                    continue;
                }

                await Parallel.ForEachAsync(compilation.SyntaxTrees, new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = DefaultStage2Parallelism }, (tree, ct) =>
            {
                _ = compilation.GetSemanticModel(tree).GetDiagnostics(cancellationToken: ct);
                Interlocked.Increment(ref treesBound);
                return ValueTask.CompletedTask;
            });
            }
        }
        modelsWatch.Stop();

        return new CompilationWarmupResult(projectsCompiled, treesBound, compilationsWatch.ElapsedMilliseconds, modelsWatch.ElapsedMilliseconds);
    }

    /// <summary>Orders the solution's projects so that every project follows its project references.</summary>
    internal static IReadOnlyList<ProjectId> OrderProjects(Solution solution)
    {
        var ordered = new List<ProjectId>();
        foreach (var projectId in solution.GetProjectDependencyGraph().GetTopologicallySortedProjects())
        {
            var project = solution.GetProject(projectId);
            if (project is not null && project.Language == LanguageNames.CSharp)
            {
                ordered.Add(projectId);
            }
        }

        return ordered;
    }
}
