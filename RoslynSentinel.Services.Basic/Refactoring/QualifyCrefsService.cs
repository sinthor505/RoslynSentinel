using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Services.Basic.FileEdits;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>
/// Backs the QualifyCrefsTool tool: resolves the scope to documents, qualifies bare member crefs per document through
/// <see cref="CrefQualifier"/>, and writes each project's edits as one validated batch through
/// <see cref="ValidateAndApplyHelper"/>. dryRun runs the same compile gate and returns the same batch without writing.
/// Projects run one after another. A call-level failure is thrown; a per-project failure is recorded in the report.
/// </summary>
public class QualifyCrefsService
{
    private const string ToolName = "QualifyCrefs";

    private readonly ValidationEngine _validationEngine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ILogger _logger;
    private readonly ValidateAndApplyService _validateAndApply;

    public QualifyCrefsService(ValidationEngine validationEngine, IWorkspaceManager workspaceManager, ILogger logger, ValidateAndApplyService validateAndApply)
    {
        _validationEngine = validationEngine;
        _workspaceManager = workspaceManager;
        _logger = logger;
        _validateAndApply = validateAndApply;
    }

    /// <summary>
    /// Qualifies the bare member crefs in the scoped documents. dryRun writes nothing and returns the planned summary
    /// (with diffs when returnDiff is set). Otherwise each project's batch is applied in turn.
    /// </summary>
    /// <remarks>
    /// Each project is isolated: an exception in one project is recorded as that project's failed outcome, and the
    /// batches earlier projects already wrote keep their ChangeIds. Only failures before the project loop propagate to
    /// the caller. In a dry run, partially_applied means some projects would be rejected by the compile gate.
    /// </remarks>
    public async Task<object> QualifyAsync(
        ScopeLevel scope,
        string? scopeName,
        string? containingType,
        bool dryRun,
        bool returnDiff,
        CancellationToken cancellationToken)
    {
        if (scope != ScopeLevel.solution && string.IsNullOrWhiteSpace(scopeName))
        {
            // The retry widens the scope, so it only plans: a call that asked to write must not write the whole solution unreviewed.
            var retry = new Dictionary<string, string> { ["scope"] = nameof(ScopeLevel.solution) };
            if (!dryRun)
            {
                retry["dryRun"] = "true";
            }

            throw new InvalidArgumentException(
                $"scopeName is required when scope is '{scope}': a file path for scope file, a project name for scope project.")
            {
                Facts = [new RetryInputsHint(retry, [])],
            };
        }

        var writeTarget = scope == ScopeLevel.file
            ? await WriteTargetResolver.ResolveAsync(_workspaceManager, scopeName!.Trim(), cancellationToken)
            : null;

        var documentScope = scope switch
        {
            ScopeLevel.file => DocumentScope.ForFile(writeTarget!.Path),
            ScopeLevel.project => DocumentScope.ForProject(scopeName!.Trim()),
            _ => DocumentScope.WholeSolution,
        };

        var initial = await _workspaceManager.GetDocumentsAsync(documentScope, ReadSource.Committed, cancellationToken);

        // One group per project, one entry per file (a linked file appears in several projects; the first one wins).
        var groups = initial
            .Where(d => d.FilePath is not null)
            .GroupBy(d => d.FilePath!, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.FirstInOrder())
            .GroupBy(d => d.Project.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // A scope with no documents (an empty project or solution) is valid input: nothing to qualify, so no_changes.
        if (groups.Count == 0)
        {
            return WithFinding(WithNextSteps(QualifyCrefsReport.Build(Array.Empty<QualifyCrefsProjectOutcome>(), dryRun, _workspaceManager.WorkspaceVersion)), writeTarget);
        }

        var filter = BuildFilter(containingType);
        var runs = new List<QualifyCrefsProjectRun>();

        foreach (var group in groups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            runs.Add(await QualifyProjectAsync(group, filter, dryRun, returnDiff, cancellationToken));
        }

        var outcomes = runs.Select(r => QualifyCrefsReport.ToOutcome(r, dryRun)).ToList();
        var failures = outcomes.Where(o => o.IsError).ToList();

        // An error only when every project failed; a project that needed no change counts as not failed (D30).
        if (failures.Count > 0 && failures.Count == outcomes.Count)
        {
            var partialWrites = failures.Where(f => f.PartialWrite is not null).Select(f => f.PartialWrite).ToList();
            var message = (dryRun
                    ? "No project passed validation; nothing would be written. "
                    : partialWrites.Count > 0
                        ? $"No project's batch completed. {string.Join(" ", partialWrites)} "
                        : "No project's batch could be applied; every file is unchanged. ")
                + string.Join(" ", failures.Select(f => $"{f.Project}: {f.Error}"));
            throw WriteRefusal.ToException(new ResultError(
                failures[0].ErrorCode ?? FailureCode.Exception,
                message,
                StructuredDetail: failures.Cast<object>().ToList()));
        }

        return WithFinding(WithNextSteps(QualifyCrefsReport.Build(outcomes, dryRun, _workspaceManager.WorkspaceVersion)), writeTarget);
    }

    /// <summary>
    /// Qualifies one project's documents and applies (or validates) its batch. An exception here is recorded as a
    /// failed project outcome instead of being thrown, so batches already written by earlier projects keep their
    /// ChangeIds. OperationCanceledException is rethrown. The error text comes from ToolErrorMapper, never raw.
    /// </summary>
    private async Task<QualifyCrefsProjectRun> QualifyProjectAsync(
        IGrouping<string, Document> group,
        Func<ISymbol, bool>? filter,
        bool dryRun,
        bool returnDiff,
        CancellationToken cancellationToken)
    {
        try
        {
            // Re-read the committed solution per project: an earlier project's write has already resynced it,
            // so Document objects from the first read are stale for later projects.
            var wanted = new HashSet<string>(group.Select(d => d.FilePath!), StringComparer.OrdinalIgnoreCase);
            var fresh = await _workspaceManager.GetDocumentsAsync(
                DocumentScope.ForProject(group.Key), ReadSource.Committed, cancellationToken);

            var changes = new DocumentChangeSet();
            var files = new List<string>();
            var qualified = 0;
            var skippedAlreadyQualified = 0;
            var skippedTypeOrPredefined = 0;
            var skippedUnresolved = 0;
            var droppedByRebind = 0;

            foreach (var document in fresh.Where(d => d.FilePath is not null && wanted.Contains(d.FilePath)))
            {
                var result = await CrefQualifier.QualifyDocumentAsync(document, filter, cancellationToken);
                qualified += result.Qualified;
                skippedAlreadyQualified += result.SkippedAlreadyQualified;
                skippedTypeOrPredefined += result.SkippedTypeOrPredefined;
                skippedUnresolved += result.SkippedUnresolved;
                droppedByRebind += result.DroppedByRebind;

                if (result.Edits.Count == 0)
                {
                    continue;
                }

                var text = await document.GetTextAsync(cancellationToken);
                changes[new FilePathWrapper(document.FilePath!)] = text.WithChanges(result.Edits).ToString();
                files.Add(document.FilePath!);
            }

            ApplyOutcome? apply = null;
            ResultError? error = null;
            string? partialWrite = null;
            if (changes.Count > 0)
            {
                try
                {
                    apply = await _validateAndApply.WriteValidatedAsync(
                        _validationEngine,
                        _workspaceManager,
                        _logger,
                        changes,
                        ToolName,
                        dryRun: dryRun,
                        returnDiff: returnDiff,
                        cancellationToken: cancellationToken);
                }
                catch (Exception ex) when (ex is IWriteFailure)
                {
                    error = ToolErrorDetail.ToResultError(ex, ToolName);
                    files.Clear();
                    if (ex is PartialWriteException partial)
                    {
                        partialWrite = DescribePartialWrite(group.Key, partial.Failure);
                    }
                }
            }

            return new QualifyCrefsProjectRun(
                group.Key,
                files,
                qualified,
                skippedAlreadyQualified,
                skippedTypeOrPredefined,
                skippedUnresolved,
                droppedByRebind,
                apply,
                error,
                partialWrite);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "{Tool} failed for project {Project}", ToolName, group.Key);

            // Recorded as this project's failed outcome: nothing of this project landed, and the counters are unknown.
            return new QualifyCrefsProjectRun(
                group.Key,
                new List<string>(),
                0,
                0,
                0,
                0,
                0,
                null,
                ToolErrorMapper.ToResultError(ex, _workspaceManager, ToolName));
        }
    }

