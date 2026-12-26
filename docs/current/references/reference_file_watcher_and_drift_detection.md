# Reference: file watcher, external-drift flagging and per-file write protection

**Status:** CURRENT 2026-12-21 (state ownership, watch patterns, handler order, drift list and fold-refusal passages re-verified after PWM P4, commits `9e79f22e6..e7ed71a3e`; the rename, BOM, delete-fold, debounce-drain and lock-release passages re-verified against `68648939e`; the rest as of 2026-11-09). Verified against `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs`, `Engines.Core.Workspace/CrossProcessWriteLock.cs`, the helpers `DriftList`, `PendingFoldQueue`, `WorkspaceLoadTracker`, `FileBaseline`, `PathKeys` and `ObservedHashLedger` beside them, `Common/NotFound/NotFoundEvidence.cs` and the `Tools.Basic` read tools after plan_stale_read_guard_followups steps 1-9h (anchor and engine tools opted in, outline/InspectSymbol recording, create-on-write, `FoldPending` guard, drift halt removed, cross-process write lock, debounce fold under the lock, fold-on-read, zero-hit Search hint). Sections 3-9 describe the model AS IMPLEMENTED; sections 7-9 are new (lock, fold-on-read, zero-hit hint). Symbols cited by name because line numbers shift.

## Purpose
How the server notices that a source file changed outside its own write path, what protects a write
from overwriting such a change (per-file guards plus a cross-process write lock), how the read tools
catch up with disk before answering, and what `ExternalFileDrift` still does. Consult it before touching the
watcher, the drift flagging, the write guards, the write lock, the read-tool fold or `ExternalFileDrift`, or when a `StaleRead` /
`FoldPending` / `WriteLockBusy` / "files changed externally" report looks wrong. History: until 2026-11-09 a drift hit on
a write target latched the whole session (`SessionHalted`); that latch is gone (section 4).

