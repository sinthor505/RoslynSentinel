# Plan: resolver plan 4 - read-side lookups refuse wrong or ambiguous targets, type lookups take a container, and the ratchet catches pick patterns

**Status:** IMPLEMENTED 2026-12-11. All 21 steps are done (`890c7095..13904f54`), and the whole-solution build and every test project passed at `13904f54` with 0 failures.

**Part of:** [plan_shared_symbol_resolver_refuses_wrong_targets](../plan_shared_symbol_resolver_refuses_wrong_targets.md), plan 4 of 5.
Sibling: [plan_resolver_selector_parameters](./plan_resolver_selector_parameters.md) (plan 3).

## Problem

Read-side lookups still prefer, widen or take the first, and the ratchet misses most pick patterns (parent D6 criterion 3).
Evidence: [finding_lookups_pick_wrong_target_on_first_match_or_fallback](../../findings/closed/finding_lookups_pick_wrong_target_on_first_match_or_fallback.md).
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
  check, not a preference. **Amended by Q40:** in references and callers, candidates that form one override/implementation family
  are one target, and test-project candidates drop out while `includeTests` is false and a non-test candidate remains.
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
  them and Step 20 lists the write-capable ones in a finding. No further fix steps here. Basic write picks moved to plan 5 (see
  "Plan 5 inputs"), so the exception now covers Advanced and Experimental only.
- **Q10: the signature and `symbolKind` narrowing apply to `references`, `callers` and `implementations`** (one code path), so
  `FindReferences` accepts the signature too.
- **Q11: the `Member(remove)` precheck searches from the declaration the removal resolved,** not by name again.
- **Q12: the constructor view is in scope:** static constructors are skipped; a `contextSnippet` inside a constructor selects it;
  otherwise several instance constructors are Ambiguous (D16).
- **Q13: one plan.** No part depends on another part's measured result.
- **Q14 (reversed by Q40 D): usage-search candidates follow `includeTests`.** Originally: candidates were not filtered, so a test
  fake could make a name Ambiguous.
- **Q15: the call graph applies D10;** a callee that does not bind to exactly one symbol is left out.
- **No selector eval or live run here** (parent D27).

Owner decisions of 2026-12-10 (dialog), on the recovery audit (every refusal path plan 4 touches lacks a per-candidate retry today):

- **Q16: every refusal carries a checked recovery per candidate.** For each candidate (up to 10) the server offers selector values it has
  verified pick exactly that candidate; when no selector can, the facts plus an orienting call (`Search`, `ReadFile`). Evidence from the
  owner: refusals that say "supply contextSnippet" or "add lineBefore/lineAfter" make models guess the resolution rules and mis-fill
  parameters; copy failures are slips, not inability.
- **Q22: the shared hint in `SyntaxTargetResolver.BuildHintForCandidates` (`:469`, about 41 production callers) is replaced for every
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
  [proposal_throw_typed_exceptions_not_failure_results](../../proposals/proposal_throw_typed_exceptions_not_failure_results.md).
- **Q27: plan 4 is the last resolver plan; general follow-ups go to roadmap Phase 5.** Phase 5 absorbs the ~60 silent-empty lookups
  (typed-throws proposal S2 survey), a redesign of
  [plan_central_engine_throw_and_lookup_helpers](plan_central_engine_throw_and_lookup_helpers.md) on plan 4's shared lookups, and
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
  note can be overlooked; Ambiguous makes the choice unavoidable at the cost of one call. Scenario map: Step 13.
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
- **Q39: the parameter-rename tool gap is fixed in a separate session, never by hand.** No tool renames a parameter (probe calls
  and outputs: [blocking_error_no_tool_renames_a_parameter](../../blockers/closed/blocking_error_no_tool_renames_a_parameter.md)).
  [plan_parameter_rename](plan_parameter_rename.md) is APPROVED at `5fd36dd6` and being implemented (its Steps 1-3 landed:
  `54f02c55`, `37161c9d`, `c9fe4ff7`). Its Step 5 delivers `RenameSymbol(filePath, contextSnippet, symbolName, newName)` with
  `renameCounterparts` (default true) updating named arguments in every project (its Step 7 adds tests); string literals and
  goldens come back in `residualMentions` (`String` / `NonSource`) for hand fixes. Step 11 runs after that plan's tool lands.

Owner answers of 2026-12-10 (chat, Q1 friction):

- **Q40: B + D. Usage search treats an override/implementation family as one target, and candidates follow `includeTests`.**
  Reopens Q1 (amended) and Q14 (reversed). Owner: anything needing more complexity stays Ambiguous and unaddressed until it bites
  enough to need further design (so no `familyScope` parameter, no per-hit tagging, no narrowing inside a family).
  - B: in references and callers, when every distinct candidate belongs to one family (an interface member and its
    implementations, or a virtual/abstract member and its overrides, sharing one root), the target is the root, with a
    `SelectionFact` naming the root and the other members. Unrelated same-named symbols stay Ambiguous.
  - D: with `includeTests: false`, candidates declared in a test project (`TestProjectDetector.IsTestProject`) are dropped while a
    non-test candidate remains; each dropped one is an `ExcludedCandidate` in the trace. Only test candidates: normal rules.
  - Rejected: a mandatory kind filter (an interface member and its implementer are both `method`; `symbolKind` already exists,
    optional); a defaulted `all|interface|implementation` enum (mostly repeats `containerName`, and `implementation` hides calls
    bound to the interface member).
  - Probe (2026-12-10, live server at `73cb3376`): `Search(mode: references, query: "FindAll", containingType: "ISnippetMatcher",
    includeTests: true)` returned 37 call sites plus 4 implementations; the same with `containingType: "ExactMatcher"` returned the
    same 37 call sites (including `IndentationMatcher` and `CollapsedWhitespaceMatcher` calls and interface-typed calls in
    `SnippetResolver`). So today's search (`SymbolFinder.FindReferencesAsync(symbol, solution, ct)`,
    `FindCallersWithTargetAsync` about `:1852`) already cascades over the whole family in both directions: the family rule changes
    which target is reported, not the hits. Q41 adds the narrowing filter.
- **Q41: A. An explicit selection narrows hits to the target's own references.** When `containerName` or a snippet selected the
  target (not the Q40 family rule), references and callers keep only the `ReferencedSymbol` groups whose `Definition` is the
  target (binding is static: `containerName: ISnippetMatcher` returns calls through interface-typed receivers only). When the
  filter drops groups, a facts-only `otherData` note names the count and the other members and says omitting `containerName`
  includes them. With the family rule (nothing narrowed), every group stays. Behaviour change: today a named container still
  returns the whole family. Owner approved 2026-12-10.

Owner answers of 2026-12-10 (readiness review 1; all as recommended):

- **Q42: A. The `FindReferences failed:` prefix stays; its removal is cut from this plan.** The prefix is not in
  `SymbolRelationshipService`: `ToolErrorDetail.cs:56` builds `"{context} failed: {message}"` for every tool, and `Search` and
  `FindReferences` share one service method, so a per-tool drop needs a new parameter; four tests assert the prefix
  (`FindReferencesAmbiguityToolTests.cs:83`, `SymbolNavigationMissTests.cs:129,142,154`). INBOX line added. Step 10 keeps the
  signature selection, and `symbolKind` reaches usage search from `Search` only (the `FindReferences` tool has no `symbolKind`).
- **Q43: A. `plan_parameter_rename` owns `DiscoveryEngine.PreviewRenameImpactAsync`.** Its Step 9 rewrites the method with
  `FindNamedSymbolInSnippetAsync`, and that plan is being implemented; Step 19 drops its rename-preview change and only re-checks
  the method after that plan lands (a remaining pick goes to the Step 20 baseline).
- **Q44: A. `plan_ambiguity_selected_hash` is SUPERSEDED** by resolver plan 3 Q9 (narrowing parameters, no hash); its Status says
  so. It stays in `plans/` for now: five docs link it by its current path (move with link fixes at a doc tidy).
- **Q45: A. Every step that changes a tool's schema regenerates both golden sets in its own Done-when** (Steps 10, 11, 13, 17,
  18), keeping the 0-failure baseline; Step 21 only checks that no other tool's line moved.

- **Readiness (plan-design): independent review clean at `642a44bc`** (2026-12-10). Fresh `explore-tier2` (sonnet) reviewer given only
  this plan and the design checklist; round 1: 15 blocking and 14 minor findings, round 2: 4 blocking and 7 minor, round 3:
  3 minor; all fixed, round 3 re-check CLEAN. Owner decisions from the review: Q42-Q45. Not checked by the reviewer (carried as
  implementer checks): the `includeTests` description wording, the Step 1 unreachable-fallback claim, live schema-budget numbers,
  `ToolCallHint` lookup inside `Tests.Server`.

Owner answer of 2026-12-10 (implementation start, staleness check):

- **Q46: A. The two `SnippetSymbolLocator` row builders supply verified retry values too** (`FindNamedSymbolInSnippetAsync`,
  `SeveralDeclarations`; the `RenameSymbol` snippet route). Without them Step 6 would remove `contextSnippet` and `lineBefore`
  from their rows and leave only an orienting call. `CandidateSelection` gains `FilePath` (the renderer replaces the caller's
  `filePath` with it), because a declaration row can sit in another file than the caller named. Implemented in Steps 2, 5 and 6.

## Re-grounding for the rewrite (2026-12-10, at `03b6d314`; nothing built or run)

- **Order:** [plan_readfile_native_paging](./plan_readfile_native_paging.md) was implemented first and closed at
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
- `FindImplementationsForMemberAsync` returns no target, so a zero result cannot name it. Current design: Step 9 adds
  `FindImplementationsWithTargetAsync` returning `UsageSearchHits<ImplementationInfo>` (the old method forwards `.Items`).
- `VariableLifetimeReport` has no carrier for rows. Default: the engine throws (Q26). `ImpactReport.Error` loses structured
  detail; default: the `ToolException` propagates.
- Q26 conflicts with Step 9's "keep the empty result": `[]` on a missing type or project must throw.
  `QuerySymbolRelationships` broaden-on-empty (`SymbolRelationshipService` about `:99-165`, bare `catch`) and
  `CompilerErrorLookupHelper` (one `catch` around a whole `foreach`) must handle it.
- Schema budget (claude-lean): superseded by the Execution rules figure (51707 of 51885, 2026-12-10); `Search` 2470 of its
  own 2550 cap, so Step 10's 66-character sentence leaves 14 in the `Search` cap.
- Q29: log lines carry neither tool name nor call id, stdio drops Debug, and the resolvers are static with no logger. Both
  values are on `ToolCallContext.Current`, so the trace message includes them, at Information.

Implementer defaults from the design review (2026-12-10; the owner may override):

- **Trace and selection travel in-band:** the static lookups have no logger, so the `ResolutionTrace` rides on the thrown
  exception (refusals, copied to `ResultError.Trace`) or the returned lookup result (picks) and is logged by the result
  marshaller and `CallToolFailureHandler`, at Information, with tool name and call id. No static logger.
