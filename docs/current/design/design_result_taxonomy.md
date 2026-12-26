# Design: result taxonomy - what each layer returns

**Status:** DESIGNED 2026-12-23. Owner approved the outline, the names and the stage order (2026-12-23); stage 2 (the layer ratchets) is built (2026-12-24); stage 3 is done (2026-12-24, two plans): the root contract is `IOperationSuccess` (failures throw, no status on the root); open item 2 is settled in its stage plan and item 3 is closed; the owner settled items 4 and 6 on 2026-12-24; stage 4 is done for the Core, Basic, Git and BuildTest projects (2026-12-25): [plan](../plans/closed/plan_query_kind_result_shapes.md).

## Progress

| Item | State | Effort |
| --- | --- | --- |
| Result taxonomy stage 1: this design doc | done 2026-12-23 | - |
| Result taxonomy stage 2: return-shape ratchets for the engine and service layers | done 2026-12-24 (76a90b9cc, ad72d294a, 4373e62f4, 2ef5cb951, 92de8328d, 6a51e9543); baselines: engine 232, service 99: [plan](../plans/closed/plan_result_return_shape_ratchets.md) | M |
| Result taxonomy stage 3, plan 1 of 2: `IOperationSuccess` replaces `IOperationResult`, and a red Build or RunTest throws | done 2026-12-24 (e3fe0f663, 0d142cca3..9914abee9); 55 types still implement `IOperationResult` and move with their area's own stage: [plan](../plans/closed/plan_operation_success_contract.md) | L |
| Result taxonomy stage 3, plan 2 of 2: named result DTOs of the Core and Basic projects implement `IOperationSuccess` | done 2026-12-24 (1623bf1c8..3eda420ec); one line left on purpose, `ValidateAndApplyService.ValidateAndApplyAsync`, cleared by `plan_apply_changes_result_outcome` Step 23: [plan](../plans/closed/plan_result_root_on_named_dtos.md) | L |
| Result taxonomy stage 4: Query kind (engine bare collections, primitives and tuples) | done 2026-12-25 for the Core, Basic, Git and BuildTest projects (49 baseline lines, 9b506468b..c083eeac5); the Advanced and Analysis lines stay until an area is touched: [plan](../plans/closed/plan_query_kind_result_shapes.md) | L |
| Result taxonomy stage 5: declared types in place of `object` on services and tools | **next**; approved 2026-12-25 for the Core, Basic, Git and BuildTest projects, 18 steps: [plan](../plans/plan_declared_result_types.md) | L |
| Result taxonomy stage 6: Change kind (`ProposedChange` replaces `DocumentEditResult`) | open, after result taxonomy stages 3 to 5 have cleared the Core, Basic, Git and BuildTest projects, and after `plan_common_phase6c_hub_families_move`; draft parked: [plan](../plans/plan_per_operation_engine_result_types.md) | DS |
| Result taxonomy stage 7: text side channels | done 2026-12-25: [plan](../plans/closed/plan_otherdata_payload_pruning.md) | L |

## Problem

No document states what an engine, a service and a tool return. Each shape decision was taken inside a
plan about something else, so the code is a mixture and plans keep deferring result-type work for lack of
a target.

- **History.** Shared base and wrapper (`EngineResultBase`, `EngineResultWrapper<T>`, 2026-06-08) ->
  status interface (`IResultStatus`, 2026-10-04) -> renamed `IOperationResult`, failures become typed
  exceptions (2026-10-22 to 10-24) -> base and wrapper removed (2026-11-22) -> typed `Facts` (2026-12-01
  to 12-03) -> `OtherDataItem` (2026-12-08) -> services return payloads, not envelopes (2026-12-13).
- **Return shapes today** (reflection over the built assemblies, build fa10897b, 2026-12-23; public
  methods, `Task<T>` unwrapped):

  | Boundary | Methods | Implements `IOperationResult` | Named DTO without it | Bare collection | Primitive or tuple | `object` |
  | --- | --- | --- | --- | --- | --- | --- |
  | `*Engine` classes | 419 | 181 (146 are `DocumentEditResult`) | 77 | 127 | 26 | 0 |
  | `*Service` classes | 129 | 29 | 16 | 2 | 6 | 75 |
  | `[McpServerTool]` methods | 128 | 26 | 14 | 2 | 1 | 74 |

