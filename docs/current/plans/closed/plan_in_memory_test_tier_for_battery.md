# Plan: Move engine-correctness Battery tests onto an in-memory workspace tier

**Status:** CLOSED 2026-12-20. Core work done; leftover candidates tracked in TODO.md.

History (last state before closing, dated 2026-10-02): Step 0 complete 2026-10-25 (leftovers closed, full suite triaged; see Step 0). Step 1 slices A-D and the Step 2 re-measure done 2026-10-25 (see Step 2); remaining candidates are listed there. Step 0 landed: commit 5bc79a1 (fakes, `DiskWriteRoundTripTests`, `ModifyModifierBatchTests`) plus a second commit for the batch-edit fixes and the converted `ModifyAttributeBatchTests`/`ModifyBaseTypeBatchTests` (Build 0 errors, 48/48 batch tests pass). Step 1 mostly done; Step 2 measured once (see below). 2026-10-17: PreviewInstanceMoveCallSitesTests is no longer parked - its tests were already in-memory and the shared disk `SetUp` was removed (23.8 s -> 11.2 s filtered). Next: scan the other slow fixtures for shared `[SetUp]` disk cost before converting them, then re-measure Battery.Basic (Step 2).

## Problem
Battery.Basic was the slowest project. Test-level parallelism (commit 3037e5b) fixed serialization, leaving it CPU-bound:
933 test-seconds, 78 s wall on 16 cores. Most tests check engine/tool code-correctness but each pays for a
temp directory, MSBuild load and real disk write through `PersistentWorkspaceManager` (drift, ledger, operation
blobs). Disk-level concerns (BOM, line endings, watcher, drift, undo, path case) should be owned by a few dedicated
tests, not re-exercised by every test.

## Decision
Two tiers:
- **In-memory tier (most tests):** `InMemoryWorkspace.Create((relPath, source)...)` over `FakeWorkspaceManager`
  (Roslyn `AdhocWorkspace`; apply updates the in-memory `CurrentSolution` and returns `PreImages`). The real tool
  classes, validation and compile gate run unchanged. Marked `[Parallelizable(ParallelScope.All)]`.
- **Disk tier (small):** `DiskWriteRoundTrip` helper + `DiskWriteRoundTripTests` push text through `FileIoHelper`
  into a temp file and assert raw bytes (CRLF/LF/mixed preserved, no BOM added, UTF-8 round trip). Other real-disk
  tests (watcher, drift, undo, path-case, subprocess) stay on `TestSolutionFixture`.

## Execution rules
- Build 0 errors before any commit; stage files explicitly via `Git(scope: listed)`; Co-Authored-By trailer.
- Run `RunTest` calls sequentially, never two at once: they contend on the build and cause false 5-minute
  full-build timeouts (seen once: `RunFullBuildAsync_CalledTwiceWithObsoleteCallSite_...`; passed alone).
- In-memory projects need a global-usings document (the helper adds `GlobalUsings.InMemory.cs`) or the compile
  gate rejects `[Serializable]`, `Task`, etc. `PathOf` uses `Path.GetFullPath` because
  `DocumentLookup` is not separator-insensitive.
- Dog-fooding applies (CLAUDE.md). New files: `WriteFile(operation: CreateFile)`; `CreateFile` only scaffolds a type.
- Baseline: 3 known `RoslynSentinel.Tests` failures (`Scope_DoesNotLeakIntoConcurrentUnscopedWorkAsync`,
  `ExcludeTools_ClassThatKeepsItsPrefix_IsRemovedByShortenedName`,
  `IncludeTools_ShortenedPrefixedClassName_ActivatesThePrefixedClass`) - assumed pre-existing, not proven against a baseline run.

## Steps

### Step 0 - Land the in-flight work
- Done (second commit): `ModifyAttributeBatchTests.cs` and `ModifyBaseTypeBatchTests.cs` converted to in-memory, plus the
  subagent's fixes in `Common/{BatchTypes,RoslynFormattingHelper,ToolParams}.cs`, new `Common/ReplaceNodesResult.cs`,
  `Engines.Basic/MemberRefactoringEngine.cs`, new `Engines.Basic/BaseTypeTextEditBuilder.cs`,
  `Tools.Basic/{RefactoringStructuralService,RefactoringStructuralTools}.cs`: ModifyBaseType batch applies as text spans
  (overlap -> `CannotEdit` naming both edits), `ReplaceNodesFormattedAsync` returns `ReplaceNodesResult` with
  `UnlocatedNodes` (modifier batch refuses to write when a node is unlocated), and `attribute` is an alias for
  `existingAttribute` (add/replace/remove, singular and batch; conflicting values rejected naming both).
