# Plan: settle the owner-decision TODO markers left by the 2026-12-23 marker run

**Status:** IMPLEMENTED 2026-12-24. Seven steps: 1: 189dbea36, 2: e43d6b250, 3: 268ba20cb, 4: d90a6582d, 5: a4e502099, 6: 25ce8f856, 7: 0ff56354b. As built: Step 6 adds the unserialized `UpliftBatchResult.WroteFiles`, so an inner run that wrote only review flags counts as a write; Step 7 tracks each requested name with its declaration in the set removal, and `MemberNameTarget` implements `IOperationSuccess` (ratchet).

## Problem

The overnight `todo-markers` run left markers that need an owner choice; see
[the finding](../../findings/finding_todo_markers_overnight_review_2026-12-23.md), "Needs your judgement".

Marker ids are the finding's, not always the bullet number of `docs/generated/todo_markers.md` at commit
`548a77766`: T4-T35 and T96-T107 are the same number, T72-T88 are bullet +1, T89(Git)-T91 are +2,
T112 is bullet 119, T134 and later are +8 counted in script order.

## Original intent

- **Goal:** settle the owner-decision markers in the finding. Each ends as a plan step, a plain `NOTE` or a deletion.
- **Non-goals:** `TODO SIGNAL-GAP` markers and the typed-facts group (owned by the session designing
  `plan_otherdata_payload_pruning.md`); P7 and phase 6d markers; markers recorded as planned or deferred
  (including T78 and T193).
- **It worked:** every marker in scope is gone, converted to a `NOTE`, or covered by a step of an approved plan.
- **Why:** so the remaining code TODOs are actionable work, not undecided questions.
- **Parent target:** none. CLAUDE.md "Mission" sets the triage: an unlikely edge case or an Advanced or
  Experimental tool gets a reported default, not a question.

## Decision

- 2026-12-23 Scope confirmed by the owner as written under "Original intent".
- 2026-12-23 T35 is in scope: it is a wording fix (`projectName` / `scopeName`), not a typed fact.
- 2026-12-24 Q1 (T27, T28): a cancelled batch that already wrote files returns its result with
  `StopReason` "cancelled", so the operation record of the applied files is kept. Narrows the 2026-10-21
  "cancellation propagates" decision for this case only.
- 2026-12-24 Q2 (T87, T88): make the post-write checks log through a required logger. Replaced by Q3.
- 2026-12-24 Probe (Q2, static): the write chokepoint converts every non-verbatim write to one line-ending
  style (`EolWritePolicy.TryComputeContentToWrite`, behaviour 2), so a mixed helper result cannot reach disk.
- 2026-12-24 Probe (Q1, static): `PropagateCancellationTokenCore` and `UpliftCallersCore` pass the request
  token to `WriteBatchBlobOrTripAsync`; those two record writes must take no token. A client that cancels
  is not expected to read the response; what survives is the operation record.
- 2026-12-24 Probe (T77, dry run): `Member(operation: remove, memberName: "RoslynFormattingHelper.CheckPostWriteInvariants", dryRun: true)`
  refuses NotFound. Confirmed.
- 2026-12-24 Q3 (T87, T88): delete the post-write check. No logger is added, the two `logger` parameters and
  `CheckPostWriteInvariants` go. Why: the line-ending half is redundant with the write chokepoint, the comment
  half checks what the helper itself copied, and 20 of 21 caller classes would need a new constructor parameter.
- 2026-12-24 Default, follows Q1 (T25): the bridge batch uses the same rule as the other batch loops.
- 2026-12-24 Default, follows Q1: `AsyncifyCore` also writes its record when the client cancels after writes.
  Without this, the new "throw when this batch wrote nothing" rule would lose an earlier phase's record.
- 2026-12-24 Default (T77): a `Type.` prefix that conflicts with the caller's `containerName` is not split, so
  the call ends NotFound. Splitting it would edit a member in the other type.
- 2026-12-24 Default (T74): plain `NOTE`, not deletion. The finding's reason to delete (the helper does not
  exist) is false: `SymbolNotFoundDetail.FindCandidatesAsync` exists.
- 2026-12-24 Grounding: T202's marker is already gone (commit 1893603d9).
- 2026-12-24 Default: each `NOTE` drops the follow-up its old marker asked for (unlikely cases, Advanced or
  Experimental tools, cleanups not worth a step); the `NOTE` keeps the fact.
