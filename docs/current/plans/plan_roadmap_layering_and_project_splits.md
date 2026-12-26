# Plan: Roadmap for the layering fix and the project splits (Common, engines, tool layer)

**Status:** Master plan, opened 2026-11-27, updated 2026-12-25. It orders sub-plans and holds no implementation steps of its own. Details and
commits are in each phase under "Steps". Read "Target state" before designing any phase. Phase 5 re-checked as a whole 2026-12-22: every
"Done when" item is met. 5.2b is done 2026-12-24. Phase 6 is done 2026-12-25 with four interim groups left in `Common`. Open: 5.4 plan 5
([6e](closed/plan_common_phase6e_rest_of_common.md) done 2026-12-25, [6d](closed/plan_common_phase6d_delivery_move.md) done 2026-12-23, [6c](closed/plan_common_phase6c_hub_families_move.md) done 2026-12-24). Phase 5.5 is done 2026-12-23. The MCP SDK left `Common` and `Services.*`
2026-12-23 ([plan_sdk_free_below_tools](closed/plan_sdk_free_below_tools.md), Steps 6-7: closure moved to `Server.Advanced/ToolSurface`, package dropped from `Common.csproj`, ratchets R1-R3 added); the `AgentLoop` allowlist entries went with 6f.

- Done: Phases 0.1, 1, 2, 3, 4.0, 4.1, 4.1b, 4.1r (2026-12-04, last code 3760249e), 4.1c (2026-12-05, last code 751170d5), 5.1 and 5.2 (closed 2026-12-03); Phase 4.0b for the easy and medium families (155 files remain in the root namespace for a
  hub plan after PWM P1, and for Phase 6). Phase 0.2 dropped. Phase 4.1e (result envelope) steps 0-4 (2026-12-07).
- Order (owner, 2026-12-07, amended 2026-12-08): Phase 4.1e step 6, then Phase 4.2, 4.2b, the 4.3 move, then
  Phase 4.1e step 7. Phase 5 does not gate the 4.3 move.
- Todo review (2026-12-14): the ordered sequence above and all of Phase 4.1e are done. The Phase 5 tail is done (owner review 2026-12-21). Open (2026-12-25):
  5.4 plan 5 (Progress table).
  Plans for the Phase 5 tail, plan 4 (cut to Slices 0 and 1), 5.5, 6a and 6b were approved 2026-12-20. 0.3 is done; 7 is replaced by 5.3. The `RoslynFormattingHelper` slice has since moved past `Engines.Basic`: it is in
  `Engines.Core` (`Support/`, bfcdd649f, 2026-12-17).
- Engine-layer Core lift (Q18, 2026-12-17): navigation, not-found and support code moved from `Engines.Basic` to
  `Engines.Core` (bfcdd649f, d20b7b56b, cf42aeec5; [plan](closed/plan_engines_core_navigation_support_lift.md)). The `Services`
  and `Tools` Core slices are Phase 5.5.
- Phase 4.3 done 2026-12-13 (last code c410751b): the hub sweep and Phase 4.1e step 7 are no longer gated by it.
- Phase 4.0b hub sweep done 2026-12-13 (last code 9ede3f6c): 61 files stay in the root namespace (result-envelope and
  tool-layer files) for Phase 4.1e step 7 and Phase 6.
- Phase 5.4 design APPROVED 2026-12-17 ([plan_tool_boundary_design](plan_tool_boundary_design.md)): tools return the plain result, one
  server route builds every response, server-control tools move to `Server.Advanced`; five plans, plans 1 and 2 done (2026-12-18),
  plan 3 done (2026-12-19, [plan](closed/plan_server_control_tools_move.md)); plan 4 done as cut (Steps 1-6, 2026-12-21);
  plan 5 open, at the end of the roadmap.

## Progress

| Item | State | Effort |
| --- | --- | --- |
| Phases 0.1, 2, 3, 4.0, 4.1, 4.1b, 4.1r, 4.1c, 5.1, 5.2 | done | - |
| Phase 1: nightly full test run | done (task registered; checked 2026-12-08) | S |
| Phase 4.1e: result envelope ([steps](../proposals/proposal_result_envelope_ownership_and_flat_wire.md)) | done 2026-12-14; step 6 plans 1 and 2 done 2026-12-08; step 7 done 2026-12-13 ([plan](closed/plan_services_return_dtos.md), commits c67e6bfb..27554079); step 8 decided 2026-12-13, plan 1 of 3 done 2026-12-13 ([plan](closed/plan_result_envelope_step8.md), a353425c..bacbc804); plan 2 of 3 done 2026-12-14 ([plan](closed/plan_result_envelope_step8_typed_stages.md), d290f428..52b31216); plan 3 (wire shapes) done 2026-12-14 ([plan](closed/plan_result_envelope_step8_wire_shapes.md), 7abfacf8..b937548b); no step left | L |
| Phase 4.2: Build/RunTest extraction ([plan](closed/plan_build_runtest_facts_extraction.md)) | done 2026-12-09 (commits 4466a99f..2729ccdf, closing commit 73196609; Closes plan_build_runtest_facts_extraction) | L |
| Phase 4.2b: Build/RunTest DTOs without the two envelope slots ([plan](closed/plan_build_runtest_result_dtos.md)) | done 2026-12-12 (commits cc33f949..896c6a91; Closes plan_build_runtest_result_dtos); scope widened to saved run files | L |
| Phase 4.3: Build/RunTest move ([plan](closed/plan_isolate_build_test_area_into_own_project.md)) | done 2026-12-13 (commits 4f0e890d..c410751b) | M |
| Phase 4.0b: Common family namespace sweep | done 2026-12-13 except the result-envelope and tool-layer families (Phase 4.1e step 7, Phase 6); hub [plan](closed/plan_common_hub_family_namespace_sweep.md) (commits 75dbe876..9ede3f6c) | L |
| Phase 0.3: doc hygiene ([plan](closed/plan_roadmap_phase_0_3_doc_cleanup.md)) | done 2026-12-20 (9bc65f4cc..c264de076) | S |
| Phase 5: shared text builders, engine areas by tier, services | open; first plan (shared text builders, [plan](closed/plan_shared_text_builders_typed_facts.md)) done 2026-12-16 (commits 7a18f40a1..e5e5bf7a1; Closes plan_shared_text_builders_typed_facts); nine area plans in order since 2026-12-18 (table in Phase 5): area plan 0, navigation, done 2026-12-19 ([plan](closed/plan_navigation_typed_facts.md), c6bf76e5c..516977d54); area plan 1, workspace and leftovers, done 2026-12-19 ([plan](closed/plan_workspace_leftovers_typed_facts.md), 7a55249c6..87f2c1672); area plan 2, edit validation and file edits, done 2026-12-19 ([plan](closed/plan_edit_validation_and_file_edits_typed_facts.md), 0b6971144..bdde24bff); area plan 3, member, declaration and semantic edits, done 2026-12-19 ([plan](closed/plan_member_and_semantic_edits_typed_facts.md), 23400e775..a9e51572d); area plan 4, move, signature, extraction and rename, done 2026-12-20 ([plan](closed/plan_move_signature_rename_typed_facts.md), 15ae220be..28561a000); area plan 5, type files and project structure, done 2026-12-20 ([plan](closed/plan_type_files_and_project_structure_typed_facts.md), 130c59ca2..819c58e9b); area plans 6 and 7, shared lookup helpers and Advanced typed facts, done 2026-12-20 ([plan](closed/plan_lookup_helpers_and_advanced_typed_facts.md), ae5d6c68c..32c6ee508); area plan 8, remove the `Engines.Basic` references, done 2026-12-20 ([plan](closed/plan_remove_engines_basic_references.md), 5ab9af486..c77ff6d87); all nine area plans are done; tail [plan](closed/plan_phase5_tail_hint_gap_reasons.md) done 2026-12-21 (a reason on every hint-gap baseline line, no deferred gap left, CS0618 sweep; SIGNAL-GAP lines left the gate); every Phase 5 plan is done, the "Done when" re-checked as a whole 2026-12-22 and all met | L (several plans) |
| Phase 5.0: dead-end checks ([plan](closed/plan_dead_end_checks.md)) | done 2026-12-16 (commits 5f462dc39..dc87cbdf4 plus a step 10 docs commit; Closes dead_end_checks); the tests and `docs/known-hint-surface-gaps.txt` exist, and strict end state: every `docs/known-hint-surface-gaps.txt` line carries a reason (`KnownHintGapReason`, checked by `HintGapBaselineCommittedFileTests`), owner review done 2026-12-21 | M |
| Phase 5.2b: service tests into `*Service` test projects | DONE 2026-12-24 (next rows): projects created, direct-call files moved 2026-12-10; [plan 4, Steps 1-6](closed/plan_tool_tests_to_services.md) done 2026-12-21 (c11c5c2d1..9a3739cd1) moved 6 files and the [codemod retarget](closed/plan_tool_tests_codemod_retarget.md) done 2026-12-21 (0c3fc030b..b60d267b2) moved 152 more | DS |
| `Services.Advanced` extraction (outside the phase order): [part 1](closed/plan_extract_advanced_services.md), [rewrite tool](closed/plan_envelope_unwrap_tool.md), [part 2](closed/plan_move_advanced_services_into_services_advanced.md) | done 2026-12-13: part 1 (5788357a), tool (6f11374b), part 2 (32858838) | L |
| Phase 5.2b: service tests into `*Service` test projects ([plan](closed/plan_service_tests_into_service_projects.md)) | DONE 2026-12-24 (9e3066b84..0034d9675): 55 files moved, new `Tests.Tools.Experimental`, `ServiceTestPlacementRatchetTests`; `Tests.Git`, `Tests.Git.ProcessState` and `Tests.Tools.Basic.BuildRunTest` are exempt (owner) | M |
| Phase 5.3: exception taxonomy ([plan](closed/plan_exception_taxonomy.md)) | done 2026-12-16 (commits 1e0ae8267..5ea22c018; Closes plan_exception_taxonomy); the 187 passed-on `ResultErrorException` sites in 30 files converted inside Phase 5 (6 sites left on 2026-12-20, none in `Engines.*` or `Services.*`) | L |
| Phase 5.4: tool boundary design ([design](plan_tool_boundary_design.md)) | design APPROVED 2026-12-17: [plan 1 response route](closed/plan_tool_response_route.md) done 2026-12-17 (a12831608..be20ff99e); [plan 2 tool migration](closed/plan_tool_migration.md) done 2026-12-18 (edb13daf3..a2153f5cd; 117 of 128 tool methods return the plain result); [plan 3 server-control tools into `Server.Advanced`](closed/plan_server_control_tools_move.md) done 2026-12-19 (124b363e3..023a6ffe5); plans 4 (tests to services, merges 5.2b) and 5 (layout flip) are outlines in the design. [Plan 4](closed/plan_tool_tests_to_services.md) is cut to Slices 0 and 1 (Steps 1-6), done 2026-12-21; its retarget half ([codemod](closed/plan_tool_tests_codemod_retarget.md)) is done 2026-12-21; plan 5 ([draft](plan_single_data_wire_layout.md)) runs at the end of the roadmap, after Phase 6 (owner, 2026-12-20) | L (five plans) |
| Phase 5.5: `Services.Core` and `Tools.Core` slices of the foundation (Q18) | done 2026-12-23; engine layer done 2026-12-17 ([plan](closed/plan_engines_core_navigation_support_lift.md)); navigation slice [plan](closed/plan_services_core_tools_core_navigation.md) done 2026-12-21: Part A 788d8dd28..a8b053011, Part B ec9fd79ee..7b67d7fc7 (navigation services and result types in `Services.Core`, navigation tool classes in `Tools.Core`); workspace-management slice [plan](closed/plan_services_core_tools_core_workspace.md) done 2026-12-23 (0b37e6b2f..fccdfcee9; live tool-list check on a test instance: the six tools registered under `WorkspaceManagementTools`, `DeleteUnusedSymbol` under `CoreRefactoringTools`): `WorkspaceManagementService`, `SolutionRestoreAdvisor`, `WorkspaceHealthMiscService` and their DTOs in `Services.Core`, `WorkspaceManagementTools` in `Tools.Core`, `ProjectStructureReader` in `Engines.Core`, `ProjectManagementService` and the delete-unused-symbol service in `Services.Basic` | M |
| Phase 6: rest of Common | done 2026-12-25 with four interim groups (17 files) left in `Common`, held by the TODO.md item "Common leftovers after Phase 6"; MCP SDK removal below `Tools.*` plus ratchets R1-R3: [plan](closed/plan_sdk_free_below_tools.md) code done 2026-12-23 (separate from 6d; the 13-file tool-surface closure moved to `Server.Advanced/ToolSurface`, services lost the SDK progress types, `Common.csproj` has no SDK package; ratchets `SdkReferenceRatchetTests`, `ProjectDirectionRatchetTests`, `AgentLoopReferenceRatchetTests`; the `AgentLoop` allowlist entries went with 6f); [6a](closed/plan_common_phase6a_independent_moves.md) done 2026-12-21 (0f85758a7..f18b7b910), [6b](closed/plan_common_phase6b_operation_context_split.md) done 2026-12-21 (c75ec765b..2e0694ca8); enabling [MoveFile set-moves plan](closed/plan_movefile_set_moves.md) done 2026-12-23 (c9b93d25b..221a9cb7a: blockers in one refusal, a namespace per file, `movableSubsetOnly`); [6d](closed/plan_common_phase6d_delivery_move.md) done 2026-12-23 (8784fa872..67c363da4); [6c](closed/plan_common_phase6c_hub_families_move.md) done 2026-12-24 (d25d01dc4..172c204988); [6e](closed/plan_common_phase6e_rest_of_common.md) done 2026-12-25 (9f8ad2291..7c6151e13); [6f](closed/plan_subagent_layering_phase6f.md) done 2026-12-25 (89f808886..0a1469061); the workspace manager was pulled ahead and no longer belongs to this phase: [plan](closed/plan_move_persistent_workspace_manager_into_own_project.md) moved it into `Engines.Workspace` 2026-12-13 (968fb0b0, closed) | L (several plans) |
| Service methods read as a library API: no `Tool` suffix, no `ToolCallReason`, exact results (outside the phase order; [plan](plan_service_api_library_shape.md)) | approved 2026-12-26, after `plan_declared_result_types` | L |
| Phase 7: `ToolException` family rename | replaced by Phase 5.3 | - |
| Phase 0.2: agent-loop support files leave Common | dropped | - |

