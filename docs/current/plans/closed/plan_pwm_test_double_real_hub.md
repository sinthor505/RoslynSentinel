# Plan: the test double runs the real workspace manager over an in-memory file system

**Status:** IMPLEMENTED 2026-12-25. Commits: 6691c96f2 (1), 2af624746 (2), 04206cc80 (3). The test double runs the real workspace manager over an in-memory file system. Deviation, Step 2: the `A.ReplaceSnippet.success` golden also gains `validationResult`, which the production write path already returned.

**Part of:** [proposal_pwm_composition_facade.md](../../proposals/proposal_pwm_composition_facade.md), the second
"PWM after P7" plan (test-double end state).

## Problem

`FakeWorkspaceManager` (`RoslynSentinel.Tests/Fakes/`, 537 lines) imitates the write path of
`PersistentWorkspaceManager` and holds hand copies of production logic, so the two drift: it updates only the first of
several linked documents and lacks most write guards. The real manager cannot replace it today because it does its own
disk I/O around the in-memory solution (an `AdhocWorkspace` itself never writes to disk). Source: the proposal, "Test
doubles".

## Original intent

- **Goal (owner, 2026-12-24):** the test double delegates to the real `PersistentWorkspaceManager` over an injected
  in-memory file system, so tests run the real write path and its guards.
- **Hard requirements:** the double stays light-weight (no solution load, no workspace disk I/O, cheap to construct per
  test); the test suite has 0 failures; behaviour on the real disk does not change.
- **Aims:** no copied production logic in the double; no edits to the test files that only construct the double.
- **Why:** real managers on a real file system need one manager and one directory per test and real solution loads,
  which adds CPU load and causes load-timeout flakes in the suite.
- **Non-goals:** lock-free reads; moving health reporting and `ISolutionCandidateSource` off the manager (done since, by
  `plan_pwm_extract_drift_status_candidates`); keeping the tool layer's operation JSON off disk.
- **Parent target state:** the proposal's "double is the real hub over an in-memory kernel". This plan reaches it
  through a file-system seam instead of a roles record.

## Decision

- 2026-12-23, intake: goal was "the double is the real manager over an in-memory solution".
- 2026-12-23: the owner requires the double to stay light-weight and to work in memory only.
- 2026-12-23: the owner redirected to categorizing and removing the duplicated code; Q7 (scope): remove both
  categories of copies. Superseded on 2026-12-24: delegation removes the copies.
- 2026-12-23, owner: run a trial of an in-memory file system in a throwaway copy before deciding Q8.
- 2026-12-24, trial result (worktree at 0ef7a247c, uncommitted): see "Trial evidence".
- 2026-12-24, Q8 (file-system route): adopted by the owner. This lifts the earlier non-goal "no file-system seam" and
  the requirement of no production change.

- 2026-12-24, Q9 (18 pending-effect failures): change what the tests read, to
  `workspace.Manager.EditAttribution.EditEffects` (`Count`, `Find(simpleName)`), not a test control. The tests asserted
  a list that the chokepoint commits and empties within the same call. Add `EditEffects.Count == 0` to the about 15
  "records nothing" tests, which otherwise pass vacuously. About 40 + 15 lines (estimate). Proven on 4 tests in three
  projects (trial).
- 2026-12-24, Q10 (failures earlier counted as 13 line-ending): 10 are line-ending and 3 read non-`.cs` files; all are
  expectations only the old fake met, no production defect found. New-file tests set `EolModeOverride = Lf`; the
  mixed-file test pins `Crlf`, expects the converted text and is renamed; the 3 non-`.cs` tests use a new
  `ReadStoredText(path)` on the double (production makes no `Document` for them). Evidence: `EolResolver.cs`,
  `EolWritePolicy.cs`, `DocumentFolder.cs`. Proven by `CreateFileDeleteFileTests|ApplyDiffSizeGuardTests` (66/66) and
  `WriteChokepointGuardrailTests` (28/28).
