# Plan: paging and count fields leave the services (result envelope step 6, plan 1 of 2)

**Status:** IMPLEMENTED 2026-12-08. `58b16430`, `a656477b`, `29e8adab`, `d6c01f08`, `934d8f82`, `744841d9`, `8457e6fd`, `084815fd`, `fda4d642`, `0d8a33ce`, `871c4f3b`, `b54e7709`, `637271b2`; full suite at `ba131007`: 0 failures.

## Problem

Services and tools set envelope fields that describe delivery, not the domain result, so the same fact has several
writers and a service cannot be converted to return a DTO (step 7) without carrying them. Source:
[proposal_result_envelope_ownership_and_flat_wire.md](../../proposals/proposal_result_envelope_ownership_and_flat_wire.md),
section 5, step 6, decisions D14, D18, D19, D62 and open item 74. Roadmap:
[plan_roadmap_layering_and_project_splits.md](../plan_roadmap_layering_and_project_splits.md), Phase 4.1e.

Non-goals: services returning DTOs (step 7); the single `data` slot and typed pipeline (step 8); the Build/RunTest DTO
rework (Phase 4.2b); loop-latch or breaker behaviour.

It worked when: `TotalRecords` and `ListSummary` no longer exist on `SentinelCallToolResult`; only the delivery layer and
`GetLargeResult` set `Paging`, `NextOffset` and `HasMoreData`, held by a ratchet; each field changes the wire at most
once; no test fails.

## Decision

- **2026-12-08, S1 (Q1 = A; reopens the roadmap order of 2026-12-07): step 6 is planned now (owner).** It runs ahead of
  Phase 4.2, 4.2b and the 4.3 move.
- **2026-12-08, S2 (Q4 = A): the `envelope` to `readScope` rename (D14) and the payload `workspaceVersion` copies are in
  step 6 (owner).**
- **2026-12-08, S3 (Q5 = A): setters in services, engines and `Tools.*` all go (owner).** Exempt: `GetLargeResult`
  (delivery) and Build/RunTest (Phase 4.2b; narrowed by S9).
- **2026-12-08, S4 (Q2 = A): two plans (owner).** This one covers `Paging`, `hasMoreData`, `totalRecords`/`listSummary`
  and the S2 items. A second design session covers `statusMessage`, `warningDetails` and `findings` (Q8-Q12, Q15).
- **2026-12-08, S5 (consequence of S3): `GetLargeResult` keeps `Paging = AlreadyPaged`,** so no new marker is needed.
- **2026-12-08, S6 (Q3 = A; amends D19): only the delivery layer writes `hasMoreData`/`nextOffset` (owner).** Tools report
  domain facts in the payload; no `IPagedResult`. A ranged ReadFile and a capped list no longer set the flag.
- **2026-12-08, S7 (Q7 = A; amends D18): counts go into the payload only where they would be lost (owner).** `ListAll`
  and the `ScanAsyncMigrationCandidates` page get named results, `TextSearchResult` gets a total; every other count
  setter is deleted. Bare lists elsewhere stay (D53 holds).
- **2026-12-08, S8 (Q6 = A; D62 default): the pager pages a nested list itself when one row exceeds the page (owner).**
  `PagingPaths`, `TypesMembersPathTemplate` and the GetFileOutline hint are deleted.
- **2026-12-08, S9 (Q19 = A; narrows S3): `RunTest`'s `TotalRecords`/`ListSummary` setter moves too, and both properties
  are deleted from `SentinelCallToolResult` (owner).** The by-test-class grouping becomes a `RunTest` payload member.
- **2026-12-08, S10 (Q13 = A): no model eval (owner).** Tests and wire goldens cover the change.
- **2026-12-08, S11 (Q20 = A): the broadened attribute miss may carry the zero-hit note (owner).** It then behaves like
  the narrow miss.
- **2026-12-08, S12 (Q21 = B): Search text keeps the per-file counts as `hitsByFile` in the payload (owner).** A model can
  page through the results or narrow the search to a file of interest.
- **2026-12-08, S13 (Q22 = A; replaces the S12 shape): Search text carries `Summary` (`ListSummary`, counting all matches),
  always present (owner).** It is an object, so the pager never pages it; it replaces `TotalMatchCount` and `HitsByFile`.
- **2026-12-08, S14 (Q23 = A): `LiteralResults` and `RegexResults` merge into one paged `Matches` list (owner).**
- **2026-12-08, S15 (Q24 = A): `matchedAs` leaves the wire; `column` too (Q25) (owner). Both stay in `TextSearchMatch`
  under `[JsonIgnore]`,** so the change is easy to revert.
- **2026-12-08, S16 (Q25 = A): one row per matching line (owner).** Counts mean matching lines.
  `RegexOverlapCount` is removed and `regexPatternValid` is sent only when false (stated to the owner, no objection).
- **2026-12-08, Readiness (plan-design): independent review at `ed0ff064` source (HEAD `caf506b4` adds docs only).** All
  findings corrected, including a third round on the rewritten Step 7; the round 2 and 3 corrections were not re-reviewed.
- **2026-12-08, Q16 (investigation): no sequencing gate.** The leftovers of `plan_error_codes_follow_cause` name none of
  the paging or count setter files (inferred from its text; last content change c4357b92).