## Target state

Owner, 2026-12-15. This section is the end state every plan under this roadmap works toward. A plan or question that builds
something else says it is interim and names the phase that replaces it. Where a dated Decision entry or a sub-plan disagrees
with this section, this section wins. Only the owner changes it.

**Principle: the engines and services are a library.** Any .NET application could use them; the MCP server is one user of that
library, not its owner. So nothing at or below `Services.*` knows about MCP, tools, tool parameters, hints or the JSON on the wire.

### Layers

| Layer | Owns | Never does |
| --- | --- | --- |
| `Common` | configuration, paths, small shared helpers and DTOs, shared error types, the result contract, workspace interfaces | reference the MCP SDK, name a tool, hold significant functionality |
| `Git`, `Engines.*` | the work itself, and typed facts about what went wrong | name a tool, check what is callable, write next-step advice |
| `Services.*` | one complete operation built from engines; the main test surface | the same, and never build a response envelope |
| `Tools.*` | thin MCP wrappers: parameters, descriptions, one service call; tests check MCP correctness only | hold logic |
| `Rendering` | the only place that turns facts into tool calls and advice, for Basic and Advanced | decide outcomes |
| `Server.*` | response building, stamps, size limits, paging, JSON layout, the server-control tools (server status, toolset and server control, `GetLargeResult`) | hold logic that works on a solution (library operations belong in `Services.*`) |

A message may name the parameters of the method that produced it when it states a fact ("fileGlob 'X' matched 0 documents"). Advice to change one
is a typed fact that `Rendering` turns into a ready call (owner, 2026-12-18).

### Dependencies

- References point one way, down the table.
- No Advanced or Experimental project references a Basic engine, service or tool project, and Basic never references Advanced.
- Code is organized vertically, by area (`Engines.BuildTest` is the model). New and moved code goes into its area's project where
  one fits, and into `Engines.Core` only when several areas use it.
- Splitting existing tools and engines into smaller area projects is mostly mechanical and gets its own roadmap after this one.

### How a result travels

```
engine     returns a result record with Facts  | throws a typed exception (code, typed details, Facts)
service    returns a DTO with Facts            | throws
tool       calls one service
Rendering  Facts -> hints
Server     builds the response, limits its size, adds stamps, writes the JSON
```

- The kinds of result (Change, Query, Run), the rules for their shape and the migration stages are in
  [design_result_taxonomy](../design/design_result_taxonomy.md) (owner, 2026-12-23).
- A failure that still has a result (a red build) returns that result with `IsError` true. It is not an exception.
- A failure with no result throws. A response never holds both a result and an error.
- A named target that does not exist throws. A query that finds nothing succeeds with an empty result.
- The JSON layout is a server-only choice. Intended default: a single `data` key holding only the result, with error fields at
  the top level. Today's `successData`/`errorData` layout is interim.

```
success        {"isError":false, "data":{...}, "hints":[...]}
failed result  {"isError":true, "errorCode":"BuildFailed", "data":{...}}
error only     {"isError":true, "errorCode":"NotFound", "message":"...", "hints":[...]}
```

### Interim today

| Today (measured 2026-12-15) | Target | Phase |
| --- | --- | --- |
| About 160 lines in `Engines.*` and 120 in `Services.*` use `ToolCallHint` (138 and 96 on 2026-12-19, after navigation); by 2026-12-20 the service tool-name baseline is 0 uses and the engine one 16 (tool-layer code in `Common`) | facts | 5 |
| `CandidateCallRenderer` in `Common` renders retry calls | `Rendering` | 5 |
| `Engines.Advanced`, `Services.Advanced`, `Tools.Advanced` and `Tools.Experimental` reference `Engines.Basic` | no reference (done 2026-12-20, area plan 8: no Advanced or Experimental project references a Basic project, held by `FlavorReferenceRatchetTests`; `Server.Advanced`, `Rendering` and test projects still do) | 5 |
| `ResultErrorException` carries a ready-made `ResultError` out of services and a few engines (6 sites on 2026-12-20, none in `Engines.*` or `Services.*`) | typed exceptions | 5.3 |
| 25 exception types derive from `ToolException`, a name that describes the server | neutral taxonomy | 5.3 |
| The tool method builds `SentinelCallToolResult<T>` through `ToolCall.RunAsync` | to be designed (open point 1) | 5.4 |
| Thrown errors skip path shortening and the size limit | one route for results and errors | 5.4 |
| `IToolFailureMapper`, `ErrorRouteAIFunction` and `PlainReturn` in `Common` (namespace `RoslynSentinel.Common.Server`) | `IToolFailureMapper`, `ErrorRouteAIFunction` and `PlainReturn` moved with `SentinelToolFactory` to `Server.Advanced/ToolSurface` 2026-12-23 (plan_sdk_free_below_tools); delete them or keep per the Phase 6 plans | 6 |
| Engines, Git and services read and write `ToolCallContext` (12 files): caller identity, edit effects, write state | a neutral per-operation context; only `Rendering` and `Server` see tool-call data (done by plan_common_phase6b_operation_context_split, commits c75ec765b..9c54db5dd: `OperationContext` in `Common`, the derived `ToolCallContext` companion moved to `Server.Advanced` by 6d, done 2026-12-23) | 6 |
| `Services.Advanced` runs sub-agents through `AgentLoop` | above the library, behind an interface | 6 |
| Envelope, marshaller and part of the tool surface in `Common`; the MCP SDK reference is gone from `Common` (done 2026-12-23, plan_sdk_free_below_tools: the SDK-bearing closure lives in `Server.Advanced/ToolSurface`; ratchets R1-R3 guard it). Done in 6d 2026-12-23: delivery and tool surface are in `Server.Advanced`, envelope and call-args types in `Tools.Core`, two of the three static hooks deleted. 6e, done 2026-12-25: `ToolCallHint` and its hook are in `Tools.Core`; four interim groups stay, each file with a `// TODO: interim in Common (<group>)`: wire JSON knowledge (`WireKeys`, `WirePaths` and the wire-shape types), the large-result store (`LargeResultHelper` and its paging types), text that lower layers throw (`DocumentLookup`, `WriteRefusalText`, `ToolErrorDetail`), tool-surface names and child process | `Server`, `Rendering` or `Tools.Core` | 5.4 plan 5 for the wire JSON; the rest per the TODO.md item "Common leftovers after Phase 6" |
| Files in the root `RoslynSentinel.Common` namespace | none left (done 2026-12-25 by 6e; `docs/known-common-root-namespace-files.txt` is empty) | 6 |

### Open points

1. **What a tool is, and where the response is built (Phase 5.4).** Services now return a result or throw, so the envelope's two
   slots exist only because the tool method catches the exception. Direction (owner leans this way, not decided): the tool returns
   the plain result or lets the exception through, and the server builds the response. It needs a definition of "tool" first.
2. **Exception taxonomy (Phase 5.3).** Which kinds exist and which error codes get a type. Settled 2026-12-15: one family by kind
   of failure, before the rest of Phase 5 (Decision).

## Problem

Three connected problems, found while designing the Build/RunTest project split
([plan_isolate_build_test_area_into_own_project.md](closed/plan_isolate_build_test_area_into_own_project.md), on hold then):

1. **Common is overgrown.** `RoslynSentinel.Common` is 308 files / 39,583 lines doing 21 different jobs (Appendix B). About 20,000 lines are
   engine-like logic, about 6,600 are tool-layer code (tool surface, result delivery, hint rendering), 1,505 are hosting. `AgentLoop`,
   `Utilities.PlanStepRunner` and `Git` together use about 35 of its types.
2. **The layering is inverted.** The core: engines, and the engine-like code in Common, name MCP tools in the text they write, so the naming
   machinery (`ToolCallHint`, the signature catalog, the tool-surface types, the not-found text builders, `ToolErrorMapper`) has to sit below them,
   in Common. The callable check is a consequence: a lower layer that names tools correctly has to ask what the caller can call. Measured
   2026-11-27 (layering proposal, Motivation): about 138 engine lines name a tool in about 80,000 lines of engine code (81 `ToolCallHint` call
   lines, 57 bare tool names in string literals), concentrated in a few files (`EditImpactAnalyzer`, `MemberRefactoringEngine`,
   `SymbolNavigationEngine`, `BasicRefactoringEngine`, `TestInstanceLauncher`); Engines.Advanced is nearly clean. Most of the volume comes from a
   few shared builders: `DocumentLookup.RequireDocument` (200 call sites), `DeclarationNotFoundDetail.Build` (71), `SnippetErrorFormatter`. The
   callable check has real use in six engine files. Common holds 37 `ToolCallHint` call lines and 84 bare-name lines in 18 files. Throw counts
   (632 `ToolException` constructions) overstate the engine side: at most about a third carry tool text. Tool-layer helpers also sit in
   Engines.Basic (`RefactoringToolHelpers`, `RejectedContentClassifier`, `ViewResults`) because the tool projects cannot see each other.
3. **Slow tests run whether or not their area changed.** The Git split moved the slow Git fixtures into `Tests.Git`, but the selection rule that would
   skip them is not built: the speed plan ([plan_full_suite_nightly_and_tail_shard.md](closed/plan_full_suite_nightly_and_tail_shard.md)) is PARKED. Phase 1
   covers the slow tests with an unattended nightly full run instead ([plan_nightly_full_test_run.md](closed/plan_nightly_full_test_run.md)).