## How it works
All symbols below are in `PersistentWorkspaceManager` (PWM) unless another file is named. PWM is in the project
`RoslynSentinel.Engines.Core.Workspace`, as are the state helpers it holds (the fields named in the table are PWM's):

| Helper (PWM field) | Owns | Main members |
| --- | --- | --- |
| `FileBaseline` (`_fileBaseline`) | the content-hash baseline and the BOM-presence map (two maps behind one API), and the expected-write registry | `RecordHash`, `RecordBom`, `RemoveHash`, `TryGetHash`, `TryGetBom`, `Clear`; `ExpectWrite`, `TryGetFreshExpectedWrite`, `PruneExpired` (`EchoWindow` = 5 s, an injected `TimeProvider`) |
| `DriftList` (`_driftList`) | the drift visibility list (what `ExternalFileDrift` shows) | `Add`, `Snapshot`, `Clear`, `Remove` (lock-guarded set) |
| `PendingFoldQueue` (`_pendingFolds`) | the paths waiting for a fold from disk | `Enqueue`, `Contains`, `IsEmpty`, `Snapshot` (non-removing), `Remove`, `Requeue` |
| `WorkspaceLoadTracker` (`_loadTracker`) | load state, the reload-failure record, the unfolded-file set, the fold-refused set and the folded-at timestamps | `RecordReloadFailure`, `ClearReloadFailure`, `RecordUnfoldedFile`, `NoteFileFolded`, `MarkFoldRefused`, `IsFoldRefused`, `TryGetFoldedAt` |
| `ObservedHashLedger` (`_observedLedger`) | per-agent observed content (section 5a; moved out of PWM in P2) | `RecordObserved`, `TryGetObservedHash`, `RefreshObservedForWriter`, `RemoveObservedForAllAgents` |
| `PathKeys` | the one I/O-free route from a path string to the key every helper uses | `PathKeys.Of(string)` |
| `DocumentFolder` (`_folder`) | fold-on-read (section 8), the flush of the `PendingFoldQueue` and the in-memory document updates; reads the watcher overflow through `() => _fileWatcher.HasPendingOverflow` | `SyncFileFromDiskIfStaleAsync`, `FlushPendingFoldsAsync`, `RemoveDocumentByPathAsync`, `ApplyInMemoryDocumentUpdatesAsync`, `RecordFoldedDocumentBaseline` (the PWM members of the same names forward to it) |

Every helper is keyed by `FilePathWrapper` (canonical backslash separators, case-insensitive), so `/` and `\` spellings of one
path are the same entry in the baseline, the drift list and the fold sets. Public PWM members still take and return strings;
`GetExternalFileChanges()` returns canonical backslash paths. The helpers are internally thread-safe (the watcher and
`RegisterOwnWrites` run outside the workspace write lock). Test seams stay on PWM and forward; reflection-free access to the
helpers is through `FileBaselineForTest` and `LoadTrackerForTest`. The watcher mechanism is not a PWM field set any more: PWM holds one
`DebouncedFileWatcher` (`_fileWatcher`, section 1). The debounce handler, the background reload and the retry state (`_debounceRetryCount`,
`_foldFailureReloadQueued`) live in `ReloadCoordinator`; the explicit load and `_workspaceLoadErrors` live in `SolutionLoader`, the swap and the watched roots in `WorkspaceOpenAndSwap`
(plan `plan_pwm_p6_loader_and_reload_coordinator.md`). `_failedChangesCache` (the retry cache for failed writes) lives in `WriteChokepoint` since P7.

**1. Watchers (`DebouncedFileWatcher`)**
`DebouncedFileWatcher` (`Engines.Core.Workspace/DebouncedFileWatcher.cs`, with `DebouncedFileWatcherOptions.cs` and
`WatchedFileEvent.cs`) is a reusable helper that owns the `FileSystemWatcher` set (one per root), the pure filters, rename
old-path emission, the latched fault state and the trailing-edge timer. It takes no workspace lock. PWM builds it in its
constructor from `WatcherPathFilters.CreateDefaultOptions()` (500 ms debounce) with two callbacks:
- `accept` (`Func<WatchedFileEvent, bool>`, PWM's `AcceptWatcherEvent`, runs on the watcher thread): true arms the debounce.
  The stateful gates (own-echo, enqueue, drift) live here, not in the helper.
- `onDebounceElapsed` (`Func<Task>`, PWM's `OnDebounceElapsedAsync`, runs on a pool thread, no payload): the batch stays in
  `PendingFoldQueue`, which the read-path folds share. An exception escaping it is logged at Error by the helper.
- Roots are set by `WorkspaceOpenAndSwap.WatchSolutionRoots` after every swap: the solution directory plus one recursive
  root per project directory outside it (`WatcherPathFilters.ComputeOutOfTreeRoots`, nested ones deduped). The explicit load
  re-creates all watchers (`ClearRoots`); a reload only adds the new roots and removes the dropped ones (`RemoveRootsExcept`),
  so unchanged roots have no missed-event window.
- Every watcher uses `Filters` built from `WatcherPathFilters.WatchedFilePatterns` (`*.cs`, `*.csproj`, `*.sln`, `*.slnx`, `*.props`, `*.targets`) and
  `InternalBufferSize = 64 KB`. `NotifyFilter` is `LastWrite | FileName | DirectoryName`.
- A `FileSystemWatcher` cannot exclude subfolders, and on Windows the name filter is applied in managed
  code after the kernel buffer is filled, so a narrower `Filters` list does not shrink buffer pressure.
  The buffer size and cheap early rejection in the handler are what keep overflow down.
- Fault latch: a watcher error (the helper's error handler) sets BOTH fault bits (overflowed and errored), arms the timer and
  adds no drift entries; the debounce then takes the full-reload path. PWM reads them with `TakeFaults()` (atomic
  read-and-clear), puts bits back with `RestoreFaults(WatcherFaults)` (OR-in) and peeks with `HasPendingOverflow` (the fold-on-read
  guard, section 8). Nothing reads the bits for status or health.
- Non-overflow restart: on an error that is not `InternalBufferOverflowException`, the helper disposes and re-creates that
  root's watcher once per error event (under its private root-map lock, only if the map still holds the watcher that raised the
  error); a failed re-create logs at Error and leaves that root down until the next `LoadSolution`. `WatcherRestarts` counts
  the re-creations (tests). The root-map lock guards only the map, is never held across a callback and is outside the lock order.
- A rename across roots (main root to an out-of-tree root) needs no code: the two watchers report it as Deleted on one and
  Created on the other, and both paths are queued.
- `Dispose` is non-blocking and disposes the timer and the watchers before the workspace; events and `Arm` calls after it are ignored.

**2. Event path (helper gates, then PWM `AcceptWatcherEvent`; order matters)**
1. Extension gate (`WatcherPathFilters.IsWatchedExtension`, the same list as the watch patterns): `.cs`, `.csproj`, `.sln`, `.slnx`, `.props`, `.targets`. Helper.
2. `IsIgnoredWatcherPath`: any DIRECTORY segment equal (case-insensitive) to an entry of
   `IgnoredWatcherDirectoryNames` (`bin`, `obj`, `.git`, `.vs`, `node_modules`, `Worktree`) returns
   immediately. It runs before any file I/O on purpose: slow callbacks delay draining the watcher buffer
   and cause overflow. A file merely NAMED like an ignored folder (`obj.cs`) is not ignored.
   Steps 3 and 4 are `FileBaseline.IsOwnWriteEcho`, called from PWM's `AcceptWatcherEvent` (true = our own echo, ignore).
3. Content-hash gate (Changed/Created only): if `FileBaseline` has a hash baseline for the path (`TryGetHash`) and the
   on-disk SHA-256 matches it, the event is our own echo or a no-op and is dropped. A path locked by
   `FilePathLock` or an `IOException` is treated as our own write in progress. The hash covers text only, so
   the gate is BOM-blind: a BOM-only external change is dropped and never reported as drift, by design. The
   write chokepoint compensates: before writing, it re-reads each existing target's BOM from disk
   (`FileBaseline.RecordBom`), so the write keeps the BOM found on disk instead of flipping it. A fold that
   removes a document (delete or rename) also drops its hash entry (`RemoveHash`; the BOM entry stays), so a later external
   re-create with identical content is not mistaken for an echo.
   - No-baseline branch (Changed only, when `FileBaseline` has NO hash for the path): `IsTrackedDocumentUnchangedOnDisk` returns true
     when the path is a `CurrentSolution` document whose already-materialized text equals the file on disk; the event is a
     timestamp-only touch and is dropped. No baseline is recorded there (a first event cannot tell a real edit from a touch).
     Created, Deleted, Renamed and non-document files fall through.
4. Expected-write gate (`FileBaseline.TryGetFreshExpectedWrite`; the registry the chokepoint fills with `ExpectWrite` before it
   writes): an entry written by the chokepoint within the last `EchoWindow` (5 s) whose content still
   matches disk suppresses the event; a tracked delete (an empty-content entry) that is still gone is suppressed. Renamed and
   other Deleted events fall through as real drift. Before step 1, a rename also queues its OLD path (the helper emits it as a
   `WatchedFileEventKind.RenamedFrom` event that `AcceptWatcherEvent` queues without the echo gates)
   (into `PendingFoldQueue` and `DriftList`, when the old extension is watched and the path is not ignored,
   also when the new name is unwatched, as in `Foo.cs` -> `Foo.txt`): the fold then drops the old document and its
   hash baseline, or refolds it if a safe-save re-created the file before the debounce.
5. Otherwise the path (as `PathKeys.Of(path)`) is added to the `PendingFoldQueue` and the `DriftList` and `AcceptWatcherEvent`
   returns true, so the helper re-arms its 500 ms trailing-edge timer.

**3. Debounce `OnDebounceElapsedAsync`**
Takes the workspace write lock (a `WorkspaceWriteScope` from `WorkspaceKernel.EnterWriteAsync`), snapshots the `PendingFoldQueue` (`Snapshot`) and removes only those keys (`Remove`) (an entry queued
meanwhile stays queued; its event has re-armed the timer; pinned by
`WorkspaceWatcherFoldTests.DebounceHandler_PathQueuedAfterSnapshot_StaysQueued`). A change set for which `RequiresFullReload` is true (a
`.sln`/`.slnx`, a `.csproj`, or a build config file such as `.props`/`.targets`) or a watcher overflow ->
full reload into a fresh workspace, swapped in only on success. The full reload takes NO OS write lock, on purpose: it
reads many files for seconds and must not hold other processes' writers off (rule c, section 7). (An older
version of this section said a `.csproj` change was a project reload; it is a full reload.)
Otherwise (changed `.cs` only): take the cross-process write lock (section 7) with the debounce wait
(2 s) BEFORE reading disk, then `ApplyInMemoryDocumentUpdatesAsync` folds disk text into `CurrentSolution`
and, via `RecordFoldedDocumentBaseline`, refreshes that file's `FileBaseline` hash to the folded text;
the lock is released right after the fold, before the needs-reload handling, and the workspace version
increments. The fault bits are taken with `TakeFaults()` at the start. Lock busy: the changes are put back with `PendingFoldQueue.Requeue` (and a pending watcher-error bit
restored with `RestoreFaults`), the timer is re-armed with `Arm(DebounceRetryDelayMs)` (3000 ms, not the 500 ms debounce), and the handler
returns without reading disk, without latching and without recording a reload failure. `_debounceRetryCount` is
not touched on that path, so busy retries are not capped (a `// NOTE` at the acquire marks the up-to-2-s wait
inside the write scope). A manager with no lock root (section 7) skips the lock and folds as before. The handler
does NOT touch the `DriftList`.