- 2026-12-24 Default (T81, T82): not a `NOTE`. Both are real work on commonly used snippet-tool error text, so
  the markers stay and get a `TODO.md` entry, which makes them recorded deferrals.
- 2026-12-24 Default (T29): the same refusal also covers the obsolete-call rewrite and the token propagation
  paths, which narrow by containing type the same way.
- 2026-12-24 Default (T77): the conflicting-prefix rule applies to reads too, which drop such a prefix today.
- 2026-12-24 Default, follows Q1: a batch cancelled by `maxRuntimeSeconds` before it wrote anything also
  throws, so that batch's skipped items are not in the record. Earlier phases' items are.
- Defaults are implementer defaults taken under CLAUDE.md; the owner may reclassify any.
- 2026-12-24 Readiness (plan-design): independent review clean at c62c42417.

| Disposition | Markers |
| --- | --- |
| Fix | T25, T26, T29, T35, T75, T77, T79, T105 |
| Fix, decided by the owner | T27 and T28 (Q1), T87 and T88 (Q3, delete) |
| Plain `NOTE` | T32, T72, T73, T74, T80, T83, T89(Git), T96, T101, T112, T175, T196 |
| Delete | T90, T91, T135 |
| Out: recorded elsewhere, marker stays | T4, T10, T17, T18, T34, T86, T106, T107, T134 |
| Out: marker stays, recorded in `TODO.md` | T81, T82 |
| Already gone | T198, T202 |

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| snippet | `RoslynSentinel.Engines.Advanced/CodeGenerationEngine.cs`: `// TODO: first-match: a single name candidate is taken` | 1 match |
| snippet | `RoslynSentinel.Engines.Core/EditValidation/EditImpactAnalyzer.cs`: `// TODO: also mark unverified when the only evidence` | 1 match |
| snippet | `RoslynSentinel.Engines.Core/EditValidation/EditImpactGate.cs`: `// TODO: the diagnostics inside verdicts[].BrokenUses` | 1 match |
| snippet | `RoslynSentinel.Engines.Core/Navigation/ImpactAnalyzer.cs`: `// TODO: offer ranked candidates` | 1 match |
| snippet | `RoslynSentinel.Engines.Core/Resolution/NameTargetLookup.cs`: `// TODO: other Basic callers keep "first part"` | 1 match |
| snippet | `RoslynSentinel.Engines.Core/SnippetMatching/SnippetErrorFormatter.cs`: `// TODO: C6f: an invalid selector` | 1 match |
| snippet | `RoslynSentinel.Git/GitEngine.cs`: `// TODO: the line re-join below` | 1 match |
| snippet | `RoslynSentinel.Server.Advanced/ServerControl/ServerStatusTools.cs`: `// TODO: non-status views still carry` | 1 match |
| snippet | `RoslynSentinel.Server.Advanced/ToolArgumentValidator.cs`: `// TODO: per-value option hint for near-miss enum values` | 1 match |
| snippet | `RoslynSentinel.Services.Core/Navigation/WorkspaceReadNavigationService.cs`: `// TODO: case-only local function suggestions are text only` | 1 match |
| snippet | `RoslynSentinel.Tests.Support.Basic/TestEngines.cs`: `// TODO: AddRoslynSentinelToolServicesBasic lives in Tools.Basic` | 1 match |
| snippet | `RoslynSentinel.Tools.Experimental/CodeTransformTools.cs`: `// TODO: no selector picks an overload for this transform` | 1 match |
| snippet | `RoslynSentinel.Rendering/BatchEditHintRenderer.cs`: `// TODO: a surface with EditSnippets but no ReplaceSnippet` | 1 match |
| snippet | `RoslynSentinel.Rendering/ExistingFileEditHintRenderer.cs`: `// TODO: whether the snippet tools edit a non-.cs file` | 1 match |
| snippet | `RoslynSentinel.Tests.ModelEval/ModelTestingResultsArchiver.cs`: `// TODO: move with ModelTestingResultsArchiverTests` | 1 match |
| snippet | `RoslynSentinel.Engines.Core/Support/RoslynFormattingHelper.cs`: `// TODO(Phase 3): wire these into the real Finding channel` | 2 matches |
| snippet | `RoslynSentinel.Engines.Core/Support/RoslynFormattingHelper.cs`: `public static List<string> CheckPostWriteInvariants(` | 1 match |
| snippet | `RoslynSentinel.Engines.Advanced/AsyncOptimizationEngine.cs`: `// TODO: a containing type matching no candidate is ignored here` | 1 match |
| snippet | `RoslynSentinel.Engines.Advanced/AsyncOptimizationEngine.cs`: `private static void ThrowIfDeclaredOnlyInOtherTypes(` | 1 match |
| snippet | `RoslynSentinel.Engines.Advanced/SolutionStructureEngine.cs`: `// TODO: the refusal says "projectName"` | 1 match |
| snippet | `RoslynSentinel.Services.Advanced/Scan/ScanService.cs`: `// TODO: scope=file with no filePath leaves resolvedFilePath empty` | 1 match |
| snippet | `RoslynSentinel.Engines.Core/Navigation/OutlineGrouper.cs`: `// TODO: a top-level delegate` | 1 match |
| snippet | `RoslynSentinel.Engines.Core/Resolution/MemberSelection.cs`: `// TODO: a suggested name that is overloaded` | 1 match |
| snippet | `RoslynSentinel.Engines.Advanced/AsyncBatchEngine.cs`: `// TODO: cancellation: logs an error and persists` | 1 match |
| snippet | `RoslynSentinel.Engines.Advanced/AsyncBatchEngine.cs`: `// TODO: cancellation: batch loop records Failed on cancellation` | 3 matches |
| snippet | `RoslynSentinel.Services.Advanced/Asyncify/AsyncifyService.cs`: `"propagate_cancellation_token", changeId, items` | 1 match |
| snippet | `RoslynSentinel.Services.Advanced/Asyncify/AsyncifyService.cs`: `"uplift_callers", changeId, items` | 1 match |
| snippet | `RoslynSentinel.Engines.Core/Navigation/SymbolNavigationEngine.cs`: `// TODO: Member(replace/remove) and other memberName consumers` | 1 match |
| path | `RoslynSentinel.Engines.Core/Resolution/SyntaxTargetResolver.cs` | exists |
| path | `RoslynSentinel.Engines.Basic/MemberEdit/MemberEditEngine.cs` | exists |
| path | `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs` | exists |
| path | `RoslynSentinel.Engines.Core/Resolution/MemberNameTarget.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Asyncify/AsyncBatchEngineCancellationTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Services.Basic/MemberQualifiedNameTests.cs` | absent (new); not git-ignored |
| path | `RoslynSentinel.Tests.Asyncify/AsyncBatchEngineFlagOutcomeTests.cs` | exists |
| path | `RoslynSentinel.Tests.Asyncify/SentinelAsyncifyToolsTests.cs` | exists |
| path | `RoslynSentinel.Tests.Engines.Advanced/AsyncOptimizationRegressionTests.cs` | exists |
| path | `RoslynSentinel.Tests.Services.Advanced/ScanToolsFailureTests.cs` | exists |
| path | `RoslynSentinel.Tests.Engines.Core/OutlineGrouperTests.cs` | exists |
| path | `RoslynSentinel.Tests.Services.Basic/MoveMemberNotFoundTests.cs` | exists |
| path | `docs/current/references/reference_removed_code.md` | exists |
| path | `RoslynSentinel.Tests.Engines.Advanced/SolutionStructureEngineTests.cs` | exists |
| path | `RoslynSentinel.Tests.Engines.Basic/MemberRefactoringTests.cs` | exists |
| snippet | `RoslynSentinel.Services.Advanced/Asyncify/AsyncifyService.cs`: `state.P1Succeeded++;` | 2 matches |
| snippet | `RoslynSentinel.Common/NotFound/ProjectNotFoundDetail.cs`: `public static string Build(string wanted, IReadOnlyList<string> projectNames` | 1 match |
| snippet | `RoslynSentinel.Services.Advanced/Scan/ScanService.cs`: `case DetectorId.todo_fixme_comments:` | 1 match |
| slice | Step 1: 15 files, 15 edits | within tier S3 |
| slice | Step 2: 2 files, 7 edits | within tier D1 |
| slice | Step 3: 3 files, 10 edits | within tier D1 |
| slice | Step 4: 2 files, 4 edits | within tier D1 |

