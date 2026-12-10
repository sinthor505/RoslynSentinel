# Plan: disk-reading tools page their own source, so a long read continues with ReadFile, not GetLargeResult

**Status:** IMPLEMENTED 2026-12-10. 770b2029, 0257b2a4, 72527ca9, 6281a6f3, 6e4342bd, 96af5ee4 (test and
ratchet follow-ups d1e11fcd, b97e4a8b). Full suite passed on b97e4a8b, fast suite on 835f3a98. The two model
evals are not run. Known limitation: with no solution loaded, the rest of one over-long line cannot be
retrieved; reading continues at the next line.

## Problem

An over-budget `ReadFile` returns the first page plus a `largeResult` pointer, and the model must switch to
`GetLargeResult` to finish reading a file. `ReadFile` already takes `startLine`/`endLine`, so the second tool is
a confusing extra step and the stored copy duplicates a file that is on disk. The same happens for member reads
and `GetMethodSource`. Without a loaded solution an over-budget whole-file read is refused outright
(`WorkspaceFileEditService.ReadFileWithoutSolutionAsync`).

## Decision

Tools that read existing files from disk page their own content (owner rule, 2026-12-10). All other tools still
neither measure, page nor store; the result marshaller does that.

- One shared helper, `ContentBudget` (new, `RoslynSentinel.Common`), makes every fit decision.
- A cut read stops at a whole line and says where to continue. Nothing is stored; no `largeResult`, no `resultId`.
- A single line longer than the budget is not cut by the tool; the marshaller stores and pages it as today.
- `Git`, search and other non-file results are unchanged.

## Execution rules

Build 0 errors before each commit; one `Build`/`RunTest` at a time. Steps are sequential (shared files).
Rejected tests are updated in the step that changes the behaviour.

Run mode: Batched - five slices, three over the depth-lane file limit.

| Step | Files | Lane | Limit |
| --- | --- | --- | --- |
| 1 | 3 | implementer D1 | 3 files, 15 edits |
| 2 | more than 3 | implementer-senior | - |
| 3 | more than 3 | implementer-senior | - |
| 4 | more than 3 (goldens) | implementer-senior | - |
| 5 | docs and one eval fixture | implementer-senior | - |

## Steps

### Step 1 - ContentBudget helper

- Done: 770b2029
- Files: `RoslynSentinel.Common/ContentBudget.cs` (new), `RoslynSentinel.Common/SequencePager.cs`,
  `RoslynSentinel.Tests.Server/ContentBudgetTests.cs` (new)
- Depends on: none
- Effect: text-neutral
- Change:
  - `public static class ContentBudget`:
    - `int WireLength(string content, JsonSerializerOptions? wireOptions = null)`: characters of the JSON-escaped
      string without its quotes; default options `SentinelToolFactory.WireSerializerOptions`.
    - `int FitLineCount(IReadOnlyList<string> lines, int reservedChars = 1024)`: lines are passed with their
      terminators; returns how many leading lines to return. All of them when their total `WireLength` plus
      `reservedChars` is within `LargeResultHelper.OffloadThresholdChars(InlineBudgetClass.Default)`; else the
      most whose total is within `BudgetChars(InlineBudgetClass.Default)`; all of them when not even the first
      line fits (the marshaller handles that case).
  - `SequencePager.BuildLinesPage` measures units with `ContentBudget.WireLength`.
- Done when: Build 0 errors. Tests: `ContentBudgetTests` (within threshold; over it; first line too long;
  quotes and CRLF counted escaped), `SequencePagerTests` unchanged.
- Defaults: unspecified behaviour is a RESCOPE.
- Effort: S

### Step 2 - ReadFile pages whole-file and range reads

- Done: 0257b2a4
- Files: `RoslynSentinel.Services.Basic/FileEdits/FileSourceResult.cs`,
  `.../FileEdits/WorkspaceFileEditService.cs` (`ReadFile`, `ReadFileWithoutSolutionAsync`),
  `RoslynSentinel.Tools.Basic/WorkspaceTools.cs` (`ReadFileTool` description),
  `RoslynSentinel.Server.Advanced/ToolArgumentRewrites.cs` (the `allow_large` message names a resultId),
  `RoslynSentinel.Tests.Tools.Basic/ReadFileTests.cs`, `ReadFilePagingLoopTests.cs`,
  `ReadFileRecordsObservedTests.cs`, tool surface goldens under `RoslynSentinel.Tests.Harness`