- **Side channels.** A result can carry extra information through `Facts`, `OtherData`, `Warnings`,
  `Findings`, `Note`, `Message` or `Error`. No rule says which. Code reads text back out of two of them:
  `RefactoringSignatureService` regex-parses `fieldName='...'` from `DocumentEditResult.Message`, and
  `WorkspaceBuildTestService` branches on `build.Detail.StartsWith(...)`.
- **Enforcement.** Tools have return-shape ratchets (`ToolReturnShapeRatchetTests`,
  `ToolEnvelopeReturnRatchetTests`). Engines and services have none.
- **Deferrals.** `plans/closed/plan_resolver_write_residue.md` Q33, `plan_document_changeset_type.md`
  (`ChangeSetResult`) and P7 Q23 (`ApplyChangesResult`) each parked a result-type change because no
  target type existed.

## Decision

1. **One root contract.** Every result implements `IOperationSuccess`. There is no interface per layer. `IOperationResult`
   is the obsolete interim: a type leaves it once none of its producers returns a failure (owner, 2026-12-24).
2. **Three kinds.** A result is a Change, a Query or a Run. The kind fixes what each layer returns.
3. **Four rules** (failure, shape, homes for information, flow upward), below.
4. **Ratchets per layer** with generated baselines hold the line while the code migrates.
5. **Names** (owner, 2026-12-23). `ProposedChange`, and `*Change` as the suffix for Change-kind engine
   results, so the name shows that nothing was written.
6. **The root comes first** (owner, 2026-12-23). The mixture of return shapes is the root cause; too many
   engines returning `DocumentEditResult` is secondary. The Change kind is migrated after the root is
   implemented (stages 3 to 5). "Implemented" means the engine and service baselines hold no method of
   the Core, Basic, Git or BuildTest projects (owner, 2026-12-24).

This refines "How a result travels" in the Target state of
[plan_roadmap_layering_and_project_splits](../plans/plan_roadmap_layering_and_project_splits.md). That
section stays the parent: where it and this doc disagree, it wins.

### Relation to other docs

| Doc | Relation |
| --- | --- |
| `proposals/proposal_throw_typed_exceptions_not_failure_results.md`, sections 1 and 6 | Adopted: rule 1 and the single root. Section 6's status members are superseded 2026-12-24 |
| `plans/plan_tool_boundary_design.md` Q1 | Adopted: a tool returns the service result |
| `proposals/proposal_dto_ownership_role_lineage.md` | Consistent (it rejects per-layer markers). Its catalog is not needed here |
| `references/reference_design_review_checklist.md` item 13 | Adopted: a note with no clear home is an `otherData` item |
| `.claude/skills/dto-conventions/SKILL.md` | Updated 2026-12-23: section 3 has the `*Change` suffix, section 4 points here |
| `plans/closed/plan_otherdata_payload_pruning.md` | Owns the verdict on every existing side-channel member. Rule 3 covers new information only |
| `plans/closed/plan_apply_changes_result_outcome.md` (done 2026-12-24) | A failed or partial write throws an `IWriteFailure` exception; a returned `ApplyChangesResult` or `ApplyOutcome` means success |
| `plans/closed/plan_tests_assert_dtos_testcall_retires.md` (done) | Consistent: tests read typed properties of these results |
| `plans/plan_single_data_wire_layout.md` (draft) | Independent: the JSON layout is a server choice |
| `plans/plan_per_operation_engine_result_types.md` (draft) | Stage 6 of this design; parked until stages 3 to 5 have cleared the Core, Basic, Git and BuildTest projects |
| `plans/closed/plan_result_return_shape_ratchets.md` (approved 2026-12-24) | Stage 2 of this design |

## Shape

### Root contract (exists)

```csharp
public interface IOperationSuccess : IHasFacts
{
    // IHasFacts.Facts: typed IEngineHint items, never serialized, rendered to hints by Rendering
}
```

A returned result means the operation succeeded. A failure throws an `IOperationError`. `isError` exists on the wire only,
where the envelope sets it. An operation that ran and failed throws an exception that carries its typed result
(`SentinelException.CarriedResult`), and the response sends that result as `successData` beside `errorData`.

### Rules