- 2026-12-24, Q11 (12 order-dependent failures): `AgentOperatingModeOptions` latches MultiAgent process-wide, left set
  by `EditEffectNoteWiringTests`; the real ledger reads it, the old bare ledger did not. Fix in that fixture:
  `[NonParallelizable]` and `AgentOperatingModeOptions.Configure(Array.Empty<string>())` in `TearDown`. Verified by a
  full `Tests.Server` run: only the wire golden fails (2224 passed, 35 skipped).

- 2026-12-24, Q12 (from design review item 5; implementer default, reported): a ratchet lists the direct disk calls
  left in `Engines.Core.Workspace`, so a new `File.*` call on the write path cannot bypass the seam unnoticed. Generated
  baseline through `RatchetBaselineFile`.
- 2026-12-24, design review item 2 (implementer default): `DiskFileSystem` becomes the only home of the shared read and
  BOM-probe code; `WorkspaceFileContent.ReadAllTextShared` and `HasUtf8BomAsync` are removed and their callers use
  `DiskFileSystem.Instance` or the injected file system.

- 2026-12-24, Q13 (owner-approved exception): add `FakeWorkspaceManager.cs` to the allowed list of
  `RealWorkspaceManagerRatchetTests`, which otherwise only shrinks. Why: delegating to the real manager is the goal.

- 2026-12-25, re-grounding on 42c455de7 (decided and reported, no owner decision reopened). Landed since the trial: the
  drift, status and candidate extraction, phase 6c, and the typed write failures (a failed or partial write throws; a
  returned `ApplyChangesResult` is a success).
  - Placement: `IFileSystem` and `DiskFileSystem` go to `RoslynSentinel.Engines.Core/WorkspaceManagement/`, not to
    `Common.Paths`. `EditorConfigEolReader` is now in `Engines.Core`, so that is the lowest layer that needs them, and
    phase 6e allows no new functionality in `Common`.
  - `WorkspaceKernel` holds the file system (`FileSystem`). The chokepoint, folder, drift, status and baseline-recorder
    objects already take the kernel, so only `FileBaseline` and `EolPrePass` get a constructor parameter.
  - `StructuralBaselineRecorder` uses the injected file system too, instead of `DiskFileSystem.Instance`: one rule, no
    special case.
  - The double's members that throw `NotImplementedException` delegate to the manager, except loading an existing
    solution file. A stub is one more hand-kept difference.
  - The trial is not run again on the current code: step 2 is itself the measurement, and it carries a rule for test
    failures outside the known groups.
  - Readiness review, round 1: `GetSolutionRoot` delegates (the manager's root already reads `CurrentSolution.FilePath`);
    the golden update mode writes CRLF, so it can be used; the fake-versus-real parity test is deleted, as the parent's
    "parity tests go away for every shared role" says; run mode Batched.
  - Q12's scan also matches `FileInfo`, `DirectoryInfo`, `FileSystemWatcher`, `StreamReader`, `StreamWriter` and
    `DiskFileSystem.Instance`.
- 2026-12-25, Readiness (plan-design): independent review clean at 42c455de7 (two rounds; the last finding, the ratchet line
  format, fixed after round 2); anchors match at cb8824535.
- 2026-12-25, owner: plan approved, to run in tonight's queue after `plan_toolset_legacy_flag_removal` is closed. No drift from
  the original intent.
- 2026-12-25, as built (run of 17099ddd):
  - One failure outside the known groups: a stale-read test in `ValidateAndApplyServiceTests` was refused `ConcurrentEditRefused`,
    because the real write path counted its foreign write as made during the call. The setup now writes before the call.
  - `MoveMember_Apply_...` and `AddTwoMembers_RecordsTwoAddedEffects...` check the count and each effect, no longer their order.
  - `EditorConfigEolReader` waits for the unlocked async read; its callers are synchronous.
  - Not run: `Tests.Integration` (detached from the solution). No trial run times were recorded, so times were not compared.
  - Direction: matches the goal and the parent's "double is the real hub over an in-memory kernel".

## Design review (phase 5, 2026-12-24)

- Item 1 (named types): pass; the only new record is private to `InMemoryFileSystem`.
- Item 2 (one definition): the trial copied two bodies from `WorkspaceFileContent` into `DiskFileSystem`; fixed by the
  decision above.
- Item 3 (reuse): pass; no file-system abstraction exists in the solution (text search). `DiskFileSystem` forwards to
  `FileIoHelper`; the in-memory path keys use `PathComparison.Comparer`.
- Item 4 (layering, size): pass; `Engines.Core` is the lowest layer that needs the interface (`EditorConfigEolReader`
  takes it). No class passes 1500 lines.
- Item 5 (next change): failed without a guard; Q12.
- Item 6 (structured): pass; no wire change.
- Item 7 (simplicity): the simplest version is a constructor flag with a branch at each disk call. The interface costs
  one file and keeps every branch out of the manager; only `WriteLockRoot` and `OnSolutionInjected` know the file system
  is not the disk. No change elsewhere makes the flag better.
- Item 14 (direction): pass; the parent's "real hub over an in-memory kernel", through a file-system seam.
- Item 15 (generated): the Q12 baseline is generated. Exception (Q13): the double is added to the hand-kept list of
  `RealWorkspaceManagerRatchetTests`.

## Current design

**Built**
- `IFileSystem` (only the members the workspace needs) with `DiskFileSystem` as the default and today's behaviour, in
  `RoslynSentinel.Engines.Core/WorkspaceManagement/`.
- An optional last constructor parameter on `PersistentWorkspaceManager`. No "is in memory" branches in the manager.
- Routed through the interface: chokepoint pre-image read, BOM probe, write, delete and rollback; document folding;
  file-baseline echo reads; `.editorconfig` reads; the manager's own-write, unchanged-on-disk, external-change and
  status checks; the write-lock root (none in memory).
- An injected solution reports `Loaded` only when a non-disk file system is injected.
- `InMemoryFileSystem` in the test project, seeded from the solution's documents, remembering deletes.
- `FakeWorkspaceManager` keeps its public surface and test controls and delegates everything else to the manager.

**Left out**
- `FilePathWrapper`'s `File.Exists` probe (nothing on the write path reads its result).
- Disk calls reached only on solution load or candidate lookup, except the baseline recorder's.
- `SolutionFolderItemReader` (reads a real `.sln`, as with the old fake) and `ToolCallRateLimiter` (static configuration).

**Implementer defaults**
- The tool layer's own `File.*` and `Directory.CreateDirectory` calls (`WholeFileWriteService`,
  `WorkspaceFileEditService`) stay outside the seam: they behave as with the old fake and do not see in-memory files.
  Add a `// TODO:` there.
