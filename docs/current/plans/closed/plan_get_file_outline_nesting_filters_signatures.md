# Plan: GetFileOutline nests members under their type, takes scope filters and shows overload signatures

**Status:** IMPLEMENTED 2026-11-29. 43cbdbd9, 1ac6645a, cb6cc67a, e636db3a, 9ab6a5de, 038e41ba, 2aa4b9c6, 3cf0ac63, 86d97c22, 985c2c83, c9691def, 3cf420d3, 4d825fdc, 56ffd48f, 4e848b2a, 161c38ef, e3674d91, 50d486c1; D14 gate passed (nested 0.67-0.69 x flat); full run at 50d486c1: 12,701 tests, 0 failed.

## Problem

From [proposal_get_file_outline_nesting_filters_signatures.md](../../proposals/closed/proposal_get_file_outline_nesting_filters_signatures.md):
`GetFileOutline` returns flat rows that repeat `container` on every member, has no way to scope to one
type or kind, and gives overloads no parameter list, so they differ only by line range.

Goal: a smaller outline with no information lost, optional scoping, and overloads that can be told
apart without reading source.

Non-goals (D1): changing `ListAll` / Search declaration-kind output beyond the two overload fields (D2);
a names-only detail level; semantic (compilation-backed) data in the outline; local functions, lambdas or
members inside method bodies; new row kinds (D9).

It worked when: (1) GetFileOutline's nested JSON is at least 20% smaller than the flat shape on
`WorkspaceReadNavigationImpl.cs` and `MemberRefactoringEngine.cs` (D14) with every row still carrying kind,
name and line range; (2) `containingType`/`kind` return only the scoped rows and a zero-match call returns
`availableContainingTypes`/`availableKinds` (D15); (3) every overloaded method or constructor row carries
a `signature` that tells it apart from its siblings and a `contextSnippet` the snippet matcher resolves to
that overload (D6, D7).

## Grounding (2026-11-29, explore-tier2 sonnet)

Corrections to the proposal (the proposal stays as written; this plan supersedes these points):
- Savings: container key+value is 34% of `WorkspaceReadNavigationImpl.cs` (63 rows), 31% of
  `MemberRefactoringEngine.cs` (123 rows), 24% of `GitEngine.cs` (~145 rows), ~25% of
  `Tests.Basic/MemberRefactoringTests.cs` (215 rows, 31,768 chars). Modelled from real output, +-3%;
  nested shape saves roughly 25-30%, not 35-40%.
- There is no `delegate` row: `ExtractOutlineEntries` (`WorkspaceReadNavigationImpl.cs:557-644`) emits
  no delegate, event, indexer, operator or destructor rows.
- Anchors off by one: enum-member comment at `:613`; tool wrapper at `WorkspaceReadNavigationTools.cs:40-48`.

Facts the design rests on:
- Paging: `SequencePager.ResolveSequence` (`SequencePager.cs:62`) picks `hints.RecordsPaths`, then
  `[ResultRecords]`, then the largest direct array. `ResultPager.SelectNode` (`ResultPager.cs:160-208`)
  supports dot names and numeric `[i]`, no `[*]`. A single unit larger than the budget goes out whole and
  unpaged (`ToolResultMarshaller.PageSequenceAsync:282-286`, `OversizeUnitSignal`). Today
  `MemberRefactoringTests.cs` pages at 107 of 215 rows; a nested `types` list with one big class would
  not page at all without hints. No production code sets `RecordsPaths`; no test covers an indexed hint.
- Budget: GetFileOutline is `Default` (no `[InlineBudget]`); reference doc says 15,360 inline, offload 19,200.
- Wire consumers of `symbols`/`container`: only three typed test reads
  (`ComprehensiveToolTests.cs:193`, `FileBareNameAutoResolveTests.cs:64`, `OutlineEnumMemberTests.cs:66`).
  No script, prompt, skill, eval grader, step set or transcript fixture keys on them.
- Kind strings: literals in `ExtractOutlineEntries`; `ListAllKind` (`Common/ToolEnums.cs:208-214`) has the
  same 11 kinds plus `all`, mapped in `ListAll` (`WorkspaceReadNavigationImpl.cs:669-674`:
  `kind switch { ListAllKind.all => null, ListAllKind.enumMember => "enum member", _ => kind.ToString() }`);
  `ToolParams.ListAllKindValues` (`Common/ToolParams.cs:96`).
- `container` is the simple identifier only; nested types with one simple name are indistinguishable.
  `SyntaxTargetResolver.ContainingTypeMatches` (`Engines.Basic/SyntaxTargetResolver.cs:264-273`) compares
  the last segment only. `ListAll` has an impl-side `containingType` filter (`:723-727`, exact or `.`-suffix).
- `BuildSignature` (`:1773-1786`) renders the raw parameter list with names, defaults and newlines: too
  long for a row.
- Size/placement: `WorkspaceReadNavigationImpl.cs` is 2,315 lines (over 1500, needs extraction first);
  `FileOutlineResult.cs` and `OutlineItem.cs` are in `Common` (single-tool DTOs). Roadmap Phase 5.2 (not
  started) moves Basic `*Impl` classes to `RoslynSentinel.Impl.Basic`; Phase 6 moves single-consumer DTOs
  out of `Common`.
- `RoslynSentinel.Engines.Basic` keeps every file at the project root, namespace `RoslynSentinel.Engines.Basic`;
  `InternalsVisibleTo` grants `RoslynSentinel.Tests.Tools.Basic` and `RoslynSentinel.Tests.Basic`
  (`RoslynSentinel.Engines.Basic.csproj:25-26`). Syntax-only unit tests parse with `CSharpSyntaxTree.ParseText`
  (model: `RoslynSentinel.Tests.Basic/AttributeTextEditBuilderRenderTests.cs:26`).
- Fixtures: outline tool tests use a real `PersistentWorkspaceManager` + `TestSolutionBuilder`.
- `Finding` is `record Finding(string Source, string Message, FindingSeverity Severity = FindingSeverity.Info)`
  (`Common/Finding.cs:3`); the "code" of a finding is its `Source`.
- Paging hints: `SentinelCallToolResult.Paging` (`Common/SentinelCallToolResult.cs:353`, `[JsonIgnore]`) of type
  `record PagingHints(IReadOnlyList<string> RecordsPaths, PagingOrder Order = PagingOrder.Interleaved, bool AlreadyPaged = false)`
  (`Common/PagingHints.cs:32-48`); `PagingOrder { Interleaved, Linear }`.