*Open, swap and ordering (explicit load, debounce full reload, post-write background reload)*
- `BeginOpen` takes an `OpenTicket` before the MSBuild open: a sequence number and, for the files already known, the content hash
  and BOM they had before the open read them. `TrySwapInLocked` records those as the baseline (not the content at swap time), so
  a file edited during the open still differs from its baseline. The explicit load replaces the whole baseline; a reload overlays
  it, leaves an entry that a write or fold updated during the open, and keeps existing entries of files it did not capture.
  A reload does not clear the drift list or the pending-fold queue.
- A result is discarded (workspace disposed, nothing recorded, no failure) when a newer open already swapped, or when another
  solution has been loaded since. So back-to-back background reloads cannot install the older one, and a reload of solution A
  cannot overwrite a `LoadSolution` of B.
- When the NEWER open failed and an older one succeeds, the older result is swapped in (newest that works) but the recorded
  failure stays, the load is not marked successful and the project and solution file baselines are not overwritten.

**4. The drift list (and the retired latch)**
- The `DriftList` (`_driftList`) is filled by step 5 of the handler and read only for visibility: `ExternalFileDrift`
  (`List`, `Status`, through `GetExternalFileChanges()`) and the hint text in `DriftMessages` (`Services.Basic/WorkspaceManagement/DriftMessages.cs`; `DriftHint` is in `Engines.Core/WorkspaceManagement/DriftHint.cs`). The write chokepoint does not consult it. Until
  2026-11-09 a write or delete target found in it set a session-halt latch and threw `SessionHaltedException`,
  which refused every later write by every agent in the session; that block is deleted, and the latch field
  (`_sessionHalted`) no longer exists in PWM. Drift on a file an agent read or edited is caught per
  agent by `StaleRead` (section 5); drift on a file the writer never touched is written without a refusal.