- **2026-12-08, Q17 (probe): tool routes work.** `RenameSymbol(dryRun: true)` of
  `P:RoslynSentinel.Common.Data.FileOutlineResult.Envelope` (2 files) and
  `P:RoslynSentinel.Services.Basic.Navigation.MethodSourceResult.Envelope` (3 files) to `ReadScope` succeeded; JSON key
  strings stay hand edits. `ReplaceSnippet(action: validate)` deleting an initializer line
  (`SymbolRelationshipService.cs:364`) was clean. About 40 setters, so no bulk tool is needed.
- **2026-12-08, Q18 (investigation): goldens are rewritten with
  `RunTest(environment: ROSLYNSENTINEL_UPDATE_WIRE_GOLDENS=1)` on `WireGoldenTests`;** the run writes the files and fails
  on purpose (`reference_tool_response_pipeline.md:280-283`, used by envelope steps 2-4).
- **2026-12-08, implementer defaults (not owner decisions):**
  - `ListAll` always returns `symbols`; `summary` (`ListSummary`) is present only when the list was capped.
  - The Asyncify page returns `candidates`, `totalCandidates`, `nextOffset` (null on the last page).
  - Nested paging rule: as written in Step 2.
  - The "tool capped this list" sentence (`SequenceMessages.cs:36-40`) is deleted; `warningDetails` already says it.
  - The offload pointer no longer carries `listSummary`; its `itemCount` comes from `CountResultItems`.
  - `GetLargeResult` loses the top-level `totalRecords`; its payload already has `EnvelopePageResult.Total`.
  - Payload `workspaceVersion` members get `[JsonIgnore]` rather than deletion.
  - The `RunTest` grouping is omitted when there are no failed rows, as today's grouping would be empty.
  - Wording need not be preserved (D63); no compatibility reader for stored large results (7-day life).

- **2026-12-08, run: owner present, Batched** (owner). Batches: A = Steps 1-4, B = 5-7, C = 8-10, D = 11-13.

## Current design

- Built: setters of `Paging`, `hasMoreData`, `totalRecords`/`listSummary` removed (S3, S9), the last two properties
  deleted; nested-row paging (S8); `ListAll` and Asyncify page results (S7); Search text as `summary` plus one `matches`
  list, one row per line (S13-S16); `readScope`;
  payload `workspaceVersion` copies off the wire; `hasMoreData` omitted when false (D19).
- Left out: `statusMessage`, `warningDetails`, `findings` (plan 2); other Build/RunTest fields (4.2b); eval (S10).
- Exceptions: none.
- Simplest alternative: delete the setters and nothing else. Rejected: capped `ListAll`, Search text and the Asyncify page
  would silently lose their totals.
- Still open: nothing.

## Execution rules

Run mode: Batched - 14 steps, most sharing `WorkspaceReadNavigationService.cs`, so steps run in order.

- Baseline: 0 failing tests at `ed0ff064` or later. The 2026-12-07 nightly reported `LongMessagePins_NeverExceedTheBaseline`
  failing at `802dd1cb`; Step 0 confirms the state before any edit.
- Steps 0, 11 and 13 run tests with `suite: "full"` (`RunTestTests` is out of process).
- Every commit builds with 0 errors and its named tests pass.
- Check `Git(status)` and `ListAgents` before each step. No peer holds a file in this area on 2026-12-08.
- Step 7 shortens WRNS, so find later WRNS anchors (Steps 8, 11, 12) by member name, not line number.
- A golden changes only in a step that lists it. Review the golden diff before committing.
- A check on message text that a step breaks becomes a check on a code or field (D64).
- Do not rename `EnvelopePageResult.Envelope`; it also serializes as `envelope` and is a different thing.
- Add no new `SentinelCallToolResult` references in `Services.*` or `Engines.*` (`known-envelope-references.txt`).
- Placement (checklist item 4): the two new records sit beside their element types (`Common/Data`, `Common/Migration`);
  the pager change stays in the pager; `WorkspaceReadNavigationService` and `AsyncifyTools` change in place (no new
  logic beyond one private predicate in Step 1).

Aliases: WRNS = `RoslynSentinel.Services.Basic/Navigation/WorkspaceReadNavigationService.cs`, WFES =
`RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs`, SRS =
`RoslynSentinel.Services.Basic/Navigation/SymbolRelationshipService.cs`, SNS = `.../Navigation/SymbolNavigationService.cs`,
WPMS = `RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs`, WBTS =
`RoslynSentinel.Services.Basic/BuildTest/WorkspaceBuildTestService.cs`, ENV =
`RoslynSentinel.Common/SentinelCallToolResult.cs`, SEQM = `RoslynSentinel.Common/SequenceMessages.cs`, PAGER =
`RoslynSentinel.Common/SequencePager.cs`, ASYNC = `RoslynSentinel.Tools.Advanced/AsyncifyTools.cs`.

Tier limit for `implementer` (D1): 3 files, 15 edits. Steps over it are `implementer-senior`, which has no tier limit.
Edit counts are estimates from the anchors.

| Step | Prod files | Test files | Edits (about) | Projects | Lane | Effort |
| --- | --- | --- | --- | --- | --- | --- |
| 1 zero-hit gate | 1 | 1 | 8 | 2 | implementer | S |
| 2 nested-row paging | 2 | 1 (new) | 6 | 2 | implementer | S |
| 3 outline hint | 2 | 4 | 12 | 4 | implementer-senior | S |
| 4 dead hint code | 4 | 5 | 28 | 3 | implementer-senior | S |
| 5 readScope | 4 | 3 | 25 | 4 | implementer-senior | S |
| 6 workspaceVersion copies | 5 + 1 script | 2 | 10 | 5 | implementer-senior | S |
| 7 Search text | 4 + 1 script | 10 | 80 | 5 | implementer-senior | M |
| 8 ListAll | 4 | 8 | 45 | 5 | implementer-senior | M |
| 9 Asyncify page | 2 | 2 | 20 | 3 | implementer-senior | S |
| 10 other count setters | 5 | 9 | 45 | 5 | implementer-senior | M |
| 11 RunTest and property deletion | 9 + 1 script | 8 | 35 | 7 | implementer-senior | M |
| 12 hasMoreData | 3 | 3 | 12 | 4 | implementer-senior | S |
| 13 ratchet, docs, full run | 0 | 1 (new) | 15 | 1 | implementer-senior | S |

