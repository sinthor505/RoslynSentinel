# Plan: resolver plan 4 - read-side lookups refuse wrong or ambiguous targets, type lookups take a container, and the ratchet catches pick patterns

**Status:** DRAFT 2026-12-10. plan-design phase 7: 0 of 39 questions open; Steps rewritten (21), awaiting owner review of the step list, then a fresh readiness review; Step 11 waits on plan_parameter_rename; then the Steps are rewritten per "Rewrite notes" and "Re-grounding", then a fresh readiness review (the earlier clean review no longer holds), then plan 5.

**Part of:** [plan_shared_symbol_resolver_refuses_wrong_targets](./plan_shared_symbol_resolver_refuses_wrong_targets.md), plan 4 of 4.
Sibling: [plan_resolver_selector_parameters](./closed/plan_resolver_selector_parameters.md) (plan 3).

## Problem

Read-side lookups still prefer, widen or take the first, and the ratchet misses most pick patterns (parent D6 criterion 3).
Evidence: [finding_lookups_pick_wrong_target_on_first_match_or_fallback](../findings/finding_lookups_pick_wrong_target_on_first_match_or_fallback.md).
Grounding at `f6670a40` (2026-12-10), read from source, nothing run:

- File-scoped caller and implementation search treats same-signature members of unrelated types as one (`GetOverloadKey`,
  `SymbolNavigationEngine.cs:1519`, ignores the containing type) and takes the first. By-name search drops candidates by preference
  (`PreferClassMember`), compares `containingType` by simple name, and stops at the first document a snippet resolves in.
- Seven type-name lookups take the first project's hit (`SymbolNavigationEngine.cs` about 646, 722, 822, 888, 2240, 3365, 3518),
  plus `CloneDetectionEngine.cs:100` and `CodeGenerationEngine.cs:765` (code generation, returns text). A dotted type name
  silently finds nothing.