- `GetExternalFileChanges()` returns `DriftList.Snapshot()`: canonical backslash separators (`PathKeys.Of`), de-duplicated.
  `ClearExternalFileChanges()` clears the list; `ClearExternalFileChanges(paths)` removes only the named entries, matched by
  canonical key (case-insensitive, `/` and `\` the same path), with no drain-and-re-add window, so a concurrent reader does not
  miss a kept entry.
- The session halt that remains is the unrecoverable breaker (`IUnrecoverableBreaker`): a throw at
  the top of the chokepoint (`throw new SessionHaltedException(unrecoverableHalt)`), no reset, pinned by
  `UnrecoverableBreakerTests`. `ExternalFileDrift(Status)` reports only the tracked files; the breaker is visible through
  the response halt stamp.
- `RegisterOwnWrites(paths)` (caller: `ProjectSetupEngine.CreateProjectAsync`, for files the `CreateProject` child process wrote)
  stays a PWM orchestration of two helpers: it records each existing file's hash (and, for `.cs`, BOM) in `FileBaseline`, then removes
  the paths from the `DriftList`; the pending-fold queue is left alone. A debounced reload is not guaranteed to follow (a new
  project stayed out of the loaded solution for 20 s), so `ProjectManagementService.CreateProject` reloads the solution itself
  (`LoadSolutionAsync`, which also clears the drift list) and states a failed reload on the result.
- `LoadSolutionAsync` (forced reload) clears the drift list and replaces the `FileBaseline` hashes (in `TrySwapInLocked`,
  `explicitLoad: true`), so a reload empties the list. The two automatic reloads keep it.
- `GetContentExternalFileChangesAsync` (in-memory vs disk comparison) feeds only the post-call log line
  in `OutcomeStages.CreateDriftFilter` (`Server.Advanced/Response/OutcomeStages.cs`).

**5. Per-file write protection (non-latching)**
Two checks inside `ApplyProposedChangesAsync`, in this order, after the cross-process write lock (section 7) and
pre-image capture and before the EOL pre-pass: the stale-read check, then the `FoldPending` guard. Both refuse
the WHOLE batch before anything is written or deleted and never latch. (Write path in full, as built: workspace write lock (`WorkspaceWriteScope`) ->
`RefuseIfConcurrentEdit` -> `RefuseIfForeignWriteBreaksBuildAsync` -> OS write lock -> pre-image capture -> these two
checks -> EOL pre-pass -> deletes and writes -> rollback decision -> create-on-write -> in-memory resync -> release the OS
lock, then the in-process lock (scope disposal). Compile validation runs before the write lock is taken, so it is outside both locks.)

*5a. Observed-content ledger (what an agent has seen)*
- `ObservedHashLedger` (PWM field `_observedLedger`; its `_observedHashes` map moved out of PWM in P2) holds, per `(agent key, path)`, the `ContentFingerprint.Compute` hash of the whole
  file text this server last returned to that agent. Agent key = `ToolCallContext.Current?.AgentId ?? ""`.
  Interface: `Common/OperationLedger/IObservedContentLedger.cs` (`RecordObserved`), composed into `IWorkspaceManager`.
- Recorded by `ReadFile` (every content branch, partial reads count as the whole file),
  `GetMethodSource`, Search text mode (documents among the returned hits only), `GetFileOutline`
  (whole-file text of the document, success path only) and `InspectSymbol(aspect: info)`, which records the
  DECLARING file (`SymbolHoverInfo.DefinedInFile`, through `RecordWholeFileObservedAsync`), not the file
  holding the snippet; a metadata symbol has no source file and records nothing, and a failed lookup records
  nothing. NOT recorded: `ListAll`, `InspectSymbol(aspect: blastRadius)` (its `ImpactReport` carries no
  declaring file), engine reads, Git output.
- Recording is wider than the content shown: an outline or one symbol's metadata marks the whole file
  observed, so a write after an outline passes the check even if the body changed between outline and write
  (same class as the accepted partial-read hole).
- A write creates the writer's entry (below), so an agent that has only written a file is also protected.

*5b. Stale-read check: who opts in*
The check runs only when the caller passes a `StaleReadPolicy` other than `None`, and never for
`exactRestore`. For each target with an entry under the writer's key, the entry must match both the disk
pre-image and the in-memory document text, or the batch is refused with `ToolErrorCode.StaleRead`
(`staleFiles` maps each file to "changed on disk since you last read it" or "changed in the workspace since
you last read it"). A target with no entry is allowed.

| Policy | Who passes it | Unobserved existing target |
| --- | --- | --- |
| `RefuseIfObservedStale` (anchor and whole-file tools) | `WriteFile` (ReplaceFile), `DeleteFile`, `ApplyDiff` (files format and diff format), `ApplyUnifiedDiff`, `ReplaceSnippet`, `ReplaceSnippetBatch` | allowed, plus a `WriteChokepoint` Info finding "changed without this agent having read them first" |
| `RefuseIfObservedStaleQuiet` (engine and batch tools) | `ValidateAndApplyHelper.ValidateAndApplyAsync` DEFAULT (so `Member`, `RenameSymbol`, `MoveMember`, `ModifyModifier`, `ChangeSignature`, `ExtractMethod`, `SemanticFindReplace` and every other tool that writes through the helper, with no edit at the tool); direct callers `AsyncifyTools` (18 sites), `AsyncBatchEngine` (11), `CommentingTools` (2), `MsToolAugmentEngine` (2: sort-usings and format), `DeleteUnusedSymbol` (1) | allowed, NO finding (engine tools edit many files; the finding would be noise) |
| `None` (exempt) | `UndoChange` (`exactRestore: true`), `CreateFile` (a new file has nothing observed); `RetryFailedChangesAsync` (a cache replay inside `Common`, default policy) | not checked |

- The helper's default deviates on purpose from the chokepoint's default-`None` pattern (a code comment says
  so). A `dryRun` returns before the chokepoint and is never stale-checked.
- Ratchet: `StaleReadPolicyRatchetTests` (`Tests.Ratchets`) is a syntax scan of the production projects outside
  `Common`: every `ApplyProposedChangesAsync(` invocation must name a `staleReadPolicy:` argument or be
  allowlisted as `<file>::<member>` with a reason (today only `WorkspaceFileEditService::UndoChange` and
  `::CreateFile`); a second test fails when an allowlist key no longer matches, so the list only shrinks. It
  checks that the argument is PRESENT, not which value it carries, and it does not see the helper's default.
- Mapping to the tool result: the chokepoint throws an `IWriteFailure` exception for every failed write
  (`Common/EditApplication/WriteFailureExceptions.cs`; message from `WriteRefusal`, labelled with the operation). A refusal keeps its own code; no refusal code means a failed disk write or
  delete, `ToolErrorCode.WriteFailed`, which names the file and the operating system's reason and lists per-file state
  (`WriteFailureFile`) in `StructuredDetail`. `WriteLockBusy` becomes
  `<tool>: WriteLockBusy: another session (...) is writing; retry in a moment` (section 7). The
  `StaleRead`/`FoldPending` message names at most 10 files then "and N more" (full list in `StructuredDetail`), tolerates an empty
  `FailedFiles`, and for `StaleRead` says to re-read with `ReadFile` and, if refused again, to wait a moment.
  The write tools and `ValidateAndApplyService` (so every engine tool) let it through. `AsyncifyService`,
  `AsyncBatchEngine` and `CommentingService` catch it per item and carry the refusal in their summary or per-item text (the chokepoint `Summary` begins `StaleRead:`,
  `FoldPending:` or `WriteLockBusy:`), and `MsToolAugmentEngine` sort-usings reports it in `UsingsCleanupResult.Error`.
  A `// TODO per-file attribution` in `WriteRefusal.StaleReadError` is the hook where
  `proposal_cross_session_write_journal.md` will name the writer that changed each file. The holder sidecar of
  section 7 names the CURRENT lock holder only (for `WriteLockBusy`); it is not a record of who changed a file.

*5c. Entry maintenance*
- Inside the write loop a successful write only UPDATES an existing entry (update-only
  `RefreshObservedForWriter`). After the rollback decision, a batch that is still successful CREATES the
  writer's entry for every file it actually wrote (`createIfMissing: true`; no-op writes are skipped). So a
  rolled-back batch creates nothing, and the rollback restore itself is update-only (it must not claim the
  agent saw the restored pre-image). This reversed the closed plan's "a write only refreshes an existing entry".
- A delete creates no entry and removes the path under EVERY agent key; so does a rolled-back new file.
  Entries survive reloads (content comparison makes stale entries harmless).

*5d. `FoldPending` guard (in-memory text lags disk)*
- Runs for every policy including `None`, for deletes too, except `exactRestore`, in `RefuseIfFoldPendingAsync`
  right after the stale check, so `StaleRead` wins for an agent that is really stale. It compares each
  target's disk pre-image with its in-memory document text (`FoldComparison.Compare`). A target with no
  document (a new file) or no disk pre-image is not checked.
- Ladder: (1) exact text equal -> proceed. (2) Equal after stripping a BOM, normalizing EOLs and trimming
  trailing whitespace per line (`Converged`) -> proceed with a `WriteChokepoint` Info finding. (3) Otherwise
  (`Mismatch`): if the path was not already refused since its last fold, fold the refused files from disk
  INLINE (`ApplyInMemoryDocumentUpdatesAsync` under the write scope and the OS write lock the chokepoint already holds
  (the fold never takes the OS lock itself, rule b of section 7), then bump `_workspaceVersion`) and refuse the whole batch with `ToolErrorCode.FoldPending` ("`<file>` is
  changing on disk; retry in a moment"); the retry then sees the fresh text. Not Roslyn syntax equivalence
  (`IsEquivalentTo`): it ignores comments, so an external comment edit would count as equal and be
  overwritten.
- Refuse once per fold: the `WorkspaceLoadTracker` fold-refused set (`MarkFoldRefused`, `IsFoldRefused`) marks a path only if it STILL mismatches after the inline fold;
  `NoteFileFolded` clears the mark (and `ClearReloadFailure` clears all). A marked path that mismatches again
  does not refuse a second time: the write proceeds against the in-memory text and the result carries a
  Warning finding "still differs from disk after a fold" whose recovery text is `WorkspaceStaleText.Recovery`
  (`LoadSolution(forceReload: true)`; the sentence is reused from the stale-workspace refusal, so its
  ".csproj/.sln" wording is a little off for this case). That persisting-mismatch Warning path is tested by
  `FoldPendingGuardTests.PersistingMismatchAfterFold_ProceedsWithWarningFindingNamingForceReload`.
- Inline fold instead of enqueue plus timer because a `SetTestSolution` manager's debounce handler returns
  early (an enqueue would never complete there) and refuse-once timing would depend on the timer.

**6. `ExternalFileDrift`** (tool in `Tools.Basic/AdminTools.cs`; logic in `RoslynSentinel.Services.Basic/FileEdits/ExternalFileDriftService.cs`)
`Status` (the tracked files from `GetExternalFileChanges()`), `List` (the same tracked
paths) and `Acknowledge` (plus the scoped-operation ledger operations, which are not drift). `Acknowledge` only removes entries from the visibility list: `ConfirmAll` drains it,
`ConfirmWithListedFiles` removes the named entries and leaves the rest listed. It does not change whether a
write is allowed, and it is never needed to resume writing. `DriftMessages` and the tool description say so.
The only way to make a refused file writable is to re-read it (`StaleRead`) or retry after the fold
(`FoldPending`).

**7. Cross-process write lock** (`CrossProcessWriteLock`, `Engines.Core.Workspace/CrossProcessWriteLock.cs`)
Purpose: two server processes on the same solution root must not interleave writes, and a process must not
read disk mid-write by another server process (the write truncates, then writes). It serializes RoslynSentinel
processes only; an editor, `git` or a shell does not take it.
- Mechanism: `<solution root>/.roslynsentinel/write.lock` opened `FileMode.OpenOrCreate`, `FileAccess.ReadWrite`,
  `FileShare.None`. A contended open throws `IOException`, so `AcquireAsync` polls every 50 ms until its wait
  elapses (`ct` cancels). The OS drops the handle if the process dies. `.roslynsentinel/` is not watched (the lock
  file and sidecar have non-watched extensions).
- Holder metadata is a SIDECAR, `write.lock.holder.json` (`WriteLockHolder(SessionId, AgentId, ToolName, Reason,
  SinceUtc)` as JSON), because a waiter cannot read the exclusive holder's lock file. Written best-effort right after
  acquire; on release the sidecar is deleted first, then the stream disposed (so a waiter that acquires next never
  has its fresh sidecar deleted). A waiter reads it best-effort; missing or unparsable reads as "holder unknown".
  A crash leaves a stale sidecar; it is only seen in the short window between a new holder's acquire and its
  sidecar write, so a busy message can briefly name the previous holder.
- Root: `WriteLockRoot()` = the test seam `SetTestSolutionRoot` if set, else `GetSolutionRoot()`. Null root = NO OS
  lock, the in-process write lock (`WorkspaceKernel` semaphore) only. That is what a `SetTestSolution` manager (no on-disk solution path) gets, and a
  test that wants the lock sets a temp root (never the repo root).
- Three acquisition points; waits come from `CrossProcessWriteLockOptions` (defaults only; `// TODO wire startup arg per
  the LlmOptions pattern`):

| Entry point | Wait | On busy |
| --- | --- | --- |
| Write chokepoint (`ApplyProposedChangesAsync`) | 10 s | Refuse the batch: `WriteRejectedException` with `ErrorCode` `WriteLockBusy`, every target in `Failure.FailedFiles`, summary `WriteLockBusy: another session (<agent>, <tool>, since HH:mm:ss UTC) is writing; retry in a moment`. Nothing written, non-latching |
| Debounce fold (`OnDebounceElapsedAsync`) | 2 s | Re-queue the changes, re-arm the timer at 3 s, no disk read (section 3) |
| Fold-on-read (`SyncFileFromDiskIfStaleAsync`, `FlushPendingFoldsAsync`) | 1 s | Fail open: fold nothing, the read proceeds on in-memory text (section 8) |

- Chokepoint placement: taken (`WorkspaceWriteScope.AcquireOsLockAsync`) after the write scope is entered, `RefuseIfConcurrentEdit` and `RefuseIfForeignWriteBreaksBuildAsync`, before
  pre-image capture, so the stale-read and `FoldPending` checks compare against a disk no other server process can change
  until release. Released in the method's `finally` after the in-memory resync and before the in-process lock is released (scope disposal releases the OS lock, then the semaphore). A
  refusal that returns before the write (stale, `FoldPending`, EOL, validation) releases through the same `finally`. A
  background full reload queued by `needsFullReload` starts after both locks are released.
- Never held across compile validation: `ValidationEngine.ValidateChangesAsync` runs before the write lock is taken, and
  `RefuseIfForeignWriteBreaksBuildAsync` (a second compile under the write scope) runs before the OS lock is taken.
- Holder identity comes from `ToolCallContext.Current` (`SessionId`, `AgentId`, `ToolName`, else the chokepoint's operation
  label, and `Reason`); any part may be null and prints as "unknown". The debounce handler uses a synthetic holder (agent
  `server-debounce`, tool `DebounceFold`); fold-on-read uses the call's context with tool name `FoldOnRead` as fallback.
- Lock-order and re-entrancy rules (the file is `FileShare.None`, so a second open from the SAME process fails like another
  process's): see `reference_architecture_map.md`, "Write chokepoint", rules (a)-(c).
- Cost: the wait happens INSIDE the in-process write lock, so a busy OS lock can stall every in-process operation that needs
  the write lock for up to 10 s (chokepoint) or 2 s per retry (debounce, uncapped). Accepted for v1.
- The operation blob (`OperationBlobWriter`) is written after the chokepoint returns, so it is outside the lock (accepted gap;
  `proposal_cross_session_write_journal.md` closes it by appending inside the lock).
- Excluded writers (in-process exclusion only, each with a `// TODO`): `EolFileWriter` (class-level TODO), the format
  engine's no-solution fallback (`MsToolAugmentEngine.FormatDocumentSafeAsync`, TODO at the write). See
  `reference_code_file_write_paths.md`.
- Tests (what each covers): `CrossProcessWriteLockTests` exercises the lock TYPE with two leases in ONE process (exclusivity,
  timeout naming the holder, release on dispose, release when a holder throws, sidecar lifecycle, the exception of
  `WriteLockBusy`); that proves the OS `FileShare.None` behavior, not a second process. `CrossProcessWriteLockChokepointTests`
  exercises the chokepoint with `SetTestSolutionRoot`: success releases the lock, a busy lock refuses `WriteLockBusy` naming the holder
  with nothing written, a refusal before the write releases the lock, a null root takes no lock, a validation failure is reported even
  while another lease holds the lock (validation is outside it); a fault after the lock is taken (`AfterWriteLockAcquiredForTest`) and a
  throw from the lease dispose (`AfterWriteLeaseDisposeForTest`, `LeaseDisposeThrows_SolutionLockAndOsLockAreReleased`) both leave
  the write scope disposed (OS lock, then the in-process lock released). NOT covered: the lock being held across the write and resync. `DebounceFoldWriteLockTests`
  covers the debounce fold. Watcher/debounce tests that use `TestSolutionFixture` (real solution root) do take the lock.

**8. Fold-on-read: read tools catch up with disk before answering**
Problem it fixes: a read inside the 500 ms debounce window (or before the watcher event arrives) recorded in-memory text
older than disk, so the agent's next write was refused. Two primitives, implemented in `DocumentFolder` and forwarded by
`PersistentWorkspaceManager`, declared on `IWorkspaceMutator` (the fake is a no-op):
- `FlushPendingFoldsAsync(ct)`: returns at once when the `PendingFoldQueue` is empty (usual case). Otherwise, under a write scope:
  nothing is folded if there is no solution, the watcher overflowed, or the queued set `RequiresFullReload`; else take the OS lock
  (1 s; null root = none) and fold every queued path in one `ApplyInMemoryDocumentUpdatesAsync` call, then bump the workspace
  version. A busy lock, a fold that says it needs a full reload, or an exception re-queues/leaves the paths for the debounce
  handler. Cost scales with the number of pending changes.
- `SyncFileFromDiskIfStaleAsync(path, ct)`: under a write scope, find the document for the path (none -> return), read disk
  (missing -> return), compare with the in-memory text ordinally; equal -> return (cost: one disk read and a string compare).
  Differing -> take the OS lock (1 s), fold that one path, bump the version, remove it from the `PendingFoldQueue`. Catches a change
  the watcher has not delivered yet. A fold that needs a full reload leaves the path queued.
- Both FAIL OPEN and never throw on I/O errors (only cancellation propagates): a read tool must not fail because the lock was
  busy or the file vanished. The cost of failing open is that the read returns and records in-memory text that may still lag disk; a
  later write is then refused `FoldPending`, which self-heals through section 5d.

| Tool | Flush | Per-file sync | Then |
| --- | --- | --- | --- |
| `ReadFile` (member path, line-range path, whole-file path) | yes | yes | read, then record the whole-file hash. The no-solution path (`ReadFileWithoutSolutionAsync`) does neither |
| `GetMethodSource` | yes | yes | read, then record |
| `Search` mode `text` (`SearchSolutionText`) | yes | no | search the folded solution |
| `Search` modes `symbol`, `references`, `callers`, `implementations`, `attribute`, the declaration listings; `ListAll`; `GetFileOutline`; `InspectSymbol` | NO | NO | unchanged: they read in-memory text and can still lag disk by up to the debounce window |

`GetFileOutline` was left out on purpose (the decision named three tools); do not add it by analogy without a new decision.
Order inside the tool is flush, then per-file sync, then the read.

**9. Zero-hit `Search` hint (foreign-write evidence)**
Problem it fixes: a `Search` that finds nothing because another agent or session just removed (or just added) the text reads as
"does not exist". The server attaches an Info `Finding` (source `EditAttribution`) that states evidence, never a cause.
- Where it is called: text mode, inside `SearchSolutionText` on its one zero-result return
  (`NotFoundEvidence.ForZeroHitSearch(solutionRoot, pattern, isRegex: true)`, merged after the `OrientationBreaker` finding when
  that tripped). Every other mode: a post-process in `DispatchSearch` (`WorkspaceReadNavigationTools`), after `DispatchSearchCore`,
  `WorkspaceReadNavigationService.AddZeroHitEvidence(mode, query, payload)` (success payloads only), which acts only when the mode is not
  text and the payload is a zero hit (`IsZeroHit`); `ZeroHitEvidence.For` then needs a non-blank query and passes
  `isRegex: false` to the attribution lookup. No change when there are hits.
- `ForZeroHitSearch` returns nothing unless the call's `ToolCallContext` has an `AgentId` and the solution root is non-blank. It calls
  `NotFoundEvidence.FindAcrossFiles`, which skips a blank term, an identifier-shaped term shorter than 3 characters and a regex
  shorter than 3 characters, and never throws (an unreadable or corrupt blob is skipped).
- What it reads: operation blobs under `<solution root>/.roslynsentinel/operations`, newest first by the timestamp in the blob name,
  at most 200 blobs inside a 60-minute window, at most 3 notes, one per file. It skips items with no path or outcome
  `Skipped`/`Failed`/`RolledBack`, and keeps only FOREIGN writers (`Classify`: with both session ids known, a different session or
  agent; otherwise an unknown writer, or a bare `main` without a session id, is NOT foreign; the caller's own writes never
  produce a note).
  - Removed: the item's `BeforeSource` holds the term -> "`term` was in `File` before agent `x` (type ..., in another session)
    changed it <age> ago via <tool>: <reason, clipped to 160 chars>". It does not check `AfterSource`: chokepoint blobs never store
    it, and the zero-hit search already shows the in-memory text lacks the term.
  - Added, not loaded yet: the blob is under 15 s old, `BeforeSource` does not hold the term, and the named file READ FROM DISK
    (skipped over 2 MiB) holds it -> "`term` appears in `File` on disk as written by ... <age> ago; the server has not loaded it
    yet - retry".
  - Term matching: identifier-shaped literal -> case-sensitive whole word; other literal -> ordinal substring with CRLF normalized;
    regex -> .NET regex, ignore-case, 250 ms timeout (an invalid or slow pattern holds nothing).
- Limits, named:
  - No hint does not mean nothing changed: editors, `git` and shell writes leave no blob; 5 chokepoint paths write none (see the blob
    coverage note in `proposal_cross_session_write_journal.md`); the window is 60 minutes (15 s for "added"). The write journal stores
    hashes only and cannot replace this search.
  - Text mode always passes `isRegex: true`, so a literal query containing regex metacharacters (for example `Foo(`) is an invalid or
    different regex here and yields no note, even though the text search itself falls back to literal matching.
  - The non-text hint is decided from `SuccessData` alone: a references, callers or implementations result by
    `Summary.TotalCount == 0`, a `SymbolListResult` (declaration listings) by empty `Symbols`, any other non-dictionary
    collection by `Count == 0`; a dictionary or an unlisted payload type is never a zero hit. A new payload shape needs a
    case in `IsZeroHit`.
  - Test coverage: `NotFoundEvidenceTests` (`AcrossFiles_*`) covers `FindAcrossFiles`; `ZeroHitSearchHintToolTests` drives text mode
    through the real `SearchSolutionText`, but for the other modes it calls `AddZeroHitEvidence` directly with a hand-built result.
    No test goes through `DispatchSearch` or through a real zero-result `FindReferences`.

## Usage
- A `WriteLockBusy` refusal: another server process (the message names its agent and tool when the sidecar is readable) is
  writing; nothing was written; retry in a moment. If it persists, a crashed holder is not the cause (the OS releases the lock),
  so look for a long-running write or a second window stuck inside the chokepoint.
- A `StaleRead` or `FoldPending` refusal: re-read the named file with `ReadFile` (or retry once for
  `FoldPending`), then repeat the edit. `ExternalFileDrift(operation: List)` plus `Git(operation: status)`
  show what changed externally (git-clean does not prove no drift happened; the watcher may have seen an
  intermediate write); acknowledging is optional housekeeping.
- Adding another ignored folder: add the name to `IgnoredWatcherDirectoryNames` and a case to
  `PersistentWorkspaceManagerWatcherPathTests`.
- Watching another file type: add it to `WatchedFilePatterns` (the helper derives its extension gate from the patterns, and
  `IsWatchedExtension` delegates to the same list) and the debounce, if it needs a reload.

## Gotchas
- The main-watcher filter used to be `*.cs` only, so in-tree `.csproj`/`.sln` events never arrived
  (only out-of-tree watchers delivered them). That is fixed by `Filters`; do not reintroduce a single
  `Filter`.
- Watching the solution root also sees every `Worktree/` harness clone; that is why `Worktree` is in the
  ignore list. Never treat drift reports for paths under it as authoritative.
- `Git` tool operations (checkout, pull, stash apply) change `.cs` files on disk without telling the
  workspace manager, so they surface as external drift (no reconciliation call exists).
- Do not delete tracked files with a shell command; use `DeleteFile`. A shell delete no longer halts the
  session (the latch is gone), but it bypasses the chokepoint: the workspace document is only reconciled later
  by the watcher fold, the observed-content entries for the path are not removed (only a chokepoint delete
  does that), and an agent that had read the file is refused `StaleRead` on its next write to that path
  (a missing file counts as changed).
- Drift no longer halts anything. A drifted file the writer never read or wrote is overwritten without a
  refusal (the in-memory text is folded from disk first when it lags, see `FoldPending`); only a file the
  writer read or edited is protected, by `StaleRead`. Do not read "files changed externally" in
  `ExternalFileDrift(List)` as a write block.
- There IS a cross-process write lock now (section 7), and `ReadFile`, `GetMethodSource` and text `Search` fold
  first (section 8). Do not look for the old "no lock, no fold-on-read" gap. What is still open:
  - Only RoslynSentinel processes take the lock. An editor, `git` or a shell can still write between our pre-image read and
    our write, and `FileIoHelper.WriteAllTextAsync` still truncates before it writes, so a non-cooperating reader (or the
    watcher's content-hash read, which takes no lock) can see a partial file. `FoldPending` catches in-memory-differs-from-disk,
    not a half-written file that happens to equal the in-memory text.
  - Writers that do not reach the chokepoint take no OS lock: `EolFileWriter` callers and the format engine's no-solution fallback
    (each has a `// TODO`); the operation blob write happens after the chokepoint releases the lock.
  - A manager with no lock root (null `GetSolutionRoot()` and no test root) takes no OS lock at all.
  - Fold-on-read fails open: a busy lock, or a change that needs a full reload (`.sln`/`.csproj`/`.props`/`.targets`, overflow), leaves the
    read on in-memory text, so a read can still record text that lags disk; the next write is then refused `FoldPending` or `StaleRead`
    until a retry or a re-read.
  - Not folded at all: `GetFileOutline`, `InspectSymbol`, `ListAll` and every `Search` mode except text; text `Search` flushes the
    queue but has no per-file disk compare, so the milliseconds before the OS delivers a watcher event remain open for it (and for
    every tool in the "NO" row of section 8), while `ReadFile`/`GetMethodSource` close that gap for their one file.
  - The lock wait runs inside the in-process write lock: a long-held foreign lock stalls this process's other operations (up to 10 s per
    write, 2 s per uncapped debounce retry).
- A new read tool that returns file content must call `RecordObserved`, or its files stay unprotected
  (convention, not enforced). It should also call `FlushPendingFoldsAsync` (and `SyncFileFromDiskIfStaleAsync` when it
  reads one named file) before reading, or it inherits the debounce-window exposure (section 8; also convention, not enforced). New WRITERS are covered by `StaleReadPolicyRatchetTests`.
- `UndoChange` (`exactRestore`) and `CreateFile` skip both the stale-read check and `FoldPending` by design.
- Tests on one process: the reading agent's `StartSeq` must be past a competing write, or
  `ConcurrentEditRefused` pre-empts `StaleRead`. `PersistentWorkspaceManager.AddExternalChangeForTest`
  sets a drift entry without the watcher (it now only affects `ExternalFileDrift` output).
- Fixtures that make the in-memory text differ from disk (`File.WriteAllText` after `SetTestSolution`) now
  get one `FoldPending` before the write succeeds; assert the first refusal, then retry.
