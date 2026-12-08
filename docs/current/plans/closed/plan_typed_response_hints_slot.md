# Plan: typed `hints` slot on the tool response and a typed `callSites` list on RenameSymbol

**Status:** IMPLEMENTED 2026-11-30. 39272e0d, c29d4eef, 4e253e74, ef2d69f0, 4ea04be2, c1b41d38; Step 7 live check HINTS-SHOWN (server at 4ea04be2, scratch solution: real rename showed relative `callSites` and `hints[0].kind` DoNotRepeat, dry run showed neither, undone).

## Problem

`RenameSymbol` returns its rewritten call sites as one flattened string, `callSitesNote`, with the instruction
"These lines already use the new name; do not repeat the rename on them (other changes to them are fine)." glued on
as its last line (`RefactoringSignatureService.cs:277-283`, emitted at line 321).

- The rows are text: `DescribeRewrittenLines` (`RenameLifter.cs:441`) joins `"  File.cs:12  trimmed line"` strings, so
  the file is a bare name (same-named files in different projects are indistinguishable), the line number is
  embedded in prose, and the overflow is a `+N more` text row.
- The advice is welded to the data: a consumer cannot read the rows without the instruction, or drop either.
- There is no response slot for hints. `SentinelCallToolResult.GuidanceHint` (`SentinelCallToolResult.cs:361`) is
  `[JsonIgnore]` telemetry (tool names only, no text, no production producer; line 362 at HEAD 4646d749); the model never sees it. Every tool
  concatenates advice into a `Note`/`statusMessage`/`summaryNote` string instead (`RenameSymbol` alone has four
  `*Note` fields; `CoreRefactoringService` writes `summaryNote` at lines 351, 364 (assignment), 707, 711 (appends); `GitHintText.Apply`
  prefixes and suffixes `Note`).

Evidence base: an exploration pass on 2026-11-30 (envelope serialization, trimming, guidance telemetry, rename path,
callers, tests); facts below cite it.

## Decision

1. Add a serialized top-level `hints` array to the response envelope: `IReadOnlyList<ResponseHint>? Hints` on
   `SentinelCallToolResult<TSuccess,TError>`, null when empty (the serializer omits nulls). `ResponseHint` is
   `{ kind, text }`; `kind` is an enum `ResponseHintKind { NextCall, DoNotRepeat, Caveat }` (wire: its name as a
   string). A tool sets `Hints` explicitly on the result it returns; no ambient collector.
2. `RenameSymbol` replaces `callSitesNote` with a typed `callSites` list and moves the instruction into one
   `DoNotRepeat` hint. `callSitesNote` is dropped outright (owner decision; two tests read it, updated in Step 4).
3. Typed shape: `callSites` is a list of `RewrittenFileSites { file, lines: [{ line, text }], moreCount }`, `file` a
   solution-relative path (the post-move path for a file this rename moved), at most 5 lines per file (the existing
   `DescribeRewrittenLines` default), `moreCount` the overflow. No overall cap: size stays the pager's job (today's
   text carries the same rows).
4. Migration-first for everything else: the other `*Note` fields and the rename lift's text rows stay as they are, each
   marked `// TODO migrate to Hints`, and the remainder is tracked in `docs/current/TODO.md`. `GuidanceHint` is left
   alone (no production producer; removal is a follow-up already in `TODO.md:19`, see Out of scope).
5. Step 5 carries `Hints` out of the lift by replacing the 5-element tuple returned by `TryLiftRenameAsync` with a named
   private record in `WorkspaceFileEditService.cs` (plan-design Q1 = B, 2026-11-30; fixes checklist item 1 rather than
   excepting it). Placement: `ApplyEditTailAsync` is the only consumer, so the carrier stays in that file.
6. Placement of `ResponseHint` in `Common` (checklist item 4): the envelope type lives in `Common`, a hint is part of the
   envelope, and every `Tools.*` project needs it; it holds no logic (leaf record + enum).
7. `ResponseHintKind` keeps all three values `NextCall`, `DoNotRepeat`, `Caveat` (plan-design Q2 = A, 2026-11-30):
   only `DoNotRepeat` is used by this plan; the other two are the first users of the Step 6 migration list. Simplest
   alternative considered (checklist item 7): keep `callSitesNote` and only type the rows; rejected because the advice
   stays welded to the data, which is the defect.
