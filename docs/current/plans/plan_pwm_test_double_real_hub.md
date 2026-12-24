# Plan: the test double runs the real workspace manager over an in-memory file system

**Status:** DRAFT 2026-12-24. plan-design phase 7: 0 of 13 questions open. Steps written; readiness gate not run.

**Part of:** [proposal_pwm_composition_facade.md](../proposals/proposal_pwm_composition_facade.md), the second
"PWM after P7" plan (test-double end state).

## Problem

`FakeWorkspaceManager` (`RoslynSentinel.Tests/Fakes/`, 523 lines) imitates the write path of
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
- **Non-goals:** lock-free reads; moving `IWorkspaceHealthReporter` and `ISolutionCandidateSource` off the manager
  (other plan); keeping the tool layer's operation JSON off disk.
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

## Design review (phase 5, 2026-12-24)

- Item 1 (named types): pass; the only new record is private to `InMemoryFileSystem`.
- Item 2 (one definition): the trial copied two bodies from `WorkspaceFileContent` into `DiskFileSystem`; fixed by the
  decision above.
- Item 3 (reuse): pass; no file-system abstraction exists in the solution (text search). `DiskFileSystem` forwards to
  `FileIoHelper`; the in-memory path keys use `PathComparison.Comparer`.
- Item 4 (layering, size): pass; `Common.Paths` is the lowest layer that needs the interface
  (`EditorConfigEolReader` takes it) and "paths" stays in `Common` in the target state. No class passes 1500 lines.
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
  `RoslynSentinel.Common/Paths/`.
- An optional last constructor parameter on `PersistentWorkspaceManager`. No "is in memory" branches in the manager.
- Routed through the interface: chokepoint pre-image read, BOM probe, write, delete and rollback; document folding;
  file-baseline echo reads; `.editorconfig` reads; the manager's own-write, unchanged-on-disk, external-change and
  status checks; the write-lock root (none in memory).
- An injected solution reports `Loaded` only when a non-disk file system is injected.
- `InMemoryFileSystem` in the test project, seeded from the solution's documents, remembering deletes.
- `FakeWorkspaceManager` keeps its public surface and test controls and delegates everything else to the manager.

**Left out**
- `FilePathWrapper`'s `File.Exists` probe (nothing on the write path reads its result).
- Disk calls reached only on solution load or candidate lookup.

**Implementer defaults**
- The tool layer's own `File.*` and `Directory.CreateDirectory` calls (`WholeFileWriteService`,
  `WorkspaceFileEditService`) stay outside the seam: they behave as with the old fake and do not see in-memory files.
  Add a `// TODO:` there.
- A `.csproj` write has no in-memory reload: the one affected test asserts the effect, not the workspace version.
- The wire golden, API snapshot and real-manager ratchet list are updated as expected baseline changes. Do not use
  `ROSLYNSENTINEL_UPDATE_WIRE_GOLDENS` (it rewrites every golden with LF); edit the one changed golden.
- A new `.cs` file that belongs to no project is skipped, as production does (the old fake added it to the first).
- The in-memory file system reads real `.editorconfig` files from disk, as the old fake did.
- Status, stale count and drift list stay test controls; where `plan_pwm_extract_drift_status_candidates.md` has
  added `Drift`, `Status` and `Candidates` accessors, the double delegates the rest to them.

## Trial evidence (2026-12-24)

Code: `<scratch root>/plan_design_pwm_test_double/wt`, branch `trial/pwm-inmemory-fs`, uncommitted. Reference only,
never merged. About 62 golden files there are dirtied for line endings only.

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
- The baseline had 3 failures, all in `CompilerErrorLookupHelperTests` (also in the trial).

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
| path | `RoslynSentinel.Common/LineEndings/EditorConfigEolReader.cs` | exists |

## Steps

All depend on `plan_pwm_extract_drift_status_candidates.md` being closed. Run mode: Direct, three sequential slices,
all `implementer-senior` (over the Haiku tier limits). Trial code is a reference, not a source to copy blindly.
Defaults for every step: lower-risk option on a tie; unspecified behaviour is a RESCOPE.

| Step | Content | Files | Effort |
| --- | --- | --- | --- |
| 1 | file-system seam, disk behaviour unchanged | about 14 | M |
| 2 | in-memory double and test fixes | about 14 | M |
| 3 | disk-access ratchet and docs | about 6 | S |

