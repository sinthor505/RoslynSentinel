# Plan: Git hints converge onto the fact channel (roadmap Phase 4.1c)

**Status:** IMPLEMENTED 2026-12-05. 4d3bd010, c9762039, 81eb53c2, f9ca2edd, 784f2f96, ab699c55, 562acdaa, a7dee22c, 6e1f0413, 2d4c1f68,
9bd59977, e2d1a8af, 4ed02259, 751170d5. One owner decision deferred (tag delete of a tree or blob, see "Risks and open decisions").

## Problem

Git has its own hint mechanism (`GitHint`, `GitHintKey`, `GitHintText`, `GitHintApplyingOperations`) beside the fact channel built in
Phases 4.1, 4.1b and 4.1r. It renders with static `ToolCallHint.Call` and has no callable check, so it can name a tool the caller
cannot call, and `Git` still holds bare tool names in text. Source: roadmap
[Phase 4.1c](../plan_roadmap_layering_and_project_splits.md); layering proposal
[D-Q101, D-Q112](../../proposals/proposal_engines_report_facts_tool_layer_writes_text.md), with D-Q92 and Q98.

Goal: `GitHint` implements `IEngineHint`; keys name situations; renderers in `RoslynSentinel.Rendering` write the next steps through
typed `<Tool>CallArgs` and the built callable check.

Done when: no direct `ToolCallHint.Call` with a tool literal in the Git renderers; no bare tool name in `Git`; every hint site carries
the same information as before (definition under Decision), shown in a before/after table; goldens updated to the new text.

Non-goals: tool schema or DTO property change on the wire; Build/RunTest hints (Phase 4.2); the `[ToolRole]` attribute and the
duplicate tool lists (D-Q102).

## Decision

Settled before this session (layering proposal): D-Q101. D-Q92 (identical text) and D-Q112 (slot map moves) are amended below. D-Q60
is superseded (render plan), so removing `GitHintApplyingOperations` is no longer a non-goal.

- **2026-12-03, scope (owner):** goal and non-goals confirmed (wire-text identity later relaxed, next entry).
- **2026-12-03, "same information" (owner; amends D-Q92 for Git only):** identical text is not required; the design is not complicated
  to keep it. Git has not been a model-eval subject. On the full surface, per hint site:
  - Same: `IsError` and error code; diagnosis facts (names, paths, hashes, counts); every next step offered, with the same tool and
    arguments; facts and options only, no new policy wording.
  - Free: wording and sentence order; which field holds the text; merging duplicate or split sentences; adding a next step that
    today's code drops by accident.
  - Testing: new text is pinned verbatim; old versus new is compared once in a table (site, old, new). No test judges similarity.
- **2026-12-03, Q2 (owner): inline `[[hint:Key]]` tokens are dropped.** The engine writes the diagnosis; each next step is a whole
  sentence from the renderer. Its placement ("error detail on failures, note on successes") is replaced by D39/D40, next entries.