8. Readiness (plan-design): independent review clean at b4685d39 (2026-11-30). The reviewer's 9 findings and 6
   follow-ups (A-F) are fixed; run mode Batched (plan-design Q3 = A); Step 5 tuple replaced by a named record (Q1 = B).

Facts this rests on (verified 2026-11-30 by investigation, not from memory):
- The envelope is a plain record serialized by System.Text.Json (`ToolResultMarshaller.Passthrough`,
  `ToolResultMarshaller.cs:622`, internal, takes `object?`; `Tests` sees it via `InternalsVisibleTo`); a new property is
  one declaration. Wire options are `SentinelToolFactory.WireSerializerOptions` (camelCase names, nulls omitted); enums
  with no attribute serialize as PascalCase strings (live `findings[].severity` reads `"Info"`), so `hints[0].kind` reads
  `"DoNotRepeat"`. Every `with` copy of the envelope keeps `Hints`; the hand-rebuilds of the envelope
  (`RefactoringToolHelpers.cs:112-117`, `SymbolNavigationService.cs:230`, `WholeFileWriteService.cs:189`,
  `MoveFileCopyAndObsolete.cs:98`) are not on the RenameSymbol or ReplaceSnippet path. No marshaller, pager or filter strips unknown
  top-level keys on the marshaller path; `ResultPager.EnumerateBulk` walks only `successData`/`errorData`,
  `SequencePager` only `successData`; `SequenceMessages.StripToolPaging` touches only `hasMoreData`, `nextOffset` and a
  `statusMessage` containing `\w+\(reason:`.
- The only backstop that drops it is `LargeResultOffloadFilter` -> `OffloadPointerResult`
  (`Server.Advanced/LargeResultOffloadFilter.cs:58`, `Common/OffloadPointerResult.cs:9`), which keeps `statusMessage`,
  `listSummary`, `errorData`, `isError` only; it applies to text the marshaller did not cut (exception bodies, string
  returns). Accepted, see Risks.
- There is no `outputSchema` (`SentinelToolFactory.cs:226-232`; `tools/list` carries nothing about the envelope), so the
  new field needs a server restart, not a `/mcp` reconnect (see Step 7).
- `WirePathRewriter` skips the key `text` (`WirePathRewriter.cs:21-35`, `VerbatimKeys`): hint text is not
  path-relativized, so hints must not embed absolute paths. The RenameSymbol hint carries none.

## Execution rules

Run mode: Batched - one `orchestrator` for Steps 1-5 (seven steps, two parallel pairs; no model under test), which
dispatches `implementer`/`test-writer` per the Lane column and runs the single `Build`/`RunTest` itself; Step 6 (docs)
runs in the main session and Step 7 is out-of-run (plan-design Q3 = A, 2026-11-30).

Baseline: the `Impl` -> `Services` rename is committed (4646d749) and none of the plan's files are dirty (reviewed
2026-11-30). Pin the baseline to the HEAD at run start (record the hash in the tracker). Before Steps 1, 3 and 5, run
`Git(status)` and `ListAgents`; if a peer holds a file in the plan, ask `COMMIT <files>` (peer-coordination skill).
`plan_shared_tool_execution_pipeline.md` (DRAFT) Step 14f also touches `WorkspaceFileEditService.cs`; it is not
in progress, so no ordering is needed, but re-check before Step 5.

Gates: `Build` 0 errors after every slice (no CS#### left). Test baseline is 0 failures; the orchestrator runs the named
tests. One `Build`/`RunTest` at a time, including in a pair (the lanes edit, the orchestrator builds once).

Sizing (tiers from `.claude/implementer-tiers.json`: depth tier 1 = 3 files / 15 edits; sweep tier 0 = 1 op / 8 files):

| Step | Files | Edits | Call sites | Projects | Within limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 Envelope slot | 2 (1 new) | 3 | 0 | Common | yes | implementer |
| 2 Typed call-site rows | 2 (1 new) | 3 | 0 | Engines.Basic | yes | implementer |
| 3 RenameSymbol wiring | 1 | 7 | 1 | Tools.Basic | yes | implementer |
| 4 Tests | 3 (1 new) | about 12 | 2 existing tests | 3 test projects | yes (test-writer; split 4a existing two tests / 4b new class if over the tier) | test-writer |
| 5 Rename lift hint | 2 | about 11 | 2 tuple sites + 1 test | Tools.Basic + Tests | yes (plumbing traced; file is 2747 lines) | implementer |
| 6 Close-out docs | 3 non-C# | 3 | 0 | docs | n/a | main session |
| 7 Live check | 0 | 0 | 0 | - | out-of-run | main session |

Pairs: Steps 1 and 2 touch disjoint files in different projects and neither uses the other's new types (Step 2 does not
use `ResponseHint`), so run them as a pair. Step 4 pairs with Step 5.

