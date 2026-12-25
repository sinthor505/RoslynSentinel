using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.AnalyzerRules;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.Paging;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>Startup housekeeping run after a solution load: retention sweeps, analyzer rule attachment and edit effect seeding. Each call is fire-and-forget off the load path.</summary>
internal sealed class WorkspaceStartupMaintenance(ILogger<IWorkspaceManager> logger, SentinelConfiguration? analyzerRuleConfig, EditAttributionState editAttribution)
{
    internal void SweepLargeResultsInBackground(string? solutionRoot)
    {
        if (string.IsNullOrWhiteSpace(solutionRoot))
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var deleted = LargeResultHelper.SweepExpired(solutionRoot, TimeSpan.FromDays(LargeResultHelper.RetentionDays));
                if (deleted > 0)
                {
                    if (logger.IsEnabled(LogLevel.Information))
                    {
                        logger.LogInformation("Swept {DeletedCount} expired large result files from {SolutionRoot}", deleted, solutionRoot);
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Large-result sweep failed under {Root}", solutionRoot);
            }
        });
    }

    internal void SweepRuntimeStateInBackground(string? solutionRoot)
    {
        if (string.IsNullOrWhiteSpace(solutionRoot))
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var operations = RuntimeStateRetention.SweepOperations(solutionRoot, RuntimeStateRetention.OperationsMaxAge, RuntimeStateRetention.OperationsMaxCount);
                var validation = RuntimeStateRetention.SweepValidation(solutionRoot, RuntimeStateRetention.ValidationMaxAge);
                RuntimeStateRetention.SweepTestRuns(solutionRoot, TimeSpan.FromDays(TestRunRetentionOptions.RetentionDays), TestRunRetentionOptions.MaxTotalMb * 1024L * 1024L);
                if ((operations + validation) > 0 && logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("Swept {OperationCount} operation blobs and {ValidationCount} validation files from {SolutionRoot}", operations, validation, solutionRoot);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Runtime-state sweep failed under {Root}", solutionRoot);
            }
        });
    }

    /// <summary>Applies the disabled analyzer rules persisted under the solution root (.roslynsentinel/analyzer-rules.json) and makes later rule changes persist there.</summary>
    internal void AttachAnalyzerRuleStore(string? solutionRoot)
    {
        if (analyzerRuleConfig is null || string.IsNullOrWhiteSpace(solutionRoot))
        {
            return;
        }

        analyzerRuleConfig.AttachStore(new AnalyzerRuleStore(solutionRoot, logger));
    }

    // Reads the last hour of operation blobs into the edit effect index (EditEffectSeeder), so an agent's own renames and removals from before a
    // server restart still explain a not-found. Off the load path and outside every lock: the load response never waits for it, and the
    // index has its own gate. Fail-open (the seeder never throws; the catch is for a thread-pool fault only).
    internal void SeedEditEffectsInBackground(string? solutionRoot)
    {
        if (string.IsNullOrWhiteSpace(solutionRoot))
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var offered = EditEffectSeeder.Seed(editAttribution.EditEffects, solutionRoot, DateTime.UtcNow);
                if (offered > 0 && logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("Seeded the edit effect index with {EffectCount} effect(s) from recent operation blobs under {SolutionRoot}", offered, solutionRoot);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Edit effect seeding failed under {Root}", solutionRoot);
            }
        });
    }
}
