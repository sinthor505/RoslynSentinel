using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;
using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.Core.CompilationWarmup;

/// <summary>Drives background compilation warm-up in response to workspace load, reload and swap events.</summary>
public sealed class CompilationWarmupCoordinator : IWorkspaceWarmup
{
    private readonly object _gate = new();
    private readonly ICompilationWarmupPass _pass;
    private readonly CompilationWarmupSettings _settings;
    private readonly ILogger<CompilationWarmupCoordinator> _logger;
    private readonly CompilationWarmupMetricsLog? _metrics;
    private readonly System.Threading.Timer _reloadTimer;
    private CancellationTokenSource? _passCts;
    private long _generation;
    private Solution? _pendingSolution;
    private int _pendingVersion;
    private CompilationWarmupSnapshot _snapshot;
    private bool _disposed;

    /// <summary>Starts a pass for the given solution. Caller holds the gate.</summary>
    private void StartPassLocked(Solution solution, int workspaceVersion, CompilationWarmupTrigger trigger)
    {
        var cts = new CancellationTokenSource();
        var previous = _passCts;
        _passCts = cts;
        var generation = ++_generation;
        previous?.Cancel();
        previous?.Dispose();
        _snapshot = new CompilationWarmupSnapshot(CompilationWarmupState.RunningCompilations, trigger, _settings.Depth, DateTime.UtcNow, workspaceVersion, null);
        var token = cts.Token;
        _ = Task.Run(() => RunPassAsync(generation, solution, workspaceVersion, trigger, token));
    }

    /// <summary>Timer callback: starts a reload pass for the pending solution, if one is still stored.</summary>
    private void OnReloadTimerFired(object? state)
    {
        lock (_gate)
        {
            var solution = _pendingSolution;
            if (_disposed || solution is null)
            {
                return;
            }

            _pendingSolution = null;
            StartPassLocked(solution, _pendingVersion, CompilationWarmupTrigger.Reload);
        }
    }

    /// <summary>Runs one pass and records its outcome when its generation is still current.</summary>
    private async Task RunPassAsync(long generation, Solution solution, int workspaceVersion, CompilationWarmupTrigger trigger, CancellationToken token)
    {
        _logger.LogInformation("Compilation warm-up started: trigger {Trigger}, depth {Depth}, workspace version {WorkspaceVersion}", trigger, _settings.Depth, workspaceVersion);
        try
        {
            var result = await _pass.RunAsync(solution, _settings.Depth, stage => SetStage(generation, stage), token).ConfigureAwait(false);
            if (SetTerminal(generation, CompilationWarmupState.Completed, result, solution.FilePath))
            {
                _logger.LogInformation("Compilation warm-up finished: {ProjectsCompiled} projects compiled, {TreesBound} trees bound, compilations {CompilationsMs} ms, models {ModelsMs} ms", result.ProjectsCompiled, result.TreesBound, result.CompilationsMs, result.ModelsMs);
            }
        }
        catch (OperationCanceledException)
        {
            SetTerminal(generation, CompilationWarmupState.Cancelled, null, solution.FilePath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Compilation warm-up failed");
            SetTerminal(generation, CompilationWarmupState.Failed, null, solution.FilePath);
        }
    }

    /// <summary>Records a stage start when its generation is still current.</summary>
    private void SetStage(long generation, CompilationWarmupState stage)
    {
        lock (_gate)
        {
            if (generation != _generation)
            {
                return;
            }

            _snapshot = _snapshot with { State = stage };
        }
    }

    /// <summary>Records a terminal state when its generation is still current; returns whether it was recorded.</summary>
    private bool SetTerminal(long generation, CompilationWarmupState state, CompilationWarmupResult? result, string? solutionFilePath)
    {
        CompilationWarmupSnapshot snapshot;
        lock (_gate)
        {
            if (generation != _generation)
            {
                return false;
            }

            _snapshot = _snapshot with { State = state, Result = result };
            snapshot = _snapshot;
        }

        AppendMetrics(solutionFilePath, snapshot);
        return true;
    }

    /// <summary>Appends a finished pass to the metrics log. Runs outside the gate and never throws into the pass task.</summary>
    private void AppendMetrics(string? solutionFilePath, CompilationWarmupSnapshot snapshot)
    {
        try
        {
            if (_metrics is null)
            {
                return;
            }

            if (!_metrics.Append(solutionFilePath, snapshot))
            {
                _logger.LogDebug("warm-up metrics row not written");
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "warm-up metrics row not written");
        }
    }

    /// <summary>Creates a coordinator over the given pass seam, settings and logger.</summary>
    internal CompilationWarmupCoordinator(ICompilationWarmupPass pass, CompilationWarmupSettings settings, ILogger<CompilationWarmupCoordinator> logger, CompilationWarmupMetricsLog? metrics = null)
    {
        _pass = pass;
        _metrics = metrics;
        _settings = settings;
        _logger = logger;
        _snapshot = new CompilationWarmupSnapshot(CompilationWarmupState.NotRun, null, settings.Depth, null, 0, null);
        _reloadTimer = new System.Threading.Timer(OnReloadTimerFired, null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>Creates a coordinator over the Roslyn-backed warm-up engine.</summary>
    public CompilationWarmupCoordinator(CompilationWarmupEngine engine, CompilationWarmupSettings settings, ILogger<CompilationWarmupCoordinator> logger) : this((ICompilationWarmupPass)engine, settings, logger, new CompilationWarmupMetricsLog()) { }

    /// <summary>Called when a solution is first loaded.</summary>
    public void OnSolutionLoaded(Solution solution, int workspaceVersion)
    {
        if (_settings.Depth == CompilationWarmupDepth.Off)
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _pendingSolution = null;
            _reloadTimer.Change(Timeout.Infinite, Timeout.Infinite);
            StartPassLocked(solution, workspaceVersion, CompilationWarmupTrigger.Load);
        }
    }

    /// <summary>Called when a solution is reloaded.</summary>
    public void OnSolutionReloaded(Solution solution, int workspaceVersion)
    {
        if (_settings.Depth == CompilationWarmupDepth.Off || !_settings.OnReload)
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _pendingSolution = solution;
            _pendingVersion = workspaceVersion;
            _reloadTimer.Change(Math.Max(0, _settings.ReloadDebounceMs), Timeout.Infinite);
        }
    }

    /// <summary>Called when the workspace is swapped to a new workspace instance.</summary>
    public void OnWorkspaceSwapped()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _pendingSolution = null;
            _reloadTimer.Change(Timeout.Infinite, Timeout.Infinite);
            _passCts?.Cancel();
        }
    }

    /// <summary>Called when the workspace manager is disposed.</summary>
    public void OnManagerDisposed()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _pendingSolution = null;
            _passCts?.Cancel();
            _passCts?.Dispose();
            _passCts = null;
            _reloadTimer.Dispose();
        }
    }

    /// <summary>Current warm-up status snapshot.</summary>
    public CompilationWarmupSnapshot Status
    {
        get
        {
            lock (_gate)
            {
                return _snapshot;
            }
        }
    }
}