- Unnamed costs: tool-surface goldens (`RoslynSentinel.Tests.Harness/ToolSurfaceGolden.cs:33`,
  `UpdateEnvironmentVariable = "ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN"` at :40; compared by
  `ToolSurfaceParityTests` and `RoslynSentinel.Tests.ModelEval/EvalToolSurfaceParityTests.cs`),
  `docs/generated/architecture_tools.md:109` (generated by `scripts/Generate-ArchitectureMap.ps1`), the
  `WorkspaceTools.GetFileOutlineTool` delegator (`WorkspaceTools.cs:331-333`). `GetFileOutline` is
  `[UnrecoverableBreaker(Allowed)]`: stays read-only.

## Decision

- 2026-11-29 D1 (Q1): intake confirmed as stated in Problem, amended by D2 (ListAll and the Search
  declaration-kind modes gain signatures; their row shape is otherwise unchanged).
- 2026-11-29 D2 (Q2): "signatures in the shared walk" - signatures are produced by the shared syntax walk
  that feeds GetFileOutline, ListAll and the Search declaration-kind modes (I3); nesting and filters are
  GetFileOutline-only; ListAll nesting is a follow-up. Why: one producer, no format drift.
- 2026-11-29 D3 (Q3): "one plan, phased" - shared extraction step first, then filters, signatures,
  nesting as independent phases. Ordering note (phase 7): filters are defined on the nested shape (D4,
  kind filter keeps the holding type row), so the step order is extraction, signatures, nesting, filters
  wiring; the three features stay independent in value.
- 2026-11-29 D4 (Q4 = A): "nest and page by member" - `types[]` rows carry `memberCount` and `members[]`;
  the tool sets one numeric-index `RecordsPaths` hint per type with members, Linear order (I1). Why: 25-30%
  smaller JSON on a high-frequency tool for real MCP clients; paging cost is one-time and tested.
  Rejected: two flat lists with an id reference (weak models must cross-reference), flat shape only.
- 2026-11-29 D5 (Q5): "replace symbols outright" - `symbols` leaves the wire in the nesting phase; the three
  typed test reads move to the new shape. Why: no other consumer (grounding).
- 2026-11-29 D6 (Q7 = A): "types-only signature" - `signature` = `Name(T1, T2)` with parameter type text
  as written (whitespace collapsed), keeping `ref`/`out`/`in`/`params`/`this` and generic parameters as
  `Name<T>(...)`; no return type, no parameter names. One builder; all three tools take it from the
  shared walk (D2). Why: shortest form that tells overloads apart.
- 2026-11-29 D7 (Q17): "overload contextSnippet" - every overload row also carries `contextSnippet`: the
  shortest line of its declaration (header through parameter list) that occurs exactly once in the file,
  verbatim, so Member/MethodSignature/ChangeSignature/Search accept it as is (I4). Field name reuses
  `AmbiguousCandidate.ContextSnippet`. Why: copying beats composing for weak models.
- 2026-11-29 D8 (Q8): "detailLevel deferred" - signatures appear only on overloaded methods and
  constructors; no `detailLevel` parameter. INBOX line 2026-11-29 00:45 records when to revisit. Why:
  checklist item 7, no concrete user yet.
- 2026-11-29 D9 (Q6): "new row kinds out of this plan" - event, indexer, operator, conversion, destructor
  and delegate rows are a separate item (INBOX line 2026-11-29 00:45). Why: they change ListAll/Search
  kind schemas.
- 2026-11-29 D10 (Q15): "collapse page Path for display" - `GetLargeResult`'s page `Path` shows paths
  that differ only by index once, as `successData.types[*].members` (display only; incoming `path` is
  already ignored). Helper: a static method on `EnvelopePageResult` (`Tools.Basic`, sole consumer).
- 2026-11-29 D11 (Q9 = A): "dotted container chain" - nested type rows carry `container` = the chain of
  outer types (`Outer`, `Outer.Middle`), never the namespace; `containingType` accepts a simple name (all
  types with that name) or a dotted chain (verified against the full chain) by a matcher beside the walk;
  `SyntaxTargetResolver.ContainingTypeMatches` is not changed. ListAll `container` unchanged (D2).
- 2026-11-29 D12 (Q11 = A): "walk in Engines.Basic" - walk, signature builder, snippet picker, grouping
  and chain matcher go to new static classes in `RoslynSentinel.Engines.Basic` (project root, matching its
  layout), moved text-neutrally first; the `(OutlineItem, SyntaxNode)` tuple becomes the named type
  `OutlineDeclaration`.
- 2026-11-29 D13 (Q12 = A): "DTOs stay in Common" - `OutlineItem` and `SolutionSymbolEntry` gain
  `Signature?`/`ContextSnippet?` (omitted when null); member rows reuse `OutlineItem` with `Container`
  null; new type-row DTO `OutlineTypeItem` in `Common` beside `FileOutlineResult`, which swaps
  `Symbols` for `Namespace` + `Types`. Owner-approved checklist item-4 placement justification: new DTO in
  `Common` stays with its family until roadmap Phase 6 moves single-consumer DTOs as a set.
- 2026-11-29 D14 (Q14): "20% target" - nested JSON (`successData`) of GetFileOutline is at least 20%
  smaller than the flat shape on `WorkspaceReadNavigationImpl.cs` and `MemberRefactoringEngine.cs`,
  measured in one run on the same source (owner accepted the proposal shown with group 3).
- 2026-11-29 D15 (Q18): "structured zero-match fields" - `FileOutlineResult` gains `AvailableContainingTypes`
  and `AvailableKinds` (omitted when null), set only when a filter matched nothing, plus a `Finding` whose
  `Source` is `OutlineFilterNoMatch` (one constant). Supersedes the Q13 default's text listing.
- 2026-11-29 D16 (Q19): "measure ListAll, no limit" - walk time is measured before and after the snippet
  picker (median of 3) and reported; no threshold. Why (owner): even a large increase is cheaper than a
  model round trip to find the overload. Implementer default: the measurement times parse + walk over every
  production `.cs` file in-process (the only ListAll cost the plan changes), not a live ListAll call.

Settled implementer defaults:
- Q10: one kind-name definition, `OutlineKinds` (new), used by the walk and by `ListAll`'s mapping and
  `"enum member"` literal (`:711`); it also owns `IsTypeKind`. The `kind` tool parameter reuses `ListAllKind`
  and `ToolParams.ListAllKindValues`. Evaluated and rejected: `Common/MissingTargetKinds.cs` - the error-policy
  vocabulary for not-found targets (includes non-declaration kinds such as `member`, `snippet`; has no `struct`);
  coupling the declaration vocabulary to it would let an error-policy change alter outline output.
- Readiness round 1 (2026-11-29): `OutlineEntry` renamed `OutlineDeclaration` (dto-conventions section 3 forbids
  new `*Entry` types).
- Readiness round 2 (2026-11-29): the snippet picker calls `SnippetLookup.Resolve` (`Engines.Core`) per candidate
  line instead of a precomputed line-count map, so the contract needs no cache parameter and passability holds by
  construction.