- **2026-12-03, Q1 (owner): the slot map is removed**, not moved (replaces D-Q112's move). The commit-failure copy carries all hints;
  neither engine lookup (`GitEngine.cs:2091, 2649`) needs a classification.
- **2026-12-03, Q3 (owner): one `GitHint` record plus enum.** Token keys fold into the key of the situation they appear in; a shared
  key is split where its sentences need it; keys name situations.
- **2026-12-03, Q12 (owner): no pins are added before the change;** the "old" column of the table comes from current source.
- **2026-12-03, Q16-Q20 (owner).** D16: hints render in a new project between `Tools.*` and `Server.*`; services, engines and `Git`
  return facts only. D17: each layer builds only on the one below (now in CLAUDE.md). D18: mode `off` shows no hint sentences. D19: the
  render point is its own plan, run first ([plan_render_hints_at_top_layer.md](plan_render_hints_at_top_layer.md), built).
  D20: typed call-argument types live beside their tools in `Tools.*`.
- **2026-12-05, settled by the built render plan.** Q4: no roles; typed `GitCallArgs`, `GitRemoteCallArgs`, `LoadSolutionCallArgs`
  (D20, roadmap 4.1c). Q5: an uncallable tool's call is omitted (D24; `Rendering/CallBuilder.cs:19-22`). Q6: `GitResult` declares
  public `[JsonIgnore] Facts`; the internal `Hints` goes (D27, D38); both Git services copy `Facts` onto `ResultError`. Q7: obsolete
  (`ToolResultBuilder` and the render guard are deleted). Q13: docs updated by the render plan. Q14: settled for tool names, parameter
  names and enum values (D20, D30, D36, `CallArgsCatalogTests`).
- **2026-12-05, placement (settled by D39, D40; replaces Q2's field wording).** Failure next steps are appended to
  `errorData.message` in the `ToolCallHint.Next` form (purpose is an infinitive "to ..."); success next steps are `ResponseHint`
  entries in the envelope `hints`.

- **2026-12-05, Q22 (owner; replaces both offered options): a hint is a suggested next call; everything else is message.** The engine
  returns typed result data, a short message (what happened, plus any advice that is not a tool call, including parameter advice such
  as "needs stashIndex"), and a `GitHint` fact only when there is a next call. Parameter names are the engine's own input names, not a
  D17 breach. Call-free keys (`IndexLocked`, `InvalidName`, `HookRejected`, `Refused`, `IgnoredPath`, `RefRequiredWorktree`) are
  deleted and their text joins the engine message; "this tool" is reworded. No `Caveat` handling.
- **2026-12-05, Q21 = A (owner): a renderer returns a list of hints**, one per callable next call. Changes `IFactRenderer`,
  `FactRenderer<TFact>`, `FactRenderDispatcher` and the two renderers, as a first step with no output change.

- **2026-12-05, Q8 = A (owner, "as recommended"):** the three calls written outside the keys become facts in this plan: root-lookup
  advice (`LoadSolution`), "hunkFingerprint only goes with hunkIds" (`GitService.cs:131`), the missing-commit-hash finding
  (`GitService.cs:205`).
- **2026-12-05, Q9 = A (owner). Exception to "same information":** the decode-corruption warning becomes message-only "check the source
  file directly"; the `ReadFile`/`GetFileOutline` names are dropped. No file path is available, so they were not a usable call.
- **2026-12-05, Q11 = A (owner):** a test fails when a string literal in the `Git` project contains a registered tool name other than
  `Git` (also an ordinary word there).
- **2026-12-05, Q24 = A (owner). Exception to "same error code"; amends D25:** its own step changes `InvalidArguments` (16 sites,
  15 test asserts) to the canonical `InvalidArgument` and gives `GitRootNotFound` (2 sites) one definition. Merging codes that needs
  `TargetKind` goes to Phase 5.

- **2026-12-05, Q26 = A (owner, "as recommended"):** existing real-git goldens assert error code, engine message and facts (key and
  fields); a process-free test per key asserts rendered tool, arguments and purpose, including uncallable tools; one test runs a real
  Git tool through the marshaller. Engine wiring of the 6 hard-to-provoke keys stays untested, as today.
- **2026-12-05, Q28 = A (owner). Exception to checklist items 5 and 11:** engine messages and renderer purposes are pinned as literals
  in tests. Why: messages are interpolated and mostly used once, and the goldens already pin them so.
- **2026-12-05, Q29 = A (owner, "as recommended"):** the three next calls written in plain engine text with no key (amend of a pushed
  commit, nothing to abort, revert staged with `noCommit`) become facts: `AmendPublished`, `NothingToAbort`, `RevertStaged`.
- **2026-12-05, Q30 = A (owner):** the config refusals advising a read (`GitEngine.cs:244, 287, 296`) become the fact
  `ConfigValueReadable`; not set when the refused key is one `get` also refuses. Advice about a parameter of the same call stays
  message text (Q22).
- **2026-12-05, Readiness (plan-design): independent review clean at 4b6bf0ac** (second pass: no blockers; its six nits were then
  applied).

## Current design

- Added by Q8, Q9, Q11, Q24: facts for the three service-written calls; reworded decode warning; tool-name ratchet test; code step.
- Built: public `GitHint : IEngineHint`; keys name situations that have a next call; list-returning renderer in
  `RoslynSentinel.Rendering`; three `CallArgs` types in `Tools.Basic`; engine messages carry diagnosis and call-free advice.
- Removed: `GitHintTokens`, token replacement, `GitHintKeySlots`, `GitHintSlot`, `GitHintText`, `GitHintApplyingOperations`, the
  call-free keys, unused `GitHintFacts` fields. Old render removed in the same step as the flip (D31 rule).
- Checklist exceptions: none so far. Exceptions to "same information": Q9 (two tool names), Q24 (one error code).
- Open: nothing; tests are Q26 and Q28, paths need no change (Q27), probes are recorded below (I2).

## Grounding (2026-12-05, explore-tier2 sonnet; Git code unchanged since c674428a apart from dbd42f71 `using` lines)

- **Keys:** 49: 31 `ErrorDetail`, 16 `Inline`, 2 `NotePrefix` (`Git/GitHintTypes.cs:8-117, 203-262`). 23 inline-token lines, one
  consumer (`GitHintText.cs:149`).
- **Producers:** only `GitEngine` (4145 lines, over 1500; this change removes text from it). Consumers only `Services.Basic/GitOps` and
  tests. `GitResult` has 15 subclasses (`GitResult.cs:45-49`).
- **Built channel:** fact record implements `IEngineHint`; `IHasFacts.Facts`; `FactRenderer<TFact>` returns one `ResponseHint?`;
  dispatch by exact fact type, one renderer per type (`FactRenderDispatcher.cs:16-31`). `AppendSentences` formats every hint as a call
  (`hint.Tool!`), so a hint with no tool cannot go on a failure today. Renderers: `DocHintRenderer`, `ThreadSafetyHintRenderer`.
- **Tests that scan automatically:** `FactRendererCoverageTests`, `OperationResultFactsTests` (both reach `Git`), `CallArgsCatalogTests`
  (string or enum factory parameters only). All in `Tests.Server`.
- **Several calls in one text:** `TargetNotFound` 4, `AlreadyExists` 3, `WorkingTreeDirty` 3; `NothingToCommit`, `StashConflict`,
  `StashRollbackUnverified`, `HunkApplyRejectedNextStep` 2 each. No call: `IgnoredPath`, `RefRequiredWorktree`, `InvalidName`,
  `Refused`, `IndexLocked`, `HookRejected` (`GitHintText.cs:274-298`).
- **Other tool text:** root-failure advice (`GitHintText.cs:228-233`, used at `GitService.cs:94`, `GitRemoteService.cs:64`);
  `GitService.cs:131, 205`; `GitEngine.cs:1983-1999` (decode warning names `ReadFile`/`GetFileOutline`, no file path at hand);
  `GitEngine.cs:437, 500, 592, 1062, 1200` say "Git tag/stash/worktree ..." for `GitRemote` operations; "This tool"/"this Git tool" at
  `GitEngine.cs:458, 1122, 1218, 1222, 1227, 2071, 3120`. `TruncationWarning` names no tool.
- **Codes:** 19 in `Git/GitErrorCodes.cs:7-43`; literals `GitRootNotFound` (2 sites), `InvalidArguments` (16 sites in the two Git
  services; canonical is `InvalidArgument`). D25 assigns "Git codes in 4.1c"; D35 moved `TargetKind` to Phase 5 and none is built.
- **Carry-by-hand sites:** `GitService.cs:216`, `GitRemoteService.cs:118`; engine failure copies `GitEngine.cs:1912, 2649, 2664`.
- **Tests asserting old text:** 11 `Tests.Git/GitHint*.cs` files (92 test attributes: `Apply` 16, `RenderLiteral` 9, goldens 67);
  `GitStageLineRangeTests.cs:288`; `GitHintSinkGoldenTests`, `GitToolsSmokeTests`. Goldens call tool classes directly, so after the
  change they see facts, not text; `Tests.Git` does not reference `Rendering`. Pin counts (42/6/1) from 2026-12-03 not re-verified.
- **Surfaces (I1, corrected):** `claude-lean`/`subagent-child` have `Git`, `LoadSolution`, not `GitRemote`; `claude`, `workspace`,
  `all` have all three; `eval-full` excludes all three. Toolset `git` adds `GitRemote` (`ToolsetCatalog.cs:70-73`).
- **Overlap:** roadmap 4.1e must not flip while another phase has wire pins in flight (its proposal is not written, so 4.1c is first);
  `plan_error_codes_follow_cause.md` (parked) owns code slices; TODO.md lines 52, 65 (Git `Note` into `hints`), 83. Session
  "Roadmap layering 4.1c" (576b4507) released this plan on 2026-12-05.
- **4.1e (reply from roslynsentinel-d4, 2026-12-05):** owner-decided there: `isError` = the goal was not met; one payload, the
  `successData`/`errorData` slots go at the 4.1e flip (so failure detail moves into the payload DTO, and 4.1e migrates the appended
  `Next:` text). Their proposal, not decided: `hints` stays; no change to `Facts` carriage or the renderer contract. Open there: the
  fate of `ResultError`. 4.1c goes first (matches the roadmap). 4.1e does not take the Git code renames. Asked of 4.1c: keep
  `Note`/`Warning`/`Facts` on the DTO; no new or hand-set envelope fields; no fact repeated in `GitResult` and the envelope.

## Second grounding (2026-12-05, explore-tier2 sonnet; read from source, nothing run)

- **Q27, no design change.** `hints[].arguments.*` are relativized when wholly under the solution root; `hints[].text` never is;
  `errorData.message` is substring-rewritten, but a quoted path with doubled backslashes survives (`WirePathRewriter.cs`,
  `ToolCallHint.cs`). The one path argument, `WorktreeRemoveDiscardCall` (failure, absolute, caller's spelling, which the tool needs),
  behaves as today. `WorktreeAddNote`'s path is in its sentence, so it stays in the engine `Note`, not in the hint purpose.
- **Arguments:** `CallBuilder.Call` copies raw values, so placeholders reach the wire; `solutionPath` filled in by `ToolCallHint` on
  `StashDiskNote` appears in the text form only.
- **Keys:** 43 have calls, 6 have none. Merge candidates (always attached together): `RefRequiredCheckout`+`GitRemoteCheckoutCall`,
  `StashRollbackUnverified`+`GitStatusCall` (duplicate call), `HunkStale`+`GitHunksPathCall`, `OperationInProgress`+`GitAbortCall`
  (duplicate call), `TagDeleteCall` with `AlreadyExists`, `StashListCall` with `StashDiskNote`, `GitDiffStagedAnyPathsCall` with
  `NoChanges`, `GitStageAnyPathsCall` with `HunkUnsupported`, `GitHunksCall` with `HunkSelection`. Three keys target `LoadSolution`.
- **Hazard:** `StageHunksFailure` (`GitEngine.cs:1826`) and `HunksFailure` (`:2634`) copy `load.ErrorDetail ?? ""`; once slot rendering
  is gone this puts `detail: ""` on the wire unless it becomes null.
- **Goldens:** no shared base; temp repo (`GitTestRepo`) + `FakeWorkspaceManager` + tool class; assert `ErrorCode`, `Message`,
  `Detail`, `Note`; `Category("OutOfProcess")`. 43 keys have one; `StashListCall`, `GitStatusCall`, `StashRollbackUnverified`,
  `GitDiffFailedRetry`, `HunkApplyRejectedNextStep`, `GitDiffStagedCall` have renderer literals only. `GitToolsSmokeTests.cs:1542,
  1569, 1713, 1784, 1811` also assert old text.
- **Render tests:** pure, in `Tests.Server` (`DocHintRendererTests`); restricted surface precedent `RenderSeamTests.cs:107`; real tool
  then marshaller `ThreadSafetyEngineMissTests.cs:35`. `Tests.Server` reaches `Git` (with `InternalsVisibleTo`); `Tests.Git` does not
  reference `Rendering`.
- `GitHint`, `GitHintKey`, `GitHintFacts`, `GitResult.Hints` are `internal` today.

## Design review (checklist items 1-7, 2026-12-05)

1. Pass: `GitHint` record and key enum, `IReadOnlyList<ResponseHint>`; no tuples across boundaries.
2. Pass with a default: each moved call-free sentence is used at 2-4 sites, so it gets one constant in `Git`; purposes are renderer
   constants; codes are constants.
3. Pass: reuses `CallBuilder`, `FactRenderer<T>`, the `CallArgs` pattern; one new helper (facts onto `ResultError`) in
   `Services.Basic/GitOps`.
4. Pass with a default: `GitEngine` is over 1500 lines; new constants go in a new file in `Git`. Nothing new in `Common`.
5. Contract change radius: dispatcher, base, interface, 2 renderers, their tests. Next wording change is one renderer or one constant;
   whether it breaks tests is Q28.
6. Pass: next steps are typed facts; `detail: ""` hazard handled by default.
7. Simplest form is the chosen one: one fact record, one renderer switching on the key. Enabling step: the list return type.
   Rejected: one fact type per situation (dozens of types and renderers).

## Tool probes (I2, 2026-12-05, server 1a6d9b7c, no writes)

- `ReplaceSnippet(action: validate, batchEdits)` making `GitHintKey`, `GitHintFacts`, `GitHint` public: clean, no diagnostics.
- `ReplaceSnippet(action: validate, matchLine: 89)` on one `InvalidArguments` literal in `GitService.cs`: clean.
- `Member(operation: remove, GitHintKey.IgnoredPath, dryRun)`: refused with all 7 usages listed, so an enum member is removed only
  after its engine, renderer and test usages are gone (or the enum is rewritten with `Member(operation: replace)`).
- Inactive in this session: `ModifyModifier`, `MethodSignature`. Active: `ReplaceSnippet`, `Member`, `RenameSymbol`, `WriteFile`,
  `CreateFile`, `DeleteFile`. Steps use only the active ones. `DeleteFile` has no dry run; it is routine in closed plans.

## Third grounding (2026-12-05, name check) and migration shape

- `GitResult` (`Git/GitResult.cs:5`) is `record GitResult : IOperationResult`, so a public `[JsonIgnore] Facts` replaces the interface
  default. Subclasses are one per file (`Git/Git*Result.cs`).
- Enums for call arguments are public in `Common/ToolEnums.cs`. `CallArgsCatalogTests` accepts only string, enum or no parameters.
- `ToolErrorCode.InvalidArgument` is at `Common/SentinelCallToolResult.cs:82`. There is no `GitRootNotFound` constant.
- `RenameSymbol` dry runs: `GitHint` -> `GitTextHint` and `GitHintKey` -> `GitTextHintKey`, 6 files each; the string
  `[Category("GitHint")]` stays.
- **Migration shape:** the old types are renamed out of the way, the new fact sits beside them, call sites move one operation group
  at a time, and the old mechanism is deleted last. A site is rendered by exactly one mechanism at any commit (D31).

## Execution rules

Run mode: Batched; fifteen steps, one large shared file (`GitEngine.cs`), goldens moving with each slice.

- `Build` 0 errors before every commit; one `Build`/`RunTest` at a time; trailers `Plan: plan_git_hints_onto_fact_channel` and
  `Co-Authored-By`. All C# through the MCP tools. No lane enables a toolset; `ModifyModifier` and `MethodSignature` are not needed.
- Steps 8-11 edit the same files and run one after another. Steps 1, 2 and 3 are independent of each other.
- Every `RunTest` in this plan uses suite `full`: the default `fast` suite skips `OutOfProcess`, which covers the Git fixtures the
  plan changes. Implementer lanes edit and build; the supervisor runs the tests named in "Done when".
- `CreateFile`, `WriteFile` and `DeleteFile` are routine file routes used in closed plans; no probe was run for them.
- No tool schema, description or parameter changes: schema budget delta 0.
- Overlap: session roslynsentinel-5e (Git test split) may still touch `Tests.Git`; check `ListAgents` and `Git status` before Step 2.
  Roadmap 4.1e (roslynsentinel-d4) edits docs only. Baseline: Step 0's run, pinned by its commit hash.

Tier limits (`.claude/implementer-tiers.json`, tiers counted from 0): the current `implementer` tier 1 is 3 files and 15 edits; the
current `implementer-sweep` tier 3 is 2 operations, 200 files, 500 call sites and 14 projects; `implementer-senior` has none. Counts are from the readiness review and are approximate.

| Step | Files | Edit sites | Call or reference sites | Projects | Lane | Effort |
| --- | --- | --- | --- | --- | --- | --- |
| 0 baseline | 0 | 0 | 0 | 0 | supervisor | S |
| 1 list-returning renderers | 9 | 15 | 2 renderers | 2 | implementer-senior (over tier 1) | S |
| 2 error codes | 6 | 35 | 33 | 4 | implementer-senior (over tier 1) | S |
| 3 call argument types | 3 new | 3 | 0 | 1 | implementer | S |
| 4 rename old hint types | 7 | 2 `RenameSymbol` | 348 | 3 | implementer-sweep | S |
| 5 fact, renderer, tests | 4 | 4 | 0 | 3 | implementer-senior | M |
| 6 carry facts | 4 | 5 | 3 | 2 | implementer-senior | S |
| 7 service-written calls | 8 | 12 | 3 | 2 | implementer-senior | S |
| 8 tag, stash, worktree, config | 9 | 44 rows | 33 helper calls | 2 | implementer-senior | M |
| 9 path, stage, commit, in-progress | 7 | 19 | 6 | 2 | implementer-senior | M |
| 10 hunks and diff | 7-8 | 30 | 22 helper calls | 2 | implementer-senior | M |
| 11 revert, reset, checkout, branch | 5 | 5 | 0 | 2 | implementer-senior | S |
| 12 delete the old mechanism | 16 | 15 | 0 | 4 | implementer-senior | M |
| 13 decode warning and ratchet | 2 | 3 | 0 | 2 | implementer | S |
| 14 seam test and close-out | 3 | 3 | 0 | 1 | test-writer | S |

## Steps

Paths: `Git/` = `RoslynSentinel.Git/`, `Rendering/` = `RoslynSentinel.Rendering/`, `GitOps/` =
`RoslynSentinel.Services.Basic/GitOps/`, `Basic/` = `RoslynSentinel.Tools.Basic/`. Defaults for every step unless it says otherwise:
ties go to the lower-risk option; behaviour not specified here or in Appendix A is a RESCOPE.

### Step 0 - Baseline
- Files: none. Depends on: none. Effect: none. Effort: S
- Change: `RunTest` (suite `full`) on `RoslynSentinel.Tests.Git` and `RoslynSentinel.Tests.Server` at HEAD; record the hash, counts
  and failing test names in this plan.
- Done when: the entry is written. Later steps compare against it; an extra failure is new.
- Defaults: a failure already listed in the roadmap Status or `reference_known_failing_tests.md` is recorded, not fixed.
- Done: baseline at c9c3649a (suite full, 2026-12-05), 0 failures. `Tests.Git` 1265 (1182 passed, 83 skipped); `Tests.Server` 1246
  (1212, 34); `Tests.Git.ProcessState` 145 (128, 17). The last project is run too: its config tests assert Git notes.

### Step 1 - Renderers return a list
- Files: `Rendering/FactRenderer.cs`, `FactRenderDispatcher.cs`, `DocHintRenderer.cs`, `ThreadSafetyHintRenderer.cs`;
  `RoslynSentinel.Tests.Server/DocHintRendererTests.cs`, `ThreadSafetyHintRendererTests.cs`, `FactRenderDispatcherTests.cs`,
  `RenderSeamTests.cs`, `ThreadSafetyEngineMissTests.cs`.
- Depends on: 0. Effect: text-neutral. Effort: S
- Change: `IFactRenderer.Render` and `FactRenderer<TFact>.Render` return `IReadOnlyList<ResponseHint>` (empty, never null). The
  dispatcher adds all of them in order. Tests assert one element or empty; `..._ReturnsNull` becomes `..._ReturnsEmpty`. The fake
  renderers in `FactRenderDispatcherTests.cs:22-36` return lists, and the new dispatcher test goes in that file. The rendered-hint
  helpers (`RenderSeamTests.cs:158-160`, `ThreadSafetyEngineMissTests.cs:47-50`) take the single element of the list.
- Done when: Build 0 errors; `DocHintRendererTests`, `ThreadSafetyHintRendererTests`, `RenderSeamTests`, `FactRenderDispatcherTests`
  and `ThreadSafetyEngineMissTests` pass.
- Defaults: `RenderingResultMarshaller` and `CallToolFailureHandler` need no change; if they do, RESCOPE.
- Done: 4d3bd010

### Step 2 - Error codes
- Files: `GitOps/GitService.cs`, `GitOps/GitRemoteService.cs`, `Git/GitErrorCodes.cs`,
  `RoslynSentinel.Tests.Git/GitToolsSmokeTests.cs`, `GitRemoteConfigToolTests.cs`, `RoslynSentinel.Common/ErrorPolicy/ErrorPolicyClassifier.cs`.
- Depends on: 0. Effect: behaviour-changing: error code `InvalidArguments` becomes `InvalidArgument`, so these refusals classify as
  category InvalidInput instead of Failed. Effort: S
- Change: 16 literals (`GitService.cs:89-152`, `GitRemoteService.cs:59-94`) use `ToolErrorCode.InvalidArgument`; 15 test asserts use
  the same constant; new `GitErrorCodes.RootNotFound = "GitRootNotFound"` (new) replaces the 2 literals.
- Done when: Build 0 errors; the two test files pass; text search finds no `"InvalidArguments"`.
- Defaults: `GitErrorCodes.ToResultStatus` is unchanged. In `ErrorPolicyClassifier.cs` only the stale project name in the comment at
  line 20 is fixed.
- Done: 81eb53c2

### Step 3 - Call argument types
- Files (new): `Basic/GitCallArgs.cs`, `GitRemoteCallArgs.cs`, `LoadSolutionCallArgs.cs`, copying `Basic/ProjectDocCallArgs.cs`.
- Depends on: 0. Effect: text-neutral. Effort: S
- Change: `GitCallArgs` (`ToolName` "Git"): `Operation(GitOperation)`, `Paths(string)`, `Ref(string)`. `GitRemoteCallArgs`
  ("GitRemote"): `Operation(GitRemoteOperation)`, `Action(GitAction)`, `TagName(string)`, `Ref(string)`, `WorktreePath(string)`,
  `ConfigKey(string)`, `ConfigValue(string)`, `DiscardUncommittedChanges()`, `DeleteBranch()` (fixed "true"). `LoadSolutionCallArgs`
  ("LoadSolution"): `SolutionPath(string)`, `ForceReload()` (fixed "true").
- Done when: Build 0 errors; `CallArgsCatalogTests` passes.
- Defaults: only factories Appendix A uses; one it needs beyond this list is added with the same pattern in Step 5.
- Done: c9762039

### Step 4 - Rename the old hint types
- Files (the 7 `RenameSymbol` changes): `Git/GitEngine.cs`, `GitHintTypes.cs`, `GitResult.cs`, `GitOps/GitHintText.cs`,
  `Tests.Git/GitHintApplyTests.cs`, `GitHintRenderLiteralTests.cs`, `GitStageLineRangeTests.cs`.
- Depends on: 0. Effect: text-neutral. Effort: S
- Change: `RenameSymbol` `T:RoslynSentinel.Git.GitHint` -> `GitTextHint`, then `T:RoslynSentinel.Git.GitHintKey` -> `GitTextHintKey`.
- Done when: Build 0 errors; `GitHintApplyTests` and `GitHintRenderLiteralTests` pass.
- Defaults: file names, `GitHintFacts`, `GitHintSlot`, `GitHintTokens` and `[Category("GitHint")]` stay.
- Done: f9ca2edd

### Step 5 - New fact, renderer and renderer tests
- Files: `Git/GitHint.cs` (new), `Git/GitResult.cs`, `Rendering/GitHintRenderer.cs` (new),
  `RoslynSentinel.Tests.Server/GitHintRendererTests.cs` (new).
- Depends on: 1, 3, 4. Effect: text-neutral (no producer yet). Effort: M
- Change: `public enum GitHintKey` (members: Appendix A.1, plus `None`) and
  `public sealed record GitHint(GitHintKey Key) : IEngineHint` with init-only `Name`, `Hash`, `Path` strings and
  `GitRemoteOperation? Operation` (typed, so the renderer parses no text).
  `GitResult` gets `[JsonIgnore] public IReadOnlyList<IEngineHint> Facts { get; set; } = [];`. `GitHintRenderer :
  FactRenderer<GitHint>` returns, per key, the calls of A.1 through `CallBuilder.Call`, purposes as renderer constants, skipping
  uncallable tools. NEW-DTO: `GitHint` replaces the internal `GitTextHint` + `GitHintFacts`; no existing public fact carries a Git
  situation.
- Done when: Build 0 errors; `GitHintRendererTests`, `FactRendererCoverageTests`, `OperationResultFactsTests` and
  `CallArgsCatalogTests` pass.
- Defaults: an unknown key throws `ArgumentOutOfRangeException`, as `GitHintText.Render` does.
- Done: 784f2f96

### Step 6 - Carry facts
- Files: `Git/GitEngine.cs`, `GitOps/GitService.cs`, `GitOps/GitRemoteService.cs`, `GitOps/GitResultErrors.cs` (new).
- Depends on: 5. Effect: text-neutral. Effort: S
- Change: the pre-stage copy at `GitEngine.cs:3237` also sets `Facts = stageResult.Facts`. New static class `GitResultErrors`, same
  accessibility as `GitHintText`, with `ResultError From(GitResult result)`: `ErrorCode` = `result.ErrorKind ?? GitErrorCodes.Fallback`,
  `Message` = `result.Error ?? "Unknown Git error"`, `Detail` = `result.ErrorDetail`, `Facts` = `result.Facts`. Both services use it
  for their final failure (`GitService.cs:216`, `GitRemoteService.cs:118`); `RecordMissingTarget` stays in `GitService`. The copies
  from `FileDiffLoad` and `SelectHunks` gain facts in Step 10; `AppendInProgressAsync` mutates its argument and copies nothing.
- Done when: Build 0 errors; `Tests.Git` matches the Step 0 baseline.
- Defaults: none beyond the above.
- Done: ab699c55

### Step 7 - Calls written in the services
- Files: `GitOps/GitService.cs`, `GitRemoteService.cs`, `GitHintText.cs`, `GitResultErrors.cs`; `Tests.Git/GitHintApplyTests.cs`,
  `GitHintRenderLiteralTests.cs`, `GitToolsSmokeTests.cs`, `GitResultErrorsTests.cs` (new).
- Depends on: 5, 6, 2. Effect: behaviour-changing (wording and placement of three next steps). Effort: S
- Change: add `ResultError RootNotFound(string rootError, GitRootFailure failure)` to `GitResultErrors`: code
  `GitErrorCodes.RootNotFound`, message `rootError`, `Facts` = `RepositoryNotFound` when `failure` is `NoRepositoryFound`, else empty.
  Both services use it (`GitService.cs:94`, `GitRemoteService.cs:64`). Remove `RenderRootFailure`/`JoinRootFailure` and their tests
  (`GitHintApplyTests.cs:240-261`, `GitHintRenderLiteralTests.cs:161-183`); the existing root-failure test at
  `GitToolsSmokeTests.cs:431` expects the bare `rootError`. "hunkFingerprint only goes with hunkIds" gets
  `HunkFingerprintWithoutIds`; the missing commit hash finding adds `CommitHashUnknown` to the result's `Facts`. Messages per A.2.
  New tests: `GitResultErrorsTests.RootNotFound_NoRepositoryFound_CarriesFact`, `.RootNotFound_OtherFailure_CarriesNoFact`, and in
  `GitToolsSmokeTests` `Git_Stage_FingerprintWithoutHunkIds_ReportsFactAsync`.
- Done when: Build 0 errors; `GitResultErrorsTests`, `GitToolsSmokeTests`, `GitHintApplyTests`, `GitHintRenderLiteralTests` pass.
- Defaults: no producer test for `NoRepositoryFound` (the lookup walks up from the test directory, which is inside a repository) or
  for the commit-hash case (needs a concurrent commit).
- Done: 562acdaa

### Steps 8-11 - Move engine sites, one operation group per step
- Files: `Git/GitEngine.cs`, `Git/GitMessages.cs` (new in Step 8: sentences used at 2+ sites), and the test files in the table below.
- Depends on: 6; each of 8-11 on the one before. Effect: behaviour-changing: next steps leave `detail`/`note` and become `Next:`
  sentences or `hints`. Effort: M, M, M, S
- Change: for every Appendix A.2 row of the step's group: set the new message, set `Facts = [new GitHint(...)]`, remove the old
  `Hints` entry and inline token. Goldens assert error code, message literal, facts (key and fields) and `Detail` (null on migrated sites except where the A.2 row keeps one); no call text.
  Group 8: tag, stash, worktree, config and action refusals. Group 9: path, stage, unstage, commit, in-progress. Group 10: hunks,
  line range, diff. Group 11: revert, reset, checkout, branch.
- Helper contracts, Group 8: `TagFailure`, `ConfigFailure`, `StashFailure`, `WorktreeFailure` take
  `(string action, string kind, string error, GitHint? fact = null)` and set `Facts` (empty when null; used by "Fact: none" rows).
  `ConfigFailureText` becomes `(string action, string kind, string error, string? detail, GitHint? fact = null)` for rows
  8.42-8.44; `WorktreeFailureText` is unchanged apart from row text. New `WithFact<T>(T result, GitHint fact)` appends to `Facts`, beside
  `WithHint`. `ActionRefused<T>` takes `GitRemoteOperation operation` instead of `string` (callers `:150, :567, :906`) and sets
  `GitHint(ActionMissing) { Operation = operation }`; its message uses `operation.ToString()`.
- Group 9: `AppendInProgressAsync` appends `GitHint(OperationInProgress)` to `Facts`, never replaces (Group 8 results pass through
  it), and no longer adds hints or sets detail.
- Group 10: `FileDiffLoad.Hints` becomes `IReadOnlyList<IEngineHint>? Facts`. The `SelectHunks` tuple becomes
  `private sealed record GitHunkRefusal(string Kind, string Error, string? Detail, IReadOnlyList<IEngineHint>? Facts)` (new). Each of
  `StageHunksFailure` and `HunksFailure` becomes one method
  `(string path, string kind, string error, string? detail = null, IReadOnlyList<IEngineHint>? facts = null)`; the copies at
  `:1912, :1916, :2664` pass facts and a null detail through. `WithHint` is deleted when its last use is gone.
- Test helpers: each golden file's `AssertGolden` gains `params GitHint[] facts` and compares the result's `Facts` with it (record
  equality), so unmigrated tests pass none. Its `detail` parameter becomes `string?`; migrated tests pass null or the row's literal. `GitHintNoteGoldenTests` has no `AssertGolden`, so its tests assert `Facts` inline. Step 8 adds `GitHintInlineGoldenTagStashTests.Refused_ConfigSetOfDeniedKey_CarriesNoFactAsync` (a non-writable key that `get` also refuses, e.g. `http.token`). Step 8 changes `GitToolsSmokeTests.AssertCoded` (`:1697-1703`) to assert the code and a
  non-empty message only; the calls whose site keeps a detail (`:2486, :2586, :2635, :2799`) assert it themselves. A smoke assert on
  old `Detail`/`Note`/call text becomes an assert on the new message or on the fact key.

| Step | Golden files holding its tests | Other tests to update |
| --- | --- | --- |
| 8 | `GitHintInlineGoldenTagStashTests`, `GitHintInlineGoldenWorktreeTests`, `GitHintInlineGoldenGapTests`, `GitHintNoteGoldenTests`, `GitHintTableGoldenHunksTests`, `GitHintTableGoldenTests` | `GitToolsSmokeTests`: `AssertCoded`, lines 2024, 2324-2325, 2457, 2520, 2589 |
| 9 | `GitHintInlineGoldenCommitMiscTests`, `GitHintSinkGoldenTests`, `GitHintTableGoldenHunksTests`, `GitHintTableGoldenTests` | `GitToolsSmokeTests`: lines 1542, 1569, 1712-1713, 1771, 1783-1784, 1811, and the amend-pushed and abort tests (add the fact assert) |
| 10 | `GitHintInlineGoldenHunkStageTests`, `GitHintInlineGoldenGapTests`, `GitHintNoteGoldenTests`, `GitHintSinkGoldenTests`, `GitHintTableGoldenHunksTests` | `GitStageLineRangeTests.cs:288`; at `:314` replace the `Detail` assert (it passes on null) with a fact assert |
| 11 | `GitHintInlineGoldenCommitMiscTests`, `GitHintTableGoldenTests` | `GitToolsSmokeTests`: lines 1226, 1846; `GitRevertTrailerTests.cs:435` |

- Done when: Build 0 errors; `Tests.Git` matches the baseline; no row of the group still produces a `GitTextHint`.
- Defaults: a `detail` that would be `""` is null; a site found that Appendix A.2 does not list is a RESCOPE. The golden-file mapping
  was made from test names; a test of the group found in another golden file is updated there.
- Done: Step 8 a7dee22c, Step 9 6e1f0413, Step 10 2d4c1f68, Step 11 9bd59977 (no A.2 departures)

### Step 12 - Delete the old mechanism
- Files: delete `Git/GitHintTypes.cs`, `GitOps/GitHintText.cs`, `GitOps/GitHintApplyingOperations.cs`,
  `Tests.Git/GitHintApplyTests.cs`, `GitHintRenderLiteralTests.cs`; add `GitOps/GitTruncationWarnings.cs` (new: `TruncationWarning`
  and `IsStatusCapped` moved unchanged); edit `Git/GitEngine.cs`, `Git/GitResult.cs`, `Git/GitStatusResult.cs`, both services,
  `Tests.Git/GitHintSinkGoldenTests.cs:283`, `docs/current/references/reference_architecture_map.md` (line 24 describes the old
  mechanism), and the comments naming deleted types in `Tests.Git/GitHintTableGoldenTests.cs:11`, `GitHintTableGoldenHunksTests.cs:11`,
  `GitHintSinkGoldenTests.cs:17`.
- Depends on: 7, 11. Effect: text-neutral. Effort: M
- Change: remove `Hints`, `HintsForErrorOnlyCopy`, any `Hints` plumbing left in `GitEngine.cs`, and the comments naming the old types
  (`GitEngine.cs:1297`, `GitStatusResult.cs:15`); the services construct `GitEngine` without the decorator; files deleted with
  `DeleteFile`.
- Done when: Build 0 errors; text search finds no `GitTextHint`, `GitHintText`, `GitHintSlot`, `[[hint:` in `.cs` files; `Tests.Git`
  matches the baseline minus the deleted tests.
- Defaults: a deleted test whose case `GitHintRendererTests` does not cover is added there first.
- Done: e2d1a8af (added `Render_NoneOrUndefinedKey_Throws`; the other old cases were covered or tested only deleted code)

### Step 13 - Decode warning and tool-name ratchet
- Files: `Git/GitEngine.cs` (`DetectDecodeCorruption`), `RoslynSentinel.Tests.Server/GitToolNameRatchetTests.cs` (new).
- Depends on: 12. Effect: behaviour-changing (the warning no longer names two tools, Q9). Effort: S
- Change: in the U+FFFD warning "re-check the source file directly (ReadFile/GetFileOutline) rather than trusting this text for
  anything non-ASCII." becomes "check the source file directly rather than trusting this text for anything non-ASCII."; in the C1
  warning "re-check the source file directly (ReadFile/GetFileOutline) rather than trusting this text." becomes "check the source
  file directly rather than trusting this text." Leave the literal holding the non-ASCII mojibake example untouched. The test parses
  every `Git/` source file (skipping `bin`/`obj`), looks only at string and interpolated-text tokens (as `ToolHintRatchetTests`
  does), and fails on a case-sensitive whole-word registered tool name other than `Git`. A second test in the file,
  `Scanner_LiteralNamingATool_IsReported`, feeds the scanner a source string that names a tool and asserts one hit.
- Done when: Build 0 errors; both tests pass.
- Defaults: no baseline file; the allowed count is zero.
- Done: 4ed02259

### Step 14 - Seam test and close-out
- Files: `RoslynSentinel.Tests.Server/GitHintRenderSeamTests.cs` (new); this plan; `docs/current/TODO.md`. The `test-writer` lane writes
  only the test; the supervisor does the table comparison and the TODO.md edit.
- Depends on: 13. Effect: none. Effort: S
- Change: add the seam test, `Category("OutOfProcess")` (test table; pattern `ThreadSafetyEngineMissTests.cs:35`); compare Appendix
  A.2 with the built text and correct the table; in TODO.md close only the `GitHintText` part of the notes-into-`hints` item
  (line 65, also mentioned at line 83) if met.
- Done when: the test passes; `Tests.Git` and `Tests.Server` (suite `full`) match the baseline; no `NotImplementedException` in the plan's files.
- Defaults: a mismatch between table and code that changes meaning is reported, not edited away.
- Done: 751170d5 (seam test). Table comparison (explore-tier2, 2026-12-05): all 47 keys and 87 site rows read against the built
  code; no meaning change. A.2 line numbers are pre-migration and stale; 10.7 drops a duplicate `stage` call (same meaning); 8.1 writes
  `operation.ToString()` where the table says "unchanged" (same output). The table is left as written. Closing run at 751170d5:
  suite full, 14 projects, 0 failures; build warnings 134, same as the baseline run.

## Test table

In `Tests.Server` unless stated. "Literal" is the Q28 exception.

| Test | Behaviour | Fixture | Asserts / pass | Heavy? |
| --- | --- | --- | --- | --- |
| `FactRenderDispatcherTests.Render_RendererReturnsSeveralHints_AllInFactOrder` | Q21 | stub renderer | order and count | no |
| `GitHintRendererTests.Render_Key_CallsToolsWithArguments` (case per key) | A.1 | none | tool, arguments, purpose literal | no |
| `GitHintRendererTests.Render_ToolNotCallable_OmitsThatCall` (`Git`, `GitRemote`, `LoadSolution`) | Q5 | predicate | the other calls remain | no |
| `GitHintRendererTests.Render_EveryKeyExceptNone_HasACase` | no key unrendered | none | enum values equal case keys | no |
| existing `GitHint*GoldenTests` (`Tests.Git`) | engine message and fact per site | temp repo, `FakeWorkspaceManager` | code, message literal, fact key and fields | real git, as today |
| `GitToolsSmokeTests` (code asserts, root failure, `Git_Stage_FingerprintWithoutHunkIds_ReportsFactAsync`) (`Tests.Git`) | Q24, Q8 | as today | code, fact | real git, as today |
| `GitResultErrorsTests.RootNotFound_NoRepositoryFound_CarriesFact`, `.RootNotFound_OtherFailure_CarriesNoFact` (`Tests.Git`) | Q8 | none | code, message, facts | no |
| `GitHintInlineGoldenTagStashTests.Refused_ConfigSetOfDeniedKey_CarriesNoFactAsync` (`Tests.Git`) | Q30 omitted fact | as today | code, no facts | real git, as today |
| `GitToolNameRatchetTests.Scanner_LiteralNamingATool_IsReported` | Q11 scanner works | source string | one hit | no |
| the amend-pushed and abort tests in `GitToolsSmokeTests`, `GitRevertTrailerTests` no-commit test (`Tests.Git`) | Q29 | as today | message, fact key | real git, as today |
| `GitHintRenderSeamTests.MissingTagDelete_FailureMessageCarriesNextCall` | halves connect | temp repo, real `GitRemoteTools`, marshaller | message contains the formatted call from `CallBuilder.Format` | yes: only test of engine to wire |
| `GitToolNameRatchetTests.GitStringLiterals_NameNoTool` | Q11 | source files | zero hits | no |
| existing `CallArgsCatalogTests`, `FactRendererCoverageTests`, `OperationResultFactsTests` | new types are legal | reflection | pass | no |

Measurement: none beyond tests; Git is not a model-eval subject (Decision, "same information").

## Appendix A - situations and sites

Read from source on 2026-12-05. Line numbers are `RoslynSentinel.Git/GitEngine.cs` unless a file is named.

### A.1 Situation keys

Notation: `Git[...]` = `GitCallArgs`, `GitRemote[...]` = `GitRemoteCallArgs`, `LoadSolution[...]` = `LoadSolutionCallArgs`. Calls are
listed in render order; the quoted text is the exact purpose. 47 keys besides `None`.

| Key | Reads | Calls and purposes |
| --- | --- | --- |
| `ActionMissing` | `Operation` | `GitRemote[Operation({Operation}), Action(list)]` "to list the existing entries, as an example of passing action" |
| `ConfigActionMissing` | - | `GitRemote[Operation(config), Action(get), ConfigKey("user.name")]` "to read one key, as an example of passing action" |
| `ConfigValueMissing` | - | `GitRemote[Operation(config), Action(set), ConfigKey("user.name"), ConfigValue("Ada")]` "to set a value, as an example of passing configValue" |
| `TagNameMissing` | - | `GitRemote[Operation(tag), Action(create), TagName("v1.0.0")]` "to create a tag, as an example of passing tagName" |
| `TagAlreadyExists` | `Name` | `GitRemote[Operation(tag), Action(list)]` "to inspect the existing tags"<br>`GitRemote[Operation(worktree), Action(list)]` "to inspect the existing worktrees"<br>`GitRemote[Operation(branch)]` "to inspect the existing branches"<br>`GitRemote[Operation(tag), Action(delete), TagName({Name})]` "to delete the existing tag before recreating it" |
| `AlreadyExists` | - | `GitRemote[Operation(tag), Action(list)]` "to inspect the existing tags"<br>`GitRemote[Operation(worktree), Action(list)]` "to inspect the existing worktrees"<br>`GitRemote[Operation(branch)]` "to inspect the existing branches" |
| `TargetNotFound` | - | `GitRemote[Operation(tag), Action(list)]` "to check the exact tag name, then retry"<br>`GitRemote[Operation(stash), Action(list)]` "to check the stash entries, then retry"<br>`GitRemote[Operation(worktree), Action(list)]` "to check the exact worktree path, then retry"<br>`GitRemote[Operation(branch)]` "to check the exact branch name, then retry" |
| `TagDeleted` | `Name`, `Hash` | `GitRemote[Operation(tag), Action(create), TagName({Name}), Ref({Hash})]` "to undo the delete" |
| `StashIndexMissing` | - | `GitRemote[Operation(stash), Action(list)]` "to see every entry" |
| `WorkingTreeDirty` | - | `Git[Operation(commit)]` "to commit the changes first"<br>`GitRemote[Operation(stash), Action(push)]` "to stash the changes first"<br>`Git[Operation(status)]` "to list the changed paths" |
| `StashConflict` | - | `GitRemote[Operation(checkout)]` "to check out the commit or branch the stash was created on, then apply again"<br>`GitRemote[Operation(stash), Action(list)]` "to see where each entry was made" |
| `StashRollbackUnverified` | - | `Git[Operation(status)]` "to see the tree before editing"<br>`GitRemote[Operation(stash), Action(list)]` "to see the stash entries" |
| `StashRestoreUnverified` | - | `Git[Operation(status)]` "to see the tree before editing" |
| `NothingToStash` | - | `Git[Operation(status)]` "to see what changed" |
| `StashChangedDisk` | - | `LoadSolution[ForceReload()]` "to reload before editing C#" |
| `StashCountMismatch` | - | `LoadSolution[ForceReload()]` "to reload before editing C#"<br>`GitRemote[Operation(stash), Action(list)]` "to check the stash entries" |
| `WorktreeBranchMissing` | - | `GitRemote[Operation(branch)]` "to list the existing branches" |
| `WorktreeStateUnknown` | - | `GitRemote[Operation(worktree), Action(list)]` "to check the worktree's state" |
| `WorktreeAdded` | - | `LoadSolution[SolutionPath("<path to .slnx>")]` "to work in the new worktree" |
| `WorktreeRemoveMain` | - | `GitRemote[Operation(worktree), Action(list)]` "to see which entry has IsMain false" |
| `WorktreeRemoveCurrent` | - | `LoadSolution[SolutionPath("<path to .slnx>")]` "to load a solution in a different worktree, then remove this one from there" |
| `WorktreeRemoveDirty` | `Path` | `GitRemote[Operation(worktree), Action(remove), WorktreePath({Path}), DiscardUncommittedChanges()]` "to delete it anyway and permanently lose those changes" |
| `WorktreeBranchKept` | - | `GitRemote[Operation(branch), DeleteBranch()]` "to delete the kept branch once merged" |
| `PathNotFound` | - | `Git[Operation(status)]` "to list changed and untracked paths" |
| `NothingToCommit` | - | `Git[Operation(stage), Paths("...")]` "to stage changes first"<br>`Git[Operation(status)]` "to see what changed" |
| `CommitLeftStaged` | - | `Git[Operation(unstage)]` "to undo the staging" |
| `OperationInProgress` | - | `Git[Operation(abort)]` "to back out of the in-progress operation" |
| `HunkUnsupported` | - | `Git[Operation(stage), Paths("<path>")]` "to stage the whole file instead" |
| `HunkSelectionInvalid` | - | `Git[Operation(hunks), Paths("<path>")]` "to list the hunks and their hunkIds" |
| `HunkCutUnsupported` | `Path` | `Git[Operation(hunks), Paths({Path})]` "to list the hunks and pass their hunkIds"<br>`Git[Operation(stage), Paths({Path})]` "to stage the whole file" |
| `HunkStale` | `Path` | `Git[Operation(hunks), Paths({Path})]` "to pick again with the new hunkFingerprint" |
| `HunkIndexChanged` | `Path` | `Git[Operation(hunks), Paths({Path})]` "to list the current hunks and select again"<br>`Git[Operation(stage), Paths({Path})]` "to stage the whole file" |
| `HunkApplyRejected` | - | `Git[Operation(hunks), Paths("<path>")]` "to list the hunks again and pick again"<br>`Git[Operation(stage), Paths("<path>")]` "to stage the whole file" |
| `HunksListed` | `Path` | `Git[Operation(stage), Paths({Path})]` "to stage the chosen hunks" |
| `StagedCountMismatch` | - | `Git[Operation(diff), Ref("staged")]` "to verify what was staged" |
| `NoUnstagedChanges` | - | `Git[Operation(status)]` "to see what changed"<br>`Git[Operation(diff), Ref("staged"), Paths("...")]` "to check whether the change is already staged" |
| `DiffFailed` | - | `Git[Operation(status)]` "to check the repository state before retrying" |
| `ResetRefMissing` | - | `Git[Operation(unstage)]` "to unstage without moving HEAD" |
| `RevertRefMissing` | - | `Git[Operation(log)]` "to get a commit hash for ref" |
| `CheckoutBranchMissing` | - | `GitRemote[Operation(branch)]` "to list the existing branches"<br>`GitRemote[Operation(checkout)]` "to switch once the branch is chosen" |
| `RepositoryNotFound` | - | `LoadSolution[SolutionPath("<path to .slnx>")]` "to load a solution inside the repository first, if it is elsewhere" |
| `HunkFingerprintWithoutIds` | - | `Git[Operation(hunks)]` "to get hunkIds" |
| `CommitHashUnknown` | - | `Git[Operation(log)]` "to find the commit" |
| `AmendPublished` | - | `Git[Operation(revert), Ref("HEAD")]` "to undo the pushed commit" |
| `NothingToAbort` | - | `Git[Operation(status)]` "to see the current state" |
| `RevertStaged` | - | `Git[Operation(commit)]` "to finalise the revert" |
| `ConfigValueReadable` | `Name` | `GitRemote[Operation(config), Action(get), ConfigKey({Name})]` "to read the key's current value" |

No factory beyond Step 3's list is needed. `GitHint.Operation` is `GitRemoteOperation?`, set by `ActionRefused` (Group 8), and
goes straight into `GitRemoteCallArgs.Operation`.

Old keys (49), each with the new key(s) that absorb it:

- Message only: `IgnoredPath`, `RefRequiredWorktree`, `InvalidName`, `Refused`, `IndexLocked`, `HookRejected`.
- Same name kept: `PathNotFound`, `NothingToCommit`, `OperationInProgress`, `TargetNotFound`, `WorkingTreeDirty`, `StashConflict`,
  `HunkUnsupported`.
- Refusals: `RefRequiredReset` -> `ResetRefMissing`; `RefRequiredRevert` -> `RevertRefMissing`; `RefRequiredCheckout`,
  `GitRemoteCheckoutCall` -> `CheckoutBranchMissing`; `RefRequiredStash` -> `StashIndexMissing`; `RefRequiredTag` ->
  `TagNameMissing`; `PassActionExample` -> `ActionMissing`; `ConfigActionUsage` -> `ConfigActionMissing`; `ConfigValueRequired` ->
  `ConfigValueMissing`.
- Tag and exists: `AlreadyExists` -> `AlreadyExists`, `TagAlreadyExists`; `TagDeleteCall` -> `TagAlreadyExists`;
  `TagCreateUndoCall` -> `TagDeleted`.
- Stash: `NoChanges` -> `NothingToStash`, `NoUnstagedChanges`; `StashListCall` -> `StashCountMismatch`; `GitStatusCall` ->
  `StashRestoreUnverified`, `StashRollbackUnverified`; `StashRollbackUnverified` -> `StashRollbackUnverified`; `StashDiskNote` ->
  `StashChangedDisk`, `StashCountMismatch`.
- Worktree: `WorktreeBranchNotFoundOptions` -> `WorktreeBranchMissing`; `WorktreeListCall` -> `WorktreeStateUnknown`;
  `WorktreeOnlyLinkedRemovable` -> `WorktreeRemoveMain`; `WorktreeRemoveCurrentSwitch` -> `WorktreeRemoveCurrent`;
  `WorktreeRemoveDiscardCall` -> `WorktreeRemoveDirty`; `WorktreeAddNote` -> `WorktreeAdded`; `GitRemoteBranchDeleteCall` ->
  `WorktreeBranchKept`.
- Hunks: `HunkSelection` -> `HunkSelectionInvalid`, `HunkCutUnsupported`; `HunkStale` -> `HunkStale`, `HunkIndexChanged`;
  `GitHunksCall` -> `HunkSelectionInvalid`; `GitHunksPathCall` -> `HunkStale`, `HunkCutUnsupported`, `HunkIndexChanged`;
  `GitStagePathCall` -> `HunksListed`, `HunkCutUnsupported`, `HunkIndexChanged`; `GitStageAnyPathsCall` -> `HunkUnsupported`;
  `HunkApplyRejectedNextStep` -> `HunkApplyRejected`; `GitDiffStagedCall` -> `StagedCountMismatch`; `GitDiffStagedAnyPathsCall` ->
  `NoUnstagedChanges`; `GitDiffFailedRetry` -> `DiffFailed`.
- Commit and in-progress: `GitUnstageCall` -> `CommitLeftStaged`; `GitAbortCall` -> `OperationInProgress`.
- Service sites (no old key): `RepositoryNotFound`, `HunkFingerprintWithoutIds`, `CommitHashUnknown`.
- Engine plain-text calls (no old key, Q29 and Q30): `AmendPublished`, `NothingToAbort`, `RevertStaged`, `ConfigValueReadable`.

### A.2 Sites (old and new)

Notation: E = `Error`, D = `ErrorDetail`/`Detail`, N = `Note`, W = `Warning`. In "Old", `{Tool(...)}` is the `ToolCallHint.Call`
rendering of that call (it also fills required parameters with placeholders). Other `{...}` are interpolated values; `stash@{index}`
has literal braces around the index. "Fact" lists `new GitHint(key)` with its fields, in order; "none" means no fact. Unless a row
says otherwise, the new `Detail` is null. Code `Fallback` marks a site that sets no `ErrorKind`.

#### Shared messages (`GitMessages`, new in Step 8)

- `RepoRelativePaths`: "Paths must be repo-relative and inside the repository root; retry with exact names."
- `RetryWithChangedPaths`: "Nothing to act on; retry with the paths that have changes."
- `TrackedFilesChangedOnDisk`: "Tracked files changed on disk."
- `InvalidName`: "Use a name that git accepts, then retry."
- `WorktreePathForm`: "worktreePath is an absolute path outside the repository."
- `NeverOverwritten`: "An existing tag, branch or worktree is never overwritten; a different name or path avoids the clash."
- `NoTextHunks`: "Only a file kind with text hunks can be staged by hunk."
- `HunkSelectionForm`: "Pass hunkIds or lineRange exactly as operation=hunks lists them."
- `IgnoredPaths(names, verb, closing)`: "The following paths are ignored by .gitignore: {names}. git add -f is not offered, so ignored
  files are never force-added. Remove them from the list or un-ignore them in .gitignore to {verb} them, then retry. {closing}"
- `IndexLocked(lockPath)`: "Another git process holds {lockPath}. Wait for it to finish and retry the commit; if no git process is
  running, the lock is stale and deleting that file clears it."

#### Group 7 (services)

- **7.1** `GitOps/GitService.cs:94`, `GitOps/GitRemoteService.cs:64`, root lookup; `GitErrorCodes.RootNotFound` ("GitRootNotFound")
  - Old: E "{rootError}", plus for `NoRepositoryFound` only " If the repository is elsewhere, call
    {LoadSolution(solutionPath: "<path to .slnx>")} with a solution inside it first."
  - New: E "{rootError}"
  - Fact: `RepositoryNotFound` when the failure is `NoRepositoryFound`, else none
- **7.2** `GitOps/GitService.cs:131`, `GitTool`; `InvalidArgument` (after Step 2)
  - Old: E "hunkFingerprint only goes with hunkIds. Pass hunkIds (from {Git(operation: hunks)}) with it, or use lineRange without a
    fingerprint."
  - New: E "hunkFingerprint only goes with hunkIds. Pass hunkIds with it, or use lineRange without a fingerprint."
  - Fact: `HunkFingerprintWithoutIds`
- **7.3** `GitOps/GitService.cs:205`, `GitTool`; success (warning finding)
  - Old: finding "The {operation} succeeded but its CommitHash could not be established (another session probably committed in the
    same moment). CommitHash is empty rather than a guess; find the commit with {Git(operation: log)}."
  - New: finding "The {operation} succeeded but its CommitHash could not be established (another session probably committed in the
    same moment). CommitHash is empty rather than a guess."
  - Fact: `CommitHashUnknown`, added to the result's `Facts`

#### Group 8 (tag, stash, worktree, config and action refusals)

- **8.1** `:96` `ActionRefused` (callers `:150` tag, `:567` stash, `:906` worktree); `ActionRequired`
  - Old: E "operation={operation} needs action to be one of: {validList} (got {got}). Nothing was changed." D "Pass action, e.g.
    {GitRemote(operation: {operation}, action: list)}."
  - New: E unchanged
  - Fact: `ActionMissing(Operation={operation})`
- **8.2** `:180` `ConfigAsync`; `ActionRequired`
  - Old: E "operation=config needs action to be one of: get, set, unset (got {action}). Nothing was changed." D "Valid actions are get,
    set and unset; get takes configKey, set takes configKey and configValue, unset takes configKey. For example
    {GitRemote(operation: config, action: get, configKey: "user.name")}."
  - New: E "operation=config needs action to be one of: get, set, unset (got {action}). get takes configKey, set takes configKey and
    configValue, unset takes configKey. Nothing was changed."
  - Fact: `ConfigActionMissing`
- **8.3** `:250` `ConfigWriteAsync`; `ActionRequired`
  - Old: E "action=set needs configValue (got none). Nothing was changed." D "Pass configValue with action=set; an empty string is a
    valid value. For example {GitRemote(operation: config, action: set, configKey: "user.name", configValue: "Ada")}."
  - New: E "action=set needs configValue (got none); an empty string is a valid value. Nothing was changed."
  - Fact: `ConfigValueMissing`
- **8.4** `:437` `TagCreateAsync`; `RefRequired`
  - Old: E "Git tag create needs tagName. Nothing was changed." D "Pass tagName, e.g.
    {GitRemote(operation: tag, action: create, tagName: "v1.0.0")}."
  - New: E "git tag create needs tagName. Nothing was changed."
  - Fact: `TagNameMissing`
- **8.5** `:450` `TagCreateAsync`; `InvalidName`
  - Old: E "'{name}' is not a valid tag name (no spaces, '..', '~', '^', ':', leading '-' or trailing '.lock'). Nothing was changed."
    D "Use a name that git accepts: no spaces, no '..', '~', '^', ':' or trailing '.lock'. Then retry."
  - New: E "'{name}' is not a valid tag name (no spaces, '..', '~', '^', ':', leading '-' or trailing '.lock'). Nothing was changed."
    + " " + `GitMessages.InvalidName`
  - Fact: none
- **8.6** `:458` `TagCreateAsync`; `AlreadyExists`
  - Old: E "Tag '{name}' already exists (points at {existingHash}). This tool never overwrites or moves a tag. Use a new name, or
    delete it first ({GitRemote(operation: tag, action: delete, tagName: {name})}) and recreate. Nothing was changed." D "Use a
    different name or path, or inspect the existing entry first with {GitRemote(operation: tag, action: list)},
    {GitRemote(operation: worktree, action: list)} or {GitRemote(operation: branch)}. This tool never overwrites an existing tag,
    branch or worktree."
  - New: E "Tag '{name}' already exists (points at {existingHash}). An existing tag is never overwritten or moved. Use a new name, or
    delete it first and recreate. Nothing was changed."
  - Fact: `TagAlreadyExists(Name={name})`
- **8.7** `:471` `TagCreateAsync`; `TargetNotFound`
  - Old: E "Ref '{target}' does not resolve to a commit. Nothing was changed." D "Check the exact name with
    {GitRemote(operation: tag, action: list)}, {GitRemote(operation: stash, action: list)},
    {GitRemote(operation: worktree, action: list)} or {GitRemote(operation: branch)}, then retry." (this D = "TargetNotFound text")
  - New: E unchanged
  - Fact: `TargetNotFound`
- **8.8** `:500` `TagDeleteAsync`; `RefRequired`
  - Old: E "Git tag delete needs tagName. Nothing was changed." D "Pass tagName, e.g.
    {GitRemote(operation: tag, action: create, tagName: "v1.0.0")}."
  - New: E "git tag delete needs tagName. Nothing was changed."
  - Fact: `TagNameMissing`
- **8.9** `:515` `TagDeleteAsync`; `TargetNotFound`
  - Old: E "Tag '{name}' does not exist. {listed} Nothing was changed." D TargetNotFound text (8.7)
  - New: E unchanged
  - Fact: `TargetNotFound`
- **8.10** `:533`, `:543` `TagDeleteAsync`; success
  - Old: N "Deleted locally only. To undo: {GitRemote(operation: tag, action: create, tagName: {name}, ref: {previous})}." and, if
    annotated, " The tag was annotated; its message and tagger are not restored by that call (pass message to make the recreated tag
    annotated)."
  - New: N "Deleted locally only." and, if annotated, " The tag was annotated; recreating it does not restore its message and tagger
    (pass message to make the recreated tag annotated)."
  - Fact: `TagDeleted(Name={name}, Hash={previous})`