### Step 1 - File-system seam
- Files: `RoslynSentinel.Common/Paths/IFileSystem.cs` (new), `Common/LineEndings/EditorConfigEolReader.cs` (current
  path if phase 6c moved it); in `Engines.Core.Workspace`: `PersistentWorkspaceManager`, `WriteChokepoint`,
  `DocumentFolder`, `FileBaseline`, `EolPrePass`, `WorkspaceKernel`, `WorkspaceLoadTracker`, `WorkspaceFileContent`,
  `StructuralBaselineRecorder`, and `WorkspaceDriftTracker`, `WorkspaceStatusReporter` (from the drift plan);
  `RoslynSentinel.Tests/PersistentWorkspaceManagerApiSnapshotTests.cs`;
  `RoslynSentinel.Tests.Common/WorkspaceWatcherFoldTests.cs`.
- Depends on: the drift and status plan
- Effect: text-neutral
- Change:
  - `public interface IFileSystem` in `RoslynSentinel.Common.Paths`: `FileExists`, `ReadAllTextAsync`,
    `ReadAllTextIfExistsAsync`, `ReadAllTextUnlockedAsync`, `ReadAllTextShared`, `HasUtf8Bom`, `GetLastWriteTimeUtc`,
    `WriteAllTextAsync`, `DeleteAsync`, `WriteLockRoot(string?)`, `OnSolutionInjected(Solution)` (true when the
    solution counts as loaded). `public sealed class DiskFileSystem` with a static `Instance`: `FileIoHelper` calls
    under the path lock, the shared read and BOM probe moved from `WorkspaceFileContent`, `WriteLockRoot` returns its
    argument, `OnSolutionInjected` returns false. Signatures: the trial's `IFileSystem.cs`.
  - PWM constructor: last parameter `IFileSystem? fileSystem = null`, passed to the kernel, folder, baseline, EOL
    pre-pass, chokepoint, drift and status objects. `SetTestSolution` calls `OnSolutionInjected` and, when true,
    `WorkspaceLoadTracker.MarkInjectedSolutionLoaded()` (new).
  - Route through it: `CapturePreImagesAsync`, `RecordBomState`, `ApplyDeletesAsync`, `WriteFilesAsync`,
    `RollbackAsync`; `SyncFileFromDiskIfStaleAsync`, `ApplyInMemoryDocumentUpdatesAsync`; `IsOwnWriteEcho`;
    `ResolveEol` and the EOL pre-pass (`EditorConfigEolReader.Read(path, fileSystem)`; keep the one-argument overload);
    `RegisterOwnWrites`, `IsTrackedDocumentUnchangedOnDisk`, `GetContentExternalFileChangesAsync`,
    `GetWorkspaceStatus`; `WorkspaceKernel.WriteLockRoot`; `StructuralBaselineRecorder`'s two removed helpers call
    `DiskFileSystem.Instance`.
  - Delete `WorkspaceFileContent.ReadAllTextShared` and `HasUtf8BomAsync`.
  - Snapshot: the constructor row. Add T6.
- Done when: `Build` 0 errors; T6, `PersistentWorkspaceManagerApiSnapshotTests`, `WorkspaceWatcherFoldTests`,
  `WriteChokepointGuardrailTests`, `StaleReadGuardTests`, `CreateFileDeleteFileTests`, `WorkspaceResolveEolTests` pass.
- Defaults: no `if (in memory)` branch outside the two file-system classes; no log or error text change.
- Effort: M

### Step 2 - In-memory double
- Files: `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`, `Fakes/InMemoryFileSystem.cs` (new),
  `RoslynSentinel.Tests/FakeWorkspaceManagerFileSystemTests.cs` (new), `Tests.Ratchets/RealWorkspaceManagerRatchetTests.cs`,
  the golden that `WireGoldenTests.Responses_MatchTheGoldens` names, and the test files under "Test fixes".
- Depends on: 1
- Effect: the double runs the real write path; one wire golden gains a finding and a `ReadFile` hint
- Change:
  - `public sealed class InMemoryFileSystem : IFileSystem`: the injected solution's documents read on demand, plus
    writes and remembered deletes; keys compared with `PathComparison.Comparer`; a BOM is kept as a flag, not in the
    text; `.editorconfig` falls through to disk; `WriteLockRoot` returns null; `OnSolutionInjected` resets and returns
    true.
  - `FakeWorkspaceManager` holds `new PersistentWorkspaceManager(..., fileSystem: ...)` and delegates, adding
    `ReadStoredText(path)`. It keeps only: the test controls (access mode, `RejectedWriteAttempts`, `BeforeApply`,
    `ApplyException`, `ApplyOtherData`, `LastRollbackOnPartialFailure`, rate-limit switch, `OnSolutionRead`,
    `LoadState`, `LoadStatusOverride`, `ExternalFileChanges`, `StaleDocumentCount`); the read members, so
    `OnSolutionRead` sees every read; `GetSolutionRoot` (it also reads `CurrentSolution.FilePath`);
    `LoadSolutionAsync` (never loads); the members that throw `NotImplementedException`.
  - Ratchet: add the double to the allowed list with its reason (Q13).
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
    - Add T1-T5.