- Depends on: 1
- Effect: behaviour-changing
- Change:
  - `FileSourceResult` gains `int? NextStartLine` after `TotalLines` (so it precedes `Source` on the wire),
    omitted when null. Four constructor calls, all in `WorkspaceFileEditService`.
  - Both read paths build the line list from `SourceText.Lines` (not a string split, so a lone CR counts as the
    same line everywhere), annotate per line when `showLineEndings` is `All`, call `FitLineCount`, set `EndLine`
    to the last returned line and `NextStartLine` to the next one when cut. `TotalLines` is unchanged.
  - A requested `endLine` is not echoed; the caller passes it again with `startLine: nextStartLine`.
  - `RecordObserved` still records the whole file.
  - Remove the no-solution "over the inline limit" refusal.
  - Description gains: "A long read stops at a whole line and returns nextStartLine; pass it as startLine to
    continue." If a schema budget test fails, raise the constant to the measured value.
- Done when: Build 0 errors. Tests: `ReadFileTests` (invert
  `ReadFile_RangeLargerThanInlineBudget_IsReturnedWholeForTheMarshallerToPageAsync` and
  `NoSolutionGateFollowsConfiguredDefault`), `ReadFilePagingLoopTests` (follow `nextStartLine` to the end; the
  pages concatenate to the file; no `largeResult`), `ReadFileRecordsObservedTests`.
- Defaults: unspecified behaviour is a RESCOPE.
- Effort: M

### Step 3 - member reads (ReadFile memberName, Member view)

- Done: 72527ca9
- Files: `RoslynSentinel.Engines.Basic/ViewResults.cs`,
  `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs`,
  `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs` (`MemberViewAsync`),
  one shared static in `Services.Basic` (new) used by both, their tests
- Depends on: 2
- Effect: behaviour-changing
- Change: `MemberSourceViewResult` gains `int? NextStartLine` with `[JsonPropertyOrder(-1)]`, omitted when null.
  It is set, with `Member.IsComplete` false, both when the budget cuts the source and when the engine's existing
  200-line cap (`SymbolNavigationEngine.GetMemberSourceAsync`) cut it, which today names no next line.
  `Member.EndLine` stays the member's real last line.
- Done when: Build 0 errors; new tests for the 200-line cap and a budget cut on both entry points.
- Defaults: unspecified behaviour is a RESCOPE.
- Effort: S

### Step 4 - GetMethodSource

- Done: 6281a6f3
- Files: `RoslynSentinel.Services.Basic/Navigation/WorkspaceReadNavigationService.cs` (`GetMethodSource`, both
  success returns: method and local function), `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs`
  (description), its tests, tool surface goldens
- Depends on: 1
- Effect: behaviour-changing
- Change: when cut, trim `Source` and set the existing `ReadScope` fields: `IsComplete` false,
  `ReturnedToLine`, `ContinuationOffset`. Pass `reservedChars` = 1024 plus the signature and attribute lengths.
  Description gains: "If readScope.continuationOffset is set, continue with ReadFile(startLine: that value)."
- Done when: Build 0 errors; new test for a cut method.
- Defaults: unspecified behaviour is a RESCOPE.
- Effort: S

### Step 5 - paging switch, docs, rule and eval scenarios

- Done: 6e4342bd
- Files: a startup setting (new, following `InlineBudgetOptions`),
  `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs`, its tests,
  `docs/current/references/reference_tool_response_pipeline.md`, `CLAUDE.md` (Architecture, "Tool responses"),
  `RoslynSentinel.Tests.ModelEval.Live/LargeResultPagingAgentTests.cs`
- Depends on: 2, 3, 4
- Effect: text-neutral for the server unless the setting is on
- Change:
  - Startup setting `--disable-readfile-paging` / `ROSLYNSENTINEL_DISABLE_READFILE_PAGING`, off by default
    (owner, 2026-12-10). When on, whole-file, range and no-solution `ReadFile` reads return the whole content
    with no `nextStartLine`, so the marshaller stores and pages an over-budget one as before this plan. Member
    reads and `GetMethodSource` are unaffected. No tool parameter, no schema change.
  - `Model_PagesLargeResultToFindNeedle` turns the setting on for its run and restores it in teardown; its
    prompt and assertions are unchanged. The fixture is `[NonParallelizable]` if it is not already.
  - `Model_PagesLargeResultToFindNeedle_ReadFileOnly` runs with the setting off and follows `nextStartLine`;
    update its prompt, allowed tools and grading (a `ReadFile` result must carry the needle).
  - State the rule: tools do not measure, page or store results, except disk-reading tools, which page their own
    content through `ContentBudget`.
  - Search prompts and docs for advice to use `GetLargeResult` after a file read and correct it.