- **8.11** `:592` `StashRestoreAsync`; `RefRequired`
  - Old: E "Git stash {action} needs stashIndex (0 = newest). Nothing was changed." D "Pass stashIndex (0 = newest).
    {GitRemote(operation: stash, action: list)} shows every entry."
  - New: E "git stash {action} needs stashIndex (0 = newest). Nothing was changed."
  - Fact: `StashIndexMissing`
- **8.12** `:601` `StashRestoreAsync`; `TargetNotFound`
  - Old: E "stash@{index} does not exist: the stash has {entriesBefore} {entry|entries}. Nothing was changed." D TargetNotFound text
  - New: E unchanged
  - Fact: `TargetNotFound`
- **8.13** `:610` `StashRestoreAsync`; `WorkingTreeDirty`
  - Old: E "Cannot {action} stash@{index}: the tracked tree has uncommitted changes in: {paths}. Nothing was changed." D "Commit them
    ({Git(operation: commit)}) or stash them ({GitRemote(operation: stash, action: push)}) first; applying onto a dirty tree can mix
    the two sets of changes. {Git(operation: status)} lists the changed paths."
  - New: E "Cannot {action} stash@{index}: the tracked tree has uncommitted changes in: {paths}. Commit or stash them first; applying
    onto a dirty tree can mix the two sets of changes. Nothing was changed."
  - Fact: `WorkingTreeDirty`