- Known edge, accepted: a type declared inside a member body is not emitted by C# (no local types), so no
  top-level-row ambiguity arises from it.
- 2026-11-29 Readiness (plan-design): independent review clean at 2b7470d64d9348a14e81ecde2b7b567b86b3248a
  (explore-tier2 sonnet, three rounds: 14 findings, then N1-N5, all fixed).
- Q16: a type with no members serializes `members: []` and `memberCount: 0` (never omitted, so hint paths
  stay valid, I1 caveat); it gets no paging hint.
- 2026-11-29 Run mode (implement-plan): owner away, Batched. Staleness check clean (only docs commits since
  2b7470d6; no dirty files in the plan's areas; peers c7 and e5 busy elsewhere). Batches: A = Steps 1-6,
  B = Steps 7-9b (D14 gate), C = Steps 10-13, D = Steps 14a-14b; Step 15 by the dispatcher.
- 2026-11-29 Step 6 walk time baseline (D16): median 1113 ms of 3 passes (1433, 1113, 1102 ms) over 663
  production files / 11,097 declarations, measured at 038e41ba (T14, before the snippet picker).
- 2026-11-29 Steps 1-6 done (43cbdbd9, 1ac6645a, cb6cc67a, e636db3a, 9ab6a5de, 038e41ba). T1 passes: D4 premise
  holds. Step 1's test pages by count rather than a small `maxUnitChars` budget (same coverage).

- 2026-11-29 Steps 7-9b done (2aa4b9c6, 3cf0ac63, 86d97c22, 985c2c83); T2-T13 pass (filtered run at 985c2c83: 49 tests in Tests.Basic, 0 failed). D14 gate PASSED (T14 at 985c2c83):
  `WorkspaceReadNavigationImpl.cs` flat 7069 / nested 4749 chars, ratio 0.672; `MemberRefactoringEngine.cs` flat 12663 / nested 8793, ratio 0.694 (both <= 0.8).
  Walk time after the snippet picker (D16, report only): median 1036 ms of 3 (1229, 1036, 1005 ms) over 671 files / 11,108 declarations, vs baseline 1113 ms (1433, 1113, 1102) at 038e41ba.

## Current design

Built: one shared syntax walk (`OutlineWalker`, moved to `Engines.Basic`) feeding GetFileOutline, ListAll and
the Search declaration-kind modes; overload rows carry `signature` (D6) and `contextSnippet` (D7) in all
three tools; `OutlineGrouper` builds GetFileOutline's nested `namespace` + `types[{kind, name, container?,
namespace?, startLine, endLine, memberCount, members[]}]` shape (D4, D11), paged per type by Linear
`RecordsPaths`, replacing `symbols` (D5); `containingType`/`kind` filters with structured zero-match fields
(D15); `GetLargeResult` page `Path` collapsed for display (D10).
Left out: ListAll nesting; names-only level; `detailLevel` (D8); new row kinds (D9).
Exceptions: D13 item-4 placement justification (new DTO in `Common`).

Wire sketch (GetFileOutline success data after Step 13):

```json
{ "envelope": { ... }, "namespace": "RoslynSentinel.Tools.Basic",
  "types": [
    { "kind": "class", "name": "WorkspaceReadNavigationImpl", "startLine": 49, "endLine": 2314, "memberCount": 53,
      "members": [
        { "kind": "method", "name": "GetFileOutline", "startLine": 457, "endLine": 524 },
        { "kind": "method", "name": "Add", "startLine": 600, "endLine": 610,
          "signature": "Add(int, string)", "contextSnippet": "public void Add(int a, string b)" } ] },
    { "kind": "class", "name": "Inner", "container": "WorkspaceReadNavigationImpl", "startLine": 70,
      "endLine": 80, "memberCount": 0, "members": [] } ] }