1. **Failure.** A method that cannot do what was asked throws a typed exception. A returned value means
   the operation succeeded.
   - A named target that does not exist throws. A query that finds nothing returns an empty result.
   - A no-op is a result (`EditOutcome.AlreadyInTargetState`), not an exception.
   - A red Run throws, and the exception carries the full result (`BuildFailedException`, `TestRunFailedException`).
   - A batch runs every item first. When all items failed it throws with the result on the exception; when some failed
     it returns, with the failures in the item rows. A row is not an operation result and does not implement the root.
   - No Change or Query result has an `Error`, `ErrorMessage` or failure-outcome member.
2. **Shape.** A public operation on an engine, a service or a tool returns a named record that implements
   the root, or nothing (`Task`, `void`). It does not return `object`, a tuple, an anonymous type, a bare
   primitive or string, or a bare collection. A collection goes inside a named result.
   - A building block that returns a Roslyn type (`ISymbol`, `Solution`, `Document`, a syntax node) or a
     collection of Roslyn types is not an operation and is exempt. Rule 1 still applies to it.
   - An `*Engine` holds operations. A helper or state holder that another project calls lives in a class named for its job
     (`ScopedOperationLedger`, `GitRootLocator`, `DeclaredNamespaces`). Moving a real operation out of an engine to avoid the
     ratchet is a violation of this rule (owner, 2026-12-25).
3. **Homes for information.** New information on a result goes to exactly one of these:

   | Information | Home |
   | --- | --- |
   | The operation's answer, or data a production consumer reads | A typed property. If only some operations have it, a derived record |
   | Advice for the caller (what to call next) | `Facts` |
   | A note for the caller that no code reads | An `otherData` item |
   | Detail of a failure | The typed exception |

   No new free-text member (`Message`, `Warnings`, `Note`, `Detail`, `Error`) is added to a result. Code
   never parses or branches on text.
4. **Flow upward.** A layer returns the lower layer's result unchanged, or builds its own through one
   factory when it adds information. It never copies a result field for field. A `*View` exists only where
   the wire shape deliberately differs, and says why.

### Kinds

| Kind | Operations | Engine returns | Service returns | Tool returns |
| --- | --- | --- | --- | --- |
| Change | Edits, refactorings, generators that write | `ProposedChange` or a record derived from it | `AppliedChangeSummary` or a record derived from it | The service result |
| Query | Search, navigation, analysis, reports and generated text that is not written | A named `*Result` with typed items | The engine result, or a `*View` | The service result |
| Run | Build, test, git, batch, sub-agent | A `*Result` for a run that passed; a red run throws with the result | The engine result | The service result |

```
Change
  engine    returns ProposedChange               | throws: target missing, ineligible, ambiguous
  service   applies it through the write chokepoint,
            returns AppliedChangeSummary         | throws: see plan_apply_changes_result_outcome
  no-op     Outcome = AlreadyInTargetState, Changes empty; the service writes nothing

Query
  engine    returns a named result               | throws: named target missing, invalid argument
  service   returns it unchanged, or a *View
  empty     finds nothing: an empty result, IsError false

Run
  engine    returns its result: the run passed   | throws: it could not run, or it ran and failed (carries the result)
  service   returns it unchanged; may catch a red run to add findings, then rethrows
```

### Change kind, engine stage (new)

`ProposedChange` replaces `DocumentEditResult`. It is a change that was computed and not written. The base record exists since
2026-12-24 (`Engines.Core/EditApplication`, implementing `IOperationSuccess` and without `Status`); only the three
`MoveAllTypesToFiles*Async` methods return it until stage 6.

```csharp
public record ProposedChange : IOperationSuccess
{
    public required EditOutcome Outcome { get; init; }        // Modified | AlreadyInTargetState
    public required DocumentChangeSet Changes { get; init; }  // one entry for a single-file edit
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}

public sealed record ExtractVariableChange : ProposedChange
{
    public required string VariableName { get; init; }
}
```

- Most producers return plain `ProposedChange`. A derived record exists only for a distinct set of typed
  properties (today's `BackingFieldRemoved`, `ConstructorCreated`, `ExtractedVariableName`,
  `AppliedEditIndexes`, `DroppedMembers`).
- `RenameSymbolResult`, `MoveMemberResult`, `ChangeSignatureResult`, `AttributeRemovalResult` and
  `AddConstructorParameterCascadeResult` become derived records.