- **8.14** `:622`, `:630-631` `StashRestoreAsync`; success
  - Old: N "Tracked files changed on disk; call {LoadSolution(forceReload: true)} before editing C#. Staged state is not restored
    (--index is not used)." then either " stash@{index} was applied and dropped; {n} stash {entry|entries} left.", or " stash@{index}
    was applied and kept; {n} stash {entry|entries} total.", or " Expected {expected} stash entries afterwards but found {n}; check
    {GitRemote(operation: stash, action: list)}."
  - New: N `GitMessages.TrackedFilesChangedOnDisk` + " Staged state is not restored (--index is not used)." then the same two count
    sentences, or " Expected {expected} stash entries afterwards but found {n}."
  - Fact: count as expected `StashChangedDisk`; otherwise `StashCountMismatch` only
- **8.15** `:660-661` `StashRestoreAsync`, unverified failure; `Fallback`, or `OperationInProgress` when mid-operation
  - Old: E "git stash {action} failed: {stderr}. The tree could not be verified clean afterwards[ (tracked changes in: {paths})];
    stash entries: {entriesNow} (was {entriesBefore}). The stash entry was kept. Run {Git(operation: status)} before editing." (the
    in-progress advice and D of 9.1 follow when mid-operation)
  - New: E "git stash {action} failed: {stderr}. The tree could not be verified clean afterwards[ (tracked changes in: {paths})];
    stash entries: {entriesNow} (was {entriesBefore}). The stash entry was kept. Check the tree before editing."
  - Fact: `StashRestoreUnverified`, then 9.1's fact when mid-operation (`AppendInProgressAsync` appends, never replaces)
