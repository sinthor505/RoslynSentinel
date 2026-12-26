using Microsoft.Extensions.Logging;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Common.CallGuards;

namespace RoslynSentinel.Services.Advanced.Refactoring;

public class CommentingService
{
    private readonly CommentingEngine _commentingEngine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ILogger _logger;

    /// <summary>The <see cref="CommentingResult.SkippedByReason"/> key of members left out because the call was cancelled.</summary>
    public const string CancelledReason = "cancelled";

    private const int DefaultMaxMembers = 200;
    private const int DefaultMaxTokens = 2000;

    public CommentingService(
        CommentingEngine commentingEngine,
        IWorkspaceManager workspaceManager,
        ILogger logger)
    {
        _commentingEngine = commentingEngine;
        _workspaceManager = workspaceManager;
        _logger = logger;
    }

        // CONDITIONAL-PARAM-REVIEW-REQUIRED: projectName required for scope=project, filePath required
    // for scope=file; neither is individually required by the schema (enforced at runtime instead).
    public async Task<CommentingResult> BulkCommentTool(
        ToolCallReason reason,
        ScopeLevel scope = ScopeLevel.solution,
        string? projectName = null,
        string? filePath = null,
        bool dryRun = false,
        int maxMembers = DefaultMaxMembers,
        int maxRuntimeSeconds = 0,
        CancellationToken cancellationToken = default)
    {
        await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);

        if (scope == ScopeLevel.project && string.IsNullOrEmpty(projectName))
        {
            throw new InvalidArgumentException("projectName is required when scope=project.");
        }

        var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
        FilePathWrapper resolvedFilePath = writeTarget.Path;

        if (scope == ScopeLevel.file && string.IsNullOrEmpty(resolvedFilePath))
        {
            throw new InvalidArgumentException("filePath is required when scope=file.");
        }