## Execution rules

Run mode: Batched - seven steps, two of them with cancellation or write-target logic.

- Every step ends at `Build` 0 errors. Implementers never run tests; the dispatcher runs the step's named tests.
- Anchor on text, never on line numbers: peer sessions are editing this tree.
- Overlap: `plan_apply_changes_result_outcome.md` (session "ApplyChangesResult outcome redesign", DRAFT) also
  changes `AsyncBatchEngine.cs`, `AsyncifyService.cs` and `RefactoringStructuralService.cs`. Do not run Steps 6
  or 7 while that plan is running. If it has changed the result of `ApplyProposedChangesAsync`, Step 6 counts a
  file as written by whatever that result reports as success.
- Error and hint text carries facts and options only, never policy, and never a raw exception or internal path.
- Pairs: Step 1 with Step 2; Step 3 with Step 4; Step 5 with Step 6.
- No contract skeleton: each step that adds code is built by one lane.
- Step 6 edits existing loops in `AsyncBatchEngine` and `AsyncifyService`, both over 1500 lines; it adds one
  constant and no new responsibility, so no extraction first.
- Closing check: run `scripts/Get-TodoMarkers.ps1`; none of the markers in the dispositions "Fix", "Plain
  `NOTE`" and "Delete" remains. Then set the finding's Status line.