- **8.16** `:700` `StashRollbackConflictAsync`, verified rollback; `StashConflict`
  - Old: E "Applying stash@{index} conflicts with the current tree in: {paths}. The attempt was rolled back (git reset --merge): the
    tracked tree is clean again and stash@{index} was kept. Nothing was changed." D "Check out the commit or branch the stash was
    created on ({GitRemote(operation: checkout)}), then apply again; {GitRemote(operation: stash, action: list)} shows where each
    entry was made."
  - New: E "Applying stash@{index} conflicts with the current tree in: {paths}. The attempt was rolled back (git reset --merge): the
    tracked tree is clean again and stash@{index} was kept. Nothing was changed. Apply it again from the commit or branch it was
    created on."
  - Fact: `StashConflict`
- **8.17** `:704-705` `StashRollbackConflictAsync`, unverified rollback; `StashConflict`
  - Old: E "Applying stash@{index} conflicts, and the rollback could not be verified ({failed}). The stash entry was kept. Run
    {Git(operation: status)} before editing." D "Call {Git(operation: status)} to see the tree;
    {GitRemote(operation: stash, action: list)} shows the stash entries."
  - New: E "Applying stash@{index} conflicts, and the rollback could not be verified ({failed}). The stash entry was kept. Check the
    tree before editing."
  - Fact: `StashRollbackUnverified` (the duplicate status call is dropped)