- **Placement:** `CandidateSelection`, `SelectionFact` and the trace record sit in `RoslynSentinel.Common.Resolution` (target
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

Stale claims in the paragraph above and in Q18-Q21, corrected by [plan_resolver_write_residue](./plan_resolver_write_residue.md) (Grounding, read from source 2026-12-11):

- Corrected by plan_resolver_write_residue: `ExtractConstantSafeAsync` (item 4) is not a Basic write site; it is reached only by the Advanced `Introduce` tool. Plan 5 kept the fix anyway (its Q2).
- Corrected by plan_resolver_write_residue: `NamedArgumentsEngine.ResolveTargetAsync` (item 5) does not take the first project; it returns only the id string, so the rewriter converts calls to every declaration with that id (over-conversion, not a first-match pick). Plan 5 Q9 refuses an id declared at several distinct source locations.
- Corrected by plan_resolver_write_residue: the raw `ResolveFromWire` calls in `NamedArgumentsService` (`:65`) and `QualifyCrefsService` (`:60`) (item 5) cause no wrong write, only a lost `FileResolved` note. Plan 5 Q27 and Q34 move both onto `WriteTargetResolver` with named result types.
- Corrected by plan_resolver_write_residue: the shared retry renderer cannot express the `existingAttribute` argument-text, `scope` or `targetFilePath` retries that Q19-Q21 assume. Plan 5 Q10 B gives those rows facts only plus the existing orienting call; no renderer change.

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
  attribute rows and constructor view (rename preview belongs to `plan_parameter_rename`, Q43); one `TypeNameLookup` with `containerName` on `QuerySymbolRelationships` and
  `GetTypeInfo`; helper deletion; `containerName` as the one selector name on every tool; a wider ratchet.

Left out: D3 and D32; the 42 callers of `RequireSinglePreferringInterfacePair` (kept helper); foreach, pattern and `out var`
variables in the trace; the trace for engine lookups outside the three shared ones and ready-call rendering for paths this plan does
not touch (roadmap Phase 5); `lineBefore` removal (Q25, separate plan); Advanced and Experimental write picks (D6 exception).

Simplest version (checklist item 7): reword the hints and keep the descriptive rows. Rejected by Q16/Q22 (models mis-fill guessed
values). Ambient selection facts (Q32 A) and a note-only read default (Q31 B) were rejected as hidden behaviour; the extraction of
`UsageTargetResolver` (Step 1) is the enabling step, because every rule would otherwise be written twice in a 3838-line class.

Exceptions: Q8 (ratchet misses first-hit `foreach` and `??`), Q9 (Advanced and Experimental write picks, D6 criterion 2).

## Execution rules

Run mode: Batched (21 steps; most edit `SymbolNavigationEngine.cs`, so they run in order).

Baseline: 0 failing tests. Step 1 starts from a clean tree and records the hash as the baseline; compare build warnings with
`docs/known-build-warnings.*.txt`. The `Ratchet` test category runs with every step. Tool-surface goldens (Q45): a step that
changes a tool schema (Steps 10, 11, 13, 17, 18) regenerates both golden sets (`Tests.Harness/ToolSurfaceGolden`,
`Tests.ModelEval/ToolSurfaceGolden`; plan 3, Step 11 commands) in its own Done-when and checks only its tools' lines moved, so no
step leaves a red golden.

Overlap:
- [plan_readfile_native_paging](./plan_readfile_native_paging.md) closed at `a468b167`; its files are free.
- [plan_parameter_rename](plan_parameter_rename.md) is IMPLEMENTED. Shared files: `SnippetSymbolLocator.cs` (its Step 1 added `FindNamedSymbolInSnippetAsync`,
  `GetDeclarationSnippetAsync` at about `:140`, `:178`; this plan's Steps 9 and 19), `AgentIdentityCapture.cs` (its Step 6; this
  plan's Steps 2 and 11), `DiscoveryEngine.PreviewRenameImpactAsync` (its Step 9 owns it, Q43) and the claude-lean budget constants
  (its Step 6 raises caps to measured + 200; this plan's rule stays measured + 20 on whatever caps are current). That plan's
  Steps 1-9 are committed (`9d90732d`: the `RenameSymbol` route Step 11 uses; `c77d03f1`: ChangeSignature rename refusal and
  regenerated goldens; `65c501f5`: `PreviewRenameImpactAsync` through the shared locator); its files are free.
- [plan_parameter_rename_phase2](./plan_parameter_rename_phase2.md) is DRAFT (untracked, another session's; do not edit it). It
  expects to edit `SignatureEditEngine.cs` (Step 19 here), `BasicRefactoringEngine.cs` and the `ChangeSignature` result and
  goldens, and shares the claude-lean schema headroom (178).
- [plan_unknown_parameter_rejection_reduction](../plan_unknown_parameter_rejection_reduction.md) is IN PROGRESS and touches
  `SymbolNavigationEngine.cs`.
- Base: Step 1 records HEAD as the plan's base commit. Re-run `ListAgents` and `Git(status)` at the start and before Steps 6, 9, 13,
  14 and 19; a shared file another session holds uncommitted waits (`peer-coordination` skill).

Tool authoring rules for every step that changes an error, hint or not-found text: no raw exception text or internal paths in a
`ResultError`; a not-found rules out scope, name-shape, container and kind mistakes before claiming absence, states what was searched
and names the next call; text carries facts and options only, never policy. Engines stay tool-neutral (Q23): no new `ToolCallHint`
use in engines; retry calls are rendered only by `CandidateCallRenderer` (Step 6). Mark any remaining tool-name mention
`// hint-ok:`. A not-found throws `ToolNotFoundException` with a `MissingTargetKinds` value; a found target returns its result,
possibly empty, never `[]` or null for "not found" (Q26).

Placement (checklist item 4): edits to `SymbolNavigationEngine.cs` (3838 lines) and `SignatureEditEngine.cs` (2409) change existing
members in place; new logic lives in `UsageTargetResolver`, `TypeNameLookup`, `CandidateSelectionBuilder` and
`CandidateCallRenderer`. Where services need a new engine entry point (Steps 9 and 12), the engine gets a public method of a few
lines that delegates to `UsageTargetResolver` (services see the engine, not the internal resolver); the logic is not written in the
engine. New `Common` types go in `RoslynSentinel.Common.Resolution` (a new namespace), never top-level. `CandidateCallRenderer`
uses `ToolCallHint` (declared in `Common` under `RoslynSentinel.Services.Core.Hints`), so Step 6 (its first real use; a stale
entry also fails the ratchet) adds
`RoslynSentinel.Common/Resolution/CandidateCallRenderer.cs` to `docs/known-services-namespace-users.txt` (`LayeringRatchetTests`).

One definition (checklist item 2): selection rule names, trace outcomes and the selector parameter list are constants in
`RoslynSentinel.Common/Resolution/SelectionRules.cs` (Step 2): `SelectionRules` (`Family`, `IncludeTests`,
`TypeOverOwnConstructor`, `Arity`, `TypeOverMembers` (a type chosen over same-named members of other types, by the `class`
setting or an explicit `preferredTarget: class`)), `ResolutionOutcomes` (`Resolved`, `Ambiguous`, `NotFound`) and
`SelectorParameters.All` (`containerName`, `containingType`, `contextSnippet`, `lineBefore`, `lineAfter`, `preferredTarget`,
`symbolKind`). Producers, the renderer, `AgentIdentityCapture` (where it names a selector key) and tests use the constants, never
literals.

DTOs: every new record carries the `NEW-DTO:` justification given in its step (`dto-conventions` skill).

Schema budget (claude-lean, characters): 51707 of 51885 (headroom 178), reported 2026-12-10 after plan_parameter_rename
`c77d03f1` (that plan raised the total cap); per-tool figures read earlier from
`.roslynsentinel/schema-sizes/claude-lean-Advanced.txt`: `Search` 2470 of its 2550 cap, `ReadFile` 1823, `Member` 2951 (re-read
before use). Planned deltas: Step 10 +66 (`Search` 2536, total about 51773); Step 13 about +17 for the two descriptions minus the removed
`"default": "constructor"` of `ReadFile.preferredTarget` (measure); Steps 17 and 18: 0 (`QuerySymbolRelationships`, `GetTypeInfo`
and `TraceVariableLifetime` are not lean tools); Step 11: -1 character per renamed parameter name
(`containingType` 14 to `containerName` 13; measure, descriptions may name it too). Each step that changes a lean description reads the current total
first (another plan may have moved it), trims before raising, and may raise a cap only to measured + 20, recording the new total
in the step report.

Line numbers are from `03b6d314` unless a step says the readiness review (2026-12-10, at `c9fe4ff7`) corrected them; find members
by name. Tiers: `.claude/implementer-tiers.json`, depth tier 1 (3 files, 15 edits).

| Step | Files | Edits | Call sites | Projects | Fits tier 1 | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 3 | large move | usage search, unchanged | 2 | no | implementer-senior |
| 2 | 10 | about 16 | 0 (new, null) | 4 | no | implementer-senior |
| 3 | 4 | about 8 | forwarders keep callers | 2 | no | implementer-senior |
| 4 | 2 | about 6 | 0 | 2 | yes | implementer |
| 5 | 8 | about 22 | row builders only | 3 | no | implementer-senior |
| 6 | about 21 | about 40 | 45 hint callers unchanged (one function) | 9 or more | no | implementer-senior |
| 7 | 5 | about 12 | 2 render points | 4 | no | implementer-senior |
| 8 | 6 | about 12 | 3 payloads, 2 engine signatures | 5 | no | implementer-senior |
| 9 | about 11 | about 35 | usage search, `UsageTargetQuery` gains `IncludeTests`, 3 service result records | 5 | no | implementer-senior |
| 10 | 6 | about 12 | 2 service calls | 4 | no | implementer-senior |
| 11 | about 25 | 7-8 renames (4 sweep dispatches of at most 2) plus string fixes (senior) | 43 named arguments, 16 quoted-string lines | 8 | no | implementer-sweep x4, implementer-senior |
| 12 | 5 | about 10 | 2 | 3 | no (5 files) | implementer-senior |
| 13 | about 16 | about 34 | `GetMemberSourceAsync`: 2 production, about 20 test | 7 | no | implementer-senior |
| 14 | 2 | about 10 | 0 signature changes | 2 | yes | implementer |
| 15 | 6 | about 13 | 2 (`AntiPatternEngine` too) | 4 | no | implementer-senior |
| 16 | about 13 | about 28 | 9 picks, 2 wrapped results | 6 | no | implementer-senior |
| 17 | 5 | about 10 | 4 | 3 | no | implementer-senior |
| 18 | 5 | about 14 | 1 production | 3 | no | implementer-senior |
| 19 | about 8 | about 24 | 3 | 3 | no | implementer-senior |
| 20 | 3 | about 10 | 0 | 1 | no (judgement) | implementer-senior |
| 21 | goldens, docs | n/a | n/a | n/a | n/a | main session |

Pairs (disjoint files; the dispatcher builds once): Steps 3 and 4 (after Step 2); Steps 14 and 16 are not a pair (both read
`SymbolNavigationEngine.cs`). Plan 5 slices may pair with Steps 9-20.

## Steps

### Step 1 - move usage target resolution into UsageTargetResolver
- Done: `890c7095`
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
  ScopedResolutionFailure, bool FailureNamesCandidates)` and `internal enum UsageTargetPurpose { Callers, Implementations }` (all
  in `UsageTargetResolver.cs`, namespace `RoslynSentinel.Engines.Basic`). `UsageTarget` is `public sealed record` because Step 9's
  public `UsageSearchHits` carries it into `Services.Basic` (Engines.Basic grants InternalsVisibleTo only to `Tests.Engines.Basic`);
  `UsageTargetQuery`, `UsageTargetPurpose` and `UsageTargetResolver` stay `internal`. Step 9 adds `SelectionFact? Selection`,
  `bool ExplicitlySelected` to `UsageTarget` and `bool IncludeTests` to `UsageTargetQuery`.
  NEW-DTO: UsageTargetQuery (Request, Engines.Basic, internal), UsageTarget (Result, Engines.Basic, public, never serialized). Evaluated:
  SymbolCandidate (Engines.Basic) - a name's match set, no query fields; SemanticSymbolCandidate - one candidate. Wire impact: none.
  `Purpose` keeps today's differences (references use the `Callers` purpose, as today). The resolver ends at the resolved symbol; the not-found
  for a null symbol and the implementation eligibility checks stay in the engine. Private helpers used only by resolution move with
  it; shared ones become `internal static`. The type-name fallback at about `:2224-2244` is unreachable (confirmed from source by the
  readiness review of `61d7a691`; not re-verified by the second review): delete it, and RESCOPE if any test turns red. The
  `FirstMatchRatchetTests` baseline (an in-code dictionary) has no usage-search entries and `docs/known-long-message-pins.txt` is
  keyed by test file, so neither needs re-keying; if `FirstMatchRatchetTests` flags a moved member, move its entry to the new
  `file::member` with the same reason.
- Done when: `Build` 0 errors; the dispatcher runs `Tests.Engines.Basic`, `Tests.Engines.Advanced`, `Tests.Tools.Basic`,
  `Tests.Services.Basic` and the `Ratchet` category: all green.
- Defaults: no rule changes; anything that cannot move without changing behaviour is a RESCOPE.
- Effort: M

### Step 2 - contract skeleton for the shared resolution types
- Done: `5654a183`
- Files: `RoslynSentinel.Common/Resolution/CandidateSelection.cs` (new), `RoslynSentinel.Common/Resolution/SelectionFact.cs` (new;
  also holds `ResolutionTrace`, `ExcludedCandidate`, `ISelectionResult`), `RoslynSentinel.Common/Resolution/CandidateCallRenderer.cs`
  (new; also holds `TargetNameParameters`), `RoslynSentinel.Common/Resolution/SelectionRules.cs` (new; `SelectionRules`,
  `ResolutionOutcomes`, `SelectorParameters`, see Execution rules), `RoslynSentinel.Common/AmbiguousCandidate.cs`,
  `RoslynSentinel.Common/ToolCallContext.cs`, `RoslynSentinel.Common/ToolException.cs`, the file declaring `ResultError` (find with
  `Search(mode: symbol, query: "ResultError")`), `RoslynSentinel.Server.Advanced/AgentIdentityCapture.cs`
- Depends on: none
- Lane: implementer-senior
- Effect: text-neutral (new members are null or unused; nothing renders yet)
- Change (one write per file, definitions before users):
  - `public sealed record CandidateSelection { string? ContainerName; string? Name; string? ContextSnippet; string? PreferredTarget;
    string? SymbolKind; string? FilePath; }` (init properties). `Name` is the value for the tool's name parameter, with a
    signature for overloads (`Run(int)`). `FilePath` (Q46) is set only when the retry must name the row's own file.
  - `public sealed record ResolutionTrace(string Resolver, string Path, string Criteria, int CandidateCount, string Outcome, string?
    Rule, IReadOnlyList<ExcludedCandidate> Excluded)` with `public static ResolutionTrace Create(string path, string criteria, int
    candidateCount, string outcome, string? rule, IReadOnlyList<ExcludedCandidate>? excluded = null, [CallerMemberName] string
    resolver = "")`; `public sealed record ExcludedCandidate(string Symbol, string Rule)`.
  - `public sealed record SelectionFact(string Chosen, string Rule, IReadOnlyList<AmbiguousCandidate> Others, ResolutionTrace?
    Trace)`; `public interface ISelectionResult { SelectionFact? Selection { get; } }`.
  - `public static class TargetNameParameters { public static string? For(string toolName) }` (body: `throw new
    NotImplementedException(); // TODO: implement (Step 6)`) and `public static class
    CandidateCallRenderer` with `public static AmbiguousCandidate RenderRow(AmbiguousCandidate row, string toolName,
    IReadOnlyDictionary<string, JsonElement>? originalArguments)` and `public static OtherDataItem? RenderSelectionNote(SelectionFact
    fact, string toolName, IReadOnlyDictionary<string, JsonElement>? originalArguments)`, bodies `throw new
    NotImplementedException(); // TODO: implement (Step 6)` / `(Step 7)`.
  - `AmbiguousCandidate`: `[JsonIgnore] IReadOnlyList<CandidateSelection>? Selections`; wire properties `string? Symbol`, `string?
    Location`, `string? Call`, `bool? Selects`, each `JsonIgnore(WhenWritingNull)`.
  - `ToolCallContext`: `public IReadOnlyDictionary<string, JsonElement>? Arguments { get; init; }`, set in
    `AgentIdentityCapture.Enter` (the `ToolCallContext.Set(new ToolCallContext(...) { ... })` at about `:93`). `Enter` takes
    `IDictionary<string, JsonElement>?` and removes the identity keys from it (about `:61`); `Arguments` is a snapshot taken after
    that removal: `arguments is null ? null : new Dictionary<string, JsonElement>(arguments)` (a `JsonElement` from the request is
    safe to keep for the call's lifetime). The renderer (Step 6) converts each value for `ToolCallHint.Call`'s string pairs:
    `JsonValueKind.String` via `GetString()`, every other kind via `GetRawText()`.
  - `SelectionRules.cs` constants as listed in Execution rules (real code, not stubs).
  - `ToolAmbiguousMatchException` and `ToolNotFoundException`: `public ResolutionTrace? Trace { get; init; }`. `ResultError`:
    `[JsonIgnore] public ResolutionTrace? Trace { get; init; }`.
  NEW-DTO: CandidateSelection (Item, Common.Resolution). Evaluated: SnippetSelectors (Engines.Core) - matcher input for one
  snippet's matches, has LineBefore, no container or name, not visible from Common; SymbolCandidate (Common) - near-miss suggestion
  row; AmbiguousCandidate - the row itself. Wire impact: none (in-process).
  NEW-DTO: SelectionFact (Result, Common.Resolution). Evaluated: OtherDataItem - rendered text only, no alternatives; EngineHint -
  top-level hint, not a payload fact. Wire impact: none (rendered by Step 7).
  NEW-DTO: ResolutionTrace, ExcludedCandidate (Item, Common.Resolution). Evaluated: SnippetFailureDetail - snippet outcome only, no
  resolver path or exclusions. Wire impact: none (log only).
- Done when: `Build` 0 errors; `Search(mode: text, query: "NotImplementedException", fileGlob: "RoslynSentinel.Common/Resolution/**")`
  lists exactly three stubs (`TargetNameParameters.For`, `CandidateCallRenderer.RenderRow`, `RenderSelectionNote`); `Ratchet`
  category green (the stubs do not use `ToolCallHint` yet, so no layering baseline line here); new
  `RoslynSentinel.Tests.Server/AgentIdentityCaptureArgumentsTests.Enter_SnapshotsArgumentsWithoutIdentityKeys` passes (the
  snapshot holds the tool's arguments and no identity key; later changes to the request dictionary do not show through).
- Defaults: a property the step does not name is a RESCOPE.
- Effort: M

### Step 3 - verification helpers move to Engines.Core
- Done: `116abe7c` (all six `MemberSelection` signature helpers are obsolete forwarders)
- Files: `RoslynSentinel.Engines.Core/Resolution/DeclarationLines.cs` (new), `RoslynSentinel.Engines.Core/Resolution/SignatureEntries.cs`
  (new), `RoslynSentinel.Engines.Basic/SyntaxTargetMessages.cs`, `RoslynSentinel.Engines.Basic/MemberSelection.cs`
- Depends on: none (pairs with Step 4 after Step 2)
- Lane: implementer-senior
- Effect: text-neutral
- Change: `DeclarationLines.IdentifierLine(SyntaxNode declaration, SourceText text)` returns the line holding the declaration's
  identifier for every declaration kind (type, method, constructor, property, field and event declarator, enum member, local
  function, parameter), never an attribute line. Start from the identifier switch in `SyntaxTargetMessages.InlineDeclarationLine`
  (about `:318`, already broader than `DeclarationLine`) and move it; `SyntaxTargetMessages.DeclarationLine` (private, methods and
  constructors only) and `InlineDeclarationLine` call it. `SignatureEntries` takes the bodies of `MemberSelection.MatchesSignature`,
  `SignatureEntryOf` and `TrySplitSignature` plus the private helpers they pull in (`Normalize`, `ParameterKey`, `NameOf`,
  `IsSignatureEntry`; a helper other `MemberSelection` code still uses becomes `internal` in `SignatureEntries` and is called from
  there);
  the `MemberSelection` members become one-line forwarders marked `[Obsolete("Use SignatureEntries.<name>")]` with a `// TODO:
  inline callers of the obsolete MemberSelection forwarders` (CS0618 warnings are expected) and an INBOX line. Unit tests for
  `IdentifierLine` (attributed method, multi-line field, enum member) go in `RoslynSentinel.Tests.Resolution/DeclarationLinesTests.cs`
  (new).
- Done when: `Build` 0 errors; `DeclarationLinesTests` and the existing `MemberSelection` tests pass.
- Defaults: a helper that needs a Basic-only type stays in Basic and the step reports it.
- Effort: S

### Step 4 - one lookup for "the type named X"
- Done: `622e62fa` (only arity exclusions reach `Trace.Excluded`)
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
  NEW-DTO: TypeLookup (Result, Engines.Core.Resolution; in-process, never serialized). Evaluated: UsageTarget - usage-search shape with Solution and failure text;
  INamedTypeSymbol alone - cannot carry the selection (Q32 B). Wire impact: none.
  Not reused: `NotFoundMemberInventory.FindContainerTypeAsync` (visible through InternalsVisibleTo) returns no candidates.
- Done when: `Build` 0 errors; `TypeNameLookupTests` pass.
- Defaults: a null or blank `containerName` or `projectName` does not filter; an unknown `projectName` is NotFound with
  `MissingTargetKinds.Project` (exists in `RoslynSentinel.Common/MissingTargetKinds.cs`; if it is in the set the error mapper leaves
  unmapped, use it anyway and name the projects searched in the message).
- Effort: M

### Step 5 - verified selector values on every candidate row
- Done: `74a8a625` (the `BuildDeclarationRows` pick is baselined in `dc1e9a2b`)
- Files: `RoslynSentinel.Engines.Core/Resolution/CandidateSelectionBuilder.cs` (new), `RoslynSentinel.Engines.Core/Resolution/SyntaxTargetResolver.cs`,
  `RoslynSentinel.Engines.Core/Resolution/NameTargetLookup.cs`, `RoslynSentinel.Engines.Basic/UsageTargetResolver.cs`,
  `RoslynSentinel.Engines.Core/Resolution/TypeNameLookup.cs`, `RoslynSentinel.Tests.Resolution/CandidateSelectionBuilderTests.cs` (new),
  `RoslynSentinel.Engines.Basic/SnippetSymbolLocator.cs`, `RoslynSentinel.Tests.Tools.Basic/RenameSymbolSnippetRouteTests.cs` (Q46)
- Depends on: 1, 2, 3, 4
- Lane: implementer-senior
- Effect: text-neutral on the wire (`Selections` is `[JsonIgnore]` until Step 6 renders it)
- Change: `CandidateSelectionBuilder.Build<T>(IReadOnlyList<T> candidates, Func<T, CandidateSelection> fullValues,
  Func<CandidateSelection, IReadOnlyList<T>> narrow)` returns, per candidate, every minimal verified selection: subsets of the
  candidate's values tried in this order - `Name` with signature (only for overloads), `ContainerName` (full chain, only when unique
  among candidates), `PreferredTarget` / `SymbolKind`, then `ContextSnippet` (the identifier line from `DeclarationLines`, widened to
  two lines only when that line is not unique in the file; never `lineBefore`) - and a subset is kept only when `narrow` returns
  exactly that candidate. `narrow` applies the lookup's own rules to the full candidate set, so a value is verified against the path
  the retry takes. One `narrow` per lookup:
  - `SyntaxTargetResolver.BuildDeclarationCandidates` (45 hint callers, one function): filter the candidate declarations by
    `ContainerMatches` (full chain), `SignatureEntries.MatchesSignature` and the resolver's own snippet match (the same matcher its
    `contextSnippet` path uses), whichever keys the selection holds.
  - `NameTargetLookup.RequireSingle` (rows at about `:64-69`, 68 references, no selector parameters of its own): the same generic
    filter over its candidate symbols (full container chain, signature, identifier-line snippet). Its callers' tools may accept none
    of these keys; then the renderer falls back to the orienting call (Step 6), which is correct, not a defect.
  - `UsageTargetResolver.BuildAmbiguousCandidates`: the usage rules (exact container chain, signature, snippet per document; Steps 9
    and 10 tighten them, and their tests re-check the rows).
  - `TypeNameLookup`: its own container, dotted-name and arity rules.
  Also (Q46) the two row builders in `RoslynSentinel.Engines.Basic/SnippetSymbolLocator.cs`
  (`FindNamedSymbolInSnippetAsync`, `SeveralDeclarations`) fill `Selections`: `ContextSnippet` (widened to two lines when the
  line is not unique; never `lineBefore`) and, for `FindNamedSymbolInSnippetAsync`, `FilePath` of the declaration. A selection
  is kept only when resolving it again in that file returns exactly that symbol.
  `RenameSymbolSnippetRouteTests.NamedArgumentLabelAndValue_IsAmbiguousWithResolvableRows` (`Tests.Tools.Basic`) retries from
  `Selections` instead of `row.ContextSnippet`/`row.LineBefore`, with a case whose declaration is in another file.
  Also pass rows on the container-miss NotFound paths of usage search (readiness review anchors `:1632`, `:1738`, `:2044`, `:2120`
  before Step 1; they pass no rows today). Rows keep at most 10 counted candidates (today's cap).
- Done when: `Build` 0 errors; `CandidateSelectionBuilderTests` pass (overloads get a signature; same simple container in two
  namespaces gets the full chain; identical declaration lines get a widened snippet; a candidate no selector can split gets an
  empty list); `Tests.Engines.Basic` green.
- Defaults: a candidate with no verified selection keeps `Selections` empty (Step 6 renders an orienting call).
- Effort: M

### Step 6 - render retry calls and compact rows at the tool boundary
- Done: `d5d29a31`, test updates `ef51b729`, `8aeede26` (snippet-miss refusals carry rows too; usage-search retry values work
  after Steps 9-10)
- Files: `RoslynSentinel.Common/Resolution/CandidateCallRenderer.cs`, `RoslynSentinel.Common/AmbiguousCandidate.cs`,
  `RoslynSentinel.Services.Core/ToolErrorMapper.cs`, `RoslynSentinel.Engines.Core/Resolution/SyntaxTargetResolver.cs`
  (`BuildHintForCandidates`), `RoslynSentinel.Engines.Basic/SyntaxTargetMessages.cs`, `RoslynSentinel.Engines.Core/Resolution/NameTargetLookup.cs`,
  `docs/known-services-namespace-users.txt` (add `RoslynSentinel.Common/Resolution/CandidateCallRenderer.cs`, the first real
  `ToolCallHint` use), `RoslynSentinel.Tests.Server/CandidateCallRendererTests.cs` (new), the hint-text tests:
  - `RoslynSentinel.Tests.Engines.Basic/`: `GenericContainerNameTests`, `OverloadAmbiguityHintTests`, `LocalFunctionCandidateTests`,
    `MemberRefactoringTests` (about `:2056`, `:3045`), `AmbiguousCandidateTopLevelTypeTests`, `ToolErrorDetailTests`,
    `AmbiguousNameTargetStep9Tests`, `ForwarderRetargetEngineTests`;
  - `RoslynSentinel.Tests.Server/`: `CallToolFailureFilterTests`;
  - `RoslynSentinel.Tests.Engines.Advanced/`: `AmbiguousNameTargetTests`, `AmbiguousNameTargetStep9AdvancedTests` (the
    `RequireSingle` "matches 2 declarations" tests with the two Step9 classes and `ForwarderRetargetEngineTests`);
  - `RoslynSentinel.Tests.Asyncify/`: `AsyncBatchEngineFlagOutcomeTests`;
  - `RoslynSentinel.Tests.Engines.Advanced/BugFixTests.cs` about `:1448-1515`, `:2021`, `:2035`, `:2074`, which assert the old
  wording: "is ambiguous", `StartWith "symbolName 'Run' is ambiguous"`, `contextSnippet="`, a regex round-trip on
  `at (.+?):(\d+), contextSnippet="...`, "Not counted", "interface member" and the next-call endings; rewrite them to assert rows
  (`Selections`, `Call`, `Counted`) and the shared constant)
- Depends on: 5
- Lane: implementer-senior
- Effect: behaviour-changing (wire): Q37 rows and messages.
- Change:
  - `TargetNameParameters.For(toolName)`: the parameter each tool uses for the target's name (`Search`: `query`; `FindReferences`:
    `symbolName`; `ReadFile`, `Member`: `memberName`; `GetMethodSource`, `ChangeSignature`: `methodName`; `GetCallGraph`:
    `methodName`; `GetTypeInfo`: `typeName`; `QuerySymbolRelationships`: `name`; `TraceVariableLifetime`: `variableName`;
    `SyncInterface` and `Generate`: their type-name parameter (read it from the tool signature); `InspectSymbol` and other
    snippet-only tools: none). Verify every name against the tool's C# signature while writing the table; a test asserts each entry
    names a real parameter of that tool (through the same tool-signature lookup `ToolCallHint.Call` uses).
  - `CandidateCallRenderer.RenderRow`: picks the first selection in the row's `Selections` whose keys all exist as parameters of
    `toolName` (through the tool signature lookup `ToolCallHint.Call(toolName, ...)` already uses), with `Name` mapped through
    `TargetNameParameters`. Until Step 11 lands, `containerName` maps to `containingType` on a tool that has that parameter
    instead (`// TODO: remove the containingType mapping after the containerName rename (Step 11)`); the mapping is one method,
    `CandidateCallRenderer.ContainerParameterFor(toolName)`, which note text also uses (Step 9). The call is the original
    arguments minus every selector parameter (`SelectorParameters.All`), with the name parameter replaced by `Name` when present,
    plus the selection (a selection's `FilePath` replaces the `filePath` argument, Q46), rendered with `ToolCallHint.Call` (argument conversion as in Step 2). No usable selection: `call` is `ReadFile` of the candidate's lines and `Selects` is false. Sets `Symbol`
    (fully qualified, with signature for methods), `Location` (`path:line`) and `Call`.
  - `AmbiguousCandidate`: `[JsonIgnore]` on `ContainingType`, `ContainingNamespace`, `IsTopLevel`, `Signature`, `ContextSnippet`
    and `LineBefore`. `Counted` written only when false: `[JsonIgnore]` on the positional `Counted`, plus a wire property
    `[JsonPropertyName("counted")] [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? CountedOnWire =>
    Counted ? null : false;` (`WhenWritingDefault` on a `bool` would do the opposite). A test asserts the JSON has `counted: false`
    for an uncounted row and no `counted` key for a counted one.
  - `ToolErrorMapper.ToResultError` (both overloads) renders every `AmbiguousCandidate` in the structured detail through
    `RenderRow`, reading `ToolCallContext.Current?.ToolName` and `.Arguments`, and copies the exception's `Trace` to
    `ResultError.Trace`. No context (engine tests): rows unchanged.
  - Messages: `BuildHintForCandidates` (same signature, 45 production callers unchanged), the `SyntaxTargetMessages` overload and
    inline builders, `RequireSingle` and `GetMemberSourceAsync`'s `ReadFile` text produce one fact sentence from one shared
    constant in `SyntaxTargetResolver` (`'<name>' matches <n> declarations. Each candidate's call selects it.`); the `retryCall`
    parameter of `RequireSingle` stays for its callers but is no longer printed (its first-line defect goes with it).
  - Update the listed tests to assert structured fields and the shared constant, never literals.
- Done when: `Build` 0 errors; `CandidateCallRendererTests` (container selection, signature selection, `ReadFile` row without
  `contextSnippet`, orienting call with `selects: false`, original non-selector arguments kept, no context leaves rows, `counted`
  on the wire only when false, every `TargetNameParameters` entry is a real parameter) and the listed test classes pass, run per
  project: `Tests.Engines.Basic`, `Tests.Engines.Advanced`, `Tests.Server`, `Tests.Asyncify`, `Tests.Services.Basic`; `Ratchet` category green
  (`LayeringRatchetTests` with the new baseline line).
- Defaults: a test that pins old wording is updated to the shared constant and named in the report; any other failure is a RESCOPE.
- Effort: L

### Step 7 - selection notes and trace logging
- Done: `dc1e9a2b`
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
  Warning) pass. `ToolCallContext.ToolCallId` is null until the echo filter assigns it (about `ToolCallContext.cs:62`), so the
  call-id test calls `AssignToolCallId` on its context first; the log line writes a null id as absent, never throws.
- Defaults: a note is never added to an error result.
- Effort: M

### Step 8 - payloads that cannot carry a note get named results (Q30)
- Done: `8298f66c`, `67afdf11` (`SyncInterface` verify returns `{implementors}`; no golden moved)
- Files: `RoslynSentinel.Common/Data/TypeHierarchyReport.cs`, `RoslynSentinel.Engines.Basic/SymbolNavigationEngine.cs`
  (`VerifyInterfaceCompletenessAsync` return type), `RoslynSentinel.Services.Basic/Navigation/SymbolNavigationService.cs`
  (`GetTypeInfo` anonymous `{ Hierarchy, Members }`, about `:336`), `RoslynSentinel.Tools.Advanced/AdvancedRefactoringTools.cs`
  (`SyncInterfaceTool`, about `:635`), `RoslynSentinel.Tests.Engines.Basic/SymbolNavigationEngineGapTests.cs` (about `:126`, `:137`),
  `RoslynSentinel.Tests.Engines.Basic/ResultStatusTests.cs` (about `:369-379`), `RoslynSentinel.Tests.Services.Basic/TypeInfoResultTests.cs` (new)
- Depends on: 7
- Lane: implementer-senior
- Effect: behaviour-changing (wire): `SyncInterface` verify returns an object with an `implementors` list instead of a bare
  array; `GetTypeInfo` keeps its keys (`hierarchy`, `members`); both can carry `otherData`.
- Change: `TypeHierarchyReport` implements `IOtherDataResult` and `ISelectionResult`. `VerifyInterfaceCompletenessAsync` returns
  `InterfaceCoverageResult(List<InterfaceImplementorCoverage> Implementors)` (`IOperationResult` with `public ResultStatus Status
  => ResultStatus.Success;` as in `ConstructorCallSiteFinder.cs:85`, `IOtherDataResult`, `ISelectionResult`). `GetTypeInfo` returns `TypeInfoResult(TypeHierarchyReport Hierarchy, IReadOnlyList<TypeMemberDetail> Members)`
  (`members` stays a bare array on the wire, as today; not `TypeMembersResult`, which would nest it in an object), plus
  `[JsonIgnore(WhenWritingNull)] List<OtherDataItem>? OtherData` and `[JsonIgnore] SelectionFact? Selection`. The decorator payload
  (`DecoratorResult`, `CodeGenerationEngine.cs:53`, four strings, not `IOtherDataResult`) and the duplicate-hierarchy scan result
  get their treatment in Step 16, which edits those engines.
  NEW-DTO: InterfaceCoverageResult (Result, Engines.Basic). Evaluated: List<InterfaceImplementorCoverage> - bare list cannot carry
  otherData or a selection. Wire impact: new tool output field(s).
  NEW-DTO: TypeInfoResult (Result, Services.Basic.Navigation). Evaluated: the anonymous object it replaces (checklist item 1);
  TypeMembersResult - members only, and would change `members` to an object. Wire impact: none (same keys and shapes).
- Done when: `Build` 0 errors; the two edited test classes and a new
  `RoslynSentinel.Tests.Services.Basic/TypeInfoResultTests.Wire_KeepsHierarchyAndMembersKeys` pass (`Tests.Engines.Basic` cannot see
  `Services.Basic`; the test asserts `members` is a JSON array).
- Defaults: no field renames.
- Effort: M

### Step 9 - usage search refuses what D9 and D10 call ambiguous
- Done: `66fd8776`, tests `edc13feb`
- Files: `UsageTargetResolver.cs`, `SymbolNavigationEngine.cs`, `RoslynSentinel.Engines.Basic/SnippetSymbolLocator.cs`,
  `RoslynSentinel.Services.Basic/Navigation/SymbolRelationshipService.cs` (passes `includeTests`, maps `UsageSearchHits`, adds the
  notes), `RoslynSentinel.Services.Basic/Navigation/SearchRelationshipResults.cs` (`CallersSearchResult`,
  `ImplementationsSearchResult`, `ReferencesSearchResult` gain `ISelectionResult`), `CandidateCallRenderer.cs`
  (`RenderHiddenFamilyNote`), `RoslynSentinel.Tests.Engines.Basic/UsageTargetSearchTests.cs` (new; engine behaviours, against the
  engine), `RoslynSentinel.Tests.Services.Basic/UsageSearchNoteTests.cs` (new; service-rendered notes and `ISelectionResult` on the
  `*SearchResult` records), `RoslynSentinel.Tests.Engines.Basic/SnippetDeclaredNameResolutionTests.cs` (about `:126`, destructures
  the `FindCallersWithTargetAsync` tuple), the internal `FindCallersAsync` forwarder in `SymbolNavigationEngine.cs` (about `:1569`;
  returns `.Items`), `RoslynSentinel.Tests.Engines.Advanced/BugFixTests.cs` (callers test about `:1405`;
  the `Counted=false` rows asserted at about `:1490` and `:1515` come from `PreferClassMember`, which this step deletes),
  `RoslynSentinel.Tests.Engines.Basic/MemberRefactoringTests.cs`, `RoslynSentinel.Tests.Resolution/Corpus/ResolverAdapters.cs`,
  `.../Corpus/AmbiguityCorpus.cs`
- Depends on: 5, 6, 7
- Lane: implementer-senior
- Effect: behaviour-changing: searches that silently picked one of several are Ambiguous with rendered calls; one
  override/implementation family resolves to its root with a note (Q40 B); test-project candidates drop out while `includeTests`
  is false (Q40 D); a type with its own constructors resolves to the type with a Q28 note; an unresolved target is NotFound, never zero results (Q24).
- Change:
  - Carrier (checklist items 1 and 6): `FindCallersWithTargetAsync` returns `UsageSearchHits<CallerInfo>` instead of its tuple
    `(List<CallerInfo> Callers, ISymbol Target, Solution Solution)` (`SymbolNavigationEngine.cs:1575`; update its callers, found
    with `Search(mode: references)`). New `FindImplementationsWithTargetAsync` returns `UsageSearchHits<ImplementationInfo>`;
    `FindImplementationsForMemberAsync` (`:1945`, `List<ImplementationInfo>`) becomes a one-line forwarder returning `.Items`, so
    its callers are unchanged. Both engine methods stay a few lines and delegate resolution to `UsageTargetResolver` (Execution
    rules, placement). `IncludeTests` reaches `UsageTargetQuery` through a trailing `bool includeTests = true` on both engine
    methods (true keeps today's candidates for other callers); `SymbolRelationshipService` passes the tool's value. The service
    copies `Hits.Target.Selection` onto `CallersSearchResult` / `ImplementationsSearchResult` / `ReferencesSearchResult`, each
    gaining `[JsonIgnore] SelectionFact? Selection` and `ISelectionResult` (Step 7 renders the note).
    `public sealed record UsageSearchHits<TItem>(IReadOnlyList<TItem> Items, UsageTarget Target, int HiddenCount,
    IReadOnlyList<string> HiddenMembers)` in `UsageTargetResolver.cs` (`HiddenCount`/`HiddenMembers` for Q41; 0 and empty
    otherwise).
    NEW-DTO: UsageSearchHits (Item, Engines.Basic; in-process engine-to-service element, never serialized; the service wraps it in
    the existing `*SearchResult` records). Evaluated: the tuple it replaces (checklist item 1); UsageTarget - target only, no
    items; CallersSearchResult - Services layer, not visible to the engine. Wire impact: none.
  - File-scoped: remove the class-member preference set and the overload-key collapse (`GetOverloadKey`, about `:1519`, ignores the
    containing type). Candidates are distinct by declared symbol (`SymbolEqualityComparer` on `PartialDefinitionPart ?? symbol`).
    Any `BaseFieldDeclarationSyntax` maps to its symbol through the matching declarator. A type plus its own constructors is the
    type, returned with a `SelectionFact` (Q2), both paths.
  - Family rule (Q40 B), references and callers purposes, both paths: after de-duplication, if every candidate shares one root
    (walk `OverriddenMethod`/`OverriddenProperty`/`OverriddenEvent` to the top, then the interface members it implements via
    `ExplicitInterfaceImplementations` or `ContainingType.AllInterfaces` + `FindImplementationForInterfaceMember`; several
    interface roots are not one family), the target is the root with a `SelectionFact` (rule `SelectionRules.Family`, others = the
    other members). The search call stays as is (it already cascades; Q40 probe). No per-hit tagging.
  - Explicit narrowing (Q41): `UsageTarget.ExplicitlySelected` is true when `containerName`/`containingType` or a snippet selected
    the target, false for the family rule. Explicit: the callers and references paths keep only `ReferencedSymbol` groups whose
    `Definition` (compare `OriginalDefinition`, partial parts as one) is the target, and set `HiddenCount` (dropped locations) and
    `HiddenMembers` (the dropped definitions' display names). Family rule or a single candidate with no narrowing: keep every
    group. When `HiddenCount > 0` the service adds the note from new `CandidateCallRenderer.RenderHiddenFamilyNote(int count,
    IReadOnlyList<string> members, string toolName)`: `<n> more call sites bind to other members of this family (<members>); omit
    <container parameter> to include them.`, where the container parameter comes from `ContainerParameterFor(toolName)` (Step 6),
    so the note says `containingType` until Step 11 and `containerName` after it (facts and options only).
  - `includeTests` (Q40 D): `UsageTargetQuery.IncludeTests`; while false, drop candidates whose project
    `TestProjectDetector.IsTestProject` accepts if a non-test candidate remains, recording each as an `ExcludedCandidate` (rule
    `SelectionRules.IncludeTests`). Apply before the family rule and the D10 count. Fixture (the two `includeTests` engine tests
    only): `IsTestProject` reads the `.csproj` from disk (looks for `Microsoft.NET.Test.Sdk`), so they write a temporary test
    csproj the way `RoslynSentinel.Tests.Services.Basic/FindReferencesAmbiguityToolTests.cs` does (heavy-fixture reason: the detector
    reads disk).
  - Test layers (owner rule: test each behaviour at the layer that owns it): family rule, two roots Ambiguous, D10 rows, the
    `includeTests` candidate filter, the Q41 group filter, `SelectionFact` and `ExcludedCandidate` are engine tests in
    `Tests.Engines.Basic/UsageTargetSearchTests` against the engine; the Q41 hidden-family note, the Q24 zero-result note and
    `ISelectionResult` on the three `*SearchResult` records are service tests in `Tests.Services.Basic/UsageSearchNoteTests`.
  - Implementations purpose, both paths: apply the eligibility filter (file-scoped has none today), renaming
    `PreferImplementableMember` to `EligibleForImplementations`; an interface member beside a non-virtual implementer still resolves
    (`FindImplementations_InterfaceAndImplementerSameSignatureNoSnippet_DoesNotThrow` stays green). Callers purpose: delete
    `PreferClassMember`.
  - Explicit implementations: `SnippetSymbolLocator`'s expected-name match compares the last segment of `symbol.Name` (`IFoo.M`
    matches `M`).
  - By name: de-duplicate candidates by (file path, span); `containingType` uses `SyntaxTargetResolver.ContainerMatches` (exact chain,
    D9); with a snippet, try every candidate document: distinct resolved symbols, or one resolved and another ambiguous, are
    Ambiguous.
  - Not found versus empty (Q24/Q26): with `FindImplementationsWithTargetAsync` (above) a zero result names the target; a
    zero-result success carries the resolved doc-comment id as an `otherData` note the service adds (one fact sentence; no call).
  - Fix the XML doc of `FindCallersAsync` (it says all candidate locations are searched).
  - Corpus: add a `UsageTargetAsync` adapter (through the public engine) and an optional per-adapter expected outcome on
    `AmbiguityCase` where Q2 or eligibility legitimately differ.
  - Flip tests that assert preference, including `FindCallersAsync_NoFilePath_ClassInSameFileAsInterface_StillResolves`.
- Done when: `Build` 0 errors; `UsageTargetSearchTests` (`Tests.Engines.Basic`), `UsageSearchNoteTests` (`Tests.Services.Basic`),
  `ResolverConformanceTests`, the edited classes and the existing `Tests.Services.Basic` classes
  `FindReferencesAmbiguityToolTests`, `FindReferencesIncludeTestsTests` and `ConstructionSiteFindingsTests` pass.
- Defaults: a pinned test that asserts preference may be flipped and is named in the report; any other failure is a RESCOPE.
- Effort: M

### Step 10 - usage search takes a signature in the name and honours symbolKind
- Done: `df92e1a6`, tests `edc13feb`, fix `67bc8ef1` (primary-constructor refusal retry values)
- Files: `UsageTargetResolver.cs`, `SymbolNavigationEngine.cs`, `RoslynSentinel.Services.Basic/Navigation/SymbolRelationshipService.cs`,
  `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs`, `RoslynSentinel.Tests.Engines.Basic/UsageSelectorEngineTests.cs`
  (new; signature and `symbolKind` selection against the engine), `RoslynSentinel.Tests.Services.Basic/SearchUsageSelectorTests.cs`
  (new; `FindReferences` splits the signature), `RoslynSentinel.Tests.Tools.Basic/SearchUsageSelectorTests.cs`
  (new; `Search` dispatches `symbolKind`; `DispatchSearch` is in the tool class)
- Depends on: 9
- Lane: implementer-senior
- Effect: behaviour-changing: `Search(mode: callers, query: "Run(int)")` and `FindReferences(symbolName: "Run(int)")` select that
  overload; `Search`'s `symbolKind` filters usage modes. The `FindReferences failed:` error prefix stays (Q42).
- Change:
  - `FindCallersWithTargetAsync` and `FindImplementationsWithTargetAsync` gain trailing `string? signatureEntry = null,
    SymbolKindFilter symbolKind = SymbolKindFilter.any`, forwarded into `UsageTargetQuery`.
  - `SymbolRelationshipService.FindReferences`: `SignatureEntries.TrySplitSignature(symbolName, out var bareName)` at the top; pass the
    bare name and the entry on. It gains a trailing `SymbolKindFilter symbolKind = SymbolKindFilter.any` that only `DispatchSearch`
    sets (the `FindReferences` tool has no `symbolKind` parameter and gets none). `DispatchSearch` passes `symbolKind`, uses the bare
    name for `AddZeroHitEvidence`, and deletes the "symbolKind is ignored" note. Error text and its prefix are unchanged.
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
- Done when: `Build` 0 errors; `UsageSelectorEngineTests` (`Tests.Engines.Basic`), `SearchUsageSelectorTests`
  (`Tests.Services.Basic` and `Tests.Tools.Basic`) and `ClaudeLeanSchemaBudgetTests` pass; both golden sets regenerated and only the `Search` line moved (Q45).
- Defaults: a bare name and `symbolKind: any` behave as after Step 9; if the `Search` total exceeds its cap, shorten the sentence
  before raising.
- Effort: M

### Step 11 - containerName on every tool (Q35/Q38)
- Done: `67bc8ef1`
- Files: `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs` (`Search` about `:135`, `GetFileOutline` about `:51`),
  `RoslynSentinel.Tools.Basic/WorkspaceTools.cs` (facade about `:345`, `:360`), `RoslynSentinel.Tools.Basic/SymbolNavigationTools.cs`
  (`LocateSymbol` about `:26`), `RoslynSentinel.Tools.Basic/SymbolRelationshipTools.cs` (`FindReferences` about `:74`),
  `RoslynSentinel.Tools.Basic/QualifyCrefsTools.cs`, `RoslynSentinel.Tools.Basic/RefactoringExtractionDocsTools.cs`
  (`SummaryComment`'s `containingTypeName`, about `:56`), plus the files the renames and string fixes reach (43 named arguments in 17
  test files; quoted `"containingType"` in `AgentIdentityCapture.cs`, `SymbolNotFoundDetail.cs`, `NotFoundMemberInventory.cs`,
  `WorkspaceReadNavigationTools.cs` (`FindMisplacedSearchParameters`),
  `Tests.Harness/FaultScenarios.cs:133`, `FaultScenariosTests.cs`, `SymbolNotFoundDetailTests.cs`,
  `AmbiguousCandidateTopLevelTypeTests.cs`, `LocateSymbolNotFoundCandidateTests.cs`, `SearchModeTests.cs`,
  `RoslynSentinel.Engines.Basic/BasicRefactoringEngine.cs` about `:1572` (a `"containingTypeName"` hint pair the renames do not
  reach); `AsyncOptimizationEngine.cs` has no quoted `"containingType"` (its hits are code identifiers);
  `RenameSymbolSnippetRouteTests` and `SnippetNamedSymbolResolutionTests` use `"containingType"` as a symbol name under test and
  are left alone), `CandidateCallRenderer.cs` (remove the temporary mapping), `RoslynSentinel.Common/Resolution/SelectionRules.cs` (drop
  `containingType` from `SelectorParameters.All`)
- Depends on: 10. The `RenameSymbol` route is committed (plan_parameter_rename Steps 1-7 at `9d90732d`) and probed (Tool probes,
  Step 11 re-probe); Step 11 is in-run. Before starting, re-read `SnippetSymbolLocator.cs`, `AgentIdentityCapture.cs` and the
  `RenameSymbol` schema (that plan is fully committed through `65c501f5`).
- Lane: implementer-sweep (dispatches A-D), then implementer-senior (dispatch E)
- Effect: behaviour-changing (wire): the parameter is `containerName` on every tool.
- Change: each rename is `RenameSymbol(filePath: <tool file>, contextSnippet: <the parameter's declaration line>, symbolName:
  "containingType", newName: "containerName")` (`symbolName: "containingTypeName"` for `SummaryComment`) with
  `renameCounterparts` left at its default true. Sweep tiers allow 2 operations and (tier 3) 3 projects per dispatch. Tool-parameter
  named arguments measured 2026-12-10 (`Search(mode: text, query: "containingType(Name)?:\s")` over test projects; engine-level
  named arguments such as `BugFixTests`, `SummaryCommentContainerTests`, `NotFoundInventoryTests` name engine or service parameters,
  which stay; so do those in `OutlineEnumMemberTests`, `QualifyCrefsToolTests` and `QualifyCrefsProjectMissTests`, now in
  `Tests.Services.Basic` and calling services):
  - A: `Search` and `GetFileOutline` (`WorkspaceReadNavigationTools.cs`): about 10 sites in `SearchModeTests`, `BatteryTwentyTests`,
    `LocateSymbolNotFoundCandidateTests`, `GetFileOutlineNestedShapeTests`; projects `Tools.Basic`,
    `Tests.Tools.Basic`.
  - B: the two `WorkspaceTools` facade parameters (skip one that A's counterpart rename already changed; the report says which);
    sites in `BatteryTwentyTests`; same 2 projects.
  - C: `LocateSymbol` and `FindReferences`: about 3 sites in `FindReferencesToolContainingTypeTests`; same 2 projects.
  - D: `QualifyCrefs` and `SummaryComment`: no tool-parameter test sites; same 2 projects.
  Each sweep dispatch first runs its renames with `dryRun: true`; if the preview touches more than 3 projects (counterparts
  reaching service or engine parameters), it stops and that dispatch moves to implementer-senior.
  - E (senior, hand edits): fix the quoted wire strings the four `residualMentions` lists name: hint text and `ReadString` keys
    name `containerName` (`AgentIdentityCapture` reads only `containerName`), the `BasicRefactoringEngine.cs:1572` hint pair, a
    replayed tool call in a test fixture; recorded transcript samples used as parser data (`Tests.ModelEval.ErrorVariants/TestData`)
    are left. No alias for the old name. Remove `containingType` from `SelectorParameters.All`, and remove the Step 6
    `containingType` mapping in `ContainerParameterFor` and its TODO. Service and engine C# parameter names may stay.
  Each sweep dispatch builds and runs `Tests.Tools.Basic`; E runs the Done-when.
- Done when: `Build` 0 errors; `Search(mode: text, query: "\"containingType")` finds no production wire string except recorded
  data; `Tests.Tools.Basic`, `Tests.Services.Basic`, `Tests.Harness` (`FaultScenariosTests`) and `ClaudeLeanSchemaBudgetTests` pass; both golden sets
  regenerated and only the renamed tools' lines moved (Q45).
- Defaults: if the tool cannot rename a parameter, stop and report TOOL-GAP; never rename by hand (Q39).
- Effort: M

### Step 12 - Member(remove) precheck searches from the resolved declaration
- Done: `ebd4f257`, tests `edc13feb`
- Files: `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs`, `SymbolNavigationEngine.cs` (two thin entry
  points), `UsageTargetResolver.cs` (the logic), `RoslynSentinel.Tests.Tools.Basic/MemberTargetToolTests.cs`,
  `RoslynSentinel.Tests.Tools.Basic/MemberRemoveTests.cs` (run; edit only if a test pins the old by-name precheck)
- Depends on: 9
- Lane: implementer-senior (5 files is over depth tier 1)
- Effect: behaviour-changing: the precheck cannot fail to resolve, or count another symbol, after the removal target resolved.
- Change: write `Remove_EventField_PrecheckResolves` first, without a `contextSnippet` (the precheck's `GetDeclaredSymbol` returns
  null for `event EventHandler X;` and its fallback handles only `FieldDeclarationSyntax`). Add engine entry points
  `FindCallersOfDeclarationAsync(FilePathWrapper, TextSpan, CancellationToken)` and `FindImplementationsOfDeclarationAsync(...)`
  (a few lines each) that delegate to `UsageTargetResolver` methods taking the declared symbols of `removalNode` in the same
  committed snapshot. For any `BaseFieldDeclarationSyntax` check every
  declarator (positional parameter: the property; ineligible for implementations: empty). `MemberRemoveAsync` uses them instead of
  the two by-name calls (about `:840-841`). Refusal text unchanged. Add `Remove_OneOfTwoVariables_SiblingUsed_IsRefused`.
- Done when: `Build` 0 errors; one `RunTest` on `Tests.Tools.Basic` filtered to `MemberRemoveTests|MemberTargetToolTests` passes.
- Defaults: if the new test passes before the change, report it and drop this step. If a symbol cannot be obtained, keep refusing.
- Effort: S

### Step 13 - member view and ReadFile are strict; the read default and its setting
- Done: `332b32b8`
- Files: `SymbolNavigationEngine.cs` (`GetMemberSourceAsync`), `RoslynSentinel.Engines.Core/Resolution/SyntaxTargetResolver.cs`,
  `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs` (`MemberViewAsync`),
  `RoslynSentinel.Services.Basic/FileEdits/WorkspaceFileEditService.cs` (`ReadFile` member path),
  `RoslynSentinel.Common/Configuration/MemberReadDefaultOptions.cs` (new), `RoslynSentinel.Tools.Basic/WorkspaceTools.cs` (`ReadFile`
  `preferredTarget` type and description, about `:338`), `RoslynSentinel.Tools.Basic/RefactoringStructuralTools.cs` (`Member`
  description), `RoslynSentinel.Engines.Basic/ViewResults.cs` (`MemberSourceViewResult`), the file declaring
  `MemberSourcePaging.ToViewResult` (`RoslynSentinel.Services.Basic/FileEdits/`, find with `Search(mode: symbol)`), tests
  (`MemberRefactoringTests.cs` including about `:3944-3950`, `ReadFileTests.cs` about `:853-861`, `MemberAddReplaceViewTests.cs` about
  `:100-107`, `MemberNotFoundDetailTests.cs`, `GenericContainerNameTests.cs`, `ResolverAdapters.cs`,
  `RoslynSentinel.Tests.Engines.Basic/OverloadAmbiguityHintTests.cs` about `:37` (calls `FilterByContainingType`),
  `RoslynSentinel.Tests.Engines.Basic/MemberReadScenarioTests.cs` (new), `RoslynSentinel.Tests.Services.Basic/MemberReadDefaultTests.cs`
  (new); `MemberNotFoundDetailTests` and `GenericContainerNameTests`
  are in `RoslynSentinel.Tests.Engines.Basic/`), `docs/generated/configuration.md` (regenerated for the new setting)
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
  - "Omitted" must reach the engine as null: the `ReadFile` tool declares `PreferredTarget preferredTarget =
    PreferredTarget.constructor` (`WorkspaceTools.cs:338`), the service has the same default (`WorkspaceFileEditService.cs` about
    `:866`) and `MemberViewAsync` takes a non-nullable value, fed by the coalesce `preferredTarget ?? PreferredTarget.constructor`
    in the `Member` view branch (`RefactoringStructuralService.cs:675`). Make all three `PreferredTarget?` defaulting to null and
    remove that coalesce (`Member`'s tool parameter is already nullable). Schema: `ReadFile.preferredTarget` loses `"default": "constructor"` and becomes nullable; measure the delta
    with the description change below.
  - `MemberReadDefaultOptions` follows `ReadFilePagingOptions` exactly: `[StartupSettingGroup("Member read default")] public static
    class MemberReadDefaultOptions` with `public static readonly StartupSetting<MemberReadDefault> Setting =
    StartupSetting.Enum<MemberReadDefault>("--member-read-default", "ROSLYNSENTINEL_MEMBER_READ_DEFAULT", MemberReadDefault.strict,
    "<help>", SettingScope.Server)` (`StartupSetting.Enum` as in `ErrorPolicyOptions.ModeSetting`), `public static MemberReadDefault
    Value => Setting.Value` and `public static void Configure(string[] args) => StartupSettings.ConfigureGroup(typeof(
    MemberReadDefaultOptions), args)`. Production code calls no `Configure` for `ReadFilePagingOptions` (the group attribute is how it
    is picked up); do the same. `enum MemberReadDefault { strict, @class }` in the same file. The two services pass
    `PreferredTarget.@class` when the tool's `preferredTarget` is null and the setting is `class`, else null.
  - Selection carrier (checklist item 6): `GetMemberSourceAsync` keeps its tuple `(EditOutcome Outcome, string? Message, string?
    ErrorCode, MemberSourceInfo? Source)` (`SymbolNavigationEngine.cs:3060`); converting it is out of scope and already tracked by
    the existing `// TODO: GetMemberSourceAsync still returns a 4-tuple` at `RefactoringStructuralService.cs:720` (no new TODO).
    The `requireContainerMatch` TODO beside it (`:719`) is closed by this step: delete it. `SymbolNavigationEngine.MemberSourceInfo` gains `[JsonIgnore]
    SelectionFact? Selection` (one added property on an existing record). `MemberSourceViewResult` gains `[JsonIgnore] SelectionFact?
    Selection` and `ISelectionResult`; `MemberSourcePaging.ToViewResult` copies it. The `ReadFile` member path returns
    `MemberSourcePaging.ToViewResult` too (`WorkspaceFileEditService.cs:896`), so both tools get the note.
  - Delete `PreferNonInterfaceMember` and `FilterByContainingType`, their tests and the comments naming them (`SyntaxTargetResolver.cs`
    about `:545`). Log the deletion in `docs/current/references/reference_removed_code.md`.
  - `preferredTarget` descriptions (`ReadFile` 127 characters, `Member` 132): reword to hold under both settings, for example
    "Only with memberName. class: the type over any same-named member; constructor: the constructor. Omitted: the server's
    member-read default." (138 characters: `ReadFile` +11, `Member` +6 before the removed default; trim to fit). Budget rule in
    Execution rules.
  - Scenario map (Q31/Q34; the tests use these row numbers). Target `memberName: "Widget"`, `preferredTarget` omitted unless the
    row says otherwise. "Other matches" never includes the type's own constructors. Every automatic pick is disclosed (Q28), so a
    type chosen over its own constructors carries a `Selection` (rule `SelectionRules.TypeOverOwnConstructor`, as in Step 9's Q2
    case); a type chosen over other matches carries rule `SelectionRules.TypeOverMembers` (renamed from `ClassReadDefault` in
    Execution rules, because it applies both to the `class` setting and to an explicit `preferredTarget: class`):

    | Row | Declarations named `Widget` | `strict` (default) | `class` |
    | --- | --- | --- | --- |
    | 1 | class `Widget` with its own constructors only | the type, `Selection` (`TypeOverOwnConstructor`) | the type, `Selection` (`TypeOverOwnConstructor`) |
    | 2 | class `Widget`, plus property `Widget` in class `Other` | Ambiguous, 2 rows | the type, `Selection` (`TypeOverMembers`) |
    | 3 | class `Widget`, plus method `Widget()` in class `Other` | Ambiguous, 2 rows | the type, `Selection` (`TypeOverMembers`) |
    | 4 | class `Widget` and class `Widget<T>` | Ambiguous, 2 rows | Ambiguous, 2 rows (two types) |
    | 5 | property `Widget` in classes `A` and `B`, no type | Ambiguous, 2 rows | Ambiguous, 2 rows |
    | 6 | top-level class `Widget` and nested `Outer.Widget` | Ambiguous, 2 rows | Ambiguous, 2 rows |
    | 7 | row 1 with exactly one constructor, `preferredTarget: constructor` | the constructor | the constructor |
    | 8 | row 2 with `preferredTarget: class` | the type, `Selection` (`TypeOverMembers`) | the type, `Selection` (`TypeOverMembers`) |

    A type with no constructor declared in source behaves as row 1 without a `Selection` (nothing else matched).

    Test layers: the matrix is an engine behaviour, so `RoslynSentinel.Tests.Engines.Basic/MemberReadScenarioTests` (new) runs
    rows 1-8 against `GetMemberSourceAsync` with `preferredTarget` null (the `strict` column) and `class` (the `class` column).
    `RoslynSentinel.Tests.Services.Basic/MemberReadDefaultTests` (new) covers only the service: with the `class` setting a null
    `preferredTarget` reaches the engine as `class`; an explicit `preferredTarget` wins over the setting; the note is rendered on
    `ReadFile` and `Member(view)` results. It sets the setting with `MemberReadDefaultOptions.Configure([...])`, resets with
    `Configure([])` in `[TearDown]`, and is `[NonParallelizable]` (precedent: `ReadFileTests.cs:50`).
- Done when: `Build` 0 errors; the listed test classes pass, plus `MemberReadScenarioTests` (`Tests.Engines.Basic`),
  `MemberReadDefaultTests`, `MemberViewAmbiguityToolTests` and `MemberLocalFunctionViewTests` (`Tests.Services.Basic`);
  `Search(mode: text, query:
  "PreferNonInterfaceMember|bool requireContainerMatch|requireContainerMatch:")` finds nothing in `.cs` files
  (`RequireContainerMatchAsync` in `MemberEditEngine` is unrelated); `ClaudeLeanSchemaBudgetTests` pass; both golden sets
  regenerated and only the `ReadFile` and `Member` lines moved (Q45); `docs/generated/configuration.md` regenerated with
  `scripts/Generate-ArchitectureMap.ps1` so `ConfigurationReferenceFreshnessTests` (`Ratchet` category) passes.
- Defaults: `MemberRefactoringTests` cases that pin "container names the type itself" stay green unchanged.
- Effort: L

### Step 14 - GetMethodSource stops preferring and widening
- Done: `aed9210d`, `ca05473b`
- Files: `RoslynSentinel.Services.Basic/Navigation/WorkspaceReadNavigationService.cs`, `RoslynSentinel.Tests.Tools.Basic/GetMethodSourceTests.cs`
- Depends on: 6 (files disjoint from Step 13)
- Lane: implementer
- Effect: behaviour-changing: wrong case is MethodNotFound with the case-only match as a row; interface plus implementation is
  Ambiguous; the name miss carries rows instead of placeholder calls.
- Change: remove the case-insensitive member fallback, the case-insensitive local-function match used for resolution and the
  interface-yield rule (find them by their comments; anchors moved with the paging plan). `FindLocalFunctions` also feeds the
  not-found builder: keep case-only suggestions there, as rows. `BuildCandidateRows` (about `:251-259`) fills `Selections` (name
  with signature, `containerName`) instead of full declaration text and the attribute line; the name-miss `GetMethodSource` hint
  with `"<filePath>"` placeholders (about `:228`) goes, and the not-found carries the rows as structured detail (about `:242`).
- Done when: `Build` 0 errors; `GetMethodSourceTests` and `ReadNavigationRecordsObservedTests` (`Tests.Services.Basic`) pass.
- Defaults: the local-function fallback (Q3) and plan 3's signature rules are unchanged.
- Effort: S

### Step 15 - call graph refuses instead of preferring
- Done: `3b01898e`
- Files: `SymbolNavigationEngine.cs`, `RoslynSentinel.Tests.Engines.Advanced/BugFixTests.cs` (about `:1302`, `:1326`),
  `RoslynSentinel.Tests.Engines.Basic/CallGraphNullReturnRegressionTests.cs`, `RoslynSentinel.Tests.Tools.Advanced/AmbiguousNameTargetToolTests.cs`
  (about `:96-228`), `RoslynSentinel.Tests.Tools.Advanced/BatteryTwentyTwoTests.cs` (about `:678-709`),
  `RoslynSentinel.Engines.Advanced/AntiPatternEngine.cs` (`GenerateCallTreeAsync` about `:2827`, the second caller of
  `ResolveCallGraphMethod`)
- Depends on: 9
- Lane: implementer-senior
- Effect: behaviour-changing: `GetCallGraph` is Ambiguous for an interface plus class pair without a snippet; a callee that does not
  bind to exactly one symbol is left out (Q15).
- Change: `ResolveCallGraphMethod` (about `:1200`) drops the class-over-interface preference and calls `NameTargetLookup.RequireSingle`
  (its `AntiPatternEngine.GenerateCallTreeAsync` caller gets the same rule; its rows render through `TargetNameParameters`'
  `GetCallGraph` entry). `BuildCallGraphNodeAsync` uses `Symbol`, else `CandidateSymbols` only when it
  holds exactly one. Update the listed tests; add `CallGraph_InterfacePair_IsAmbiguous` and `CallGraph_TwoCandidateCallee_IsOmitted`.
- Done when: `Build` 0 errors; the listed test classes pass.
- Defaults: other `RequireSinglePreferringInterfacePair` callers are untouched.
- Effort: S

### Step 16 - the type-name picks use TypeNameLookup
- Done: `46ace88a`, fix `4dc0a899`
- Files: `SymbolNavigationEngine.cs`, `RoslynSentinel.Engines.Advanced/CloneDetectionEngine.cs`,
  `RoslynSentinel.Engines.Advanced/CodeGenerationEngine.cs`, `RoslynSentinel.Engines.Basic/CompilerErrorLookupHelper.cs`,
  `RoslynSentinel.Services.Basic/Navigation/SymbolRelationshipService.cs` (the broaden-on-empty pass, about `:99-165`, moved here
  from Step 17), `RoslynSentinel.Services.Basic/Navigation/SymbolRelationshipsResult.cs`, `RoslynSentinel.Services.Basic/Navigation/SymbolNavigationService.cs` (`GetTypeInfo` empty-list reading),
  `RoslynSentinel.Tools.Advanced/ScanTools.cs` (about `:700`, `:1082`: callers of the wrapped results),
  `RoslynSentinel.Tools.Experimental/CodeTransformTools.cs` (`Generate`, about `:1191`, if it builds the decorator payload),
  `RoslynSentinel.Tests.Engines.Basic/TypeNameLookupEngineTests.cs` (new; engine and helper behaviours),
  `RoslynSentinel.Tests.Services.Basic/TypeNameLookupToolTests.cs` (new; service behaviours only: the broaden pass here, the
  `containerName` rows in Step 17), `RoslynSentinel.Tests.Engines.Advanced/CodeGenerationTypeLookupTests.cs` (new; `Tests.Tools.Basic` references neither
  `Engines.Advanced` nor `Tools.Experimental`), and the tests Q26 flips from "empty" to NotFound:
  `RoslynSentinel.Tests.Engines.Basic/SymbolNavigationEngineGapTests.cs` (about `:82-86`, `:108-112`, `:159-163`),
  `RoslynSentinel.Tests.Engines.Advanced/NewFeaturesTests.cs` (`CloneInHierarchy_ReturnsEmpty_WhenTypeNotFound` about `:408`, plus
  the result-type sites about `:395` and `:440`), `RoslynSentinel.Engines.Basic/TypeLookupItems.cs` (new),
  `RoslynSentinel.Tests.Battery.Advanced/BatteryThirtyFiveTests.cs` (`GetTypeHierarchy_NotFound_ReturnsError`, about `:253`)
- Depends on: 4, 8, 9
- Lane: implementer-senior
- Effect: behaviour-changing: same-named types are Ambiguous with calls; a dotted name resolves; a missing type or project is
  NotFound instead of an empty list (Q26); an arity pick carries a note.
- Change: replace the first-project picks in `FindAllImplementationsAsync` (about `:643`), `GetTypeMembersDetailAsync` (about `:719`),
  `VerifyInterfaceCompletenessAsync` (about `:819`), `FindExtensionMethodsAsync` (about `:885`; one lookup over the solution; a
  metadata type name keeps today's name-string matching), `GetTypeHierarchyAsync` (about `:3362`),
  `FindStructuralInterfaceMatchesAsync` (about `:3515`), `CloneDetectionEngine` (about `:98`) and `CodeGenerationEngine` (about `:764`;
  derive generated names from `symbol.Name`). Results carry the lookup's `SelectionFact` through `ISelectionResult` (Step 8 types).
  Carriers (Q30 B settles that every payload a note can reach carries it):
  - The four bare-list methods `FindAllImplementationsAsync` (about `:624`), `GetTypeMembersDetailAsync` (about `:700`),
    `FindExtensionMethodsAsync` (about `:865`) and `FindStructuralInterfaceMatchesAsync` (about `:3497`) return
    `TypeLookupItems<TItem>` instead of `List<TItem>`: `public sealed record TypeLookupItems<TItem>(IReadOnlyList<TItem> Items,
    SelectionFact? Selection)` in `RoslynSentinel.Engines.Basic/TypeLookupItems.cs` (new). Callers unwrap `.Items` and pass
    `Selection` on: `SymbolRelationshipService.RunRelationshipQueryAsync` (`:48` implementorsOf, `:51` extensionsFor; the switch arms
    unwrap `.Items` before the `hideTestHits` branch, whose casts `(List<ImplementationInfo>)result` and
    `(List<ExtensionMethodInfo>)result` (about `:62`, `:64`) would otherwise throw `InvalidCastException`; its private return gains
    the selection through a private named record, no tuple). `QuerySymbolRelationships` returns the named record
    `SymbolRelationshipsResult` (`Services.Basic/Navigation/SymbolRelationshipsResult.cs:8`), which gains `[JsonIgnore]
    SelectionFact? Selection` and `ISelectionResult`; no wire change. `SymbolNavigationService.GetTypeInfo` (`:310`, copies it onto `TypeInfoResult.Selection`),
    `CompilerErrorLookupHelper.FindStructuralMatchesAsync` (`:597`, ignores it), and `SymbolNavigationEngineGapTests` (`:76`, `:86`,
    `:102`, `:112`, `:152`, `:163`; `.Items`). The name is free (checked 2026-12-10 with `Search(mode: symbol)`).
    NEW-DTO: TypeLookupItems (Item, Engines.Basic; in-process engine-to-service element, never serialized). Evaluated:
    List<TItem> - cannot carry a selection (Q30, checklist item 1); TypeLookup (Engines.Core) - one type, no items;
    UsageSearchHits - carries a usage target and Q41 counts, not a type pick. Wire impact: none (services unwrap).
  - `CloneDetectionEngine.FindDuplicateBlocksInHierarchyAsync` (`:77`) returns `DuplicateHierarchyResult(List<DuplicateBlockGroup>
    Groups)` (`IOperationResult` with `public ResultStatus Status => ResultStatus.Success;` as in `ConstructorCallSiteFinder.cs:85`,
    `IOtherDataResult`, `[JsonIgnore] SelectionFact? Selection`, `ISelectionResult`) instead of `List<DuplicateBlockGroup>`;
    `FindDuplicateBlocksInClassAsync` (`:37`) is unchanged. Update the `ScanTools.cs` caller and the `NewFeaturesTests.cs` sites
    about `:395`, `:408` and `:440`.
    NEW-DTO: DuplicateHierarchyResult (Result, Engines.Advanced). Evaluated: List<DuplicateBlockGroup> - bare list cannot carry
    otherData or a selection (Q30); InterfaceCoverageResult - different element. Wire impact: new tool output field(s) (`groups`).
  - `DecoratorResult` (`CodeGenerationEngine.cs:53`) gains `[JsonIgnore(WhenWritingNull)] List<OtherDataItem>? OtherData`,
    `[JsonIgnore] SelectionFact? Selection`, `IOtherDataResult` and `ISelectionResult` (extension of an existing record; wire
    unchanged unless a note is added).
  Add optional `containerName` to the engine methods Step 17 forwards to.
  Broaden pass (moved from Step 17 so `QuerySymbolRelationships` never errors between the steps): the pass in
  `SymbolRelationshipService` (about `:99-165`) runs on a `ToolNotFoundException` from the primary kind (it ran on an empty list
  before this step) and replaces its bare `catch` with the two typed exceptions; a found-empty primary result is returned as
  empty. `CompilerErrorLookupHelper` (about `:445-512`, `:571-603`)
  passes full names, catches `ToolNotFoundException` and `ToolAmbiguousMatchException` per candidate instead of one `catch` around
  the whole `foreach`, so one clash does not empty the hint list, and ignores selections. `SymbolNavigationService.GetTypeInfo`
  (about `:290-325`) stops reading an empty member list as "type may not exist". `SyncInterface` and `Generate` have no
  `containerName`: their rows' rendered calls carry the fully qualified name. The duplicate-hierarchy scan has only a root type name,
  so two projects declaring the same full name stay Ambiguous there (accepted limit).
- Done when: `Build` 0 errors; `TypeNameLookupEngineTests` (`Tests.Engines.Basic`: `Hierarchy_TwoNamespaces_IsAmbiguous`,
  `Hierarchy_MissingType_IsNotFound`, `EveryTypeLookup_MissingType_IsNotFound` and `EveryTypeLookup_FoundEmpty_ReturnsEmpty` with
  one `TestCaseSource` row per changed `SymbolNavigationEngine` method, `CompilerHint_OneClash_KeepsOtherCandidates`),
  `TypeNameLookupToolTests.QueryRelationships_MissingType_StillBroadens` (`Tests.Services.Basic`), `CodeGenerationTypeLookupTests`
  (both outcomes for the clone scan and the decorator), the three flipped test classes and the existing compiler-error hint tests
  pass.
- Defaults: a found type with no results returns its empty result. A flipped test that asserted an empty list for a missing type now
  asserts `NotFound`; one that asserted an error string asserts the code.
- Effort: M

### Step 17 - QuerySymbolRelationships and GetTypeInfo take containerName
- Done: `10b22983`, fix `4dc0a899`
- Files: `RoslynSentinel.Tools.Basic/SymbolRelationshipTools.cs`, `RoslynSentinel.Tools.Basic/SymbolNavigationTools.cs`,
  `RoslynSentinel.Services.Basic/Navigation/SymbolRelationshipService.cs`, `RoslynSentinel.Services.Basic/Navigation/SymbolNavigationService.cs`,
  `RoslynSentinel.Tests.Services.Basic/TypeNameLookupToolTests.cs` (service: the parameter reaches the engine), and an engine row in
  `RoslynSentinel.Tests.Engines.Basic/TypeNameLookupEngineTests.cs` for the engine's `containerName` filter
- Depends on: 16
- Lane: implementer-senior
- Effect: behaviour-changing: an optional parameter on two non-lean tools (0 claude-lean characters).
- Change: `string? containerName = null` with `[Description(ToolParams.ContainerName)]` on both tools, forwarded to the engine. On
  `QuerySymbolRelationships` it applies to `implementorsOf` and `extensionsFor`; with another `searchKind` it is InvalidArgument naming
  those two. (The broaden-pass fix moved to Step 16.)
- Done when: `Build` 0 errors; `TypeNameLookupToolTests` (`ContainerName_SelectsNamespace`, `ContainerName_WrongKind_IsInvalidArgument`)
  and `TypeNameLookupEngineTests.EngineContainerName_FiltersByNamespace` pass; both golden sets regenerated and only the two tools'
  lines moved (Q45).
- Defaults: null behaves as today.
- Effort: S

### Step 18 - variable trace is strict (parent D19)
- Done: `09f63b53` (one commit with Step 19)
- Files: `SymbolNavigationEngine.cs`, `RoslynSentinel.Tools.Advanced/IntelligenceTools.cs`, `RoslynSentinel.Common/MissingTargetKinds.cs`,
  `RoslynSentinel.Tests.Engines.Basic/VariableTraceEngineTests.cs` (new; the Q5 rules against the engine),
  `RoslynSentinel.Tests.Battery.Advanced/BatteryThirtyFiveTests.cs` (existing trace tests updated to the new codes),
  `RoslynSentinel.Tests.Tools.Advanced/SymbolNavigationMissAdvancedTests.cs` (tool: `contextSnippet` reaches the engine; the
  `GetFileOutline` hint stays), `.../AmbiguousNameTargetToolTests.cs`
- Depends on: 9
- Lane: implementer-senior
- Effect: behaviour-changing: Q5; misses and ambiguities are typed errors with rows.
- Change: in `TraceVariableLifetimeAsync` (about `:2346`) collect declarators and parameters named `variableName` on the exact line,
  narrowed by the new optional `contextSnippet` (tool and engine); one traces; several throw `ToolAmbiguousMatchException` with rows;
  none throws `ToolNotFoundException` listing every line that declares the name as rows (`VariableLifetimeReport` has no carrier for
  rows, so the engine throws instead of returning `Error`/`ErrorCode`; the tool's `GetFileOutline` hint stays). Remove the 5-line
  widening and the `declarators[0]` picks. `MissingTargetKinds` has no
  variable kind: add `Variable` (one definition) and map it as the existing kinds are. Claude-lean delta 0 (`TraceVariableLifetime` is not a lean tool).
- Done when: `Build` 0 errors; `VariableTraceEngineTests` and the three edited test classes pass; both golden sets regenerated and
  only the `TraceVariableLifetime` line moved (Q45).
- Defaults: no support for foreach, pattern or `out var` variables (leave a `// TODO:` and an INBOX line).
- Effort: M

### Step 19 - snippet and row picks: symbol info, blast radius, rename preview, attribute rows, constructor view
- Done: `09f63b53`
- Files: `SnippetSymbolLocator.cs` (re-read first: `plan_parameter_rename` added members at about `:140`, `:178`),
  `SymbolNavigationEngine.cs`, `RoslynSentinel.Engines.Basic/ImpactAnalyzer.cs`, `RoslynSentinel.Engines.Basic/DiscoveryEngine.cs`
  (attribute rows only), `RoslynSentinel.Engines.Basic/SignatureEditEngine.cs`,
  `RoslynSentinel.Services.Basic/Navigation/SymbolNavigationService.cs`, `RoslynSentinel.Tests.Engines.Basic/SnippetPickTests.cs`
  (new; engine behaviours: snippet resolution, blast radius, attribute rows, constructor view),
  `RoslynSentinel.Tests.Services.Basic/InspectSymbolRowsTests.cs` (new; the service keeps NotFound rows)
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
  - `PreviewRenameImpactAsync` (`DiscoveryEngine.cs` about `:531`): not edited here (Q43; `plan_parameter_rename` Step 9 rewrote
    it, `65c501f5`). Check the method still refuses a snippet whose resolved name differs from the request;
    if a pick remains, the Step 20 baseline holds it and the step report says so.
  - Attribute usage rows (about `:687`): fill `DocCommentId`, namespace and project only when exactly one symbol matches the row's
    location; otherwise null.
  - `GetConstructorParametersAsync` (about `:487-501`): ignore static constructors; a `contextSnippet` inside a constructor
    declaration selects it; otherwise several instance constructors are Ambiguous with rows. Remove the INBOX line it closes.
- Done when: `Build` 0 errors; `SnippetPickTests` (`Tests.Engines.Basic`) and `InspectSymbolRowsTests` (`Tests.Services.Basic`) pass.
- Defaults: `public void Foo()` and a usage snippet with one identifier behave as today.
- Effort: M

### Step 20 - the ratchet catches symbol picks
- Done: `13904f54`
  (baseline `docs/known-symbol-picks.txt`: 262 picks; 209 of them reachable from a writing tool, listed in
  [finding_write_capable_symbol_picks_remaining](../../findings/closed/finding_write_capable_symbol_picks_remaining.md))
- Files: `RoslynSentinel.Tests.Engines.Basic/FirstMatchRatchetTests.cs`, `docs/known-symbol-picks.txt` (new),
  `docs/current/findings/closed/finding_write_capable_symbol_picks_remaining.md` (new)
- Depends on: 1-19 (Step 11 not required)
- Lane: implementer-senior
- Effect: text-neutral (test only)
- Change: add `SymbolPicks_AreOnlyInTheBaseline`, a syntax scan of every production project. `IsProductionProject` in
  `FirstMatchRatchetTests.cs` must admit `Server.*`, `AgentLoop`, `Utilities.*` and `CodeFixAnalyzer` (extend it; the existing
  rule's scope grows with it, and any new in-code baseline entries that causes are allowed with reasons). Baselines: the existing
  rule keeps its in-code `Baseline` dictionary (about `:148`, entries carry reasons); the new rule uses
  `docs/known-symbol-picks.txt` because it holds 150-200 entries without per-entry reasons. Merging the two is out of scope: leave
  `// TODO: one baseline mechanism for both ratchet rules` and an INBOX line. It counts per `file::member`: invocations named exactly `First`, `FirstOrDefault`, `Last`, `LastOrDefault`,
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

### Step 21 - final check, docs, close
- Done: 2026-12-11 (docs close-out; whole-solution build and every test project passed at `13904f54` with 0 failures; the one
  new non-CS0618 warning from this plan was fixed in `28d632a5`; no `NotImplementedException` stub under
  `RoslynSentinel.Common/Resolution`)
- Files: `docs/current/references/reference_selector_gap_options.md`, the finding, the parent plan, `docs/current/TODO.md`, the roadmap Phase 5
  entry for ready-call rendering
- Depends on: 1-20
- Lane: main session
- Effect: text-neutral
- Change: `.\scripts\Test-ClaudeLeanSurface.ps1`; the goldens were regenerated per step (Q45): run both golden tests and confirm
  they are green with no further regeneration; `Search(mode: text, query: "NotImplementedException", fileGlob:
  "RoslynSentinel.Common/Resolution/**")` finds no stub; update the selector-gap doc; record in roadmap Phase 5 that
  ready-call rendering exists for the shared lookups; finding Status; parent Progress and D6 check (Q8 and Q9 exceptions); full suite
  once.
- Done when: full suite 0 failed; `Build` 0 errors; plan IMPLEMENTED and closed.
- Defaults: a red golden here means a step missed its regeneration: regenerate, check that only this plan's tools moved, and name
  the step in the report; a diff on another tool is a RESCOPE.
- Effort: S

## Test table

Fixtures are in-process: `FW` = `FakeWorkspaceManager` with `TestSolutionBuilder`; `IMW` = `InMemoryWorkspace.Create`; `S` = parsed
source text; `TC` = a `ToolCallContext` set by the test with a tool name and arguments. Asserts use `ErrorCode`, structured rows
(`Symbol`, `Call`, `Selects`, `Selections`), DTO fields, `OtherData` items and the shared message constant, never literals. Pass
criterion: the assert holds; a row marked `*` fails before its step. Layer (rule: `reference_nunit5_test_conventions.md`, "Which
layer a test belongs to"): `engine` = against an engine or shared lookup (`Tests.Engines.*`, `Tests.Resolution`); `service` =
service mapping, notes and result records (`Tests.Services.Basic`; rows that name an existing `Tests.Tools.Basic` fixture
stay in it); `tool` = tool parameters and schema (`Tests.Tools.*`, goldens);
`server` = request pipeline, marshaller, renderer at the boundary (`Tests.Server`).

| Step | Layer | Test (class.method) | Behaviour | Fixture | Asserts |
| --- | --- | --- | --- | --- | --- |
| 1 | engine | existing usage-search tests | extraction | as is | unchanged, green |
| 2 | n/a | build plus stub search (`fileGlob: RoslynSentinel.Common/Resolution/**`) | skeleton | none | 0 errors, 3 stubs |
| 2 | server | `AgentIdentityCaptureArgumentsTests.Enter_SnapshotsArgumentsWithoutIdentityKeys` (`Tests.Server`) | argument capture | TC | `Arguments` keys; no identity key; snapshot independent |
| 3 | engine | `DeclarationLinesTests` (`Tests.Resolution`; attributed method, multi-line field, enum member) | identifier line | S | line numbers |
| 4 | engine | `TypeNameLookupTests` (`Tests.Resolution`; two namespaces; two projects; linked file; partial; arity pick*; dotted; global; container; missing project) | Q6, Q26 | FW | symbol, `Selection`, code, rows |
| 5 | engine | `CandidateSelectionBuilderTests` (`Tests.Resolution`; overload signature; full container chain; widened snippet; no selector) | Q16 | S | `Selections` |
| 6 | server | `CandidateCallRendererTests` (`Tests.Server`; container; signature; ReadFile without snippet; orienting call; arguments kept; no context; `counted` only when false; `TargetNameParameters` entries are real parameters) | Q37 | TC | `Call`, `Selects`, `Symbol`, `Location`, JSON keys |
| 6 | engine | updated hint-text classes, `BugFixTests` wording asserts (projects as listed in Step 6) | Q22 | as is | shared constant, rows |
| 7 | server | `SelectionNoteTests` (`Tests.Server`; note with calls; trace logged with tool name and call id; drop logs Warning) | Q28, Q29, Q30 | TC | `OtherData`, log records |
| 8 | engine | `SymbolNavigationEngineGapTests` (`Tests.Engines.Basic`; coverage result) | Q30 | FW | `InterfaceCoverageResult` type |
| 8 | service | `TypeInfoResultTests.Wire_KeepsHierarchyAndMembersKeys` (`Tests.Services.Basic`) | Q30 | FW, S | JSON keys, `members` is an array |
| 9 | engine | `UsageTargetSearchTests.FileScoped_SameNameUnrelatedTypes_IsAmbiguous`* (`Tests.Engines.Basic`; rows below with a leading `.` are this class unless they name another) | D10 | FW | `Ambiguous`, 2 rows with selections |
| 9 | engine | `.ByName_InterfaceAndImplementer_Callers_ResolvesFamilyRoot`* | Q40 B | FW | resolves; `Selection.Rule` = family, chosen = the interface member, others = the implementer |
| 9 | engine | `.ByName_VirtualAndOverride_References_ResolvesFamilyRoot` | Q40 B | FW | resolves; chosen = the virtual member |
| 9 | engine | `.ByName_TwoInterfacesSameMemberName_IsAmbiguous`* | Q40 B | FW | `Ambiguous` (two roots) |
| 9 | engine | `.ByName_TestProjectCandidate_ExcludedWhenIncludeTestsFalse`* | Q40 D | FW plus a temporary test csproj on disk (`FindReferencesAmbiguityToolTests` precedent; the detector reads disk) | resolves; trace has an `ExcludedCandidate` with rule `SelectionRules.IncludeTests` |
| 9 | engine | `.ByName_TestProjectCandidate_CountsWhenIncludeTestsTrue` | Q40 D | same | `Ambiguous` |
| 9 | engine | `.ByName_ContainerNamesImplementer_ReturnsOnlyItsOwnCallSites`* | Q41 | FW | only call sites bound to that member; interface-bound calls absent |
| 9 | engine | `.ByName_ContainerNarrowsFamily_SetsHiddenCount`* | Q41 | FW | `HiddenCount` and `HiddenMembers` on `UsageSearchHits`; 0 and empty when nothing dropped |
| 9 | service | `UsageSearchNoteTests.ContainerNarrowsFamily_NotesHiddenCount`* (`Tests.Services.Basic`) | Q41 note | FW | `otherData` note with the dropped count and member names; no note when nothing dropped |
| 9 | service | `UsageSearchNoteTests.FamilyRoot_SearchResultCarriesSelection`* | `ISelectionResult` | FW | `CallersSearchResult.Selection` and `ReferencesSearchResult.Selection` set, rendered note present |
| 9 | engine | `.ByName_InterfaceAndImplementer_Implementations_Resolves` | eligibility | FW | the interface member's implementations |
| 9 | engine | `.ByName_DottedContainer_ExactChain`* | D9 | FW | member; wrong namespace NotFound with rows |
| 9 | engine | `.ByName_SnippetMatchingTwoDocuments_IsAmbiguous`* | snippet | FW | `Ambiguous` |
| 9 | engine | `.ByName_LinkedFile_CountsOnce` | de-dup | FW | resolves |
| 9 | engine | `.FileScoped_TypeWithOwnConstructor_ResolvesTypeWithSelection`* | Q2, Q28 | FW | type, `Selection` |
| 9 | engine | `.FileScoped_ExplicitImplementation_SnippetSelectsIt`* | explicit impl | FW | that member's references |
| 9 | engine | `.UnresolvedTarget_IsNotFoundNotEmpty`, `.Implementations_ZeroResults_ReturnsTarget`* | Q24, Q26 | FW | `NotFound`; `UsageSearchHits.Target.Symbol` set with empty `Items` |
| 9 | service | `UsageSearchNoteTests.Implementations_ZeroResults_NamesTarget`* | Q24 note | FW | doc-comment id note |
| 9 | engine | `ResolverConformanceTests` via `UsageTargetAsync` (`Tests.Resolution`) | corpus | FW | corpus outcomes |
| 10 | engine | `UsageSelectorEngineTests.Callers_SignatureInQuery_SelectsOverload`* (`Tests.Engines.Basic`) | signature | FW | only that overload's call sites |
| 10 | engine | `UsageSelectorEngineTests.Implementations_SignatureInQuery_SelectsOverload`* | signature | FW | only that overload's implementations |
| 10 | engine | `UsageSelectorEngineTests.Callers_SignatureMiss_ListsRows`* | miss | FW | `NotFound`, rows |
| 10 | engine | `UsageSelectorEngineTests.Callers_SymbolKindPicksTypeOverMember`*, `.Callers_SymbolKindMethod_SelectsConstructor`* | symbolKind | FW | type; construction sites |
| 10 | service | `SearchUsageSelectorTests.FindReferences_SignatureInSymbolName`* (`Tests.Services.Basic`) | signature split | FW | only that overload's references |
| 10 | service | `SearchUsageSelectorTests.Search_SymbolKind_ReachesUsageSearch`* (`Tests.Tools.Basic`) | kind dispatch | FW | kind-filtered result; no "symbolKind is ignored" note |
| 11 | tool | `Tests.Tools.Basic`, `FaultScenariosTests`, `ClaudeLeanSchemaBudgetTests`, goldens | rename | as is | green |
| 12 | service | `MemberTargetToolTests.Remove_EventField_PrecheckResolves`* (`Tests.Tools.Basic`; the precheck is in the service) | precheck | IMW | not an error, member gone |
| 12 | service | `MemberTargetToolTests.Remove_OneOfTwoVariables_SiblingUsed_IsRefused` | precheck | IMW | `InvalidArgument`, file unchanged |
| 13 | engine | `MemberReadScenarioTests` (`Tests.Engines.Basic`; Step 13 scenario rows 1-8 with `preferredTarget` null* and `class`) | Q31 | FW | `Ambiguous` with row count, or source plus `Selection.Rule` |
| 13 | service | `MemberReadDefaultTests` (`Tests.Services.Basic`; `class` setting maps null to `class`*; explicit `preferredTarget` wins; note rendered on `ReadFile` and `Member(view)`) | Q34 | FW | engine argument; `OtherData` note |
| 13 | engine | `MemberRefactoringTests.View_InterfaceAndClassMember_IsAmbiguous`*, `.View_TwoLocalFunctionsSameName_IsAmbiguous` (`Tests.Engines.Basic`) | strict view | FW | `Ambiguous` |
| 14 | service | `GetMethodSourceTests.WrongCase_IsNotFoundWithRow`*, `.InterfaceAndImplementation_IsAmbiguous`*, `.NameMiss_HasRowsNoPlaceholders`* (`Tests.Tools.Basic`; the logic is in `WorkspaceReadNavigationService`) | Q3, defects | FW | code, rows |
| 15 | engine | `BugFixTests.CallGraph_InterfacePair_IsAmbiguous`*, `.CallGraph_TwoCandidateCallee_IsOmitted`* (`Tests.Engines.Advanced`) | Q15 | FW | `Ambiguous`; no child node |
| 16 | engine | `TypeNameLookupEngineTests.Hierarchy_TwoNamespaces_IsAmbiguous`*, `.Hierarchy_MissingType_IsNotFound`* (`Tests.Engines.Basic`) | Q26 | FW | codes, rows |
| 16 | engine | `TypeNameLookupEngineTests.EveryTypeLookup_MissingType_IsNotFound`*, `.EveryTypeLookup_FoundEmpty_ReturnsEmpty` (one row per changed engine method) | Q26 both outcomes | FW | `NotFound`; empty `Items`, no error |
| 16 | engine | `CodeGenerationTypeLookupTests.Decorator_TwoSameNamedInterfaces_IsAmbiguous`*, `.Decorator_MissingType_IsNotFound`*, `.CloneHierarchy_MissingType_IsNotFound`*, `.CloneHierarchy_FoundNoDuplicates_ReturnsEmptyGroups` (`Tests.Engines.Advanced`) | picks, Q26 | FW | `ToolAmbiguousMatchException` with 2 rows; `NotFound`; empty `Groups` |
| 16 | engine | `TypeNameLookupEngineTests.CompilerHint_OneClash_KeepsOtherCandidates`* (helper in `Engines.Basic`) | helper | FW | hint rows |
| 16 | service | `TypeNameLookupToolTests.QueryRelationships_MissingType_StillBroadens` (`Tests.Services.Basic`) | broaden pass | FW | broadened result, no error |
| 16 | engine | flipped: `SymbolNavigationEngineGapTests`, `NewFeaturesTests.CloneInHierarchy_ReturnsEmpty_WhenTypeNotFound` | Q26 | as is | `NotFound` code |
| 16 | tool | flipped: `BatteryThirtyFiveTests.GetTypeHierarchy_NotFound_ReturnsError` (`Tests.Battery.Advanced`) | Q26 | as is | `NotFound` code |
| 17 | engine | `TypeNameLookupEngineTests.EngineContainerName_FiltersByNamespace`* | containerName | FW | the namespace's type |
| 17 | tool | `TypeNameLookupToolTests.ContainerName_SelectsNamespace`*, `.ContainerName_WrongKind_IsInvalidArgument`* | parameter reaches engine; kind check | FW | result; code |
| 18 | engine | `VariableTraceEngineTests` (`Tests.Engines.Basic`; off line*, two on one line*, parameter plus local*, snippet selects*) | Q5 | FW | code, rows |
| 18 | tool | `SymbolNavigationMissAdvancedTests` (`Tests.Tools.Advanced`; `contextSnippet` reaches the engine*) and updated `BatteryThirtyFiveTests.Trace_*` | Q5 wiring | FW | code |
| 19 | engine | `SnippetPickTests` (`Tests.Engines.Basic`; two names in a return*; `return;` blast radius*; attribute row with overloads*; two constructors*; snippet in constructor*) | Q4, defects | S, FW | code, rows or null fields |
| 19 | service | `InspectSymbolRowsTests.NotFound_KeepsStructuredRows`* (`Tests.Services.Basic`) | service keeps rows | FW | `StructuredDetail` rows present |
| 20 | engine | `FirstMatchRatchetTests.SymbolPicks_AreOnlyInTheBaseline` and matcher unit tests (`Tests.Engines.Basic`) | Q8 | S | baseline |

## Tool probes

- Step 1 moves code with `Member` and `CreateFile`; Step 3 uses `CreateFile` plus `Member` forwarders; no semantic move route.
- Step 11: no current tool renames a parameter (probed 2026-12-10 on `96af5ee4`: `Search(mode: symbol)` returns no parameter;
  `ChangeSignature` "Cannot change an existing parameter's type or name"; `ParameterEdit` has no rename action). `InspectSymbol` with a
  snippet at a parameter use resolves the parameter and its blast radius lists named arguments (3 sites, 2 projects). The step waits
  for `plan_parameter_rename`'s `RenameSymbol` route (its Step 5) and is re-probed with it before Step 11 runs (Step 11, Depends on).
- Step 11 re-probe (2026-12-10, live server restarted after `9d90732d`, plan_parameter_rename Steps 1-7 committed):
  `RenameSymbol(filePath: "RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs", contextSnippet: "containingType",
  symbolName: "containingType", newName: "containerName", dryRun: true)` -> `Ambiguous` (21 matches in the file, rows with
  `lineBefore`/`lineAfter`); with `contextSnippet: "[ExternalInputRequired(DataTag.ContainingType)] string? containingType = null,"`
  -> success, `filesChanged: 1`, `residualMentions.total: 412` (code 210, comment 27, string 48, pathLike 9, nonSource 118). The
  residual scan is solution-wide by name for method parameters (intended: plan_parameter_rename D5), so it also lists every
  unrelated engine/service parameter named `containingType`; dispatch E works from Step 11's explicit string list, cross-checked
  against the residual `string` bucket (`details.string`) filtered to Step 11's files. The snippet must be the full declaration line.
- Step 21 reuses plan 3's golden route (`RunTest(environment: ...)`, run 2026-12-10, `f6670a40`).

## Out of scope

Parent D3 and D32; control and data flow; the selector eval (D27); `RequireSinglePreferringInterfacePair` callers other than the call
graph; Basic write-side picks (plan 5); Advanced and Experimental write picks (Q9); `lineBefore` removal (Q25); the trace and
ready-call rendering for lookups outside this plan (roadmap Phase 5); a wire trace-detail knob (Q29, deferred); the
`<context> failed:` error prefix (Q42, INBOX); `PreviewRenameImpactAsync` (Q43, `plan_parameter_rename`); converting
`GetMemberSourceAsync`'s tuple (Step 13 TODO); merging the two ratchet baselines (Step 20 TODO).

## Risks and open decisions

Open at close, for plan 5:

- **Plan 5 should first classify the whole Basic table** of
  [finding_write_capable_symbol_picks_remaining](../../findings/closed/finding_write_capable_symbol_picks_remaining.md) (89 members,
  123 picks) in one read-only pass, because "Plan 5 inputs" names only the write sites known before the ratchet could list
  them. Recommendation: yes.

Open after Steps 16-19 (owner away):

- **`new System.Text.StringBuilder()` as a snippet is now Ambiguous**, because namespace parts count as identifiers (Q4 read
  literally). Recommendation: do not count namespaces. Needs the owner's call before a change.
- To confirm (recommendation: keep): a `containerName` miss does not broaden to other search kinds; a missing-type decorator
  refusal lost its `Search` retry call; the variable-trace retry also sets `lineNumber`.

Open after Steps 13-15 (owner away; built behaviour is the recommendation, to confirm):

- **Explicit `preferredTarget: constructor`** on a type plus a same-named property, with no constructor, is now Ambiguous
  (it returned the property). It matches writes.
- **With `preferredTarget` omitted, a `contextSnippet` inside a constructor selects that constructor**, so retry rows work.

Open after Steps 9-12 (owner away; the implemented behaviour is the recommendation in each, to confirm):

- **A family whose root is outside source** (`ToString`, `Dispose`) stays Ambiguous, so unrelated classes are not merged.
- **The implementations half of a references search applies the family rule too**; Q40 names only references and callers.
  Without it a virtual/override pair fails the whole search.
- Step 12 was kept although the event-field precheck already worked after Step 9: it also checks sibling variables.

Open after Steps 5-8 (owner away 2026-12-10; nothing below blocks a step):

- **Rows still carry `filePath` and `line` on the wire** (Q37's field list omits them; `location` repeats both).
  Recommendation: remove them.
- **Retry calls repeat large arguments** such as `newMemberSource` on up to 10 rows. Recommendation: a named placeholder for
  long values, which relaxes Q16's exact-call rule.


- **Q3 and Q6-Q13, Q15 were taken as recommended while the owner was away;** the owner reviewed the list on 2026-12-10 and
  reopened only Q1 and Q14 (settled by Q40). Changing Q3 changes Step 14; changing Q7 changes Steps 1 and 9-12.
- **Step 11 depends on a just-landed tool route.** `RenameSymbol`'s snippet route landed at `9d90732d` and passed one dry run;
  its residual scan is solution-wide and noisy (412 mentions for one parameter), so dispatch E uses Step 11's explicit list. The
  temporary `containingType` mapping (`ContainerParameterFor`) covers calls and note text until Step 11 lands.
- **Concurrent edits:** `plan_parameter_rename_phase2` (DRAFT; `plan_parameter_rename` is IMPLEMENTED) and
  `plan_unknown_parameter_rejection_reduction` edit shared files while this plan runs (Execution rules, Overlap). Mitigation: re-read before each listed step; shared files held uncommitted by another session
  wait.
- **Q1 still raises the Ambiguous rate on the tool that already has the most,** for unrelated same-named symbols only; families
  and test-project fakes no longer count (Q40). Q16/Q37 make the extra call exact.
- **Q41 narrows a named container's hits** where today it returned the whole family; a caller naming the interface to get every
  caller now gets fewer hits. Mitigation: the hidden-count note names the members and the retry (omit `containerName`).
- **Step 6 is large** (rendering, wire fields and about 15 test classes). Mitigation: Step 5 lands the values first, text-neutral;
  Step 6 has one renderer and one message constant.
- **Rendering depends on the original arguments** stored on `ToolCallContext`; with no context (engine tests, other hosts) rows stay
  unrendered. Tests cover both.
- **Step 1 is a large hand move** in a 3838-line class. Mitigation: text-neutral, full engine tests before Step 9.
- Unprobed: constructor symbol naming (Step 10) and explicit-implementation naming (Step 9) rest on Roslyn's symbol names; their
  tests settle them. (`DecoratorResult` is not `IOtherDataResult`; Step 16 extends it.)
- Possible write defect found by a review, not part of this plan: `Member(remove)` of one variable in `int a, b;` removes the whole
  declaration (INBOX).
- Ratchet noise was sampled, not measured; Step 20 has a stop at 300.