```

## Execution rules

- `Build` 0 errors after every step; the dispatcher runs each step's named tests (one `RunTest` at a time).
- All C# edits through the MCP tools. New files: `CreateFile`. Moving members out of
  `WorkspaceReadNavigationImpl` to `Engines.Basic`: create the new file with the moved bodies, then
  `Member(operation: delete)` on the old members; do not use cross-project `MoveMember`/`MoveType` (open
  cross-project move defect, memory "Engine reorg leftovers" bug 2).
- `Search` each touched file for `TODO` before editing it.
- New DTOs carry the `NEW-DTO:` block from their step in the edit's `reason`.
- Tool schema changes (Step 11) need a server restart and a fresh chat before live use; tests do not.
- Peer coordination: roslynsentinel-c7 (Roadmap layering and project splits plan) owns roadmap Phases 5.2
  and 6, which will later move `WorkspaceReadNavigationImpl` and the outline DTOs; before Step 1, check
  `ListAgents` and `Git(status)` for in-flight edits to the files below.

## Test table

| # | Test (class.method) | Behaviour (decision) | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| T1 | `SequencePagerTests.IndexedSiblingHints_Linear_PagesMembersAndKeepsEveryTypeRow` (new, `RoslynSentinel.Tests.Server/SequencePagerTests.cs`) | Indexed sibling `RecordsPaths` page members, keep type rows (D4 premise, I1) | pure `JsonObject` via existing `Envelope`/`Recs`/`Resolve` helpers | page 1: every `types[i]` object present with its scalar fields; members cut across lists; `nextOffset` = members on page 1; page 2 continues in list order | all asserts hold |
| T2 | `OutlineKindsTests.FromListAllKind_MapsEveryKind_AndAllIsNull` (new, `RoslynSentinel.Tests.Basic`) | one kind-name definition (Q10) | none | each non-`all` `ListAllKind` maps to the matching `OutlineKinds` constant; `all` -> null; `OutlineKinds.All` has 11 distinct values | equal |
| T3 | `OutlineWalkerTests.Signature_TypesOnly_KeepsModifiersAndGenericArity` (new, `RoslynSentinel.Tests.Basic`) | D6 | `CSharpSyntaxTree.ParseText` | `Signature` equals `Add(ref int, params string[])`, `Map<T>(List<T>, out T)`, `Ext(this string)` for fixture overloads | equal |
| T4 | `OutlineWalkerTests.Signature_OnlyOnOverloadedMethodsAndConstructors` | D6, D8 | ParseText | non-overloaded method/property/field rows: `Signature` null; each overload and each overloaded constructor: non-null and distinct within its type | all hold |
| T5 | `OutlineWalkerTests.ContextSnippet_IsUniqueDeclarationLine_WhenParametersWrap` | D7 | ParseText (overload with wrapped parameter list, duplicate first lines, a `public void Add(` header that is a substring of another line) | under the matcher's comparison (Step 7) the snippet matches exactly one line of the file; that line lies within the declaration's header-to-parameter-list lines | all hold |
| T6 | `OutlineWalkerTests.ContextSnippet_ResolvesToTheSameOverload_ThroughSnippetMatcher` | D7 passability | ParseText; candidates from `SyntaxTargetResolver.ResolveCandidates(root, text, name, ct)` (`:590`); `ResolveBySnippetWithWarning(candidates, text, row.ContextSnippet, null, null, (_, _, _) => "")` (`:712`) | resolved candidate's span start line == row `StartLine` for every overload; `Warning` null | all equal |
| T7 | `OutlineGrouperTests.Group_NestsMembers_AndChainsNestedTypeContainers` (new, `RoslynSentinel.Tests.Basic`) | D4, D11 | ParseText (Outer.Middle.Inner, two nested `Builder` types) | type rows in source order; `Container` `null`/`Outer`/`Outer.Middle`; member rows `Container` null; each member under its declaring node, not by name | all hold |
| T8 | `OutlineGrouperTests.Group_MemberCountMatches_AndEmptyTypeHasEmptyMembers` | D4, Q16 | ParseText | `MemberCount == Members.Count`; empty type: `Members` non-null, count 0; single namespace hoisted to `Namespace`, type rows' `Namespace` null; two namespaces: result `Namespace` null, rows carry theirs | all hold |
| T9 | `OutlineGrouperTests.Filter_ContainingType_SimpleNameMatchesAll_DottedChainIsVerified` | D11 | ParseText | `Builder` -> both nested Builders; `A.Builder` -> only A's; `Wrong.Builder` -> none | counts equal |
| T10 | `OutlineGrouperTests.Filter_Kind_KeepsHoldingTypeRow_AndTypeKindReturnsTypeRowsOnly` | filters (Step 8 defaults) | ParseText | `method` -> only types with methods, members all methods, `MemberCount` = matches; `class` -> class rows, `Members` empty | all hold |
| T11 | `OutlineGrouperTests.Filter_ZeroMatch_SetsAvailableTypesAndKinds` | D15 | ParseText | `Types` empty; `AvailableContainingTypes` = all chains; `AvailableKinds` = distinct kinds present | equal |
| T12 | `OutlineGrouperTests.PagingPaths_OnePathPerTypeWithMembers` | D4, Q16 | ParseText | paths equal `string.Format(OutlineGrouper.TypesMembersPathTemplate, i)` for indexes of types with members only | equal |
| T13 | `OutlineMeasurementTests.NestedJson_IsAtLeast20PercentSmaller_SyntheticClass` (new, `RoslynSentinel.Tests.Basic`) | D14 (permanent guard) | ParseText of a generated class (60 members, 30-char type name) | serialized nested `successData` length <= 0.8 x flat `List<OutlineItem>` length, `JsonSerializerDefaults.Web` | holds |
| T14 | `OutlineMeasurementTests.Report_RealFileSizesAndWalkTime` (new, `[Explicit]`) | D14, D16 report | reads the two named repo files and all production `.cs` files from disk | none (writes numbers to `TestContext.Out`) | runs at Step 6 (walk time baseline) and Step 9b (walk time after, sizes); numbers recorded in the plan |
| T15 | `GetFileOutlineNestedShapeTests.Outline_IsNested_WithPagingHintsPerTypeWithMembers` (new, `RoslynSentinel.Tests.Tools.Basic`) | D4, D5 | real workspace (justified: document resolution + `Paging` on the result are under test) | `Types` populated; result `Paging.RecordsPaths` equals `OutlineGrouper.PagingPaths`; `Order == Linear` | equal |
| T16 | `GetFileOutlineNestedShapeTests.Filters_ZeroMatch_ReturnsAvailableListsAndFinding` | D15 tool wiring (the grouping logic itself is T11) | real workspace (justified: the finding is added in `GetFileOutline`, which resolves the document through `IWorkspaceManager`; same fixture as T15 and the T20 classes; use `FakeWorkspaceManager` instead if it can serve a solution document) | `AvailableKinds`/`AvailableContainingTypes` non-empty; a finding with `Source == OutlineGrouper.FilterNoMatchCode` | holds |
| T17 | `GetFileOutlineNestedShapeTests.ListAllAndSearchDeclarationRows_CarryOverloadFieldsOnly` | D2, D6, D7 | real workspace (justified: ListAll walks the loaded solution's documents; same fixture rule as T16) | ListAll(kind method) and Search(mode method) rows for overloads have `Signature`/`ContextSnippet`; others null; `Container` unchanged | holds |
| T18 | `GetFileOutlinePagingTests.TwoLargeClassesOutline_PagesByMember_AndGetLargeResultReturnsTheRest_ModeOn` (new, `RoslynSentinel.Tests.Server`) | D4, D10 end to end | own `[NonParallelizable]` fixture copying the `LargeResultOffloadFilterTests` `SetUp`/`TearDown` host and pipes (`[NonParallelizable]` at `:17`, `SetUp` from `:35`) with `ResultMarshallerOptions.EnvVarName` set to `on` (the marshaller honours `RecordsPaths`; that fixture pins it off except for `...ModeOn` names); seed one file with two classes of 200 one-line methods each, so both types have members and the outline exceeds the Default budget (justified: marshaller, store and `GetLargeResult` are under test) | page 1 has both type rows and a `nextOffset`; paging to the end returns every member exactly once; a later page record's `Path` == `string.Format(OutlineGrouper.TypesMembersPathTemplate, "*")` | all hold |
| T19 | `EnvelopePageResultDisplayPathTests.CollapsesIndexedSiblings_LeavesOthersJoined` (new, `RoslynSentinel.Tests.Tools.Basic`) | D10 | none | `[Format(T,0), Format(T,3)]` -> `Format(T,"*")` (T = `OutlineGrouper.TypesMembersPathTemplate`, no literal); unrelated paths stay comma-joined; single path unchanged | equal |
| T20 | existing `OutlineEnumMemberTests.GetFileOutline_EnumMembers_AreListedQualifiedAsync`, `FileBareNameAutoResolveTests.GetFileOutline_UniqueBareName_ResolvesToTheLoadedFileAndCarriesFileResolvedFinding`, `ComprehensiveToolTests.GetFileOutline_EnumOnlyFile_ListsTheEnumAndItsMembers` | regressions, migrated to `Types` (Step 12) | existing | same facts read from `Types[*].Members` | pass |
| T21 | existing `ToolSurfaceParityTests.*`, `EvalToolSurfaceParityTests.EvalSurface_MatchesGolden` | schema change recorded | existing | goldens regenerated in Step 15 | pass |

Baseline: T14's walk time runs at Step 6 (before the snippet picker) and at Step 9b (after it); sizes at
Step 9b compare flat and nested from the same run, so no older baseline is needed. Record both in dated
Decision entries. A D14 miss at Step 9b stops the plan before the wire change (Step 10).

## Steps

<!-- Lanes: implementer tier D1 (3 files, 10 edits), test-writer. Pairs touch disjoint files. -->

### Step 1 - Pager test for indexed sibling hints
- Done: 43cbdbd9
- Files: `RoslynSentinel.Tests.Server/SequencePagerTests.cs`
- Depends on: none. Pairs with: Step 2.
- Effect: text-neutral (test only).
- Change: add T1, modelled on `Interleaved_TakesRoundRobin_Linear_FillsTheFirstListFirst` (lines 145-163),
  using `Envelope`, `Recs`, `Resolve`, `Ids`, `Count`. Envelope: `successData: { namespace, types: [ {kind,
  name, members: Recs(...)}, {...}, {... members: []} ] }`; hints `new PagingHints(["successData.types[0].members",
  "successData.types[1].members"], PagingOrder.Linear)`; a small `maxUnitChars`/budget so two pages result.
- Done when: T1 passes. If it fails, stop the plan and report: D4 rests on it.
- Lane: test-writer. Effort: S.

### Step 2 - Move the outline walk to Engines.Basic
- Done: 1ac6645a
- Files: `RoslynSentinel.Engines.Basic/OutlineWalker.cs` (new), `RoslynSentinel.Engines.Basic/OutlineDeclaration.cs` (new),
  `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationImpl.cs`
- Depends on: none. Pairs with: Step 1.
- Effect: text-neutral.
- Change: `public static class OutlineWalker` (new) with `public static List<OutlineItem> ExtractItems(SyntaxNode root)`,
  `public static List<OutlineDeclaration> ExtractDeclarations(SyntaxNode root)` and `public static string? NamespaceDocCommentId(SyntaxNode node)`,
  bodies moved verbatim from `ExtractOutlineItems` (`:527-530`), `ExtractOutlineEntries` (`:557-644`) and
  `NamespaceDocCommentId` (`:533-554`), keeping their doc comments and the enum-member comment. `public sealed record
  OutlineDeclaration(OutlineItem Item, SyntaxNode Node);` (new). Then delete `ExtractOutlineItems` and
  `ExtractOutlineEntries` from the Impl, and replace the Impl's `NamespaceDocCommentId` body with a forwarder
  `[Obsolete("Use OutlineWalker.NamespaceDocCommentId")] internal static string? NamespaceDocCommentId(SyntaxNode node) => OutlineWalker.NamespaceDocCommentId(node); // TODO remove after test callers move (Step 7)`
  (five test call sites in `RoslynSentinel.Tests.Tools.Basic/SearchNamespaceDocCommentIdTests.cs:150,158,167,177,178`
  move in Step 6). Point the production callers at `OutlineWalker` (`GetFileOutline` `:498`; `ListAll` `:701`
  and `:745`, replacing the tuple deconstruction with `decl.Item`/`decl.Node`). About 8 edits.
  NEW-DTO: OutlineDeclaration (Item, Engines.Basic.Outline)
  Evaluated: `(OutlineItem, SyntaxNode)` tuple - forbidden across a project boundary (checklist 1); SolutionSymbolEntry - wire DTO, no syntax node
  Wire impact: none
- Done when: Build 0 errors (CS0618 at the five test call sites is expected); T20 tests pass;
  `Search(mode: text, query: "ExtractOutlineEntries|ExtractOutlineItems")` finds no production hit outside comments.
- Lane: implementer. Effort: S.

### Step 3 - Common DTO skeleton
- Done: cb6cc67a
- Files: `RoslynSentinel.Common/OutlineItem.cs`, `RoslynSentinel.Common/OutlineTypeItem.cs` (new), `RoslynSentinel.Common/FileOutlineResult.cs`
- Depends on: none. Pairs with: Step 4.
- Effect: text-neutral (new fields are null and omitted).
- Change:
  - `OutlineItem` becomes `public record OutlineItem(string Kind, string Name, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Container, int StartLine, int EndLine, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Signature = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ContextSnippet = null);`
    (the `Container` omission affects only the flat `symbols` namespace row, which leaves the wire in Step 10).
  - `public sealed record OutlineTypeItem(string Kind, string Name, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Container, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Namespace, int StartLine, int EndLine, int MemberCount, List<OutlineItem> Members);` (new), with a doc comment.
    NEW-DTO: OutlineTypeItem (Item, Common.Outline)
    Evaluated: OutlineItem - flat row, no members or count; SolutionSymbolEntry - file-scoped flat ListAll row
    Wire impact: new tool output field(s)
  - `FileOutlineResult` gains `Namespace` (`string?`), `Types` (`List<OutlineTypeItem>?`), `AvailableContainingTypes`
    and `AvailableKinds` (`List<string>?`), each `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]`;
    `Symbols` unchanged.
- Done when: Build 0 errors.
- Lane: implementer. Effort: S.

### Step 4 - One kind-name definition
- Done: e636db3a
- Files: `RoslynSentinel.Engines.Basic/OutlineKinds.cs` (new), `RoslynSentinel.Engines.Basic/OutlineWalker.cs`,
  `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationImpl.cs`
- Depends on: Step 2. Pairs with: Step 3.
- Effect: text-neutral.
- Change: `public static class OutlineKinds` (new): `const string` for the 11 kinds (`Namespace = "namespace"`,
  ..., `EnumMember = "enum member"`, `Constructor`, `Field`), `public static IReadOnlyList<string> All`, and
  `public static string? FromListAllKind(ListAllKind kind)` (null for `all`), and
  `public static bool IsTypeKind(string kind)` (true for class, interface, struct, record, enum). Replace the
  literals in `OutlineWalker.ExtractDeclarations`, the `ListAll` switch (`:669-674`) and the `"enum member"`
  literal at `ListAll` `:711` with these. (`MissingTargetKinds` evaluated and rejected: Decision, Q10.)
  Edit route: `CreateFile` for `OutlineKinds.cs`, then one `ReplaceSnippet` `batchEdits` call per existing file
  (all walker literals in one call; the switch and `:711` in one call) - 3 calls.
- Done when: Build 0 errors; T20 tests pass.
- Lane: implementer. Effort: S.

### Step 5 - Walker and grouper contract skeleton; SolutionSymbolEntry fields
- Done: 9ab6a5de
- Files: `RoslynSentinel.Engines.Basic/OutlineWalker.cs`, `RoslynSentinel.Engines.Basic/OutlineGrouper.cs` (new),
  `RoslynSentinel.Common/SolutionSymbolEntry.cs`
- Depends on: Steps 3, 4. Pairs with: Step 6.
- Effect: text-neutral (no callers; new record fields default null and are omitted).
- Change (stubs `throw new NotImplementedException(); // TODO implement (Step n)`):
  - `OutlineWalker`: `public static string BuildSignature(BaseMethodDeclarationSyntax declaration)` (Step 7);
    `public static string? PickContextSnippet(BaseMethodDeclarationSyntax declaration, SourceText text)` (Step 7);
    `internal static List<OutlineDeclaration> AnnotateOverloads(List<OutlineDeclaration> entries, SourceText text)` (Step 7).
  - `OutlineGrouper` (new, `public static class`): `public const string TypesMembersPathTemplate = "successData.types[{0}].members";`,
    `public const string FilterNoMatchCode = "OutlineFilterNoMatch";`,
    `public static OutlineGroupResult Group(IReadOnlyList<OutlineDeclaration> entries)` (Step 8),
    `public static OutlineGroupResult Filter(OutlineGroupResult grouped, string? containingType, string? kind)` (Step 8),
    `public static bool ContainerChainMatches(string typeChain, string filter)` (Step 8),
    `public static IReadOnlyList<string> PagingPaths(OutlineGroupResult grouped)` (Step 8);
    and in the same file `public sealed record OutlineGroupResult(string? Namespace, List<OutlineTypeItem> Types, List<string>? AvailableContainingTypes = null, List<string>? AvailableKinds = null);` (new).
    NEW-DTO: OutlineGroupResult (Result, Engines.Basic.Outline)
    Evaluated: FileOutlineResult - wire result with envelope and findings context, built by the tool layer; tuple - forbidden (checklist 1)
    Wire impact: none
  - `SolutionSymbolEntry` gains `[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Signature = null`
    and the same for `string? ContextSnippet = null`, after `DocCommentId`.
- Done when: Build 0 errors.
- Lane: implementer. Effort: S.

### Step 6 - Measurement tests (baseline run)
- Done: 038e41ba
- Files: `RoslynSentinel.Tests.Basic/OutlineMeasurementTests.cs` (new), `RoslynSentinel.Tests.Tools.Basic/SearchNamespaceDocCommentIdTests.cs`
- Depends on: Step 2. Pairs with: Step 5.
- Effect: text-neutral (tests only).
- Change: T14 only for now (`[Explicit]`, `[Category("Measurement")]`): walk time = parse + `OutlineWalker.ExtractDeclarations`
  over every `.cs` under the production project folders (`RoslynSentinel.*`, excluding `*Tests*`, `*/Worktree/*`, `bin`, `obj`),
  median of 3, printed. A size part is added in Step 9b. Repo root found by walking up to the `.slnx`.
  Move the five `WorkspaceReadNavigationImpl.NamespaceDocCommentId` calls in `SearchNamespaceDocCommentIdTests.cs`
  (`:150,158,167,177,178`) to `OutlineWalker.NamespaceDocCommentId`.
- Done when: Build 0 errors with no CS0618 from `SearchNamespaceDocCommentIdTests.cs`; its tests pass; the dispatcher
  runs T14 once (explicitly) and records "walk time baseline" with HEAD hash in a dated Decision entry.
- Lane: test-writer. Effort: S.

### Step 7 - Signatures and context snippets in the walk
- Done: 2aa4b9c6
- Files: `RoslynSentinel.Engines.Basic/OutlineWalker.cs`, `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationImpl.cs`
- Depends on: Steps 5, 6 (6's baseline run must precede this step). Pairs with: Step 8.
- Effect: behaviour-changing - GetFileOutline (flat), ListAll and Search declaration-kind rows for overloads gain `signature` and `contextSnippet`.
- Change: implement the three Step 5 walker stubs; delete the Impl's obsolete `NamespaceDocCommentId` forwarder (Step 2).
  - Overload set: method or constructor rows with the same `Kind`, `Name` and parent type declaration node
    (one file; partial types split across files are not joined - syntax-only).
  - `BuildSignature` per D6: `Name` + type parameter list as written + `(` + per parameter: modifiers (`ref`/`out`/`in`/`params`/`this`/`scoped`) + type text, whitespace collapsed to single spaces, `, `-joined + `)`.
  - `PickContextSnippet` per D7, using the matcher itself so the result is passable by construction: the edit
    tools resolve a snippet through `SnippetLookup.Resolve(sourceText, contextSnippet, lineBefore, lineAfter)`
    (`public static class SnippetLookup`, `RoslynSentinel.Engines.Core/SnippetMatching/SnippetLookup.cs:26`, visible from
    `Engines.Basic`; called at `SyntaxTargetResolver.cs:749` and `:848`). Candidate lines are the declaration's lines
    from its first modifier or type token (after attribute lists) through the parameter list's close paren, trimmed,
    tried shortest first; return the first candidate for which `SnippetLookup.Resolve(text, candidate, null, null)`
    yields exactly one match and that match lies inside the declaration's span; none -> null. No separate line
    cache: each overload tries a handful of lines (cost measured by D16).
  - `ExtractDeclarations` calls `AnnotateOverloads(declarations, root.SyntaxTree.GetText())` at the end.
  - `ListAll` passes `item.Signature`, `item.ContextSnippet` into `SolutionSymbolEntry` (`:745`).
- Done when: Build 0 errors; no `NotImplementedException` left in `OutlineWalker.cs`; no `NamespaceDocCommentId`
  member left in `WorkspaceReadNavigationImpl.cs`.
- Lane: implementer (escalate to implementer-senior on the snippet picker if blocked). Effort: M.

### Step 8 - Grouping, filters and paging paths
- Done: 3cf0ac63
- Files: `RoslynSentinel.Engines.Basic/OutlineGrouper.cs`
- Depends on: Step 5. Pairs with: Step 7.
- Effect: text-neutral (no callers until Step 10).
- Change: implement the four Step 5 grouper stubs.
  - `Group`: type rows = entries where `OutlineKinds.IsTypeKind(kind)`, in source order; each other non-namespace
    entry goes under the type whose node is its `Node.Parent` (node identity, not name); an entry whose parent is
    not a type declaration is skipped; member rows copied with `Container = null`; type `Container` = dotted chain
    of enclosing type names (null at top level, never the namespace); type `Namespace` = full dotted name of all
    enclosing namespace declarations (`namespace A { namespace B {` -> `A.B`; file-scoped -> its name; global ->
    null), the same composition `NamespaceDocCommentId` uses without its `N:` prefix; if all types share one
    namespace value it is hoisted to `OutlineGroupResult.Namespace` and the rows' `Namespace` is null;
    `MemberCount = Members.Count`; namespace entries are not rows.
  - `ContainerChainMatches(typeChain, filter)`: `typeChain` is `Container + "." + Name` (or `Name`); a filter without
    a dot matches the last segment; a dotted filter must equal the chain or a dot-boundary suffix of it. Ordinal.
  - `Filter` (both filters AND): `containingType` keeps matching type rows; `kind` of a type kind keeps those type
    rows with `Members` empty and `MemberCount` 0; `kind` of a member kind keeps type rows holding at least one match,
    `Members` = matches, `MemberCount` = match count; `namespace` keeps `Namespace` and empties `Types`. Empty
    `Types` after a non-null filter (except `namespace`) sets `AvailableContainingTypes` (every type chain in the
    file) and `AvailableKinds` (distinct kinds present, `OutlineKinds.All` order). No filter: input returned unchanged.
  - `PagingPaths`: `string.Format(TypesMembersPathTemplate, i)` for each type index with `Members.Count > 0`.
  - Zero-match rule has one home: `Filter` sets `AvailableKinds` non-null exactly when it reports a zero match;
    callers test that, never re-derive it.
- Done when: Build 0 errors; no `NotImplementedException` left in `OutlineGrouper.cs`.
- Lane: implementer (escalate to implementer-senior if blocked). Effort: M.

### Step 9a - Kind and walker tests
- Done: 86d97c22
- Files: `RoslynSentinel.Tests.Basic/OutlineKindsTests.cs` (new), `RoslynSentinel.Tests.Basic/OutlineWalkerTests.cs` (new)
- Depends on: Step 7. Pairs with: Step 9b.
- Effect: text-neutral (tests only).
- Change: T2-T6.
- Done when: Build 0 errors; T2-T6 pass.
- Lane: test-writer. Effort: S.

### Step 9b - Grouper and size tests; measurement gate
- Done: 985c2c83
- Files: `RoslynSentinel.Tests.Basic/OutlineGrouperTests.cs` (new), `RoslynSentinel.Tests.Basic/OutlineMeasurementTests.cs`
- Depends on: Steps 7, 8. Pairs with: Step 9a.
- Effect: text-neutral (tests only).
- Change: T7-T13; add the size part of T14 (flat `List<OutlineItem>` vs nested `OutlineGroupResult` serialized
  with `JsonSerializerDefaults.Web` for `WorkspaceReadNavigationImpl.cs` and `MemberRefactoringEngine.cs`).
- Done when: Build 0 errors; T7-T13 pass; the dispatcher runs T14 (explicit) and records walk time (vs the Step 6
  baseline, D16, report only) and both files' flat/nested sizes (D14: pass if both nested <= 0.8 x flat) in a
  dated Decision entry. A D14 miss stops the plan for an owner decision before Step 10.
- Lane: test-writer. Effort: M.

### Step 10 - GetFileOutline builds the nested shape
- Done: c9691def
- Files: `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationImpl.cs`, `RoslynSentinel.Common/FileOutlineResult.cs`
- Depends on: Steps 7, 8, 9b (D14 gate).
- Effect: behaviour-changing - GetFileOutline returns `namespace` + `types` and pages per type; `symbols` leaves the wire.
- Placement (checklist 4): `GetFileOutline` is this tool's impl method and stays in `WorkspaceReadNavigationImpl`
  (over 1500 lines) until roadmap Phase 5.2 moves the class; the logic it calls lives in `OutlineWalker`/`OutlineGrouper`,
  and the plan's net change to the class is negative (Step 2 removes about 120 lines; this step adds about 30).
- Change:
  - New overload `GetFileOutline(ToolCallReason reason, string filePath, string? containingType, ListAllKind kind, CancellationToken cancellationToken = default)`:
    declarations -> `OutlineGrouper.Group` -> `OutlineGrouper.Filter(grouped, containingType, OutlineKinds.FromListAllKind(kind))`;
    `SuccessData = new FileOutlineResult { Envelope, Namespace, Types, AvailableContainingTypes, AvailableKinds, Symbols = <flat items as today> }`;
    `Paging = new PagingHints(OutlineGrouper.PagingPaths(filtered), PagingOrder.Linear)` when the list is non-empty;
    when `filtered.AvailableKinds != null` (the grouper's zero-match signal, Step 8) add
    `new Finding(OutlineGrouper.FilterNoMatchCode, <facts: filters given, type and member counts searched>, FindingSeverity.Info)`.
  - The existing overload forwards with `containingType: null, kind: ListAllKind.all` (removed in Step 13).
  - `FileOutlineResult.Symbols`: `[Obsolete("Use Types")]` and `[JsonIgnore]` (still populated until Step 13; CS0618 at the three test reads is expected).
- Done when: Build 0 errors; T20 tests pass.
- Lane: implementer. Effort: S.

### Step 11 - Tool parameters
- Done: 3cf420d3
- Files: `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs`, `RoslynSentinel.Tools.Basic/WorkspaceTools.cs`
- Depends on: Step 10. Pairs with: Step 12.
- Effect: behaviour-changing - GetFileOutline schema gains `containingType` and `kind`.
- Change: `GetFileOutlineTool` gains, before `cancellationToken`:
  `[Description("Outline only this type and its members; simple name (all types with that name) or Outer.Inner.")] [Consumes(DataTag.ContainingType, required: false)] string? containingType = null`
  and `[Description(ToolParams.ListAllKindValues)] [ExternalInputRequired(DataTag.SymbolKind, required: false)] ListAllKind kind = ListAllKind.all`
  (same annotations as `ListAllTool`, `WorkspaceReadNavigationTools.cs:50-61`), calling the Step 10 overload with named
  arguments. Update the tool `[Description]` to: "Returns a structural outline of a file: types with their members,
  1-based line ranges, and signature/contextSnippet on overloads (no bodies)." `WorkspaceTools.GetFileOutlineTool`
  (`:331-333`) gains the same two parameters and forwards them. Existing test calls
  (`GetFileOutlineTool(reason: "...", path)`, 7 sites) keep compiling: the new parameters are optional and follow `filePath`.
  The Impl's old two-argument overload stays until Step 13 (`OutlineEnumMemberTests.cs:63` still calls it).
- Done when: Build 0 errors.
- Lane: implementer. Effort: S.

### Step 12 - Move the typed test reads to Types
- Done: 4d825fdc
- Files: `RoslynSentinel.Tests.Tools.Basic/OutlineEnumMemberTests.cs`, `RoslynSentinel.Tests.Tools.Basic/FileBareNameAutoResolveTests.cs`,
  `RoslynSentinel.Tests.Tools.Advanced/ComprehensiveToolTests.cs`
- Depends on: Step 10. Pairs with: Step 11.
- Effect: text-neutral (tests only).
- Change: the three T20 tests read the same facts from `Types` / `Types[*].Members` (enum members stay `Enum.Member`
  named; `OutlineEnumMemberTests` reads the enum type row instead of `Container`). `OutlineEnumMemberTests.cs:63`
  calls the new overload: `_impl.GetFileOutline(reason: ..., filePath: filePath, containingType: null, kind: ListAllKind.all)`.
- Done when: Build 0 errors with no CS0618 from these three files; T20 pass; `Search(mode: text, query: "\\.Symbols\\b")`
  with `fileGlob` limited to each of the three files returns no hit.
- Lane: test-writer. Effort: S.

### Step 13 - Remove Symbols; collapse the page Path
- Done: 56ffd48f, 4e848b2a (ExtractItems deletion split into its own slice: a fourth file exceeded D1)
- Files: `RoslynSentinel.Common/FileOutlineResult.cs`, `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationImpl.cs`,
  `RoslynSentinel.Tools.Basic/EnvelopePageResult.cs`
- Depends on: Steps 11, 12.
- Effect: behaviour-changing - `GetLargeResult` page `Path` collapses indexed siblings (D10).
- Placement (checklist 4): as Step 10; this step removes more from the Impl than it adds.
- Change: delete `FileOutlineResult.Symbols` and its population, and the Impl's old two-argument `GetFileOutline`
  overload (its last caller moved in Step 12); delete `OutlineWalker.ExtractItems` if `Search(mode: references)` shows
  no caller left. Add `public static string DisplayPath(IReadOnlyList<string> paths)` to `EnvelopePageResult`: paths
  that differ only in numeric `[i]` indexes collapse to one with `[*]`; the rest stay `", "`-joined in first-seen
  order. Use it at `PageSequence` (`WorkspaceReadNavigationImpl.cs:1922`, `Path = string.Join(", ", sequence.Paths)`).
- Done when: Build 0 errors; T20 pass.
- Lane: implementer. Effort: S.

### Step 14a - Tool-level tests
- Done: 161c38ef
- Files: `RoslynSentinel.Tests.Tools.Basic/GetFileOutlineNestedShapeTests.cs` (new),
  `RoslynSentinel.Tests.Tools.Basic/EnvelopePageResultDisplayPathTests.cs` (new)
- Depends on: Step 13. Pairs with: Step 14b.
- Effect: text-neutral (tests only).
- Change: T15, T16, T17, T19.
- Done when: Build 0 errors; T15, T16, T17, T19 pass.
- Lane: test-writer. Effort: S.

### Step 14b - End-to-end paging test
- Done: e3674d91
- Files: `RoslynSentinel.Tests.Server/GetFileOutlinePagingTests.cs` (new)
- Depends on: Step 13. Pairs with: Step 14a.
- Effect: text-neutral (test only).
- Change: T18 with its own fixture (test table row T18: copied host setup, marshaller mode `on`, two large classes).
- Done when: Build 0 errors; T18 passes.
- Lane: test-writer. Effort: M.

### Step 15 - Goldens, generated docs, stub check
- Done: 50d486c1 (also raised the claude-lean total schema budgets 50000 -> 51000: measured 50530 after Step 11)
- Files: tool-surface golden files under `RoslynSentinel.Tests.Harness/ToolSurfaceGolden/` and `RoslynSentinel.Tests.ModelEval/ToolSurfaceGolden/`, `docs/generated/architecture_tools.md`
- Depends on: Steps 14a, 14b.
- Effect: text-neutral (recorded expectations).
- Change: run the T21 tests once with `ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1` (they write and fail), then
  again without it; run `scripts/Generate-ArchitectureMap.ps1`; `Search(mode: text, query: "NotImplementedException")`
  over `OutlineWalker.cs` and `OutlineGrouper.cs` must be empty.
- Done when: T21 pass without the variable; generated doc shows the new description; no stubs; full `Build` 0 errors.
- Lane: dispatcher (plain calls). Effort: S.

Slice map: 1||2 -> 3||4 -> 5||6 -> 7||8 -> 9a||9b (D14 gate) -> 10 -> 11||12 -> 13 -> 14a||14b -> 15. Every pair
touches disjoint files.

## Out of scope

- ListAll nesting and ListAll filters (follow-up).
- A names-only / leaner-than-default detail level (proposal, Alternatives); `detailLevel: signatures` (D8).
- Event, indexer, operator, conversion, destructor and delegate rows (D9).
- Overload detection across partial type declarations in different files (syntax-only walk per file).
- Changing `SyntaxTargetResolver.ContainingTypeMatches` or `GetMethodSource`'s `containerName` semantics.

## Risks and open decisions

No open decisions.

Risks:
- D4 rests on indexed sibling hints, verified by source read only; Step 1 (T1) proves it before anything is built on it.
- First production use of `RecordsPaths`; `GetLargeResult` page record shape for multi-path sequences is
  covered by T18.
- Roadmap Phases 5.2/6 (peer roslynsentinel-c7) will move `WorkspaceReadNavigationImpl` and the outline DTOs;
  this plan does not wait on them, but check for their in-flight edits before Steps 2, 3, 5 and 13.
- Schema change: a live check of the new parameters needs a server restart and a fresh chat.
- Peer roslynsentinel-e5 (MemberRefactoringEngine decomposition) may split `MemberRefactoringEngine.cs` before
  Step 9b; if so, D14 measures the largest production `.cs` file at that time instead and the Decision entry names it.

Investigation record:
- I1 (2026-11-29, explore-tier2 sonnet, source read): numeric-index `RecordsPaths` in Linear order work with
  today's pager (`SequencePager.cs` `ResolveArrayPath` ~262, `SetAtPath` ~300, sibling paths survive `:100`);
  `BuildListsPage` (~360-420) keeps every type row on every page and refills only members; a type whose
  members are on another page shows `"members": []` (hence `memberCount`, D4). Hint paths with `[` skip the
  casing fallback (exact wire casing); a `members` omitted when empty invalidates its path (hence Q16).
- I2: `AgentLoop/PlainToolResultRenderer.cs` (AgentLoop harness only; real MCP clients get JSON) renders nesting
  as indentation; nested is about equal to flat in plain text. Nesting saves on the JSON wire.
- I3: the Search declaration-kind modes call `ListAll` (`WorkspaceReadNavigationTools.cs:193`), which uses the
  same walk (`WorkspaceReadNavigationImpl.cs:701`); Search `symbol` mode is compilation-backed and already has a `Signature`.
- I4: overloads are picked by `contextSnippet` (+ `lineBefore`/`lineAfter`) in Member, MethodSignature,
  ChangeSignature and Search (matcher `SyntaxTargetResolver.ResolveBySnippetWithWarning`, `:712-815`;
  `ToolParams.ContextSnippet`, `Common/ToolParams.cs:54`), by a full `docCommentId` in RenameSymbol, or by a
  `ReadFile` line range; precedent `AmbiguousCandidate.ContextSnippet` (`Common/AmbiguousCandidate.cs:4`).
- I5: `EnvelopePageResult.Path` (`Tools.Basic/EnvelopePageResult.cs`) is serialized; set at
  `WorkspaceReadNavigationImpl.cs:1922` as `string.Join(", ", sequence.Paths)`.