| Step | Files | Edits | Projects | Lane | Tier |
| --- | --- | --- | --- | --- | --- |
| 1 comments | 15 | 15 | 9 | implementer-sweep | S3 |
| 2 post-write check | 2 | 7 | 1 | implementer | D1 |
| 3 refusals | 3 | 10 | 2 | implementer | D1 |
| 4 outline and retry | 2 | 4 | 1 | implementer | D1 |
| 5 tests for 3 and 4 | 5 | 7 | 4 | test-writer | - |
| 6 cancellation | 4 | about 30 | 3 | implementer-senior | - |
| 7 qualified member name | 7 | about 25 | 4 | implementer-senior | - |

## Steps

### Step 1 - Rewrite the NOTE markers and delete the stale ones
- Files: the 15 files in the two tables below.
- Depends on: none
- Effect: text-neutral (comments only).
- Change: replace each whole marker comment, continuation lines included, with the text given. Delete the
  three comments in the second table. Touch no code.

| Marker | File | New comment |
| --- | --- | --- |
| T32 | `Engines.Advanced/CodeGenerationEngine.cs` | `// NOTE: A single property of that name is taken without checking the context snippet against it.` |
| T72 | `Engines.Core/EditValidation/EditImpactAnalyzer.cs` | `// NOTE: A member is marked unverified only when its owner type was renamed or removed; other unattributed CS0246/CS0103/CS0234 in its call-site files leave it valid.` |
| T73 | `Engines.Core/EditValidation/EditImpactGate.cs` | `// NOTE: Under Hide, diagnostics in verdicts[].BrokenUses and EditImpactAnalyzer.SourceLineOf text are not redacted; they describe errors in unedited files.` |
| T74 | `Engines.Core/Navigation/ImpactAnalyzer.cs` | `// NOTE: The refusal offers no ranked candidates; SymbolNotFoundDetail.FindCandidatesAsync exists and could supply them.` |
| T80 | `Engines.Core/Resolution/NameTargetLookup.cs` | `// NOTE: RequireSingle returns only the first part of a partial type; RequireSingleWithParts returns every part.` |
| T83 | `Engines.Core/SnippetMatching/SnippetErrorFormatter.cs` | `// NOTE: A malformed matchLine/lineBefore/lineAfter is returned as NotFoundException, so the caller sees the NotFound code.` |
| T89 | `RoslynSentinel.Git/GitEngine.cs` | `// NOTE: StdOut/StdErr are re-joined, not verbatim: every line ends in Environment.NewLine and a missing final newline is added.` |
| T96 | `Server.Advanced/ServerControl/ServerStatusTools.cs` | `// NOTE: Non-status views still carry the non-nullable status fields (breakers, toolSurface, counts).` |
| T101 | `Server.Advanced/ToolArgumentValidator.cs` | `// NOTE: A near-miss enum value gets only the closest-name suggestion or the schema description; Search(mode: "files") is not pointed to ListSolutionItems(kind: files).` |
| T112 | `Services.Core/Navigation/WorkspaceReadNavigationService.cs` | `// NOTE: A local function differing only in case is named in the text and facts but gets no candidate row.` |
| T175 | `Tests.Support.Basic/TestEngines.cs` | `// NOTE: AddRoslynSentinelToolServicesBasic lives in Tools.Basic, so Tests.Services.Basic depends on the tool layer transitively.` |
| T196 | `Tools.Experimental/CodeTransformTools.cs` | `// NOTE: No selector picks an overload for these transforms; an overloaded methodName is refused.` |