- Done when: Build 0 errors; a unit test that an over-budget read with the setting on returns the whole source
  and no `nextStartLine`. The model runs are out-of-run, requested by the owner.
- Defaults: unspecified behaviour is a RESCOPE.
- Effort: S

### Step 6 - over-long line is returned alone

- Done: 96af5ee4
- Depends on: 5. Added by the owner after Step 5; replaces the Decision line about a single over-budget line.
- Effect: behaviour-changing
- Change: when the first line of a cut read does not fit the budget, `ContentBudget.FitLineCount` returns 1 and the
  read (whole-file, range, no-solution, member, `GetMethodSource`) returns that line alone and continues at the next.
  The result carries `notice: "LineExceedsBudget"` (`Common/Paging/ReadNotice.cs`) and an `otherData` hint. The
  marshaller stores and pages an over-threshold line and leaves the continuation field alone; with no solution loaded
  it cannot store, so the rest of that line is not retrievable.
- Done when: Build 0 errors; `ContentBudgetTests`, the read fixtures and category `Ratchet` green.

## Review amendments (2026-12-10, source review at a81b7577; these override the step text above)

All steps:
- Done when also covers: `RunTest` with category `Ratchet` is green (run by the dispatcher), and tool surface
  goldens are regenerated in BOTH `RoslynSentinel.Tests.Harness` and
  `RoslynSentinel.Tests.ModelEval/ToolSurfaceGolden`.

Step 1:
- `ContentBudget` goes in `RoslynSentinel.Common/Paging/ContentBudget.cs`, namespace
  `RoslynSentinel.Common.Paging` (the root-namespace file ratchet forbids a new root file).
- When cutting, `FitLineCount` fills to `min(BudgetChars, OffloadThresholdChars - reservedChars)`, so the
  marshaller never cuts the result a second time and leaves a stale continuation value. Callers measure
  reserved parts with `WireLength`, not raw length.
- Extra test: over budget with a large `reservedChars`.

Step 2:
- `NoSolutionGateFollowsConfiguredDefault` passes unchanged; do not invert it.
- `ReadFile_LargerThanThreshold_ReturnsSourceInlineAsync` (`ReadFileTests.cs`) breaks; update it.
- New tests: over-budget read with no solution, a cut with `showLineEndings: All`, a cut range read.

Step 3:
- The `Member` description (and goldens) says to continue with
  `ReadFile(startLine: nextStartLine, endLine: member.endLine)`; `ReadFile` rejects `startLine` with
  `memberName`. Mark the line `// hint-ok:` for `ToolHintRatchetTests`.

Step 4:
- `GetMethodSource_MethodLargerThanThreshold_ReturnsSourceInlineAsync` (`GetMethodSourceTests.cs`) breaks;
  update it. Cover the local-function return too.
- The description line needs `// hint-ok:` (`ToolHintRatchetTests.Scan_MatchesBaseline`).
- Update the `ReadScope.BuildForMember` doc comment: the member is no longer always returned in full.

Step 5:
- Also update `scripts/roslynsentinel-modeleval.ps1` (the two scenario descriptions), the `ViewResults.cs` doc
  comment, and the default-wire-options statement in `reference_tool_response_pipeline.md`
  (`WireSerializerOptions`, not `McpJsonUtilities.DefaultOptions`).

## Out of scope

- `GetLargeResult` paging of non-file results.
- Halted-session access to `GetLargeResult` (INBOX 2026-12-10).

## Risks and open decisions

- Decided (owner, 2026-12-10): `GetMethodSource` uses the existing `readScope.continuationOffset`, not a new
  `nextStartLine` field.
- Order (owner, 2026-12-10): this plan is implemented before resolver plan 4.
- Decided (owner, 2026-12-10): a `ReadFile` paging off switch (Step 5) keeps `Model_PagesLargeResultToFindNeedle`
  covering `GetLargeResult`; `_ReadFileOnly` covers `nextStartLine`.
- A continuation reads the file as it is then, not a snapshot. `totalLines` shows a size change.
- `reservedChars` is an estimate; a result with unusually large `otherData` can still reach the marshaller's
  threshold and be stored. That is the existing path, not a failure.