- **8.18** `:721` `StashPushAsync`, path outside the repo; `PathNotFound`
  - Old: E "{pathError}. Nothing was changed." D "Paths must be repo-relative and inside the repository root. Call
    {Git(operation: status)} to list changed and untracked paths, then retry with exact names." (this D = "PathNotFound text")
  - New: E "{pathError}. Nothing was changed." + " " + `GitMessages.RepoRelativePaths`
  - Fact: `PathNotFound`
- **8.19** `:744` `StashPushAsync`, nothing to stash; `NoChanges`
  - Old: E "Nothing to stash: no modified tracked files[, and no untracked files][ among the named paths]. Nothing was changed." D
    "Nothing to act on. Call {Git(operation: status)} to see what changed, then retry with the paths that have changes." (this D =
    "NoChanges text")
  - New: E "Nothing to stash: no modified tracked files[, and no untracked files][ among the named paths]. Nothing was changed." +
    " " + `GitMessages.RetryWithChangedPaths`
  - Fact: `NothingToStash`
- **8.20** `:762` `StashPushAsync`, pathspec matched nothing; `PathNotFound`
  - Old: E "{stderr}. Nothing was changed." D PathNotFound text
  - New: E "{stderr}. Nothing was changed." + " " + `GitMessages.RepoRelativePaths`
  - Fact: `PathNotFound`
- **8.21** `:775` `StashPushAsync`, no entry created; `NoChanges`
  - Old: E "Nothing was stashed: git reported success but no stash entry was created. Nothing was changed." D NoChanges text
  - New: E "Nothing was stashed: git reported success but no stash entry was created. Nothing was changed." + " " +
    `GitMessages.RetryWithChangedPaths`
  - Fact: `NothingToStash`
- **8.22** `:785` `StashPushAsync`; success
  - Old: N "Tracked files changed on disk; call {LoadSolution(forceReload: true)} before editing C#. Staged changes come back
    unstaged on pop/apply (--index is not used)."
  - New: N `GitMessages.TrackedFilesChangedOnDisk` + " Staged changes come back unstaged on pop/apply (--index is not used)."
  - Fact: `StashChangedDisk`
- **8.23** `:1062` `WorktreeAddAsync`; `RefRequired`
  - Old: E "Git worktree add needs {missing}. Nothing was changed." D "Pass worktreePath (absolute, outside the repo) and, for add,
    branchName."
  - New: E "git worktree add needs {missing}. " + `GitMessages.WorktreePathForm` + " add also takes branchName. Nothing was changed."
  - Fact: none
- **8.24** `:1086` `WorktreeAddAsync`, path inside the repo; `Refused`
  - Old: E "A worktree inside the repository would be compiled into the loaded solution and shows up in this repo's diffs (the
    Worktree/ trap). Use a sibling directory,{example| outside the repository root}. Nothing was changed." D "Take the safe
    alternative the message names, then retry. Nothing was changed."
  - New: E unchanged (D only repeated it)
  - Fact: none
- **8.25** `:1095` `WorktreeAddAsync`, startPoint without createBranch; `Refused`
  - Old: E "startPoint '{startPoint}' was supplied without createBranch=true, so it would be ignored. Pass createBranch=true to create
    the branch from it, or omit startPoint to add a worktree for the existing branch. Nothing was changed." D as 8.24
  - New: E unchanged (D only repeated it)
  - Fact: none
- **8.26** `:1107` `WorktreeAddAsync`; `InvalidName`
  - Old: E "'{branch}' is not a valid branch name (no spaces, '..', '~', '^', ':', leading '-' or trailing '.lock'). Nothing was
    changed." D as 8.5
  - New: E "'{branch}' is not a valid branch name (no spaces, '..', '~', '^', ':', leading '-' or trailing '.lock'). Nothing was
    changed." + " " + `GitMessages.InvalidName`
  - Fact: none
- **8.27** `:1113` `WorktreeAddAsync`, path not empty; `AlreadyExists`
  - Old: E "Path '{path}' already exists and is not empty; a worktree cannot be added there. Nothing was changed." D "Use a different
    name or path, or inspect the existing entry first with {GitRemote(operation: tag, action: list)},
    {GitRemote(operation: worktree, action: list)} or {GitRemote(operation: branch)}. This tool never overwrites an existing tag,
    branch or worktree." (this D = "AlreadyExists text")
  - New: E "Path '{path}' already exists and is not empty; a worktree cannot be added there. Nothing was changed." + " " +
    `GitMessages.NeverOverwritten`
  - Fact: `AlreadyExists`
- **8.28** `:1119` `WorktreeAddAsync`, branch missing; `TargetNotFound`
  - Old: E "Branch '{branch}' does not exist. Nothing was changed." D "Pass createBranch=true to create it (optionally with
    startPoint), or list the existing branches with {GitRemote(operation: branch)}."
  - New: E "Branch '{branch}' does not exist. Pass createBranch=true to create it (optionally with startPoint). Nothing was changed."
  - Fact: `WorktreeBranchMissing`
- **8.29** `:1124` `WorktreeAddAsync`, branch exists with createBranch; `AlreadyExists`
  - Old: E "Branch '{branch}' already exists, and this tool does not silently reuse it for a new worktree. Pass createBranch=false to
    check the existing branch out in the new worktree, or choose a new branch name. Nothing was changed." D AlreadyExists text
  - New: E "Branch '{branch}' already exists and is not silently reused for a new worktree. Pass createBranch=false to check the
    existing branch out in the new worktree, or choose a new branch name. Nothing was changed." + " " +
    `GitMessages.NeverOverwritten`
  - Fact: `AlreadyExists`
- **8.30** `:1136` `WorktreeAddAsync`; `TargetNotFound`
  - Old: E "startPoint '{baseRef}' does not resolve to a commit. Nothing was changed." D TargetNotFound text
  - New: E unchanged
  - Fact: `TargetNotFound`
- **8.31** `:1150` `WorktreeAddAsync`, branch checked out elsewhere; `AlreadyExists`
  - Old: E "Branch '{branch}' is already checked out in the worktree at '{holder.Path}'; a branch can be checked out in only one
    worktree. Nothing was changed." D AlreadyExists text
  - New: E "Branch '{branch}' is already checked out in the worktree at '{holder.Path}'; a branch can be checked out in only one
    worktree. Nothing was changed." + " " + `GitMessages.NeverOverwritten`
  - Fact: `AlreadyExists`
- **8.32** `:1167-1168` `WorktreeAddAsync`, git failed; `Fallback`
  - Old: E "git worktree add failed: {stderr}. " then "The worktree may have been partly created; check
    {GitRemote(operation: worktree, action: list)}." or "Nothing was changed."
  - New: E "git worktree add failed: {stderr}. " then "The worktree may have been partly created." or "Nothing was changed."
  - Fact: `WorktreeStateUnknown` when registered, else none
- **8.33** `:1178` `WorktreeAddAsync`; success
  - Old: N "Use {LoadSolution(solutionPath: "<path to .slnx>")} on a .slnx inside {path} to work in it; mutating Git operations always
    target the loaded solution's repo."
  - New: N "Working in the new worktree needs a .slnx inside {path} to be the loaded solution; mutating git operations always target
    the loaded solution's repo."
  - Fact: `WorktreeAdded`
- **8.34** `:1200` `WorktreeRemoveAsync`; `RefRequired`
  - Old: E "Git worktree remove needs worktreePath. Nothing was removed." D as 8.23
  - New: E "git worktree remove needs worktreePath. " + `GitMessages.WorktreePathForm` + " Nothing was removed."
  - Fact: none