Text-neutral first: Steps 1 and 2 add members with no callers (output unchanged). Behaviour-changing: Steps 3 and 5.

No contract skeleton (no stubs): each new type is a leaf record or enum and each new method is implemented in its own
slice, so no co-dependent edits exist.

## Steps

### Step 1 - Envelope `hints` slot (Common)
- Done: 39272e0d
- Files: `RoslynSentinel.Common/ResponseHint.cs` (new: `ResponseHintKind`, `ResponseHint`),
  `RoslynSentinel.Common/SentinelCallToolResult.cs`.
- Depends on: none (check `Git(status)` and `ListAgents` first, see Execution rules).
- Effect: text-neutral. A result with no hints serializes exactly as today; nothing sets `Hints` yet.
- Change:
  - `public enum ResponseHintKind { NextCall, DoNotRepeat, Caveat }` and
    `public sealed record ResponseHint(ResponseHintKind Kind, string Text);` in `ResponseHint.cs`, namespace
    `RoslynSentinel.Common`. No converter attribute: `FindingSeverity` (`Common/Finding.cs:5`) has none and the wire
    already emits it as a PascalCase string, so `Kind` reads `"DoNotRepeat"` (verified 2026-11-30 from the live
    `findings[].severity` value). Placement in `Common` per Decision 6.
  - On `SentinelCallToolResult<TSuccess,TError>` add `public IReadOnlyList<ResponseHint>? Hints { get; init; }` with an
    XML doc ("Typed advice for the caller, kept apart from SuccessData; null when none; serialized inline, never paged
    or stored; text must not embed absolute paths (WirePathRewriter leaves the `text` key verbatim)"), declared directly
    after `Findings` so it serializes next to it. Not `[JsonIgnore]`.
  - NEW-DTO: ResponseHint (Item, Common.Envelope)
    Evaluated: Finding - severity-ranked diagnostic, no kind that says "do not repeat"; GuidanceHint - never serialized,
    tool names only; ToolHint (`ItemFailure.cs:29`) - per-item failure route with prefilled args; WriteAdvice
    (`WriteToolAdviceHelper.cs:59`) - server-side route plus tool names, not a wire item
    Wire impact: new tool output field(s)
- Done when: `Build` 0 errors; `ToolResultMarshallerPassthroughTests` and `SentinelToolFactoryParityTests` (both in
  `RoslynSentinel.Tests.Server`) still pass (byte parity with the SDK unchanged for a result with null `Hints`).
- Defaults: a tie goes to the lower-risk option (null-when-empty, no helper methods); do not add a builder, a
  collector or `ToolCallHint` coupling (a Common type that uses `ToolCallHint` would touch
  `docs/known-services-namespace-users.txt`); unspecified behaviour is a RESCOPE.
- Effort: S.

### Step 2 - Typed rewritten call-site rows (Engines.Basic)
- Done: c29d4eef
- Files: `RoslynSentinel.Engines.Basic/RewrittenFileSites.cs` (new), `RoslynSentinel.Engines.Basic/RenameLifter.cs`.
- Depends on: none (pairs with Step 1).
- Effect: text-neutral. The output of the existing text members (`DescribeRewrittenLines` both overloads,
  `RewrittenLinesAsync`, `RewrittenLinesOf`, `AlreadyUpdatedSentence`) is byte-identical; the rename lift still uses
  them. Their bodies may change only to call the shared selection helper below.
- Change:
  - `RewrittenFileSites.cs`: `public sealed record RewrittenLine(int Line, string Text);` and
    `public sealed record RewrittenFileSites(string File, IReadOnlyList<RewrittenLine> Lines, int MoreCount);`
  - `RenameLifter`: add `public static Task<IReadOnlyList<RewrittenFileSites>> RewrittenCallSitesAsync(Solution baseline,
    IReadOnlyDictionary<FilePathWrapper, string> changes, CancellationToken cancellationToken,
    IReadOnlyDictionary<FilePathWrapper, FilePathWrapper>? movedTo = null, string? solutionRoot = null, int maxPerFile = 5)`.
    Same inputs and the same line selection and trimming as `RewrittenLinesAsync` (`RenameLifter.cs:474`; read it and
    `RewrittenLinesOf`, `RenameLifter.cs:348`, first). The line selection is split across them: the loop at
    `RenameLifter.cs:354-363` in `RewrittenLinesOf`, and an inline equal-line-count branch in `RewrittenLinesAsync`
    (`:488-500`). Two private helpers, both returning `List<RewrittenLine>` (a named type, not a tuple):
    (1) `RewrittenLinesCore(SourceText newText, IReadOnlyList<TextChange> orderedChanges)` holds the
    `RewrittenLinesOf` loop (`:354-363`); `RewrittenLinesOf(fileName, newText, orderedChanges)` becomes core plus
    `"{fileName}:{Line}  {Text}"` formatting, so `PlanAsync:220` (its other caller, no old text) is unaffected;
    (2) `RewrittenRows(string before, string newContent)` holds the equal-line-count branch and the else branch (which
    calls helper 1). `RewrittenLinesAsync` then calls helper 2 and formats with the file name, and the new method calls
    helper 2 too. Old output stays byte-identical.
    `RewrittenLinesAsync` keys its dictionary by bare file name (case-insensitive, `:478,509`) so same-named files
    overwrite each other: the new method keys by full path instead, and yields groups in the iteration order of
    `changes` (first-seen order of distinct paths). `File` is `EditEffectNames.DisplayPath(path, solutionRoot)`
    (`Common/EditEffectNames.cs:76`; relative when under the root, absolute otherwise or when `solutionRoot` is null)
    with `\` replaced by `/` (wire paths use forward slashes; comment it), using the post-move path when `movedTo`
    has the file; `Line` is the 1-based line; `Text` is the trimmed rewritten line without the `File.cs:12  `
    prefix; at most `maxPerFile` lines per file, the rest counted in `MoreCount`; a file with no rewritten line
    yields no group.
  - NEW-DTO: RewrittenLine (Item, Engines.Basic) and RewrittenFileSites (Item, Engines.Basic; both flat in the
    `RoslynSentinel.Engines.Basic` namespace beside `RenameLifter` and `RewrittenCallSite`)
    Evaluated: the `(int Line, string OldText, string NewText)` tuple of `RewrittenLinePairsAsync`
    (`RenameLifter.cs:523`) - a tuple across a boundary (dto-conventions 1a), keyed by file with old text we do not
    want on the wire; `RewrittenCallSite(FilePath, Line, OldText, NewText)` (`Engines.Basic/RewrittenCallSite.cs:7`,
    emitted by MoveMember as `Finding` text) - carries old text and one row per site, not grouped by file;
    `Dictionary<string, IReadOnlyList<string>>` of `RewrittenLinesAsync` - pre-flattened strings,
    the defect being fixed; `SymbolChange`/`RenameLiftResult` - lift plan, not wire rows; `Finding` - no line or file
    Wire impact: new tool output field(s)
- Done when: `Build` 0 errors; `Search(mode: text, query: "AlreadyUpdatedSentence|DescribeRewrittenLines")` call sites
  and `RenameLifter.cs:441` (`DescribeRewrittenLines`) / `:465` (`AlreadyUpdatedSentence`) unchanged; the existing
  tests that read the text rows (`MassiveRefactoringTests` rename success, `ReplaceSnippetRenameLiftTests`
  `FlagOn_LiftSummary_*`) still pass, run by the dispatcher after this step because the old members' bodies are
  touched (no test references `RenameLifter` directly; verified 2026-11-30 by text search over the test projects:
  these two cover `RewrittenLinesAsync` via RenameSymbol and `RewrittenLinesOf` via the lift's `PlanAsync`).
- Defaults: lower-risk option on a tie (minimal extraction: the two helpers above, no other change to the old
  members); `Text` carries the
  same trimming/truncation the text rows carry today; the file key is by distinct path; unspecified behaviour is a
  RESCOPE.
- Effort: S.

### Step 3 - RenameSymbol returns `callSites` and a DoNotRepeat hint
- Done: 4e253e74
- Files: `RoslynSentinel.Tools.Basic/RefactoringSignatureService.cs`.
- Depends on: Steps 1 and 2.
- Effect: behaviour-changing. `successData.callSitesNote` is gone; `successData.callSites` (typed list) and top-level
  `hints: [{kind: DoNotRepeat, text: <AlreadyUpdatedSentence>}]` appear on a real (non-dry-run) rename that rewrote at
  least one line (the declaring line counts, so a real rename almost always has them); both are absent otherwise,
  notably on a dry run (unchanged: nothing was rewritten).
- Change (in `RenameSymbol`, `RefactoringSignatureService.cs:277-322`):
  - Replace the `rewrittenLines`/`callSitesNote` computation with
    `IReadOnlyList<RewrittenFileSites>? callSites = null;` assigned from
    `await RenameLifter.RewrittenCallSitesAsync(committedForMoves, result.PendingChanges, cancellationToken,
    fileMoves.ToDictionary(m => m.From, m => m.To), solutionRoot)`; null when the list is empty. Keep the
    `RewrittenLineMemory` forget/remember block exactly as is (including its `// TODO` about pre-move keys).
  - In the anonymous `SuccessData` replace `callSitesNote` with `callSites`; keep every other field.
  - On the returned `SentinelCallToolResult<object>` set
    `Hints = callSites is null ? null : [new ResponseHint(ResponseHintKind.DoNotRepeat, RenameLifter.AlreadyUpdatedSentence)]`.
  - Add `// TODO migrate to Hints (typed hints slot)` on each of the three remaining note writers in this method:
    `docCommentIdNote`, `fileRenameNote`, `residualNote`/`residualMentionsNote`. Add
    `// TODO SuccessData is an anonymous object; give it a named result type (dto-conventions 1a)` on the
    `SuccessData = new` line.
- Done when: `Build` 0 errors; `Search(mode: text, query: "callSitesNote", includeTests: true)` over `*.cs` finds only
  the two tests Step 4 updates (`MassiveRefactoringTests.cs:166-186`, `RenameSymbolRenamesFileTests.cs:303`; verified
  2026-11-30: 7 hits in these 3 files, none elsewhere in `.cs`).
- Defaults: the hint text is `RenameLifter.AlreadyUpdatedSentence` verbatim (no rewording; the lift path still shares
  it); lower-risk option on a tie; no other field changes; unspecified behaviour is a RESCOPE.
- Effort: S.

### Step 4 - Tests
- Done: ef2d69f0
- Files: `RoslynSentinel.Tests.Advanced/MassiveRefactoringTests.cs`,
  `RoslynSentinel.Tests.Tools.Basic/RenameSymbolRenamesFileTests.cs`, a new test file for the slot in
  `RoslynSentinel.Tests` (name it `ResponseHintsWireShapeTests.cs`).
- Depends on: Step 3 (the wire shape); pairs with Step 5.
- Effect: text-neutral (tests only).
- Change:
  - `MassiveRefactoringTests.RenameSymbol_Success_QuotesTheRewrittenCallSitesAndSaysNotToEditThemAgain`
    (`MassiveRefactoringTests.cs:166`, reads `callSitesNote` by reflection at 179-186): assert instead that
    `callSites` has the rewritten file with a line number and text, that the result's `Hints` holds exactly one
    `DoNotRepeat` hint whose text equals `RenameLifter.AlreadyUpdatedSentence`, and that no `callSitesNote` property
    exists.
  - `RenameSymbolRenamesFileTests.RenameSymbol_FileMoved_CallSitesNoteNamesThePostMoveFileAsync` (`:303`; rename it to
    `RenameSymbol_FileMoved_CallSitesNameThePostMoveFileAsync`): assert the group's `file` ends with the post-move
    file name and does not name the pre-move one. The Harness uses `SetTestSolution`, which leaves the solution path
    null, so `GetSolutionRoot()` is null (`PersistentWorkspaceManager.cs:2003-2006`) and `file` is absolute there;
    do not assert a relative path in this Harness (relative output is covered by the new test below). Its `Json()`
    helper (`:126`) serializes only `SuccessData`: read `callSites` through it, but read `Hints` from the result
    object.
  - New `ResponseHintsWireShapeTests` (fixture-level methods; in `RoslynSentinel.Tests`):
    (a) `Serialize_WithHints_EmitsKindAndText` and `Serialize_WithoutHints_OmitsHintsKey`: a result with `Hints`
    serializes with `hints[0].kind` (`"DoNotRepeat"`) and `hints[0].text` and a result with null `Hints` has no `hints`
    key; serialize with
    `ToolResultMarshaller.Passthrough(result, SentinelToolFactory.WireSerializerOptions)` (internal; `Tests` has
    `InternalsVisibleTo`); (b) a dry-run RenameSymbol carries no `callSites` and no `hints`; build it with
    `TestTools.RefactoringSignatureService(...)` (`Tests.Support.Basic/TestTools.cs:94`) over `InMemoryWorkspace`
    (`RoslynSentinel.Tests/Fakes`), the pattern at `EditEffectEmitterTests.cs:67-78`; the `Harness` nested in
    `RenameSymbolRenamesFileTests` is not reachable from `Tests`; method
    `RenameSymbol_DryRun_HasNoCallSitesAndNoHints`; (c) `RenameSymbol_SevenUsesInOneFile_CallSitesCapAtFive`: a real rename
    through the same fixture as (b), of a method with 7 uses on separate lines in one file, asserts the file's group
    has 5 `lines` and `moreCount` 3 (the declaration line plus 7 use lines = 8 rewritten lines; if the fixture
    differs, assert `lines.Count == 5` and `moreCount == rewrittenLineCount - 5`); (d)
    `RenameSymbol_Real_EmitsCallSitesAndOneDoNotRepeatHint`: a real rename through the same fixture asserts
    `SuccessData` has `callSites`, `Hints` holds exactly one hint of kind `DoNotRepeat` whose text equals
    `RenameLifter.AlreadyUpdatedSentence`; (e)
    `RenameSymbol_Real_UnderSolutionRoot_CallSitesAreRelativeForwardSlash`: same fixture with
    `workspace.Manager.SolutionPath` set (the fake exposes a settable `SolutionPath`, `FakeWorkspaceManager.cs:139,
    324-327`) to a `.sln` path under `InMemoryWorkspace.PathOf(...)` (document paths there are rooted under a temp
    root, `InMemoryWorkspace.cs:11,39`), asserts `callSites[0].file` is relative and has no backslash. If the fixture
    cannot reach the manager that way, report `RESCOPE:` for (e) only; (a)-(d) stand.
  - Compare hint text against `RenameLifter.AlreadyUpdatedSentence`, never a literal (checklist item 11);
    `await` every `Assert.ThrowsAsync`/`CatchAsync` (NUnit 5).
- Done when: the dispatcher runs these classes green: `MassiveRefactoringTests`, `RenameSymbolRenamesFileTests`,
  `ResponseHintsWireShapeTests`, and `RenameSymbolMissingParameterListTests`, `RenameNamespaceTests` (still read other
  success-data properties); `Build` 0 errors. Outcome classes the test step reports: PASS (all green),
  EXPECTED-SHAPE-DRIFT (a test asserts a field this plan intentionally removed: fix the test), REGRESSION (any other
  red test: report as new).
- Defaults: update the two named tests in place rather than add parallel copies; new tests use the existing
  RenameSymbol test fixtures of the class they sit beside; unspecified behaviour is a RESCOPE.
- Effort: S.

### Step 5 - Rename lift: DoNotRepeat as a hint
- Done: 4ea04be2
- Files: `RoslynSentinel.Tools.Basic/WorkspaceFileEditService.cs` (`TryLiftRenameAsync` at line 1366 returning a
  5-element tuple, the sentence at 1397-1402; sole consumer `ApplyEditTailAsync` at 1621, final result built at 1686) and
  `RoslynSentinel.Tests/ReplaceSnippetRenameLiftTests.cs`.
- Depends on: Steps 1 and 3 (the slot and its test pattern); pairs with Step 4.
- Effect: behaviour-changing. The lift summary text (rows `Rewritten call sites:` ...) stays in the existing note; only
  the trailing `AlreadyUpdatedSentence` moves out of that string into a `DoNotRepeat` entry in the response's `hints`.
- Trace (done 2026-11-30): `ApplyEditTailAsync` is the only consumer of `TryLiftRenameAsync`; on success it keeps the
  note as `liftNote` and prepends it to the summary (`:1682`), then builds the result at `:1686`. `ReplaceSnippet`
  (`:1971`), `ReplaceRange` (`:2202`) and `ReplaceSnippetBatch` (`:2593`) return `ApplyEditTailAsync` unchanged, and
  `EditSnippetsTools.RewriteForEditSnippets` copies with `with` (keeps `Hints`). The sentence appears only in the
  success note (`:1402`), not in the error note.
- Placement (checklist item 4): `WorkspaceFileEditService.cs` is 2747 lines; the carrier is a small private record and
  one `Hints` assignment, both beside their only consumer. Extraction is the DRAFT `plan_shared_tool_execution_pipeline`
  Step 14f's concern; re-check it is not in progress before starting.
- Change:
  - Replace the 5-tuple return of `TryLiftRenameAsync` with a named private record (name it `RenameLiftOutcome`) holding
    the same five values plus `IReadOnlyList<ResponseHint>? Hints`; update the two tuple sites (the return statements and
    the consumer in `ApplyEditTailAsync`) to the record. Behaviour of the five existing values is unchanged.
  - Set `Hints` on the result built at `:1686` from the outcome's `Hints` (a `DoNotRepeat` hint with
    `RenameLifter.AlreadyUpdatedSentence` when the lift rewrote at least one line); drop
    `"\n" + RenameLifter.AlreadyUpdatedSentence` from the note.
  - Add `// TODO the lift's rewritten rows are still prose in Note; type them like RenameSymbol.callSites` at the
    `DescribeRewrittenLines` use (`WorkspaceFileEditService.cs:1389`).
  - Update `ReplaceSnippetRenameLiftTests.FlagOn_LiftSummary_QuotesTheRewrittenCallerLineAndSaysNotToEditItAgain`
    (`RoslynSentinel.Tests/ReplaceSnippetRenameLiftTests.cs:421`, assertions at 432 and 434): it still asserts
    `Rewritten call sites:` in the note; add the assertion that `Hints` holds the `DoNotRepeat` hint whose text equals
    `RenameLifter.AlreadyUpdatedSentence` and the note no longer contains it (replace the literal text assert at 434).
