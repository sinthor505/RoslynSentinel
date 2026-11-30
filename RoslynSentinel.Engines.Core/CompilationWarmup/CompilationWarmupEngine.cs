using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.Core.CompilationWarmup;

/// <summary>Roslyn-backed compilation warm-up engine that compiles projects in dependency order.</summary>
public sealed class CompilationWarmupEngine : ICompilationWarmupPass
{
    /// <summary>Default stage-2 parallelism: half the logical processors, never below 2.</summary>
    public static int DefaultStage2Parallelism => Math.Max(2, Environment.ProcessorCount / 2);

    /// <summary>Runs one warm-up pass over the solution at the requested depth.</summary>
    public Task<CompilationWarmupResult> RunAsync(Solution solution, CompilationWarmupDepth depth, Action<CompilationWarmupState> onStageStarted, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO implement (Step 3)
    }

    /// <summary>Orders the solution's projects so that every project follows its project references.</summary>
    internal static IReadOnlyList<ProjectId> OrderProjects(Solution solution)
    {
        throw new NotImplementedException(); // TODO implement (Step 3)
    }
}
