using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ContentHash;
using RoslynSentinel.Common.Locking;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Lookup;
using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>
/// Folds on-disk changes into the in-memory solution: the read-path folds (one file, or the whole pending queue),
/// the in-memory document update the write chokepoint and the debounce handler share, and removal of a deleted document.
/// </summary>
internal sealed class DocumentFolder(
    WorkspaceKernel kernel,
    PendingFoldQueue pendingFolds,
    WorkspaceLoadTracker loadTracker,
    FileBaseline fileBaseline,
    Func<bool> isWatcherOverflowed,
    ILogger<IWorkspaceManager> logger)
{
    // Read-path fold for one file. Lock rules: (a) the workspace write lock is taken first, then the OS write lock, never the reverse;
    // (b) the OS lock is a FileShare.None FileStream and NOT re-entrant, so it is taken only at this entry point and in
    // FlushPendingFoldsAsync, never inside ApplyInMemoryDocumentUpdatesAsync and never from a region already holding it;
    // (c) it is never held across compile validation or a full MSBuild reload. Never throws on IO errors.
    public async Task SyncFileFromDiskIfStaleAsync(FilePathWrapper path, CancellationToken ct)
    {
        if (kernel.Solution is null)
        {
            return;
        }

        try
        {
            var scope = await kernel.EnterWriteAsync(ct);
            try
            {
                var solution = kernel.Solution;
                if (solution is null)
                {
                    return;
                }

                var tracked = LinkedDocuments.FindTextDocument(solution, path);
                if (tracked is null)
                {
                    return;
                }

                var diskText = await kernel.FileSystem.ReadAllTextIfExistsAsync(path, ct);
                if (diskText is null)
                {
                    return;
                }

                var memoryText = (await tracked.GetTextAsync(ct)).ToString();
                if (string.Equals(memoryText, diskText, StringComparison.Ordinal))
                {
                    return;
                }

                var acquired = await AcquireFoldOnReadLockAsync(scope, ct);
                if (acquired is { Acquired: false })
                {
                    return;
                }

                try
                {
                    var needsReload = await ApplyInMemoryDocumentUpdatesAsync(scope, new List<string> { (string)path }, CancellationToken.None);
                    if (needsReload)
                    {
                        // The debounce path owns reloads; the path stays queued.
                        return;
                    }

                    kernel.BumpVersion(scope);
                }
                finally
                {
                    await scope.ReleaseOsLockAsync();
                }

                pendingFolds.Remove([path]);
            }
            finally
            {
                await scope.DisposeAsync();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Read path: a vanished or unreadable file must not fail the read; nothing is folded.
        }
    }

    // Folds every queued external change in one pass, with the same lock rules (a)-(c) as SyncFileFromDiskIfStaleAsync.
    // A full reload, a watcher overflow, a busy lock or a missing solution leaves everything queued for the debounce handler.
    // Never throws on IO errors.
    public async Task FlushPendingFoldsAsync(CancellationToken ct)
    {
        if (pendingFolds.IsEmpty)
        {
            return;
        }

        try
        {
            var scope = await kernel.EnterWriteAsync(ct);
            try
            {
                var snapshot = pendingFolds.Snapshot();
                var snapshotPaths = snapshot.Select(p => p.Absolute).ToList();
                if (kernel.Solution is null || isWatcherOverflowed() || ReloadTriggerClassifier.RequiresFullReload(snapshotPaths))
                {
                    return;
                }

                var acquired = await AcquireFoldOnReadLockAsync(scope, ct);
                if (acquired is { Acquired: false })
                {
                    return;
                }

                try
                {
                    pendingFolds.Remove(snapshot);

                    bool needsReload;
                    try
                    {
                        needsReload = await ApplyInMemoryDocumentUpdatesAsync(scope, snapshotPaths, CancellationToken.None);
                    }
                    catch
                    {
                        // Put the paths back so the debounce handler still folds them.
                        pendingFolds.Requeue(snapshot);

                        throw;
                    }

                    if (needsReload)
                    {
                        pendingFolds.Requeue(snapshot);

                        return;
                    }

                    kernel.BumpVersion(scope);
                }
                finally
                {
                    await scope.ReleaseOsLockAsync();
                }
            }
            finally
            {
                await scope.DisposeAsync();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Read path: nothing is folded; the changes stay queued for the debounce handler.
        }
    }

    /// <summary>
    /// Removes a document's in-memory tracking from CurrentSolution after its underlying file
    /// has been deleted from disk directly (e.g. as the old half of a file rename). Without this,
    /// the deleted file's Document stays tracked -> and if a new Document was added at a different
    /// path with the same type declaration (as SyncTypeAndFilename does), the two coexist as a
    /// duplicate type in the compilation, corrupting symbol resolution for everything downstream.
    /// No-op if the path isn't currently tracked.
    /// </summary>
    public async Task RemoveDocumentByPathAsync(FilePathWrapper filePath, CancellationToken cancellationToken = default)
    {
        var scope = await kernel.EnterWriteAsync(cancellationToken);
        try
        {
            if (kernel.Solution != null)
            {
                kernel.Publish(scope, LinkedDocuments.Remove(kernel.Solution, filePath).Solution);
            }
        }
        finally
        {
            await scope.DisposeAsync();
        }
    }

    /// <summary>Acquires the cross-process write lock for the FoldOnRead paths. Null: no lock root (test solutions); not Acquired: busy; else Lease.</summary>
    private async Task<WriteLockAcquireResult?> AcquireFoldOnReadLockAsync(WorkspaceWriteScope scope, CancellationToken ct)
    {
        var lockRoot = kernel.WriteLockRoot();
        if (lockRoot is null)
        {
            return null;
        }

        var ctx = OperationContext.Current;
        var holder = new WriteLockHolder(ctx?.SessionId, ctx?.AgentId, ctx?.OperationName ?? "FoldOnRead", ctx?.Reason, DateTime.UtcNow);
        return await scope.AcquireOsLockAsync(holder, kernel.WriteLockOptions.FoldOnReadWait, ct);
    }

    // A document whose text was just folded into CurrentSolution from disk (WithDocumentText/AddDocument)
    // now holds constant, recoverable text that is exactly `content`. Record that content's hash as its
    // baseline, using the same hash/key convention as RecordLoadedFileHashes and the successful-write
    // updates: otherwise the document would be baseline-less, and a later real external edit could be
    // missed by the hash gate while the workspace still serves the folded (stale) text.
    private void RecordFoldedDocumentBaseline(string filePath, string content)
        => fileBaseline.RecordHash(new FilePathWrapper(filePath), WorkspaceFileContent.ComputeContentHash(content));

    // The non-.cs half of ApplyInMemoryDocumentUpdatesAsync: only a path some project lists as AdditionalFiles or analyzer config does anything.
    private async Task FoldNonSourceItemAsync(WorkspaceWriteScope scope, string filePath, CancellationToken cancellationToken)
    {
        if (LinkedDocuments.FindTextDocument(kernel.Solution!, filePath) is null or Document)
        {
            return;
        }

        string? content = null;
        if (kernel.FileSystem.FileExists(filePath))
        {
            try
            {
                content = await kernel.FileSystem.ReadAllTextAsync(filePath, cancellationToken);
            }
            catch (Exception ex)
            {
                loadTracker.RecordUnfoldedFile(filePath, ex);
                return;
            }
        }

        loadTracker.NoteFileFolded(filePath);
        var updated = LinkedDocuments.WithNonSourceText(kernel.Solution!, filePath, content is null ? null : SourceText.From(content, Encoding.UTF8));
        kernel.Publish(scope, updated.Solution);
        if (content is null)
        {
            fileBaseline.RemoveHash(new FilePathWrapper(filePath));
        }
        else
        {
            RecordFoldedDocumentBaseline(filePath, content);
        }
    }

    // Fast in-memory path -> O(files), no MSBuild, no I/O beyond reading .cs file content.
    // Returns true when a structural file (.csproj / .sln / .props / .targets) was among the affected files and a
    // full MSBuild reload is needed; the caller fires that reload after releasing the lock.
    // A .cs file that cannot be read is skipped and recorded (WorkspaceLoadTracker.RecordUnfoldedFile), so HasUnfoldedFiles and ReloadFailure report it.
    // Guards only on CurrentSolution == null so it also works in SetTestSolution test scenarios.
    internal async Task<bool> ApplyInMemoryDocumentUpdatesAsync(WorkspaceWriteScope scope, List<string> affectedFiles, CancellationToken cancellationToken)
    {
        if (kernel.Solution == null)
        {
            return false;
        }

        bool needsFullReload = false;

        foreach (var filePath in affectedFiles)
        {
            var ext = Path.GetExtension(filePath).ToLowerInvariant();

            if (WorkspaceStaleText.IsStructuralTarget(filePath))
            {
                needsFullReload = true;
                continue;
            }

            if (ext != ".cs")
            {
                // AdditionalFiles and .editorconfig items hold text too; left stale, the next write to one is refused FoldPending.
                await FoldNonSourceItemAsync(scope, filePath, cancellationToken);
                continue;
            }

            if (!kernel.FileSystem.FileExists(filePath))
            {
                loadTracker.NoteFileFolded(filePath);
                // File is gone (e.g. the old half of a rename) -> drop its tracked Document so
                // the type it declared doesn't keep existing twice in the compilation.
                kernel.Publish(scope, LinkedDocuments.Remove(kernel.Solution, filePath).Solution);
                // Drop the baseline too: a re-create with identical content would otherwise hash-match and be dropped.
                fileBaseline.RemoveHash(new FilePathWrapper(filePath));
                continue;
            }

            string content;
            try
            {
                content = await kernel.FileSystem.ReadAllTextAsync(filePath, cancellationToken);
            }
            catch (Exception ex)
            {
                if (logger.IsEnabled(LogLevel.Warning))
                {
                    logger.LogWarning("Could not read {FilePathWrapper} for in-memory update: {Message}", filePath, ex.Message);
                }
                loadTracker.RecordUnfoldedFile(filePath, ex);
                continue;
            }

            loadTracker.NoteFileFolded(filePath);

            var sourceText = SourceText.From(content, Encoding.UTF8);

            var updated = LinkedDocuments.WithText(kernel.Solution, filePath, sourceText);

            if (updated.ProjectIds.Count > 0)
            {
                kernel.Publish(scope, updated.Solution);
                RecordFoldedDocumentBaseline(filePath, content);
            }
            else
            {
                // NOTE: a new file in a multi-targeted project is folded into the first target only; the others miss it until reload.
                var project = SolutionProjectLocator.FindContainingProject(kernel.Solution, filePath);
                if (project != null)
                {
                    var docId = DocumentId.CreateNewId(project.Id);
                    var fileName = Path.GetFileName(filePath);
                    kernel.Publish(scope, kernel.Solution.AddDocument(docId, fileName, sourceText, filePath: filePath));
                    RecordFoldedDocumentBaseline(filePath, content);
                }
                else
                {
                    if (logger.IsEnabled(LogLevel.Warning))
                    {
                        logger.LogWarning("New .cs file {FilePathWrapper} does not belong to any project in the solution; skipping in-memory update.", filePath);
                    }
                }
            }
        }

        kernel.MarkLoadedAt(scope, DateTime.UtcNow);

        // Prune expired expected-write entries to prevent the FileSystemWatcher from
        // treating stale entries as live and re-arming the debounce timer.
        fileBaseline.PruneExpired();

        return needsFullReload;
    }
}
