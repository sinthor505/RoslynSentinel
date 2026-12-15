# Plan: Search failures give verified one-call retries; fileGlob works in symbol and declaration-kind modes

**Status:** IMPLEMENTED 2026-12-15 (ae1847707, 8f88d52ae, a55d51df1). Step 1 also moved GlobToRegex and SplitTopLevelCommas into SearchGlob; Step 5 wired the probe in the tool class (not AddZeroHitEvidence, to avoid a service cycle) and added `recordSideEffects` to SearchSolutionText. Open follow-ups: LocateSymbol retry hint ignores the glob (INBOX); retries are message text only (no structured errorData field). Owner asked for the plan and direct implementation in the same turn (chat, 2026-12-15).

## Problem

`Search(mode: class, fileGlob: ...)` is refused with "Search mode class ignores: fileGlob (mode text only)" and a canned example
(`query: "MyType"`) the caller must rebuild by hand (`WorkspaceReadNavigationTools.cs`, `FindMisplacedSearchParameters`,
~line 268-315). The example is never checked, ignores the caller's real arguments, and a path restriction (the caller's intent) is
legitimate in every mode. Zero-match results in non-text modes carry only generic `ZeroHitEvidence` notes; text mode alone has a
recovery pass (`BuildRecoveryHintAsync`, `WorkspaceReadNavigationService.cs` ~916-1127) that returns advice text, not verified calls.
Environment fix: accept the glob where the data allows, and on failure run the likely alternatives (maxResults 1) and show only
those that return a hit, as copy-ready calls.

## Decision

1. `fileGlob` filters results in `symbol` and declaration-kind modes (filter inside `LocateSymbol` / `ListAll`, before the 30-row cap).
   `references`, `callers`, `implementations`, `attribute` keep refusing it, now with a ready call using `filePath`
   (`// TODO:` for glob support there; unlikely to bite).
2. The misplaced-parameter error echoes the caller's own call: same arguments minus the misplaced ones (real values).
3. New `SearchRetryProbe` (Services.Basic/Navigation) runs <= 4 candidate calls with maxResults 1, in parallel, under a ~1 s budget.
   Candidates: same mode without the misplaced parameter; `mode: text` with the same query (and glob); sibling kind modes /
   `symbol` for the same name. Skips `references`, `callers`, `implementations`. Only candidates with >= 1 hit are shown, each
   with `file:line`; a timed-out probe is reported "not probed".
4. Probe output is appended to (a) the misplaced-parameter error message, (b) zero-match notes of `symbol` and declaration-kind modes
   (via the existing `AddZeroHitEvidence` path). Text mode keeps its existing recovery pass.
5. Probe is failure-path only: no cost and no new parameter on successful searches.

## Execution rules

Run mode: Direct with dispatched implementers - three small slices on mostly disjoint files; main session builds once per slice.

Overlap: none known (git status clean except an unrelated untracked plan).

| Step | Files | Edits | Call sites | Projects | Tier | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 skeleton | 3 | ~8 | ListAll/LocateSymbol (measure first) | 2 | D1 (3 files, 10 edits) | implementer |
| 2 glob in symbol/kind modes | 3 | ~10 | 2 services | 2 | D1 | implementer-senior if > 10 edits |
| 3 echo-call error | 1 | ~4 | 1 | 1 | D1 | implementer |
| 4 probe body | 2 | ~8 | 1 | 1 | D1 | implementer-senior (design-heavy) |
| 5 wire probe | 2 | ~6 | 1 | 2 | D1 | implementer |
| 6 tests, goldens | 3 | ~12 | - | 2-3 | - | test-writer |

Only the main session runs `Build`/`RunTest` (one at a time).

## Steps