- Single-file and multi-file edits both use `Changes`; `UpdatedText` goes.
- Home: with `DocumentChangeSet` in `Engines.Core`, namespace `RoslynSentinel.Engines.Core.EditApplication`.

### Change kind, service stage (exists)

`AppliedChangeSummary` is the base. A service result for a Change operation is that type or derives from
it, as `ChangeSignatureView` and `NamespaceChangeView` do. `RenameSymbolView`, which repeats `changeId`,
`dryRun` and `diff`, becomes a derived record. `AppliedChangeSummary` keeps its name.

### Query and Run kinds

No shared base: these results share nothing beyond the root. Existing Run results (`BuildResult`,
`TestRunResult`) fit; the `Git*Result` family and `BatchResultSummary` still implement `IOperationResult`.

### Ratchets

- One reflection test per layer classifies every public operation's return type: compliant, exempt
  (rule 2), or one of the violation classes (`object`, tuple, primitive, bare collection, named type
  without the root, or `other` for a shape none of these names).
- A public operation is a public method of a class named `*Engine` or `*Service` (owner, 2026-12-24).
- The violations are a generated baseline file that may only shrink: a rewrite removes lines and refuses
  to add one; a new or renamed violation is edited in by hand.
- The tool ratchets keep their rules and baselines. They share the baseline helper with the layer
  ratchets, so their rewrite is remove-only too.

## Alternatives considered, not pursued

- **An interface per layer (`IEngineResult`, `IServiceResult`).** Results are passed up unchanged, so
  every pass-through would need a mirror type, or one type would implement several layer interfaces and
  they would mean nothing. Also rejected on 2026-10-16.
- **One universal base or wrapper with a data slot.** This was the 2026-06-08 design, removed on
  2026-11-22. An untyped slot is read by casting or parsing, which is what happened to `Message`.
- **A result type per method.** About 150 near-identical edit results. The base record covers them.
- **Generic `ProposedChange<TDetail>`.** Equivalent to derivation. Derivation lets a consumer that needs
  only the change take the base type with no type argument.
- **Moving status off the root onto Run results only.** Rejected at first; reversed by the owner 2026-12-24, one step
  further: no result carries a status, because every failure throws.

## Files touched

Each stage's plan lists its files. Known now:
- `RoslynSentinel.Common/EditApplication/DocumentEditResult.cs`: replaced by `ProposedChange`, removed last.
- `RoslynSentinel.Tests.Server`: the two new return-shape ratchets, beside the tool ones (every layer
  assembly loads there); their baselines under `docs/`.
- `.claude/skills/dto-conventions/SKILL.md`: sections 3 and 4.

## Cost / breaking changes

### Migration: one plan per stage

| Stage | What | Size known today |
| --- | --- | --- |
| 1 | This doc | - |
| 2 | Return-shape ratchets for engines and services | Text-neutral; `plans/closed/plan_result_return_shape_ratchets.md` |
| 3 | Engine named DTOs gain the root | 77 methods' return types, less the exempt Roslyn types |
| 4 | Query kind: engine bare collections, primitives and tuples, area by area | 153 methods, 129 of them outside Basic and Core |
| 5 | Declared types in place of `object` on services and tools | 75 service and 74 tool methods |
| 6 | Change kind: `ProposedChange` replaces `DocumentEditResult` | 146 engine methods; 386 references in 48 production files; `.UpdatedText` on about 1460 test lines |
| 7 | Text side channels | `plan_otherdata_payload_pruning`; the `Error` fields left by the throw proposal |

Violations of rule 2 per project (public methods of `*Engine` and `*Service` classes; reflection probe
2026-12-23 and 2026-12-24, scratch `plan_design_result_return_shape_ratchets\methods.tsv`):