- **8.35** `:1214` `WorktreeRemoveAsync`; `TargetNotFound`
  - Old: E "No worktree at '{path}'. Known worktrees: {paths}. Nothing was removed." D TargetNotFound text
  - New: E unchanged
  - Fact: `TargetNotFound`
- **8.36** `:1219` `WorktreeRemoveAsync`, main worktree; `Refused`
  - Old: E "Worktree '{path}' is the main worktree; this tool never removes it. Nothing was removed." D "Only linked worktrees can be
    removed; {GitRemote(operation: worktree, action: list)} shows which entry has IsMain false."
  - New: E "Worktree '{path}' is the main worktree; it is never removed. Only linked worktrees can be removed. Nothing was removed."
  - Fact: `WorktreeRemoveMain`
- **8.37** `:1223` `WorktreeRemoveAsync`, current worktree; `Refused`
  - Old: E "Worktree '{path}' is the worktree this Git tool is operating in (the loaded solution's repository); removing it would
    delete the directory the server is working in. Nothing was removed." D "Call
    {LoadSolution(solutionPath: "<path to .slnx>")} on a solution in a different worktree, then remove this one from there."
  - New: E "Worktree '{path}' is the worktree git operations run in (the loaded solution's repository); removing it would delete the
    directory the server is working in. Nothing was removed."
  - Fact: `WorktreeRemoveCurrent`
- **8.38** `:1227` `WorktreeRemoveAsync`, locked worktree (`WorktreeFailureText`, no key); `Refused`
  - Old: E "Worktree '{path}' is locked. Nothing was removed." D "unlock it first with git worktree unlock in a shell; this tool does
    not unlock"
  - New: E unchanged. D "unlock it first with git worktree unlock in a shell; unlocking is not offered here"
  - Fact: none
- **8.39** `:1252-1255` `WorktreeRemoveAsync`, dirty worktree; `WorkingTreeDirty`
  - Old: E "Worktree '{path}' has uncommitted changes ({count} path(s): {paths}). Nothing was removed. To delete it anyway and
    permanently lose those changes, call {GitRemote(operation: worktree, action: remove, worktreePath: {path},
    discardUncommittedChanges: true)}. To keep them, commit or stash inside that worktree first." D "discardUncommittedChanges: true
    deletes modified and untracked files in that worktree; they cannot be recovered. Committed work and the branch are not affected."
  - New: E "Worktree '{path}' has uncommitted changes ({count} path(s): {paths}). Nothing was removed. To keep them, commit or stash
    inside that worktree first." D unchanged (it names no tool)
  - Fact: `WorktreeRemoveDirty(Path={path})`
- **8.40** `:1273-1274` `WorktreeRemoveAsync`, git failed; `Fallback`
  - Old: E "git worktree remove failed: {stderr}. " then "The worktree was not removed." or "Check its state with
    {GitRemote(operation: worktree, action: list)}."
  - New: E "git worktree remove failed: {stderr}. " then "The worktree was not removed." or "The worktree's state is uncertain."
  - Fact: none when still there, else `WorktreeStateUnknown`
- **8.41** `:1280`, `:1291` `WorktreeRemoveAsync`; success
  - Old: N "{kept}", or with force "Removed '{path}' and discarded uncommitted changes in {count} path(s). They are not recoverable.
    {kept}". {kept} is "The worktree was on a detached HEAD, so there is no branch to delete." or "The branch '{branch}' was kept;
    delete it with {GitRemote(operation: branch, deleteBranch: true)} once merged."
  - New: same N, with the second {kept} reading "The branch '{branch}' was kept."
  - Fact: `WorktreeBranchKept` when `entry.Branch` is not null, else none
- **8.42** `:244` `ConfigWriteAsync`, key not writable (`ConfigFailureText`, no key); `Refused`
  - Old: D "Writable keys: {list}. The value of any other key can be read with action=get."
  - New: D "Writable keys: {list}." (the list literal unchanged); E unchanged
  - Fact: `ConfigValueReadable(Name={writeKey})` when `!IsDeniedConfigKey(writeKey)` (a denied key cannot be read), else none
- **8.43** `:287` `ConfigWriteAsync`, unset failed (`ConfigFailureText`, no key); `Fallback`
  - Old: D "The key and its current value can be read with action=get."
  - New: D null; E unchanged
  - Fact: `ConfigValueReadable(Name={writeKey})` when `!IsDeniedConfigKey(writeKey)`, else none
- **8.44** `:296` `ConfigWriteAsync`, set failed (`ConfigFailureText`, no key); `Fallback`
  - Old, New, Fact: as 8.43
  - Known limit (8.42-8.44): `get` also refuses a `url.*` key whose value carries credentials (`:202-209`); a key check cannot see
    that, so the read may be suggested and then refused.

#### Group 9 (path, stage, unstage, commit, in-progress)

`UnstageAsync` has no hint site.

- **9.1** `:2071-2072` `InProgressAdviceAsync`, `:2081-2094` `AppendInProgressAsync` (callers `:663`, `:735`, `:763` stash, `:3347`
  commit, `:3627` revert, `:4133` pull); the caller's code, else `OperationInProgress`
  - Old: E gains " Repository is mid-{op}. This tool cannot continue it; call {Git(operation: abort)} to back out (the branch returns
    to its pre-{op} state), or finish it in the shell." for rebase and am, else " Repository is mid-{op}. Resolve the conflicts and
    commit, or call {Git(operation: abort)} to back out." D, only when no other detail is set: "Call {Git(operation: abort)} to back
    out of the in-progress operation, or resolve the conflicts in the working tree and commit."
  - New: E gains " Repository is mid-{op}. Continuing it is not offered here; finish it in the shell, or back out (the branch returns
    to its pre-{op} state)." for rebase and am, else " Repository is mid-{op}. Resolve the conflicts in the working tree and commit,
    or back out."
  - Fact: `OperationInProgress`, appended after the result's other facts
  - Intended: for rebase and am, "resolve the conflicts and commit" (in the old `Detail`) folds into "finish it in the shell".
- **9.2** `:2933` `StageAsync`, path outside the repo; `PathNotFound`
  - Old: E "{error}. Nothing was staged." D PathNotFound text (8.18)
  - New: E "{error}. Nothing was staged." + " " + `GitMessages.RepoRelativePaths`
  - Fact: `PathNotFound`
- **9.3** `:2951` `StageAsync`, missing paths; `PathNotFound`
  - Old: E "The following paths are not tracked and do not exist on disk: {list}. Nothing was staged." D PathNotFound text
  - New: E "The following paths are not tracked and do not exist on disk: {list}. Nothing was staged." + " " +
    `GitMessages.RepoRelativePaths`
  - Fact: `PathNotFound`
- **9.4** `:2992`, `:3010` `StageAsync`, ignored paths (pre-check and backstop); `IgnoredPath`
  - Old: E "The following paths are ignored by .gitignore: {names}. The tool has no -f flag to force-add them. Remove them from the
    list or un-ignore them in .gitignore to stage them. Nothing was staged." D "Remove the ignored entries from paths, or un-ignore
    them in .gitignore, then retry. This tool never force-adds ignored files."
  - New: E `GitMessages.IgnoredPaths(names, "stage", "Nothing was staged.")`
  - Fact: none
- **9.5** `:3120` `CommitAsync`, amend of a pushed commit (no key); `Fallback`
  - Old: E "HEAD is already contained in its upstream '{upstream}', so amending it would rewrite published history, and this tool does
    not expose force-push (the branch would diverge from the remote). Make a new commit instead, or use operation=revert to undo the
    pushed commit. Nothing was amended."
  - New: E "HEAD is already contained in its upstream '{upstream}', so amending it would rewrite published history, and force-push is
    not offered (the branch would diverge from the remote). Make a new commit instead. Nothing was amended."
  - Fact: `AmendPublished`
- **9.6** `:3148` `CommitAsync`, path outside the repo; `PathNotFound`
  - Old: E "{error}. Nothing was committed." D PathNotFound text
  - New: E "{error}. Nothing was committed." + " " + `GitMessages.RepoRelativePaths`
  - Fact: `PathNotFound`
- **9.7** `:3168` `CommitAsync`, missing paths; `PathNotFound`
  - Old: E "The following paths are not tracked and do not exist on disk: {list}. Nothing was committed." D PathNotFound text
  - New: E "The following paths are not tracked and do not exist on disk: {list}. Nothing was committed." + " " +
    `GitMessages.RepoRelativePaths`
  - Fact: `PathNotFound`
- **9.8** `:3187`, `:3207` `CommitAsync`, ignored paths; `IgnoredPath`
  - Old: as 9.4 with "to commit them. Nothing was committed."
  - New: E `GitMessages.IgnoredPaths(names, "commit", "Nothing was committed.")`
  - Fact: none
- **9.9** `:3224` `CommitAsync`, pre-stage hit a foreign index lock; `IndexLocked`
  - Old: E "git add failed: {stderr}" D "Another git process holds {lockPath}. Wait for it to finish and retry the commit; if no git
    process is running, the lock is stale and deleting that file clears it."
  - New: E "git add failed: {stderr}" + "\n" + `GitMessages.IndexLocked(lockPath)`
  - Fact: none
- **9.10** `:3237` `CommitAsync`, copy of a `StageAsync` failure (scope all or tracked)
  - Old: E = the stage E; only Inline-slot hints are copied
  - New: E = the stage E
  - Fact: all of `stageResult.Facts`
- **9.11** `:3304`, `:3345` `CommitAsync`, commit failed after pre-staging; the code of 9.12-9.14, else `Fallback`
  - Old: E "git commit failed: {errorText} Staging already ran; the index now holds {stagedCount} staged paths. Call
    {Git(operation: unstage)} to undo."
  - New: E "git commit failed: {errorText} Staging already ran; the index now holds {stagedCount} staged paths."
  - Fact: `CommitLeftStaged`, after 9.14's fact and before 9.1's
- **9.12** `:3320` `CommitAsync`, foreign index lock; `IndexLocked`
  - Old: E "git commit failed: {errorText}{failureNote}" D as 9.9
  - New: E "git commit failed: {errorText}{failureNote}" + "\n" + `GitMessages.IndexLocked(lockPath)` (before the 9.1 advice)
  - Fact: none of its own
- **9.13** `:3335` `CommitAsync`, hook rejected; `HookRejected`
  - Old: E "git commit failed: {errorText}{failureNote}" D "The text above ends with the hook's own output. Fix what the hook reports
    and commit again; the hooks live in .git/hooks, or in the directory named by core.hooksPath."
  - New: E "git commit failed: {errorText}{failureNote}" + "\nFix what the hook reports (its output is in this message) and commit
    again; the hooks live in .git/hooks, or in the directory named by core.hooksPath." (before the 9.1 advice)
  - Fact: none of its own
- **9.14** `:3340` `CommitAsync`, nothing staged; `NothingToCommit`
  - Old: E "git commit failed: {errorText}{failureNote}" D "Stage changes first with {Git(operation: stage, paths: "...")}, or pass
    paths/scope on the commit call. Call {Git(operation: status)} to see what changed."
  - New: E "git commit failed: {errorText}{failureNote}" + "\nNothing is staged; paths or scope on the commit call also select what
    to commit." (before the 9.1 advice)
  - Fact: `NothingToCommit`
- **9.15** `:3545` `AbortAsync`, nothing in progress (no key); `Fallback`
  - Old: E "Nothing to abort: no merge, rebase, cherry-pick, revert or am is in progress. Call status to see the current state. Nothing
    was changed."
  - New: E "Nothing to abort: no merge, rebase, cherry-pick, revert or am is in progress. Nothing was changed."
  - Fact: `NothingToAbort`

#### Group 10 (hunks, line range, diff)

`FileDiffLoad` and the `SelectHunks` tuple carry `Facts`; `StageHunksFailure` (`:1912`, `:1916`) and `HunksFailure` (`:2664`) pass them
on, with a null detail where today's copy writes `""`. The keyless `RefRequired` refusal in `LoadFileDiffAsync` (E "Hunk selection
needs paths naming exactly one file. Nothing was changed.", D "Pass paths: '<one repo-relative path>'") does not change.

- **10.1** `:1539-1540` `NoUnstagedChangesLoad` (used twice by `LoadDiffForPathAsync`); `NoChanges`
  - Old: E "No unstaged changes in '{path}'. Already staged? {Git(operation: diff, ref: "staged", paths: "...")}. Nothing was
    changed." D NoChanges text (8.19)
  - New: E "No unstaged changes in '{path}'; the change may already be staged. " + `GitMessages.RetryWithChangedPaths` + " Nothing was
    changed."
  - Fact: `NoUnstagedChanges`