## Steps

### Step 0 - baseline
- Files: none.
- Depends on: none
- Effect: none.
- Change: run `RunTest(suite: "full")` once at HEAD and record the failing tests (expected none).
- Done when: the result is written into this plan; any failure is reported before Step 1.
- Defaults: a pre-existing failure unrelated to these files is logged to `docs/current/INBOX.md`, not fixed here.
- Effort: S
- Done: 2026-12-08, full suite at `b9764eeb` (`Invoke-WorktreeTests.ps1 -Suite full`, 1158 s): 0 failures.

### Step 1 - zero-hit gate reads the payload
- Files: WRNS, `RoslynSentinel.Tests.Tools.Basic/ZeroHitSearchHintToolTests.cs`
- Depends on: 0
- Effect: per S11: the attribute search that broadens and finds nothing can now carry the zero-hit note.
- Change: `AddZeroHitEvidence` (WRNS:1422-1437) stops reading `TotalRecords`/`ListSummary` and decides from
  `result.SuccessData`: `CallersSearchResult`, `ImplementationsSearchResult` and `ReferencesSearchResult` by
  `Summary.TotalCount == 0`; any other non-dictionary `ICollection` by `Count == 0`; a dictionary is never a zero hit.
  Text mode is still skipped. In the tests, remove every envelope `TotalRecords`/`ListSummary` initializer in the file,
  including the error fixture at :222 (the property is deleted in Step 11, which does not list this file). Fixtures that
  build `SuccessData = new object(), TotalRecords = 0` build an empty list; the one at :170 (the "no note" case) builds a
  non-empty list; the one at :241 builds a references result.
- Done when: `Build` 0 errors; `ZeroHitSearchHintToolTests` passes, with new case
  `AddZeroHitEvidence_EmptyDictionary_AddsNoNote`.
- Defaults: a payload type not listed is not a zero hit.
- Effort: S
- Done: `58b16430`

### Step 2 - the pager pages nested lists of an oversize row
- Files: PAGER, `RoslynSentinel.Common/ToolResultMarshaller.cs`,
  `RoslynSentinel.Tests.Server/SequencePagerNestedRowTests.cs` (new)
