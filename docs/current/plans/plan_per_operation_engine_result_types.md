# Plan: per-operation engine result types instead of DocumentEditResult

**Status:** DRAFT 2026-12-23. PARKED by the owner until the root contract is implemented (design stages 3 to 5 for the Core, Basic, Git and BuildTest projects; owner, 2026-12-24); plan-design phase 4, 1 of 10 questions open (9).

**Part of:** [design_result_taxonomy](../design/design_result_taxonomy.md), stage 6 (Change kind: `ProposedChange` replaces `DocumentEditResult`).

## Problem

`DocumentEditResult` (`RoslynSentinel.Common`, namespace `Common.EditApplication`) is one record for every
edit, report and generator result. It mixes shared fields with operation-specific optionals. Source: the
TODO.md line "Per-operation engine result types instead of `DocumentEditResult`" (effort DS, owner
suspects a legacy compromise DTO); background `plans/closed/plan_resolver_write_residue.md` Q33.

## Original intent

Confirmed by the owner 2026-12-23.

- Why (owner): return DTOs are inconsistent across layers; many implement no layer-specific contract, and
  "document edit" is ambiguous (a semantic operation returning a "document edit" reads as text editing).
  Open question from the owner: a per-layer interface for return DTOs plus specific DTOs per engine or
  method family?
- Goal: result types that carry only what each kind of operation produces; settle which engines get which
  type and what stays shared.
- Non-goals: response envelope or wire layout redesign; converting engine methods that return strings,
  tuples or other untyped shapes; engine behaviour fixes beyond silent wrong writes found on the way.
- "It worked": no result type has a field only one unrelated operation fills; engines return typed facts
  and no tool names; a new operation-specific fact touches one type and its consumers; compile-green
  slices with the old type `[Obsolete]` until the end.
- Open: hard requirement or aim that `DocumentEditResult` disappears entirely.

## Decision

- 2026-12-23, owner (questions 1-3): the stage-based direction fits. Engines return `IProposedChange`
  implementers, `DocumentEditResult` is replaced by a plain `ProposedChange` plus specific records only where
  facts differ, and service-to-tool gets its own contract.
- 2026-12-23, owner (widens the goal): "each layer returns layer-specific interface-implementing types or
  throws", starting with engines, tracked by ratchets, then migrated area by area. The `DocumentEditResult`
  replacement is one instance of this, continuing the existing DTO unification work.
- 2026-12-23, owner (question 7, settles 4 and 5): one root contract (`IOperationResult`), kinds under it,
  no per-layer interface, because results are passed up unchanged and a layer interface would force mirror
  types. The target doc is written first (`design/design_result_taxonomy.md`); one plan per stage; this
  plan was its stage 4. Question 6 (what the ratchets count) moves to the stage 2 plan.
- 2026-12-23, owner (question 8): the names are `ProposedChange` and the `*Change` suffix.
- 2026-12-23, owner (question 10): `plan_common_phase6c_hub_families_move` runs first, so `ProposedChange`
  is created in `Engines.Core`.
- 2026-12-23, owner (order): "too many engines returning `DocumentEditResult` is a secondary issue to
  resolve later after `IOperationResult` is fully implemented". This plan becomes stage 6 and is parked;
  the ratchet plan (`plan_result_return_shape_ratchets.md`, stage 2) is designed next.

## Grounding (2026-12-23, explore-tier2 sonnet)

- Record `DocumentEditResult : IOperationResult`, no base class, no factories. `EditOutcome`: Modified,
  AlreadyInTargetState, NoCandidatesFound. Engines throw for failures.
- Data shapes: most producers fill single-file `UpdatedText` plus a `Message`; 5 fill multi-file
  `Changes`; a few set extra facts; report/generator methods put text in `UpdatedText` and never write.
- Producers: Engines.Basic 42 (+3 wrappers), Engines.Core 4, Engines.Modernization 12, Engines.Advanced
  93; Tools.Experimental builds 2.
- Extra facts set by: `BackingFieldRemoved`, `ConstructorCreated` (SignatureEdit), `ExtractedVariableName`
  (BasicRefactoring), `AppliedEditIndexes` (Attribute, BaseType), `DroppedMembers` (MemberEdit),
  `Warnings` (MemberEdit, StructuralRefinement, Advanced StructuralRefactoring). Each has 1-4 production readers.
- Dead members: `Candidates` (read, never set), `ChangeId`, `IsCommitted` (set only by a constructor).
- `Message` carries data: `RefactoringSignatureService` regex-parses `fieldName='...'`;
  `SignatureEditEngine` encodes `paramName` and `callSitesUpdated`; `RefactoringExtractionDocsService`
  uses it as the resolved target name.
- Shared consumers: `RefactoringToolHelpers.CheckUpdatedText` / `CheckEngineResult` / `ErrorCodeFor`
  (Engines.Core), `GuardEngineResult` (31 callers, `CodeTransformTools`), 14 service locals declared as
  `DocumentEditResult x;`.
- Existing split patterns: `ProjectEditResult`; wrappers `AttributeRemovalResult`,
  `AddConstructorParameterCascadeResult`; `MoveMemberResult`, `ChangeSignatureResult`.
- Size: 386 references in 48 production files, 41 in 17 test files; `.UpdatedText` 1460 line matches in
  119 test files (text match, may include other types). Ratchet `DocumentEditResultInitializerScanTests`
  requires `UpdatedText` in every engine initializer.