| Marker | File | Delete the comment starting |
| --- | --- | --- |
| T90 | `RoslynSentinel.Rendering/BatchEditHintRenderer.cs` | `// TODO: a surface with EditSnippets but no ReplaceSnippet` |
| T91 | `RoslynSentinel.Rendering/ExistingFileEditHintRenderer.cs` | `// TODO: whether the snippet tools edit a non-.cs file` |
| T135 | `RoslynSentinel.Tests.ModelEval/ModelTestingResultsArchiver.cs` | `// TODO: move with ModelTestingResultsArchiverTests` |

- Done when: `Build` 0 errors; `Search(mode: text)` finds none of the 15 old marker texts; the T81 and T82 markers are unchanged.
- Defaults: keep each new comment on one line; change no other comment.
- Effort: S

### Step 2 - Delete the post-write check (T87, T88)
- Files: `RoslynSentinel.Engines.Core/Support/RoslynFormattingHelper.cs`, `docs/current/references/reference_removed_code.md`
- Depends on: none
- Effect: text-neutral (no caller passes a logger, so the check never ran).
- Change: in `ReplaceNodeAndFormatReplacementAsync` and `RemoveNodePreservingTriviaAsync` remove the
  `ILogger? logger = null` parameter, the `// TODO(Phase 3)` marker and the `if (logger != null)` block under it.
  Delete `CheckPostWriteInvariants`. Remove `using Microsoft.Extensions.Logging;` if nothing else uses it.
  Add one entry to the removed-code log for `CheckPostWriteInvariants` (what it checked, why removed).
- Done when: `Build` 0 errors.
- Defaults: a helper used only by the deleted method goes with it; anything else stays.
- Effort: S

### Step 3 - Three refusals (T29, T35, T105)
- Files: `RoslynSentinel.Engines.Advanced/AsyncOptimizationEngine.cs`,
  `RoslynSentinel.Engines.Advanced/SolutionStructureEngine.cs`,
  `RoslynSentinel.Services.Advanced/Scan/ScanService.cs`
- Depends on: none
- Effect: behaviour-changing: an unmatched containing type refuses instead of taking any same-named method; the
  unknown-project refusal names `scopeName`; `scope=file` with no file refuses instead of scanning the solution.
- Change:
  - T29: call the existing `ThrowIfDeclaredOnlyInOtherTypes(<candidates>, <containing type>, methodName, <file path>)`
    before the narrowing in `ResolveMethodByNameAsync` (file path from `document.FilePath`),
    `RewriteObsoleteCallsInAsyncMethodAsync` and `PropagateCancellationTokenInSourceAsync`. Do not add the throw
    inside `NarrowByContainingType`: one of its callers has its overload only in other types. Delete the marker.
    Update the doc comments that say a non-matching containing type keeps the ambiguity refusal or all candidates
    (`GenerateAsyncOverloadAsync`, `ConvertToAsyncBridgeAsync`, `ResolveMethodByNameAsync`,
    `FlagMigrationCandidateAsync`).
  - T35: in `FindStructuralSmellsAsync` call `ProjectLookup.RequireProjects(solution, projectName, paramName: "scopeName")`.
    Delete the marker.
  - T105: in `RunScanDetectorCoreAsync`, before `resolvedFilePath` is built, when `scope == ScopeLevel.file`,
    `filePath` is empty and `detector != DetectorId.duplicate_blocks_in_hierarchy` (its `scopeName` is a type
    name): if `scopeName` is empty, throw `InvalidArgumentException` saying scope=file needs a .cs file path in
    `scopeName`; otherwise set `filePath = scopeName`. Never copy `filePath` into `scopeName`. Delete the marker.
- Done when: `Build` 0 errors.
- Defaults: a throw escaping the uplift batch from T29 needs a mismatched internal value; add no extra catch.
- Effort: S

### Step 4 - Delegate outline row and overload retries (T75, T79)
- Files: `RoslynSentinel.Engines.Core/Navigation/OutlineGrouper.cs`,
  `RoslynSentinel.Engines.Core/Resolution/MemberSelection.cs`