### Step 1 - Contract skeleton
- Files: `RoslynSentinel.Services.Basic/Navigation/SearchGlob.cs` (new), `.../SearchRetryProbe.cs` (new), `.../WorkspaceReadNavigationService.cs` (`ListAll`, line ~625; `GlobMatchesFileName` ~1496 delegates), `.../SymbolNavigationService.cs` (`LocateSymbol`, line 41).
- Depends on: none
- Effect: text-neutral (new members unused; new optional parameters default to null).
- Change: (new) `internal static class SearchGlob { bool Matches(FilePathWrapper filePath, string glob) }` - move the body of `GlobMatchesFileName`/`GlobToRegex` (same rules: a glob containing `/` matches the solution-relative path, else the file name; `GlobSyntaxException` on bad syntax); the old private method delegates. (new) `sealed record VerifiedRetry(string Call, string FirstHit)`; (new) `sealed class SearchRetryProbe` with `Task<IReadOnlyList<VerifiedRetry>> ProbeAsync(SearchProbeRequest request, CancellationToken ct)` and (new) `sealed record SearchProbeRequest(SearchMode Mode, string? Query, string? FileGlob, string? ProjectName, string? ContainerName, string? FilePath, IReadOnlyList<string> MisplacedParameters)`, body `throw new NotImplementedException(); // TODO: implement (Step 4)`. Add optional `string? fileGlob = null` to `ListAll` and `LocateSymbol` (unused until Step 2). Measure `ListAll`/`LocateSymbol` callers first (`Search(mode: references)`); place the new parameter so no caller changes (after the last parameter, or after `ct` if callers pass `ct` positionally).
- Done when: `Build` 0 errors; `SearchGlob.Matches` has the same behaviour for existing text-mode tests (run `BatteryTwentyTests` glob tests in Step 6, not here).
- Defaults: lower-risk option on a tie; unspecified behaviour is a RESCOPE.
- Effort: S

### Step 2 - fileGlob in symbol and declaration-kind modes
- Files: `WorkspaceReadNavigationService.cs` (`ListAll`), `SymbolNavigationService.cs` (`LocateSymbol`), `WorkspaceReadNavigationTools.cs` (`DispatchSearchCore` ~187-210 passes `fileGlob`; `FindMisplacedSearchParameters` `fileGlob` applies for `text`, `symbol`, declaration-kind; `[Description]` of `fileGlob` -> "Path glob, e.g. 'MyProj/**/*.cs'. Not for references, callers, implementations, attribute.").
- Depends on: Step 1
- Effect: behaviour-changing: `Search(mode: class|symbol|..., fileGlob: ...)` filters by declaration file instead of erroring.
- Change: in `ListAll` skip documents whose path fails `SearchGlob.Matches` before collecting (so the 30-row cap applies after filtering); in `LocateSymbol` drop locations that fail the glob. Bad glob syntax -> existing `GlobSyntaxException` refusal. Add `// TODO: fileGlob for references/callers/implementations/attribute` in `FindMisplacedSearchParameters`.
- Done when: `Build` 0 errors.
- Defaults: a glob matching nothing returns zero matches (a note names the glob); no extra behaviour.
- Effort: M

### Step 3 - Misplaced-parameter error echoes the caller's call
- Files: `WorkspaceReadNavigationTools.cs` (`FindMisplacedSearchParameters`, caller at ~239).
- Depends on: none (pairs with Step 2 only if the same file is edited by different members, one commit; otherwise sequential)
- Effect: behaviour-changing (error text).
- Change: pass `query` and the supplied parameters into the builder; build the example with `ToolCallHint.Call("Search", ...)` from the caller's real arguments minus the misplaced ones (`reason` is added by `ToolCallHint` if it already does; otherwise keep today's behaviour). Keep today's wording prefix `Search mode X ignores:` (tests assert `ignores`).
- Done when: `Build` 0 errors; the example parses through `FindMisplacedSearchParameters` as valid (Step 6 test).
- Defaults: if no `query` was supplied, fall back to the old canned example.
- Effort: S

### Step 4 - Probe body
- Files: `SearchRetryProbe.cs`.
- Depends on: Step 1 (skeleton), Step 2 (glob in symbol/kind modes)
- Effect: text-neutral until Step 5 wires it.
- Change: build up to 4 candidates from `SearchProbeRequest` (rules in Decision 3); run each through the existing services with maxResults 1 (`SearchSolutionText`, `LocateSymbol`, `ListAll`), in parallel under a linked CTS of 1000 ms; keep candidates with >= 1 hit; render each call with `ToolCallHint.Call`; return `VerifiedRetry(call, "file:line")`. Exceptions in one candidate drop that candidate only. Inject the three services as constructor dependencies and register with the service container (follow how `SymbolNavigationService` is registered).
- Done when: `Build` 0 errors; no `NotImplementedException` left in the file.
- Defaults: budget 1000 ms (measured + N is a Step 6 outcome: raise to measured p95 + 300 ms if the Contoso harness exceeds it); candidate cap 4.
- Effort: M