- Depends on: 0
- Effect: behaviour-changing only for a result with a row too large for one page.
- Change: `SequencePager.ResolveSequence` (PAGER:62) gains a last optional parameter `int budgetChars = 0`;
  `ToolResultMarshaller` (:324, the only production caller, reached only for over-budget results) passes its budget.
  Take the lists chosen by the `[ResultRecords]` rule (:110-114) or the default rule (:116-151). The room is
  `budgetChars` minus the serialized envelope with **all** chosen lists emptied (the base `BuildListsPage` uses). A list
  with an element larger than the room, and with a non-empty nested array, is replaced by the paths `<list>[i].<property>`,
  where `<property>` is the nested array property with the largest combined size across its elements. Other chosen lists
  stay as they are, in document order. When any list is replaced, the sequence uses `PagingOrder.Linear`. One level only.
  Guard: build the envelope with every unreplaced chosen list emptied and, in each replaced list, only those nested arrays
  emptied; if it is over budget, replace nothing (today's paging by row then applies). `budgetChars` 0 keeps today's
  behaviour.
- Done when: `Build` 0 errors; `SequencePagerNestedRowTests` and `SequencePagerTests` pass.
- Defaults: element serialization is repeated rather than cached; the path runs only on over-budget results.
- Effort: S
- Done: `a656477b`

### Step 3 - delete the GetFileOutline paging hint
- Files: WRNS, `RoslynSentinel.Engines.Basic/OutlineGrouper.cs`,
  `RoslynSentinel.Tests.Engines.Basic/OutlineGrouperTests.cs`,
  `RoslynSentinel.Tests.Server/GetFileOutlinePagingTests.cs`,
  `RoslynSentinel.Tests.Tools.Basic/GetFileOutlineNestedShapeTests.cs`,
  `RoslynSentinel.Tests.Tools.Basic/EnvelopePageResultDisplayPathTests.cs`, goldens `Big.Paged.GetFileOutline`,
  `Big.Paged.GetLargeResult.page2` (only if they differ)
- Depends on: 2
- Effect: behaviour-changing: a file whose types each fit a page now pages by type, not by member.
- Change: remove WRNS:523-524 and `Paging = paging` (:545); delete `OutlineGrouper.PagingPaths` (:153-165) and
  `TypesMembersPathTemplate` (:14), fix the class summary (:10), delete `OutlineGrouperTests.cs:187-198` and the
  paging-hints test (`GetFileOutlineNestedShapeTests.cs:84-97`). `EnvelopePageResultDisplayPathTests` (:16, 19, 27) uses
  its own literal template. `GetFileOutlinePagingTests` seeds two 200-method classes, which now page by type: replace
  with `SingleOversizeType_PagesMembers` (one type larger than a page; the path displays as `types[0].members`) and
  `TwoMidSizeTypes_PageByType`.
- Done when: `Build` 0 errors; the four fixtures and `WireGoldenTests` pass.
- Defaults: if `SingleOversizeType_PagesMembers` cannot pass, stop and RESCOPE (Step 2 is wrong); do not restore the hint.
- Effort: S
- Done: `29e8adab`

### Step 4 - remove the dead hint path rule
- Files: `RoslynSentinel.Common/PagingHints.cs`, PAGER, `RoslynSentinel.Common/ToolResultMarshaller.cs` (:324 and its
  doc), ENV (the `Paging` doc comment), `SequencePagerTests.cs`, `PagingHintsAlreadyPagedSignalTests.cs` (:19, 28),
  `ToolResultMarshallerOnModeTests.cs` (:422, :533), `SearchRelationshipResultsWireTests.cs` (:58),
  `RoslynSentinel.Tests.Server/SequencePagerNestedRowTests.cs` (it passes `hints` until this step),
  `docs/current/references/reference_removed_code.md`
- Depends on: 3
- Effect: text-neutral (no producer of `RecordsPaths` is left after Step 3).
- Change: `PagingHints` becomes `public sealed record PagingHints(bool AlreadyPaged = false)` and keeps
  `ForAlreadyPagedPage()`. Remove the hint rule (PAGER:82-108) and `ResolveArrayPath`; `ResolveSequence` becomes
  `(JsonObject envelope, Type? successDataType, JsonSerializerOptions wireOptions, int maxUnitChars = DefaultMaxUnitChars,
  int budgetChars = 0)` (the logger only logged ignored hints). Delete or rewrite the tests that pass hints.
  `PagingOrder` stays. Log the removal in the removed-code reference.
- Done when: `Build` 0 errors; `Search` for `RecordsPaths` over `*.cs` (case-insensitive, so the `"recordsPaths"` string
  at `SequencePagerTests.cs:698` goes too) finds nothing; the listed fixtures pass.
- Defaults: if a production producer of `RecordsPaths` exists, stop and RESCOPE.
- Effort: S
- Done: `d6c01f08`

### Step 5 - `envelope` becomes `readScope`
- Files: `RoslynSentinel.Common/Data/FileOutlineResult.cs`, WRNS, SEQM, `RoslynSentinel.Common/ReadEnvelope.cs`,
  `GetMethodSourceTests.cs`, `SequenceLargeResultPagingTests.cs` (:222, 239, 254, 264, 465-466),
  `ToolResultMarshallerOnModeTests.cs` (:555, 571, 588, 613-615), goldens `A.GetFileOutline`, `A.GetMethodSource.hit`,
  `Big.Paged.GetFileOutline`, `Big.Paged.GetLargeResult.page2`, `reference_tool_response_pipeline.md` (:288)
- Depends on: 3
- Effect: behaviour-changing: the read-scope member of GetFileOutline and GetMethodSource is named `readScope`.
- Change: `RenameSymbol` both properties to `ReadScope` (ids in Decision Q17). Add `public const string WireName =
  "readScope"` on `ReadEnvelope` and use it at SEQM:48, 106, 144, 154.
- Done when: `Build` 0 errors; `Search` for `["envelope"]` in `RoslynSentinel.Common` finds nothing; the listed fixtures
  and `WireGoldenTests` pass.
- Defaults: `RenameSymbol` residual mentions are left alone unless they are the JSON key of `ReadEnvelope`.
- Effort: S
- Done: `934d8f82`

### Step 6 - payload `workspaceVersion` copies off the wire
- Files: `RoslynSentinel.Common/AppliedChangeSummary.cs`, `RoslynSentinel.Common/ApplyChangesResult.cs`,
  `RoslynSentinel.Services.Basic/Refactoring/QualifyCrefsReport.cs` (:69),
  `RoslynSentinel.Services.Basic/Refactoring/TestCategoryApplyReport.cs` (:71),
  `RoslynSentinel.Tools.Basic/ServerStatusTools.cs` (:413), `scripts/Measure-CompilationWarmup.ps1`,
  `RoslynSentinel.Tests.Server/PayloadWorkspaceVersionTests.cs` (new),
  `RoslynSentinel.Tests.Engines.Basic/AppliedChangeSummaryWireShapeTests.cs` (:18), golden `A.ReplaceSnippet.success`
- Depends on: 0
- Effect: behaviour-changing: `workspaceVersion` appears only at the top level of a response.
- Change: `[JsonIgnore]` on the `WorkspaceVersion` member of `AppliedChangeSummary`, `ApplyChangesResult` (positional:
  `[property: JsonIgnore]`), `QualifyCrefsSummary`, `TestCategoryAppliedSummary` and `McpServerStatusResult`. The warmup
  script's call helper (:172 returns only `successData`) also copies the response's top-level `workspaceVersion` onto the
  returned object, so its reads (:254-255, 280, 287, 333, 345) stay. The new test serializes with the wire (camelCase)
  options and first asserts another known property is present. `CompilationWarmupSnapshot` stays.
- Done when: `Build` 0 errors; `PayloadWorkspaceVersionTests`, `AppliedChangeSummaryWireShapeTests` and `WireGoldenTests`
  pass.
- Defaults: if any of the five types is deserialized from stored JSON and the value is read, stop and RESCOPE.
- Effort: S
- Done: `744841d9` (the warmup script was edited, not run).

### Step 7 - Search text result: summary plus one match list
- Files: `RoslynSentinel.Common/Data/TextSearchResult.cs`, `RoslynSentinel.Common/Data/TextSearchMatch.cs`,
  WRNS (`SearchSolutionText`, :1117-1375), `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs` (:71, the
  `SearchSolutionTextTool` description), `scripts/New-WireResultGoldens.ps1` (:73-94),
  `RoslynSentinel.Tests.Server/Resources/Golden/search_300_hits.json` (rewritten by that script), tests
  `RoslynSentinel.Tests.Server/ResultPagerTests.cs`, `BatteryTwentyTests.cs`, `SearchModeTests.cs`,
  `EnvelopeLargeResultPagingTests.cs` (:179, 208, 214, 223, 232, 274), `ReadNavigationRecordsObservedTests.cs`,
  `LargeResultMissTests.cs` (:87), `SearchSolutionTextIncludeTestsTests.cs`, `SearchSolutionTextRecoveryHintTests.cs`,
  `SequenceLargeResultPagingTests.cs`, `ZeroHitSearchHintToolTests.cs`, goldens `A.Search.text.hit`,
  `A.Search.text.zero`, `Stale.SearchHit`, `Orient.zeroSearch1`-`3`, `Big.Offloaded.SearchTextPublic` and any other that
  differs
- Depends on: 1
- Effect: behaviour-changing: Search text returns `{ summary, matches }`; no `totalRecords`, `listSummary` or
  `hasMoreData`; one row per matching line, without `column` or `matchedAs` on the wire.
- Change:
  - `TextSearchResult(ListSummary Summary, [property: ResultRecords] List<TextSearchMatch> Matches,
    bool? RegexPatternValid)`; `RegexPatternValid` is null when the pattern compiles (omitted) and false when it does
    not. `RegexOverlapCount`, `LiteralResults` and `RegexResults` go. Rewrite the type's comments.
  - `TextSearchMatch`: add `[property: JsonIgnore]` to `Column` and `MatchedAs`; keep both members and keep setting them,
    so removing the attributes restores the fields (S15).
  - WRNS: replace the position dedupe and the overlap loop (:1219-1245) with one `DistinctBy` on (path upper-cased, line)
    over the ordered hits, as its own statement (S16). `Summary` is `SummarizeListResult.Build` over **all** unique hits,
    before the `maxResults` cap; `Matches` is the capped rows in path and line order. The zero-match result carries a
    summary with total 0. Delete the envelope `TotalRecords`, `HasMoreData`, `ListSummary`.
  - The description names `summary` and `matches` and no removed field. Its method has no `[McpServerTool]`, so no
    tool-surface golden changes.
  - `statusMessage` is built from the same summary, so the file count in "X of Y matches returned across N files" now
    counts all matching files. That is intended; update the comment above it.
  - Rerun `New-WireResultGoldens.ps1`. In `ResultPagerTests`, invert
    `ResolveRecordsPath_TextSearchResult_DeclaresNoSingleList` (:425-431; the path is now `successData.matches`), rename
    `SearchProbeData.RegexResults` to `Matches` (:86-95) and update :132-137, :150 and :418.
  - In `EnvelopeLargeResultPagingTests` (except :208) and `LargeResultMissTests` (:87, including its misspelt input),
    `successData.regexResults` becomes `successData.matches`.
  - New tests: `SequenceLargeResultPagingTests.TextSearch_SummaryOnEveryPage` and
    `BatteryTwentyTests.SearchSolutionText_WireRow_OmitsColumnAndKind` (wire serializer options).
- Done when: `Build` 0 errors; the listed fixtures and `WireGoldenTests` pass.
- Defaults: the cap stays visible in `warningDetails` as today. The overlap-count tests become one-row-per-line tests.
  `EnvelopeLargeResultPagingTests` (:208) uses `successData.summary` as its non-pageable node. An old `TotalRecords`
  assert becomes `Summary.TotalCount`; an old `HasMoreData` assert becomes `Summary.TotalCount > Matches.Count`.
- Effort: M
- Done: `8457e6fd`

NEW-DTO: none (`TextSearchResult` members change; `ListSummary` is reused).

### Step 8 - `ListAll` returns a named result
- Files: `RoslynSentinel.Common/Data/SymbolListResult.cs` (new), WRNS (`ListAll`, :559-707),
  `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs` (`IsEmptyListAllResult`, :777-807),
  `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs` (:126, XML doc :155-156), tests
  `ComprehensiveToolTests.cs` (:224, 245, 258), `BatteryTwentyTests.cs`, `GetFileOutlineNestedShapeTests.cs`
  (:62, 118, 123), `ListAllIncludeTestsTests.cs`, `OutlineEnumMemberTests.cs` (:58-59),
  `SearchNamespaceDocCommentIdTests.cs` (:63-67), `SearchModeTests.cs` (:592), `ZeroHitSearchHintToolTests.cs`,
  `OrientationBreakerFilterTests.cs`, goldens `A.ListAll`, `Big.Offloaded.ListAll`, `Big.Capped.SearchMethodKind`,
  `Orient.allowedListAll`, both `ToolSurfaceGolden` `_catalog.json` files
- Depends on: 1, 7
- Effect: behaviour-changing: `ListAll` and the Search kind modes return `{ symbols, summary? }`.
- Change: new `public sealed record SymbolListResult(IReadOnlyList<SolutionSymbolEntry> Symbols, ListSummary? Summary)`
  with `Summary` omitted when null. All `ListAll` returns use it; delete `TotalRecords`, `HasMoreData`, `ListSummary` at
  :663-696. The warning text (:674) names `summary`. `AddZeroHitEvidence` gets a `SymbolListResult` case
  (`Symbols.Count == 0`). `IsEmptyListAllResult` reads an empty array under
  `successData.<JsonNamingPolicy.CamelCase.ConvertName(nameof(SymbolListResult.Symbols))>`. In the Search description,
  `totalRecords/hasMoreData show truncation` becomes `summary shows truncation` (16 characters shorter; Search has 64
  characters of headroom). The test casts of the old list fail only at run time. `OrientationBreakerFilterTests`
  (:229-232) asserts a top-level `totalRecords` of 0: assert an empty `successData.symbols` instead.
- Done when: `Build` 0 errors; the listed fixtures (with new case
  `ZeroHitSearchHintToolTests.AddZeroHitEvidence_EmptySymbolList_AddsNote`), `WireGoldenTests`,
  `ClaudeLeanSchemaBudgetTests`, `ToolSurfaceParityTests` and `EvalToolSurfaceParityTests` pass (regenerate the catalogs
  with `ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1`).
- Defaults: `Summary` is set exactly when today's `ListSummary` was set.
- Effort: M
- Done: `084815fd`

NEW-DTO: SymbolListResult (Result, Common.Data)
Evaluated: ListSummary - counts only, no rows; OperationDetailResult - operation-shaped items
Wire impact: new tool output field(s)

### Step 9 - Asyncify page result
- Files: `RoslynSentinel.Common/Migration/MigrationCandidatePageResult.cs` (new), ASYNC (:244, :249-289),
  `MigrationScanResultTests.cs` (`Wrap<T>` :135-147 and its users), `SentinelAsyncifyToolsTests.cs` (:187, 236, 240)
- Depends on: 0
- Effect: behaviour-changing: the page path of `ScanAsyncMigrationCandidates` returns
  `{ candidates, totalCandidates, nextOffset }`; neither path sets `totalRecords` or `hasMoreData`.
- Change: new
  `public sealed record MigrationCandidatePageResult(IReadOnlyList<MigrationCandidateFinding> Candidates, int TotalCandidates, int? NextOffset)`;
  `NextOffset` is `offset + candidates.Count` when that is below the total, else null. Delete the envelope `TotalRecords`
  (:244, :286) and `HasMoreData` (:287).
- Done when: `Build` 0 errors; `MigrationScanResultTests` and `SentinelAsyncifyToolsTests` pass.
- Defaults: `TotalCandidates` is the post-filter total, as `totalRecords` is today.
- Effort: S
- Done: `fda4d642`

NEW-DTO: MigrationCandidatePageResult (Result, Common.Migration)
Evaluated: MigrationScanSummary - summarize path, no rows; EnvelopePageResult - JSON nodes for GetLargeResult
Wire impact: new tool output field(s)

### Step 10 - remaining count setters
- Files: WPMS (:69, 85, 95, 114, 139, 188, 269), SRS (:100, 115, 158, 365, 379, 412), SNS (:124, 135),
  `RoslynSentinel.Tools.Advanced/ScanTools.cs` (:1055, 1112, 1127),
  `RoslynSentinel.Tools.Advanced/IntelligenceTools.cs` (:108), tests `BatteryTwentyTwoTests.cs`,
  `LocateSymbolIncludeTestsTests.cs`, `LocateSymbolNotFoundCandidateTests.cs`, `ListSolutionItemsAllTests.cs`,
  `SearchModeTests.cs`, `BatteryTwentyTests.cs`, `ZeroHitSearchHintToolTests.cs`,
  `RoslynSentinel.Tests.Server/ToolCallEchoFilterTests.cs` (:261),
  `RoslynSentinel.Tests.Server/WirePathRelativizeFilterTests.cs` (:304), goldens `A.LocateSymbol.hit`/`miss`,
  `A.Search.symbol.hit`/`miss`
- Depends on: 1, 8
- Effect: behaviour-changing: these tools no longer send `totalRecords`/`listSummary`; the payload is unchanged.
- Change: delete the setters; remove locals that become unused. Test asserts move to the payload's count. The two
  Tests.Server cases go through FindReferences and parse the offload stub, which has no `successData`: read the stored
  large-result file and assert `successData.summary` (`WirePathRelativizeFilterTests` already opens it). Rename
  `OffloadedLargeResult_StubRelaysListSummary_...` to match.
- Done when: `Build` 0 errors; the listed fixtures and `WireGoldenTests` pass.
- Defaults: nothing is added to a payload.
- Effort: M
- Done: `0d8a33ce`. One `ToolCallEchoFilterTests` case fails when run alone, also at `b9764eeb` (not from this plan). Fixed in `ba131007`.

### Step 11 - `RunTest` grouping, then delete the two properties
- Files: `RoslynSentinel.Engines.Basic/TestRunEngine.cs` (`TestRunResult`, :51-98), WBTS (:560-577),
  `RoslynSentinel.Common/ToolParams.cs` (:18), ENV (:489, :525-528), WRNS (:1993),
  `RoslynSentinel.Server.Advanced/LargeResultOffloadFilter.cs` (:187-202, :270),
  `RoslynSentinel.Common/OffloadPointerResult.cs` (:36), SEQM (:36-40, :64-71),
  `RoslynSentinel.Common/SummarizeListResult.cs` (doc comment), `scripts/New-WireResultGoldens.ps1`, tests
  `RoslynSentinel.Tests.Tools.Basic.BuildRunTest/RunTestTests.cs`,
  `ToolResultMarshaller{Detached,Passthrough,OnMode}Tests.cs`, `LargeResultOffloadFilterHandlerTests.cs` (:144-170),
  `SequenceLargeResultPagingTests.cs`, goldens that still hold `totalRecords`/`listSummary`, `ToolSurfaceGolden`
- Depends on: 7, 8, 9, 10
- Effect: behaviour-changing: `RunTest` returns the grouping as `failuresByTestClass`; no response has a top-level
  `totalRecords` or `listSummary`.
- Change: add `public ListSummary? FailuresByTestClass { get; init; }` to `TestRunResult` (omitted when null), set it in
  WBTS from `failedRows` when not empty, and delete `TotalRecords`/`ListSummary` at :577. Add `failuresByTestClass` to the
  RunTest returns text (`ToolParams.cs:18`; at most 40 characters, within the per-tool 5000 and total headroom 741).
  Delete the two envelope properties, `OffloadPointerResult.ListSummary`, the offload filter's reads and the "capped this
  list" sentence. Remove the two keys from `New-WireResultGoldens.ps1` and rerun it; keep
  `LargeResultInfo.TotalRecords` (`ENV:596`) and the `ListSummary` record type.
- Done when: `Build` 0 errors; `RunTest(suite: "full")` of the listed fixtures plus `ResultPagerTests`,
  `EnvelopeLargeResultPagingTests`, `LargeResultMissTests`, `WireGoldenTests`, `ClaudeLeanSchemaBudgetTests`,
  `ToolSurfaceParityTests` and `EvalToolSurfaceParityTests` passes.
- Defaults: a test that asserted a removed top-level count asserts the payload count, or is deleted if the payload has
  none.
- Effort: M
- Done: `871c4f3b`. `failuresByTestClass` counts the returned failed rows only, as `listSummary` did.

NEW-DTO: none (one member added to `TestRunResult`).

### Step 12 - only delivery writes `hasMoreData`, omitted when false
- Files: WFES (:824, 864, 1032, 1072, 1082), WRNS (:1657), ENV (:494 and its TODO), `ReadFileTests.cs` (:253),
  `GetOperationDetailTests.cs` (:144, 153, 171), `RoslynSentinel.Tests.Server/HasMoreDataWireTests.cs` (new), all wire
  goldens
- Depends on: 11
- Effect: behaviour-changing: a ranged `ReadFile` no longer sends `hasMoreData: true`; no response sends a top-level
  `hasMoreData: false`.
- Change: delete the six tool setters; add
  `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]` to `SentinelCallToolResult.HasMoreData`.
- Done when: `Build` 0 errors; `ReadFileTests`, `GetOperationDetailTests`, `ReadFilePagingLoopTests`,
  `HasMoreDataWireTests` and `WireGoldenTests` pass; any `"hasMoreData":false` left in a golden is inside a payload.
- Defaults: `EnvelopePageResult.HasMoreData` (payload) is unchanged.
- Effort: S
- Done: `b54e7709`

### Step 13 - ratchet, docs, full run
- Files: `RoslynSentinel.Tests.Engines.Basic/TransportFieldSetterRatchetTests.cs` (new),
  `docs/known-transport-field-setters.txt` (new), `reference_tool_response_pipeline.md` (:81, 84-85, 112, 119, 163-167,
  225, 301, 306), `reference_common_family_map.md` (:343), `reference_not_found_recovery_ladder.md` (:55),
  `reference_file_watcher_and_drift_detection.md` (:269, 293-300), the proposal (step 6 status),
  `docs/current/TODO.md`, the roadmap, `docs/generated/todo_markers.md`
- Depends on: 4, 5, 6, 12
- Effect: text-neutral.
- Change: the ratchet counts assignments to `Paging`, `NextOffset` and `HasMoreData` per file in `Services.*`,
  `Engines.*` and `Tools.*`, using `RepoSourceScan` and `SourceCountBaseline` as `EnvelopeReferenceRatchetTests` does
  (`[Category("Ratchet")]`). It is name-based, so the baseline records the exempt `GetLargeResult` and payload-member
  assignments; write it with `ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1`. Add scanner self-tests on parsed
  snippets. Update the docs and regenerate `todo_markers.md` with `scripts/Get-TodoMarkers.ps1`. In the proposal, leave
  the `[ResultRecords]` part of item 74 open.
- Done when: `Build` 0 errors; `RunTest(suite: "full")` has 0 failures.
- Defaults: doc anchors that moved are found by searching for the field name.
- Effort: S
- Done: `637271b2`; full suite at `ba131007`: 0 failures.

## Tests

All in-process except `RunTestTests` (existing out-of-process fixture; only it proves the grouping on a real run).

| Test | Step | Behaviour | Asserts and pass criterion |
| --- | --- | --- | --- |
| `ZeroHitSearchHintToolTests.AddZeroHitEvidence_EmptyDictionary_AddsNoNote` (new) | 1 | gate reads payload | no finding added; existing cases pass |
| `SequencePagerNestedRowTests.OversizeRow_PagesNestedArray` (new) | 2 | S8 | paths are `successData.<list>[i].<property>`, order Linear |
| `SequencePagerNestedRowTests.RowsWithinRoom_PagesTopLevelRows` (new) | 2 | S8 | path is the list itself |
| `SequencePagerNestedRowTests.ResultRecordsList_OversizeRow_Expands` (new) | 2 | S8 | same expansion under `[ResultRecords]` |
| `SequencePagerNestedRowTests.BaseOverBudget_DoesNotExpand` (new) | 2 | S8 | path is the list itself |
| `SequencePagerNestedRowTests.TwoLists_OnlyOversizeRowListExpands` (new) | 2 | S8 | the other list's path is unchanged |
| `GetFileOutlinePagingTests.SingleOversizeType_PagesMembers` (new) | 3 | S8 end to end | page path `types[0].members`; all members returned across pages |
| `GetFileOutlinePagingTests.TwoMidSizeTypes_PageByType` (new) | 3 | S8 end to end | page units are type rows |
| `PagingHintsAlreadyPagedSignalTests` (existing) | 4 | S5 | signal raised, `AlreadyPaged` true |
| `GetMethodSourceTests`, `WireGoldenTests` (existing) | 5 | `readScope` | member present under the new name |
| `PayloadWorkspaceVersionTests.PayloadTypes_DoNotSerializeWorkspaceVersion` (new) | 6 | copies off the wire | five types: control property present, `workspaceVersion` absent |
| `BatteryTwentyTests` text cap cases (existing) | 7 | S13 | capped: `Summary.TotalCount` > `Matches.Count`; with `TruncatedFileCount` 0, `ByFile` counts add up to the total |
| `BatteryTwentyTests` literal and regex overlap cases (rewritten) | 7 | S14, S16 | a line matched twice is one row |
| `SequenceLargeResultPagingTests.TextSearch_SummaryOnEveryPage` (new) | 7 | S13 | page 1 and page 2 hold the same full `summary`; only `matches` pages |
| `BatteryTwentyTests.SearchSolutionText_WireRow_OmitsColumnAndKind` (new) | 7 | S15 | `line` present; `column`, `matchedAs` absent |
| `BatteryTwentyTests.SearchKindMode_*` (existing) | 8 | S7 | capped: `Summary.TotalCount` > `Symbols.Count`; uncapped: `Summary` null |
| `ZeroHitSearchHintToolTests.AddZeroHitEvidence_EmptySymbolList_AddsNote` (new) | 8 | gate | note added |
| `OrientationBreakerFilterTests.TrippedBreaker_EmptyListAll_DoesNotResetBreaker` | 8 | breaker unchanged | `successData.symbols` empty; breaker stays tripped |
| `MigrationScanResultTests` page cases (existing) | 9 | S7 | `TotalCandidates`, `NextOffset`; null on the last page |
| `ToolCallEchoFilterTests`, `WirePathRelativizeFilterTests` offload cases | 10 | relay without `listSummary` | payload `summary` asserted |
| `RunTestTests` failing and clean runs (existing) | 11 | S9 | `FailuresByTestClass.TotalCount` on failure; null when clean |
| `HasMoreDataWireTests.FalseIsOmitted_TrueIsWritten` (new) | 12 | D19 | key absent when false, present when true |
| `ReadFileTests` range case (existing) | 12 | S6 | `HasMoreData` false; `endLine` < `totalLines` |
| `TransportFieldSetterRatchetTests.SettersNeverExceedTheBaseline` (new) | 13 | S3, S6 | counts do not exceed the baseline |

Measurement: none beyond tests (S10).

## Out of scope

`statusMessage`, `warningDetails`, `findings` (plan 2); `IPagedResult`; `ComprehensiveHealthReport` paging members (a
payload fact under S6); wrapping other bare-list payloads; the `[ResultRecords]` markers item 74 mentions stay as they are
(whether any is now redundant was not analysed); see also the non-goals.

## Grounding (2026-12-08, explore-tier2 sonnet; nothing built or run; HEAD `ed0ff064`)

- In-scope envelope setters before S9: `Paging` 1 (WRNS:545), `NextOffset` 0, `hasMoreData` 9, `totalRecords` 25,
  `listSummary` 5. `GetLargeResult` (WRNS:1868, 1876, 1993-1999) is exempt except its `TotalRecords` (:1993).
- `TotalRecords` has 98 references in 24 files (28 production), `ListSummary` 12 in 6 (7 production).
- Readers the compiler does not catch: SEQM:36-40, the offload filter :187-202 and :270, `IsEmptyListAllResult`,
  `AddZeroHitEvidence`, `scripts/New-WireResultGoldens.ps1`.
- `scripts/Measure-CompilationWarmup.ps1` reads `successData.workspaceVersion`.
- Schema budgets (measured 2026-12-07): total 50259 of 51000, Search 2486 of 2550.
- Nothing reads `hasMoreData` in AgentLoop, the loop latch, telemetry, hooks or PlanStepRunner.
- Readiness (independent sonnet review, 2026-12-08). Round 1: six build/test breaks, corrected; two owner questions
  (Q20, Q21). Round 2: two blocking and three smaller items, corrected and not re-reviewed (the reviewer judged a third
  full round unnecessary).

## Risks and open decisions

No open decisions.

- Step 3 changes paging for outlines with several mid-sized types; no eval covers it (S10).
- "`summary` on every page" holds for paged results. The offload backstop's stub, if it ever stores a text search, has no
  `summary`, and its `itemCount` also counts the `summary.byFile` rows (`LargeResultHelper.cs:112`).
- Deferred to plan 2 (S4): Q8 (where caveats and advice go), Q9 (restating `statusMessage` text), Q10 (hint path
  relativizing and the offload pointer), Q11 (engine `Warnings` lists), Q12 (homes for non-write findings), Q15
  (CreateFile appears to send one findings list twice, WFES:2671-2676).