- `Search(references/callers)` gets the most recorded Ambiguous results (93 distinct cases in plan 3's probe P2) and has no way to
  name an overload; it ignores `symbolKind`.

## Decision

Inherited: parent D1-D38; plan 3 Q1 (no lookup facts or renderer; D25 stays with roadmap Phase 5), Q3 (delete
`PreferNonInterfaceMember`, `FilterByContainingType`, `requireContainerMatch`; keep `RequireSinglePreferringInterfacePair` and
`ResolveBySnippetTrustingSingleCandidate`), Q9 (narrowing parameters, no hash).

This plan's decisions. All were taken as the recommended option while the owner was away (2026-12-10) and are open to change on
review.

- **Q1: usage search follows D10 in both the file-scoped and by-name paths.** Distinct declared symbols are Ambiguous, including an
  interface member and its implementer; partial parts are one symbol. `containingType` or a snippet narrows. Implementations mode
  keeps its eligibility filter (a member that cannot have implementations is not a candidate while an eligible one exists): a kind
  check, not a preference.
- **Q2: a type name that also matches its own constructors resolves to the type** in all three usage modes (today file-scoped caller
  search picks the constructor). A signature or `symbolKind: method` selects a constructor.
- **Q3: `GetMethodSource` loses the case-insensitive fallbacks and the interface-yields-to-implementation rule;** the local-function
  fallback stays (an exact name of a different declaration kind), refusing several.
- **Q4: symbol info and blast radius stop guessing.** Declared name and node-at-snippet-start resolution stay (the response names the
  symbol). When the start has no symbol, the last-identifier fallback runs only if the span holds one distinct identifier, else the
  call is Ambiguous; blast radius loses its walk up to the enclosing declaration.
- **Q5: variable trace uses the exact line.** Declarators and parameters on that line: one traces, several are Ambiguous, none is
  NotFound listing the lines that declare the name (no 5-line widening). `TraceVariableLifetime` gains an optional `contextSnippet`,
  because a line cannot split two same-named lambda parameters.
- **Q6: a bare type name means the non-generic type when one exists** (C# meaning); `Foo<T>` selects arity 1; a dotted type name is
  split into container and name; `global::Foo` selects the global namespace.
- **Q7: usage target resolution moves to one class first** (text-neutral), so each rule is written once.
- **Q8: the ratchet is a syntax rule with a shrink-only baseline file.** Excluded: ancestor chains, `Locations`, position lambdas.
  **Exception to D6 criterion 3:** first-hit `foreach` loops and `??` fallbacks stay undetected.
- **Q9: write-capable picks outside this plan are recorded as the approved exception to D6 criterion 2.** The ratchet baseline holds
  them and Step 13 lists the write-capable ones in a finding. No further fix steps here.
- **Q10: the signature and `symbolKind` narrowing apply to `references`, `callers` and `implementations`** (one code path), so
  `FindReferences` accepts the signature too.
- **Q11: the `Member(remove)` precheck searches from the declaration the removal resolved,** not by name again.
- **Q12: the constructor view is in scope:** static constructors are skipped; a `contextSnippet` inside a constructor selects it;
  otherwise several instance constructors are Ambiguous (D16).
- **Q13: one plan.** No part depends on another part's measured result.
- **Q14: usage-search candidates are not filtered by `includeTests`** (it keeps filtering results only), so a test fake can make a
  name Ambiguous.
- **Q15: the call graph applies D10;** a callee that does not bind to exactly one symbol is left out.
- **No selector eval or live run here** (parent D27).

Owner decisions of 2026-12-10 (dialog), on the recovery audit (every refusal path plan 4 touches lacks a per-candidate retry today):

- **Q16: every refusal carries a checked recovery per candidate.** For each candidate (up to 10) the server offers selector values it has
  verified pick exactly that candidate; when no selector can, the facts plus an orienting call (`Search`, `ReadFile`). Evidence from the
  owner: refusals that say "supply contextSnippet" or "add lineBefore/lineAfter" make models guess the resolution rules and mis-fill
  parameters; copy failures are slips, not inability.
- **Q22: the shared hint in `SyntaxTargetResolver.BuildHintForCandidates` (`:489`, about 41 production callers) is replaced for every
  caller.** No direction words ("more specific" reads as "shorter": evals showed models cutting snippets to one line or to other
  subsets); only the checked values per candidate, taken from the identifier line, never an attribute line.
- **Q23: engines emit facts, the tool layer renders.** Complexity the layering roadmap will handle later is deferred to it, not plumbed
  in now. Interpretation (confirmed by the owner 2026-12-10): in this plan, candidate rows carry the checked selector values and reach
  `errorData.structuredDetail`; the engine text lists them tool-neutrally (`containerName: "A"`, `contextSnippet: "..."`), with no tool
  names added in engines; rendering full ready calls at the tool boundary goes to roadmap Phase 5. Existing ready calls (plan 3's
  `GetMethodSource` retries) stay.
- **Q24: a target that does not resolve is never reported as zero results.** Rule plus a test per path this plan touches. Answer to
  the owner's code question: no new code needed; `ToolNotFoundException` already maps to `ToolErrorCode.NotFound` with a
  `MissingTargetKind`, wire-visible. A zero-result success names the resolved target (its doc-comment id) so the caller can see which
  symbol had no hits.
- **Q23 placement detail:** candidate rows and their checked selector values are built in the three shared lookups
  (`SyntaxTargetResolver`'s row builder, `UsageTargetResolver`, `TypeNameLookup`), so the engines that use them add zero lines (one
  for a new not-found). No per-method `suggestCandidates` overloads: a wrapper cannot tell an unresolved target from an empty result,
  and would resolve twice.
- **Q26: engine lookups separate "target not found" from "found, empty".** Owner: returning `[]` or null for both is a frequently
  observed root cause; callers guess and tools report the wrong cause. Not found throws `ToolNotFoundException` (kind, name); found
  returns its result, possibly empty; never `[]`, null or a default for an unresolved target. Applies to every engine method this plan
  touches, each tested for both outcomes; callers that read empty as "not found" (the `QuerySymbolRelationships` broaden-on-empty
  pass, `CompilerErrorLookupHelper`) handle the exception explicitly. This applies principle 1 of
  [proposal_throw_typed_exceptions_not_failure_results](../proposals/proposal_throw_typed_exceptions_not_failure_results.md).
- **Q27: plan 4 is the last resolver plan; general follow-ups go to roadmap Phase 5.** Phase 5 absorbs the ~60 silent-empty lookups
  (typed-throws proposal S2 survey), a redesign of
  [plan_central_engine_throw_and_lookup_helpers](./plan_central_engine_throw_and_lookup_helpers.md) on plan 4's shared lookups, and
  ready-call rendering. Owner: these were waiting on the roadmap, which this resolver work has delayed.

Owner answers of 2026-12-10 (dialog 2):

- **Q5 confirmed** (exact line, optional `contextSnippet`).
- **Q17: the open *Basic write picks become plan 5** (`plan_resolver_write_residue`, not yet written), after this plan's Q16 helper
  step; it runs beside this plan's later steps (disjoint files). Supersedes Q9 for Basic; Advanced and Experimental stay the D6
  exception.
- **Q18-Q21 (plan 5):** the `MoveMember` dependency precheck keeps its TODO; `existingAttribute` also accepts argument text so a
  retry can pick one of duplicate attributes; an `ExtractConstant` snippet over several literals is Ambiguous with one checked snippet
  per literal; a `NamedArguments` doc-comment id in two projects with `scope: solution` is Ambiguous with one retry per project.
- **Q25: removing `lineBefore`/`lineAfter` from tools that take `contextSnippet` is a separate plan.** For `ReplaceSnippet`, where the
  line anchors and is not replaced, the owner suggests renaming it (for example `anchorLine`). This plan's retries never offer
  `lineBefore`.
- **Reopened: Q2, Q3 (clarification), Q4.** The owner leans to Ambiguous for a type plus its constructor (Q2) and for any
  multi-identifier snippet (Q4), and asks for disclosure of every automatic pick and a resolver trace on candidates (Q28, Q29).

Owner answers of 2026-12-10 (chat):

- **Q2: in usage search a type name resolves to the type, disclosed (Q28);** a signature or `symbolKind: method` selects a
  constructor.
- **D14 reopened for reads: `ReadFile(memberName)` and `Member(view)` return the type by default.** Owner: the constructor is further
  paging, while reading the constructor by default is a footgun. `preferredTarget: constructor` still selects it. Writes keep D15 and
  D37 (Ambiguous without `preferredTarget`). Assumed to cover `Member(view)` as well as `ReadFile` (same D14 default); owner to
  correct.
- **Q4: a snippet resolves only when it declares exactly one name or holds exactly one distinct symbol-naming identifier;** otherwise
  Ambiguous, each identifier with a checked snippet starting at it. Owner: automatic selection is a constant footgun; the band-aids
  built a fragile structure of hidden behaviour not visible from the tool surface.
- **Q28: every automatic pick is disclosed** (what was chosen, what else matched, how to select another), from a selection fact the
  shared lookups return, rendered once in the service layer as a payload `otherData` note.
- **Q29: a resolution trace record** (resolver function, path, criteria, candidate count, outcome, rule, per-candidate exclusion
  rule). Only a subset reaches the model: that there were several candidates and which was chosen (the Q28 note) or the candidates
  (refusals). Owner: resolver and rule names would confuse the model. **Settled:** build now in the three shared lookups, resolver
  function via `[CallerMemberName]`, always logged with the tool name; wire keeps today's `structuredDetail` shape and `Counted` (the
  per-candidate exclusion rule is log-only). Deferred: a server knob for wire trace detail (needs the `structuredDetail` shape change;
  no user yet) and the trace for all other engine lookups (roadmap Phase 5). Verify whether log lines carry the tool-call id.

Owner answers of 2026-12-10 (chat, after re-grounding):

- **Q30: B. Every payload a selection note can reach can carry it.** `TypeHierarchyReport` gains `OtherData`
  (`IOtherDataResult`); the bare `List<InterfaceImplementorCoverage>`, the anonymous `{Hierarchy, Members}` and the
  code-generation string results are wrapped in named results (a wire change); the marshaller logs a Warning when it drops a
  note. Owner: the gap comes from return types that break the return shape policy, which the roadmap is correcting.
- **Q31: A. With `preferredTarget` omitted, `ReadFile(memberName)` and `Member(view)` resolve a type over its own constructors
  only.** Any other same-named match (a member of another type, a nested type, `N` beside `N<T>`) is Ambiguous with a checked
  one-call retry per candidate (Q16). `preferredTarget: class` keeps today's behaviour (the type beats any member);
  `preferredTarget: constructor` selects the constructor. Supersedes the "D14 reopened for reads" line's `class` default. Owner: a
  note can be overlooked; Ambiguous makes the choice unavoidable at the cost of one call. Scenario map: chat of 2026-12-10.
- **Q32: B. Selection facts are returned, not ambient.** The shared lookups return them in their result records
  (`UsageTarget`, a `TypeNameLookup` result, `GetMemberSourceAsync`'s message); the engine methods that use them carry a
  `[JsonIgnore]` selection on their results; one service-layer renderer turns it into an `otherData` note. Internal callers
  (precheck, `CompilerErrorLookupHelper`) ignore it. The 45 `BuildHintForCandidates` callers are refusal paths, untouched.
- **Q34: build both read defaults, selected by a startup setting.** One `StartupSetting.Enum` (pattern:
  `ErrorPolicyOptions.ModeSetting`), for example `--member-read-default` / `ROSLYNSENTINEL_MEMBER_READ_DEFAULT`, values `strict`
  (default, Q31 A) and `class` (the type beats any same-named member, disclosed by the Q28 note). The service passes the setting's
  value when `preferredTarget` is omitted; the engine never reads it. The `preferredTarget` descriptions must hold under both
  values. Users (owner): A/B evals and strong callers such as Claude. Not on the tool surface.
- **Q35: C. `select` keys are tool-neutral and `Search`/`FindReferences` rename `containingType` to `containerName`.**
  Keys: `containerName` (full containing-type chain or namespace), `name` (the value for the tool's name parameter, with a
  signature for overloads, `Run(int)`), `contextSnippet`. The rename is a wire change on the lean `Search` tool: goldens,
  descriptions, evals and tests that name `containingType` move with it. Default: no alias for the old name (wire changes
  accepted, no eval parity; memory "roadmap priority").
- **Q33: A. Candidate rows gain a nested `select` object holding only values verified to pick that row** (absent when none
  does). Wire part superseded by Q37: `select` stays in-process and the wire carries the rendered call.
- **Q36: B. The record is `CandidateSelection`** (`RoslynSentinel.Common.Resolution`, Item role, plain noun per the DTO suffix
  table). In-process only under Q37.
- **Q37: A. One compact wire object per candidate with its exact retry call.** Reopens Q23 (ready-call rendering deferred), Q29
  (wire keeps today's shape) and Q33 (wire `select`). Wire fields per row: `symbol` (full name with signature), `kind`,
  `location` (`path:line`), `call`; `projectNames` only when two projects declare the same full name; `counted` only when false;
  `selects: false` when `call` is an orienting call (no selector can pick the row, Q16). `containingType`,
  `containingNamespace`, `isTopLevel`, `signature`, `contextSnippet` and `lineBefore` leave the wire but stay on the C# record
  behind `[JsonIgnore]`, so tests keep asserting them. The message states facts only ("'Run' matches 3 declarations. Each
  candidate's call selects it."), no list. Engines stay tool-neutral: they attach `CandidateSelection` values and the accepted
  selector set; `ToolErrorMapper` renders each `call` with `ToolCallHint.Call` from the original arguments (stored on
  `ToolCallContext` by the existing filter that reads them) plus the row's values, putting `name` into the parameter the
  service named. Only rendering moves out of roadmap Phase 5; the rest of Phase 5 stays there. Owner: the same information was
  repeated three or four ways.
- **Q38: B. Keep the Q35 rename, on every tool.** `Search`, `FindReferences`, `LocateSymbol`, `GetFileOutline`,
  `QualifyCrefs` (and the `WorkspaceTools` facade) rename `containingType`, and `SummaryComment` renames `containingTypeName`,
  to `containerName` (owner, 2026-12-10). Owner: tools using
  different terms for the same thing is a problem being eliminated.

## Re-grounding for the rewrite (2026-12-10, at `03b6d314`; nothing built or run)

- **Order:** [plan_readfile_native_paging](./closed/plan_readfile_native_paging.md) was implemented first and closed at
  `a468b167` (session f9); its files are free. It shifted anchors in `WorkspaceFileEditService.cs`,
  `WorkspaceReadNavigationService.cs` and `WorkspaceReadNavigationTools.cs` (Steps 3, 5 and 6): re-verify them at the
  readiness review. It changed no resolution or ambiguity text, and no parameters. Goldens are regenerated in both `Tests.Harness` and
  `Tests.ModelEval`, and the `Ratchet` test category runs.
- Step anchors otherwise verified, except: `PreviewRenameImpact` pick is `DiscoveryEngine.cs:581`; the call-graph tests are
  `BugFixTests.cs:1302` and `:1326` (`:1390` is a callers test), plus `CallGraphNullReturnRegressionTests`,
  `AmbiguousNameTargetToolTests` and `BatteryTwentyTwoTests` (about `:678`).
- `BuildHintForCandidates`: 45 production calls in 8 files (adds `StaticConversionEngine`, `AdvancedStructuralEngine`); text
  asserted in `GenericContainerNameTests`, `MemberRefactoringTests` (about `:2056`, `:3045`), `OverloadAmbiguityHintTests`.
- `Engines.Core` cannot see `SyntaxTargetMessages.DeclarationLine` (private, methods and constructors only) or the
  `MemberSelection` signature helpers (both in `Engines.Basic`). Default: move what verification needs to `Engines.Core`.
- `AmbiguousCandidate` has no selector fields (Q33).
- `FindImplementationsForMemberAsync` returns no target, so a zero result cannot name it. Default: a `WithTarget` variant, as callers has.
- `VariableLifetimeReport` has no carrier for rows. Default: the engine throws (Q26). `ImpactReport.Error` loses structured
  detail; default: the `ToolException` propagates.
- Q26 conflicts with Step 9's "keep the empty result": `[]` on a missing type or project must throw.
  `QuerySymbolRelationships` broaden-on-empty (`SymbolRelationshipService` about `:99-165`, bare `catch`) and
  `CompilerErrorLookupHelper` (one `catch` around a whole `foreach`) must handle it.
- Schema budget (claude-lean): total 50555 of 51000; `Search` 2470 of its own 2550 cap, so Step 3's 66-character sentence leaves 14.
- Q29: log lines carry neither tool name nor call id, stdio drops Debug, and the resolvers are static with no logger. Both
  values are on `ToolCallContext.Current`, so the trace message includes them, at Information.

Implementer defaults from the design review (2026-12-10; the owner may override):

- **Trace and selection travel in-band:** the static lookups have no logger, so the `ResolutionTrace` rides on the thrown
  exception (refusals, copied to `ResultError.Trace`) or the returned lookup result (picks) and is logged by the result
  marshaller and `CallToolFailureHandler`, at Information, with tool name and call id. No static logger.
- **Placement:** `CandidateSelector`, `SelectionFact` and the trace record sit in `RoslynSentinel.Common.Resolution` (target
  home `Engines.Core`), because `AmbiguousCandidate` and the result payloads are in `Common`. Never top-level `Common`.
- **Verification helpers move down:** what `Engines.Core` row builders need from `SyntaxTargetMessages.DeclarationLine`
  (extended to every declaration kind) and `MemberSelection` (`SignatureEntryOf`, `MatchesSignature`) moves to
  `Engines.Core/Resolution`; `Engines.Basic` callers use the moved members.
- **Selections (refines Q33 after Q37):** `AmbiguousCandidate` carries `[JsonIgnore] Selections`, a list of alternative
  `CandidateSelection` values, each verified to pick exactly that row (a complete set: all its keys go into the retry). Engines
  need no knowledge of the calling tool. The renderer picks the first alternative whose keys are all parameters of the calling
  tool, so `ReadFile` rows never offer `contextSnippet`; the tool's name parameter comes from one table
  (`TargetNameParameters`).
- **Renderer placement (refines Q28/Q32 wording):** one `CandidateCallRenderer` in `Common.Resolution`, used by
  `ToolErrorMapper` for refusal rows and by the result marshaller for selection notes, so no service needs per-call code. It is
  still above the engines and reads the original arguments from `ToolCallContext`.
- **Q24 zero-result naming:** an `otherData` note through the same renderer as the Q28 note, not a new result field.
- **Descriptions:** the `ReadFile` and `Member` `preferredTarget` descriptions are rewritten to hold under both Q34 values; trim
  before raising the claude-lean budget (measured + 20 when a raise is unavoidable).

## Plan 5 inputs (Q17-Q21; open Basic write sites at `76a1ae6f`)

Plan 5 (`plan_resolver_write_residue`, not yet written) starts after Step 6 (it reuses the selection builder and rendering) and
runs beside Steps 9-20 (disjoint files):
(1) `ChangeSignaturePrimaryConstructor.FindTypeWithPrimaryConstructor` ignores `containerName` (lean ChangeSignature), plus delete the
stale TODO in `SignatureEditEngine.RemoveConstructorParameterAsync`; (2) `MemberMoveEngine.MoveMembersToBaseTypeAsync` (:930) ignores
`targetFilePath` for a partial base (lean MoveMember); (3) `DeclarationModifierEngine.ReplaceAttributeAsync` (:829) and
`ApplyAttributeBatchAsync` (:531) take the first duplicate attribute, fix per Q19; (4) `MsToolAugmentEngine.ExtractMethodSafeAsync`
(:1874) and `ExtractConstantSafeAsync` (:1132, :1185) re-find by simple name and first literal, track the node, Q20; (5)
`NamedArgumentsEngine.ResolveTargetAsync` (:218) takes the first project for a doc-comment id (Q21), and `NamedArgumentsService` (:65)
/ `QualifyCrefsService` (:60) call raw `ResolveFromWire` instead of `WriteTargetResolver` (D13). Q18: leave the `MemberMoveEngine`
:613/:700 TODOs. Five S slices, about 6 steps.

## Current design

Built:
- **Refusals:** every Ambiguous or NotFound row a shared lookup builds (`SyntaxTargetResolver`, `NameTargetLookup`,
  `UsageTargetResolver`, `TypeNameLookup`) carries the selector values verified to pick exactly that row (`CandidateSelection`,
  in-process). The tool boundary (`ToolErrorMapper`) renders each row as `symbol`, `kind`, `location` and the exact retry `call`,
  built from the original arguments; the message is one fact sentence.
- **Picks:** the few automatic picks left (usage search type over its own constructor; Q6 arity; the `class` read default under Q34)
  return a `SelectionFact`; the result marshaller renders it as one `otherData` note with a call per alternative and logs the
  `ResolutionTrace`. Payloads that could not carry a note get named results.
- **Strict lookups:** `UsageTargetResolver` (D9/D10, signature and `symbolKind` narrowing, not-found versus empty), strict member
  reads with the Q31 default and the Q34 setting, strict `GetMethodSource`, call graph, variable trace, symbol info, blast radius,
  rename preview, attribute rows and constructor view; one `TypeNameLookup` with `containerName` on `QuerySymbolRelationships` and
  `GetTypeInfo`; helper deletion; `containerName` as the one selector name on every tool; a wider ratchet.

Left out: D3 and D32; the 42 callers of `RequireSinglePreferringInterfacePair` (kept helper); foreach, pattern and `out var`
variables in the trace; the trace for engine lookups outside the three shared ones and ready-call rendering for paths this plan does
not touch (roadmap Phase 5); `lineBefore` removal (Q25, separate plan); Advanced and Experimental write picks (D6 exception).

Simplest version (checklist item 7): reword the hints and keep the descriptive rows. Rejected by Q16/Q22 (models mis-fill guessed
values). Ambient selection facts (Q32 A) and a note-only read default (Q31 B) were rejected as hidden behaviour; the extraction of
`UsageTargetResolver` (Step 1) is the enabling step, because every rule would otherwise be written twice in a 3838-line class.

Exceptions: Q8 (ratchet misses first-hit `foreach` and `??`), Q9 (Advanced and Experimental write picks, D6 criterion 2).

## Execution rules

Run mode: Batched (21 steps; most edit `SymbolNavigationEngine.cs`, so they run in order; Step 11 is blocked on another plan).

Baseline: 0 failing tests. Step 1 starts from a clean tree and records the hash as the baseline; compare build warnings with
`docs/known-build-warnings.*.txt`. The `Ratchet` test category runs with every step. Tool-surface goldens (`Tests.Harness` and
`Tests.ModelEval/ToolSurfaceGolden`) go red when Step 10, 11, 13, 17 or 18 changes a schema and stay red until Step 21; that is not a
regression.

Overlap: [plan_readfile_native_paging](./closed/plan_readfile_native_paging.md) closed at `a468b167`; its files are free.
Step 11 depends on `plan_parameter_rename` (session 30, DRAFT on 2026-12-10): it is out-of-run until that plan's `RenameSymbol`
snippet targeting is committed; the run finishes without it and Step 21 then lists it as open. Re-run `ListAgents` and `Git(status)`
at the start and before Steps 6, 13 and 14.

Tool authoring rules for every step that changes an error, hint or not-found text: no raw exception text or internal paths in a
`ResultError`; a not-found rules out scope, name-shape, container and kind mistakes before claiming absence, states what was searched
and names the next call; text carries facts and options only, never policy. Engines stay tool-neutral (Q23): no new `ToolCallHint`
use in engines; retry calls are rendered only by `CandidateCallRenderer` (Step 6). Mark any remaining tool-name mention
`// hint-ok:`. A not-found throws `ToolNotFoundException` with a `MissingTargetKinds` value; a found target returns its result,
possibly empty, never `[]` or null for "not found" (Q26).

Placement (checklist item 4): edits to `SymbolNavigationEngine.cs` (3838 lines) and `SignatureEditEngine.cs` (2409) change existing
members in place; new logic lives in `UsageTargetResolver`, `TypeNameLookup`, `CandidateSelectionBuilder` and
`CandidateCallRenderer`. New `Common` types go in `RoslynSentinel.Common.Resolution`, never top-level.

DTOs: every new record carries the `NEW-DTO:` justification given in its step (`dto-conventions` skill).

Schema budget (claude-lean, characters): last measured 50555 of 51000 before the paging plan; `Search` 2470 of its 2550 cap. Each
step that changes a lean description reads the current total from `.roslynsentinel/schema-sizes/claude-lean-*.txt` first, trims
before raising, and may raise a cap only to measured + 20, recording the new total in the step report.

Line numbers are from `03b6d314`; find members by name. Tiers: `.claude/implementer-tiers.json`, depth tier 1 (3 files, 15 edits).

| Step | Files | Edits | Call sites | Projects | Fits tier 1 | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 3 | large move | usage search, unchanged | 2 | no | implementer-senior |
| 2 | 8 | about 14 | 0 (new, null) | 4 | no | implementer-senior |
| 3 | 4 | about 8 | forwarders keep callers | 2 | no | implementer-senior |
| 4 | 2 | about 6 | 0 | 2 | yes | implementer |
| 5 | 5 | about 15 | row builders only | 3 | no | implementer-senior |
| 6 | about 9 | about 25 | 45 hint callers unchanged (one function) | 5 | no | implementer-senior |
| 7 | 5 | about 12 | 2 render points | 4 | no | implementer-senior |
| 8 | 6 | about 12 | 3 payloads, 2 engine signatures | 5 | no | implementer-senior |
| 9 | about 7 | about 25 | usage search | 4 | no | implementer-senior |
| 10 | 5 | about 14 | 2 service calls | 4 | no | implementer-senior |
| 11 | about 25 | 7 renames plus string fixes | 43 named arguments, 24 quoted uses | 8 | no (sweep) | implementer-sweep |
| 12 | 3 | about 8 | 2 | 3 | yes | implementer |
| 13 | about 12 | about 30 | `GetMemberSourceAsync`: 2 production, about 20 test | 6 | no | implementer-senior |
| 14 | 2 | about 10 | 0 signature changes | 2 | yes | implementer |
| 15 | 5 | about 12 | 2 | 3 | no | implementer-senior |
| 16 | 6 | about 20 | 9 picks | 4 | no | implementer-senior |
| 17 | 5 | about 15 | 4 | 3 | no | implementer-senior |
| 18 | 5 | about 14 | 1 production | 3 | no | implementer-senior |
| 19 | about 8 | about 24 | 3 | 3 | no | implementer-senior |
| 20 | 3 | about 10 | 0 | 1 | no (judgement) | implementer-senior |
| 21 | goldens, docs | n/a | n/a | n/a | n/a | main session |

Pairs (disjoint files; the dispatcher builds once): Steps 3 and 4 (after Step 2); Steps 14 and 16 are not a pair (both read
`SymbolNavigationEngine.cs`). Plan 5 slices may pair with Steps 9-20.

## Steps

### Step 1 - move usage target resolution into UsageTargetResolver
- Files: `RoslynSentinel.Engines.Basic/SymbolNavigationEngine.cs`, `RoslynSentinel.Engines.Basic/UsageTargetResolver.cs` (new),
  `RoslynSentinel.Tests.Engines.Basic/FirstMatchRatchetTests.cs`
- Depends on: none
- Lane: implementer-senior
- Effect: text-neutral (same results, same message text)
- Change: the target-resolution halves of `FindCallersWithTargetAsync` and `FindImplementationsForMemberAsync` move into one
  `internal` class `UsageTargetResolver`, which takes the workspace manager, the logger and the callable-tool predicate the engine
  uses today. `BuildAmbiguousCandidates` and its private helper `ResolveDeclarationSite` move with it (callers outside resolution use
  the moved member). If the class names a `RoslynSentinel.Services.*` namespace (`ToolCallHint`), add the file to
  `docs/known-services-namespace-users.txt` (`LayeringRatchetTests`).
  Contract: `record UsageTargetQuery(string? FilePath, string SymbolName, string? ContextSnippet, string? LineBefore, string?
  LineAfter, string? ContainingType, UsageTargetPurpose Purpose)` and `record UsageTarget(ISymbol? Symbol, Solution Solution, string?
  ScopedResolutionFailure, bool FailureNamesCandidates)`; Step 9 adds `SelectionFact? Selection` to `UsageTarget`.
  NEW-DTO: UsageTargetQuery (Request, Engines.Basic.Navigation), UsageTarget (Result, Engines.Basic.Navigation). Evaluated:
  SymbolCandidate (Engines.Basic) - a name's match set, no query fields; SemanticSymbolCandidate - one candidate. Wire impact: none.
  `Purpose` is `Callers` or `Implementations` and keeps today's differences. The resolver ends at the resolved symbol; the not-found
  for a null symbol and the implementation eligibility checks stay in the engine. Private helpers used only by resolution move with
  it; shared ones become `internal static`. The type-name fallback at about `:2224-2244` is unreachable (confirmed from source by the
  readiness review of `61d7a691`): delete it, and RESCOPE if any test turns red. Re-key the moved `file::member` entries in the
  ratchet baseline and any in `docs/known-long-message-pins.txt` (no re-wording).
- Done when: `Build` 0 errors; the dispatcher runs `Tests.Engines.Basic`, `Tests.Engines.Advanced`, `Tests.Tools.Basic` and the
  `Ratchet` category: all green.
- Defaults: no rule changes; anything that cannot move without changing behaviour is a RESCOPE.
- Effort: M

### Step 2 - contract skeleton for the shared resolution types
- Files: `RoslynSentinel.Common/Resolution/CandidateSelection.cs` (new), `RoslynSentinel.Common/Resolution/SelectionFact.cs` (new;
  also holds `ResolutionTrace`, `ExcludedCandidate`, `ISelectionResult`), `RoslynSentinel.Common/Resolution/CandidateCallRenderer.cs`
  (new; also holds `TargetNameParameters`), `RoslynSentinel.Common/AmbiguousCandidate.cs`, `RoslynSentinel.Common/ToolCallContext.cs`,
  `RoslynSentinel.Common/ToolException.cs`, the file declaring `ResultError` (find with `Search(mode: symbol, query:
  "ResultError")`), `RoslynSentinel.Server.Advanced/AgentIdentityCapture.cs`
- Depends on: none
- Lane: implementer-senior
- Effect: text-neutral (new members are null or unused; nothing renders yet)
- Change (one write per file, definitions before users):
  - `public sealed record CandidateSelection { string? ContainerName; string? Name; string? ContextSnippet; string? PreferredTarget;
    string? SymbolKind; }` (init properties). `Name` is the value for the tool's name parameter, with a signature for overloads
    (`Run(int)`).
  - `public sealed record ResolutionTrace(string Resolver, string Path, string Criteria, int CandidateCount, string Outcome, string?
    Rule, IReadOnlyList<ExcludedCandidate> Excluded)` with `public static ResolutionTrace Create(string path, string criteria, int
    candidateCount, string outcome, string? rule, IReadOnlyList<ExcludedCandidate>? excluded = null, [CallerMemberName] string
    resolver = "")`; `public sealed record ExcludedCandidate(string Symbol, string Rule)`.
  - `public sealed record SelectionFact(string Chosen, string Rule, IReadOnlyList<AmbiguousCandidate> Others, ResolutionTrace?
    Trace)`; `public interface ISelectionResult { SelectionFact? Selection { get; } }`.
  - `public static class TargetNameParameters { public static string? For(string toolName) }` (body: stub) and `public static class
    CandidateCallRenderer` with `public static AmbiguousCandidate RenderRow(AmbiguousCandidate row, string toolName,
    IReadOnlyDictionary<string, JsonElement>? originalArguments)` and `public static OtherDataItem? RenderSelectionNote(SelectionFact
    fact, string toolName, IReadOnlyDictionary<string, JsonElement>? originalArguments)`, bodies `throw new
    NotImplementedException(); // TODO: implement (Step 6)` / `(Step 7)`.
  - `AmbiguousCandidate`: `[JsonIgnore] IReadOnlyList<CandidateSelection>? Selections`; wire properties `string? Symbol`, `string?
    Location`, `string? Call`, `bool? Selects`, each `JsonIgnore(WhenWritingNull)`.
  - `ToolCallContext`: `public IReadOnlyDictionary<string, JsonElement>? Arguments { get; init; }`, set from `arguments` in
    `AgentIdentityCapture.Enter` (the `ToolCallContext.Set(new ToolCallContext(...) { ... })` at about `:93`).
  - `ToolAmbiguousMatchException` and `ToolNotFoundException`: `public ResolutionTrace? Trace { get; init; }`. `ResultError`:
    `[JsonIgnore] public ResolutionTrace? Trace { get; init; }`.
  NEW-DTO: CandidateSelection (Item, Common.Resolution). Evaluated: SnippetSelectors (Engines.Core) - matcher input for one
  snippet's matches, has LineBefore, no container or name, not visible from Common; SymbolCandidate (Common) - near-miss suggestion
  row; AmbiguousCandidate - the row itself. Wire impact: none (in-process).
  NEW-DTO: SelectionFact (Result, Common.Resolution). Evaluated: OtherDataItem - rendered text only, no alternatives; EngineHint -
  top-level hint, not a payload fact. Wire impact: none (rendered by Step 7).
  NEW-DTO: ResolutionTrace, ExcludedCandidate (Item, Common.Resolution). Evaluated: SnippetFailureDetail - snippet outcome only, no
  resolver path or exclusions. Wire impact: none (log only).
- Done when: `Build` 0 errors; `Search(mode: text, query: "NotImplementedException")` lists only the two renderer stubs.
- Defaults: a property the step does not name is a RESCOPE.
- Effort: M

### Step 3 - verification helpers move to Engines.Core
- Files: `RoslynSentinel.Engines.Core/Resolution/DeclarationLines.cs` (new), `RoslynSentinel.Engines.Core/Resolution/SignatureEntries.cs`
  (new), `RoslynSentinel.Engines.Basic/SyntaxTargetMessages.cs`, `RoslynSentinel.Engines.Basic/MemberSelection.cs`
- Depends on: none (pairs with Step 4 after Step 2)
- Lane: implementer-senior
- Effect: text-neutral
- Change: `DeclarationLines.IdentifierLine(SyntaxNode declaration, SourceText text)` returns the line holding the declaration's
  identifier for every declaration kind (type, method, constructor, property, field and event declarator, enum member, local
  function, parameter), never an attribute line; `SyntaxTargetMessages.DeclarationLine` (private, methods and constructors only)
  calls it. `SignatureEntries` takes the bodies of `MemberSelection.MatchesSignature`, `SignatureEntryOf` and `TrySplitSignature`;
  the `MemberSelection` members become one-line forwarders marked `[Obsolete("Use SignatureEntries.<name>")]` with a `// TODO:
  inline callers of the obsolete MemberSelection forwarders` (CS0618 warnings are expected) and an INBOX line. Unit tests for
  `IdentifierLine` (attributed method, multi-line field, enum member) go in `RoslynSentinel.Tests.Resolution/DeclarationLinesTests.cs`
  (new).
- Done when: `Build` 0 errors; `DeclarationLinesTests` and the existing `MemberSelection` tests pass.
- Defaults: a helper that needs a Basic-only type stays in Basic and the step reports it.
- Effort: S

### Step 4 - one lookup for "the type named X"
- Files: `RoslynSentinel.Engines.Core/Resolution/TypeNameLookup.cs` (new), `RoslynSentinel.Tests.Resolution/TypeNameLookupTests.cs`
  (new)
- Depends on: 2 (pairs with Step 3)
- Lane: implementer
- Effect: text-neutral (no callers yet)
- Change: `public static class TypeNameLookup` with `FindCandidatesAsync` (never throws) and `FindSingleAsync(Solution solution,
  string typeName, string? containerName, string? projectName, Func<INamedTypeSymbol, bool>? kind, CancellationToken
  cancellationToken)` returning `TypeLookup` (`record TypeLookup(INamedTypeSymbol Type, SelectionFact? Selection)`), throwing
  `ToolNotFoundException` (`MissingTargetKinds.Type`, rows for container or arity misses) for none and `ToolAmbiguousMatchException`
  with `AmbiguousCandidate` rows (`Signature` the fully qualified name, `Selections` left for Step 5) for several, each with a
  `ResolutionTrace`. Rules in order: source declarations only; split a dotted `typeName` at the last dot outside `<>` (`global::`
  means the global namespace); the dotted prefix and `containerName` must both match the containing-type chain or namespace
  (`SyntaxTargetResolver.ContainerMatches`, D29); arity (Q6: a bare name takes arity 0 when one is left, else any arity, and a pick
  between arities returns a `SelectionFact`; `Foo<T>` takes arity 1); one declaration seen by several projects or frameworks counts
  once (key: file path and span, first project in solution order); partial parts are one type.
  NEW-DTO: TypeLookup (Result, Engines.Core.Resolution). Evaluated: UsageTarget - usage-search shape with Solution and failure text;
  INamedTypeSymbol alone - cannot carry the selection (Q32 B). Wire impact: none.
  Not reused: `NotFoundMemberInventory.FindContainerTypeAsync` (visible through InternalsVisibleTo) returns no candidates.
- Done when: `Build` 0 errors; `TypeNameLookupTests` pass.
- Defaults: a null or blank `containerName` or `projectName` does not filter; an unknown `projectName` is NotFound
  (`MissingTargetKinds` has no project kind: use the container kind and name the projects searched).
- Effort: M

### Step 5 - verified selector values on every candidate row
- Files: `RoslynSentinel.Engines.Core/Resolution/CandidateSelectionBuilder.cs` (new), `RoslynSentinel.Engines.Core/Resolution/SyntaxTargetResolver.cs`,
  `RoslynSentinel.Engines.Core/Resolution/NameTargetLookup.cs`, `RoslynSentinel.Engines.Basic/UsageTargetResolver.cs`,
  `RoslynSentinel.Tests.Resolution/CandidateSelectionBuilderTests.cs` (new)
- Depends on: 1, 2, 3
- Lane: implementer-senior
- Effect: text-neutral on the wire (`Selections` is `[JsonIgnore]` until Step 6 renders it)
- Change: `CandidateSelectionBuilder.Build<T>(IReadOnlyList<T> candidates, Func<T, CandidateSelection> fullValues,
  Func<CandidateSelection, IReadOnlyList<T>> narrow)` returns, per candidate, every minimal verified selection: subsets of the
  candidate's values tried in this order - `Name` with signature (only for overloads), `ContainerName` (full chain, only when unique
  among candidates), `PreferredTarget` / `SymbolKind`, then `ContextSnippet` (the identifier line from `DeclarationLines`, widened to
  two lines only when that line is not unique in the file; never `lineBefore`) - and a subset is kept only when `narrow` returns
  exactly that candidate. `narrow` applies the lookup's own rules to the full candidate set, so a value is verified against the path
  the retry takes. Wire the builder into `SyntaxTargetResolver.BuildDeclarationCandidates`, `NameTargetLookup.RequireSingle` (rows at
  about `:64-69`), `UsageTargetResolver.BuildAmbiguousCandidates` and the container-miss NotFound paths of usage search (about
  `:1642`, `:1740`, `:2035`, `:2105` before Step 1, which pass no rows today: pass them). `TypeNameLookup` rows (Step 4) get
  selections too. Rows keep at most 10 counted candidates (today's cap).
- Done when: `Build` 0 errors; `CandidateSelectionBuilderTests` pass (overloads get a signature; same simple container in two
  namespaces gets the full chain; identical declaration lines get a widened snippet; a candidate no selector can split gets an
  empty list); `Tests.Engines.Basic` green.
- Defaults: a candidate with no verified selection keeps `Selections` empty (Step 6 renders an orienting call).
- Effort: M

### Step 6 - render retry calls and compact rows at the tool boundary
- Files: `RoslynSentinel.Common/Resolution/CandidateCallRenderer.cs`, `RoslynSentinel.Common/AmbiguousCandidate.cs`,
  `RoslynSentinel.Services.Core/ToolErrorMapper.cs`, `RoslynSentinel.Engines.Core/Resolution/SyntaxTargetResolver.cs`
  (`BuildHintForCandidates`), `RoslynSentinel.Engines.Basic/SyntaxTargetMessages.cs`, `RoslynSentinel.Engines.Core/Resolution/NameTargetLookup.cs`,
  `RoslynSentinel.Tests.Server/CandidateCallRendererTests.cs` (new), the hint-text tests (`GenericContainerNameTests`,
  `OverloadAmbiguityHintTests`, `LocalFunctionCandidateTests`, `MemberRefactoringTests` about `:2056` and `:3045`,
  `AmbiguousCandidateTopLevelTypeTests`, `ToolErrorDetailTests`, `CallToolFailureFilterTests`, and the `RequireSingle` "matches 2
  declarations" tests in `AmbiguousNameTargetTests`, `AmbiguousNameTargetStep9Tests`, `AmbiguousNameTargetStep9AdvancedTests`,
  `ForwarderRetargetEngineTests`, `AsyncBatchEngineFlagOutcomeTests`)
- Depends on: 5
- Lane: implementer-senior
- Effect: behaviour-changing (wire): Q37 rows and messages.
- Change:
  - `TargetNameParameters.For(toolName)`: the parameter each tool uses for the target's name (`Search`: `query`; `FindReferences`:
    `symbolName`; `ReadFile`, `Member`: `memberName`; `GetMethodSource`, `ChangeSignature`: `methodName`; `InspectSymbol` and other
    snippet-only tools: none). A test asserts each entry names a real parameter of that tool.
  - `CandidateCallRenderer.RenderRow`: picks the first selection in the row's `Selections` whose keys all exist as parameters of
    `toolName` (through the tool signature lookup `ToolCallHint.Call(toolName, ...)` already uses), with `Name` mapped through
    `TargetNameParameters`. Until Step 11 lands, `containerName` maps to `containingType` on a tool that has that parameter
    instead (`// TODO: remove the containingType mapping after the containerName rename (Step 11)`). The call is the original
    arguments minus every selector parameter (`containerName`, `containingType`, `contextSnippet`, `lineBefore`, `lineAfter`,
    `preferredTarget`, `symbolKind`), with the name parameter replaced by `Name` when present, plus the selection, rendered with
    `ToolCallHint.Call`. No usable selection: `call` is `ReadFile` of the candidate's lines and `Selects` is false. Sets `Symbol`
    (fully qualified, with signature for methods), `Location` (`path:line`) and `Call`.
  - `AmbiguousCandidate`: `[JsonIgnore]` on `ContainingType`, `ContainingNamespace`, `IsTopLevel`, `Signature`, `ContextSnippet`
    and `LineBefore`; `Counted` is written only when false.
  - `ToolErrorMapper.ToResultError` (both overloads) renders every `AmbiguousCandidate` in the structured detail through
    `RenderRow`, reading `ToolCallContext.Current?.ToolName` and `.Arguments`, and copies the exception's `Trace` to
    `ResultError.Trace`. No context (engine tests): rows unchanged.
  - Messages: `BuildHintForCandidates` (same signature, 45 production callers unchanged), the `SyntaxTargetMessages` overload and
    inline builders, `RequireSingle` and `GetMemberSourceAsync`'s `ReadFile` text produce one fact sentence from one shared
    constant in `SyntaxTargetResolver` (`'<name>' matches <n> declarations. Each candidate's call selects it.`); the `retryCall`
    parameter of `RequireSingle` stays for its callers but is no longer printed (its first-line defect goes with it).
  - Update the listed tests to assert structured fields and the shared constant, never literals.
- Done when: `Build` 0 errors; `CandidateCallRendererTests` (container selection, signature selection, `ReadFile` row without
  `contextSnippet`, orienting call with `selects: false`, original non-selector arguments kept, no context leaves rows) and the
  listed test classes pass; `Ratchet` category green.
- Defaults: a test that pins old wording is updated to the shared constant and named in the report; any other failure is a RESCOPE.
- Effort: L

### Step 7 - selection notes and trace logging
- Files: `RoslynSentinel.Common/Resolution/CandidateCallRenderer.cs`, `RoslynSentinel.Common/ToolResultMarshaller.cs`,
  `RoslynSentinel.Common/SentinelCallToolResult.cs`, `RoslynSentinel.Server.Advanced/CallToolFailureHandler.cs`,
  `RoslynSentinel.Tests.Server/SelectionNoteTests.cs` (new)
- Depends on: 2, 6
- Lane: implementer-senior
- Effect: behaviour-changing: a payload implementing `ISelectionResult` with a non-null `Selection` gains one `otherData` note
  (source `Resolution`, severity Info): what was chosen, each alternative with its rendered call. Traces are logged.
- Change: `RenderSelectionNote` reuses `RenderRow` for the alternatives. `ToolResultMarshaller` (beside `WithNotFoundNotes`) adds
  the note on success and logs `Selection.Trace` or `ResultError.Trace` at Information with `ToolCallContext.Current` tool name and
  call id; `CallToolFailureHandler` logs the trace of a thrown error. `SentinelCallToolResult.WithAddedErrorItems` logs a Warning
  when it drops items because the payload is not `IOtherDataResult` (today it drops them silently, about `:460-478`).
- Done when: `Build` 0 errors; `SelectionNoteTests` (note added with calls; trace logged with tool name and call id; drop logs a
  Warning) pass.
- Defaults: a note is never added to an error result.
- Effort: M

### Step 8 - payloads that cannot carry a note get named results (Q30)
- Files: `RoslynSentinel.Common/Data/TypeHierarchyReport.cs`, `RoslynSentinel.Engines.Basic/SymbolNavigationEngine.cs`
  (`VerifyInterfaceCompletenessAsync` return type), `RoslynSentinel.Services.Basic/Navigation/SymbolNavigationService.cs`
  (`GetTypeInfo` anonymous `{ Hierarchy, Members }`, about `:336`), `RoslynSentinel.Tools.Advanced/AdvancedRefactoringTools.cs`
  (`SyncInterfaceTool`, about `:635`), `RoslynSentinel.Tests.Engines.Basic/SymbolNavigationEngineGapTests.cs` (about `:126`, `:137`),
  `RoslynSentinel.Tests.Engines.Basic/ResultStatusTests.cs` (about `:369-379`)
- Depends on: 7
- Lane: implementer-senior
- Effect: behaviour-changing (wire): `SyncInterface` verify returns an object with an `implementors` list instead of a bare
  array; `GetTypeInfo` keeps its keys (`hierarchy`, `members`); both can carry `otherData`.
- Change: `TypeHierarchyReport` implements `IOtherDataResult` and `ISelectionResult`. `VerifyInterfaceCompletenessAsync` returns
  `InterfaceCoverageResult(List<InterfaceImplementorCoverage> Implementors)` (`IOperationResult`, `IOtherDataResult`,
  `ISelectionResult`). `GetTypeInfo` returns `TypeInfoResult(TypeHierarchyReport Hierarchy, TypeMembersResult Members)` with the
  same interfaces. Check `Generate`'s decorator payload (`Tools.Experimental/CodeTransformTools.cs` about `:1191`): if it is not
  `IOtherDataResult`, give it the same treatment and add its file; otherwise leave it.
  NEW-DTO: InterfaceCoverageResult (Result, Engines.Basic.Navigation). Evaluated: List<InterfaceImplementorCoverage> - bare list
  cannot carry otherData or a selection. Wire impact: new tool output field(s).
  NEW-DTO: TypeInfoResult (Result, Services.Basic.Navigation). Evaluated: the anonymous object it replaces (checklist item 1);
  TypeMembersResult - members only. Wire impact: none (same keys).
- Done when: `Build` 0 errors; the two edited test classes and a new `TypeInfoResultTests.Wire_KeepsHierarchyAndMembersKeys` in
  `Tests.Engines.Basic` pass.
- Defaults: no field renames.
- Effort: M

### Step 9 - usage search refuses what D9 and D10 call ambiguous
- Files: `UsageTargetResolver.cs`, `SymbolNavigationEngine.cs`, `RoslynSentinel.Engines.Basic/SnippetSymbolLocator.cs`,
  `RoslynSentinel.Tests.Engines.Basic/UsageTargetSearchTests.cs` (new), `RoslynSentinel.Tests.Engines.Advanced/BugFixTests.cs`
  (callers test about `:1390`), `RoslynSentinel.Tests.Engines.Basic/MemberRefactoringTests.cs`,
  `RoslynSentinel.Tests.Resolution/Corpus/ResolverAdapters.cs`, `.../Corpus/AmbiguityCorpus.cs`
- Depends on: 5, 6, 7
- Lane: implementer-senior
- Effect: behaviour-changing: searches that silently picked one of several are Ambiguous with rendered calls; a type with its own
  constructors resolves to the type with a Q28 note; an unresolved target is NotFound, never zero results (Q24).
- Change:
  - File-scoped: remove the class-member preference set and the overload-key collapse (`GetOverloadKey`, about `:1519`, ignores the
    containing type). Candidates are distinct by declared symbol (`SymbolEqualityComparer` on `PartialDefinitionPart ?? symbol`).
    Any `BaseFieldDeclarationSyntax` maps to its symbol through the matching declarator. A type plus its own constructors is the
    type, returned with a `SelectionFact` (Q2), both paths.
  - Implementations purpose, both paths: apply the eligibility filter (file-scoped has none today), renaming
    `PreferImplementableMember` to `EligibleForImplementations`; an interface member beside a non-virtual implementer still resolves
    (`FindImplementations_InterfaceAndImplementerSameSignatureNoSnippet_DoesNotThrow` stays green). Callers purpose: delete
    `PreferClassMember`.
  - Explicit implementations: `SnippetSymbolLocator`'s expected-name match compares the last segment of `symbol.Name` (`IFoo.M`
    matches `M`).
  - By name: de-duplicate candidates by (file path, span); `containingType` uses `SyntaxTargetResolver.ContainerMatches` (exact chain,
    D9); with a snippet, try every candidate document: distinct resolved symbols, or one resolved and another ambiguous, are
    Ambiguous.
  - Not found versus empty (Q24/Q26): `FindImplementationsForMemberAsync` gets a `WithTarget` variant like callers, so a zero result
    names the target; a zero-result success carries the resolved doc-comment id as an `otherData` note through the Step 7 renderer.
  - Fix the XML doc of `FindCallersAsync` (it says all candidate locations are searched).
  - Corpus: add a `UsageTargetAsync` adapter (through the public engine) and an optional per-adapter expected outcome on
    `AmbiguityCase` where Q2 or eligibility legitimately differ.
  - Flip tests that assert preference, including `FindCallersAsync_NoFilePath_ClassInSameFileAsInterface_StillResolves`.
- Done when: `Build` 0 errors; `UsageTargetSearchTests`, `ResolverConformanceTests` and the edited classes pass.
- Defaults: a pinned test that asserts preference may be flipped and is named in the report; any other failure is a RESCOPE.
- Effort: M

### Step 10 - usage search takes a signature in the name and honours symbolKind
- Files: `UsageTargetResolver.cs`, `SymbolNavigationEngine.cs`, `RoslynSentinel.Services.Basic/Navigation/SymbolRelationshipService.cs`,
  `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs`, `RoslynSentinel.Tests.Tools.Basic/SearchUsageSelectorTests.cs` (new)
- Depends on: 9
- Lane: implementer-senior
- Effect: behaviour-changing: `Search(mode: callers, query: "Run(int)")` selects that overload; `symbolKind` filters usage modes;
  `Search` errors lose the `FindReferences failed:` prefix.
- Change:
  - `FindCallersWithTargetAsync` and `FindImplementationsForMemberAsync` gain trailing `string? signatureEntry = null,
    SymbolKindFilter symbolKind = SymbolKindFilter.any`, forwarded into `UsageTargetQuery`.
  - `SymbolRelationshipService.FindReferences`: `SignatureEntries.TrySplitSignature(symbolName, out var bareName)` at the top; pass the
    bare name, the entry and `symbolKind` on; drop the `FindReferences failed:` prefix from its catch (about `:440`). `DispatchSearch`
    passes `symbolKind`, uses the bare name for `AddZeroHitEvidence`, and deletes the "symbolKind is ignored" note.
  - By name, `GetSymbolsWithName` never returns constructors: with a signature or `symbolKind: method`, add the `InstanceConstructors`
    of the matched types (skip a record's implicit copy constructor).
  - Signature: keep candidates whose `DeclaringSyntaxReferences` contain a `BaseMethodDeclarationSyntax` that
    `SignatureEntries.MatchesSignature` accepts, and skip type folding. A primary constructor cannot be selected; the not-found says
    so.
  - Kind mapping for usage modes: `type` named types; `method` ordinary, explicit implementation and constructor; `property`
    including positional record properties; `field`; `event`.
  - A filter that empties a non-empty set: NotFound with rows (their selections render as calls).
  - `Search` `query` description: append `references/callers/implementations: Run(int) selects an overload.` (about 66 characters;
    `Search` cap 2550, budget rule in Execution rules).
- Done when: `Build` 0 errors; `SearchUsageSelectorTests` and `ClaudeLeanSchemaBudgetTests` pass.
- Defaults: a bare name and `symbolKind: any` behave as after Step 9; if the `Search` total exceeds its cap, shorten the sentence
  before raising.
- Effort: M

### Step 11 - containerName on every tool (Q35/Q38; blocked on plan_parameter_rename)
- Files: `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs` (`Search` about `:135`, `GetFileOutline` about `:51`),
  `RoslynSentinel.Tools.Basic/WorkspaceTools.cs` (facade about `:345`, `:360`), `RoslynSentinel.Tools.Basic/SymbolNavigationTools.cs`
  (`LocateSymbol` about `:26`), `RoslynSentinel.Tools.Basic/SymbolRelationshipTools.cs` (`FindReferences` about `:74`),
  `RoslynSentinel.Tools.Basic/QualifyCrefsTools.cs`, `RoslynSentinel.Tools.Basic/RefactoringExtractionDocsTools.cs`
  (`SummaryComment`'s `containingTypeName`, about `:56`), plus the files the renames and string fixes reach (43 named arguments in 17
  test files; quoted `"containingType"` in `AgentIdentityCapture.cs`, `SymbolNotFoundDetail.cs`, `NotFoundMemberInventory.cs`,
  `WorkspaceReadNavigationTools.cs` (`FindMisplacedSearchParameters`), `AsyncOptimizationEngine.cs` (10, check each),
  `Tests.Harness/FaultScenarios.cs:133`, `FaultScenariosTests.cs`, `SymbolNotFoundDetailTests.cs`,
  `AmbiguousCandidateTopLevelTypeTests.cs`, `LocateSymbolNotFoundCandidateTests.cs`, `SearchModeTests.cs`),
  `CandidateCallRenderer.cs` (remove the temporary mapping)
- Depends on: 10, and **`plan_parameter_rename` implemented** (out-of-run until then)
- Lane: implementer-sweep
- Effect: behaviour-changing (wire): the parameter is `containerName` on every tool.
- Change: one `RenameSymbol` call per tool parameter using the snippet targeting that plan adds (the exact parameter shape comes
  from that plan; seven calls). Then fix the quoted wire strings its `residualMentions` lists: hint text and `ReadString` keys
  name `containerName` (`AgentIdentityCapture` reads only `containerName`); a replayed tool call in a test fixture is updated;
  recorded transcript samples used as parser data (`Tests.ModelEval.ErrorVariants/TestData`) are left. No alias for the old name.
  Remove the Step 6 `containingType` mapping and its TODO. Service and engine C# parameter names may stay.
- Done when: `Build` 0 errors; `Search(mode: text, query: "\"containingType\"")` finds no production wire string except recorded
  data; `Tests.Tools.Basic`, `Tests.Harness` (`FaultScenariosTests`) and `ClaudeLeanSchemaBudgetTests` pass.
- Defaults: if the tool cannot rename a parameter, stop and report TOOL-GAP; never rename by hand (Q39).
- Effort: M

### Step 12 - Member(remove) precheck searches from the resolved declaration
- Files: `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs`, `SymbolNavigationEngine.cs`,
  `RoslynSentinel.Tests.Tools.Basic/MemberTargetToolTests.cs`
- Depends on: 9
- Lane: implementer
- Effect: behaviour-changing: the precheck cannot fail to resolve, or count another symbol, after the removal target resolved.
- Change: write `Remove_EventField_PrecheckResolves` first, without a `contextSnippet` (the precheck's `GetDeclaredSymbol` returns
  null for `event EventHandler X;` and its fallback handles only `FieldDeclarationSyntax`). Add
  `FindCallersOfDeclarationAsync(FilePathWrapper, TextSpan, CancellationToken)` and `FindImplementationsOfDeclarationAsync(...)` that
  take the declared symbols of `removalNode` in the same committed snapshot. For any `BaseFieldDeclarationSyntax` check every
  declarator (positional parameter: the property; ineligible for implementations: empty). `MemberRemoveAsync` uses them instead of
  the two by-name calls (about `:840-841`). Refusal text unchanged. Add `Remove_OneOfTwoVariables_SiblingUsed_IsRefused`.
- Done when: `Build` 0 errors; `MemberRemoveTests` and `MemberTargetToolTests` pass.
- Defaults: if the new test passes before the change, report it and drop this step. If a symbol cannot be obtained, keep refusing.
- Effort: S

### Step 13 - member view and ReadFile are strict; the read default and its setting
- Files: `SymbolNavigationEngine.cs` (`GetMemberSourceAsync`), `RoslynSentinel.Engines.Core/Resolution/SyntaxTargetResolver.cs`,
  `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs` (`MemberViewAsync`),
  `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs` (`ReadFile` member path),
  `RoslynSentinel.Common/Configuration/MemberReadDefaultOptions.cs` (new), `RoslynSentinel.Tools.Basic/WorkspaceTools.cs` (`ReadFile`
  `preferredTarget` description), `RoslynSentinel.Tools.Basic/RefactoringStructuralTools.cs` (`Member` description), tests
  (`MemberRefactoringTests.cs` including about `:3944-3950`, `ReadFileTests.cs` about `:853-861`, `MemberAddReplaceViewTests.cs` about
  `:100-107`, `MemberNotFoundDetailTests.cs`, `GenericContainerNameTests.cs`, `ResolverAdapters.cs`)
- Depends on: 6, 7
- Lane: implementer-senior
- Effect: behaviour-changing: with `preferredTarget` omitted, a type beats only its own constructors and any other same-named match
  is Ambiguous (Q31); `--member-read-default class` restores the type-beats-any-member pick with a Q28 note (Q34); an interface
  member plus a class member is Ambiguous.
- Change:
  - `GetMemberSourceAsync`: `preferredTarget` becomes nullable; null means strict (type over its own constructors only); `class` and
    `constructor` keep their meaning; the `class` pick returns a `SelectionFact` when other matches existed. Drop
    `PreferNonInterfaceMember`, the `requireContainerMatch` parameter (always strict) and every `FilterByContainingType` call (use
    `FilterByContainingTypeStrict`); several local functions of one name are Ambiguous. Flip the two hints that say "class returns
    the type's source" (about `:3187`, `:3239`).
  - `MemberReadDefaultOptions.Setting = StartupSetting.Enum<MemberReadDefault>("--member-read-default", ...)` with
    `ROSLYNSENTINEL_MEMBER_READ_DEFAULT`, values `strict` (default) and `class` (pattern: `ErrorPolicyOptions.ModeSetting`). The two
    services pass `class` when the tool's `preferredTarget` is omitted and the setting is `class`, else null.
  - `MemberSourceViewResult` and the `ReadFile` member result implement `ISelectionResult` if they do not already carry the note.
  - Delete `PreferNonInterfaceMember` and `FilterByContainingType`, their tests and the comments naming them (`SyntaxTargetResolver.cs`
    about `:545`). Log the deletion in `docs/current/references/reference_removed_code.md`.
  - `preferredTarget` descriptions (`ReadFile` 127 characters, `Member` 132): reword to hold under both settings, for example
    "Only with memberName. class: the type over any same-named member; constructor: the constructor. Omitted: the server's
    member-read default." Budget rule in Execution rules.
- Done when: `Build` 0 errors; the listed test classes pass, plus new `MemberReadDefaultTests` (scenario rows 1-4 and 6 under each
  setting); `Search(mode: text, query: "PreferNonInterfaceMember|bool requireContainerMatch|requireContainerMatch:")` finds nothing
  in `.cs` files (`RequireContainerMatchAsync` in `MemberEditEngine` is unrelated); `ClaudeLeanSchemaBudgetTests` pass.
- Defaults: `MemberRefactoringTests` cases that pin "container names the type itself" stay green unchanged.
- Effort: L

### Step 14 - GetMethodSource stops preferring and widening
- Files: `RoslynSentinel.Services.Basic/Navigation/WorkspaceReadNavigationService.cs`, `RoslynSentinel.Tests.Tools.Basic/GetMethodSourceTests.cs`
- Depends on: 6, 13
- Lane: implementer
- Effect: behaviour-changing: wrong case is MethodNotFound with the case-only match as a row; interface plus implementation is
  Ambiguous; the name miss carries rows instead of placeholder calls.
- Change: remove the case-insensitive member fallback, the case-insensitive local-function match used for resolution and the
  interface-yield rule (find them by their comments; anchors moved with the paging plan). `FindLocalFunctions` also feeds the
  not-found builder: keep case-only suggestions there, as rows. `BuildCandidateRows` (about `:251-259`) fills `Selections` (name
  with signature, `containerName`) instead of full declaration text and the attribute line; the name-miss `GetMethodSource` hint
  with `"<filePath>"` placeholders (about `:228`) goes, and the not-found carries the rows as structured detail (about `:242`).
- Done when: `Build` 0 errors; `GetMethodSourceTests` pass.
- Defaults: the local-function fallback (Q3) and plan 3's signature rules are unchanged.
- Effort: S

### Step 15 - call graph refuses instead of preferring
- Files: `SymbolNavigationEngine.cs`, `RoslynSentinel.Tests.Engines.Advanced/BugFixTests.cs` (about `:1302`, `:1326`),
  `RoslynSentinel.Tests.Engines.Basic/CallGraphNullReturnRegressionTests.cs`, `RoslynSentinel.Tests.Tools.Advanced/AmbiguousNameTargetToolTests.cs`
  (about `:96-228`), `RoslynSentinel.Tests.Battery.Basic/BatteryTwentyTwoTests.cs` (about `:678-709`; confirm the project with
  `Search`)
- Depends on: 9
- Lane: implementer-senior
- Effect: behaviour-changing: `GetCallGraph` is Ambiguous for an interface plus class pair without a snippet; a callee that does not
  bind to exactly one symbol is left out (Q15).
- Change: `ResolveCallGraphMethod` (about `:1200`) drops the class-over-interface preference and calls `NameTargetLookup.RequireSingle`
  (its `AntiPatternEngine` caller gets the same rule). `BuildCallGraphNodeAsync` uses `Symbol`, else `CandidateSymbols` only when it
  holds exactly one. Update the listed tests; add `CallGraph_InterfacePair_IsAmbiguous` and `CallGraph_TwoCandidateCallee_IsOmitted`.
- Done when: `Build` 0 errors; the listed test classes pass.
- Defaults: other `RequireSinglePreferringInterfacePair` callers are untouched.
- Effort: S

### Step 16 - the type-name picks use TypeNameLookup
- Files: `SymbolNavigationEngine.cs`, `RoslynSentinel.Engines.Advanced/CloneDetectionEngine.cs`,
  `RoslynSentinel.Engines.Advanced/CodeGenerationEngine.cs`, `RoslynSentinel.Engines.Basic/CompilerErrorLookupHelper.cs`,
  `RoslynSentinel.Tests.Tools.Basic/TypeNameLookupToolTests.cs` (new),
  `RoslynSentinel.Tests.Engines.Advanced/CodeGenerationTypeLookupTests.cs` (new; `Tests.Tools.Basic` references neither
  `Engines.Advanced` nor `Tools.Experimental`)
- Depends on: 4, 8, 9
- Lane: implementer-senior
- Effect: behaviour-changing: same-named types are Ambiguous with calls; a dotted name resolves; a missing type or project is
  NotFound instead of an empty list (Q26); an arity pick carries a note.
- Change: replace the first-project picks in `FindAllImplementationsAsync` (about `:643`), `GetTypeMembersDetailAsync` (about `:719`),
  `VerifyInterfaceCompletenessAsync` (about `:819`), `FindExtensionMethodsAsync` (about `:885`; one lookup over the solution; a
  metadata type name keeps today's name-string matching), `GetTypeHierarchyAsync` (about `:3362`),
  `FindStructuralInterfaceMatchesAsync` (about `:3515`), `CloneDetectionEngine` (about `:98`) and `CodeGenerationEngine` (about `:764`;
  derive generated names from `symbol.Name`). Results carry the lookup's `SelectionFact` through `ISelectionResult` (Step 8 types).
  Add optional `containerName` to the engine methods Step 17 forwards to. `CompilerErrorLookupHelper` (about `:445-512`, `:571-603`)
  passes full names, catches `ToolNotFoundException` and `ToolAmbiguousMatchException` per candidate instead of one `catch` around
  the whole `foreach`, so one clash does not empty the hint list, and ignores selections. `SymbolNavigationService.GetTypeInfo`
  (about `:290-325`) stops reading an empty member list as "type may not exist". `SyncInterface` and `Generate` have no
  `containerName`: their rows' rendered calls carry the fully qualified name. The duplicate-hierarchy scan has only a root type name,
  so two projects declaring the same full name stay Ambiguous there (accepted limit).
- Done when: `Build` 0 errors; `TypeNameLookupToolTests`, `CodeGenerationTypeLookupTests` and the existing compiler-error hint tests
  pass.
- Defaults: a found type with no results returns its empty result.
- Effort: M

### Step 17 - QuerySymbolRelationships and GetTypeInfo take containerName
- Files: `RoslynSentinel.Tools.Basic/SymbolRelationshipTools.cs`, `RoslynSentinel.Tools.Basic/SymbolNavigationTools.cs`,
  `RoslynSentinel.Services.Basic/Navigation/SymbolRelationshipService.cs`, `RoslynSentinel.Services.Basic/Navigation/SymbolNavigationService.cs`,
  `TypeNameLookupToolTests.cs`
- Depends on: 16
- Lane: implementer-senior
- Effect: behaviour-changing: an optional parameter on two non-lean tools (0 claude-lean characters); the broaden-on-empty pass
  handles not-found explicitly.
- Change: `string? containerName = null` with `[Description(ToolParams.ContainerName)]` on both tools, forwarded to the engine. On
  `QuerySymbolRelationships` it applies to `implementorsOf` and `extensionsFor`; with another `searchKind` it is InvalidArgument naming
  those two. The broaden pass (about `:99-165`) runs on a `ToolNotFoundException` from the primary kind (it ran on an empty list
  before Step 16) and replaces its bare `catch` with the two typed exceptions; a found-empty primary result is returned as empty.
- Done when: `Build` 0 errors; `TypeNameLookupToolTests` pass (including `ContainerName_SelectsNamespace`,
  `ContainerName_WrongKind_IsInvalidArgument`, `QueryRelationships_MissingType_StillBroadens`).
- Defaults: null behaves as today.
- Effort: S

### Step 18 - variable trace is strict (parent D19)
- Files: `SymbolNavigationEngine.cs`, `RoslynSentinel.Tools.Advanced/IntelligenceTools.cs`,
  `RoslynSentinel.Tests.Battery.Advanced/BatteryThirtyFiveTests.cs`, `RoslynSentinel.Tests.Tools.Advanced/SymbolNavigationMissAdvancedTests.cs`,
  `.../AmbiguousNameTargetToolTests.cs`
- Depends on: 9
- Lane: implementer-senior
- Effect: behaviour-changing: Q5; misses and ambiguities are typed errors with rows.
- Change: in `TraceVariableLifetimeAsync` (about `:2346`) collect declarators and parameters named `variableName` on the exact line,
  narrowed by the new optional `contextSnippet` (tool and engine); one traces; several throw `ToolAmbiguousMatchException` with rows;
  none throws `ToolNotFoundException` listing every line that declares the name as rows (`VariableLifetimeReport` has no carrier for
  rows, so the engine throws instead of returning `Error`/`ErrorCode`; the tool's `GetFileOutline` hint stays). Remove the 5-line
  widening and the `declarators[0]` picks. `MissingTargetKinds` has no variable kind: add `Variable` (one definition) and map it.
- Done when: `Build` 0 errors; the three test classes pass.
- Defaults: no support for foreach, pattern or `out var` variables (leave a `// TODO:` and an INBOX line).
- Effort: M

### Step 19 - snippet and row picks: symbol info, blast radius, rename preview, attribute rows, constructor view
- Files: `SnippetSymbolLocator.cs`, `SymbolNavigationEngine.cs`, `RoslynSentinel.Engines.Basic/ImpactAnalyzer.cs`,
  `RoslynSentinel.Engines.Basic/DiscoveryEngine.cs`, `RoslynSentinel.Engines.Basic/SignatureEditEngine.cs`,
  `RoslynSentinel.Services.Basic/Navigation/SymbolNavigationService.cs`, `RoslynSentinel.Tests.Engines.Basic/SnippetPickTests.cs` (new)
- Depends on: 9
- Lane: implementer-senior
- Effect: behaviour-changing.
- Change:
  - `SnippetSymbolLocator.ResolveForInspectionAsync(Document, string contextSnippet, string? lineBefore, string? lineAfter,
    CancellationToken)`, used by symbol info and blast radius (Q4): a snippet resolves only when it declares exactly one name or holds
    exactly one distinct symbol-naming identifier; otherwise `ToolAmbiguousMatchException` with one row per identifier, each with a
    verified snippet starting at it.
  - `ImpactAnalyzer` loses the ancestor walk (about `:63-69`); its NotFound branch covers null; a `ToolException` propagates instead
    of becoming `ImpactReport.Error`, so its structured detail survives.
  - `SymbolNavigationService.InspectSymbol`: the NotFound catch (about `:261-270`) keeps `StructuredDetail` and facts (map through
    `ToolErrorMapper`, not a message rebuild).
  - `PreviewRenameImpact` (`DiscoveryEngine.cs` about `:581`): resolve with the `expectedName` overload of `FindSymbolAtSnippetAsync`;
    on null, resolve once more without the name only to word the NotFound; report the resolved name. The docCommentId path is
    unchanged.
  - Attribute usage rows (about `:687`): fill `DocCommentId`, namespace and project only when exactly one symbol matches the row's
    location; otherwise null.
  - `GetConstructorParametersAsync` (about `:487-501`): ignore static constructors; a `contextSnippet` inside a constructor
    declaration selects it; otherwise several instance constructors are Ambiguous with rows. Remove the INBOX line it closes.
- Done when: `Build` 0 errors; `SnippetPickTests` pass.
- Defaults: `public void Foo()` and a usage snippet with one identifier behave as today.
- Effort: M

### Step 20 - the ratchet catches symbol picks
- Files: `RoslynSentinel.Tests.Engines.Basic/FirstMatchRatchetTests.cs`, `docs/known-symbol-picks.txt` (new),
  `docs/current/findings/finding_write_capable_symbol_picks_remaining.md` (new)
- Depends on: 1-19 (Step 11 not required)
- Lane: implementer-senior
- Effect: text-neutral (test only)
- Change: add `SymbolPicks_AreOnlyInTheBaseline`, a syntax scan of every production project (including `Server.*`, `AgentLoop`,
  `Utilities.*`). It counts per `file::member`: invocations named exactly `First`, `FirstOrDefault`, `Last`, `LastOrDefault`,
  `ElementAt(0)`, and `[0]` element access, whose receiver chain text contains `OfType<..Syntax|..Symbol>`, `GetSymbolsWithName`,
  `GetMembers`, `GetTypeMembers`, `DescendantNodes`, `DescendantTokens`, `CandidateSymbols`, `DeclaringSyntaxReferences`,
  `GetTypeByMetadataName`, `LocateSymbol`, or an identifier ending in `matches`, `candidates`, `decls`, `declared`, `declarators` or
  `symbols` (any case); and every call to a `Prefer*` method, `RequireSinglePreferringInterfacePair` or
  `ResolveBySnippetTrustingSingleCandidate`. Excluded: chains through `Ancestors*`, `FirstAncestorOrSelf` or `.Parent`; chains through
  `Locations`; lambdas reading `Span`, `SpanStart`, `GetLocation` or `GetLineSpan`. Baseline lines are `count<TAB>file::member`,
  shrink-only (a count above or below fails; the failure prints the new line). Fix the existing test so `string.Equals(a, b)`
  inspects both arguments; new in-code baseline entries that causes are allowed with reasons. Add parse-snippet unit tests for the
  matcher (a `.Where(..).First()` over `candidates` is counted; an `Ancestors()` chain is not). The finding lists every baselined
  entry reachable from a writing tool, with the tool (Advanced and Experimental are the Q9 exception; Basic ones are plan 5).
- Done when: all `FirstMatchRatchetTests` pass.
- Defaults: the estimate is 150-200 picks (sampled 2026-12-10, about 72 hits classified by line); above 300, RESCOPE rather than
  baseline.
- Effort: M

### Step 21 - pins, docs, close
- Files: tool-surface goldens (`Tests.Harness/ToolSurfaceGolden`, `Tests.ModelEval/ToolSurfaceGolden`),
  `docs/current/references/reference_selector_gap_options.md`, the finding, the parent plan, `docs/current/TODO.md`, the roadmap Phase 5
  entry for ready-call rendering
- Depends on: 1-20 (Step 11 if it has landed)
- Lane: main session
- Effect: text-neutral
- Change: `.\scripts\Test-ClaudeLeanSurface.ps1`; regenerate both golden sets (plan 3, Step 11 commands) and check only `Search`,
  `FindReferences`, `LocateSymbol`, `GetFileOutline`, `QualifyCrefs`, `SummaryComment` (Step 11), `ReadFile`, `Member` (Step 13),
  `QuerySymbolRelationships`, `GetTypeInfo` (Step 17) and `TraceVariableLifetime` (Step 18) lines moved; `Search(mode: text, query:
  "NotImplementedException")` over the plan's new files finds no stub; update the selector-gap doc; record in roadmap Phase 5 that
  ready-call rendering exists for the shared lookups; finding Status; parent Progress and D6 check (Q8 and Q9 exceptions); full suite
  once. If Step 11 has not landed, the plan stays IN PROGRESS with Step 11 open, and the TODO.md line says so.
- Done when: full suite 0 failed; `Build` 0 errors; plan IMPLEMENTED and closed (or IN PROGRESS with only Step 11 open).
- Defaults: a golden diff on another tool is a RESCOPE.
- Effort: S

## Test table

Fixtures are in-process: `FW` = `FakeWorkspaceManager` with `TestSolutionBuilder`; `IMW` = `InMemoryWorkspace.Create`; `S` = parsed
source text; `TC` = a `ToolCallContext` set by the test with a tool name and arguments. Asserts use `ErrorCode`, structured rows
(`Symbol`, `Call`, `Selects`, `Selections`), DTO fields, `OtherData` items and the shared message constant, never literals. Pass
criterion: the assert holds; a row marked `*` fails before its step.

| Step | Test (class.method) | Behaviour | Fixture | Asserts |
| --- | --- | --- | --- | --- |
| 1 | existing usage-search tests | extraction | as is | unchanged, green |
| 2 | build plus stub search | skeleton | none | 0 errors, 2 stubs |
| 3 | `DeclarationLinesTests` (attributed method, multi-line field, enum member) | identifier line | S | line numbers |
| 4 | `TypeNameLookupTests` (two namespaces; two projects; linked file; partial; arity pick*; dotted; global; container; missing project) | Q6, Q26 | FW | symbol, `Selection`, code, rows |
| 5 | `CandidateSelectionBuilderTests` (overload signature; full container chain; widened snippet; no selector) | Q16 | S | `Selections` |
| 6 | `CandidateCallRendererTests` (container; signature; ReadFile without snippet; orienting call; arguments kept; no context) | Q37 | TC | `Call`, `Selects`, `Symbol`, `Location` |
| 6 | updated hint-text classes | Q22 | as is | shared constant |
| 7 | `SelectionNoteTests` (note with calls; trace logged with tool name and call id; drop logs Warning) | Q28, Q29, Q30 | TC | `OtherData`, log records |
| 8 | `SymbolNavigationEngineGapTests` (coverage result); `TypeInfoResultTests.Wire_KeepsHierarchyAndMembersKeys` | Q30 | FW, S | type, JSON keys |
| 9 | `UsageTargetSearchTests.FileScoped_SameNameUnrelatedTypes_IsAmbiguous`* | D10 | FW | `Ambiguous`, 2 rows with selections |
| 9 | `.ByName_InterfaceAndImplementer_Callers_IsAmbiguous`* | Q1 | FW | `Ambiguous` |
| 9 | `.ByName_InterfaceAndImplementer_Implementations_Resolves` | eligibility | FW | the interface member's implementations |
| 9 | `.ByName_DottedContainer_ExactChain`* | D9 | FW | member; wrong namespace NotFound with rows |
| 9 | `.ByName_SnippetMatchingTwoDocuments_IsAmbiguous`* | snippet | FW | `Ambiguous` |
| 9 | `.ByName_LinkedFile_CountsOnce` | de-dup | FW | resolves |
| 9 | `.FileScoped_TypeWithOwnConstructor_ResolvesTypeWithSelection`* | Q2, Q28 | FW | type, `Selection` |
| 9 | `.FileScoped_ExplicitImplementation_SnippetSelectsIt`* | explicit impl | FW | that member's references |
| 9 | `.Implementations_ZeroResults_NamesTarget`*, `.UnresolvedTarget_IsNotFoundNotEmpty` | Q24, Q26 | FW | doc-comment id note; `NotFound` |
| 9 | `ResolverConformanceTests` via `UsageTargetAsync` | corpus | FW | corpus outcomes |
| 10 | `SearchUsageSelectorTests.Callers_SignatureInQuery_SelectsOverload`* | signature | FW | only that overload's call sites |
| 10 | `.Implementations_SignatureInQuery_SelectsOverload`* | signature | FW | only that overload's implementations |
| 10 | `.Callers_SignatureMiss_ListsRows`* | miss | FW | `NotFound`, rows |
| 10 | `.Callers_SymbolKindPicksTypeOverMember`*, `.Callers_SymbolKindMethod_SelectsConstructor`* | symbolKind | FW | type; construction sites |
| 10 | `.FindReferences_SignatureInSymbolName`*, `.Search_ErrorHasNoFindReferencesPrefix`* | wire | FW | same results; message start |
| 11 | `Tests.Tools.Basic`, `FaultScenariosTests`, `ClaudeLeanSchemaBudgetTests` | rename | as is | green |
| 12 | `MemberTargetToolTests.Remove_EventField_PrecheckResolves`* | precheck | IMW | not an error, member gone |
| 12 | `MemberTargetToolTests.Remove_OneOfTwoVariables_SiblingUsed_IsRefused` | precheck | IMW | `InvalidArgument`, file unchanged |
| 13 | `MemberReadDefaultTests` (rows 1-4 and 6 under `strict`* and `class`) | Q31, Q34 | FW | `Ambiguous` or source plus `Selection` |
| 13 | `MemberRefactoringTests.View_InterfaceAndClassMember_IsAmbiguous`*, `.View_TwoLocalFunctionsSameName_IsAmbiguous` | strict view | FW | `Ambiguous` |
| 14 | `GetMethodSourceTests.WrongCase_IsNotFoundWithRow`*, `.InterfaceAndImplementation_IsAmbiguous`*, `.NameMiss_HasRowsNoPlaceholders`* | Q3, defects | FW | code, rows |
| 15 | `BugFixTests.CallGraph_InterfacePair_IsAmbiguous`*, `.CallGraph_TwoCandidateCallee_IsOmitted`* | Q15 | FW | `Ambiguous`; no child node |
| 16 | `TypeNameLookupToolTests.Hierarchy_TwoNamespaces_IsAmbiguous`*, `.Hierarchy_MissingType_IsNotFound`* | Q26 | FW | codes, rows |
| 16 | `CodeGenerationTypeLookupTests.Decorator_TwoSameNamedInterfaces_IsAmbiguous`* | picks | FW | `ToolAmbiguousMatchException`, 2 rows |
| 16 | `TypeNameLookupToolTests.CompilerHint_OneClash_KeepsOtherCandidates`* | helper | FW | hint rows |
| 17 | `.ContainerName_SelectsNamespace`*, `.ContainerName_WrongKind_IsInvalidArgument`*, `.QueryRelationships_MissingType_StillBroadens` | containerName | FW | result; code; broadened |
| 18 | `BatteryThirtyFiveTests.Trace_*` (off line*, two on one line*, parameter plus local*, snippet selects*) | Q5 | FW | code, rows |
| 19 | `SnippetPickTests` (two names in a return*; `return;` blast radius*; rename mismatch*; attribute row with overloads*; two constructors*; snippet in constructor*; InspectSymbol NotFound keeps rows*) | Q4, defects | S, FW | code, rows or null fields |
| 20 | `FirstMatchRatchetTests.SymbolPicks_AreOnlyInTheBaseline` and matcher unit tests | Q8 | S | baseline |

## Tool probes

- Step 1 moves code with `Member` and `CreateFile`; Step 3 uses `CreateFile` plus `Member` forwarders; no semantic move route.
- Step 11: no current tool renames a parameter (probed 2026-12-10 on `96af5ee4`: `Search(mode: symbol)` returns no parameter;
  `ChangeSignature` "Cannot change an existing parameter's type or name"; `ParameterEdit` has no rename action). `InspectSymbol` with a
  snippet at a parameter use resolves the parameter and its blast radius lists named arguments (3 sites, 2 projects). The step waits
  for `plan_parameter_rename` and is re-probed with its tool before the run.
- Step 21 reuses plan 3's golden route (`RunTest(environment: ...)`, run 2026-12-10, `f6670a40`).

## Out of scope

Parent D3 and D32; control and data flow; the selector eval (D27); `RequireSinglePreferringInterfacePair` callers other than the call
graph; Basic write-side picks (plan 5); Advanced and Experimental write picks (Q9); `lineBefore` removal (Q25); the trace and
ready-call rendering for lookups outside this plan (roadmap Phase 5); a wire trace-detail knob (Q29, deferred).

## Risks and open decisions

- **Q1, Q3 and Q6-Q15 were taken as recommended while the owner was away** and not revisited since; changing Q1 or Q3 changes
  Steps 9 or 14, changing Q7 changes Steps 1 and 9-12.
- **Step 11 waits on another plan.** If `plan_parameter_rename` changes shape (for example a `parameterName` instead of a snippet),
  Step 11's call shape follows it; the temporary `containingType` mapping in the renderer covers the gap until then.
- **Q1 raises the Ambiguous rate on the tool that already has the most.** Every by-name caller search of an interface member with an
  implementation or a test fake needs one more call; Q16/Q37 make that call exact.
- **Step 6 is large** (rendering, wire fields and about 15 test classes). Mitigation: Step 5 lands the values first, text-neutral;
  Step 6 has one renderer and one message constant.
- **Rendering depends on the original arguments** stored on `ToolCallContext`; with no context (engine tests, other hosts) rows stay
  unrendered. Tests cover both.
- **Step 1 is a large hand move** in a 3838-line class. Mitigation: text-neutral, full engine tests before Step 9.
- Unprobed: constructor symbol naming (Step 10) and explicit-implementation naming (Step 9) rest on Roslyn's symbol names; their
  tests settle them. Whether `Generate`'s decorator payload is `IOtherDataResult` (Step 8 checks).
- Possible write defect found by a review, not part of this plan: `Member(remove)` of one variable in `int a, b;` removes the whole
  declaration (INBOX).
- Ratchet noise was sampled, not measured; Step 20 has a stop at 300.