### Step 5 - Wire the probe
- Files: `WorkspaceReadNavigationTools.cs`, `WorkspaceReadNavigationService.cs` (`AddZeroHitEvidence`, ~1450).
- Depends on: Step 3, Step 4
- Effect: behaviour-changing: misplaced-parameter errors and zero-match notes (symbol, declaration-kind modes) list verified retries.
- Change: `RefuseSearch` path appends "Verified retries (each returned >= 1 match): <call> -> <file:line>" to the message, or "No alternative returned a match" when none; `AddZeroHitEvidence` adds one `OtherDataItem(Sources.Search, ...)` per verified retry for symbol and declaration-kind modes. Probe disabled (skipped) for usage modes and text mode (text keeps `BuildRecoveryHintAsync`). `// TODO:` structured `errorData` field for retries (`ResultError` has no hints list).
- Done when: `Build` 0 errors.
- Defaults: never throw from the probe path; a probe failure leaves the original message unchanged.
- Effort: S

### Step 6 - Tests and goldens
- Files: `RoslynSentinel.Tests.Tools.Basic/SearchModeTests.cs`, new `SearchRetryProbeTests.cs`, `RoslynSentinel.Tests.Harness/ToolSurfaceGolden/_catalog.json`, `RoslynSentinel.Tests.ModelEval/ToolSurfaceGolden/_catalog.json`, `docs/generated/architecture_tools.md` (regenerate), `RoslynSentinel.Tests.Server/ToolArgumentRewritesTests.cs` only if its asserted note strings change (they should not; the rewrites stay text-only, `// TODO:` in `ToolArgumentRewrites.cs` `RewriteSearchPath` to extend them).
- Depends on: Steps 2, 3, 5
- Effect: test-only.
- Change: replace `Search_SymbolMode_WithFileGlob_IsInvalidArgumentError` (`SearchModeTests.cs` 448-462) with: class/symbol mode + `fileGlob` filters rows to the matching file; references mode + `fileGlob` still `InvalidArgument` and the message contains a `filePath` call. New tests: error text contains the caller's own `query`; every call extracted from the error message re-run through the tool returns >= 1 match and is not rejected (verified-retry property); zero-match `class` query for an interface name lists an `interface` retry; usage modes are not probed; timeout reports not probed (probe with 0 ms budget, via an internal ctor parameter). Regenerate goldens and generated docs.
- Done when: `RunTest` filtered to `SearchModeTests`, `SearchRetryProbeTests`, the glob tests in `BatteryTwentyTests`, `ToolArgumentRewritesTests`, and the tool-surface golden tests: 0 failures.
- Defaults: ties go to the lower-risk option; outcome classes reported: ideal (verified retries returned), limit (probe timed out -> "not probed"), none (no alternative matched).
- Effort: M

### Step 7 - Close
- Files: this plan; `docs/current/INBOX.md` lines for the two TODOs.
- Depends on: Step 6
- Change: `Search(mode: text, query: "NotImplementedException")` over the plan's files finds no leftover stubs; `Build` 0 errors; set Status IMPLEMENTED with commit hashes, move to `plans/closed/` via `ProjectDoc action: close`.
- Effort: S

## Out of scope

`fileGlob` for references/callers/implementations/attribute; probing usage modes; a structured `errorData.retries` field; making the server-side argument rewrites (`ToolArgumentRewrites`) apply outside text mode.

## Risks and open decisions

- Unverified: probe cost on a large solution (text-mode candidate scans every .cs file with cap 1). Mitigation: 1 s budget with cancellation; measure in Step 6.
- Unverified: whether `ListAll`/`LocateSymbol` have callers passing `ct` positionally (Step 1 measures).
- Unverified: whether `ToolCallHint.Call` adds `reason` automatically (Step 3 checks).
- A failing `Fail()` result has no typed hints list; the retries live in the message text until the `// TODO:` structured field is built.
