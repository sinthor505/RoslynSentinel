# Plan: resolver plan 4 - read-side lookups refuse wrong or ambiguous targets, type lookups take a container, and the ratchet catches pick patterns

**Status:** DRAFT 2026-12-10. plan-design phase 7: 0 of 39 questions open; Steps to be rewritten next; the rename step waits on plan_parameter_rename; then the Steps are rewritten per "Rewrite notes" and "Re-grounding", then a fresh readiness review (the earlier clean review no longer holds), then plan 5.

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

## Rewrite notes (2026-12-10, for folding the decisions above into the steps)

All owner questions are settled. The Steps below predate Q16-Q29 and must be rewritten, then a fresh readiness review run (plan-design
phase 8), then plan 5 (`plan_resolver_write_residue`) written. Expected about 16-17 steps. Inputs:

- **New early step (after Step 1): checked selector values and trace.** In `SyntaxTargetResolver`'s row builder
  (`BuildDeclarationCandidates`/`DescribeNode`) and `SymbolNavigationEngine.BuildAmbiguousCandidates`: snippet from the identifier line
  (reuse private `SyntaxTargetMessages.DeclarationLine`), widened multi-line snippet when that line is not unique (never `lineBefore`),
  verified to select exactly that candidate; `containingType` only when its full chain is unique among candidates (by-name rows carry a
  simple name today); signature only for overloads. Add `ResolutionTrace` and the selection fact (Q28) with a service-layer renderer
  to a payload `otherData` note. Replace the `BuildHintForCandidates` text (`SyntaxTargetResolver.cs:489`, about 41 production callers in
  6 Engines.Basic files: DeclarationModifier 15, SignatureEdit 10, MemberEdit 8, SymbolNavigation 7, SyntaxTargetMessages 2,
  BasicRefactoring 1; 23 test references) with direction-free text listing the checked values (Q22).
- **Recovery audit defects to fix in that step or the named steps:** `NameTargetLookup.RequireSingle`'s `retryCall(firstLine)` uses the
  node's first line (attribute line) and omits `lineBefore`; `SymbolNavigationService.InspectSymbol` NotFound catch rebuilds
  `ResultError` from the message and drops `StructuredDetail` (Step 12); container-miss NotFound passes no rows (Step 2);
  `GetMethodSource` name-miss prints placeholder `"<filePath>"` calls and its rows' `Signature` is full declaration text, not the
  `Run(int)` entry (Step 6); `ReadFile` ambiguity text never offers its own `containerName` (Step 5); `TraceVariableLifetime` returns
  prose with no rows (Step 11); `Search` errors are prefixed `FindReferences failed:` (`SymbolRelationshipService.FindReferences` catch).
  The good model to copy: `SymbolNotFoundDetail.RenderCandidates` (per-candidate calls, top 3).
- **Q2 / D14 reopen:** Steps 2-3 (usage type over own constructor, disclosed); Step 5 (`GetMemberSourceAsync` default to the type;
  `ReadFile` `preferredTarget` default `class`, lean schema description change, tests pinning the constructor default).
- **Q4:** Step 12 rule is the stricter one (declares exactly one name, or exactly one distinct symbol-naming identifier).
- **Q24/Q26:** every engine method touched separates not found (throw) from found-empty; tests for both; zero-result success names the
  resolved target's doc-comment id.
- **Q23:** engines attach facts and list values tool-neutrally; no new `ToolCallHint` uses in engines; ready-call rendering is roadmap
  Phase 5 (already recorded there). Plan 3's existing `GetMethodSource` retry calls stay.
- **Overlap:** a peer session had uncommitted edits in `WorkspaceReadNavigationService.cs` and `WorkspaceReadNavigationTools.cs`
  (large-result work) at 2026-12-10; re-check `Git(status)` before Steps 3 and 6.
- **Plan 5 inputs (Q17-Q21), open Basic write sites at `76a1ae6f`:** (1) `ChangeSignaturePrimaryConstructor.FindTypeWithPrimaryConstructor`
  ignores `containerName` (lean ChangeSignature) plus delete the stale TODO in `SignatureEditEngine.RemoveConstructorParameterAsync`;
  (2) `MemberMoveEngine.MoveMembersToBaseTypeAsync` (:930) ignores `targetFilePath` for a partial base (lean MoveMember);
  (3) `DeclarationModifierEngine.ReplaceAttributeAsync` (:829) and `ApplyAttributeBatchAsync` (:531) first duplicate attribute, fix per
  Q19; (4) `MsToolAugmentEngine.ExtractMethodSafeAsync` (:1874) and `ExtractConstantSafeAsync` (:1132, :1185) re-find by simple name and
  first literal, track the node, Q20; (5) `NamedArgumentsEngine.ResolveTargetAsync` (:218) first project for a doc-comment id (Q21) and
  `NamedArgumentsService` (:65) / `QualifyCrefsService` (:60) raw `ResolveFromWire` instead of `WriteTargetResolver` (D13). Q18: leave
  `MemberMoveEngine` :613/:700 TODOs. Five S slices, about 6 steps, refusals use the plan 4 helper.
- **Readiness (plan-design): independent review found no blockers at `61d7a691`, 2026-12-10** (two fresh review rounds plus a
  re-check; two small edits followed). It holds for Q1-Q15 as written; a changed answer needs the touched steps re-checked.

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
  exception (refusals) or the returned lookup result (picks) and is logged where a logger and `ToolCallContext` exist (the
  service, or `ToolErrorMapper` for errors), at Information, with tool name and call id. No static logger.