- Leftovers closed 2026-10-25: the modifier-batch unlocated-node error path is covered only by a helper-level test
  (no tool-level test possible). The single-edit `ModifyAttribute(action: remove)` on a type-level target works:
  `RemoveAttributeAsync` has a type-candidate fallback and a new in-memory test passes, so the earlier "target not
  found" report was stale. Added tests: exact-text assertions for the `attribute` alias (add/replace/remove, singular
  and batch), a conflicting `attribute` vs `existingAttribute` rejection, and a tool-level overlapping base-type
  batch test (both edits named, file unchanged). Mutation checks for these were by reasoning from the asserted text
  (guarded points: type-candidate fallback in `RemoveAttributeAsync`, alias mapping and conflict check in
  `ModifyAttributeTool`, overlap rejection in `AttributeTextEditBuilder.TryApply`); no real mutation run.
- Verified 2026-10-25: Build 0 errors; `ModifyAttributeBatchTests|ModifyBaseTypeBatchTests` 47/47. Full solution suite:
  6246 tests, 6209 passed, 29 skipped, 8 failed, none caused by this work (triage: EOL working-tree normalization 83c817c8
  for `CrlfAndLfInput_DifferOnlyByInsertedPrefixesAsync` and `Apply_AddsClassAndMethodLevel_RemovesStaleMarked_KeepsHandWritten`;
  c33aeec8 for `RawFormatterCalls_AreOnlyInTheAllowlist` (two `NormalizeWhitespace` calls in `AlignPartialDeclaration`);
  36e51f0c for the two `CoreSurface_TotalSchemaSize_IsWithinBudget` cases (29229 vs 29000); flaky/env for
  `CheckPackageInconsistencyAsync_InMemorySolution_ReturnsNonNull` and `LaterCommitTouchingOnlyDocs_IsNotStale`; unknown,
  likely pre-existing, for `RealRun_FilenameCollisionWithGeneratorHelper_...`). Hypotheses, not re-run on an earlier checkout.
- Change (landed in 830337cf, verified above): `ApplyBaseTypeBatchAsync` applies spans against the original snapshot,
  `ReplaceNodesFormattedAsync` surfaces unlocated nodes, and `attribute` aliases `existingAttribute`.
- Done when: Build 0 errors; `RunTest` Battery.Basic filtered to `ModifyAttributeBatchTests|ModifyModifierBatchTests|ModifyBaseTypeBatchTests`
  and `RoslynSentinel.Tests` filtered to `DiskWriteRoundTripTests` pass; then commit the listed files.

### Step 1 - Classify and convert the rest of the slow tests
- Files: remaining slow Battery.Basic fixtures. Earlier classification found ~65 slow tests, of which ~33 are done;
  ~26 more are convertible (`ReplaceSnippet`, `ApplyDiff` size guard, `InsertAfter` EOL, `AddMember`, preview candidates,
  `MoveMember`). The rest genuinely need disk (BOM, EOL on real files, watcher, drift, undo, path-case, subprocess).
- Change: write the classification table (test -> in-memory | disk) into a finding/reference doc; convert the in-memory ones
  with the pattern in `ModifyAttributeBatchTests.cs` (`InMemoryWorkspace.Create`, `workspace.PathOf`, `workspace.ReadText`,
  static `BuildTools(workspace.Manager)`). Tests that asserted BOM/EOL via disk move to `DiskWriteRoundTripTests` or stay on disk.
- Done when: converted fixtures pass; for each, a quick mutation check shows the in-memory test still fails on the original bug.

### Step 2 - Re-measure
- Change: run Battery.Basic alone (no concurrent RunTest) and compare to baseline. Measured after the pilot:
  382/382 pass, 1m20 (80 s) wall alone - no wall gain yet because only 33 tests were converted. After the tiptoe
  conversions (ReplaceSnippetBatch/ErrorCode/SizeGuard, MemberSingleDeclaration, MemberInsertAfterEol; 22 more tests;
  commits 39be3d3, c4865a4, 8042edf, 8fa4c6c): 397 pass, 6 skip, 1m04 test duration alone (baseline 1m10) - small gain,
  the remaining cost is the disk-bound fixtures. Classification: docs/current/findings/closed/finding_battery_basic_slow_test_classification.md.
  Parked: ApplyDiffSizeGuardTests (guard reads old content from real disk), PreviewInstanceMoveCallSitesTests (897 lines,
  shared SetUp, ledger and cross-project tests). Check for flakiness (several runs); `NonParallelizable`
  global-exclusion semantics are unverified.
