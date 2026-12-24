# Finding: the Tools.Basic test process stalls under load, and most heavy tool tests need no disk load

**Status:** FIXED 2026-12-05 (closed in the 2026-12-24 doc cleanup). The cause (concurrent MSBuild loads exhausting the thread pool) was fixed by a higher test-process thread-pool minimum, b46a9c7b (plan_test_workspace_fake_migration_remainder D9, IMPLEMENTED 2026-12-05; `ThreadPoolMinimumTests`).

Earlier status: OPEN 2026-12-04. Stall cause identified (see "RESULT"); fix not chosen. Design state: [plan_test_workspace_fake_migration_remainder](../../plans/closed/plan_test_workspace_fake_migration_remainder.md).

## Context
Gathered while designing the remainder of the test-workspace migration (session `roslynsentinel-fa`, id `f67c0b8f`).
Sources: stored TRX under `C:\tmp\rs-testtrees\_results\`, roslynsentinel-21's concurrency probe under
`<scratch>\plan_design_concurrent_runtest\` (`<scratch>` = `..\RoslynSentinel-ScratchDir`), the owner's profile
`<scratch>\Profiler\Report-a7bca1fc0fa041f0.diagsession`, and source reads. Machine: 40 logical processors, 64 GB, VM.

## What is broken

### Under load the whole Tools.Basic testhost stops finishing tests
Probe runs at commit `3b3b3b11` (predates the 2026-12-04 migration commits):

| Run (results folder) | Suite wall s | All test-s | Tools.Basic wall/test-s | Tools.Basic tests >=30 s | Early gaps with no completion |
|---|---|---|---|---|---|
| BASE, sequential (`_results\3b3b3b11-20261204-002237-34844`) | 1351 | 9989 | 280/3144 | 11 (tail) | none |
| P1, all 14 at once, 40 workers (`results\P1-uncapped`) | 391 | 15794 | 389/6894 | 61 | 21 s at t=26, 47 s at t=51 |
| P2, all at once, 4 NUnit workers (`results\P2-uncapped-w4`) | 564 | - | - | 0 | none |
| P3, cap 4 (`results\P3-cap4-lpt`; order arg ignored) | 474 | - | - | 12 | none |
| P4, cap 4 longest first (`results\P4-cap4-lpt`) | 432-435 | 14299 | 380/6893 | 56 | 40 s at t=24, 17 s at t=65 |

- In P4, 43 tests over 30 s (RunTestTests excluded) = 2875 test-s of a 3749 test-s rise over 243 fixtures. They start
  between t=7 and t=92 and mostly end in clusters. Trivial tests are caught too (0.1-1.2 s alone, 42-69 s in P4:
  `TestCategoryTaggingToolTests.ReportProject_Unknown_*`, `TestCategoryApplyProjectsTests`, `DocCloseTests`).
- Completions per 5 s window in P4: 853 at t=5, 379 at 10, 19 at 15, 27 at 20, none from 25 to 55.
- `Tests.Basic` and `Tests.Server` show no tests >=30 s and no gaps in any run.
- Fixture test-s BASE to P4: CreateFileDeleteFile 290 to 1177, RunTest 723 to 885, SFR Construction 101 to 195,
  UndoChange 67 to 159, SearchMode 151 to 223; MoveFile* and PathCaseLookup only +5-15%. Many fixtures gain +75 to +95 s.
- Other projects inflate far less (Git +6 to +18%, Server +19 to +34% test-s).
- Owner's view (Task Manager, `RunTest` scope=solution): high CPU first, then a long low-CPU tail. Owner profile of
  Tools.Basic (5:37 under instrumentation): busy to about 75 s, low to 1:52, near idle after; machine at 5% at 5:00.

### History of full runs
Stored unfiltered runs from 2026-11-12: suite wall 991-1598 s, no upward trend. Git tests left Tools.Basic for
`Tests.Git*` about 2026-11-25 (Tools.Basic wall about 1200 to 270 s); the Git projects now take 423-697 s with 1410
tests. Runs before the libgit2 work are not stored, so "faster before git was integrated" cannot be tested.
Nightly `73bb7324` (HEAD minus one): suite 991 s; Tools.Basic 239, Git 291, Git.ProcessState 179, Server 94. Projects
run one at a time there. In Tools.Basic the last to finish are process-spawning fixtures and two reload fixtures.

### Heavy Tools.Basic fixtures (nightly `73bb7324`, tests / test-s)
RunTest 24/649, CreateFileDeleteFile 56/299, SearchMode 40/140, CreateProjectOwnWrites 8/98 (spawns dotnet),
PathCaseLookup 18/73, MoveFileCopyAndObsolete 12/69, MoveFileSet 16/65, SFR Construction 18/63, DocTrailerEngine 26/60,
SFR NullForgiving 14/56, UndoChange 14/52, UndoChangeCreatedAndValidation 9/52, MoveFile 18/51,
UndoChangeConcurrentEdit 10/49, EolInheritance 6/47, WorkspaceDebounceReload 9/46, LoadSolutionForceReloadRestore
9+1/41+25, EditEffect SolutionSwitch/DeleteFile/SeedAtLoad/Undo 5/5/2/3 = 39/30/27/21, SolutionLoadStatus 9/25.

### The instrumentation profile is mostly misleading
- Tests it shows at 36-176 s take 0.00-0.15 s in unprofiled runs (mostly exception-asserting tests; likely the method
  exit is not recorded, inference). Ignore rows whose max equals their total.
- `GitBackendWarmup.RunRepoProbeAsync` 734 s self is the same kind of artefact: the probe's work is
  `Repository.Discover`, 1.75 s over 409 calls (about 4 ms, no git spawn). It runs after every load
  (`PersistentWorkspaceManager.cs:913`).
- Looks real: `Process.WaitForExit` 527 calls, 74 s, minimum 107 ms; `GitTestRepo.ReadOnDedicatedThread` 1054 calls;
  `PersistentWorkspaceManager.LoadSolutionAsync` 408+245 calls, about 91 s total.
- The `.diagsession` is a zip of binary data, unreadable without VS tooling; call-tree exports work.

## Root cause
Not traced. Leading hypothesis: .NET thread-pool starvation in the testhost from blocking calls on pool threads
(needs many NUnit workers plus outside load: P2 with 4 workers never stalls). Not ruled out: a process-wide lock, GC,
antivirus on `%TEMP%`. No project sets any thread-pool option. Related: commit `e8a0e6af` ("Starvation is suspected,
not proven") moved `GitTestRepo` pipe reads to dedicated threads; INBOX 2026-12-04 14:00 on `ChildProcessCapture`.

Owner hypothesis (2026-12-04): something in `PersistentWorkspaceManager` (debounce, reload, lock waits). Source
check: its locks are per instance (`_solutionLock`, `:43`) or per solution root (`CrossProcessWriteLock`), so they
cannot by themselves stop unrelated tests; the only static one is `MsBuildRegistrationLock` (`:352`, `:392`). Indirect
routes to check in the stacks: the sync wait `ResolveFromWire` (`:3393`,
`WaitForLoadAsync(...).GetAwaiter().GetResult()`), watcher and debounce callbacks on pool threads
(`OnDebounceTimerElapsed` holds `_solutionLock` while waiting for the write lock, `:1556`), and managers a test never
disposes reloading in the background (unchecked).

Experiment (started 2026-12-04, owner approved, `dotnet-stack` 10.0.750501 installed globally):
- `DOTNET_ThreadPool_ForceMinWorkerThreads` is read as HEX: `C8` gives min 200 (verified; `200` gives 512).
- Arm A: P4 shape at HEAD `e8a0e6af`. Arm B: the same with min worker threads 200. Stacks via
  `dotnet-stack report -p <testhost pid>` during the stall window.
- Scripts and output: `<scratch>\plan_design_fake_migration\`.

### First stall capture (arm A1-baseline, HEAD e8a0e6af, 2026-12-04)
- Counts: disk-solution creations or loads in test code, `Tools.Basic` 442 text matches against 12 in `Tests.Basic`;
  process or git helper references 62 against 7.
- `samples.csv`: from about t=31 to t=91 s the testhost's CPU rises only 81 to 90 s (about 0.15 core) and its thread
  count is flat or falling (124 to 100): stalled, not busy, and the pool is not adding threads.
- `dotnet-stack` at t=40-75: 35 + 4 thread-pool threads inside `Kernel32.ReadFile` through `RandomAccess.ReadAtOffset`
  and `AsyncOverSyncWithIoCancellation` (an async read on a synchronous handle, such as a redirected child-process
  pipe, blocking one pool thread each; 39 against a pool minimum of 40). No RoslynSentinel frame on them.
  About 31 NUnit workers wait on async tests; 4 threads sit in nested `Parallel.ForEach` in `GitTestRepo.CopyRepo`.
  At t=30 and 40 there were also 20 IDLE pool threads, so at those moments queued work was not waiting for a thread.
- Hypothesis (not verified): the reads do not complete because their pipes do not reach end of file, for example a
  concurrently started or long-lived child process holding an inherited write handle (compare the INBOX 2026-12-04
  02:30 error "stdout/stderr did not reach EOF within 10s after the process exited"). If so, raising the pool minimum
  (arm B) will not remove the stall. `Watch-Children.ps1` (`results\children.csv`) records child processes to check.

  Caveat (from general .NET knowledge, not verified here): `Process.Start` serializes pipe creation and process
  creation within one process, so two `Process.Start` calls should not inherit each other's pipes; a holder would
  more likely be a grandchild (git helpers, MSBuild build host or build server) or a child that is simply still alive.

### Profile row `NUnit.Framework.Assume.That(bool, ...)` 176 s
Only `KillOnCloseJob_NonWindows_ProcessWideAssignIsNoOp` (`KillOnCloseJobTests.cs:115`) uses that overload (the
Windows test at `:99` uses the constraint overload). On Windows it throws on its first line, so it starts no process
and takes milliseconds (owner confirmed in isolation; 0.02 s skipped in nightly). The 176 s is the instrumentation
artefact described above.

### Timeline from transcripts (92 unfiltered solution `RunTest` calls)
`<scratch>\plan_design_fake_migration\results\runtest_history.csv` (script `Get-RunTestHistory.ps1`; elapsed =
call to result, build included; sequential projects). After 2026-11-25 use the stored results.

| Dates (UTC) | Tests | Typical s | Slow outliers s |
|---|---|---|---|
| 10-11 to 10-12 | 3790-3920 | 292-326 | none |
| 10-15 | 4470 | 318-326 | none |
| 10-21 | 5540 | 380 | 649 |
| 11-05 to 11-06 | 6520-7220 | 527-680 | none |
| 11-07 to 11-10 03:39 (all before `abc4152e`) | 7290-7860 | 580-690 | 1182, 879, 899, 943, 939, 1217, 1236, 1669 |
| 11-12 to 11-24 (stored results) | 8900-12300 | 1230-1400 | 900 low, 1990-2000 high |
| 11-25 to 12-04 (stored results) | 12500-13340 | 1060-1450 | 1672 |

- Intermittent runs at about twice the normal time with the same test count start 2026-11-07, BEFORE the
  `LibGit2Sharp` package (`abc4152e`, 2026-11-10 22:32 UTC): 596 s then 1182 s at 7373/7384 tests on 11-07.
- The 11-09 08:01 run (1217 s, incomplete) already reports "stdout/stderr did not reach EOF within 2s after the
  process exited (a grandchild may hold t...".
- Confound: other sessions running builds or tests at the same time are not recorded.

## RESULT: concurrent MSBuild loads exhaust the thread pool (2026-12-04, HEAD e8a0e6af)

Arms (4 projects at once, longest first; `<scratch>\plan_design_fake_migration\results\<arm>`):

| Arm | Suite test s | Tools.Basic wall | Tools.Basic test-s | Tests >=30 s | Early freeze |
|---|---|---|---|---|---|
| A1 baseline | 416 | 381 | 7012 | 53 | 62 s at t=28 |
| B1 min threads 200 | 401 | 324 | 4211 | 17 | none |
| A2 baseline | 403 | 371 | 6594 | 57 | 51 s at t=25 |
| B2 min threads 200 | 391 | 311 | 3864 | 15 | none |

Mechanism:
- Each `MSBuildWorkspace` load starts a BuildHost process with stdin, stdout and stderr redirected and calls
  `BeginOutputReadLine` and `BeginErrorReadLine` (decompiled `Microsoft.CodeAnalysis.Workspaces.MSBuild` 5.12.0
  `BuildHostProcessManager`, lines 190-191 and 711-713; the manager is disposed at the end of the load). On Windows an
  async read of a redirected pipe is a blocking `ReadFile` on a pool thread, held while the process lives.
- During the stall (arm A2, t=26-60) the testhost has 26 BuildHost children, using no CPU, and no git or dotnet
  children; 39-40 pool threads are inside that blocking read, equal to the pool minimum of 40 (the logical
  processor count). The loads need pool threads for their continuations, so they cannot finish and release the
  BuildHosts.
- With the minimum at 200, 56-84 blocking reads are in flight and nothing freezes.
- So about 20 concurrent solution loads in one process stall it. `Tools.Basic` runs many disk loads on 40 NUnit
  workers; `Tests.Basic` does not.
- Superseded: the earlier idea that pipes never reach end of file. The reads are normal; there is no thread for the
  work that would end them. The Git processes are not the blockers.
- The `RunAsync_RootExitsWhileGrandchildHoldsPipe_*` failure appeared in both baseline arms and neither raised arm.
- Production: the server loads one solution at a time, so it is not expected to hit this (not tested).

Fix options (not chosen): raise the testhost's minimum threads (test projects only); cap concurrent solution loads
process-wide (in `PersistentWorkspaceManager` or the test helper); remove the disk loads (plan D5).

## History 11-05 to 11-13 (explore-tier2, 2026-12-04; corrects the transcript timeline above)
- The intermittent doubling was NOT new on 11-07 and is not the BuildHost stall: full-build tests hung until
  `BuildEngine`'s 5-minute timeout (+about 300 s per hang: one hang 880-940 s, two 1180-1240 s). Seen first
  10-21 14:33 (`e6246b40`); literal timeout text 11-04; none after `ef4301b6` (11-10 08:29, wait on process exit,
  not pipe EOF). The 11-09 08:01 run was slow for this reason; the CSV `incomplete` flag is likely a false positive.
- The higher typical time from 11-12 is `Tools.Basic` growth: 1831 tests/331 s (11-10), 2657/564 s (11-12),
  3233/818 s (11-13), mostly a one-at-a-time tail of git parity tests added by the libgit2 migration (moved to
  `Tests.Git*` about 11-25). Concurrent worktree runs explain 1300-2340 s. Other projects stayed flat.
- No assembly parallelism change in the window. Timing candidates if wanted: `ea7013e7`, `e3683471`, `a8dc8521`.
- Not analysed: whether the BuildHost stall occurred in those runs. Those transcript scans may have overlapped the
  later experiment arms; A1/B1 and A2/B2 agree.

## FIX APPLIED AND VERIFIED (2026-12-04, uncommitted at time of writing)
`Directory.Build.targets` sets `ThreadPoolMinThreads` 200 for test projects; guard test
`Tests.Tools.Basic/ThreadPoolMinimumTests.cs`. Two runs, 4 projects at once, no environment override:

| Run | Suite test s | Tools.Basic wall / test-s | Tests >=30 s | Early freeze | Failures |
|---|---|---|---|---|---|
| C1-property200 | 404 | 327 / 4393 | 15 | none | 0 of 13980 |
| C2-property200 | 383 | 305 / 3766 | 14 | none | 1: `ParityN1_Method` (Tests.Basic) |

`ParityN1_*` also failed in arms A1 and B1, before the change: a pre-existing intermittent, not investigated.

## Why it matters
Isolated and per-project speed-ups do not show in the full suite, and agents spend about 25 minutes per batch in
`RunTest`.

## Recommendation
Decided (see the plan, D1-D8): find the stall's cause first; remove disk loads from the heavy fixtures and then move
movable tool tests down; delete only fully covered tests; split large test projects after the cause is known.

## Heavy tool test classification (I4, 2026-12-04, HEAD e8a0e6af, read only, nothing run)
C = covered by a lower test, M = movable to engine/service, T = tool-level, U = unsure. Test-s under parallel load.

| Family | Tests C/M/T/U | Test-s C/M/T/U |
|---|---|---|
| CreateFileDeleteFile (56) | 5/13/37/1 | 22/75/193/10 |
| SearchMode (40) | 7/16/17/0 | 32/58/50/0 |
| SemanticFindReplace (37) | 13/14/10/0 | 36/45/40/0 |

- Writers/SFR are one-line forwarders: `WholeFileWriteTools.cs:27-119`, `WorkspaceTools.cs:199,326,376`,
  `SemanticFindReplaceTools.cs:43` to `Services.Basic` (`WholeFileWriteService.cs`, `WorkspaceFileEditService.cs`,
  `SemanticFindReplaceService.cs:37-237`). Search is NOT thin: dispatch, blank-query and misplaced-parameter errors,
  symbolKind note, mode routing and listing cap are in `WorkspaceReadNavigationTools.cs:127-302`.
- Lower test files: `Tests.Basic` EolChokepointConversionTests (EOL), ApplyDeleteValidationTests (ADV),
  NullForgivingRemoverTests (NFR), SemanticReplaceEngineTests (SRE), SemanticSearchEngineTests (SSE);
  `Tests.Advanced\BugFixTests` (BFT); `Tests.Tools.Advanced\BatteryTwentyTwoTests` (B22); `Tests\CompilerErrorLookupHelperTests` (CELH).
- Fixture need: no MSBuild load except the 7 `External*` watcher tests (48 test-s, they call no tool) and
  `CreateFileTool_ThenMemberAdd`. Others: fake/`InMemoryWorkspace`, or the real manager with `SetTestSolution` over a
  temp dir where disk bytes, EOL findings or blobs are asserted (unverified; undo and `Member` this way is a hypothesis).
- `replaceConstruction` has no engine-level test. No test covers misplaced `containingNamespace`, `lineBefore`, `lineAfter`.
- Roadmap Phase 5.2b (move `*Service` tests into new projects, `plan_roadmap_layering_and_project_splits.md:314-321`)
  has no plan yet.

CreateFileDeleteFile:
- C: DeleteFile_ExistingFile_Removes (ADV:82), CreateFileTool_EolCreatorUnderCrlf (EOL:76),
  ReplaceFile_UniformCrlf_NoFindings (EOL:235), WriteFile_RenamedField_OmitsTypoHint (CELH:462; deleting loses the
  WriteFile pass-through), WriteFile_TypoNoRename_KeepsHint (CELH:487).
- M: CreateFile_TxtInsideProjectFolder_NotValidated, DeleteFile_DriftedUnreadFile, DeleteFile_DriftedReadFile, the 7
  External* tests, CreateFileTool_EditorConfigCrlf_AutoMode, CreateFileTool_EditorConfigLf_AutoMode,
  MemberTool_AddTopLevelType_EolCreator.
- U: CreateFileTool_ThenMemberAdd. T: the other 37.
- Keep set: CsFileWithContent, CreateFileTool_WithTypeKindAndName (class, staticClass), CreateFileTool_AlreadyExists,
  ContentTogetherWithTypeKind, CsFileWithoutContentOrType, CsFileContentWithCompileError, Create_AliasOfCreateFile,
  Replace_AliasOfReplaceFile, NonCsFile_ThenReadFile, DeleteFile_ThenUndoChange, and the finding lifts
  (ReplaceFile_MixedPreImage, ApplyDiff_DiffFormat_Mixed, ApplyDiff_UnrecognizedHunkLine, ApplyUnifiedDiff_Mixed,
  MemberTool_MixedPreImage, DeleteUnusedSymbol_Mixed).

SearchMode:
- C: CallersMode_FindsCallerOfInterfaceMethod (BFT:1348, input differs), CallersMode_SnippetNameMismatch (BFT:1522),
  AttributeMode_FindsDecoratedType (SSE:117), AttributeMode_IncludeTestsFalse (B22:924),
  AttributeMode_HasAttribute_KeepsBoth (B22:1022), AttributeMode_AttributeOnlyInTestProject (B22:924),
  FindTypesByAttribute_AttributeOnlyInTestProject (B22:972).
- M: TextMode_ContextLines2/Omitted/AboveMax, ImplementationsMode_FindsImplementer,
  CallersMode_SnippetStartsAtReturnType, AttributeMode_HasAttribute_Spelling, AttributeMode_HasAttributeNoMatch,
  MethodMode_WithContainingType, ClassMode_Pipe_Exact, MethodMode_Pipe_Exact, ClassMode_Pipe_Substring,
  ClassMode_QueryWithoutPipe, DeclarationKind_ContainingTypeNoMatch (and the other `ListAll`/context cases to 16).
- T: the 17 parameter validation and tolerance tests. TextMode_WithIrrelevantParameter duplicates
  TextMode_WithSymbolKind; CallersMode_SnippetStartsAtReturnType duplicates FindsCaller's call.

SemanticFindReplace:
- Construction (18): all engine-movable (`SemanticReplaceEngine.ReplaceConstructionAsync`, planned in
  `ConstructionReplacer.PlanAsync`; `ManySkippedSites_Caps` to service `CapSkippedSites`) except T:
  ApplyThenUndoChange, ApplyWithNothingToRewrite, UnknownSymbol, MissingOperationParameter. No C.
- NullForgiving (14): C (NFR) PreviewWithZeroSites, ProjectFilter, FileFilter (3), ProjectAndFileFilter,
  NullableAnnotatedTarget, MethodSymbol, UnknownSymbol, UnknownProjectFilter (message details not all asserted below).
  T: Preview_ListsSites, Apply_MultiFile, ApplyWithZeroSites, ParameterValidation.
- Tool (5): T PreviewMode, ApplyMode; C (SRE) UnknownSymbol, UnsupportedSite, AliasRetarget.
- Keep set: PreviewMode, ApplyMode; construction Preview, Apply, ApplyWithNothingToRewrite, ManySkippedSites,
  ApplyThenUndoChange, MissingOperationParameter; null-forgiving Preview, Apply_MultiFile, ApplyWithZeroSites,
  ProjectAndFileFilter, ParameterValidation.

## Out of scope
Full per-file grounding of the source plan's leftovers: recorded in the plan's Grounding section.