About 25 open plans, proposals and findings touch these themes (Appendix C); several would entrench the inversion if run as written. The counts above are
text-search counts from three surveys of 2026-11-27 (condensed copies under the scratch root, `plan_design_roadmap_layering_and_splits\`).

## Decision

Dated entries; later entries do not override earlier ones unless they say so. Q-numbers continue the Build/RunTest design session.

- **2026-11-26, Common rule (owner):** no new functionality goes into Common for lack of a home; it is a standing objective, not a mandate to empty
  Common at once. Lightweight DTOs may stay; a DTO moves with its area only when the move is low friction (all users at or above the target, mechanical
  fixes only).
- **2026-11-26, splits are mechanical and focused (owner):** a split is file moves, wiring and a namespace rename, and it produces a project with one
  job. Coupling that a split exposes is a finding with its own step or proposal, never hidden by leaving things in Common. Exposing it is a benefit of
  the splits: the masked coupling has added complexity and amplified the blast radius of changes.
- **2026-11-26, target layering (owner):** engines report what went wrong and which kind of next step resolves it, as typed facts; only the tool layer
  knows the caller's tool surface, names tools and writes the text. Engines never take a callable check and never call `ToolCallHint`. Origin of the
  inversion (owner): "the engine knows what went wrong and how to resolve it, so let it write the hint".
- **2026-11-26, Q35 (owner):** the `ToolException` fix (an engine-layer exception family carrying facts, the rename, the rollout) is its own proposal
  (Phase 3), not part of the Build/RunTest plan.
- **2026-11-27, roadmap first (owner):** review the existing plans, survey Common and the engines by area, tie the sub-plans together in this roadmap,
  then tackle areas in order of complexity so easier splits and fixes make later ones easier. Owner lean: fix existing issues first, so the Build/RunTest
  move comes last in its group and is clean and mechanical. This reverses the earlier Q6 order (extraction now precedes the move).
- **2026-11-27, Q40 Core projects (owner):** a shared tool-layer project (`Tools.Core` or similar) is likely needed, and possibly an `Engines.Core` so
  things can move out of Common. Owner context: `*.Advanced` used to depend on `*.Basic` and has been kept separate on purpose, so the flavors do not
  depend on each other and shared code needs a home of its own. Design belongs to Phase 3. (Fact to reconcile there: `Engines.Advanced` still references
  `Engines.Basic`.)
- **2026-11-27, Q42 SnippetMatching goes into `Engines.Core` (owner):** Phase 2 creates `RoslynSentinel.Engines.Core` with SnippetMatching as its
  first resident, so the engine-side Core project of Q40 exists from Phase 2 on. (The planner had recommended a focused project of its own; the owner
  chose `Engines.Core`.) Planner follow-up for the Phase 2 design: one folder and namespace per area inside it, and a written admission rule
  (engine-like logic used by both engine flavors or by engines and tools; no tool-surface text), so it does not become a second Common.
- **2026-11-27, Q46 admission rule for `Engines.Core` (owner):** "Engine logic that both engine flavors use, or that an engine and a tool project use,
  with no MCP type, no tool name and no tool-surface check. One folder and one namespace per area. A class with one flavor as its only user stays in
  that flavor. Data types with users below the engines stay in Common." Q47 (owner) puts the matching wording into CLAUDE.md; both are carried out by
  the Phase 2 plan. Q45 (owner) drops Phase 0.2.
- **2026-12-17, Q18 `*.Core` is the foundation (owner; [Core lift plan](closed/plan_engines_core_navigation_support_lift.md)).**
  `*.Core` is the foundation, sliced vertically: the capabilities for workspace management and simple navigation, with their
  engines, services and tools. Widens Q46's admission rule. Why: the owner's definition; D-Q50's interface would pull the
  result types into `Core` anyway, so D-Q50 clause 2 (hubs stay put) is dropped and clause 1 stays. The engine layer is done
  first (Q18a); the `Services` and `Tools` slices are Phase 5.5. Tool-name strings move into `Engines.Core` unchanged, a
  temporary exception to Q46's "no tool name" (Q18b); the engine-text work of Phase 5 removes them. `Engines.Workspace` is
  renamed `Engines.Core.Workspace`, its own project (Q19).
- **2026-11-27, Q41 start now (owner):** Phases 0 to 2 need no design and run while Phase 3 is designed. The Git namespace rename is dispatched first.
- **2026-12-03, architecture rule (owner; Git plan D17).** Inputs flow down, results and typed facts flow up; no layer reads state
  from above at run time; call identity for logging, telemetry and attribution is the one ambient exception. The repo began as one
  project split incrementally, so existing violations are history: converged area by area and recorded as findings, not copied.
  CLAUDE.md "Architecture" carries the rule.
- **2026-12-03, render point at the top (owner; Git plan D16, D18, D19, D20).** Hints render in a new project
  `RoslynSentinel.Rendering` between `Tools.*` and `Server.*` (Phase 4.1r, before 4.1c); typed `<Tool>CallArgs` types sit beside their
  tools. Amends the layering proposal (its last Decision entry lists what is superseded).
- **2026-12-04, result envelope (owner). The "one flat object" layout below is superseded: see "Target state".** `SentinelCallToolResult` predates most of the server's current design. Engine/service
  (domain) fields and tool/wire (transport) fields have become mixed: payload DTOs repeat envelope fields and the two can disagree.
  Decide which layer owns each field, then the marshaller branches on `isError` and emits one flat object (no `successData` /
  `errorData` nesting). Build and RunTest get DTOs that carry their own failure data instead of filling both envelope slots. Union
  types are not used for success versus error. Phase 4.1e designs it; the "Out of scope" DTO line makes an exception for it.
- **2026-11-27, order boundary (planner, proposed, not yet confirmed):** the Build/RunTest move is gated only by work that touches its files (its own
  extraction, the plans that edit `TestInstanceLauncher`); the repo-wide rollout (Phase 5) does not gate it.
- **2026-12-07, order boundary and phase order (owner, todo review).** Confirms the 2026-11-27 entry above: Phase 5 does not gate the
  Build/RunTest move. After Phase 4.2b comes the Phase 4.3 move, then Phase 4.1e (result envelope) steps 6-7.
- **2026-12-14, wording and wire changes (owner). Replaces the 2026-12-03 "identical text" and 2026-12-08 "clean design"
  entries.** A clean, simple design beats an exact match to existing pins. The default for every phase is *same information*: same
  error code, diagnosis facts and next steps, with wording free. The plan pins the new text and shows before and after once, with
  no per-sentence approval. Anything else a caller would notice (a fact or next step added or dropped, an error code, a wire key
  or shape, the tool surface) is an owner decision recorded in that plan's Decision log. Amended 2026-12-15 (owner): a change toward
  "Target state" needs no decision, only a line in the plan; ask when the direction is unclear, information is lost for good, or it
  contradicts an earlier decision.
- **2026-12-15, target state (owner).** "Target state" is added and takes precedence over earlier entries. What it settles or changes:
  - Engines and services are a library any .NET application could use. This reason was not written down before.
  - Services follow the engine rule: they report facts and never name a tool. Phase 5 covers them too.
  - No Advanced or Experimental project references `Engines.Basic`. This extends layering proposal D-Q43, which covered
    `Engines.Advanced` only. The rule for new code is vertical, by area; further splits get their own roadmap.
  - `ResultErrorException` is interim. An exception taxonomy replaces the Phase 7 rename. Its scope review comes first; the order
    against the rest of Phase 5 is decided on that review (Phase 5.3).
  - `Common` stays, limited to small shared helpers, DTOs and contracts. No kernel project (closes layering proposal D-Q106).
  - The single `data` layout is the intended default; where the response is built is designed in Phase 5.4. This may replace
    envelope proposal D60, whose wrapper in the tool method let services convert one at a time (that conversion is done).
  - Tool roles and the fallback ladder are dropped (layering proposal D-Q52, D-Q63, D-Q102, D-Q113, Q97, Q98). They were never
    built, and a call to an uncallable tool already renders no hint.
  - The roadmap grows: at least two design sessions and many test edits. Accepted for a smaller blast radius and visible coupling.
- **2026-12-15, Phase 5.3 order and shape (owner; numbers in [plan_exception_taxonomy](closed/plan_exception_taxonomy.md)).** One exception
  family organized by kind of failure, with area-specific types under a kind (confirms D-Q48). The design, the rename and the 252
  inline `ResultErrorException` errors run before the rest of Phase 5; the 176 errors that pass on another call's error
  convert inside Phase 5, each with the engine area that produces them. Measured: 428 `ResultErrorException` sites, 402 in
  `Services.*`; 73% of engine and service throw sites are in files that still use `ToolCallHint`, but few lines hold both.
  Error codes: `ToolErrorCode` becomes `FailureCode` and stays in `Common`, because library exceptions carry the codes (owner, Q8 there);
  this replaces the part of envelope proposal D26 that would move it up in Phase 6. `ResultError` still moves.
- **2026-12-16, Phase 5.4 direction (owner; [plan_tool_boundary_design](plan_tool_boundary_design.md)).** Tools return the plain result
  (or throw); a wrapper around the tool function in the server's tool factory builds every response, results and thrown errors
  through one route (probe 2026-12-17: works, wire-neutral for results). Tools that act on a solution call a service; the server-control
  tools (`McpServerStatus`, `McpToolsetControl`, `McpServerControl`) and the transport handler `GetLargeResult` are part of the MCP server
  and live in the Server project (Target state, Server row, amended). The envelope, marshaller, factory and error mapping move to
  the Server side, one error mapper (the `ToolErrorMapper` in `Services.Core` goes). The pager stays in the server for now. No marker for
  plain-return tools. Order: response route, tool migration (wire-neutral), then the layout flip, rename and deletion of `default`.
- **2026-12-20, Phase 6 decomposition and related decisions (owner; plans [6a](closed/plan_common_phase6a_independent_moves.md),
  [6b](closed/plan_common_phase6b_operation_context_split.md)).**
  - Slices: 6a the independent moves; 6b the operation context split; 6c the hub files (about 122) into `Engines.Core` slices,
    after 6b; 6d the delivery move; 6e the rest of Common; 6f the SubAgent feature into `Services.SubAgent` / `Tools.SubAgent`.
    Only 6a and 6b are designed now; 6c to 6f are sketches.
  - A neutral `OperationContext` stays in `Common`, with a server companion (`ToolCallContext`).
  - In 6a, `ToolScope` is renamed `ScopeLevel` and the `ToolVocabulary` batch-item DTOs move to `Services.Basic`. The enums are
    split later: about 17 engine and Git enums to a `Common.Vocabulary` sub-namespace, about 33 service-only enums to
    `Services.Core`. `ToolOption`, `ToolOptionTag` and `SupportsBatching` are kept as they are.
  - AgentLoop stays a leaf harness (`PlanStepRunner` and many tests use it too). The sub-agent logic in `Services.SubAgent`
    reaches the loop through an interface and `Tools.SubAgent` supplies the AgentLoop implementation, so nothing at or below
    `Services.*` references AgentLoop. This keeps the runner interface of 2026-12-13 and changes who composes it.
  - Only plan 4 Slices 0 and 1 ([Steps 1-6](closed/plan_tool_tests_to_services.md), done 2026-12-21) gate the 6d delivery move. Plan 4 moved only 6 test
    files; its retarget half ([codemod](closed/plan_tool_tests_codemod_retarget.md), done 2026-12-21) moved 152 more.
  - 6b keeps most of `CallGuards` in `Common`, an accepted deviation from the planned move to `Server` (6b plan, D8).

## Execution rules

- This doc is the index. Each item below is designed as its own plan or proposal (`plan-design`), run with `/implement-plan`, and closed on its own.
  Only the next two or three items carry detailed plans; a later item is planned when its gate is met, from the facts as they are then.
- When a sub-plan closes, its row in "Steps" gets the commit hashes and this doc's Status line is updated. A finding that belongs to another phase is
  added to Appendix D with its owner, not fixed in passing.
- Split plans follow [reference_splitting_functionality_out_of_common.md](../references/reference_splitting_functionality_out_of_common.md). Layering
  plans follow the Phase 3 proposal once it is approved; until then no plan adds engine-side wording helpers or passes a callable check into an engine.
- A parked or draft doc listed in Appendix C under "reshape" is not run as written.
- **Keep the carrier inventory current.** [finding_per_area_data_carrier_variants.md](../findings/finding_per_area_data_carrier_variants.md) lists
  every way data, errors and next-step text travel from engine to wire, per area, with `file:line`. A session that closes a phase or plan, or that
  adds, converts or removes a carrier (a `Facts` channel, a catch that builds a `ResultError`, a hand-set `Hints`, a free-text DTO field), updates that
  finding in the same commit: move a converted variant to its "already follow the target route" table, refresh moved anchors, and re-count the
  catch-site sizing list. Phases 4.1e step 7, 4.2, 4.2b and each Phase 5 plan are the main updaters; the Phase 5 shared builders are the largest
  open row. Do not leave it for the next backfill.

## Steps

### Phase 0.1 - Git namespace rename
- Doc: [plan_rename_git_project_namespaces.md](closed/plan_rename_git_project_namespaces.md) (IMPLEMENTED 2026-11-27, commits c2b3acb9, fdd7a862, cc147f9e, 1a7f3b1f).
- Depends on: none
- Effect: text-neutral.
- Change: `ChangeNamespace` to `RoslynSentinel.Git` and `RoslynSentinel.Git.Worktrees`; folder `GitWorktree/` -> `Worktrees/`.
- Done when: that plan is in `plans/closed/`.
- Done: one `ChangeNamespace` call rewrote 144 files / 1,866 references exactly as its dry run said (first real use of the tool); parent folder
  first, sub-namespace folder second worked (8 files / 19 references); full run `cc147f9e-20261127-004211-40584`: 12,633 tests, 0 failures. Tool
  findings: the dry-run note names a `returnDiff` parameter the tool rejects; a folder `MoveFile` leaves the emptied source folder on disk (both in
  INBOX).
- Effort: M

### Phase 0.2 - Agent-loop support files leave Common
- DROPPED 2026-11-27 (owner, Q45). Grounding contradicted the premise: `PromptTokenEstimator` is used by `Common/LmStudioClient.cs:90-91`, and
  `ErrorPolicyDocument` is shared by AgentLoop and the `Server.Advanced` error-policy filter, so moving it to AgentLoop would make that filter depend
  on the agent-loop project. Both files are placed in Phase 6 (the LLM-client group and the error-policy group).

### Phase 0.3 - Doc hygiene
- Doc: [plan_roadmap_phase_0_3_doc_cleanup.md](closed/plan_roadmap_phase_0_3_doc_cleanup.md) (IMPLEMENTED 2026-12-20).
- Done: 2026-12-20 (9bc65f4cc..c264de076). The error-code leftovers are one line in the typed-exceptions
  proposal plus a parked TODO.md entry; the unowned INBOX lines and the architecture-map line were already handled.
- Depends on: none
- Effect: text-neutral.
- Change: close `plan_prebuild_and_idle_stale_server_restart.md` (built; one observation left); fold `plan_error_codes_follow_cause.md` into
  `proposal_throw_typed_exceptions_not_failure_results.md`; give the untracked docs TODO.md lines (Appendix C, "untracked"); triage the unowned INBOX
  lines of Appendix D; correct the stale lines named there.
- Done when: every doc in Appendix C has a TODO.md line or is closed.
- Effort: S

### Phase 1 - Nightly full test run
- Doc: [plan_nightly_full_test_run.md](closed/plan_nightly_full_test_run.md) (IMPLEMENTED 2026-11-27, commits f788e25f, 6adc2df2, b8c73e76; live run passed in 1,909 s; replaces the superseded
  `plans/closed/plan_full_suite_nightly_and_debt_check.md`). Related, not part of it: [plan_full_suite_nightly_and_tail_shard.md](closed/plan_full_suite_nightly_and_tail_shard.md)
  (run speed, PARKED pending a CPU/disk measurement), [plan_shorten_verification_loop.md](closed/plan_shorten_verification_loop.md) (CLOSED 2026-12-07,
  no affected-test selection), [plan_in_memory_test_tier_for_battery.md](closed/plan_in_memory_test_tier_for_battery.md) (dormant).
- Depends on: none. It sets no gate: the plan changes no marker or `FullTestMarkerStore` text, so Phase 4.2 does not wait for it.
- Effect: behaviour-changing (a scheduled task runs the full suite daily; a SessionStart line appears when the last run was red, incomplete or
  missed). No area selection at task end: that stays parked with the speed plan.
- Change: scripts only (result helper, nightly script and task registration, SessionStart hook) and one live run; separately, decide whether
  the in-memory tier's leftover `RunTestTests`/`BuildEngineTests` items are finished or dropped before Phase 4.3 moves those fixtures.
- Done when: the nightly plan is in `plans/closed/` (done) and the owner has registered the task (done; checked 2026-12-08).
- Effort: S

### Phase 2 - First mechanical split out of Common: SnippetMatching into a new Engines.Core
- Doc: [plan_move_snippet_matching_into_engines_core.md](closed/plan_move_snippet_matching_into_engines_core.md) (APPROVED 2026-11-27, readiness
  review clean at 9bfab1e7; dispatched).
- Depends on: Phase 0.1 (so the first real `ChangeNamespace` result is known).
- Effect: text-neutral.
- Change: create `RoslynSentinel.Engines.Core` (Q42; above Common, below both engine flavors) and move 17 files (`SnippetMatching/` plus
  `SnippetMatchOutcome`, `SnippetSpan`; `LineBlockAligner` and three data records stay in Common; the tests stay in `RoslynSentinel.Tests`). Two uses to cut first: `ToolException.cs` -> `SnippetFailureDetail`, and one edit-application file ->
  `LineBlockAligner`. First real use of the multi-file `MoveFile` on production code. It carries its own inversion with it (10 exception
  constructions and 2 `ToolCallHint` uses in `SnippetErrorFormatter`), recorded for Phase 5.
- Done when: `Build` 0 errors, test counts preserved, full run clean, plan closed.
- Effort: M

### Phase 3 - Layering design
- Doc: [proposal_engines_report_facts_tool_layer_writes_text.md](../proposals/proposal_engines_report_facts_tool_layer_writes_text.md) (APPROVED
  2026-11-29, readiness review clean at df2b36b7; the reshaped docs of Appendix C point at it). Done.
- Depends on: none (runs in parallel with Phases 0 to 2).
- Effect: design only.
- Change: settle (a) how facts travel: the engine-layer exception family, fact records on exceptions and results (Q37), the rename of the
  `ToolException` family; (b) the Core projects of Q40: what a shared tool-layer project holds, whether an `Engines.Core` exists and what goes in it,
  and whether `Engines.Advanced` keeps its reference to `Engines.Basic`; (c) the one render point (Q38) and its relation to
  `plan_shared_tool_execution_pipeline.md`'s `FromException`; (d) the vocabulary for "kind of next step" (candidate: the roles of
  `proposal_tool_role_attribute.md`); (e) the namespace convention (project-named, versus the feature sub-namespaces of
  `proposal_dto_ownership_role_lineage.md`). It then reshapes the docs marked "reshape" in Appendix C.
- Done when: the proposal is APPROVED and each reshaped doc's Status line points at it.
- Effort: DS

### Phase 4.0 - Namespace-first pilot on the hint machinery
- Doc: [plan_namespace_first_pilot_hint_machinery.md](closed/plan_namespace_first_pilot_hint_machinery.md) (IMPLEMENTED 2026-11-29; readiness review
  clean at 06fc275f; 11 steps).
- Depends on: Phase 3
- Effect: text-neutral.
- Change: `ToolCallHint` and the signature catalog take their `RoslynSentinel.Services.Core.<Area>` namespace while still in Common; a `using` of it
  below the `Services` layer is then a visible violation, and the later project move rewrites no references. The other roles of Common are decided
  after the pilot. `ToolErrorMapper` is split out of `ToolException.cs`: `ToResultError` and `ToErrorMessage` take the `Services.Core` namespace,
  `ToStructuredDetail` stays in `Common` as a kernel helper (D-Q38, D-Q111). The layering line gains the `Services` layer (`Common` <- `Git` <-
  `Engines.*` <- `Services.*` <- `Tools.*` <- `Server.*`, D-Q49); the CLAUDE.md wording changes in the plan that creates the `Services.Core` project.
- Done when: the pilot namespaces exist, `ToolErrorMapper` has its own file, and the build is clean.
- Done: 2026-11-29, commits 16c5ee31 (Step 2), 277db5d8 (3), 8fe1a147 (4), 122212ab (5), c5cd1b93 (6), 371aaac3 (7), 2dfec7e9 (8),
  2cf3fb2a (9). Ratchet baseline `docs/known-services-namespace-users.txt`: 65 below-layer files.
- Effort: S

### Phase 4.0b - Common family namespace sweep (layering proposal, D-Q91)
- Status 2026-12-01: DONE for the easy and medium families (18 families moved, 312 -> 155 files still in the root namespace, listed in `docs/known-common-root-namespace-files.txt`); the remaining sweep is the hub plan (to be written after Phase 4.1 and PWM P1) and Phase 6. Appendix B counts are superseded by the map's totals.
- Doc: [plan_common_family_namespace_sweep.md](closed/plan_common_family_namespace_sweep.md) (APPROVED 2026-12-01, readiness review clean at dc2b9343; 16 steps) sweeps the easy and medium families with the map [reference_common_family_map.md](../references/reference_common_family_map.md). The hub families (Workspace manager and contracts, result envelope, edit application, operation ledger, not-found, plus error vocabulary, lookup, call context) go to a second plan after Phase 4.1 and PWM P1 (D-Q3, D-Q19); the result envelope family also waits for the Phase 4.1e proposal, which reshapes those files; the tool-layer families (65 files) wait for Phase 6 (D-Q18). The `ChangeNamespace` extension-call-site fix this needed is commit dc2b9343.
- Hub plan: [plan_common_hub_family_namespace_sweep.md](closed/plan_common_hub_family_namespace_sweep.md) (IMPLEMENTED 2026-12-13,
  75dbe876..9ede3f6c; 10 steps). It ran after the Phase 4.3 move (owner, 2026-12-12) and supersedes the hub-family list and the PWM P1
  gate in the two entries above. 61 files stay in the root namespace.
- Depends on: Phase 4.0 (proves the namespace-first route); the hub sweep also on the Phase 4.3 move
- Effect: text-neutral.
- Change: first a family map (each `Common` file to its family, from Appendix B) as a reference doc; then one slice per family, easiest first
  (pure data, line endings, child process and paths): split multi-concept files (`MoveType`), one `ChangeNamespace` (folder move first where
  the family is not folder-aligned), check full type names used as strings, `HOLD` per slice. No global `<Using>` for a family namespace.
- Done when: every `Common` file sits in a family namespace; the `using` lines feed Phase 6 planning. Partly met 2026-12-01: 18 families moved
  (commits 98df24d4..f2e87011, plan closed e45803e1); 155 files stay in the root namespace for the hub plan and Phase 6.
- Effort: M to L (one slice per family)

### Phase 4.1 - Pilot: the docs engine
- Doc: [plan_services_docs_engine_pilot.md](closed/plan_services_docs_engine_pilot.md). Status: DONE 2026-12-02 (17 step rows, commits 5916cd5e..e45fac07; the wire-text policy clauses were dropped in the last slice; live check on a test instance passed).
- Depends on: Phase 3, Phase 4.0
- Effect: text-neutral (wire text unchanged; it is written one layer up).
- Change: first, full-sentence pins through `DocumentationTools` against today's text (no tool-level pin exists, Q73); then
  `DocumentationTools` gets its `DocumentationService` (slice 1 of D-Q85, one `ExtractClassWithForwarders` call); then `DocTrailerEngine` (3 hint
  sites at `:313`, `:407`, `:813` (HEAD 19fafd59), no throws, one consumer) reports facts and the `Services` layer writes the text (results implement
  `IHasEngineHints` with `HintsRendered`, D-Q109, D-Q121; a shared result builder in `Services.Core` replaces `DocumentationTools.ToToolResult`
  and calls each type's `ApplyHints`, D-Q117, D-Q118); then a defect slice for the pilot's policy wording ("then correct the ID" `:313`, "then retry with the exact ID"
  `:407`, D-Q55). Proves the pattern and creates the shared tool-layer homes, `RoslynSentinel.Services.Core` and `RoslynSentinel.Services.Basic`
  (D-Q79, D-Q49, D-Q66), on the smallest area.
- Done when: golden pins through the tool unchanged by the move slice; no `ToolCallHint` and no bare tool name in `DocTrailerEngine`
  (`DocumentationTools`/`DocumentationService` may still name tools); `DocumentationTools.ToToolResult` replaced by the shared result builder;
  the pilot's results carry `HintsRendered`, and the applier-coverage, `SuccessData`-check and serialization-guard tests pass (D-Q122,
  D-Q124, D-Q125).
- Effort: S

### Phase 4.1b - Pilot: the exception channel (layering proposal, D-Q67)
- Doc: [plan_services_exception_channel_pilot.md](closed/plan_services_exception_channel_pilot.md) (APPROVED 2026-12-02, readiness review clean at 83e8ba30; 10 step rows). Status: DONE and closed 2026-12-02 (close commit e608373b; code Steps 1-6: a3c3100b, ab244125, 6135a6a8, 8d688c5f, 60fdff25, 6120371a, 01ca0a91, 0feab836, aee5ea57); Step 7 docs ea7dfad3; closing full run at aee5ea57: only the 5 failures that predate the plan. Route list: [reference_exception_wire_routes.md](../references/reference_exception_wire_routes.md). Plan changes to the text below: a render-less kernel stays in `Common` (`ToolErrorDetail`) instead of cutting the 2 `ValidateAndApplyService` callers by rethrow (D-Q3); no wrapping constructors exist, so D-Q110's copy rule applies per re-throw site in Phase 5 (D-Q5); the converted site is `ThreadSafetyEngine.cs:131`.
- Depends on: Phase 4.1
- Effect: text-neutral.
- Change (original wording; the Status line above records where the plan departed from it): first an inventory of every route from an exception to wire text (`ToResultError`, `ToErrorMessage`, `BatchEditFailure` per-item
  messages); each renders hints or is listed as an accepted gap (D-Q111). `ToResultError` and `ToErrorMessage` move to `Services.Core` and gain the
  render step (D-Q38; cut the 2 `Common` callers in `ValidateAndApplyHelper` first); the exception base gains the `init` `EngineHints`
  property, wrapping constructors copy it (D-Q110); the server sets the `Services.Core` render context per call beside `ToolCallContext` (D-Q99);
  discovery covers exception facts (D-Q61); one exception site from a tier-1 area is converted end to end.
- Done when: pins through the tool unchanged; the converted site carries a fact, not tool text. Met in code 2026-12-02: the pin was added before
  the change (a3c3100b) and `ThreadSafetyEngine.cs:128-133` throws a `ThreadSafetyHint` fact (aee5ea57).
- Effort: S to M

### Phase 4.1r - Hints render in one layer above the tools (owner, 2026-12-03)
- Doc: [plan_render_hints_at_top_layer.md](closed/plan_render_hints_at_top_layer.md) (APPROVED 2026-12-03; DONE 2026-12-04, Steps 1a-10;
  d3a36706 to 3760249e).
- Depends on: Phase 4.1b (met 2026-12-02).
- Effect: text-neutral until the flip (9899f012), which moved the `IdNotFound` next step into the envelope's `hints` and gave the
  thread-safety sentence the `Next:` form (plan D37, D39, D40); mode `off` shows no hint sentences (accepted).
- Change: new project `RoslynSentinel.Rendering` between `Tools.*` and `Server.*`; results render in a decorating `IToolResultMarshaller`,
  exceptions in `CallToolFailureHandler`, with the active surface passed explicitly; caught and folded errors carry facts on a
  wire-ignored list on `ResultError`; `HintRenderContext` and the render steps in `ToolErrorMapper` and `ToolResultBuilder` go; the
  docs and thread-safety renderers move; the typed `<Tool>CallArgs` mechanism and its catalog test are built.
- Done when: to be set by the plan.
- Effort: M to L

### Phase 4.1c - Git hints converge onto the fact channel (layering proposal, D-Q101)
- Doc: [plan_git_hints_onto_fact_channel.md](closed/plan_git_hints_onto_fact_channel.md) (IMPLEMENTED 2026-12-05, last code 751170d5).
- Depends on: Phase 4.1r; must finish before Phase 5 ends.
- Effect: same information, not identical text (owner, 2026-12-03); new Git goldens pin the new text.
- Change: `GitHint` implements `IEngineHint` and becomes public; keys name situations; the inline `[[hint:Key]]` tokens and the slot map
  (`GitHintKeySlots`) are removed, so the engine writes the diagnosis and the renderer in `RoslynSentinel.Rendering` writes whole
  next-step sentences through `GitCallArgs`, `GitRemoteCallArgs` and `LoadSolutionCallArgs`; the bare tool names in
  `GitEngine.DetectDecodeCorruption` (`:1983-1984, 1999`) go. 49 keys today, not about 25.
- Done when: no direct `ToolCallHint.Call` with a tool literal in the Git renderers; no bare tool name in `Git`; every hint site carries
  the same information, shown in a before/after table; goldens updated.
- Effort: M

### Phase 4.1e - Result envelope: services return domain results, one owner per field (owner, 2026-12-04, reordered 2026-12-06)
- Doc: [proposal_result_envelope_ownership_and_flat_wire.md](../proposals/proposal_result_envelope_ownership_and_flat_wire.md)
  (APPROVED 2026-12-06; D1-D62, order in its section 5). Why this order:
  [finding_result_pipeline_accreted_wire_concerns.md](../findings/closed/finding_result_pipeline_accreted_wire_concerns.md).
  Parked until step 8: [proposal_typed_response_pipeline_wire_writer.md](../proposals/closed/proposal_typed_response_pipeline_wire_writer.md).
  They take over the envelope parts of `proposal_result_status_and_code_on_the_wire.md` and `proposal_envelope_field_promotion.md`
  (both closed), `proposal_csharp15_union_types_for_tool_payloads.md` (multi-shape payloads only), the result side of
  `proposal_throw_typed_exceptions_not_failure_results.md` and `proposal_marshaller_owns_echo_and_stamps.md` (closed).
- Depends on: Phase 4.1r (met 2026-12-04), Phase 4.1c (met 2026-12-05).
- Effect: one wire change or none per step; the wire keeps `successData`/`errorData`.
- Change: one issue per step (D60): (0) golden tests of today's responses; (1) failures reported as success; (2) central
  `workspaceVersion`; (3) layering pilot, `TypePlacementService` returns DTOs and the tool method builds the envelope through
  one wrapper; (4) plain-text refusals become envelopes; (5) one `isError` rule, per tool family, including the RunTest
  status ([plan_result_envelope_status_rules.md](closed/plan_result_envelope_status_rules.md)); (6) paging hints and the other transport fields leave the services, one per change; (7) the other services
  return DTOs, smallest first; (8) decide again on the stamp filters, the typed pipeline and the single `data` slot.
- Inventory (2026-12-04, text search): 955 non-test `new SentinelCallToolResult` sites (Services.Basic 487, Tools.Advanced
  327, Tools.Experimental 116, Tools.Basic 14, Engines.Basic 9, Server.Advanced 2), 689 of them `<object>`; about 20
  overlaps between payload fields and envelope fields, 7 of which can disagree (Appendix D; D60 adds two more).
- Done when: no `Services.Basic` service builds an envelope or sets a transport field, and step 8 is decided.
- Effort: S for steps 0-4 each, M for 5, L in total for 6 and 7 (many small changes)
### Phase 4.2 - Build/RunTest extraction
- Doc: [plan_build_runtest_facts_extraction.md](closed/plan_build_runtest_facts_extraction.md) (IMPLEMENTED 2026-12-09, 20 steps; its grounding and Decision log supersede the on-hold draft's S1-S24 inventory and Q33-Q38).
- Depends on: Phase 4.1b (met 2026-12-02); ordered against `plan_stateless_http_toolset_enablement.md` Step 5 (edits `TestInstanceLauncher`; the JSON toolsets
  plan is closed, IMPLEMENTED a34141c5, so it no longer constrains the order) and the tool usage review's Step 1b (`BuildEngine.ListingCall`).
- Effect: text-neutral by default; the plan's Decision log records the owner-decided wire changes (Q4 listing sentences, Q5 zero-match and all-skipped notes, Q6 stop clause, Q23 gate-busy `structuredDetail`, Q25 stale-marker warning), under the 2026-12-08 "clean design over an exact match" objective.
- Change: the S1-S24 site table is re-derived first (it was never written down, layering proposal Q74); 24 sites in four channels (exception
  message 15, result field 5, returned string 3, finding 1) report facts; the two `isCallable` parameters leave `BuildEngine`; the Appendix D
  defects get their own slices right after the move slices (D-Q55). Text-neutral means identical output on the full surface; a restricted
  surface may switch or drop a sentence naming an uncallable tool (D-Q92).
- Done when: pins unchanged; `Search` for `ToolCallHint` and `isCallable` in the ten Build/RunTest files returns nothing.
- Effort: L

### Phase 4.2b - Build/RunTest DTOs without the two envelope slots (Phase 4.1e step 5)
- Doc: [plan_build_runtest_result_dtos.md](closed/plan_build_runtest_result_dtos.md) (IMPLEMENTED 2026-12-12, 10 steps; its
  Decision log supersedes the Change, Effect and Effort lines below, which it widens to saved run files, effort L). It is
  the Build/RunTest DTO part of Phase 4.1e step 5. The `isError` rule, the top-level `errorCode` (proposal item 73) and
  the RunTest status are in [plan_result_envelope_status_rules.md](closed/plan_result_envelope_status_rules.md).
- Depends on: Phase 4.1e step 5 plan, Phase 4.2. Preferred before Phase 4.3, so the moved project carries its final
  DTOs; not a gate on 4.3.
- Effect: same information (wire shape of Build and RunTest changes; new goldens pin it).
- Change: `BuildResult` and `TestRunResult` carry their own failure data (outcome, code, message, partial errors or results),
  so the envelope no longer has `SuccessData` and `ErrorData` both set (`WorkspaceBuildTestService.cs:481`, `:557`). The
  text that Build repeats in `errorData.message`, `statusMessage` and
  `detail` appears once.
- Done when: no Build or RunTest path sets both slots; goldens updated.
- Effort: M

### Phase 4.3 - Build/RunTest move
- Doc: [plan_isolate_build_test_area_into_own_project.md](closed/plan_isolate_build_test_area_into_own_project.md) (IMPLEMENTED 2026-12-13, 9 steps).
- Depends on: Phase 4.2, Phase 0.1
- Effect: text-neutral.
- Change: `RoslynSentinel.Engines.BuildTest`, mechanical route of the splitting reference; its test project is the existing
  `RoslynSentinel.Tests.Tools.Basic.BuildRunTest` (owner, 2026-12-12).
- Done when: counts rule satisfied, full run clean (the nightly run of Phase 1 covers the new projects; no area selection exists, it is parked).
- Effort: M

### Phase 5 - Shared text builders, then engine areas by tier
- Doc: several plans, written one at a time after Phase 4.2.
- Tail: [plan_phase5_tail_hint_gap_reasons.md](closed/plan_phase5_tail_hint_gap_reasons.md) (IMPLEMENTED 2026-12-21).
- Depends on: Phase 3; each plan on the previous one's result.
- Effect: same information (Decision, 2026-12-14).
- Change: first the shared builders (`FileNotFoundMessage`/`RequireDocument`, `DeclarationNotFoundDetail`, `SnippetErrorFormatter`, the
  callable-check channel), then the concentrated files of Appendix A. No file is broken up first: converting about 20 lines in a 6,000-line file
  does not need it. A shared builder that no `Common` code calls moves to `Engines.Core` before it is converted, so its facts are born outside
  `Common` (layering proposal D-Q107). `RequireDocument` does not qualify: its throw point `DocumentLookupResult.GetDocumentOrThrow` has
  `Common` callers, so it is converted in place. Added 2026-12-10 (owner, resolver plan 4 Q23): `Rendering` (the tool layer until then) renders one ready
  retry call per `AmbiguousCandidate` row from the checked selector values engines attach (for the calling tool, or an orienting
  `ReadFile` call when no selector fits). Built for the shared lookups by resolver plan 4 (Q37, done 2026-12-11,
  [plan_resolver_reads_and_ratchet](./closed/plan_resolver_reads_and_ratchet.md)): engines attach `CandidateSelection` values,
  `CandidateCallRenderer` (`RoslynSentinel.Rendering` since area plan 1) renders the call and the automatic-pick note. Left to Phase 5:
  ready-call rendering for refusal paths that plan did not touch, the resolution trace for engine lookups outside the shared
  ones, and a wire trace-detail knob (plan 4 Q29, deferred). Also absorbed 2026-12-10 (owner, resolver plan 4 Q27):
  the about 60 silent-empty lookups that return `[]` or null for an unresolved target
  ([proposal_throw_typed_exceptions_not_failure_results](../proposals/proposal_throw_typed_exceptions_not_failure_results.md), S2
  survey; rule: not found throws, found may be empty), and a redesign of
  [plan_central_engine_throw_and_lookup_helpers](./closed/plan_central_engine_throw_and_lookup_helpers.md) on the shared lookups plan 4
  leaves in `Engines.Core` (`SyntaxTargetResolver`, `NameTargetLookup`, `TypeNameLookup`).
- Done when: no `ToolCallHint` use and no callable check in `Engines.*`, `Git` and `Services.*`; in `Common` only the tool-layer code that
  Phase 6 moves still names tools (for example `AppliedChangeSummary.Note`, D-Q54); candidate retry calls render in `Rendering`; the strict
  dead-end test of Phase 5.0 passes with a reason on every baseline line (owner review done 2026-12-21); no Advanced or Experimental project references `Engines.Basic` (`Server.Advanced`, the host, still references the Basic projects and is outside `FlavorReferenceRatchetTests`; shared code goes to its area's project,
  or to `Engines.Core` when several areas use it; a Basic engine member that Advanced still needs sits behind an
  interface in `Engines.Core`); no `ResultErrorException` in `Services.*` or `Engines.*`
  (moved here from Phase 5.3). `EngineError` is already folded into the exception family (Phase 5.3, 2026-12-16, 53116f480).
- Exception work left for this phase (measured at the end of Phase 5.3, 2026-12-16; resolved by area plans 0-8, 6 sites left on 2026-12-20): 187 `new ResultErrorException` sites in 30 product
  files, held by `ResultErrorExceptionRatchetTests` against `docs/known-result-error-exceptions.txt` (top files:
  `AdvancedRefactoringService` 29, `RefactoringStructuralService` 24, `WholeFileWriteService` 21, `WorkspaceFileEditService` 21). They pass on an
  error another call returned, and each converts to a family exception together with the engine area that produces it. 18 of them re-raise a
  code or data taken from another result (`RefactoringToolHelpers` x3, `RefactoringStructuralService` x3, `IntelligenceService` x2,
  `SymbolNavigationService` x2, `CoreRefactoringService` x2, one each in `AsyncifyService`, `AdvancedRefactoringService`,
  `RefactoringSignatureService`, `QualifyCrefsService`, `TestCategoryTaggingService`, `WorkspaceFileEditService`). `ResultUnwrapEngine` still
  writes `ResultErrorException` into converted code (`// TODO:` at the site). Lower the baseline file as counts fall.
- Effort: L (nine area plans, re-estimated 2026-12-18).
- **Area plans, in order** (owner, 2026-12-18, [navigation plan](closed/plan_navigation_typed_facts.md), Q1). Basic tools come first, and types change project only
  after their text is converted. Each area also converts its own lookups that return `[]` or null for a named target that does not exist.

  | # | Area plan | Hint lines | `ResultErrorException` | Effort | Waits for |
  | --- | --- | --- | --- | --- | --- |
  | 0 | Navigation ([plan](closed/plan_navigation_typed_facts.md)) | done 2026-12-19 | done | L | PWM follow-up |
  | 1 | Workspace, `SolutionNotLoadedMessage`, docs, build and Git leftovers, `CandidateCallRenderer` to `Rendering` ([plan](closed/plan_workspace_leftovers_typed_facts.md); also converted both `ProjectAdmin` services, taken from area 5: 10 hint lines, 5 `ResultErrorException`) | done 2026-12-19 | done | L | navigation's first slice, PWM follow-up |
  | 2 | Edit validation and file edits ([plan](closed/plan_edit_validation_and_file_edits_typed_facts.md); scope files now hold 0 hint lines and 0 `ResultErrorException`, from 32 and 45) | done 2026-12-19 | done | L | navigation, PWM follow-up |
  | 3 | Member, declaration and semantic edits (with `MemberRefactoringNotFound`) ([plan](closed/plan_member_and_semantic_edits_typed_facts.md), 16 steps; its file list replaced the counts here: `RefactoringSignatureService`, `SignatureEditEngine` and `MemberSelection` move to area 4, `RefactoringToolHelpers`, `MultiVariableFieldGuard` and the shared lookups to area 6) | done 2026-12-19 | done | L | 2 |
  | 4 | Move, signature, extraction, rename ([plan](closed/plan_move_signature_rename_typed_facts.md), 11 steps; its file list replaced the counts here: `MemberMoveEngine`, `ChangeSignatureEngine`, `ChangeSignatureWrapper`, `SignatureEditEngine`, `MemberSelection`, `ChangeSignaturePrimaryConstructor`, `CoreRefactoringService`, `RefactoringSignatureService`, `RenameSymbolMessages`; `QualifyCrefsService` and `TestCategoryTaggingService` with their reports moved here and are converted); the `SemanticRefactoringEngine`, `StaticConversionEngine` and `ThreadSafetyEngine` hint lines go to area 7 | done 2026-12-20 | done | M | 2, 3 (met) |
  | 5 | Type files, project structure, project admin ([plan](closed/plan_type_files_and_project_structure_typed_facts.md), 6 steps): all of `BasicRefactoringEngine` (owner, 2026-12-19, so row 4 does not take its lines) and `SolutionStructureEngine`, plus the `MoveType` and move-preview members in `Services.Advanced`; `SemanticRefactoringEngine`, `StaticConversionEngine` and `ThreadSafetyEngine` hold no line of this area; counts re-measured 2026-12-19 | done 2026-12-20 | done | M | 2, 3 |
  | 6 | Shared lookup and throw helpers (redesign of `plan_central_engine_throw_and_lookup_helpers`; from area 3: `RefactoringToolHelpers`, `DeclarationNotFound` with its member-view container retry, `MultiVariableFieldGuard`, the narrowing sentence in `NameTargetLookup`), one plan with area plan 7: [plan](closed/plan_lookup_helpers_and_advanced_typed_facts.md) | done 2026-12-20 | done | M | 2 to 5 |
  | 7 | Advanced engines and services (plus the hint lines of `SemanticRefactoringEngine`, `StaticConversionEngine` and `ThreadSafetyEngine`): the plan in row 6 | done 2026-12-20 | done | L | 2, 6 |
  | 8 | Remove the `Engines.Basic` references (with `Engines.BuildTest`): [plan](closed/plan_remove_engines_basic_references.md) | done 2026-12-20 | done | M | 2 to 5, the planned Analysis project |

  Re-measured 2026-12-19 after area plan 0 (text search, all lines, `bin`/`obj` excluded): `ToolCallHint` lines are 138 in `Engines.*` (Basic 102,
  Advanced 16, Core 12, Core.Workspace 8) and 96 in `Services.*` (Basic 63, Advanced 33), down from about 160 and 120; `new ResultErrorException`
  lines are 3 in `Engines.*` and 170 in `Services.*` (Basic 114, Advanced 56). The product-wide ratchet baseline (`docs/known-result-error-exceptions.txt`)
  is 181 sites, down from 187. `ServiceToolNameRatchetTests` now holds the `Services.*` uses of `ToolCallHint` and `ActiveToolSurface`
  (`docs/known-service-tool-names.txt`, 118 identifier uses in 25 files; shrink-only).

  After area plan 2 (2026-12-19): the result-error baseline is 126 sites, the service tool-name baseline 62 uses, and the new
  `EngineToolNameRatchetTests` holds 144 uses in `Engines.*`, `Common` and `Git` (`docs/known-engine-tool-names.txt`; shrink-only).

  After area plan 3 (2026-12-19): the result-error baseline is 90 sites and the service tool-name baseline 47 uses.

  After area plan 5 (2026-12-20): the result-error baseline is 87 sites, the service tool-name baseline 46 uses and the engine
  tool-name baseline 68 uses.

  After area plan 4 (2026-12-20): the result-error baseline is 63 sites, the service tool-name baseline 35 uses and the engine
  tool-name baseline 41 uses.

  After area plans 6 and 7 (2026-12-20): the result-error baseline is 6 sites (`ServerControlTools` 4, `LargeResultReader` 1,
  `GenerationTools` 1; none in `Engines.*` or `Services.*`), the service tool-name baseline 0 and the engine tool-name baseline 16,
  all tool-layer code in `Common` that Phase 6 moves. After area plan 8 (2026-12-20) no Advanced or Experimental project
  references a Basic project (`FlavorReferenceRatchetTests`). Strict dead-end test: owner review done 2026-12-21. Typed-data gaps are grouped by theme in the otherData item of
  [TODO.md](../TODO.md), where other leftovers are one line.

  Counts: text survey of 2026-12-18, non-comment lines; efforts are estimates. `BatchFailureMessage` has no hint left. `Engines.BuildTest` also
  references `Engines.Basic` (area plan 8). Follow the contract of the navigation plan: facts with renderers first, then one area per step, then the ratchet.

### Phase 5.0 - Dead-end checks (layering proposal, group 6)
- Doc: [plan_dead_end_checks.md](closed/plan_dead_end_checks.md) (IMPLEMENTED 2026-12-16; settles Q93-Q96 of the layering proposal).
- Depends on: Phase 5.3 closed (the plan uses its exception names). R8 is fixed (e622f7cb, b4661b98), not a dependency.
- Effect: behaviour-changing: a generic not-found fallback hint (`Search` for symbols, the `ListAll`/`ListSolutionItems` ladder for
  files) on not-found errors with no specific hint, and `McpServerStatus` `toolSurface.hintGaps`; gaps logged.
- Change (decided 2026-12-16): no emitter map; a full-surface test over every fact key with in-code pending markers
  (`NextSteps.Pending`) as the single list of known gaps and a generated `docs/generated/hint_gaps.md`; a shared-facts test on seven
  primary toolsets with a shrink-only baseline; gap classification in `FactRenderDispatcher`; the shared fact `TargetNotFoundHint`
  as the fallback; the shared-facts check at startup and on every toolset change. Fact-key enum literals (Q97) stay dropped.
- Done when: the plan's T1, T2 and T3 pass and the remaining markers in `docs/generated/hint_gaps.md` are documented.
- Effort: M

### Phase 5.1 - Remaining Basic tools get an `*Service` (D-Q85)
- Doc: one plan per slice or a pair of slices, written when its slice is next.
- Depends on: none for slice 2; slice 4 on slice 3. Slice 1 is part of Phase 4.1.
- Effect: text-neutral.
- Change: slice 2 `NamedArgumentsTools`, `SemanticFindReplaceTools` (one `ExtractClassWithForwarders` call each); slice 3 a tool-fix plan for
  the three `ExtractClassWithForwarders` INBOX defects of 2026-11-28 (escaped `@` names, wrapper-field collision, a warning for every duplicated
  companion); slice 4 `GitTools`, `GitRemoteTools`, `WholeFileWriteTools` (rule for the test seam `BetweenEdgeGateAndApply`); slice 5
  `CoreRefactoringTools` (several constructors). New classes stay in `Tools.Basic`, built with `new` in the wrapper's constructor; `AdminTools`
  waits for Phase 6 (`ServerStatusTools` and `ToolsetControlTools` moved to `Server.Advanced/ServerControl/`, 2026-12-19).
- Done when: every Basic tool class except the three named forwards to an `*Service`.
- Status: slice 2 done (`NamedArgumentsService`, `SemanticFindReplaceService`); slice 3 done (escaped parameter names, wrapper-field collision handled by
  a fresh field name (`_target_` plus 8 random characters) with a `WrapperFieldRenamed` warning, duplicated-companion warnings for properties and cref-only private helpers). Left from slice 3, in INBOX:
  escaped method and type-parameter names. The `[Produces]` copy is fixed by the new `stripAttributes` parameter.
  Slice 4 done (`GitService`, `GitRemoteService`, `WholeFileWriteService`); test-seam rule: `BetweenEdgeGateAndApply` stays on the wrapper as a pass-through
  to the Service property. Slice 5 done: the unused `(IWorkspaceManager)` constructor of `CoreRefactoringTools` was deleted, then
  `CoreRefactoringService` was extracted with `stripAttributes`; the public static `IsRefusalThatMustNotBeMasked` lives on the Service only (its one test
  caller moved). Phase 5.1 is complete.
- Effort: M

### Phase 5.2 - The Basic `*Service` classes move to `RoslynSentinel.Services.Basic` (D-Q79, D-Q49)
- Doc: [plan_move_basic_services_into_services_basic.md](closed/plan_move_basic_services_into_services_basic.md) (IMPLEMENTED 2026-12-03; 7d2bf181, b4348d60, a4a41ff8, 222195d2 and earlier steps).
- Depends on: Phase 4.1, Phase 5.1 (both met 2026-12-02)
- Effect: text-neutral.
- Change: the 20 Basic `*Service` classes and their 15 helper files move into seven area sub-namespaces of `Services.Basic`, after the upward
  dependencies on tool files are removed. Runs before Phases 4.1c and 4.2 (owner, 2026-12-02).
- Done when: `Tools.Basic` holds only tool classes, their wiring and types only tools use; a guard test keeps `*Service` types out.
- Effort: M

### Phase 5.2b - Service tests move to `*Service` test projects (owner, 2026-12-02)
- Doc: [plan](closed/plan_service_tests_into_service_projects.md) (done 2026-12-24).
- Depends on: Phase 5.2
- Effect: text-neutral (tests only).
- Change: tests in the `*Tools` test projects that call a `*Service` directly move into new `*Service` test projects. Measured 2026-12-02 (tests
  that call a service only): `Tests.Tools.Basic` 31 files / 311 tests, `Tests.Git` 7 / 171, `Tests` 1 / 6; files that also use a tool class
  need a per-file decision.
- Progress 2026-12-10: `Tests.Services.Basic` (37 files, 295 test attribute lines) and an empty `Tests.Services.Advanced` created.
  Left: tests that reach a service through a forwarding tool class and need per-line retargeting (no tool retargets
  instance-method calls to another type), `SemanticFindReplaceConstructionTests` (uses the `Tests.Tools.Basic` helper
  `ContosoOrdersInMemory`), and the `Tests.Git` files. The Advanced service tests that still sit in the `*Tools`
  test projects also move into `Tests.Services.Advanced` (project exists, empty). Since the 2026-12-17 tool boundary
  design this is carried by its plan 4 (tests to services, merges 5.2b, [outline](plan_tool_boundary_design.md)); TODO.md
  tracks it in the "Tool boundary plan 4" entries (todo review 2026-12-19, which closed the separate 5.2b entry).
- 2026-12-20: [plan 4](closed/plan_tool_tests_to_services.md) is cut to Steps 1-6 (done 2026-12-21), which moved 6 test files; this phase stayed
  open until 2026-12-24. Retargeting was done as a scripted codemod ([plan](closed/plan_tool_tests_codemod_retarget.md), 2026-12-21, 152 files).
- Effort: DS

### Phase 5.3 - Exception taxonomy: scope review, then design (owner, 2026-12-15)
- Doc: [plan_exception_taxonomy.md](closed/plan_exception_taxonomy.md) (scope review and design done 2026-12-15); it started from
  [proposal_throw_typed_exceptions_not_failure_results.md](../proposals/proposal_throw_typed_exceptions_not_failure_results.md) and
  [plan_central_engine_throw_and_lookup_helpers.md](closed/plan_central_engine_throw_and_lookup_helpers.md).
- Depends on: the shared text builders plan of Phase 5 (closed).
- Effect: five error codes fold into their kind, typed errors lose the "<tool> failed: " prefix; the full list is in the plan.
- Change: (a) scope review: inventory exceptions and throw sites per layer, with an effort estimate; the owner then decides the order
  against the rest of Phase 5, which edits many of the same sites; (b) design: one neutral base or one per layer, which kinds are
  shared, which live with their area, names that do not mention tools; (c) migrate, including `ResultErrorException`.
- Input to the design: rewrapping at a layer boundary loses details (the busy-build error lost its typed slots that way, Phase 4.2 Q23).
- Done when: every exception follows the taxonomy, and `ResultErrorException` is left only where an error is passed on from another
  result (187 sites in 30 files at the end of this phase, held by `ResultErrorExceptionRatchetTests`; resolved by area plans 0-8, 6 sites on 2026-12-20). Those convert with their engine area
  in Phase 5; the "none in `Services.*` or `Engines.*`" condition moved to the end of Phase 5.
- Effort: L

### Phase 5.4 - Tool boundary design (owner, 2026-12-15)
- Doc: [plan_tool_boundary_design.md](plan_tool_boundary_design.md) (design APPROVED 2026-12-17; its type-home table is Phase 6's input),
  with child plans [plan_tool_response_route.md](closed/plan_tool_response_route.md) and [plan_tool_migration.md](closed/plan_tool_migration.md).
- Depends on: Phase 5.3 design (what a service can throw); before the result-delivery part of Phase 6.
- Effect: design only (the child plans carry the code).
- Change: settle (a) what a tool is, now that its body is a service: a thin MCP wrapper; (b) whether the tool returns the plain result and
  the server builds the response; (c) one route for results and thrown errors, so both get path shortening and the size limit; (d) the
  default JSON layout and when today's layout is deleted; (e) which tests move to services and what stays as an MCP correctness check
  (with Phase 5.2b).
- Known size: about 140 tool methods return the envelope type, and about 3,800 test lines read `.SuccessData` or `.ErrorData`
  (measured for [plan_result_envelope_step8.md](closed/plan_result_envelope_step8.md)).
- Done when: the design is APPROVED and Phase 6 names the project for each envelope and delivery type.
- Effort: DS

### Phase 5.5 - `Services.Core` and `Tools.Core` slices of the foundation (owner, 2026-12-17, Q18a)
- Doc: [plan_services_core_tools_core_navigation.md](closed/plan_services_core_tools_core_navigation.md) (simple navigation,
  done 2026-12-21); workspace management:
  [plan_services_core_tools_core_workspace.md](closed/plan_services_core_tools_core_workspace.md) (done 2026-12-23).
- Depends on: the engine-layer Core lift (done 2026-12-17); the plan's Part B also on plan 4 Steps 1-6. Order (owner, 2026-12-20):
  Phase 5 tail and Part A, then plan 4 Steps 1-6, then Part B.
- Effect: text-neutral, except two listed wire changes in the workspace slice (5.5.2: `GetWorkspaceHealth` drops `verify`; 5.5.9:
  `DeleteUnusedSymbol` moves from toolset `workspace` to `refactor`), and the `--include-tools=WorkspaceTools` argv no longer lists the six
  workspace-management tools (they are in `WorkspaceManagementTools`).
- Change: the services and tools for workspace management and simple navigation move into `Services.Core` and `Tools.Core`,
  so each of the two capabilities is a vertical `*.Core` slice (Q18).
- Done when: set by the navigation plan for its slice; for workspace management by
  [plan_services_core_tools_core_workspace](closed/plan_services_core_tools_core_workspace.md) (done 2026-12-23): `WorkspaceManagementService`,
  `SolutionRestoreAdvisor`, `WorkspaceHealthMiscService` and their DTOs in `Services.Core`, `WorkspaceManagementTools` in `Tools.Core`.
  Done 2026-12-23 (Steps 1-7, 0b37e6b2f..a3fa1c9da): homes as listed, plus `ProjectStructureReader` in `Engines.Core`, `ProjectManagementService`
  (create project, split by folder) in `Services.Basic`, `DeleteUnusedSymbol` in `CoreRefactoringService`/`CoreRefactoringTools`.
- Note (2026-12-21): workspace management measured, not designed (navigation plan Step B7): it needs a split of
  `WorkspaceProjectManagementService`, and `WorkspaceHealthMiscService` depends on `Services.Basic.BuildTest`.
- Note (2026-12-22, owner): the workspace slice is not text-neutral: `GetWorkspaceHealth` drops `verify` (a `Get*` tool runs no build) and
  `DeleteUnusedSymbol` moves to `CoreRefactoringTools` (toolset `workspace` loses it, `refactor` gains it).
- Effort: M (workspace slice)

### Phase 6 - Rest of Common
- Doc: several plans. Slices (owner, 2026-12-20):

  | Slice | Content | State and preconditions |
  | --- | --- | --- |
  | 6a | Independent moves out of `Common` ([plan](closed/plan_common_phase6a_independent_moves.md)) | done 2026-12-21 (0f85758a7..f18b7b910) |
  | 6b | Neutral `OperationContext` and the `CallGuards` split ([plan](closed/plan_common_phase6b_operation_context_split.md)) | done 2026-12-21 (c75ec765b..2e0694ca8) |
  | 6c | The movable part of the hub files into `Engines.Core` and the service projects, line-ending policy with them ([plan](closed/plan_common_phase6c_hub_families_move.md)) | done 2026-12-24 (Steps 1-7, d25d01dc4..172c204988): of 123 files 59 moved (53 to `Engines.Core`, 5 to `Services.Basic`, 1 to `Services.Core`), 64 stay (11 of them workspace interfaces), listed with their holders in `docs/known-common-hub-stayers.txt`; `Common` went from 265 to 206 files; no area projects (owner, 2026-12-23) |
  | 6d | Delivery move ([plan](closed/plan_common_phase6d_delivery_move.md)): `ToolCallContext`, `EnvelopeWire`, `ToolResultMarshaller`, paging and the tool surface to `Server.Advanced`, envelope and call-args types to `Tools.Core`, `ResultContract.cs` to a `Common` sub-namespace; the `ToolCallContext` ratchet baseline becomes empty. `WirePaths`, `WireKeys` and the other files lower layers use stay in `Common` until 6e | done 2026-12-23 |
  | 6e | The rest of Common ([plan](closed/plan_common_phase6e_rest_of_common.md)): hint types, tool attributes, error policy and telemetry up, enums to their homes, leftover moves, the "Done when" check with four interim groups left in `Common` | done 2026-12-25 (9f8ad2291..7c6151e13): `Common` went from 207 to 160 files, none in the root namespace |
  | 6f | SubAgent feature into `Services.SubAgent` / `Tools.SubAgent` ([plan](closed/plan_subagent_layering_phase6f.md)): the sub-agent logic reaches the loop through an interface and `Tools.SubAgent` supplies the AgentLoop implementation (in `SubAgent.Harness`), so nothing at or below `Services.*` references AgentLoop (a leaf harness) | done 2026-12-25 |

- **Gate note (owner, 2026-12-20):** of [plan 4](closed/plan_tool_tests_to_services.md), only Slices 0 and 1 (Steps 1-6, done 2026-12-21) gate the 6d
  delivery move. Retargeting the remaining tool callers does not gate it, and Phase 5.2b and plan 4's wider goal were closed 2026-12-24.
- Depends on: Phase 3 for the homes; Phase 5 for `ToolCallHint`.
- Effect: same information (Decision, 2026-12-14).
- Change: tool-layer code moves up (result delivery 17 files, in the shape Phase 4.1e sets; tool surface 18 files: Common no longer references the MCP SDK; hint rendering last);
  hosting pieces, migration support, line-ending policy, single-consumer DTOs and the telemetry slice move to their users. Not in this phase:
  `PersistentWorkspaceManager` was moved whole into `Engines.Workspace` ahead of it (plan_move_persistent_workspace_manager_into_own_project);
  taking it apart stays with the composition-facade proposal. `Common` stays as the small shared core; the kernel-project option
  (layering proposal D-Q106) is closed (owner, 2026-12-15). Added 2026-12-15: a neutral per-operation context replaces
  `ToolCallContext` in `Engines.*`, `Git` and `Services.*` (12 files; caller identity, edit effects, write state), and sub-agents
  leave the library layers.
  AgentLoop placement (owner, 2026-12-13, plan_result_envelope_step8 S8-D18; design not started, DS): AgentLoop is a client of the
  server but `Services.Advanced` references it (SubAgent) and it keeps namespace `RoslynSentinel.Common.AgentLoop`. Direction to
  design: `Services.Advanced` owns a small runner interface, AgentLoop implements it, `Server.Advanced` composes them; AgentLoop
  reads responses only through the client wire reader (plan 3 of Phase 4.1e step 8, D49), not through server key constants.
  The envelope family moves up with result delivery here (6d); `WireKeys` stays in `Common` until 6e re-checks its lower-layer users
  (6d plan, Decision 6d.14).
  Amended 2026-12-20 (Decision, slice 6f): the interface is owned by the sub-agent logic in `Services.SubAgent`, and
  `Tools.SubAgent`, not `Server.Advanced`, supplies the AgentLoop implementation.
- Done when: `Common` holds only what "Target state" lists for it, no longer references the MCP SDK, and nothing at or below `Services.*`
  uses `ToolCallContext` or `AgentLoop`. Checked 2026-12-25: met except for the four interim groups (row "Envelope, marshaller ..." under
  "Interim today"), so "`Common` never names a tool" is not fully met yet.
- Effort: L (several plans)

### Phase 7 - `ToolException` family rename (replaced 2026-12-15 by Phase 5.3)
- Doc: to be written after Phase 6, if still wanted.
- Depends on: Phase 6
- Effect: text-neutral (no wire pin on type names; `ErrorPolicyKindRatchetTests.cs:115-120` matches a literal).
- Change: rename the 24 classes once the family's final home is known.
- Effort: M

## Out of scope

- Splitting existing engines and tools into smaller area projects (`proposal_usage_based_core_split.md`): mostly mechanical, in its own
  roadmap after this one (owner, 2026-12-15). The vertical rule for new and moved code applies now ("Target state", Dependencies).
- Any change to DTO properties or tool schemas, except the result envelope and the Build/RunTest DTOs (Phases 4.1e and 4.2b,
  owner 2026-12-04). Wire text: see the 2026-12-14 Decision entry (same information, wording free).
- Numeric error codes (`proposal_tool_error_code_taxonomy.md` recommends against them).

## Risks and open decisions

1. **`Engines.Core` must not become a second Common** (follows Q42). Phase 2 writes its admission rule and keeps one folder and namespace per area;
   Phase 3 confirms or adjusts the rule when it settles what else goes there.
2. **Q43 (settled 2026-11-28, layering proposal D-Q43: yes, through Phase 5):** does `Engines.Advanced` stop referencing `Engines.Basic` once a shared engine project exists? (Resolved 2026-12-20 by area plans 6 to 8: no Advanced or Experimental project references `Engines.Basic`.) It used
   `DeclarationNotFoundDetail` (in `Engines.Core` since 2026-12-17), constructs `SymbolNavigationEngine` and is injected with `BasicRefactoringEngine`.
3. **Q44 (settled 2026-11-27, owner cut):** Phase 1 became the minimal nightly full run ([plan_nightly_full_test_run.md](closed/plan_nightly_full_test_run.md));
   the area watch list, marker changes and debt check were cut, so the earlier constraints (watch list names project directories, Step 1 before
   Phase 4.2) no longer apply. Area selection returns only with the parked speed plan.
4. **Q37 and Q38** (fact shape, render point): settled in the layering proposal (D-Q37, D-Q38).
5. **The order boundary** in Decision: confirmed by the owner 2026-12-07 (see the Decision entry of that date).
6. **Survey quality.** Counts are text searches; the engine survey was a light pass and the Common consumer counts can include name collisions. Each
   sub-plan re-measures its own area (rule 2.1 of the splitting reference) before it is approved.
7. **Tool-side text needs a home both tool projects can reach** (reviewer inference): `Tools.Basic` and `Tools.Advanced` cannot see each other, and the
   central call filter sits in `Server.Advanced`. Phase 3 settles it.
8. **Size.** This is months of work across many sessions. The rule that only the next items carry detailed plans is what keeps the roadmap from
   drifting; a phase whose facts have changed is re-surveyed, not run from this doc.

## Appendix A - Engine areas, easiest first (survey 2026-11-27)

Superseded 2026-12-18 by the area plan table in Phase 5; `MemberRefactoringEngine` is now `MemberEditEngine`. Kept for the record.

| Tier | Areas (throws / hint sites) |
| --- | --- |
| Clean | Git; edit-effect facts |
| 1 | Docs (0 / 3), discovery (4 / 0), move helpers (0 / 0), move-set (0 / 0), rename (0 / 0), test-category tagging (0 / 0), analysis detectors (8 / 3) |
| 2 | Build/RunTest (24 / 14), namespace and copy-and-obsolete (0 / 0, `ResultError` strings), project structure (9 / 9), semantic replace (0 / 5), MS-tool augmentation (1 / 0), code generation (28 / 4), commenting and instrumentation (11 / 1) |
| 3 | Signature change (4 / 2), edit-impact (0 / 7, takes `ActiveToolSurface`), diagnostics (0 / 3, `isToolActive`), navigation (31 / 16, stores `_isCallable`; hub) |
| 4 | Member edit (137 / 32, one 6,119-line file), `BasicRefactoringEngine` (51 / 16), syntax transforms (59 / 16), async migration (41 / 1), structural refactoring (77 / 3), modernization (78 / 5) |

Re-ranking by lines that name a tool (layering proposal, Q77; 2026-11-27): the tiers above count throws and overstate member edit,
structural refactoring and modernization. By tool-naming lines the work sits in the shared builders (`RequireDocument`/`FileNotFoundMessage`,
`DeclarationNotFoundDetail`, `SnippetErrorFormatter`) and about five files: `EditImpactAnalyzer` (7 hint calls, 13 bare names),
`MemberRefactoringEngine` (11, 9), `SymbolNavigationEngine` (11, 4), `BasicRefactoringEngine` (0, 9), `TestInstanceLauncher` (5, 0). Phase 5
plans order their areas by these counts.

Only Build/RunTest can become its own project by mechanical moves; the other areas hang off hubs (rename -> edit-impact -> diagnostics -> navigation;
the Advanced engines -> shared not-found helpers and `BasicRefactoringEngine`).

## Appendix B - Common by role (survey 2026-11-27; 308 files, 39,583 lines)

Superseded 2026-12-01: the totals are 324 files / 37,726 lines, and the family map ([reference_common_family_map.md](../references/reference_common_family_map.md)) holds the current per-family counts.

| Role | Files / lines | Belongs to | Split difficulty |
| --- | --- | --- | --- |
| Workspace manager and contracts | 21 / 5,678 | engine-like | hardest: `PersistentWorkspaceManager` implements 18 interfaces |
| Snippet matching | 18 / 3,945 | engine-like | easy: 2 inbound uses (Phase 2) |
| Edit application | 17 / 3,768 | engine-like | hard |
| Result envelope | 24 / 3,727 | contract part: kernel; delivery part (17 / 2,888): tool layer | delivery part medium: 5 inbound files |
| Operation ledger, edit attribution | 21 / 2,958 | engine-like | hard: used by 7 roles |
| Tool surface, toolsets, schema patching | 18 / 2,900 | tool layer | medium: 3 inbound uses, `ToolCallHint` -> `ToolSignatureCatalog` the hard one |
| Telemetry, call context, breakers | 16 / 2,235 | mixed | medium to hard: `ToolCallContext` used by 8 roles |
| Not-found diagnostics | 11 / 2,170 | mostly text writing | hard: 30 of Common's 62 callable-check lines; feeds about 260 engine sites |
| Configuration | 22 / 2,109 | kernel | stays |
| Server lifecycle | 13 / 1,505 | hosting | medium |
| Migration support | 12 / 1,384 | Advanced engines and tools | medium: split `BatchTypes.cs` first |
| Lookup | 12 / 1,365 | resolvers engine-like; path identity kernel | hard: 61 Common files use it |
| Pure data | 58 / 1,111 | kernel (46 of 56 types have one consumer project) | easy per type |
| Error vocabulary | 5 / 1,043 | kernel until Phase 3 | Phase 3 |
| Tool metadata, hint rendering | 14 / 799 | tool layer | last: after Phase 4.0 the baseline `docs/known-services-namespace-users.txt` lists 22 Common and 43 engine files (Engines.Advanced 11, Engines.Basic 31, Engines.Core 1) that use an `Service` namespace (mostly `ToolCallHint`) |
| Line endings | 8 / 764 | engine-like | medium |
| Tool-parameter vocabulary | 2 / 698 | tool layer (enums used by engines) | later |
| Child process, scratch, paths | 6 / 499 | kernel | stays |
| LLM client, agent-loop support | 6 / 493 | AgentLoop and the error-policy group | medium: `LmStudioClient` uses `PromptTokenEstimator`; `ErrorPolicyDocument` is shared with the server (Phase 6) |
| Build and diagnostics result model | 3 / 372 | kernel; `BuildResultProjector` -> Build/RunTest | with Phase 4.3 |
| Repo-query seam | 1 / 60 | kernel | stays |

The MCP SDK is used by 13 Common files: tool surface 9, result delivery 2, `ResponseGatedProcessExit`, `UnrecoverableBreakerAttribute`.

## Appendix C - Existing docs and where they land

| Doc | State 2026-11-27 | Lands in | Action |
| --- | --- | --- | --- |
| plans/closed/plan_rename_git_project_namespaces.md | IMPLEMENTED 2026-11-27 | 0.1 | done |
| plans/closed/plan_isolate_build_test_area_into_own_project.md | DRAFT, on hold | 4.2, 4.3 | split into two plans; 4.3 part done 2026-12-13 |
| proposals/proposal_isolate_heavy_test_areas_by_project.md | ACCEPTED, Area 1 done | 4.3; Area 3 unplaced | correct Area 2 text (pins helper and `TestProjectDetector` do not go to Common) |
| plans/closed/plan_nightly_full_test_run.md | IMPLEMENTED 2026-11-27 | 1 | done; owner registers the task |
| plans/plan_full_suite_nightly_and_tail_shard.md | PARKED (speed work, pending CPU/disk measurement) | 1 (related) | redesign as test-fixture changes in a fresh chat |
| plans/closed/plan_shorten_verification_loop.md | CLOSED 2026-12-07 | 1 | done; no affected-test selection plan; sharding stays with the parked speed plan |
| plans/closed/plan_in_memory_test_tier_for_battery.md | CLOSED 2026-12-20 | 1 | done; leftover candidates parked in TODO.md |
| plans/closed/plan_prebuild_and_idle_stale_server_restart.md | IMPLEMENTED 2026-12-20 | 0.3 | done |
| plans/closed/plan_error_codes_follow_cause.md | CLOSED 2026-12-13 | 0.3 | fold into the typed-exceptions proposal |
| proposals/proposal_throw_typed_exceptions_not_failure_results.md | IN-PROGRESS, untracked | 3 | remaining S4, S5, Q4b, Q6d, Q9 (Q6b is decided, layering proposal C3); its `SuggestedTool` payload is reshaped |
| plans/plan_shared_tool_execution_pipeline.md | DRAFT, parked | 3, then 5 | reshape: `FromException` needs a render hook; its Step 4 passes a callable check into an engine helper; its Step 16 deletes the catches |
| plans/closed/plan_central_engine_throw_and_lookup_helpers.md | SUPERSEDED 2026-12-20 (area plans 6 and 7) | 3, then 5 | reshape: helpers throw facts, wording moves to the tool layer |
| proposals/closed/proposal_tool_role_attribute.md | SUPERSEDED 2026-12-20 | 3 | done: tool roles dropped (Decision 2026-12-15) |
| plans/closed/plan_json_toolset_definitions.md (+ proposal) | IMPLEMENTED 2026-12-01 (a34141c5) | no longer ordered against 4.2 | done |
| plans/closed/plan_common_family_namespace_sweep.md | IMPLEMENTED 2026-12-01 (98df24d4..f2e87011, close e45803e1) | 4.0b | done; hub families go to a later plan |
| plans/closed/plan_services_docs_engine_pilot.md | IMPLEMENTED 2026-12-02 | 4.1 | done; the first user of the Services layer |
| plans/closed/plan_services_exception_channel_pilot.md | IMPLEMENTED 2026-12-02 (close e608373b) | 4.1b | done; 4.1c and 4.2 unblocked |
| plans/closed/plan_render_hints_at_top_layer.md | built 2026-12-04 (3760249e) | 4.1r | done |
| plans/closed/plan_git_hints_onto_fact_channel.md | IMPLEMENTED 2026-12-05 (last code 751170d5) | 4.1c | done; 4.1e and 4.2 unblocked |
| plans/closed/plan_stateless_http_toolset_enablement.md | IMPLEMENTED 2026-12-08 (70d3659f) | ordered against 4.2 | done |
| references/reference_tool_error_text_facts_options_policy.md | CURRENT | 3 | rule 2 states which layer holds the callable check |
| findings/finding_engine_layer_anonymous_and_untyped_returns.md | OPEN | 3, then 5 | `RefactoringToolHelpers` returns the tool envelope from Engines.Basic |
| proposals/proposal_dto_ownership_role_lineage.md | APPROVED, no plan, untracked | 3 (namespace convention), 6 (DTO moves) | reconcile |
| proposals/proposal_usage_based_core_split.md, findings/finding_tool_surface_usage_review.md | PARTIAL / DECISION | out of scope; Step 1b ordered against 4.2 | none |
| proposals/proposal_runtest_tests_for_members.md | PROPOSED, gated | ordered against 4.3 (`TestRunEngine`) | none |
| proposals/closed/proposal_tool_error_code_taxonomy.md | SUPERSEDED 2026-12-04 | 0.3 | done: folded into plan_render_hints_at_top_layer (Q24, D24, D25) |
| findings/finding_core_change_cost_causes_and_non_split_remedies.md | OPEN | 3 | its "one owner per idiom" remedies need a layer |
| proposals/closed/proposal_result_status_and_code_on_the_wire.md | CLOSED 2026-12-06 (superseded by 4.1e D7) | 4.1e | folded in |
| proposals/closed/proposal_envelope_field_promotion.md | CLOSED 2026-12-06 (phases 1-2 built; rest superseded) | 4.1e | folded in |
| proposals/proposal_csharp15_union_types_for_tool_payloads.md | PROPOSED 2026-11-26, needs .NET 11 / C# 15 | 4.1e | keep for multi-shape success payloads only; no success-versus-error union |
| proposals/closed/proposal_structuredcontent_rollout.md | closed 2026-09-22 (no `outputSchema`, typed DTOs kept) | 4.1e | background: the declared result type does not reach the wire |

## Appendix D - Coverage ledger (findings of the design session and their owners)

| Finding | Evidence | Owner |
| --- | --- | --- |
| Every area grew its own carrier for facts, errors and next-step text; living inventory, backfilled 2026-12-09 | [finding_per_area_data_carrier_variants.md](../findings/finding_per_area_data_carrier_variants.md) | 4.1e step 7, 4.2, 5 (each updates it when it changes a carrier; see Execution rules) |
| 24 hint sites S1-S24 in the Build/RunTest files, four channels | on-hold draft, Q34 | 4.2 |
| Q37 fact shape, Q38 render point | on-hold draft | 3 |
| Build/RunTest move decisions (names, one project, tests that move, `MsBuildPins`, DI extension, exceptions and enums that move) | on-hold draft Q3, Q5, Q7-Q9, Q29, Q31, Q32 | 4.3 |
| Message does not match its cause | `BuildEngine.cs:299` (INBOX 2026-11-27) | 4.2: fixed `3bf895ef` |
| `TestInstanceException` not-found carries no missing-target kind | `TestInstanceLauncher.cs:351, 437, 606` (INBOX) | 4.2: fixed (plan_build_runtest_facts_extraction Step 14): the three throws are `ToolNotFoundException`, kinds `TestInstance` and `BuildOutput` added to `MissingTargetKinds.UnmappedKinds` |
| Gate-busy re-wraps drop typed facts | `BuildEngine.cs:333-336`, `TestRunEngine.cs:223-226` (INBOX) | 4.2: now typed via `GateBusyDetail` (`StructuredDetail`, Steps 16-17); follow-up INBOX 2026-12-09 09:10 (own `BuildGateBusy` code, typed operation enum) |
| Same advice or hint on the wire twice | `WorkspaceBuildTestService.cs:338-343`, `:546-549` (INBOX) | 4.2: fixed `63d423a1`; the leftover (`Detail` repeated in `errorData.message`, `successData.detail`, `projectSummaries[].detail`) is under 4.2b |
| `GetWorkspaceHealth` passes no callable check | `WorkspaceHealthMiscService.cs:154-156` (INBOX) | 4.2: fixed `2a460127` (the `isCallable` parameters are gone, Step 9) |
| `SuggestedTool` set, never read | `TestInstanceLauncher.cs:533` (INBOX) | 3 |
| `BuildToolResultShapeTests` may build without the OutOfProcess tag (hypothesis) | test inventory, on-hold draft Q16 | 4.3: not borne out, its tests use `quickBuild` only (grounding 2026-12-12) |
| `EngineError`/`EngineErrorCode` live, one producer (`SymbolWireResolver`), two of five codes used; `General`, `StaleSession`, `BuildNotRun` only in test cases | `Common/EngineError.cs`; layering proposal Q71 | 5 (D-Q57: fold into the exception family) |
| `ExtractClassWithForwarders` defects: escaped `@` names dropped, wrapper-field collision untyped, partial duplicated-companion warning | INBOX 2026-11-28; layering proposal, Q85 probe 2 | 5.1 slice 3 |
| `ErrorPolicyClassifier` hand-mirrors two Git error codes | `ErrorPolicyClassifier.cs:20-21` | 3 |
| Two engines name tools unconditionally (own TODOs) | `NamedArgumentsEngine.cs:162`, `MsToolAugmentEngine.cs:1885` | 5 |
| Tool-layer helpers in Engines.Basic | `RefactoringToolHelpers`, `RejectedContentClassifier`, `ViewResults` | 3, then 5 |
| `SentinelCallToolResult.cs`, `BatchTypes.cs`, `ToolEnums.cs`, `ToolException.cs`, `ItemFailure.cs` each hold several concepts | Common survey | 6 (split before moving) |
| Stale reference lines (architecture map "no MCP types"; splitting reference anchors) | INBOX 2026-11-27 | 0.3: done 2026-12-20 (anchors replaced by symbol names; the architecture-map line already states a target) |
| `ChangeNamespace` limits (cref case, single pass), `MoveType` cannot move into an existing file, `MoveFile` namespace update unbuilt | INBOX and TODO.md lines | tool follow-ups; 0.1 reports what it meets |
| Unowned INBOX lines in these themes (Git blob reads in Tools.Basic, rejected-filter hint and test, `RestoreState` text, runtime-toolset callability, hint goldens pinning git version, `suite: fast` hiding an `[Explicit]` test, closest-window score as text) | INBOX | 0.3: done 2026-12-20 (no matching line left in `INBOX.md` or `TODO.md`) |
| Lesson for the splitting reference: expect masked coupling; record each instance as a finding with its own step or proposal | Decision, 2026-11-26 | 4.3 closing step |
| Build and RunTest set both `SuccessData` and `ErrorData`; the doc comments say exactly one is set | `WorkspaceBuildTestService.cs:481, 557`; `SentinelCallToolResult.cs:275, 391` | 4.2b: fixed 2026-12-12 (plan_build_runtest_result_dtos Steps 3 and 8); doc comments 4.1e |
| A failed test run is `isError:false` with `outcome: TestsFailed`; a failed build is `isError:true` | `WorkspaceBuildTestService.cs:577`, `:481` | 4.1e step 5 plan |
| Payload and envelope disagree: health report `hasMoreData`; read `isComplete` after a marshaller cut; `GenerateToStringSafe` payload `isError` returned as success; unmapped write refusals give `isError:false`; ScanTools failure text in `successData`; ReadFile `hasMoreData` false while the rest is stored | `IntelligenceTools.cs:55-59`; `ToolResultMarshaller.cs:266`; `CodeTransformTools.cs:1372-1377`; `WholeFileWriteService.cs:1385, 1528`, `WorkspaceFileEditService.cs:1623`; `ScanTools.cs:694, 798, 842, 905`; `WorkspaceFileEditService.cs:1043, 1084` | 4.1e |
| Transport fields set by hand per tool: `workspaceVersion` (about 24 stamps), `hasMoreData` (13), `totalRecords` meaning page total or a domain count | 2026-12-04 inventory | 4.1e |
| One fact repeated in several envelope fields (Search: `totalRecords`, `listSummary.totalCount`, `statusMessage`, `warningDetails`) | `WorkspaceReadNavigationService.cs:1309-1328` | 4.1e |
| `TakeEnvelopeWarning()` is one-shot and runs in a property initializer, so the first envelope constructed takes the launch warning, sent or not (hypothesis) | `SentinelCallToolResult.cs:298` | 4.1e |