- **Placement:** `CandidateSelector`, `SelectionFact` and the trace record sit in `RoslynSentinel.Common.Resolution` (target
  home `Engines.Core`), because `AmbiguousCandidate` and the result payloads are in `Common`. Never top-level `Common`.
- **Verification helpers move down:** what `Engines.Core` row builders need from `SyntaxTargetMessages.DeclarationLine`
  (extended to every declaration kind) and `MemberSelection` (`SignatureEntryOf`, `MatchesSignature`) moves to
  `Engines.Core/Resolution`; `Engines.Basic` callers use the moved members.
- **`select` shape:** a nullable `Select` property on `AmbiguousCandidate` (omitted when null) of a new record with nullable
  `ContainerName`, `Name`, `ContextSnippet`, `PreferredTarget`, `SymbolKind` (omitted when null). A row's `select` is a complete
  set: sending all its keys with the original call picks that row. The row builders take the selectors the calling tool accepts
  (a flags value passed down by the service, not a tool name), so `ReadFile` rows never offer `contextSnippet`.
- **Q24 zero-result naming:** an `otherData` note through the same renderer as the Q28 note, not a new result field.
- **Descriptions:** the `ReadFile` and `Member` `preferredTarget` descriptions are rewritten to hold under both Q34 values; trim
  before raising the claude-lean budget (measured + 20 when a raise is unavoidable).

## Current design

Built: `UsageTargetResolver` (one place for usage-target resolution) with strict D9/D10 rules, signature and `symbolKind`
narrowing; strict member reads and call graph; one `TypeNameLookup` for type-by-name with `containerName` on
`QuerySymbolRelationships` and `GetTypeInfo`; strict variable trace, symbol info, blast radius, rename preview, attribute row ids and
constructor view; helper deletion; a wider ratchet.
Left out: D3 and D32; new selectors beyond the ones named; the 42 callers of `RequireSinglePreferringInterfacePair` (kept helper);
`symbolKind` on `FindReferences`; foreach, pattern and `out var` variables in the trace.
Simplest version (checklist item 7): patch the two resolution branches in place. Rejected: every rule would be written twice in a
3839-line class; the extraction is the enabling step.
Exceptions: Q8 and Q9.

## Execution rules

Run mode: Batched (fourteen steps; most edit `SymbolNavigationEngine.cs`, so they run in order).

Baseline: 0 failing tests at `f6670a40` (full suite, plan 3 close); Step 1 starts from a clean tree and records the hash. Compare
build warnings with `docs/known-build-warnings.*.txt`. Tool-surface goldens go red when Step 3, 10 or 11 changes a schema and stay
red until Step 14; that is not a regression.

Overlap: `plan_unknown_parameter_rejection_reduction` (IN PROGRESS) names `WorkspaceReadNavigationService.cs`; re-check `Git(status)`
and its Status line before Step 6. Re-run `ListAgents` at the start.

Tool authoring rules for every step that changes an error, hint or not-found text: no raw exception text or internal paths in a
`ResultError`; a not-found rules out scope, name-shape, container and kind mistakes before claiming absence, states what was searched
and names the next call; text carries facts and options only, never policy; hand-written tool-call strings use
`ToolCallHint.Call/Next`. Ambiguous errors carry `AmbiguousCandidate` rows, and the text offers only a parameter the tool has and
that can split those candidates.

Placement (checklist item 4): edits to `SymbolNavigationEngine.cs` (3839 lines) and `SignatureEditEngine.cs` after Step 1 change
existing members in place; new logic lives in `UsageTargetResolver`, `TypeNameLookup` and `SnippetSymbolLocator`.

Line numbers are from `f6670a40`; find members by name. Tiers: `.claude/implementer-tiers.json`, depth tier 1 (3 files, 15 edits).

| Step | Files | Edits | Call sites | Projects | Fits tier 1 | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 3 | large move | usage search: 73 text hits in 9 files (unchanged) | 2 | no | implementer-senior |
| 2 | about 6 | about 25 | same | 4 | no | implementer-senior |
| 3 | 5 | about 14 | 2 service calls | 4 | no | implementer-senior |
| 4 | 3 | about 8 | 2 | 3 | yes | implementer |
| 5 | about 10 | about 30 | `GetMemberSourceAsync`: 2 production, about 20 test | 5 | no | implementer-senior |
| 6 | 2 | about 10 | 0 signature changes | 2 | yes | implementer |
| 7 | 2 | about 10 | 2 | 2 | yes | implementer |
| 8 | 2 | about 15 | 0 | 2 | yes | implementer |
| 9 | 5 | about 18 | hint helper plus engine | 3 | no | implementer-senior |
| 10 | 5 | about 15 | 4 | 3 | no | implementer-senior |
| 11 | 5 | about 14 | 1 production | 3 | no | implementer-senior |
| 12 | about 7 | about 22 | 3 | 3 | no | implementer-senior |
| 13 | 3 | about 10 | 0 | 1 | no (judgement) | implementer-senior |
| 14 | goldens, docs | n/a | n/a | n/a | n/a | main session |

Pairs (disjoint files, one build at a time): Steps 6 and 8; Steps 7 and 8.

