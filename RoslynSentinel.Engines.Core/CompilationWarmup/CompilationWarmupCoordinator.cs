using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;
using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.Core.CompilationWarmup;

/// <summary>Drives background compilation warm-up in response to workspace load, reload and swap events.</summary>
public sealed class CompilationWarmupCoordinator : IWorkspaceWarmup
{
    /// <summary>Creates a coordinator over the given pass seam, settings and logger.</summary>
    internal CompilationWarmupCoordinator(ICompilationWarmupPass pass, CompilationWarmupSettings settings, ILogger<CompilationWarmupCoordinator> logger)
    {
        throw new NotImplementedException(); // TODO implement (Step 4)
    }

    /// <summary>Creates a coordinator over the Roslyn-backed warm-up engine.</summary>
    public CompilationWarmupCoordinator(CompilationWarmupEngine engine, CompilationWarmupSettings settings, ILogger<CompilationWarmupCoordinator> logger) : this((ICompilationWarmupPass)engine, settings, logger) { }

    /// <summary>Called when a solution is first loaded.</summary>
    public void OnSolutionLoaded(Solution solution, int workspaceVersion)
    {
        throw new NotImplementedException(); // TODO implement (Step 4)
    }

    /// <summary>Called when a solution is reloaded.</summary>
    public void OnSolutionReloaded(Solution solution, int workspaceVersion)
    {
        throw new NotImplementedException(); // TODO implement (Step 4)
    }

    /// <summary>Called when the workspace is swapped to a new workspace instance.</summary>
    public void OnWorkspaceSwapped()
    {
        throw new NotImplementedException(); // TODO implement (Step 4)
    }

    /// <summary>Called when the workspace manager is disposed.</summary>
    public void OnManagerDisposed()
    {
        throw new NotImplementedException(); // TODO implement (Step 4)
    }

    /// <summary>Current warm-up status snapshot.</summary>
    public CompilationWarmupSnapshot Status
    {
        get
        {
            throw new NotImplementedException(); // TODO implement (Step 4)
        }
    }
}