- Done when: `Build` 0 errors; T1-T5 and every test project that constructs the double pass (run per project, one at a
  time); run times noted against the trial's.
- Defaults: no edit to a test that only constructs the double; a new failure outside the groups above is a RESCOPE; do
  not use `ROSLYNSENTINEL_UPDATE_WIRE_GOLDENS`.
- Effort: M

### Step 3 - Ratchet and docs
- Files: `RoslynSentinel.Tests.Server/WorkspaceDiskAccessRatchetTests.cs` (new),
  `docs/known-workspace-disk-access.txt` (new, generated), `WholeFileWriteService`, `WorkspaceFileEditService`,
  `reference_design_review_checklist.md` (item 9), `reference_architecture_map.md`.
- Depends on: 2
- Effect: text-neutral
- Change: T7 and T8, comparing with `RatchetBaselineFile` as `ToolReturnShapeRatchetTests.Scan_MatchesBaseline` does;
  one baseline line per direct `File.`, `Directory.`, `FileIoHelper.` or `new FileStream` call in
  `Engines.Core.Workspace` (`<file> | <call>`), comments skipped. `// TODO:` on the two services' direct disk calls
  plus one INBOX line. Item 9 and the map say the double is the real manager over an in-memory file system.
- Done when: `Build` 0 errors; T7, T8 pass.
- Defaults: the scan is textual; no analyzer.
- Effort: S

## Tests (phase 6, 2026-12-24)

| # | Test | Behaviour | Fixture and asserts | Pass when |
| --- | --- | --- | --- | --- |
| T1 | `FakeWorkspaceManagerFileSystemTests.Apply_WritesNothingToDisk` | no disk I/O, no write lock | document under a temp directory that does not exist; apply | the directory still does not exist; `ReadStoredText` is the new text |
| T2 | `...FileSystemTests.Delete_IsRememberedOverTheSeededDocument` | deletes | delete a seeded document | `ReadStoredText` is null |
| T3 | `...FileSystemTests.Apply_ToALinkedFile_UpdatesEveryDocument` | the real write path (the old fake updated one) | one path in two projects | both documents hold the new text |
| T4 | `...FileSystemTests.SetTestSolution_ReportsLoaded` | injected solution | read `SolutionLoadStatus` | `Loaded` |
| T5 | `...FileSystemTests.Write_WithByteOrderMark_KeepsTheMark` | BOM parity | write with a BOM encoding | `HasUtf8Bom` true, text has no mark |
| T6 | `WorkspaceWatcherFoldTests.SetTestSolution_OnDisk_DoesNotReportLoaded` | disk behaviour unchanged | existing real-manager fixture | status is not `Loaded` |
| T7 | `WorkspaceDiskAccessRatchetTests.DirectDiskCalls_MatchBaseline` | Q12 | source scan | no drift |
| T8 | `WorkspaceDiskAccessRatchetTests.Scan_ReportsEachCallForm` | the scan itself | a synthetic source with each call form | each is listed, a commented one is not |

T1-T5 run in-process on the double. T6 needs the real manager and sits in a file the ratchet already allows. Baseline:
0 failures (`CompilerErrorLookupHelperTests` failed 3 times in the trial's pre-change run; re-check before step 1). No
tool schema or description change.

## Out of scope

- `plan_pwm_extract_drift_status_candidates.md` (APPROVED, 3bda8fb575). It runs before this plan.
- Operation JSON written to `%TEMP%` by `OperationBlobWriter` (INBOX).
- The existing suite load-timeout flakes from real solution loads (INBOX).

## Risks and open decisions

- No open questions.
- Unverified: the Q9 and Q10 fixes were run on samples, not on all 31 tests together, and no all-project rerun has
  been done with every fix.
- Before approval: re-ground on the code after the drift and status plan lands.
- Overlap: `plan_apply_changes_result_outcome.md` (draft) may change how write refusals are returned.
- Update at finalization: the proposal's Status and the TODO.md line.