| Project | Methods | Violations | Named, no root | Collection | Primitive | Tuple | `object` | Other | No caller in a higher layer |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `Engines.Core` | 37 | 29 | 16 | 8 | 5 | 0 | 0 | 0 | 9 |
| `Engines.Basic` | 90 | 30 | 16 | 8 | 5 | 1 | 0 | 0 | 8 |
| `Git` | 23 | 2 | 0 | 1 | 1 | 0 | 0 | 0 | 0 |
| `Engines.BuildTest` | 15 | 12 | 0 | 5 | 4 | 1 | 0 | 2 | 12 |
| `Engines.Analysis` | 21 | 19 | 11 | 8 | 0 | 0 | 0 | 0 | 3 |
| `Engines.Advanced` | 244 | 140 | 20 | 112 | 2 | 6 | 0 | 0 | 15 |
| `Engines.Modernization` | 12 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| Engine layer | 442 | 232 | 63 | 142 | 17 | 8 | 0 | 2 | 47 |
| `Services.Core` | 16 | 16 | 4 | 2 | 0 | 0 | 10 | 0 | 2 |
| `Services.Basic` | 60 | 46 | 8 | 0 | 1 | 0 | 37 | 0 | 2 |
| `Services.Advanced` | 53 | 37 | 4 | 0 | 4 | 1 | 28 | 0 | 3 |
| Service layer | 129 | 99 | 16 | 2 | 5 | 1 | 75 | 0 | 7 |

- The class columns are the probe's. The ratchet's classifier counts a RoslynSentinel type that derives
  from a collection as "named, no root" and has no "other" here, so its engine totals are named 77,
  collection 128, primitive 19, tuple 8 (`plans/closed/plan_result_return_shape_ratchets.md`, Grounding).
- The last column is an upper bound: callers in the same layer and in tests are not counted. The 12
  `Engines.BuildTest` rows were right: only their own classes called them, and they are internal since stage 4.
- No engine or service project is Experimental. `Tools.Experimental` calls into `Engines.Advanced`; its
  share of those 140 methods is not measured.
- Untyped tool returns (`docs/known-untyped-tool-returns.txt`, 82 lines): `Tools.Core` 8, `Tools.Basic` 36,
  `Tools.Advanced` 31, `Tools.Experimental` 4, server control 3.

- Stage 2 comes first. Stages 3 to 5 implement the root and come before stage 6 (owner, 2026-12-23).
  Stage 7 is independent.
- Stages 3 to 5 do `Engines.Core`, `Engines.Basic`, `Git`, `Engines.BuildTest`, `Services.Core` and
  `Services.Basic` first: 135 methods (73 engine, 62 service). Stage 6 may start when the two baselines
  hold none of them (owner, 2026-12-24). The other 196 (`Engines.Advanced` 140, `Engines.Analysis` 19,
  `Services.Advanced` 37) stay in the baselines until an area is touched (CLAUDE.md, "Edge cases follow
  likelihood and tier"). Untyped tool returns do not gate stage 6.
- Stages 3 and 4 first ask whether a higher layer calls the method at all. If none does, it is made
  non-public instead of getting a result type: 47 of the 232 engine violations and 7 of the 99 service
  ones have no caller in a higher layer (reflection probe 2026-12-24; callers in the same layer and in
  tests not counted).
- Stage 6 runs after `plan_common_phase6c_hub_families_move` (owner, 2026-12-23), so `ProposedChange` is
  created in its final home.

### Wire and test changes

- Stage 3: none intended; the status members are not serialized.
- Stage 4: a bare list that reaches the wire becomes an object holding the list.
- Stage 5: none intended; a view that starts deriving from `AppliedChangeSummary` may gain fields.
- Stage 6: a report that sat in the unserialized `UpdatedText` (the call tree) becomes visible. The dead
  serialized members `IsCommitted` and `ChangeId` go where `DocumentEditResult` is a payload. Tests that
  read `UpdatedText` change to `Changes`.

## Open items

Items 1 (names) and 5 (order against phase 6c) were settled by the owner on 2026-12-23; see Decision and
Migration. The other numbers are kept.

2. **Narrative text on `ProposedChange`.** About 150 engine methods fill `Message` today and services
   reuse it as the change description. Recommended: `ProposedChange` carries `otherData` notes and no
   `Message`; the two parse sites get typed properties. Settled in the stage 6 plan.
3. **Results that cannot fail.** Closed (owner, 2026-12-24): the root has no `Status` or `Code`.
4. **What the ratchets count.** Settled (owner, 2026-12-24): public methods of `*Engine` and `*Service`
   classes, with Roslyn return types exempt. Detail: `plans/closed/plan_result_return_shape_ratchets.md`.
6. **When stage 6 may start.** Settled (owner, 2026-12-24): when the engine and service baselines hold
   no method of the Core, Basic, Git or BuildTest projects. Advanced and Analysis methods may remain,
   under the tier rule. Counts: Migration.