        _workspaceManager.Breakers.Manual.ThrowIfOpen();
        var result = await RunAsync(scope, projectName, resolvedFilePath, dryRun, maxMembers, maxRuntimeSeconds, cancellationToken);
        return writeTarget.WithFinding(result);
    }

    private async Task<CommentingResult> RunAsync(
        ScopeLevel scope, string? projectName, string? filePath, bool dryRun, int maxMembers, int maxRuntimeSeconds, CancellationToken cancellationToken)
    {
        var changeId = Guid.NewGuid().ToString("N")[..8];
        var items = new List<OperationItemRecord>();
        var touchedFiles = new HashSet<FilePathWrapper>();
        var skipped = new List<FailureDetail>();
        var failedFacts = new List<RoslynSentinel.Common.EngineHints.IEngineHint>();

        // Collapses per-member Skipped detail down to a reason->count dict and per-file activity down
        // to a file count -> neither a specific skip reason's file/method nor which of hundreds of
        // files a solution-wide call touched is actionable to a caller; the counts are.
        void ApplySampling(CommentingResult result, List<FailureDetail> allSkipped)
        {
            result.SkippedByReason = allSkipped.GroupBy(skip => skip.Reason).ToDictionary(group => group.Key, group => group.Count());
            result.FilesTouched = touchedFiles.Count;
        }

        // A dry run never calls the model (it returns before CommentFileAsync) and seeds nothing, so only a real
        // run checks the host: a dead host would otherwise seed [ContentHash] attributes and then fail every member.
        if (!dryRun)
        {
            var notReady = await _commentingEngine.CheckLlmReadyAsync(cancellationToken);
            if (notReady is not null)
            {
                throw WriteRefusal.ToException(notReady);
            }
        }

        // ── Phase 1: seed (always runs, mechanical, no LLM) ─────────────────
        var (seedChanges, seededCount, alreadyTaggedAtSeedTime, unresolvedProjects) = await _commentingEngine.SeedContentHashesAsync(
            scope, projectName, filePath, cancellationToken);

        // Distinct from a seed-apply validation failure below: here the [ContentHash] attribute
        // itself could not be injected/verified for one or more touched projects, so
        // SeedContentHashesAsync already dropped those projects' members out of seedChanges rather
        // than stamping an attribute that can't compile. Surfaced separately because the fix differs
        // (a project reference/attribute-generator problem) from a validation failure in the member
        // edits themselves.
        if (unresolvedProjects.Count > 0)
        {
            _logger.LogWarning(
                "BulkComment: could not inject/verify ContentHashAttribute for {Count} project(s): {Projects}",
                unresolvedProjects.Count, string.Join(", ", unresolvedProjects));
        }

        if (seedChanges.Count > 0 && !dryRun)
        {
            try
            {
                var seedApply = await _workspaceManager.ApplyProposedChangesAsync(seedChanges, validateChanges: true, rollbackOnPartialFailure: true, cancellationToken: cancellationToken, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                // First in the record, so the first item of a file holds its text from before this call.
                foreach (var item in OperationBlobWriter.BuildApplyItems(seedApply).Where(i => seedApply.NoOpFiles?.Contains(i.FilePath, StringComparer.OrdinalIgnoreCase) != true))
                {
                    item.Reason = "phase:seed";
                    items.Add(item);
                }
            }
            catch (Exception ex) when (ex is IWriteFailure)
            {
                var failure = ((IWriteFailure)ex).Failure;
                string seedAbortReason;
                if (ex is PartialWriteException)
                {
                    _logger.LogWarning("BulkComment: seed-phase write partially applied: {Summary}; aborting before the work phase",
                        failure.Summary);
                    seedAbortReason = WriteFailureExceptions.DescribePartialWrite("seed_write_partial", failure) + " No comment changes were written this call.";
                }
                else if (failure.Diagnostics is not null)
                {
                    var diagnosticCount = failure.Diagnostics.Diagnostics.Count;
                    _logger.LogWarning("BulkComment: validation found {Count} error(s) in seed-phase changes; aborting before the work phase",
                        diagnosticCount);
                    seedAbortReason = $"seed_validation_failed ({diagnosticCount} diagnostic(s)); no seed or comment changes were written this call";
                }
                else if (failure.RefusalCode is not null)
                {
                    _logger.LogWarning("BulkComment: seed-phase write refused: {Summary}; aborting before the work phase",
                        failure.Summary);
                    seedAbortReason = $"seed_write_refused: {failure.Summary}; no seed or comment changes were written this call";
                }
                else
                {
                    _logger.LogWarning("BulkComment: seed-phase write failed on disk: {Summary}; aborting before the work phase",
                        failure.Summary);
                    seedAbortReason = $"seed_write_failed: writing the seed changes to disk failed: {failure.Summary}; no seed or comment changes were written this call";
                }

                // Abort here rather than falling through to Phase 2: the seed writes were rejected,
                // so FindStaleMembersAsync would see the pre-seed workspace and every stale member's
                // eventual per-file apply would hit the same validation failure again -> previously
                // this ran unabated until the circuit breaker tripped, having burned thousands of
                // attempts to produce zero net comments (see docs history: "BulkCommentTool fails to
                // apply any comments").
                var abortResult = new CommentingResult
                {
                    TotalMembers = alreadyTaggedAtSeedTime + seededCount,
                    AlreadyCurrent = alreadyTaggedAtSeedTime,
                    Seeded = 0,
                    CommentedThisCall = 0,
                    RemainingStale = seededCount,
                    Severity = "halt",
                    BreakerOpen = _workspaceManager.Breakers.Manual.GetBreakerStatus().Open,
                    DryRun = false,
                    FailureCode = ((IWriteFailure)ex).ErrorCode,
                    Facts = failure.Facts,
                };
                ApplySampling(abortResult, seedChanges.Keys.Select(path => new FailureDetail
                {
                    FilePath = path,
                    Reason = seedAbortReason,
                    Outcome = ItemRecordOutcome.Failed,
                }).ToList());
                return abortResult;
            }
        }

        foreach (var path in seedChanges.Keys)
        {
            touchedFiles.Add(path);
        }

        // ── Phase 2: find stale members. When dryRun, the seed-phase changes were never applied,
        // so this walk sees the pre-seed workspace -> every never-tagged member is (correctly)
        // reported as stale/planned work, same as a real run would find before seeding lands. ──
        // Once the seed phase has written, a cancel is honoured only in the per-file loop, which saves the undo record.
        var beforeLoopToken = items.Count > 0 ? CancellationToken.None : cancellationToken;
        var allStaleMembers = await _commentingEngine.FindStaleMembersAsync(scope, projectName, filePath, beforeLoopToken);

        // Members in a project whose ContentHashAttribute couldn't be injected/verified were
        // already excluded from seedChanges above -> exclude them here too, otherwise Phase 2 would
        // try to comment+apply them and hit the identical validation failure per file instead of
        // the single seed-phase failure this was meant to replace.
        var unresolvedProjectSet = unresolvedProjects.ToHashSet();
        var staleMembers = unresolvedProjectSet.Count > 0
            ? allStaleMembers.Where(m => !unresolvedProjectSet.Contains(m.ProjectName)).ToList()
            : allStaleMembers;

        if (unresolvedProjectSet.Count > 0)
        {
            foreach (var member in allStaleMembers.Where(m => unresolvedProjectSet.Contains(m.ProjectName)))
            {
                skipped.Add(new FailureDetail
                {
                    FilePath = member.FilePath,
                    MethodName = member.MemberName,
                    Reason = "content_hash_attribute_unresolved: ContentHashAttribute could not be injected/verified for this project",
                    Outcome = ItemRecordOutcome.Skipped,
                });
                touchedFiles.Add(member.FilePath);
            }
        }

        // Members with no [ContentHash] at all show up in both seededCount (this call's seed pass)
        // and staleMembers (they're maximally stale) -> total scope size is the union of "already
        // tagged before this call" and "newly seeded this call".
        int totalMembers = alreadyTaggedAtSeedTime + seededCount;
        int alreadyCurrentCount = totalMembers - staleMembers.Count;

        if (dryRun)
        {
            var dryRunResult = new CommentingResult
            {
                TotalMembers = totalMembers,
                AlreadyCurrent = alreadyCurrentCount,
                Seeded = seededCount,
                CommentedThisCall = 0,
                RemainingStale = staleMembers.Count,
                Severity = "ok",
                BreakerOpen = false,
                DryRun = true,
            };
            ApplySampling(dryRunResult, skipped.Concat(staleMembers.Select(m => new FailureDetail
            {
                FilePath = m.FilePath,
                MethodName = m.MemberName,
                Reason = "dry_run",
                Outcome = ItemRecordOutcome.Skipped,
            })).ToList());
            return dryRunResult;
        }

        // ── Phase 2: comment stale members, up to maxMembers / maxRuntimeSeconds ──
        // Applied per-file, not per-member: BulkCommentTool operates at file granularity (one disk
        // write per file, covering every stale member that file had), unlike the *Async* migration
        // tools which apply per-member because a single member's edit there can touch multiple
        // files. Grouping preserves each file's original stale-member order.
        var deadline = maxRuntimeSeconds > 0 ? DateTime.UtcNow.AddSeconds(maxRuntimeSeconds) : (DateTime?)null;
        int commented = 0;
        int succeeded = 0;
        int failed = 0;
        var baseSolution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, beforeLoopToken);

        var membersByFile = staleMembers
            .GroupBy(m => m.FilePath)
            .Select(g => g.ToList())
            .ToList();

        for (var fileIndex = 0; fileIndex < membersByFile.Count; fileIndex++)
        {
            var fileMembers = membersByFile[fileIndex];
            var currentFilePath = fileMembers[0].FilePath;
            var skippedBeforeFile = skipped.Count;
            var failedBeforeFile = failed;
            try
            {
                // Cap/deadline checks apply per-member-slot so a file straddling the cap still processes
                // as many of its own members as fit, same budget semantics as the old per-member loop.
                var toProcess = new List<CommentingEngine.MemberSite>();
                foreach (var site in fileMembers)
                {
                    if (commented >= maxMembers)
                    {
                        skipped.Add(new FailureDetail { FilePath = site.FilePath, MethodName = site.MemberName, Reason = "maxMembers cap reached", Outcome = ItemRecordOutcome.Skipped });
                        touchedFiles.Add(site.FilePath);
                        continue;
                    }

                    if (deadline.HasValue && DateTime.UtcNow >= deadline.Value)
                    {
                        skipped.Add(new FailureDetail { FilePath = site.FilePath, MethodName = site.MemberName, Reason = "maxRuntimeSeconds cap reached", Outcome = ItemRecordOutcome.Skipped });
                        touchedFiles.Add(site.FilePath);
                        continue;
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    toProcess.Add(site);
                    commented++;
                }

                if (toProcess.Count == 0)
                {
                    continue;
                }

                var (finalText, outcomes) = await _commentingEngine.CommentFileAsync(baseSolution, currentFilePath, toProcess, DefaultMaxTokens, cancellationToken);

                var succeededSites = new HashSet<CommentingEngine.MemberSite>(outcomes.Where(o => o.Succeeded).Select(o => o.Site));
                foreach (var outcome in outcomes.Where(o => !o.Succeeded))
                {
                    skipped.Add(new FailureDetail { FilePath = outcome.Site.FilePath, MethodName = outcome.Site.MemberName, Reason = outcome.FailureReason ?? "unknown failure", Outcome = ItemRecordOutcome.Failed });
                    touchedFiles.Add(outcome.Site.FilePath);
                    failed++;
                    // NOTE: per-file failure causes stay text (SkippedByReason keys); no production code reads a typed cause (2026-12-25).
                    foreach (var fact in outcome.Facts)
                    {
                        if (!failedFacts.Contains(fact))
                        {
                            failedFacts.Add(fact);
                        }
                    }
                }

                if (finalText == null || succeededSites.Count == 0)
                {
                    continue;
                }

                ApplyChangesResult applyResult;
                try
                {
                    applyResult = await _workspaceManager.ApplyProposedChangesAsync(
                        new DocumentChangeSet { { currentFilePath, finalText } }, validateChanges: true, cancellationToken: cancellationToken, staleReadPolicy: StaleReadPolicy.RefuseIfObservedStaleQuiet);
                }
                catch (Exception ex) when (ex is IWriteFailure)
                {
                    var failure = ((IWriteFailure)ex).Failure;
                    failedFacts.AddRange(failure.Facts.Where(fact => !failedFacts.Contains(fact)).ToList());
                    var reason = failure.RefusalCode != null
                        ? $"write refused: {failure.Summary}"
                        : failure.Diagnostics is not null
                        ? $"apply validation failed ({failure.Diagnostics.Diagnostics.Count} diagnostic(s))"
                        : "apply failed";
                    foreach (var site in toProcess.Where(s => succeededSites.Contains(s)))
                    {
                        skipped.Add(new FailureDetail { FilePath = site.FilePath, MethodName = site.MemberName, Reason = reason, Outcome = ItemRecordOutcome.Failed });
                        touchedFiles.Add(site.FilePath);
                        failed++;
                    }

                    continue;
                }

                string? beforeSource = null;
                applyResult.PreImages?.TryGetValue(currentFilePath, out beforeSource);
                var afterSource = applyResult.WrittenTextFor(currentFilePath);
                foreach (var site in toProcess.Where(s => succeededSites.Contains(s)))
                {
                    items.Add(new OperationItemRecord
                    {
                        FilePath = site.FilePath,
                        MethodName = site.MemberName,
                        Outcome = ItemRecordOutcome.Succeeded,
                        BeforeSource = beforeSource,
                        AfterSource = afterSource,
                    });
                    touchedFiles.Add(site.FilePath);
                    succeeded++;
                }
            }
            // A cancel never leaves a half-written batch: once a file is written, stop here and still save the undo record below.
            // With nothing written the cancel propagates.
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && items.Count > 0)
            {
                skipped.RemoveRange(skippedBeforeFile, skipped.Count - skippedBeforeFile);
                failed = failedBeforeFile;
                foreach (var site in membersByFile.Skip(fileIndex).SelectMany(members => members))
                {
                    skipped.Add(new FailureDetail { FilePath = site.FilePath, MethodName = site.MemberName, Reason = CancelledReason, Outcome = ItemRecordOutcome.Skipped });
                    touchedFiles.Add(site.FilePath);
                }

                break;
            }
        }

        _workspaceManager.Breakers.Manual.RecordBatchOutcome(succeeded, failed, rolledBack: 0, skipped: skipped.Count - failed);

        var blobName = await OperationBlobWriter.WriteBatchBlobOrTripAsync(_workspaceManager.Breakers.Unrecoverable, "bulk_comment", changeId, items, _workspaceManager.GetSolutionRoot(), _logger);

        var status = _workspaceManager.Breakers.Manual.GetBreakerStatus();

        var finalResult = new CommentingResult
        {
            TotalMembers = totalMembers,
            AlreadyCurrent = alreadyCurrentCount,
            Seeded = seededCount,
            CommentedThisCall = succeeded,
            // Not-yet-successfully-commented members: failed/apply-failed members remain stale
            // (their [ContentHash] was never updated) same as cap-skipped ones, so a re-invoke
            // picks all of them back up via FindStaleMembersAsync.
            RemainingStale = staleMembers.Count - succeeded,
            Severity = status.Severity,
            BreakerOpen = status.Open,
            DryRun = false,
            BlobName = blobName,
            Facts = failedFacts,
            // Nothing landed although there was work: members failed, or were left out because their project's
            // ContentHash attribute was unresolved (so a model outage reads the same on a first and a later run).
            FailureCode = succeeded == 0 && (failed > 0 || staleMembers.Count < allStaleMembers.Count)
                ? FailureCode.AllItemsFailed
                : null,
        };
        ApplySampling(finalResult, skipped);
        return finalResult;
    }
}