- A `.csproj` write has no in-memory reload: the one affected test asserts the effect, not the workspace version.
- The wire golden, API snapshot and real-manager ratchet list are updated as expected baseline changes. The
  goldens are rewritten by their update mode, which first gets a one-line fix to write CRLF (part of TODO.md "Test hygiene
  leftovers").
- A new `.cs` file that belongs to no project is skipped, as production does (the old fake added it to the first).
- The in-memory file system reads real `.editorconfig` files from disk, as the old fake did.
- Status, stale count, drift list, load errors and candidates stay test controls (the double implements `IWorkspaceDrift`
  and `IWorkspaceStatusReporter` itself); `RegisterOwnWrites` and `GetHealthComponents` delegate to the manager's `Drift`
  and `Status`.

## Trial evidence (2026-12-24)

Code: `<scratch root>/plan_design_pwm_test_double/wt`, branch `trial/pwm-inmemory-fs` at e9e20a161, uncommitted. Reference
only, never merged, and older than the changes listed in the re-grounding decision: there, the drift and status code is
still in the manager and refusals are still returned. About 62 golden files there are dirtied for line endings only.

- Production: 9 files. New `IFileSystem.cs` (85 lines); +74/-45 in `PersistentWorkspaceManager` (37 changed lines),
  `EditorConfigEolReader` (24), `WriteChokepoint` (16), `DocumentFolder` (11), `FileBaseline` (11), `EolPrePass` (9),
  `WorkspaceKernel` (9), `WorkspaceLoadTracker` (2).
- Tests: `FakeWorkspaceManager.cs` 523 to 312 lines; `InMemoryFileSystem.cs` new, about 80 lines.
- 35 new failures out of more than 14,000 tests:

| Cause | Count | Example |
| --- | --- | --- |
| The real write path moves pending edit effects out of the call context | 18 | `MemberRemove_Apply_RecordsARemovedEffectWithTheDocIdAndTheFile` |
| Line-ending pre-pass makes new files CRLF and normalizes mixed ones | 13 | `MixedFile_KeepingItsDominantStyle_IsNotRefusedAsync` |
| No in-memory reload after a `.csproj` write | 1 | `AddProjectReferences_Off_ReportsFactNamingParameterAsync` |
| Real result adds a finding and a `ReadFile` hint to a golden | 1 | `Responses_MatchTheGoldens` |
| New constructor parameter | 1 | `PublicSurface_MatchesBaseline` |
| Fake now constructs the real manager (expected) | 1 | `RealWorkspaceManagerRatchetTests` |

- 12 more `Tests.Server` tests fail only in the full project run with a MultiAgent ledger refusal (for example
  `LedgerBlockedRefusal_RendersLedgerList`).
- Project run times show no clear change (mostly single, noisy runs). CPU load itself was not measured.
- Not run or exercised: ModelEval projects; watcher path, reload failure and drift inside the real manager.
- The baseline had 3 failures, all in `CompilerErrorLookupHelperTests`; fixed since by 0cc8869ff.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| path | `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs` | exists |
| path | `RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs` | exists |
| path | `RoslynSentinel.Engines.Core.Workspace/WriteChokepoint.cs` | exists |
| path | `RoslynSentinel.Engines.Core.Workspace/DocumentFolder.cs` | exists |
| path | `RoslynSentinel.Engines.Core.Workspace/FileBaseline.cs` | exists |
| path | `RoslynSentinel.Engines.Core.Workspace/EolPrePass.cs` | exists |
| path | `RoslynSentinel.Engines.Core.Workspace/WorkspaceKernel.cs` | exists |
| path | `RoslynSentinel.Engines.Core/LineEndings/EditorConfigEolReader.cs` | exists |
| path | `RoslynSentinel.Engines.Core/WorkspaceManagement/IFileSystem.cs` | absent |
| path | `RoslynSentinel.Tests/Fakes/InMemoryFileSystem.cs` | absent |
| path | `RoslynSentinel.Tests/FakeWorkspaceManagerFileSystemTests.cs` | absent |
| path | `RoslynSentinel.Tests.Server/WorkspaceDiskAccessRatchetTests.cs` | absent |
| path | `docs/known-workspace-disk-access.txt` | absent |
| path | `RoslynSentinel.Tests/ObservedContentLedgerFakeParityTests.cs` | exists |
| path | `RoslynSentinel.Tests/ObservedContentIsolationTests.cs` | absent |
| path | `RoslynSentinel.Tests.Server/WireGoldens/WireGoldenTests.cs` | exists |
| tool | `RunTest.environment` | exists |
| path | `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs` | exists |
| path | `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs` | exists |
| path | `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs` | exists |
| path | `RoslynSentinel.Tests.Common/WorkspaceWatcherFoldTests.cs` | exists |
| path | `RoslynSentinel.Tests.Ratchets/RealWorkspaceManagerRatchetTests.cs` | exists |
| path | `RoslynSentinel.Tests.Server/RatchetBaselineFile.cs` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.WorkspaceKernel` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.FileBaseline` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.EolPrePass` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.StructuralBaselineRecorder` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.WorkspaceDriftTracker` | exists |
| type | `RoslynSentinel.Engines.Core.Workspace.WorkspaceStatusReporter` | exists |
| type | `RoslynSentinel.Common.WorkspaceManagement.IWorkspaceDrift` | public |
| type | `RoslynSentinel.Common.WorkspaceManagement.IWorkspaceStatusReporter` | public |
| symbol | `RoslynSentinel.Engines.Core.Workspace.WorkspaceFileContent.ReadAllTextShared` | exists |
| symbol | `RoslynSentinel.Engines.Core.Workspace.WorkspaceFileContent.HasUtf8BomAsync` | exists |
| symbol | `RoslynSentinel.Engines.Core.Workspace.PersistentWorkspaceManager.SetTestSolution` | public |
| number | `(Get-Content RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs).Count` | 537 |

## Steps

Start after `plan_toolset_legacy_flag_removal` is closed: it edits `Tests.Server`, as step 2 does. Run mode: Batched, one
batch of three sequential slices, all `implementer-senior` (over the Haiku tier limits; that also rules out Direct mode). Trial code is a reference, not a source to copy
blindly. Defaults for every step: lower-risk option on a tie; unspecified behaviour is a RESCOPE.

| Step | Content | Files | Effort |
| --- | --- | --- | --- |
| 1 | file-system seam, disk behaviour unchanged | 15 | M |
| 2 | in-memory double and test fixes | about 14 | M |
| 3 | disk-access ratchet and docs | 7 | S |

### Step 1 - File-system seam
- Files: `RoslynSentinel.Engines.Core/WorkspaceManagement/IFileSystem.cs` (new),
  `RoslynSentinel.Engines.Core/LineEndings/EditorConfigEolReader.cs`; in `RoslynSentinel.Engines.Core.Workspace`:
  `PersistentWorkspaceManager`, `WorkspaceKernel`, `WriteChokepoint`, `DocumentFolder`, `FileBaseline`, `EolPrePass`,
  `WorkspaceLoadTracker`, `WorkspaceFileContent`, `StructuralBaselineRecorder`, `WorkspaceDriftTracker`,
  `WorkspaceStatusReporter`; `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs`;
  `RoslynSentinel.Tests.Common/WorkspaceWatcherFoldTests.cs`; `docs/current/references/reference_removed_code.md`.
- Depends on: nothing
- Effect: text-neutral
- Change:
  - `public interface IFileSystem` in `RoslynSentinel.Engines.Core.WorkspaceManagement`:

    ```csharp
    bool FileExists(string path);
    Task<string> ReadAllTextAsync(FilePathWrapper path, CancellationToken cancellationToken);           // under the path lock
    Task<string?> ReadAllTextIfExistsAsync(FilePathWrapper path, CancellationToken cancellationToken);  // under the path lock
    Task<string> ReadAllTextUnlockedAsync(string path, CancellationToken cancellationToken);
    string ReadAllTextShared(string path);        // does not block a concurrent delete or rename
    bool HasUtf8Bom(string path);
    DateTime GetLastWriteTimeUtc(string path);
    Task WriteAllTextAsync(FilePathWrapper path, string content, Encoding? encoding, CancellationToken cancellationToken);
    Task DeleteAsync(FilePathWrapper path, CancellationToken cancellationToken);
    string? WriteLockRoot(string? solutionRoot);  // null: take no cross-process lock
    bool OnSolutionInjected(Solution solution);   // true: the solution counts as loaded
    ```

    `public sealed class DiskFileSystem` in the same file, with a static `Instance`:
    `FileIoHelper` calls under the path lock, the shared read and BOM probe moved from `WorkspaceFileContent`,
    `WriteLockRoot` returns its argument, `OnSolutionInjected` returns false. Each call site keeps the read variant (locked, unlocked or shared) it uses today.
  - `WorkspaceKernel`: last constructor parameter `IFileSystem? fileSystem = null` and
    `internal IFileSystem FileSystem { get; }` (default `DiskFileSystem.Instance`). `WriteLockRoot()` returns
    `TestSolutionRoot ?? FileSystem.WriteLockRoot(SolutionRoot())`.
  - PWM constructor: last parameter `IFileSystem? fileSystem = null`, passed to the kernel, `FileBaseline` and
    `EolPrePass` (each a last optional parameter; `_fileBaseline` is then built in the constructor). The other objects
    read `_kernel.FileSystem`. `SetTestSolution` calls `OnSolutionInjected` and, when true,
    `WorkspaceLoadTracker.MarkInjectedSolutionLoaded()` (new: under `_loadStatusSync`, writes only
    `_terminalLoadStatus = Loaded`).
  - Route through it: `CapturePreImagesAsync`, `RecordBomState`, `ApplyDeletesAsync`, `WriteFilesAsync`,
    `RollbackAsync` (`WriteChokepoint`); `SyncFileFromDiskIfStaleAsync`, `ApplyInMemoryDocumentUpdatesAsync`
    (`DocumentFolder`); `IsOwnWriteEcho` (`FileBaseline`); `ResolveEol` and `ComputeEolPrePass` (`EolPrePass`, through
    `EditorConfigEolReader.Read(path, fileSystem)`; keep the one-argument overload); `RegisterOwnWrites`,
    `IsTrackedDocumentUnchangedOnDisk`, `GetContentExternalFileChangesAsync` (`WorkspaceDriftTracker`);
    `GetWorkspaceStatus` (`WorkspaceStatusReporter`); the three record methods of `StructuralBaselineRecorder`, their
    `File.Exists` included.
  - Delete `WorkspaceFileContent.ReadAllTextShared` and `HasUtf8BomAsync` (10 call sites, none in tests; all are in the
    methods above). Log them in `reference_removed_code.md` as moved.
  - Snapshot: the constructor row. Add T6.
- Done when: `Build` 0 errors; T6, `PersistentWorkspaceManagerApiSnapshotTests`, `WorkspaceWatcherFoldTests`,
  `WorkspaceKernelTests`, `FileBaselineTests`, `DocumentFolderTests`, `EditorConfigEolReaderTests`,
  `WriteChokepointGuardrailTests`, `StaleReadGuardTests`, `CreateFileDeleteFileTests`, `WorkspaceResolveEolTests` pass.
- Defaults: no `if (in memory)` branch outside the two file-system classes; no log or error text change; the calls under
  "Left out" stay as they are.
- Effort: M

### Step 2 - In-memory double
- Files: `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`, `RoslynSentinel.Tests/Fakes/InMemoryFileSystem.cs` (new),
  `RoslynSentinel.Tests/FakeWorkspaceManagerFileSystemTests.cs` (new),
  `RoslynSentinel.Tests.Ratchets/RealWorkspaceManagerRatchetTests.cs`,
  `RoslynSentinel.Tests/ObservedContentLedgerFakeParityTests.cs`,
  `RoslynSentinel.Tests.Server/WireGoldens/WireGoldenTests.cs`, the golden that `Responses_MatchTheGoldens` names, and the
  test files under "Test fixes".
- Depends on: 1
- Effect: the double runs the real write path; one wire golden gains a finding and a `ReadFile` hint
- Change:
  - `public sealed class InMemoryFileSystem : IFileSystem`: the injected solution's documents read on demand (additional
    and analyzer-config documents too), plus writes and remembered deletes; keys compared with `PathComparison.Comparer`;
    a BOM is kept as a flag, not in the text; `.editorconfig` falls through to disk; `WriteLockRoot` returns null;
    `OnSolutionInjected` resets and returns true.
  - `FakeWorkspaceManager` holds `new PersistentWorkspaceManager(..., fileSystem: ...)` and delegates, adding
    `ReadStoredText(path)` (null when the file does not exist) and `InMemoryFileSystem Files { get; }`. It keeps only:
    - the factories and constructor (`orientationBreakerThreshold` replaces only the orientation breaker in `Breakers`),
      and the role accessors;
    - the test controls: `Access`, `RejectedWriteAttempts` with the `ROSLYNSENTINEL_FAKE_WRITE_AUDIT` audit,
      `BeforeApply`, `ApplyException`, `ApplyOtherData` (appended to the returned result), `LastRollbackOnPartialFailure`,
      `EnforceRateLimits`, `OnSolutionRead`, `LoadState`, `LoadStatusOverride`, `ExternalFileChanges`,
      `StaleDocumentCount`, the empty `Candidates` and load-error list, and `ReloadFailure` (through the manager's
      `LoadTrackerForTest`);
    - the read members and its own `SymbolResolver`, so `OnSolutionRead` sees every read (`ResolveSymbolAsync` and
      `ResolveByDocCommentIdAsync` go through that resolver);
    - `SolutionLoadStatus`, as `LoadStatusOverride ?? <manager>.SolutionLoadStatus`, and `WaitForLoadAsync`, which returns
      that value at once;
    - `LoadSolutionAsync` (never loads).
  - A write refusal is the exception the manager throws; the double neither catches nor rewords it. The read-only refusal
    stays an `InvalidOperationException` thrown before the manager is called.
  - Ratchet: add the double to the allowed list with its reason (Q13).
  - `ObservedContentLedgerFakeParityTests`: delete `RecordObserved_FakeAndPersistent_YieldEqualHashForSameText` (it would
    compare the real ledger with itself) and the file's entry in the ratchet list; rename the class and file to
    `ObservedContentIsolationTests` and update the header comment. The other two tests stay.
  - Golden: in `WireGoldenTests.CompareOrUpdateGoldens`, write `text.Replace("\n", "\r\n")` in update mode (the comparison
    already ignores CRLF). Then run `Responses_MatchTheGoldens` once with `RunTest` `environment`
    `ROSLYNSENTINEL_UPDATE_WIRE_GOLDENS=1` (that run fails by design) and once without. `Git` diff must show only the
    expected finding and `ReadFile` hint; any other content change is a RESCOPE.
  - Test fixes:
    - Pending effects (18): read `workspace.Manager.EditAttribution.EditEffects.Find("<name>")` and assert `Count`, in
      `EditEffectEmitterTests` (5), `EditEffectSliceFourTests.cs` (2), `MemberAddManyUndoTests` (1),
      `AdvancedEditEffectEmitterTests` (9), `GenerateMappingEditEffectTests` (1).
    - "Records nothing" (16): keep the assert and add `EditEffects.Count == 0`. Only
      `MoveMember_KeepDelegator_RecordsNothing_BecauseTheOldNameStillResolves` passes vacuously without it (this
      corrects the Q9 count).
    - Line endings (10): `EolModeOverride = Lf` in `CreateFileTool_WithTypeKindAndName_SeedsTypeSkeletonAsync` (6
      cases), `CreateFile_CsFileWithContent_WritesTheFullBodyInOneCallAsync`,
      `ApplyDiff_FilesFormatNewFile_ExemptFromSizeGuardAsync`, `NewFile_IsExemptFromTheEolGuardAsync`;
      `MixedFile_KeepingItsDominantStyle_IsNotRefusedAsync` pins `Crlf`, expects the converted text and is renamed
      `MixedFile_CrlfMode_IsConvertedAndNotRefusedAsync`.
    - Non-`.cs` (3, `CreateFileDeleteFileTests`): read with `ReadStoredText` in
      `CreateFile_TxtInsideProjectFolder_IsNotCompileValidatedAsync`,
      `CreateFile_NonCsFileWithContent_WritesItAsync` (expects CRLF) and
      `CreateFileTool_NonCsFile_SeedsEmptyContentIgnoringNamespaceAsync`.
    - `EditEffectNoteWiringTests`: `[NonParallelizable]` and reset the agent mode in `TearDown` (Q11).
    - `MoveFileProjectEdgeTests.AddProjectReferences_Off_ReportsFactNamingParameterAsync`: assert the effect, not the
      workspace version.
    - `RenameSymbolRenamesFileTests.cs`: remove the comment that says the fake never commits edit effects.
    - Any other new failure: if the test expected something only the old double did (line endings, reading a file that is
      no `Document`, the call context's effect list, the wording of a refusal), change the test to the real behaviour,
      assert structured fields and list it in the step report. If the real manager's behaviour looks wrong, change nothing
      in production and RESCOPE. More new failures in total than the trial's 35 plus 12 is a RESCOPE.
    - Add T1-T5.
- Done when: `Build` 0 errors; T1-T5 and every test project that constructs the double pass, as does
  `WireGoldenTests`. The projects are those whose `.csproj` references `RoslynSentinel.Tests` plus that project itself, run
  one at a time; `Tests.ModelEval` and `Tests.ModelEval.Live` only have to build. Note the run times against the trial's.
- Defaults: no edit to a test that only constructs the double.
- Effort: M

### Step 3 - Ratchet and docs
- Files: `RoslynSentinel.Tests.Server/WorkspaceDiskAccessRatchetTests.cs` (new),
  `docs/known-workspace-disk-access.txt` (new, generated),
  `RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs`,
  `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs`, `PersistentWorkspaceManager.cs` (class comment),
  `docs/current/references/reference_design_review_checklist.md` (item 9),
  `docs/current/references/reference_architecture_map.md`.
- Depends on: 2
- Effect: text-neutral
- Change:
  - T7 and T8, comparing with `RatchetBaselineFile` (it lives in `Tests.Server`, so the ratchet does too) as
    `ToolReturnShapeRatchetTests.Scan_MatchesBaseline` does. One baseline line per call occurrence in
    `Engines.Core.Workspace`, comments skipped: `<file> | <call>`, the call with its member name (`File.Exists`,
    `new FileStream`). A repeated call is a repeated line, which `RatchetBaselineFile.Compare` counts.
  - Call forms: `File.`, `Directory.`, `FileIoHelper.`, `DiskFileSystem.Instance`, and `new` of `FileStream`,
    `StreamReader`, `StreamWriter`, `FileInfo`, `DirectoryInfo` or `FileSystemWatcher`.
  - Generate the baseline with `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1`, as the other code ratchets do (a missing
    file is written whole; later rewrites only remove lines).
  - `// TODO:` on the two services' direct disk calls plus one INBOX line. Item 9, the map and the manager's class comment
    say the double is the real manager over an in-memory file system.
- Done when: `Build` 0 errors; T7, T8 pass.
- Defaults: the scan is textual; no analyzer.
- Effort: S

## Tests (phase 6, 2026-12-24)

| # | Test | Behaviour | Fixture and asserts | Pass when |
| --- | --- | --- | --- | --- |
| T1 | `FakeWorkspaceManagerFileSystemTests.Apply_WritesNothingToDisk` | no disk I/O, no write lock | document and `SolutionPath` under a temp directory that does not exist; apply | the directory still does not exist; `ReadStoredText` is the new text |
| T2 | `...FileSystemTests.Delete_IsRememberedOverTheSeededDocument` | deletes | delete a seeded document | `ReadStoredText` is null |
| T3 | `...FileSystemTests.Apply_ToALinkedFile_UpdatesEveryDocument` | the real write path (the old fake updated one) | one path in two projects | both documents hold the new text |
| T4 | `...FileSystemTests.SetTestSolution_ReportsLoaded` | injected solution | read `SolutionLoadStatus` before and after `SetTestSolution` | `NotLoaded`, then `Loaded` |
| T5 | `...FileSystemTests.Write_WithByteOrderMark_KeepsTheMark` | BOM parity through the chokepoint | store a seeded document's own text through `Files.WriteAllTextAsync` with `new UTF8Encoding(true)`, then apply a new text | `Files.HasUtf8Bom` true; `ReadStoredText` is the new text without a mark |
| T6 | `WorkspaceWatcherFoldTests.SetTestSolution_OnDisk_DoesNotReportLoaded` | disk behaviour unchanged | existing real-manager fixture | status is not `Loaded` |
| T7 | `WorkspaceDiskAccessRatchetTests.DirectDiskCalls_MatchBaseline` | Q12 | source scan | no drift |
| T8 | `WorkspaceDiskAccessRatchetTests.Scan_ReportsEachCallForm` | the scan itself | a synthetic source with each call form | each occurrence is listed with its member name (a repeated call twice), a commented one is not |

T1-T5 run in-process. T6 needs the real manager and sits in a file the ratchet already allows. Baseline: 0 failures (nightly
of 2026-12-24). No tool schema or description change.

## Out of scope

- Operation JSON written to `%TEMP%` by `OperationBlobWriter` (TODO.md).
- The existing suite load-timeout flakes from real solution loads
  ([triage](../../findings/finding_inbox_triage_2026-12-25.md)).

## Risks and open decisions

- No open questions.
- Unverified: the Q9 and Q10 fixes were run on samples, not on all 31 tests together, and the trial predates the typed
  write failures. Step 2's rule for other failures covers both.
- Overlap, all unscheduled: three TODO.md entries edit `WriteChokepoint` (step 1), two edit the services of step 3. Whichever lands
  second rebases. Step 2 does the golden CRLF part of "Test hygiene leftovers"; trim that entry when the step lands.
- Phase 6e (`plan_common_phase6e_rest_of_common.md`, draft) plans no move of these files; expect `using` line changes.