- **10.2** `:1559` `LoadDiffForPathAsync`, git diff failed; `Fallback`
  - Old: E "git diff failed: {stderr}. Nothing was changed." D "Call {Git(operation: status)} to check the repository state, then
    retry."
  - New: E unchanged
  - Fact: `DiffFailed`
- **10.3** `:1577` `LoadDiffForPathAsync`, binary, new, deleted or mode-only; `HunkUnsupported`
  - Old: E "'{path}' {unsupported}, so it has no text hunks to choose from. Nothing was changed." D "Stage the whole file with
    {Git(operation: stage, paths: "<path>")} instead, or use a file kind that has text hunks." (this D = "HunkUnsupported text")
  - New: E "'{path}' {unsupported}, so it has no text hunks to choose from. Nothing was changed." + " " + `GitMessages.NoTextHunks`
  - Fact: `HunkUnsupported`
- **10.4** `:1591` `LoadFileDiffAsync`, paths unparsable; `HunkSelection`
  - Old: E "{listError} Nothing was changed." D "Call {Git(operation: hunks, paths: "<path>")} and pass hunkIds or lineRange exactly
    as it lists them." (this D = "HunkSelection text")
  - New: E "{listError} Nothing was changed." + " " + `GitMessages.HunkSelectionForm`
  - Fact: `HunkSelectionInvalid`
- **10.5** `:1601` `LoadFileDiffAsync`, several paths; `HunkSelection`
  - Old: E "hunks works on one file at a time; got {count}. Nothing was changed." D HunkSelection text
  - New: E "hunks works on one file at a time; got {count}. Nothing was changed." + " " + `GitMessages.HunkSelectionForm`
  - Fact: `HunkSelectionInvalid`
- **10.6** `:1606` `LoadFileDiffAsync`, path outside the repo; `PathNotFound`
  - Old: E "{pathError}. Nothing was changed." D PathNotFound text
  - New: E "{pathError}. Nothing was changed." + " " + `GitMessages.RepoRelativePaths`
  - Fact: `PathNotFound`
- **10.7** `:1620` `LoadFileDiffAsync`, directory or untracked file; `HunkUnsupported`
  - Old: directory E "'{path}' is a directory; hunks works on one tracked file at a time. Nothing was changed."; untracked file E
    "'{path}' is untracked: untracked files have no hunks to choose from; stage the whole file with
    {Git(operation: stage, paths: "...")}. Nothing was changed." Both: D HunkUnsupported text
  - New: directory E as old; untracked file E "'{path}' is untracked: untracked files have no hunks to choose from. Nothing was
    changed." Both + " " + `GitMessages.NoTextHunks`
  - Fact: `HunkUnsupported` (the second stage call is a duplicate and is dropped)
- **10.8** `:1623` `LoadFileDiffAsync`, missing path; `PathNotFound`
  - Old: E "'{path}' is not tracked and does not exist on disk. Nothing was changed." D PathNotFound text
  - New: E "'{path}' is not tracked and does not exist on disk. Nothing was changed." + " " + `GitMessages.RepoRelativePaths`
  - Fact: `PathNotFound`
- **10.9** `:1627` `LoadFileDiffAsync`, deleted from the index; `HunkUnsupported`
  - Old: E "'{path}' is deleted (tracked in HEAD, gone from the index), so it has no hunks to choose from. Nothing was changed." D
    HunkUnsupported text
  - New: E "'{path}' is deleted (tracked in HEAD, gone from the index), so it has no hunks to choose from. Nothing was changed." + " "
    + `GitMessages.NoTextHunks`
  - Fact: `HunkUnsupported`
- **10.10** `:1657` `BuildHunksResult`; success
  - Old: N "Pass hunkIds with this hunkFingerprint to {Git(operation: stage, paths: {path})}, or lineRange. Hunks are zero-context:
    adjacent edits are separate hunks."
  - New: N "To stage by hunk, pass hunkIds with this hunkFingerprint, or lineRange. Hunks are zero-context: adjacent edits are
    separate hunks."
  - Fact: `HunksListed(Path={path})`
- **10.11** `:1690` `SelectHunks`, hunkIds without fingerprint; `HunkSelection`
  - Old: E "hunkIds needs the hunkFingerprint returned by {Git(operation: hunks)}. Nothing was staged." D HunkSelection text
  - New: E "hunkIds needs the hunkFingerprint that operation=hunks returns. Nothing was staged." + " " +
    `GitMessages.HunkSelectionForm`
  - Fact: `HunkSelectionInvalid` (the call without paths is a duplicate and is dropped)
- **10.12** `:1698` `SelectHunks`, fingerprint mismatch; `HunkStale`
  - Old: E "'{path}' changed since the hunks were listed (fingerprint {given} vs {current}). Re-run
    {Git(operation: hunks, paths: {path})} and pick again. Nothing was staged." D "Re-run
    {Git(operation: hunks, paths: "<path>")} and pick again with the new hunkFingerprint. Nothing was staged." (this D = "HunkStale
    text")
  - New: E "'{path}' changed since the hunks were listed (fingerprint {given} vs {current}). Pick again with the new hunkFingerprint.
    Nothing was staged."
  - Fact: `HunkStale(Path={path})`
- **10.13** `:1701` `SelectHunks`, bad hunkIds; `HunkSelection`
  - Old: E "{idError} {spans} Nothing was staged." D HunkSelection text
  - New: E "{idError} {spans} Nothing was staged." + " " + `GitMessages.HunkSelectionForm`
  - Fact: `HunkSelectionInvalid`
- **10.14** `:1707` `SelectHunks`, bad lineRange; `HunkSelection`
  - Old: E "{rangeError} {spans} Nothing was staged." D HunkSelection text
  - New: E "{rangeError} {spans} Nothing was staged." + " " + `GitMessages.HunkSelectionForm`
  - Fact: `HunkSelectionInvalid`
- **10.15** `:1726` `SelectHunks`, range cuts a hunk that cannot be cut; `HunkSelection`
  - Old: E "{parts} The body of hunk {ids} is not a run of removed lines followed by a run of added lines (or its cut would join text
    onto a final line without a newline), so it cannot be cut at that range. Widen the range to {lo-hi} to take the whole hunk, pass
    hunkIds from {Git(operation: hunks, paths: {path})}, or stage the whole file with {Git(operation: stage, paths: {path})}. {spans}
    Nothing was staged." D HunkSelection text
  - New: E "{parts} The body of hunk {ids} is not a run of removed lines followed by a run of added lines (or its cut would join text
    onto a final line without a newline), so it cannot be cut at that range. Widen the range to {lo-hi} to take the whole hunk, pass
    hunkIds, or stage the whole file. {spans} Nothing was staged." + " " + `GitMessages.HunkSelectionForm`
  - Fact: `HunkCutUnsupported(Path={path})`
- **10.16** `:1732` `SelectHunks`, no hunk overlaps; `HunkSelection`
  - Old: E "No hunk overlaps lines {range}. {spans} Nothing was staged." D HunkSelection text
  - New: E "No hunk overlaps lines {range}. {spans} Nothing was staged." + " " + `GitMessages.HunkSelectionForm`
  - Fact: `HunkSelectionInvalid`
- **10.17** `:1862`, `:1876` `BuildStageHunksResultAsync`, remaining count differs; success
  - Old: W "Staged {n} hunk(s) but the remaining count is {remaining} (expected {expected}); verify with
    {Git(operation: diff, ref: "staged")}." (a status-read warning may follow)
  - New: W "Staged {n} hunk(s) but the remaining count is {remaining} (expected {expected}); the staged content is unverified."
  - Fact: `StagedCountMismatch` when the count differs, else none
- **10.18** `:1907` `StageHunksAsync`, both or neither selector; `HunkSelection`
  - Old: E "Pass hunkIds (with hunkFingerprint) or lineRange, not both. Nothing was staged." D HunkSelection text
  - New: E "Pass hunkIds (with hunkFingerprint) or lineRange, not both. Nothing was staged." + " " + `GitMessages.HunkSelectionForm`
  - Fact: `HunkSelectionInvalid`
- **10.19** `:1822` `IndexEntryChangedMessageAsync`, set at `:1927-1929` `StageHunksAsync`; `HunkStale`
  - Old: E "The index entry for '{path}' changed between reading the diff and applying it (was {old}, now {new}): another session
    changed what is staged for this file. Re-run {Git(operation: hunks, paths: {path})} for the current hunks and select again, or
    stage the whole file with {Git(operation: stage, paths: {path})}. Nothing was staged." D HunkStale text
  - New: E "The index entry for '{path}' changed between reading the diff and applying it (was {old}, now {new}): another session
    changed what is staged for this file. Select again from the current hunks with the new hunkFingerprint, or stage the whole file.
    Nothing was staged."
  - Fact: `HunkIndexChanged(Path={path})`
- **10.20** `:1938` `StageHunksAsync`, git apply rejected; `Fallback`
  - Old: E "git apply rejected the selected hunks: {stderr}. Nothing was staged." D "Re-run
    {Git(operation: hunks, paths: "<path>")} and pick again, or stage the whole file with
    {Git(operation: stage, paths: "<path>")}."
  - New: E unchanged
  - Fact: `HunkApplyRejected`

#### Group 11 (revert, reset, checkout, branch)

- **11.1** `:3570` `RevertAsync`; `RefRequired`
  - Old: E "ref is required for operation=revert." D "Pass ref, e.g. a hash taken from {Git(operation: log)}."
  - New: E "ref is required for operation=revert: pass ref, e.g. a commit hash."
  - Fact: `RevertRefMissing`
- **11.2** `:3891` `ResetAsync`; `RefRequired`
  - Old: E "reset needs an explicit ref, e.g. ref: "HEAD~1" to undo the last commit (working tree kept). To unstage without moving
    HEAD use operation=unstage. Nothing was reset." D "Pass ref, e.g. ref: "HEAD~1" to undo the last commit with the working tree
    kept, or call {Git(operation: unstage)} to unstage without moving HEAD."
  - New: E "reset needs an explicit ref, e.g. ref: "HEAD~1" to undo the last commit (working tree kept). Nothing was reset."
  - Fact: `ResetRefMissing`
- **11.3** `:3945` `BranchAsync`, `git branch -d` failed (no key); `Fallback`
  - Old: E "git branch -d failed: {stderr}. If the branch truly should be discarded unmerged, this tool deliberately does not expose
    -D; use the shell as a documented exception."
  - New: E "git branch -d failed: {stderr}. git branch -D is deliberately not offered; if the branch truly should be discarded
    unmerged, use the shell as a documented exception."
  - Fact: none
- **11.4** `:3999` `CheckoutAsync`; `RefRequired`
  - Old: E "branchName is required for {GitRemote(operation: checkout)}. Pass the branch to switch to, and createBranch=true if it
    doesn't exist yet." D "Pass branchName, with createBranch=true if it does not exist yet. {GitRemote(operation: branch)} lists
    existing branches."
  - New: E "branchName is required for operation=checkout. Pass the branch to switch to, and createBranch=true if it doesn't exist
    yet."
  - Fact: `CheckoutBranchMissing`
- **11.5** `:3648` `RevertAsync`, `noCommit` success (no key)
  - Old: `Message` "Revert staged - call commit to finalise."
  - New: `Message` "Revert staged."
  - Fact: `RevertStaged` on the success result (rendered into envelope `hints`)

## Out of scope

See non-goals above.

## Risks and open decisions

Owner decisions: one, found during Step 8 and deferred (owner away). Deleting a tag that points at a tree or blob leaves the old
hash empty, so the `TagDeleted` undo call carries an empty `ref` (from reading the code, not run; `TagDeleteAsync` has a TODO).
Recommendation: set no `TagDeleted` fact when the hash is empty; `tag create` needs a commit, so it could not undo the delete.

Probes: none open; I2 is recorded under "Tool probes".

Implementer defaults: `TruncationWarning` moves unchanged to its own class in `Services.Basic/GitOps`; `detail` copies become null,
never `""`; keys follow the merge candidates under "Second grounding", dropping duplicate calls; engine messages that read "Git tag/stash/worktree ..." for `GitRemote` operations become lower-case git
command wording ("git tag create needs tagName"), naming no tool (rest of Q10, which Q22 settled); bool arguments (`forceReload`, `createBranch`, `deleteBranch`, `discardUncommittedChanges`) are parameterless
factories fixed to "true"; facts are carried at the sites listed under Grounding, with the copy onto `ResultError` in one helper
shared by both Git services (4.1e request); restricted-surface tests cover one sentence per tool.