- Slices 2026-10-25 (scan: ranked fixtures; commits eabdf209, fb502ddd, e8b9356d, e1ff22da, 708e0265):
  MutatingToolRejectionMessageTests 40.7 s -> 9.6 s (3 tests); ListSolutionItemsAllTests 11.3 -> 9.3 s (2 of 3; the
  two-project test stays on disk, InMemoryWorkspace holds one project); SemanticFindReplace + NamedArguments tool
  tests 32.1 -> 11.7 s (11 tests, one Apply smoke per tool on disk, redundant first LoadSolution removed);
  ApplyDiffSizeGuardTests in-memory (6 tests incl. two disk-fallback, 9.7 s project run) after ApplyDiffTool began
  reading the committed workspace document via `ExistingTextReader` (disk only outside the solution; stale
  workspace and drift still refuse the write; `ExistingTextReader.cs` is LF-only, see plan_eol_policy step 7);
  GitToolsSmokeTests 158 tests 23.2 -> 16.3 s (shared template repo copied per test); BatteryTwentyTests 77 tests
  15.4 -> ~11.4 s (4 DeleteUnusedSymbol tests in-memory, leak guard removed; stays [NonParallelizable] because
  `[SetUp]` fields are shared - ~70 tests would need per-test locals).
- Measured 2026-10-25 after those slices (each project alone): RoslynSentinel.Tests.Battery.Basic 179 tests, 17.6 s;
  RoslynSentinel.Tests.Tools.Basic 1245 tests, 2m42 (2m46 before slice D). Not comparable with the 1m04 figure above:
  the Battery fixtures have since moved between projects. Only failure in each is the known EOL one
  (CrlfAndLfInput_DifferOnlyByInsertedPrefixesAsync / Apply_AddsClassAndMethodLevel_...). The wall time is now
  dominated by fixtures that need disk: PathCaseLookupRegressionTests (18 tests, ~95 s in the old trx), RunTestTests
  (spawns dotnet test), GitToolsSmokeTests (git subprocesses), CreateFileDeleteFileTests (32 tests, mixed), the
  Server-project filter fixtures. Flakiness: slices were each run twice or more with no flake seen.
- Remaining candidates (not done): CreateFileDeleteFileTests basics (M/L), RunTestTests 4-5 tests (S), BuildEngineTests
  zero-project tests, Server LargeResultOffload/OrientationBreaker filter fixtures (M/L, different project),
  BatteryTwentyTests per-test locals to allow parallel scope, redundant first LoadSolution in EolInheritanceTests.
- Done when: wall time and test-seconds recorded in this doc (done 2026-10-25).

### Step 3 - Optional follow-ups
- `scripts/Get-TestSlowest.ps1` to list slowest tests from the trx.
- Cap workers in `Test-Parallel.ps1` (step 4 of the original speed plan).
- Tiered test protocol: omit Battery.*/ModelEval.* during incremental work; run them when a batch is complete.
- Confirm the 3 `RoslynSentinel.Tests` baseline failures against a clean run.
- Disk-tier coverage gaps: `PersistentWorkspaceManager.ApplyProposedChangesAsync` BOM-preservation on an existing BOM file
  (only `FileIoHelper` is covered so far).

## Out of scope
- Rewriting disk-specific tests (watcher, drift, undo, path-case) onto the fake.
- Changing production apply behavior.

## Risks and open decisions
- The remaining Battery.Basic cost being per-test workspace setup is a hypothesis; never timed in isolation.
- Header comment in `InMemoryWorkspace.cs` references `DiskWriteRoundTrip`; that helper now exists in `RoslynSentinel.Tests/DiskWriteRoundTripTests.cs` (verify the comment's wording still fits).

## See also

- [proposal_battery_test_reorganisation_in_memory_and_shared_sources.md](../../proposals/closed/proposal_battery_test_reorganisation_in_memory_and_shared_sources.md) - continues this plan: classifies the Battery fixtures, adds WorkspaceAccess to the fake, plans topic classes and shared sources.