- Depends on: none
- Effect: behaviour-changing: `GetFileOutline` lists a top-level delegate; a member-not-found refusal whose near
  match is overloaded offers one retry per signature.
- Change:
  - T75, `Group`: the first loop's type test also accepts `entry.Item.Kind == OutlineKinds.Delegate` when
    `entry.Node.Parent` is not a `TypeDeclarationSyntax`. `Filter`: the type-kind test becomes
    `OutlineKinds.IsTypeKind(kind!) || row.Kind == kind`, or `kind=delegate` drops the row. Delete the marker.
  - T79, `BuildNotFoundGuidance`: where `retry` is built from `MemberNamesRetry(retryNames)`, call
    `FindOverloadedNames(members, <the suggested names>)`. When it returns none, keep the current retry. Otherwise
    emit one `MemberNamesRetry` per signature of the first overloaded name, using `Signatures[0]` for any other
    overloaded name. Delete the marker.
- Done when: `Build` 0 errors.
- Defaults: keep the retry order equal to the signature order returned.
- Effort: S

### Step 5 - Tests for Steps 3 and 4
- Files: `AsyncOptimizationRegressionTests.cs`, `RoslynSentinel.Tests.Engines.Advanced/SolutionStructureEngineTests.cs`,
  `ScanToolsFailureTests.cs`, `OutlineGrouperTests.cs`, `MoveMemberNotFoundTests.cs`
- Depends on: 3, 4
- Effect: tests only.
- Change: add the rows of "Tests" marked Step 5. The T29 refusal in the rewrite and propagation paths gets no
  test of its own: one refusal test covers the shared helper.
- Done when: `Build` 0 errors; the seven named tests pass.
- Defaults: a test that fails because the code differs from the step is a RESCOPE, not an adjusted assert.
- Effort: S

### Step 6 - Cancellation in the batch loops (T25, T26, T27, T28)
- Files: `RoslynSentinel.Engines.Advanced/AsyncBatchEngine.cs`,
  `RoslynSentinel.Services.Advanced/Asyncify/AsyncifyService.cs`,
  `RoslynSentinel.Tests.Asyncify/AsyncBatchEngineCancellationTests.cs` (new), `SentinelAsyncifyToolsTests.cs`
- Depends on: none
- Effect: behaviour-changing: a batch cancelled (by the client or by `maxRuntimeSeconds`) before it wrote
  anything throws `OperationCanceledException` instead of reporting per-item failures or a normal stop reason;
  one cancelled after a write returns `StopReason` "cancelled".
- Change:
  - Add `public const string CancelledStopReason = "cancelled";` to `AsyncBatchEngine`; use it everywhere and
    add it to the `StopReason` doc lists.
  - The same shape in `RunBridgeBatchAsync`, `RunUpliftBatchAsync`, `RunUpliftBatchMultiAsync` and both loops of
    `PropagateCancellationTokenBatchAsync`:
    1. One `bool wrote`, set after every successful apply: code, a NeedsManualReview flag or a stale-flag strip.
    2. Catch-all filters exclude cancellation (`when (ex is not OperationCanceledException)`).
    3. Wrap the loop body; `catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && wrote)`
       sets `bool cancelled` and breaks. A nested loop's outer loop checks it and breaks too. The existing
       loop-top `break` stays.
    4. One decision after the loop: when the token is cancelled and items remain (an interrupted item counts as
       remaining), throw (`cancellationToken.ThrowIfCancellationRequested()`) if not `wrote`, else set
       `CancelledStopReason`. It then wins over `batch_complete`, `budget_exhausted` and `dry_run`; no later
       assignment overwrites it. When no items remain, keep the normal stop reason.
  - Deciding by the token after the loop also covers `WriteChokepoint.WriteFilesAsync`, which can turn a cancel
    during apply into a failed file.
  - `PropagateCancellationTokenBatchAsync` on cancel: `RemainingFiles = input.Targets.Count - filesProcessed`.
  - `RunUpliftBatchMultiAsync`: `wrote` also becomes true when an inner result uplifted something on a
    non-dry run; an inner result that says cancelled ends the outer loop as cancelled.
  - The uplift dry run's early return stays.
  - Delete the four markers.
  - `AsyncifyService`: the `WriteBatchBlobOrTripAsync` calls in `PropagateCancellationTokenCore` and
    `UpliftCallersCore` pass no `cancellationToken` (a cancelled token fails the write and trips the breaker).
    `RunPropagateCtPhaseAsync` calls `state.MarkStoppedEarly(...)` after its result loops when
    `state.InnerToken` is cancelled. `AsyncifyCore`'s cancellation catch becomes
    `when (state.InnerToken.IsCancellationRequested && (!cancellationToken.IsCancellationRequested || (!input.DryRun && state.Succeeded + state.P1Succeeded > 0)))`
    (the flag phase counts only `P1Succeeded`), and its default `StopReason` is `CancelledStopReason` when the
    client token is cancelled.