## Steps

### Step 1 - move usage target resolution into UsageTargetResolver
- Files: `RoslynSentinel.Engines.Basic/SymbolNavigationEngine.cs`, `RoslynSentinel.Engines.Basic/UsageTargetResolver.cs` (new),
  `RoslynSentinel.Tests.Engines.Basic/FirstMatchRatchetTests.cs`
- Depends on: none
- Lane: implementer-senior
- Effect: text-neutral (same results, same message text)
- Change: the target-resolution halves of `FindCallersWithTargetAsync` and `FindImplementationsForMemberAsync` move into one
  `internal` class `UsageTargetResolver`, which takes the workspace manager, the logger and the callable-tool predicate the engine
  uses today. If it names a `RoslynSentinel.Services.*` namespace (`ToolCallHint`), add the file to
  `docs/known-services-namespace-users.txt` (`LayeringRatchetTests`).
  Contract: `record UsageTargetQuery(string? FilePath, string SymbolName, string? ContextSnippet, string? LineBefore, string?
  LineAfter, string? ContainingType, UsageTargetPurpose Purpose)` and `record UsageTarget(ISymbol? Symbol, Solution Solution, string?
  ScopedResolutionFailure, bool FailureNamesCandidates)`. NEW-DTO: in-process boundary types replacing seven parameters and a tuple;
  no existing record carries them. `Purpose` is `Callers` or `Implementations` and keeps today's differences. The resolver ends at
  the resolved symbol; the not-found for a null symbol and the implementation eligibility checks stay in the engine. Private helpers
  used only by resolution move with it; shared ones become `internal static`. The type-name fallback at about `:2240` looks
  unreachable: delete it, and RESCOPE if any test turns red. Re-key the moved `file::member` entry in the ratchet baseline and any in
  `docs/known-long-message-pins.txt` (no re-wording).
- Done when: `Build` 0 errors; the dispatcher runs `Tests.Engines.Basic`, `Tests.Engines.Advanced` and `Tests.Tools.Basic`: all green.
- Defaults: no rule changes; anything that cannot move without changing behaviour is a RESCOPE.
- Effort: M

### Step 2 - usage search refuses what D9 and D10 call ambiguous
- Files: `UsageTargetResolver.cs`, `SymbolNavigationEngine.cs`, `SnippetSymbolLocator.cs`,
  `RoslynSentinel.Tests.Engines.Basic/UsageTargetSearchTests.cs` (new),
  `RoslynSentinel.Tests.Engines.Advanced/BugFixTests.cs`, `RoslynSentinel.Tests.Engines.Basic/MemberRefactoringTests.cs`,
  `RoslynSentinel.Tests.Resolution/Corpus/ResolverAdapters.cs`, `.../Corpus/AmbiguityCorpus.cs` and `ResolverConformanceTests`