- Wire: serialized as an object (generators, call graph, two `CodeTransformTools` sites) and by 10
  `ToJsonSummary` calls; `UpdatedText` is hidden in all.
- Ordering: `plan_common_phase6c_hub_families_move.md` (APPROVED) moves this type to `Engines.Core`.
- Related: TODO.md READY line for `GenerateCallTreeAsync` / `AddBenchmarkStubAsync` report types (natural
  first slice); proposals `engines_report_facts_tool_layer_writes_text`, `dto_ownership_role_lineage`
  (both APPROVED) constrain; finding `engine_result_shapes...` is partly stale (`Warnings` on the status
  interface was never built).
- Large files touched: `StructuralRefactoringEngine` 1996, `RefactoringStructuralService` 1627,
  `AsyncOptimizationEngine` 3945, `AntiPatternEngine` 3749, `CodeTransformTools` 1509.
- Peers: "ApplyChangesResult outcome redesign" (f740f992, design only, no plan doc yet) does not change
  `DocumentEditResult`, but shares `RefactoringToolHelpers`, `RefactoringStructuralService`,
  `RefactoringExtractionDocsService` and `RefactoringSignatureService`. The plan that lands second
  re-grounds these four.

Traced example (2026-12-23), RenameSymbol: `RenameSymbolResult` carries `Error` for its one engine refusal
and the service converts it to a thrown `TargetIneligibleException`; `RenameSymbolView` (service to tool)
implements no result interface, so the service-to-tool stage needs a contract too, not only
`AppliedChangeSummary`.

## Review of related plans (2026-12-23, explore-tier2 sonnet, build fa10897b)

- Flap timeline: `EngineResultBase` + `EngineResultWrapper<T>` (06-08) -> `IResultStatus` (10-04) -> renamed
  `IOperationResult`, failures become typed exceptions (10-22/10-24) -> wrapper and base removed, "engines
  return the payload or throw" (11-22) -> `IHasFacts.Facts` (12-01/03) -> `OtherDataItem` /
  `IOtherDataResult` (12-08) -> services return payloads, not envelopes (12-13). Each step was decided inside
  a plan about something else; no doc states the whole layer grid.
- Roadmap target state (2026-12-15): engine returns a record with Facts or throws; service returns a DTO
  with Facts or throws; Common owns the result contract.
- Boundary counts (reflection, public methods): `*Engine` classes 419 = 181 `IOperationResult` (146 of them
  `DocumentEditResult`), 77 other named DTO, 127 bare lists, 18 primitive, 8 tuple. `*Service` classes 129 =
  75 `object`. Tools 128 = 74 `object`.
- Ratchets: tools have return-shape ratchets (`ToolReturnShapeRatchetTests` baseline 82,
  `ToolEnvelopeReturnRatchetTests` 10); engines and services have none. No DTO catalog was built.
- Side channels: `Facts` (typed, never serialized, declared on 70 types, 480 writer lines), `OtherData`
  (text on the wire, 187 writer lines), `Warnings` (10 types), `Findings`, `Note`, `Message`/`Error`.
  Code parses text: `WorkspaceBuildTestService` `Detail.StartsWith`, the `fieldName='...'` regex.
- Contradictions with "layer-specific interface types": throw proposal s6 and dto-conventions s4 (one
  `IOperationResult` at every layer); 2026-10-16 rejection of `IEngineResult` and per-layer markers;
  "reuse, never mirror" plus tool boundary Q1 B (a tool returns the service DTO).
- Cost finding (closed 2026-12-23): shared result-type changes were cheap; the costly change was failure
  results to exceptions. Recorded walls are mostly deferrals for lack of a target type.
- Adjacent drafts by peer sessions today: `plan_apply_changes_result_outcome.md` (P7 Q23),
  `plan_otherdata_payload_pruning.md`, `plan_tests_assert_dtos_testcall_retires.md`.

## Step back (2026-12-23, posted to the owner, not yet answered)

Recommendation on the layer interface changed twice, so the question series stopped. Proposed outline:
- Rules: (1) cannot do it -> throw; a returned value means it ran; only run results (build, test, git,
  batch) report their own failure. (2) Every public boundary method returns a named record of a known
  kind, never `object`, tuple, bare primitive or bare list. (3) Unique information is a typed property on a
  derived record when code above reads it or it is a wire field; `Facts` when it is advice for the caller;
  no new text slots. (4) A layer passes the lower result through unchanged or builds its own with one
  factory when it adds information; never a field-for-field copy.
- Kinds: Change (engine `ProposedChange` base record, service `AppliedChange` = today's
  `AppliedChangeSummary`), Query (named result with typed items, `*View` only when the wire shape differs),
  Run (result that reports its own failure). One root contract (`IOperationResult`), no per-layer interface.
- Stages, one plan each: target design doc; engine and service return-type ratchets with generated
  baselines; Change kind (this plan); declared types in place of `object` on services and tools; Query kind
  area by area, Basic first; drain the text side channels.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| type | `RoslynSentinel.Common.EditApplication.DocumentEditResult` | exists |

## Steps

Not written.

## Risks and open decisions

9. Where the narrative `Message` text goes; the two sites that parse it get typed properties (design open
   item 2).

On resume: re-ground first (the 6c move, stages 3 to 5 and the peer plans will have changed the files).

Also for this plan's steps: `EditOutcome.NoCandidatesFound` still exists although the throw proposal decided
(2026-10-21) that it throws.