    private static string DescribePartialWrite(string project, WriteFailure failure)
    {
        var noOp = failure.NoOpFiles ?? [];
        var written = (failure.SucceededFiles ?? []).Where(p => !noOp.Contains(p)).ToList();
        var notRestored = failure.RollbackFailedFiles ?? [];
        var parts = new List<string>();
        if (written.Count > 0)
        {
            parts.Add($"written: {string.Join(", ", written)}");
        }

        if (notRestored.Count > 0)
        {
            parts.Add($"could not be restored: {string.Join(", ", notRestored)}");
        }

        return $"{project}: the write was partial ({string.Join("; ", parts)}).";
    }

    /// <summary>
    /// Matches the containing type by simple name or by display string. Null when no filter was given, so every
    /// bare member cref is considered.
    /// </summary>
    private static Func<ISymbol, bool>? BuildFilter(string? containingType)
    {
        if (string.IsNullOrWhiteSpace(containingType))
        {
            return null;
        }

        var wanted = containingType.Trim();
        return symbol => symbol.ContainingType is { } owner
            && (string.Equals(owner.Name, wanted, StringComparison.Ordinal)
                || string.Equals(owner.ToDisplayString(), wanted, StringComparison.Ordinal));
    }

    private static QualifyCrefsSummary WithFinding(QualifyCrefsSummary summary, WriteTargetPath? writeTarget) =>
        writeTarget is null ? summary : writeTarget.WithFinding(summary);

    // The next steps of a report: apply a plan that has edits, look at the plan after a write that wrote nothing, or revert one batch.
    private static QualifyCrefsSummary WithNextSteps(QualifyCrefsSummary summary)
    {
        var items = new List<OtherDataItem>();
        if (summary.DryRun && summary.AffectedFiles.Count > 0)
        {
            items.Add(new OtherDataItem(ToolName, "This plan has not been applied.")
            {
                Fact = new RetryInputsHint(new Dictionary<string, string> { ["dryRun"] = "false" }, []),
            });
        }

        if (!summary.DryRun && summary.ChangeIds.Count == 0)
        {
            items.Add(new OtherDataItem(ToolName, "A dry run reports the plan without writing.")
            {
                Fact = new RetryInputsHint(new Dictionary<string, string> { ["dryRun"] = "true" }, []),
            });
        }

        foreach (var project in summary.Projects.Where(p => p.ChangeId is not null && !summary.DryRun))
        {
            items.Add(new OtherDataItem(ToolName, $"Change {project.ChangeId} ({project.Project}) can be reverted on its own.")
            {
                Fact = new UndoChangeHint(project.ChangeId!),
            });
        }

        return items.Count == 0 ? summary : (QualifyCrefsSummary)summary.WithOtherData(items);
    }
}