- Done when: `Build` 0 errors; the rows of "Tests" marked Step 6 pass.
- Defaults: cancel in tests with a synchronous `IProgress<EngineProgress>` that calls `cts.Cancel()`, or with
  `FakeWorkspaceManager.OnSolutionRead` cancelling and throwing; no timing-based cancel. A client-cancel
  `MarkStoppedEarly` message that says "maxRuntimeSeconds" stays as is. The `uplift_callers` record write and
  the propagate phase's `MarkStoppedEarly` get no test of their own (same shape as the tested propagate path).
- Effort: M

### Step 7 - Accept `Type.Member` for `Member` replace and remove (T77)
- Files: `RoslynSentinel.Engines.Core/Resolution/MemberNameTarget.cs` (new),
  `.../Resolution/SyntaxTargetResolver.cs`, `.../Navigation/SymbolNavigationEngine.cs`,
  `RoslynSentinel.Engines.Basic/MemberEdit/MemberEditEngine.cs`,
  `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs`, tests
- Depends on: none
- Effect: behaviour-changing: `Member` replace and remove accept `Type.Member`; a prefix that conflicts with
  `containerName` is now NotFound on reads too, instead of being dropped.
- Change:
  - `public sealed record MemberNameTarget(string MemberName, string? ContainerName);`
    NEW-DTO: no existing type pairs a member name with its container (`MemberCallSitesHint` is an engine hint).
  - `SyntaxTargetResolver.SplitQualifiedMemberName(root, sourceText, memberName, containerName, cancellationToken)`
    returns a `MemberNameTarget`; after a split `MemberName` is the suffix and `ContainerName` is the caller's,
    or the prefix when the caller's is blank. It splits only when `memberName` has exactly one `.` not at either end, the
    dotted text resolves to nothing, the suffix resolves to something, and `containerName` is blank or equals the
    prefix (compare with `NormalizeTypeName`). Otherwise it returns the inputs unchanged.
  - `ReadMemberSourceAsync` uses it instead of its inline split. Delete the marker.
  - `MemberEditEngine`: `ReplaceMemberAsync`, `ReplaceMemberWithAdditionsAsync`, `RemoveMemberAsync`,
    `RemoveMemberSetAsync` (per name, into a local container; the `requested` set holds bare names) and
    `RequireRemovalTargetAsync` split before resolving and use the bare name for the rest of the method. Add a
    `Task<MemberNameTarget> SplitQualifiedMemberNameAsync(filePath, memberName, containerName, cancellationToken)`
    for the service.
  - `RefactoringStructuralService`: split before anything else uses the name, in `MemberReplaceAsync` (before
    `RequireContainerMatchAsync`, so enum routing sees the bare name), `MemberRemoveAsync` (at the top) and
    `MemberRemoveSetAsync`, which passes the raw names to the engine (it takes one `containerName`, so split
    names would lose their types) and splits per name only for the recorded effects and messages.
- Done when: `Build` 0 errors; the rows of "Tests" marked Step 7 pass.
- Defaults: other tools that take a member name stay as they are.
- Effort: M

## Tests

