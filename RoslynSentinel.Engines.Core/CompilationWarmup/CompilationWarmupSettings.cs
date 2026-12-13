using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.CompilationWarmup;

/// <summary>Options for the background compilation warm-up: depth, reload trigger and reload debounce.</summary>
public sealed record CompilationWarmupSettings(CompilationWarmupDepth Depth, bool OnReload, int ReloadDebounceMs);

/// <summary>Seam for one compilation warm-up pass over a solution, so the coordinator can be tested without Roslyn.</summary>
internal interface ICompilationWarmupPass
{
    /// <summary>Runs one warm-up pass, reporting each stage start, and returns its result.</summary>
    Task<CompilationWarmupResult> RunAsync(Solution solution, CompilationWarmupDepth depth, Action<CompilationWarmupState> onStageStarted, CancellationToken cancellationToken);
}