- Done when: `Build` 0 errors; `ReplaceSnippetRenameLiftTests` green (dispatcher runs).
- Defaults: STOP and report `RESCOPE:` (do not widen) if the change needs edits in more than 2 production files or
  changes a public tool result type other than by the one added property; lower-risk option on a tie.
- Effort: S.

### Step 6 - Close-out: tracking and reference doc
- Done: (this commit)
- Files: `docs/current/references/reference_tool_response_pipeline.md`, `docs/current/TODO.md`,
  `docs/current/INBOX.md`.
- Depends on: Steps 3-5.
- Effect: text-neutral (docs).
- Change:
  - Pipeline reference: add a short "hints slot" paragraph (what `hints` is, who sets it, that it is not paged or
    stored on the marshaller path, the `OffloadPointerResult` caveat, the `text` key / path-relativization caveat).
  - `TODO.md`: one entry to migrate the remaining hint-like notes to `Hints` in slices (`AppliedChangeSummary.Note` and
    `summaryNote` in `CoreRefactoringService`, `QualifyCrefsSummary.Note`, `TestCategoryAppliedSummary.Note`,
    `GitHintText` notes, `AdminTools` `note`, the `statusMessage` composers in `SymbolNavigationService.cs:66-72`,
    `SymbolRelationshipService.cs:144`, `WorkspaceFileEditService.cs:1045`, RenameSymbol's three notes); effort L.
  - `INBOX.md`: one line per deferred item (anonymous `SuccessData` on RenameSymbol; lift rewritten rows still prose),
    per the INBOX header format. `GuidanceHint` removal is already `TODO.md:19`; do not add an INBOX line, but append
    "or fold it into `Hints`" to that TODO line.
- Done when: the three files carry the entries; `pwsh scripts/Test-GuidanceHygiene.ps1` reports nothing new.
- Defaults: ASCII punctuation; unspecified behaviour is a RESCOPE.
- Effort: S.

### Step 7 - Live check (out-of-run)
- Done: HINTS-SHOWN 2026-11-30 (scratch fixture, no commit)
- Files: none.
- Depends on: Steps 1-5 committed.
- Effect: verification only.
- Change: restart this session's own server (no subagent mid-operation; the launcher builds committed HEAD) and confirm
  `lastLaunch.servedSha` in `McpServerStatus` equals the commit. No `/mcp` reconnect is needed for the envelope
  (there is no published envelope schema); reconnect only if a tool description or input schema was changed, and none
  is in this plan. Then copy the repo (or a small test solution) under the scratch root, load that copy's solution with `LoadSolution`
  (the session's loaded solution changes; reload the repo solution afterwards), rename a throwaway symbol that has at
  least one other use there, once with `dryRun: true` and once real, and undo the real one with `UndoChange`.
- Done when, reporting one outcome class: HINTS-SHOWN (real rename shows `callSites` with relative paths and
  `hints[0].kind` DoNotRepeat; dry run shows neither), STALE-SERVER (`servedSha` is not the commit: restart again) or
  SHAPE-DRIFT (a field name differs from this plan: report, do not patch around).
- Defaults: never rename in the working tree; use a scratch copy under the scratch root.
- Effort: S.

## Out of scope

- Migrating any other `*Note`/`summaryNote`/`statusMessage` advice to `Hints` (Step 6 records the list); typing the rename
  lift's rewritten rows; a typed named result for RenameSymbol's `SuccessData`.
- Removing or folding `GuidanceHint` (telemetry route with no production producer); `ToolCallHint` still records its
  telemetry at build time as before.
- Any `outputSchema` for the envelope; a tool-description or input-schema change.
- The `LargeResultOffloadFilter`/`OffloadPointerResult` backstop carrying hints.
- The recorded transcript `RoslynSentinel.Tests.ModelEval/ResumeTranscripts/stale-caller-edit-after-rename.json:1415` and
  the historical docs that quote `callSitesNote` (`proposal_semantic_edit_impact_diagnostics.md:227`,
  `eval_tenchain_reasoning_replay_2026_11_10.md:350`): they record what the old tool returned.

## Risks and open decisions

- **Peer sessions (Steps 1, 3, 5).** The rename is committed (4646d749) and the tree is clean for these files, but
  `ListAgents` was not run in the review. Each of those steps starts with `Git(status)` and `ListAgents`.
- **Top-level key stripping.** Verified by the readiness review (2026-11-30): `ToolResultMarshaller.cs:622-626`,
  `FitAndStoreAsync`, `ResultPager`, `SequencePager`, `WithPointerFirst`, `StripToolPaging` and `WirePathRewriter` keep
  an unknown top-level key; five filter bodies (Drift, LoopLatch, OrientationBreaker, Telemetry, ArgumentValidation)
  were not read but a text search found no JSON mutation in them. Step 7's live check covers a real rename; if `hints`
  is missing live, trace those filters before patching.
- **Wire name `text` is a verbatim key.** `WirePathRewriter` does not relativize it. Recommendation: keep `{kind, text}`
  as decided and keep absolute paths out of hint text (true for the RenameSymbol hint); revisit only if a later hint
  needs a path.
- **`OffloadPointerResult` drops `hints`.** Only on the backstop path (exception bodies, string returns, and any over-threshold text the marshaller left whole,
  e.g. `FitAndStoreAsync` returning the text when nothing was omitted; unlikely for RenameSymbol). Recommendation:
  accept now; extend `OffloadPointerResult` if a hint ever rides an error body.
- **Step 5 plumbing.** Traced 2026-11-30 (see Step 5); two production-side files. It keeps a RESCOPE exit; Steps 1-4
  and 6 stand without it.
- **Hint placement.** `hints` is declared after `findings`, i.e. above the paging fields; `largeResult` stays first
  (`WithPointerFirst`). Not measured against any consumer; if a client reads positionally, move the declaration.
- **Size.** `callSites` carries one row per rewritten line (up to 5 per file), the same rows the prose carries today (not measured
  for a large rename). If it needs a
  cap, add one in `RewrittenCallSitesAsync` (a count of files plus `moreFiles`); not needed now.

## Moved from TODO.md (2026-12-08)

- [OPEN] Migrate hint-like notes to `Hints` (2026-11-30) - move advice from `*Note`/`statusMessage` strings into the typed `hints` slot in slices: `AppliedChangeSummary.Note` and `summaryNote` in `CoreRefactoringService`, `QualifyCrefsSummary.Note`, `TestCategoryAppliedSummary.Note`, `AdminTools` `note`, the `statusMessage` composers in `SymbolNavigationService.cs:66-72`, `SymbolRelationshipService.cs:144`, `WorkspaceFileEditService.cs:1045`, RenameSymbol's three notes (`docCommentIdNote`, `fileRenameNote`, `residualNote`), the rename-lift call-site rows in ReplaceSnippet `Note` (WorkspaceFileEditService.cs:1387); effort L - [done plan](../../plans/closed/plan_typed_response_hints_slot.md)