| Step | Test | Layer / fixture | Asserts (pass when) |
| --- | --- | --- | --- |
| 5 | `AsyncOptimizationRegressionTests.GenerateAsyncOverload_ContainingTypeMatchesNoMethod_ThrowsNotFound` | engine, `SetSource` | `NotFoundException`, missing kind Method |
| 5 | `SolutionStructureEngineTests.FindStructuralSmells_UnknownProject_MessageNamesScopeName` | engine, `SetSource`, a near-miss project name | NotFound; the message contains `ProjectNotFoundDetail.Build(wanted, projectNames, "scopeName")` |
| 5 | `ScanToolsFailureTests.RunScanDetector_FileScopeWithNoFile_ReturnsInvalidArgument` | service | error code InvalidArgument |
| 5 | `ScanToolsFailureTests.RunScanDetector_FileScopeWithScopeNameOnly_ScansThatFile` | service, `todo_fixme_comments`, two files with one comment each | every finding is in the named file |
| 5 | `OutlineGrouperTests.Group_TopLevelDelegate_AddsRowWithNoMembers` | engine, `GroupCode` | one row, kind delegate, its name, no members |
| 5 | `OutlineGrouperTests.Filter_KindDelegate_KeepsTopLevelDelegate` | engine, `GroupCode` | the row survives `kind=delegate` |
| 5 | `MoveMemberNotFoundTests.MoveMember_NotFound_NearMissOfOverloadedName_OffersOneRetryPerSignature` | service, the fixture's in-memory workspace | two retry hints, one per signature |
| 6 | `AsyncBatchEngineCancellationTests.RunBridgeBatch_CancelledAfterFirstBridge_ReturnsCancelled` | engine, `FakeWorkspaceManager.ReadWrite()` + `TestEnginesAdvanced.AsyncBatchEngine`, two candidates | `StopReason == CancelledStopReason`; one applied; no NeedsManualReview flag for the second |
| 6 | `...PropagateCtBatch_DryRunCancelled_Throws` | same | throws OCE |
| 6 | `...PropagateCtBatch_CancelledAfterFirstWrite_ReturnsCancelled` | same, two files | `StopReason == CancelledStopReason`; one file written; `RemainingFiles == 1` |
| 6 | `...RunUpliftBatch_CancelledAfterFirstUplift_ReturnsCancelled` | same | `StopReason == CancelledStopReason`; one uplifted |
| 6 | `...RunUpliftBatch_CancelledBeforeAnyWrite_Throws` | same | throws OCE |
| 6 | `...RunUpliftBatchMulti_CancelledAfterFirstUplift_ReturnsCancelled` | same, two targets | `StopReason == CancelledStopReason` |
| 6 | `SentinelAsyncifyToolsTests.PropagateCt_CancelledAfterFirstWrite_KeepsOperationRecord` | `UseRealManager()`, calling `AsyncifyService.PropagateCancellationTokenTool` with the cancelling progress | returns without throwing; the written file is in the operation record; no breaker tripped |
| 6 | `SentinelAsyncifyToolsTests.Asyncify_ClientCancelAfterWrites_ReturnsSummary` | the fixture's `Wire` with the fake workspace; the cancel is thrown from `OnSolutionRead` in a phase after the bridge write, not between bridge items | returns a summary, succeeded count 1 or more; fails without the `AsyncifyCore` change |
| 7 | `MemberRefactoringTests.RemoveMember_QualifiedTypeDotMemberName_RemovesMemberFromThatType` | engine, `_memberEditEngine`, two types with the same member | only the named type's member is gone |
| 7 | `MemberRefactoringTests.RemoveMember_QualifiedNameConflictingContainer_ReturnsNotFound` | same | NotFound; source unchanged |
| 7 | `MemberRefactoringTests.ReplaceMember_QualifiedName_ReplacesMemberInThatType` | same | only the named type's member changes |
| 7 | `MemberRefactoringTests.RemoveMemberSet_QualifiedNamesFromTwoTypes_RemovesEach` | same | both named members gone, their namesakes kept |
| 7 | `MemberRefactoringTests.GetMemberSource_QualifiedNameConflictingContainer_ThrowsNotFound` | engine, `_symbolNavigationEngine` | NotFound |
| 7 | `MemberQualifiedNameTests.Member_ReplaceQualifiedEnumMemberName_ReplacesEnumMember` | service, in-memory workspace | success; the enum member is replaced |

No measurement: nothing here is judged against a number. Steps 1 and 2 need no test; the build is the check.

## Out of scope

- The markers listed as "Out" above, the typed-facts group, and T78 and T193.
- `Member` callers of other tools that take a member name.

## Risks and open decisions

- No owner question is open.
- "cancelled" is not visible in tool results (`BatchResultSummary` has no stop reason). Accepted: a client
  that cancels does not read the response.
- Typed-facts group: if the owner declines its move to `plan_otherdata_payload_pruning.md`, that session
  messages this one and the group comes back into scope.