- Depends on: 1
- Lane: implementer-senior
- Effect: behaviour-changing: searches that silently picked one of several now return Ambiguous with candidates.
- Change:
  - File-scoped: remove the class-member preference set and the overload-key collapse. Candidates are distinct by declared symbol
    (`SymbolEqualityComparer` on `PartialDefinitionPart ?? symbol`). Any `BaseFieldDeclarationSyntax` (fields and field-like
    events) maps to its symbol through the matching declarator, so none drops out. A type plus its own constructors is the type (Q2,
    same split as the by-name path). Positional parameters get no special case.
  - Implementations purpose, both paths: apply the eligibility filter (file-scoped has none today). An interface member beside a
    non-virtual implementer therefore still resolves
    (`FindImplementations_InterfaceAndImplementerSameSignatureNoSnippet_DoesNotThrow` stays green).
  - Explicit implementations: `SnippetSymbolLocator`'s expected-name match compares the last segment of `symbol.Name`
    (`IFoo.M` matches `M`), so a snippet can select either of `M()` and `IFoo.M()`.
  - A container-miss NotFound lists full container names (with exact matching, simple names can read as "declared in Foo, not in
    'Acme.Foo'").
  - File-scoped Ambiguous has its own text offering `containingType` or `contextSnippet` (never "across the solution" or "supply
    filePath"). A public `M()` beside an explicit `IFoo.M()` can only be split by snippet.
  - By name: de-duplicate candidates by (file path, span) so linked and multi-targeted files count once.
  - Callers purpose: delete `PreferClassMember`. Implementations purpose: keep the eligibility filter, renaming
    `PreferImplementableMember` to `EligibleForImplementations`.
  - By-name `containingType`: `SyntaxTargetResolver.ContainerMatches(symbol, containingType)` (exact chain, D9).
  - By name with a snippet: try every candidate document; distinct resolved symbols, or one resolved and another ambiguous, are
    Ambiguous.
  - Fix the XML doc of `FindCallersAsync` (it says all candidate locations are searched).
  - Corpus: add a `UsageTargetAsync` adapter (through the public engine) and an optional per-adapter expected outcome on
    `AmbiguityCase` for cases where Q2 or eligibility legitimately differ.
  - Flip tests that assert preference, including `FindCallersAsync_NoFilePath_ClassInSameFileAsInterface_StillResolves`.
- Done when: `Build` 0 errors; `UsageTargetSearchTests`, `ResolverConformanceTests` and the two edited classes pass.
- Defaults: a pinned test that asserts preference may be flipped and is named in the report; any other failure is a RESCOPE.
- Effort: M

### Step 3 - usage search takes a signature in the name and honours symbolKind
- Files: `UsageTargetResolver.cs`, `SymbolNavigationEngine.cs`,
  `RoslynSentinel.Services.Basic/Navigation/SymbolRelationshipService.cs`,
  `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs`,
  `RoslynSentinel.Tests.Tools.Basic/SearchUsageSelectorTests.cs` (new)
- Depends on: 2
- Lane: implementer-senior
- Effect: behaviour-changing: `Search(mode: callers, query: "Run(int)")` selects that overload; `symbolKind` filters usage modes.
- Change:
  - `FindCallersWithTargetAsync` and `FindImplementationsForMemberAsync` gain trailing `string? signatureEntry = null,
    SymbolKindFilter symbolKind = SymbolKindFilter.any`, forwarded into `UsageTargetQuery`.
  - `SymbolRelationshipService.FindReferences`: `MemberSelection.TrySplitSignature(symbolName, out var bareName)` at the top; pass
    the bare name, the entry and `symbolKind` on. `DispatchSearch` passes `symbolKind`, uses the bare name for
    `AddZeroHitEvidence`, and deletes the "symbolKind is ignored" note.
  - By name, `GetSymbolsWithName` never returns constructors (their name is `.ctor`): with a signature or `symbolKind: method`,
    add the `InstanceConstructors` of the matched types to the candidates (skip a record's `IsImplicitlyDeclared` copy
    constructor). A `ToolCallHint` use in the resolver needs its file in `docs/known-services-namespace-users.txt`.
  - Signature: keep candidates whose `DeclaringSyntaxReferences` contain a `BaseMethodDeclarationSyntax` that
    `MemberSelection.MatchesSignature` accepts, and skip type folding (`Foo(int)` is that constructor). A primary constructor cannot
    be selected; the not-found says so.
  - Kind mapping for usage modes (not the `Search(mode: symbol)` one, which excludes constructors): `type` named types; `method`
    ordinary, explicit implementation and constructor (type folding skipped); `property` including positional record properties;
    `field`; `event`.
  - A filter that empties a non-empty set: NotFound listing the candidates with `MemberSelection.SignatureEntryOf` and kind, and a
    retry built with `ToolCallHint.Call`. An overload Ambiguous also offers the signature retry when the signature is unique.
  - `Search` `query` description: append `references/callers/implementations: Run(int) selects an overload.` Headroom is 292
    characters (claude-lean 50708 of 51000, `f6670a40`); record the new total.
- Done when: `Build` 0 errors; `SearchUsageSelectorTests` and `ClaudeLeanSchemaBudgetTests` pass.
- Defaults: a bare name and `symbolKind: any` behave as after Step 2; if the total exceeds 51000, shorten the sentence before raising.
- Effort: M

### Step 4 - Member(remove) precheck searches from the resolved declaration
- Files: `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs`, `SymbolNavigationEngine.cs`,
  `RoslynSentinel.Tests.Tools.Basic/MemberTargetToolTests.cs`
- Depends on: 2
- Lane: implementer
- Effect: behaviour-changing: the precheck cannot fail to resolve, or count another symbol, after the removal target resolved.
- Change: write the test `Remove_EventField_PrecheckResolves` first, without a `contextSnippet` (confirmed from source: the
  precheck's `GetDeclaredSymbol` returns null for an `event EventHandler X;` and its fallback handles only `FieldDeclarationSyntax`,
  so the removal is refused). Add `FindCallersOfDeclarationAsync(FilePathWrapper, TextSpan, CancellationToken)` and
  `FindImplementationsOfDeclarationAsync(...)` that take the declared symbols of `removalNode` in the same committed snapshot. For any
  `BaseFieldDeclarationSyntax` check **every** declarator, because the removal deletes the whole declaration and this precheck is the
  only usage guard for fields (positional parameter: the property; ineligible for implementations: empty). `MemberRemoveAsync` uses
  them instead of the two by-name calls (about `:840-841`). The refusal text is unchanged. Add
  `Remove_OneOfTwoVariables_SiblingUsed_IsRefused`.
- Done when: `Build` 0 errors; `MemberRemoveTests` and `MemberTargetToolTests` pass.
- Defaults: if the new test passes before the change, report it and drop this step. If a symbol cannot be obtained, keep refusing,
  never skip the check.
- Effort: S

### Step 5 - member view and ReadFile are strict; delete the lenient helpers
- Files: `SymbolNavigationEngine.cs`, `RoslynSentinel.Engines.Core/Resolution/SyntaxTargetResolver.cs`,
  `RefactoringStructuralService.cs` (about `:721`), `WorkspaceFileEditService.cs` (about `:876`),
  `WorkspaceReadNavigationService.cs` (comment about `:411`), tests (`MemberRefactoringTests.cs`, `MemberNotFoundDetailTests.cs`,
  `GenericContainerNameTests.cs`, `OverloadAmbiguityHintTests.cs`, `ResolverAdapters.cs`)
- Depends on: 2
- Lane: implementer-senior
- Effect: behaviour-changing: `Member(view)` and `ReadFile(memberName)` are Ambiguous for an interface member plus a class member.
- Change: `GetMemberSourceAsync` drops `PreferNonInterfaceMember`, the `requireContainerMatch` parameter (always strict) and every
  `FilterByContainingType` call (use `FilterByContainingTypeStrict`); several local functions of one name are Ambiguous. Its
  ambiguity text (about `:3166`) offers `containerName`. Delete `PreferNonInterfaceMember` and `FilterByContainingType`, their tests
  and the comments naming them (`SyntaxTargetResolver.cs` about `:545`). The constructor default (D14) stays.
- Done when: `Build` 0 errors; the listed test classes pass;
  `Search(mode: text, query: "PreferNonInterfaceMember|bool requireContainerMatch|requireContainerMatch:")` finds nothing in `.cs`
  files (`RequireContainerMatchAsync` in `MemberEditEngine` is unrelated and stays).
- Defaults: `MemberRefactoringTests` cases that pin "container names the type itself" stay green unchanged.
- Effort: M

### Step 6 - GetMethodSource stops preferring and widening
- Files: `RoslynSentinel.Services.Basic/Navigation/WorkspaceReadNavigationService.cs`,
  `RoslynSentinel.Tests.Tools.Basic/GetMethodSourceTests.cs`
- Depends on: 5 (same service file); pairs with Step 8
- Lane: implementer
- Effect: behaviour-changing: wrong case is MethodNotFound; interface plus implementation is Ambiguous.
- Change: remove the case-insensitive member fallback (about `:401`), the case-insensitive local-function match used for resolution
  (about `:1798`) and the interface-yield rule (about `:411`). `FindLocalFunctions` also feeds the not-found builder (about `:159`):
  keep case-only suggestions there. The not-found lists a case-only near match as a candidate with a retry call. Update the tests
  about `:229`, `:445`, `:780`.
- Done when: `Build` 0 errors; `GetMethodSourceTests` pass.
- Defaults: the local-function fallback and plan 3's signature rules are unchanged.
- Effort: S

### Step 7 - call graph refuses instead of preferring
- Files: `SymbolNavigationEngine.cs`, `RoslynSentinel.Tests.Engines.Advanced/BugFixTests.cs`
- Depends on: 2
- Lane: implementer
- Effect: behaviour-changing: `GetCallGraph` is Ambiguous for an interface plus class pair without a snippet.
- Change: `ResolveCallGraphMethod` (about `:1200`) drops the class-over-interface preference and calls `NameTargetLookup.RequireSingle`
  (its `AntiPatternEngine` caller gets the same rule). `BuildCallGraphNodeAsync` uses `Symbol`, else `CandidateSymbols` only when it
  holds exactly one. Update the call-graph tests about `:1302-1390`; add one with a two-candidate callee.
- Done when: `Build` 0 errors; the call-graph tests pass.
- Defaults: other `RequireSinglePreferringInterfacePair` callers are untouched.
- Effort: S

### Step 8 - one lookup for "the type named X"
- Files: `RoslynSentinel.Engines.Core/Resolution/TypeNameLookup.cs` (new),
  `RoslynSentinel.Tests.Resolution/TypeNameLookupTests.cs` (new)
- Depends on: none
- Lane: implementer
- Effect: text-neutral (no callers yet)
- Change: `public static class TypeNameLookup` with a candidate query that never throws, and `FindSingleAsync(Solution, string
  typeName, string? containerName, string? projectName, Func<INamedTypeSymbol,bool>? kind, CancellationToken)` returning null for none
  and throwing `ToolAmbiguousMatchException` with `AmbiguousCandidate` rows (`Signature` is the fully qualified name) for several.
  Rules, applied in this order: source declarations only; split a dotted `typeName` at the last dot outside `<>` (`global::` means
  the global namespace); the dotted prefix and `containerName` must both match the containing-type chain or namespace
  (`ContainerMatches`, D29); then the arity rule (Q6: a bare name takes arity 0 when one is left, else any arity; `Foo<T>` takes
  arity 1); one declaration seen by several projects or frameworks counts once (key: file path and span, first project in solution
  order); partial parts are one type.
  Not reused: `NotFoundMemberInventory.FindContainerTypeAsync` is `internal` to `Common` and returns no candidates.
- Done when: `Build` 0 errors; `TypeNameLookupTests` pass.
- Defaults: a null or blank `containerName` or `projectName` does not filter.
- Effort: M

### Step 9 - the type-name picks use TypeNameLookup
- Files: `SymbolNavigationEngine.cs`, `RoslynSentinel.Engines.Advanced/CloneDetectionEngine.cs`,
  `RoslynSentinel.Engines.Advanced/CodeGenerationEngine.cs`, `RoslynSentinel.Engines.Basic/CompilerErrorLookupHelper.cs`,
  `RoslynSentinel.Tests.Tools.Basic/TypeNameLookupToolTests.cs` (new),
  `RoslynSentinel.Tests.Engines.Advanced/CodeGenerationTypeLookupTests.cs` (new; `Tests.Tools.Basic` references neither
  `Engines.Advanced` nor `Tools.Experimental`)
- Depends on: 2, 8
- Lane: implementer-senior
- Effect: behaviour-changing: several same-named types are Ambiguous; a dotted name now resolves.
- Change: replace the picks in `FindAllImplementationsAsync`, `GetTypeMembersDetailAsync`, `VerifyInterfaceCompletenessAsync`,
  `FindExtensionMethodsAsync` (one lookup over the solution; a metadata type name keeps today's name-string matching),
  `GetTypeHierarchyAsync`, `FindStructuralInterfaceMatchesAsync` (no result when several), `CloneDetectionEngine` and
  `CodeGenerationEngine` (derive generated names from `symbol.Name`). Add optional `containerName` to the engine methods Step 10
  forwards to. `CompilerErrorLookupHelper` (about `:447-600`) passes full names instead of the last segment and handles Ambiguous
  per candidate, so one clash does not empty the hint list. `SyncInterface` and `Generate` have no `containerName`: their
  candidates' fully qualified names are the retry. The duplicate-hierarchy scan has only a root type name, so two projects declaring the same
  full name stay Ambiguous there (accepted limit).
- Done when: `Build` 0 errors; `TypeNameLookupToolTests`, `CodeGenerationTypeLookupTests` and the existing compiler-error hint tests
  pass.
- Defaults: a zero-match keeps each method's current empty or not-found result.
- Effort: M

### Step 10 - QuerySymbolRelationships and GetTypeInfo take containerName
- Files: `RoslynSentinel.Tools.Basic/SymbolRelationshipTools.cs`, `.../SymbolNavigationTools.cs`,
  `RoslynSentinel.Services.Basic/Navigation/SymbolRelationshipService.cs`, `.../SymbolNavigationService.cs`,
  `TypeNameLookupToolTests.cs`
- Depends on: 9
- Lane: implementer-senior
- Effect: behaviour-changing: an optional parameter on two non-lean tools (0 claude-lean characters).
- Change: `string? containerName = null` with `[Description(ToolParams.ContainerName)]` on both tools, forwarded to the engine. On
  `QuerySymbolRelationships` it applies to `implementorsOf` and `extensionsFor`; with another `searchKind` it is InvalidArgument
  naming those two. The broaden-on-empty pass keeps swallowing errors from the other kinds.
- Done when: `Build` 0 errors; `TypeNameLookupToolTests` pass.
- Defaults: null behaves as today.
- Effort: S

### Step 11 - variable trace is strict (parent D19)
- Files: `SymbolNavigationEngine.cs`, `RoslynSentinel.Tools.Advanced/IntelligenceTools.cs`,
  `RoslynSentinel.Tests.Battery.Advanced/BatteryThirtyFiveTests.cs`,
  `RoslynSentinel.Tests.Tools.Advanced/SymbolNavigationMissAdvancedTests.cs`, `.../AmbiguousNameTargetToolTests.cs`
- Depends on: 2
- Lane: implementer-senior
- Effect: behaviour-changing: Q5.
- Change: in `TraceVariableLifetimeAsync` (about `:2346`) collect declarators and parameters named `variableName` on the exact line,
  narrowed by the new optional `contextSnippet` (tool and engine); one traces; several throw `ToolAmbiguousMatchException`. None:
  keep the existing `DescribeVariableMiss` result and the tool's `GetFileOutline` hint, and add every line that declares the name as
  candidates. Remove the 5-line widening and the `declarators[0]` picks.
- Done when: `Build` 0 errors; the three test classes pass.
- Defaults: no support for foreach, pattern or `out var` variables (leave a `// TODO:` and an INBOX line).
- Effort: M

### Step 12 - snippet and row picks: symbol info, blast radius, rename preview, attribute rows, constructor view
- Files: `SnippetSymbolLocator.cs`, `SymbolNavigationEngine.cs`, `ImpactAnalyzer.cs`, `DiscoveryEngine.cs`,
  `SignatureEditEngine.cs` (all `RoslynSentinel.Engines.Basic`), `RoslynSentinel.Tests.Engines.Basic/SnippetPickTests.cs` (new)
- Depends on: 2
- Lane: implementer-senior
- Effect: behaviour-changing.
- Change:
  - `SnippetSymbolLocator.ResolveForInspectionAsync(Document, string contextSnippet, string? lineBefore, string? lineAfter,
    CancellationToken)`, used by symbol info and blast radius: declared name, else the symbol of the node at the snippet start (both
    as today); only when that gives nothing, the one distinct identifier token text fully inside the span; several distinct ones
    throw `ToolAmbiguousMatchException` listing them.
  - `ImpactAnalyzer` loses the ancestor walk (about `:63-69`); its NotFound branch covers null; Ambiguous reaches the tool boundary
    as today.
  - `PreviewRenameImpact` (`DiscoveryEngine.cs` about `:566`): resolve with the `expectedName` overload of
    `FindSymbolAtSnippetAsync`; on null, resolve once more without the name only to word the NotFound; report the resolved name. The
    docCommentId path is unchanged.
  - Attribute usage rows (about `:687`): fill `DocCommentId`, namespace and project only when exactly one symbol matches the row's
    location; otherwise null.
  - `GetConstructorParametersAsync` (about `:487-501`): ignore static constructors; a `contextSnippet` inside a constructor
    declaration selects it; otherwise several instance constructors are Ambiguous listing each signature. Remove the INBOX line it
    closes.
- Done when: `Build` 0 errors; `SnippetPickTests` pass.
- Defaults: `public void Foo()` and a usage snippet with one identifier behave as today.
- Effort: M

### Step 13 - the ratchet catches symbol picks
- Files: `RoslynSentinel.Tests.Engines.Basic/FirstMatchRatchetTests.cs`, `docs/known-symbol-picks.txt` (new),
  `docs/current/findings/finding_write_capable_symbol_picks_remaining.md` (new)
- Depends on: 1-12
- Lane: implementer-senior
- Effect: text-neutral (test only)
- Change: add `SymbolPicks_AreOnlyInTheBaseline`, a syntax scan of every production project (including `Server.*`, `AgentLoop`,
  `Utilities.*`). It counts per `file::member`: invocations named exactly `First`, `FirstOrDefault`, `Last`, `LastOrDefault`,
  `ElementAt(0)`, and `[0]` element access, whose receiver chain text contains `OfType<..Syntax|..Symbol>`, `GetSymbolsWithName`,
  `GetMembers`, `GetTypeMembers`, `DescendantNodes`, `DescendantTokens`, `CandidateSymbols`, `DeclaringSyntaxReferences`,
  `GetTypeByMetadataName`, `LocateSymbol`, or an identifier ending in `matches`, `candidates`, `decls`, `declared`, `declarators` or
  `symbols` (any case); and every call to a `Prefer*` method, `RequireSinglePreferringInterfacePair` or
  `ResolveBySnippetTrustingSingleCandidate`. Excluded: chains through `Ancestors*`, `FirstAncestorOrSelf` or `.Parent`; chains
  through `Locations`; lambdas reading `Span`, `SpanStart`, `GetLocation` or `GetLineSpan`. Baseline lines are
  `count<TAB>file::member`, shrink-only (a count above or below fails; the failure prints the new line). Fix the existing test so
  `string.Equals(a, b)` inspects both arguments; new in-code baseline entries that causes are allowed with reasons. Add
  parse-snippet unit tests for the matcher (a `.Where(..).First()` over `candidates` is counted; an `Ancestors()` chain is not). The
  finding lists every baselined entry reachable from a writing tool, with the tool.
- Done when: all `FirstMatchRatchetTests` pass.
- Defaults: the estimate is 150-200 picks (sampled 2026-12-10); above 300, RESCOPE rather than baseline.
- Effort: M

### Step 14 - pins, docs, close
- Files: tool-surface goldens, `docs/current/references/reference_selector_gap_options.md`, the finding, the parent plan,
  `docs/current/TODO.md`
- Depends on: 1-13
- Lane: main session
- Effect: text-neutral
- Change: `.\scripts\Test-ClaudeLeanSurface.ps1`; regenerate goldens (plan 3, Step 11 commands) and check only `Search`,
  `QuerySymbolRelationships`, `GetTypeInfo`, `TraceVariableLifetime` and `FindReferences` lines moved; update the selector-gap doc;
  finding Status; parent Progress and D6 check (including the Q8 and Q9 exceptions); full suite once.
- Done when: full suite 0 failed; `Build` 0 errors; plan IMPLEMENTED and closed.
- Defaults: a golden diff on another tool is a RESCOPE.
- Effort: S

## Test table

Fixtures are in-process: `FW` = `FakeWorkspaceManager` with `TestSolutionBuilder`; `IMW` = `InMemoryWorkspace.Create`; `S` = parsed
source text. Asserts use `ErrorCode`, `StructuredDetail` candidates, DTO fields and source text, never message wording. Pass
criterion: the assert holds; a row marked `*` fails before its step.

| Step | Test (class.method) | Fixture | Asserts |
| --- | --- | --- | --- |
| 1 | existing usage-search tests | as is | unchanged and green |
| 2 | `UsageTargetSearchTests.FileScoped_SameNameUnrelatedTypes_IsAmbiguous`* | FW | `Ambiguous`, 2 candidates |
| 2 | `.ByName_InterfaceAndImplementer_Callers_IsAmbiguous`* | FW | `Ambiguous` |
| 2 | `.ByName_InterfaceAndImplementer_Implementations_Resolves` | FW | the interface member's implementations |
| 2 | `.ByName_DottedContainer_ExactChain`* | FW | named type's member; wrong namespace NotFound |
| 2 | `.ByName_SnippetMatchingTwoDocuments_IsAmbiguous`* | FW | `Ambiguous` |
| 2 | `.ByName_LinkedFile_CountsOnce` | FW | resolves |
| 2 | `.FileScoped_TypeWithOwnConstructor_ResolvesType`* | FW | references include non-`new` uses |
| 2 | `.FileScoped_ExplicitImplementation_SnippetSelectsIt`* | FW | that member's references |
| 2 | `ResolverConformanceTests` via `UsageTargetAsync` | FW | corpus outcomes |
| 3 | `SearchUsageSelectorTests.Callers_SignatureInQuery_SelectsOverload`* | FW | only that overload's call sites |
| 3 | `.Implementations_SignatureInQuery_SelectsOverload`* | FW | only that overload's implementations |
| 3 | `.Callers_SignatureMiss_ListsSignatures`* | FW | `NotFound`, candidates |
| 3 | `.Callers_SymbolKindPicksTypeOverMember`* | FW | resolves the type |
| 3 | `.Callers_SymbolKindMethod_SelectsConstructor`* | FW | construction sites only |
| 3 | `.FindReferences_SignatureInSymbolName`* | FW | same through `FindReferences` |
| 4 | `MemberTargetToolTests.Remove_EventField_PrecheckResolves`* | IMW | not an error, member gone |
| 4 | `MemberTargetToolTests.Remove_OneOfTwoVariables_SiblingUsed_IsRefused` | IMW | `InvalidArgument`, file unchanged |
| 5 | `MemberRefactoringTests.View_InterfaceAndClassMember_IsAmbiguous`* | FW | `Ambiguous` |
| 5 | `MemberRefactoringTests.View_TwoLocalFunctionsSameName_IsAmbiguous` | FW | `Ambiguous` |
| 6 | `GetMethodSourceTests.WrongCase_IsNotFoundWithCandidate`*, `.InterfaceAndImplementation_IsAmbiguous`* | FW | code, candidates |
| 7 | `BugFixTests.CallGraph_InterfacePair_IsAmbiguous`*, `.CallGraph_TwoCandidateCallee_IsOmitted`* | FW | `Ambiguous`; no child node |
| 8 | `TypeNameLookupTests` (two namespaces; two projects; linked file; partial; arity; dotted; global; container) | FW | symbol, null or candidates |
| 9 | `TypeNameLookupToolTests.Hierarchy_TwoNamespaces_IsAmbiguous`* | FW | `Ambiguous` |
| 9 | `CodeGenerationTypeLookupTests.Decorator_TwoSameNamedInterfaces_IsAmbiguous`* | FW | `ToolAmbiguousMatchException`, 2 candidates |
| 9 | `TypeNameLookupToolTests.CompilerHint_OneClash_KeepsOtherCandidates` | FW | hint rows |
| 10 | `.ContainerName_SelectsNamespace`*, `.ContainerName_WrongKind_IsInvalidArgument`* | FW | result; code |
| 11 | `BatteryThirtyFiveTests.Trace_*` (off line*, two on one line*, parameter plus local*, snippet selects*) | FW | code, candidate lines |
| 12 | `SnippetPickTests` (two names in a return*; `return;` blast radius*; rename mismatch*; attribute row with overloads*; two constructors*; snippet in constructor*) | S, FW | code or null fields |
| 13 | `FirstMatchRatchetTests.SymbolPicks_AreOnlyInTheBaseline` and matcher unit tests | S | baseline |

## Tool probes

No semantic move or rename route is used: Step 1 moves code with `Member` and `CreateFile`. Step 14 reuses plan 3's
`RunTest(environment: ...)` golden route (run 2026-12-10, `f6670a40`).

## Out of scope

Parent D3 and D32; control and data flow; the selector eval (D27); `RequireSinglePreferringInterfacePair` callers other than the call
graph; write-side picks outside the sites named here (Q9).

## Risks and open decisions

- **Q39 (settled 2026-12-10, owner): the tool gap is fixed in a separate session** (blocker
  [blocking_error_no_tool_renames_a_parameter](../blockers/blocking_error_no_tool_renames_a_parameter.md); session 30 designs
  `plan_parameter_rename.md`). The rename step depends on that tool landing and is marked blocked-on-external; the other steps
  do not wait for it. Evidence:
- **TOOL-GAP for the Q35/Q38 rename.** No tool renames a method parameter: `RenameSymbol` needs a doc-comment id
  (parameters have none; `Search(mode: symbol)` does not return them), `ChangeSignature` says it cannot rename, `ParameterEdit`
  has no rename (probed 2026-12-10, dry calls only). Measured: `containingType` is a parameter on 5 tools (`Search`,
  `LocateSymbol`, `FindReferences`, `GetFileOutline`, `QualifyCrefs`) plus the `WorkspaceTools` facade; 43 named-argument uses in
  17 test files; 24 quoted uses in 11 C# files; golden catalogs in `Tests.Harness` and `Tests.ModelEval`. `SummaryComment` names
  the same idea `containingTypeName`.
  Probe 2026-12-10 (`96af5ee4`): `InspectSymbol(filePath: SymbolRelationshipTools.cs, contextSnippet: "containingType,
  includeTests: includeTests", aspect: info)` resolves the parameter (kind `Parameter`, no doc-comment id field); `aspect:
  blastRadius` lists its named-argument uses (3 sites, 2 projects). So snippet resolution of a parameter works; only
  `RenameSymbol`'s id-only targeting blocks the rename.
- **Q1, Q3 and Q6-Q15 were taken as recommended while the owner was away.** Changing Q1 or Q3 changes Steps 2 or 6; changing
  Q7 changes Steps 1-4.
- **Q1 raises the Ambiguous rate on the tool that already has the most.** Every by-name caller search of an interface member with an
  implementation or a test fake needs a `containingType` retry. D10 asked for this; no measurement says how often it happens.
- **Step 1 is a large hand move** in a 3839-line class. Mitigation: text-neutral, full engine tests before Step 2.
- Confirmed from source by the second readiness review (nothing run): the type fallback near `:2240` is unreachable (Step 1); the
  precheck refuses an event field (Step 4); `GetSymbolsWithName` finds no type for a dotted name (Step 8).
- Unprobed: constructor symbol naming (Step 3) and explicit-implementation naming (Step 2) rest on Roslyn's symbol names; their
  tests settle them.
- Possible write defect found by the review, not part of this plan: `Member(remove)` of one variable in `int a, b;` removes the
  whole declaration (INBOX).
- Ratchet noise was sampled (about 72 hits classified by line), not measured; Step 13 has a stop at 300.
