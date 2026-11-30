# Plan: build the RetargetForwarderCallers tool (receiver-only caller migration onto the engine a forwarder delegates to)

**Status:** IMPLEMENTED 2026-11-29. Steps 1-21: d28557ec, 56037aa4, 903b580b, b1c4e9d7, 8a35d4dd, 320a1c3b, 86f095d9, c09ab996, 7f6ebcdd, 30f5832a, 87072b10, 0f846e9d, 340d9691, fe273ac4, 96c0d815, 5c868815, 0d01cd0c, 033daa29; live dry runs on the repo matched the census.

## Problem

`plan_split_member_refactoring_engine` leaves the old `MemberRefactoringEngine` as temporary `[Obsolete]`
forwarders and removes them last (its Step 18). Every caller of every forwarder must move to the new engine in
between, and no tool does a receiver-only retarget (re-measured 2026-11-29 at HEAD 06fc275f: 0 production sites, 341 test
call sites on `MemberRefactoringEngine` in 33 files, plus 54 on `BasicRefactoringEngine.ChangeSignatureAsync`; the proposal's
259/38/221 are stale). Owner decided to build the tool (that plan's Q10); its Steps 16, 18 and 19 wait for it.

Source: [proposal_retarget_forwarder_callers_tool](../../proposals/closed/proposal_retarget_forwarder_callers_tool.md).

Intake (owner-confirmed 2026-11-29):
- Goal: one tool call retargets every resolvable caller site; the receiver expression is the only thing edited.
- Non-goals as settled (see Decision): left manual are helper-, tuple- and local-held fixtures, the 11 `CreateEngine(...)` receivers,
  reflective constructor callers, the `RefactoringStructuralImpl` constructor swap. (The proposal's non-goals `introduce` and
  same-call forwarder deletion are now in scope: D2, D5.)
- "It worked": dryRun then apply retargets all resolvable sites; every unresolved site is listed with a typed reason;
  no binding to a wrong same-typed instance; `Build` green; `MoveMember` unchanged after the lookup extraction; tests
  cover the proposal's "What verified has to mean" hazards.

## Decision
- 2026-11-29 Q8 = D8 "row B": build the tool as core receiver retarget plus `introduce` for field-held fixtures (reopens
  split-plan Q10, which stays: build). Owner chose it over row C (don't build, ~15 manual slices) and row A (core only).
  Evidence: Q13 census (15 field-held files, 227 sites; 0 of 341 sites have a new-engine receiver in scope).
- 2026-11-29 Q2 = D2 "introduce in v1, field-held holders only": settled by Q8 = row B. Helper-, tuple- and local-held
  holders (17 files, 114 sites) are refused and listed; their retype stays manual.
- 2026-11-29 Q9 = D9 "both old classes in scope": the tool also handles `BasicRefactoringEngine` forwarders (54
  `ChangeSignatureAsync` test sites in 14 files, onto `SignatureEditEngine`); chosen so the manual ChangeSignature slices
  in split-plan Step 16 vanish. Evidence: Q15.
- 2026-11-29 Q1 = D1 "detect by body or [Obsolete], target from body": a member is a forwarder if its body is a same-name
  delegation to a field/`this.` field/type, or it carries `[Obsolete]`; the target is always parsed from the body, the
  attribute is only a selector; a member matching neither is refused unless named in `memberNames`; overloads resolve per
  overload (a bare name covers all overloads, the signature form `Save(int)` narrows). Evidence: four forwarder forms in the
  tree, two `[Obsolete]` texts.
- 2026-11-29 Q16 = D16 (SUPERSEDED by D19) "caller-supplied initializer template": single `introduceInitializer`; found unworkable by the
  readiness gate (one template cannot fit factories with different argument lists).
- 2026-11-29 Q19 = D19 "per-type initializer map": parameter `introduceInitializers` is a dictionary from new engine type name to a template;
  a template may use positional placeholders for the top-level arguments of the old field's initializer (`{arg1}`, `{arg2}`, ...) and `{oldArgs}` for all
  of them. A holder that needs a type with no entry is refused (`MissingInitializerTemplate`, the missing type named in `RelatedNames`). Supplying the
  map turns introduce on (no separate flag). Evidence: `TestEngines.cs` factories differ in arguments (`MemberRefactoringEngine(manager, symbolNav, validation)` `:106`,
  `SignatureEditEngine(manager)` `:118`, `MemberEditEngine(manager)` `:124`, `MemberMoveEngine(manager, validation)` `:130`). Owner chose it over a per-call
  filter and over dropping introduce. Reopens Q16; downstream: Steps 4, 9, 12, 15, 17 and tests T14-T17.
- 2026-11-29 Q17 = D17 "remove old field when unused": after retarget the tool deletes the old field and its initializer
  when it has zero remaining uses in the holder (the field's own declaration, initializer and assignment do not count as uses). Why: split-plan Step 18
  deletes the old class; 15 field-held files would otherwise break.
- 2026-11-29 Q5 = D5 "opt-in removeForwarders": parameter `removeForwarders` (default false); deletes each forwarder that has
  zero remaining semantic references of any kind (calls, cref, nameof, method group) after the retarget, in the same apply and
  compile gate; a forwarder with an unresolved site is kept and listed. Why: one reference search for check and delete; shrinks split-plan
  Step 18; applies to both old classes. Owner chose it over "never delete". Implementation refinement accepted by the owner 2026-11-29: not
  `MemberEditEngine.RemoveMemberAsync` (it refuses a member with references in the committed solution, `MemberEditEngine.cs:714-847`); a second
  pass on a forked solution counts references after the retarget and removes with `RoslynFormattingHelper.RemoveNodePreservingTriviaAsync`.
- 2026-11-29 Q18 = D18 "kept forwarder gains [Obsolete]": a forwarder that stays and lacks `[Obsolete]` gets `[Obsolete("Use X.Y")]` added, so the
  compiler flags stragglers where warnings are visible. Refused call sites get no marker and no `// TODO` (the kept forwarder's `Search(mode: callers)`
  reproduces the worklist). Why: INBOX line 99 (test projects hide CS0618); owner chose (1) only, over a TODO comment at each refused site.
- 2026-11-29 Q7 = D7 "apply resolved, report rest": partial application; unresolved sites listed with typed reasons; `dryRun` first; the
  deviation from `ChangeSymbolType`'s all-or-nothing is stated in the tool description. Why: forwarders stay until Step 18, so unresolved sites still compile.
- 2026-11-29 Q3 = D3 "new method on CoreRefactoringTools": `[McpServerTool] RetargetForwarderCallers` in `CoreRefactoringTools`/`CoreRefactoringImpl`
  (`Tools.Basic`), engine in `Engines.Basic`; no new `ToolClassRegistry` row.
- 2026-11-29 Q4 = D4 "moveExtract, on demand": `ToolsetCatalog.ToolsBySet` `moveExtract` entry, not in `ClaudeLeanToolNames`.
- 2026-11-29 Q6 = D6 "ambiguous: leave and report": site untouched, candidates listed, resolved via `callSiteFixups` (the `MoveMember` contract).
- Implementer defaults (no owner question): Q11 correct the proposal's stale anchors and counts (Step 21); Q12 regenerate goldens and docs in Step 17;
  Q14 placement and schema-budget tests checked in Steps 17-18; the `Use X.Y` message is built once by reusing `MemberExtractionEngine.AddObsolete`;
  no `[ResultRecords]` (the default sequence pages `Retargeted`, the first list); the introduced field is named `"_" + lowerFirst(typeName)` with a numeric suffix on
  collision. Gate-round-2 defaults, each reversible, reported to the owner: (a) D1 wording "refused unless named" is read as: members that match neither form are ignored
  (not listed); a member named in `memberNames` that is not a delegating forwarder, and an `[Obsolete]` member whose body does not delegate, go in `RefusedMembers`;
  (b) bare names in `memberNames` select all overloads with new selection code (`MemberSelection.SelectMembers` throws on an ambiguous bare name, so it is not reused);
  (c) `callSiteFixups` fill only sites the lookup left unresolved (`NoCandidateIntroducible`, `Ambiguous`), the MoveMember contract (`PreviewInstanceMoveCallSitesTests.cs:1161`
  `MoveMemberAsync_WildcardFixup_DoesNotOverwriteValidReceiverOnSameLineAsync`), not first; (d) doc-comment `cref` references are never retargeted: they count as remaining
  references, the forwarder is kept and the site is listed `DocCommentReference`; (e) a site refused by both the retargeter and the introducer keeps the introducer's reason
  (`HolderNotSupported` or `MissingInitializerTemplate`) over `NoCandidateIntroducible`; (f) the introduced field copies the old field's modifiers (`readonly` only when it
  has a declaration initializer, else CS0191 on the `Setup` assignment), its declared type text and the static qualifier are `ITypeSymbol.ToMinimalDisplayString(semanticModel, position)` at the edit position (so a namespace the file does not import is written qualified, not rejected by the
  compile gate), and `initializerTemplates` is keyed by the simple type name (`INamedTypeSymbol.Name`);
  (g) `{argN}` needs an invocation or object-creation initializer or `Setup` assignment, any other shape is refused `HolderNotSupported`.

- 2026-11-29 Readiness (plan-design): independent review clean at 784324e9 (four sonnet review rounds; round 4 returned no blocking findings).

## Current design (after gate round 1, 2026-11-29)
- Built: `RetargetForwarderCallers` rewrites only the receiver at each caller of a named old class's forwarders; target engine found per forwarder from
  its body; `introduceInitializers` adds sibling fields for field-held fixtures; `removeForwarders` deletes unreferenced forwarders; unresolved sites
  listed with typed reasons; runs on `MemberRefactoringEngine` and `BasicRefactoringEngine`.
- Left out: helper-, tuple- and local-held holders (17 files, 114 sites), the 11 `CreateEngine(workspace).X` sites, reflective constructor callers.
- Exceptions: none.
- Open owner questions: none.

## Test table (phase 6, updated for D19)
All in-process: `InMemoryWorkspace` plus `TestEngines.*` factories (new factory for the new engine); no out-of-process work. Asserts are on the result DTO's typed
fields (reason/kind enums, counts) and on the resulting source text of the edited document (the artefact under test, not wire text). Test projects: engine
tests in `RoslynSentinel.Tests.Basic`; tool-boundary tests in `RoslynSentinel.Tests.Tools.Basic` (`TestPlacementRatchetTests`: `*Tools`/`*Impl` tests go there).

| Id | Class.Method | Fixture | Asserts / pass criterion |
| --- | --- | --- | --- |
| T1 | `ForwarderRetargetSiteTests.InstanceForwarder_ReceiverRetargeted_ArgsAndNameUnchanged` | one field of the new type in scope | `Retargeted.Count == 1`; new text differs only in the receiver span |
| T2 | `ForwarderRetargetSiteTests.StaticForwarder_QualifierReplaced` | `Old.M(x)` call | text now `Target.M(x)`; the `BuildReferenceEdit` path |
| T5 | `ForwarderRetargetSiteTests.TwoInstancesOfNewType_Ambiguous_SiteUntouched_CandidatesListed` | two fields of the new type | `Reason == Ambiguous`, both names in `RelatedNames`, document text unchanged |
| T6 | `ForwarderRetargetSiteTests.NoCandidate_NoTemplates_SiteReportedAndUntouched` | no receiver of the new type | `Reason == NoCandidateIntroducible`, no change |
| T7 | `ForwarderRetargetSiteTests.CallSiteFixups_PrecedenceExactThenFileThenGlobal` and `.Fixup_DoesNotOverwriteResolvedSite` and `.FixupValueNew_Refused` | three fixups for one site; a wildcard over a resolvable site; the value `"new"` | exact beats per-file beats global (keys built with `workspace.PathOf`); the resolvable site keeps the lookup's receiver; `"new"` yields `NonSimpleReceiver` |
| T8 | `ForwarderRetargetSiteTests.RefusedShape_YieldsReasonAndNoEdit` ([TestCase] per shape) | non-simple receiver, method group, nameof, conditional access, doc-comment cref, site in old class | each yields its `RetargetRefusalReason` (`DocCommentReference` for the cref), no edit |
| T9 | `ForwarderRetargetSiteTests.PartialApplication_ResolvedApplied_UnresolvedListed` | one resolvable and one refused site | `Retargeted.Count == 1`, `Unresolved.Count == 1` |
| T3 | `ForwarderDetectionTests.ThisPrefixedForwarder_TargetParsedFromBody` | `this._f.M(...)` forwarder | target type equals the field type |
| T4 | `ForwarderDetectionTests.TypeQualifiedStaticForwarder_TargetParsedFromBody` | `global::Ns.Type.M(...)` | target type equals the qualified type |
| T10 | `ForwarderDetectionTests.DetectionRules` (several methods) | body-only, `[Obsolete]`-only (one with `DiagnosticId = "RSDEPRECATED"` and one with a plain message), overloads, async delegation, generic `M<T>` | body-only detected; non-delegating `[Obsolete]` member appears in `ForwarderRetargetResult.RefusedMembers`; members matching neither form are not listed; a named non-forwarder is in `RefusedMembers`; bare name covers all overloads, `Save(int)` narrows; overloads resolve per overload; an async delegation is not a forwarder; a generic forwarder is detected |
| T11 | `ReceiverCandidateLookupTests.CrossCompilationSiblingField_IsReturnedAsCandidate` | `TestSolutionBuilder.CreateTwoProjectSolution` | candidate list contains the sibling field name |
| T12 | `ReceiverCandidateLookupTests.NestedClassOuterInstanceField_IsNotAnUnqualifiedCandidate` | nested class | candidate list excludes the outer instance field (CS0120 filter) |
| T13 | existing `PreviewInstanceMoveCallSitesTests` (30 methods) and all `MoveMember*`/`PreviewInstanceMove*` classes | existing | same pass counts as Step 1 |
| T14 | `ForwarderIntroduceTests.FieldHeld_TwoTypesIntroduced_OldFieldRemovedWhenUnused` | field-held fixture needing `MemberMoveEngine` and `MemberEditEngine` | two `IntroducedField`, `RemovedHolderFields.Count == 1`, assignments sit beside the old one |
| T15 | `ForwarderIntroduceTests.InlineDeclarationInitializer_IntroducedBesideOldField` | old field with a declaration initializer | new field has the templated initializer |
| T16 | `ForwarderIntroduceTests.OldFieldKept_WhenARefusedSiteStillUsesIt` | one refused site left | `RemovedHolderFields` empty; old field still in the text |
| T17 | `ForwarderIntroduceTests.MissingTemplateEntry_RefusedWithTypeNamed` and `.PlaceholderOutOfRange_ThrowsInvalidArgument` | map lacks a needed type; `{arg9}` | `Reason == MissingInitializerTemplate` with the type in `RelatedNames`; `ToolInvalidArgumentException` (awaited `Assert.ThrowsAsync`) |
| T17b | `ForwarderIntroduceTests.NonFieldOrMultiAssignedHolder_RefusedHolderNotSupported` ([TestCase]: local variable, old field assigned twice, non-invocation initializer) | local `var engine = Factory(...)`; field assigned in two places; initializer `null!` with no `Setup` assignment | `Reason == HolderNotSupported` (not `NoCandidateIntroducible`: the introducer's reason wins), no field planned |
| T17c | `ForwarderIntroduceTests.IntroducedFieldModifiers_MirrorOldField` | old field assigned in `Setup` (not readonly); old field with a declaration initializer (readonly) | the new field is not `readonly` in the first case and `readonly` in the second; the result compiles |
| T18 | `ForwarderCleanupTests.RemoveForwarders_ZeroReferencesRemoved_OthersKept` | forwarders with zero refs, an unresolved caller, a cref, a nameof, a method group; per overload | `ForwarderDispositionKind` and `RemainingReferences` per forwarder |
| T19 | `ForwarderCleanupTests.KeptForwarderWithoutObsolete_GainsObsolete` | kept forwarder lacking `[Obsolete]`; one that has it | `ObsoleteAdded` true / false; text carries the attribute once |
| T20 | `ForwarderRetargetEngineTests.BasicRefactoringEngineShape_FieldHeldCallers_RetargetedToSignatureEditEngine` | `this._signatureEditEngine.ChangeSignatureAsync` forwarder, field-held caller class, map entry for `SignatureEditEngine` | callers retargeted, old field removed (D9) |
| T21 | `ForwarderRetargetEngineTests.Retarget_ReturnsChangedTexts_WritesNothing` | any retarget | `Changes` holds each changed file's text; the workspace text is unchanged |
| T22 | `RetargetForwarderCallersToolTests.UnknownClass_ReturnsNotFound` / `ClassWithoutForwarders_ReturnsTargetIneligible` | `TestTools.CoreRefactoringTools(workspace.Manager)` | `ToolErrorCode.NotFound` / `ToolErrorCode.TargetIneligible` |
| T23 | `RetargetForwarderCallersToolTests.DryRun_WritesNothing_ReturnsDiff` and `.Apply_WritesRetargetedFile` | in-memory workspace | `Applied` fields; dryRun leaves the file text unchanged; returnDiff returns a diff |
| T24 | `ClaudeLeanModeTests.RetargetForwarderCallers_IsOnDemandOnlyInClaudeLean` (pattern: `ChangeNamespace_IsRegisteredInModeMap_AndOnDemandOnlyInClaudeLean`) | existing test class | tool in the `moveExtract` set, absent from `ClaudeLeanToolNames` (D4) |
| T25 | `RetargetForwarderCallersToolTests.GateFailure_WritesNothing` (pattern: `ExtractClassWithForwardersToolTests.Tool_GateFailure_WritesNothing`) | template that yields invalid code | error result, file text unchanged |
| T26 | existing `ErrorPolicyIntentTableTests.EveryDeclaredTool_HasATableEntry`, tool-surface golden tests, `ArchitectureDocFreshnessTests`, `ClaudeLeanModeTests.Claude_Mode_StillExposesItsPreExistingToolSet` (baseline entry added), `ClaudeLeanSchemaBudgetTests`, `McpToolsetControlTests` | existing | green after Step 17 regeneration |

Decision coverage: D1 T3, T4, T10; D2 T14, T16, T17b, T17c; D3 T22; D4 T24; D5 T18; D6 T5, T7; D7 T9; D8 (the build decision) T22, T23; D9 T20; D17 T14, T16; D18 T19 (kept forwarder gains `[Obsolete]`) and T8
(a refused site is left unedited, no marker added); D19 T14, T15, T17. The `[Obsolete]` selector with a `DiagnosticId` is covered inside T10.
- Live check (a plan step, not a test): Step 20.
- Baseline: HEAD 06fc275f, 0 test failures (CLAUDE.md), `docs/known-build-warnings.*.txt`; Step 1 records pass counts before the extraction.
- Accepted residual risk: reflective or string-name callers and projects outside the loaded solution are not seen by the tool or the compile gate (same as the
  manual route); stated in the tool description.

## Execution rules
- Layering: everything below `Tools.Basic` is `RoslynSentinel.Engines.Basic` with no MCP types. Tools stay thin.
- Implementers run `Build` only; the dispatcher runs the named tests, one `Build`/`RunTest` at a time. In a pair, builds serialise on the file lock and the dispatcher
  sequences the test runs (skill `dispatch-implementer`, "Pipeline").
- Every commit carries `Plan: plan_retarget_forwarder_callers_tool`; the last one `Closes:`. Commit per slice at a compile-green point; Steps 17 and 18 commit
  together (the `ClaudeAdvancedBaseline` entry is added by the dispatcher in Step 17, the D4 test follows in Step 18).
- New types carry the `NEW-DTO:` block in the creating call's `reason` (skill `dto-conventions`); services and static helpers carry `DTO-EXEMPT:`. Reused as is:
  `RewrittenCallSite(string FilePath, int Line, string OldText, string NewText)`, `AppliedChangeSummary`, `DocumentChangeSet`. Not reused: `SkippedCallSite` (free-text
  `Reason`, item 6), `PreviewCallSite` (status enum has no refusal shapes).
- The tool is not visible to agents until Step 17 is committed, the server restarted (`McpServerStatus` `lastLaunch.servedSha`) and a fresh agent session started;
  enable `moveExtract` with `McpToolsetControl` there.
- Engines return payloads and never write. Edits are applied by the tool layer through the private `CoreRefactoringImpl.ValidateAndApplyAsync`
  (`CoreRefactoringImpl.cs:46`, `Dictionary<FilePathWrapper,string> changes`; gives `dryRun`, `returnDiff` and the compile gate).

## Engine algorithm (contract for Steps 3-11)
`ForwarderRetargetEngine.RetargetAsync` on an immutable `Solution` (original `S0`):
1. Read: `ForwarderShapeReader.Read` on the old class (D1). Introduce (only when `introduceInitializers` is set): `FixtureFieldIntroducer.PlanAsync` returns
   `IntroductionPlan`s, their text edits and the holders it refused. Retarget: `ForwarderSiteRetargeter.RetargetAsync` takes the plans and returns one
   `SiteEdit` per resolvable site plus the unresolved sites. Per site outside the old class, in this order: the unique in-scope receiver from
   `ReceiverCandidateLookup` (several candidates: `Ambiguous`, which a `callSiteFixups` entry may resolve); else a planned introduced field; else a `callSiteFixups`
   entry (fixups never overwrite a lookup-resolved site, the MoveMember contract; the introducer skips sites a fixup matches, so no field is planned for them);
   else a typed refusal. Only the receiver span (instance forwarder) or the qualifier
   (`MoveMemberTextEdits.BuildReferenceEdit`, static forwarder) is edited.
2. Merge per document: introducer edits and `SiteEdit`s are `TextChange`s on the original text; a `SiteEdit` whose span overlaps another edit is dropped
   and reported `OverlappingEdit` (its `Retargeted` row is removed). Fork `S1` with `Solution.WithDocumentText`.
3. Cleanup on `S1` (`ForwarderCleanup.RunAsync`): re-read the forwarders in `S1` with `ForwarderShapeReader.Read` (symbols of `S0` are not valid in `S1`); remove each
   old holder field with zero references (D17) in the touched files; when `removeForwarders`, remove each forwarder with zero references (D5); add
   `[Obsolete("Use X.Y")]` to each kept forwarder lacking it (D18, via `MemberExtractionEngine.AddObsolete`). Removal uses
   `RoslynFormattingHelper.RemoveNodePreservingTriviaAsync(document, root, node, eol)` and re-parses between removals in one document.
4. The result's `Changes` is a `DocumentChangeSet` of every document whose text differs between `S0` and the final solution.

## Steps
Pairs run as two concurrent agents on disjoint files. Order: 1; 2 with 3; 4 with 5; 6 with 7; 8 with 9; 10 with 11; 12 with 13; 14 with 15; 16 with 17; 18;
19; 20; 21.

### Step 1 - Baseline
- Files: none (dispatcher run; the only edit is this plan's Baseline note).
- Depends on: none
- Effect: text-neutral
- Change: `Build`, then `RunTest` with filter `FullyQualifiedName~MoveMember|FullyQualifiedName~PreviewInstanceMove` (classes in `Tests.Basic`, `Tests.Battery.Basic` and
  `Tests.Tools.Basic`, among them `PreviewInstanceMoveCallSitesTests` with 30 test methods). Record the passed count per class in this plan under "Baseline" in Risks.
- Done when: `Build` 0 errors, 0 failures in those classes, counts written into this plan.
- Effort: S
- Done: a1bad1a5

### Step 2 - Extract the receiver-candidate lookup
- Files: `RoslynSentinel.Engines.Basic/MemberMoveEngine.cs` (edit), `RoslynSentinel.Engines.Basic/ReceiverCandidateLookup.cs` (new)
- Depends on: 1 (pairs with 3)
- Effect: text-neutral (behaviour-preserving refactor; `MoveMember` output unchanged)
- Change: move the lookup out of `PreviewInstanceMoveCallSitesAsync` (declared `MemberMoveEngine.cs:1822`, body to `:2176`) into `public static class ReceiverCandidateLookup (new)` with
  `public static IReadOnlyList<ISymbol> FindCandidates(SemanticModel semanticModel, int position, INamedTypeSymbol destinationType, CancellationToken cancellationToken)`.
  The helper resolves the destination type in `semanticModel.Compilation` itself (the two lines at `:2069-2070`, `destinationTypeMetadataName` and `destinationTypeInRefCompilation`
  move in, so no caller repeats them), computes `enclosingTypeAtCallSite` from `semanticModel` and `position`, and contains the local functions `IsDestinationType` (`:2096`) and
  `IsReachableUnqualified` (`:2127`) plus the `LookupSymbols(...).Where(IsDestinationType && IsReachableUnqualified)` call (`:2150`). `GetSymbolType` (`private static`, `:2233`,
  one caller at `:2098`) moves to the helper as `internal static`. The preview method calls the helper at `:2150`, keeps its `.Select(s => s.Name).Distinct().ToList()` projection and
  builds the `PreviewCallSite` rows and statuses as before (its own `lookupPosition` computation at `:2082` and the null guard stay with the caller; the blocker-comment blocks move with the local functions
  they explain). No tuple in any signature. Blast radius: `PreviewInstanceMoveCallSitesAsync` has 3 references (`MemberMoveEngine.cs:1263`,
  `:1767`, the forwarder `MemberRefactoringEngine.cs:358`) and is untouched in signature. `public` so Step 5 tests reach it.
- Done when: `Build` 0 errors; the dispatcher's `RunTest` of the Step 1 filter passes with the Step 1 counts.
- Effort: M, lane `implementer-senior` (one 355-line method with local functions). Ask the split-plan session (`ListAgents`, `peer-coordination`) that nobody is editing `MemberMoveEngine.cs`.
- Done: d28557ec (Step 1 filter re-run: 39/129/104/5 passed, same as the baseline)

### Step 3 - Contract skeleton A (models, reader, retargeter)
- Files: `RoslynSentinel.Engines.Basic/ForwarderRetargetResult.cs` (new), `ForwarderShapeReader.cs` (new), `ForwarderSiteRetargeter.cs` (new)
- Depends on: none (pairs with 2)
- Effect: text-neutral (new code, no callers)
- Change: three new files, one write each (`CreateFile`), definitions first. Verify `DocumentChangeSet` (a `Dictionary<FilePathWrapper,string>` subclass, used by `MemberExtractionResult`) with
  `Search` for its namespace before writing. Types are `NEW-DTO` unless noted:
  - `ForwarderRetargetResult.cs`:
    `public sealed record ForwarderRetargetResult(DocumentChangeSet Changes, IReadOnlyList<RewrittenCallSite> Retargeted, IReadOnlyList<UnresolvedSite> Unresolved, IReadOnlyList<ForwarderDisposition> Forwarders, IReadOnlyList<string> RefusedMembers, IReadOnlyList<IntroducedField> IntroducedFields, IReadOnlyList<RemovedHolderField> RemovedHolderFields);`
    `public sealed record UnresolvedSite(string FilePath, int Line, string CallExpression, RetargetRefusalReason Reason, IReadOnlyList<string> RelatedNames);`
    (`FilePath` is `string` to match `RewrittenCallSite`; `RelatedNames` are the candidate field names for `Ambiguous` and the missing type name for `MissingInitializerTemplate`.)
    `public sealed record ForwarderDisposition(string ForwarderName, string TargetType, ForwarderDispositionKind Kind, int RemainingReferences, bool ObsoleteAdded);`
    `public sealed record IntroducedField(FilePathWrapper FilePath, string HolderType, string FieldName, string FieldType);`
    `public sealed record RemovedHolderField(FilePathWrapper FilePath, string HolderType, string FieldName);`
    `public enum RetargetRefusalReason { NoCandidateIntroducible, Ambiguous, NonSimpleReceiver, MethodGroup, NameOfUse, ConditionalAccess, DocCommentReference, InsideOldClass, HolderNotSupported, MissingInitializerTemplate, OverlappingEdit }`
    `public enum ForwarderDispositionKind { Removed, KeptUnresolvedCallers, KeptReferencesRemain, KeptRemovalNotRequested }`
    `Line` is the 1-based line of the referenced name (the MoveMember convention). NEW-DTO justification (one block per type in the `reason`): `Evaluated: PreviewCallSite - status enum has no
    refusal shapes and no forwarder lists; SkippedCallSite - free-text Reason (item 6); ExtractClassWithForwardersResult - Applied and Warnings only, no site lists`. Wire impact: composed by the Step 12 tool result.
    The engine-internal records of this and the later skeleton steps (`ForwarderMethod`, `ForwarderReadResult`, `IntroductionPlan`, `SiteEdit`, `SiteRetargetResult`, `IntroductionResult`, `CleanupResult`) carry
    `NEW-DTO: <Name> (Result|Item, Engines.Basic)` with `Evaluated: MemberExtractionResult - extraction output, no per-site data; ExtractionSolutionOps diff types - not site shaped` and `Wire impact: none`.
    Each new file needs explicit usings (`Microsoft.CodeAnalysis`, `Microsoft.CodeAnalysis.CSharp.Syntax`, `Microsoft.CodeAnalysis.Text`); `Engines.Basic` globally imports only `RoslynSentinel.Common` and `System*`.
  - `ForwarderShapeReader.cs`: `public enum ForwarderReceiverKind { Field, ThisField, StaticType }`;
    `public sealed record ForwarderMethod(IMethodSymbol Symbol, INamedTypeSymbol TargetType, ForwarderReceiverKind ReceiverKind, string? ReceiverFieldName, bool HasObsolete);`
    `public sealed record ForwarderReadResult(IReadOnlyList<ForwarderMethod> Forwarders, IReadOnlyList<string> RefusedMembers);`
    `public static class ForwarderShapeReader { public static ForwarderReadResult Read(SemanticModel semanticModel, ClassDeclarationSyntax classDeclaration, IReadOnlyList<string>? memberNames); }`
    body `throw new NotImplementedException(); // TODO implement (Step 7)`.
  - `ForwarderSiteRetargeter.cs`: `public sealed record IntroductionPlan(INamedTypeSymbol HolderType, INamedTypeSymbol NewEngineType, string FieldName);`
    `public sealed record SiteEdit(DocumentId DocumentId, TextChange Change, RewrittenCallSite Row);`
    `public sealed record SiteRetargetResult(IReadOnlyList<SiteEdit> Edits, IReadOnlyList<UnresolvedSite> Unresolved);`
    `public static class ForwarderSiteRetargeter { public static Task<SiteRetargetResult> RetargetAsync(Solution solution, string? solutionRoot, INamedTypeSymbol oldClass, IReadOnlyList<ForwarderMethod> forwarders, Dictionary<string, string>? callSiteFixups, IReadOnlyList<IntroductionPlan> plannedIntroductions, CancellationToken cancellationToken); }`
    stub `// TODO implement (Step 8)`. `CallSiteFixupMap` stays internal and is not exposed; the retargeter parses `callSiteFixups` with `CallSiteFixupMap.Parse(fixups, solutionRoot)` (`CallSiteFixupMap.cs:19`).
- Done when: `Build` 0 errors.
- Effort: S, lane `implementer` (3 files; the brief carries the type list and the `NEW-DTO` blocks)
- Done: 56037aa4

### Step 4 - Contract skeleton B (stubs only)
- Files: `RoslynSentinel.Engines.Basic/FixtureFieldIntroducer.cs` (new), `ForwarderCleanup.cs` (new), `ForwarderRetargetEngine.cs` (new)
- Depends on: 3 (pairs with 5)
- Effect: text-neutral
- Change: stubs with final signatures, bodies `throw new NotImplementedException(); // TODO implement (Step n)`:
  - `FixtureFieldIntroducer.cs`: `public sealed record IntroductionResult(IReadOnlyList<IntroductionPlan> Plans, IReadOnlyDictionary<DocumentId, IReadOnlyList<TextChange>> Edits, IReadOnlyList<IntroducedField> Introduced, IReadOnlyList<UnresolvedSite> Refused);`
    `public static class FixtureFieldIntroducer { public const string OldArgsPlaceholder = "{oldArgs}"; public const string ArgPlaceholderPrefix = "{arg"; public const string ArgPlaceholderSuffix = "}"; public static string ArgPlaceholder(int oneBasedIndex) => ArgPlaceholderPrefix + oneBasedIndex + ArgPlaceholderSuffix; public static Task<IntroductionResult> PlanAsync(Solution solution, string? solutionRoot, INamedTypeSymbol oldClass, IReadOnlyList<ForwarderMethod> forwarders, IReadOnlyDictionary<string, string> initializerTemplates, Dictionary<string, string>? callSiteFixups, CancellationToken cancellationToken); }` (`PlanAsync` stub Step 9; the constants and `ArgPlaceholder` are real in this step, so Step 17's attribute text can use the constants and Step 9's out-of-range scan uses the same prefix and suffix).
  - `ForwarderCleanup.cs`: `public sealed record CleanupResult(Solution Solution, IReadOnlyList<ForwarderDisposition> Forwarders, IReadOnlyList<RemovedHolderField> RemovedHolderFields);`
    `public static class ForwarderCleanup { public static Task<CleanupResult> RunAsync(Solution solutionAfterRetarget, IWorkspaceManager workspaceManager, FilePathWrapper oldClassFile, string className, IReadOnlyList<string>? memberNames, IReadOnlyCollection<FilePathWrapper> touchedFiles, bool removeForwarders, CancellationToken cancellationToken); }` (stub Step 10).
  - `ForwarderRetargetEngine.cs`: `public sealed class ForwarderRetargetEngine { public ForwarderRetargetEngine(IWorkspaceManager workspaceManager) /* stores it in a private readonly field */; public Task<ForwarderRetargetResult> RetargetAsync(FilePathWrapper filePath, string className, IReadOnlyList<string>? memberNames, Dictionary<string, string>? callSiteFixups, IReadOnlyDictionary<string, string>? introduceInitializers, bool removeForwarders, CancellationToken cancellationToken = default); }` (stub Step 11).
- Done when: `Build` 0 errors.
- Effort: S, lane `implementer` (3 files)
- Done: 903b580b

### Step 5 - Tests for the extracted lookup
- Files: `RoslynSentinel.Tests.Basic/ReceiverCandidateLookupTests.cs` (new)
- Depends on: 2 (pairs with 4)
- Effect: text-neutral
- Change: T11 `CrossCompilationSiblingField_IsReturnedAsCandidate` and T12 `NestedClassOuterInstanceField_IsNotAnUnqualifiedCandidate` against `ReceiverCandidateLookup.FindCandidates`.
  Use `TestSolutionBuilder.CreateTwoProjectSolution(string, (string,string)[], string, (string,string)[])` (`RoslynSentinel.Tests`) for the two-project case and read the semantic model and a position off the
  document; no workspace manager or disk fixture. Mirror the scenarios of `CrossProjectSiblingField_ClassifiesAsValidNotNoCandidateIntroducibleAsync` (`PreviewInstanceMoveCallSitesTests.cs` about `:1094`) and
  `OuterClassFieldOfDestinationType_NotTreatedAsUnqualifiedCandidateForNestedCallSiteAsync` (about `:299`). Asserts: the returned symbol names, no text.
- Done when: the two tests pass (`RunTest`).
- Effort: S, lane `test-writer`
- Done: b1c4e9d7 (tests are named `CrossCompilationSiblingField_IsReturnedAsCandidateAsync` and `OuterClassFieldOfDestinationType_IsNotReturnedAsCandidateForNestedCallSiteAsync`; both pass)

### Step 6 - DI registration and test factory
- Files: `RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBasic.cs`, `RoslynSentinel.Tests.Support.Basic/TestEngines.cs`
- Depends on: 4 (pairs with 7)
- Effect: text-neutral
- Change: `services.AddSingleton<ForwarderRetargetEngine>();` beside the sub-engine registrations (`EngineServiceCollectionExtensionsBasic.cs:58-65`).
  `public static ForwarderRetargetEngine ForwarderRetargetEngine(IWorkspaceManager workspaceManager)` beside the existing factories (`TestEngines.cs:106-130`; each is
  `ActivatorUtilities.CreateInstance<T>(CreateProvider(workspaceManager), workspaceManager)`).
- Done when: `Build` 0 errors.
- Effort: S, lane `implementer`
- Done: 8a35d4dd

### Step 7 - ForwarderShapeReader body (D1)
- Files: `RoslynSentinel.Engines.Basic/ForwarderShapeReader.cs`
- Depends on: 3 (pairs with 6)
- Effect: text-neutral
- Change: implement `Read`. A method is a forwarder when (a) its body (expression body, or a block with a single return/expression statement) is one invocation of a same-named
  member (a generic name `M<T>` counts as same-named), on a receiver that is an instance field of the class (`_f.M(...)`), `this._f.M(...)`, or a type-qualified static
  (`Type.M(...)`, `global::Ns.Type.M(...)`), with the argument expressions being the method's own parameters in order; or (b) it carries `[System.Obsolete]` (any message, any
  `DiagnosticId`; the attribute is only a selector, never matched by text). The target type is always parsed from the body. An `await`ed or `async` delegation is not a forwarder
  of form (a). Selection: when `memberNames` is null, every (a) member and every `[Obsolete]` member is selected; an `[Obsolete]` member whose body does not delegate cannot yield a
  target and is listed in `RefusedMembers`; members matching neither form are ignored (not listed). When `memberNames` is given, exactly the named members are selected: a bare name selects
  all overloads, the signature form `Save(int)` narrows to one, and a named member that is not a delegating forwarder is listed in `RefusedMembers`. This is new selection code in the reader:
  `MemberSelection.SelectMembers` (`MemberSelection.cs:305`) throws `ToolAmbiguousMatchException` on an overloaded bare name and `ToolNotFoundException` on an unmatched entry, so it is not
  reused. Each overload is resolved from its own body. `RefusedMembers` is passed through to `ForwarderRetargetResult` by Step 11. No tuples.
- Done when: `Build` 0 errors. (Behaviour tests T3, T4, T10 in Step 14.)
- Effort: M, lane `implementer-senior` (semantic matching, no behaviour feedback until Step 14)
- Done: 320a1c3b (an entry in `memberNames` matching no method is listed in `RefusedMembers` as its text; an empty non-null `memberNames` selects nothing)

### Step 8 - ForwarderSiteRetargeter body
- Files: `RoslynSentinel.Engines.Basic/ForwarderSiteRetargeter.cs`
- Depends on: 2, 3 (pairs with 9)
- Effect: text-neutral
- Change: implement `RetargetAsync`. Per reference of each forwarder (`SymbolFinder.FindReferencesAsync`): a reference inside `oldClass` is `InsideOldClass`; a reference inside a doc comment
  (a `cref`) is `DocCommentReference` and is never edited. Classification is new syntax code in this file (`ReferenceRoleClassifier` is the boolean-property classifier with a private `IsInsideNameOf`
  and no method-group or conditional-access role, so it is not reused): `NameOfUse` (inside `nameof`), `MethodGroup` (the member access is not the expression of an invocation),
  `ConditionalAccess` (`?.`), `NonSimpleReceiver` (the receiver is not an identifier or simple member-access chain, for example `CreateEngine(workspace).M(...)`). Else resolve the receiver:
  first `ReceiverCandidateLookup.FindCandidates` at the receiver's `SpanStart` (one candidate: use it; several: `Ambiguous` with the candidate names in `RelatedNames`, site untouched); when none, the
  matching `IntroductionPlan` for the site's containing type and the forwarder's target type; else a `callSiteFixups` entry fills the site (exact, then per-file, then global, via
  `CallSiteFixupMap.Match(filePath, line)`, `line` the line of the referenced name; the value `"new"` is refused `NonSimpleReceiver` here); else `NoCandidateIntroducible`. `callSiteFixups`
  also resolves `Ambiguous` sites. Fixups never overwrite a site the lookup resolved (the MoveMember contract). Instance forwarder: one `TextChange(memberAccess.Expression.Span, newReceiver)`
  (pattern `MemberMoveEngine.cs:1453-1465`); static forwarder: `MoveMemberTextEdits.BuildReferenceEdit(root, span, targetClassName)` (`MoveMemberTextEdits.cs:61`, returns `TextChange?`; `targetClassName`
  is the target type's `ToMinimalDisplayString` computed with the call site's own semantic model at the qualifier position; null (qualifier already the target, or a member binding) is refused
  `NonSimpleReceiver`). Name, generic arguments, arguments and trivia stay as written. Each `SiteEdit.Row` is a `RewrittenCallSite` with the old and new receiver text. Every `UnresolvedSite.CallExpression`
  (here and in Step 9) is `memberAccess?.ToString() ?? referenceNode.ToString()` of the referencing node (the MoveMember convention), so the de-duplication key in Step 11 matches.
- Done when: `Build` 0 errors. (Tests T1, T2, T5-T9 in Step 13.)
- Effort: M, lane `implementer-senior`
- Done: 86f095d9 (`FilePath` in `RewrittenCallSite`/`UnresolvedSite` is the absolute document path, as in the MoveMember preview rows; static forwarders skip receiver lookup and fixups)

### Step 9 - FixtureFieldIntroducer body (D2, D19)
- Files: `RoslynSentinel.Engines.Basic/FixtureFieldIntroducer.cs`
- Depends on: 2, 4 (pairs with 8)
- Effect: text-neutral
- Change: implement `PlanAsync`. Find sites of forwarders outside `oldClass` (its own `SymbolFinder` pass) that have no in-scope receiver of the forwarder's target type and that no `callSiteFixups` entry matches
  (parse with `CallSiteFixupMap.Parse(callSiteFixups, solutionRoot)` and test `Match(filePath, line)`; a global `"*"` fixup therefore suppresses all introduction, and the tool description says so). The
  no-receiver test is `ReceiverCandidateLookup`. For each holder type (a type with a field whose declared type is `oldClass`) and needed target engine type: look up `initializerTemplates[simpleTypeName]` (keyed by
  the simple type name); no entry gives, per such site, an `UnresolvedSite(... MissingInitializerTemplate, RelatedNames = [typeName])` in `Refused`. Otherwise add a field named `"_" + lowerFirst(typeName)`
  (numeric suffix on collision), declared type `ToMinimalDisplayString` of the engine type at the field declaration position (default (f)), with the old field's modifiers (`readonly` only when the old field has a declaration initializer, otherwise the `Setup` assignment would
  be CS0191), declared directly after the old field and assigned directly after the old field's single assignment statement (the `Setup` assignment) or, when the old field has a declaration initializer, as
  that field's initializer (a declaration initializer of `null!` or `default!` is copied to the new field). The initializer text is the template with `{argN}` (built with `ArgPlaceholder(n)`) replaced by the text
  of the Nth top-level argument of the old initializer's invocation or object creation, and `{oldArgs}` by all of them; an `{argN}` beyond the argument count throws `ToolInvalidArgumentException` (scan with
  `ArgPlaceholderPrefix` and `ArgPlaceholderSuffix`). A holder that is not a field (a local variable, a helper return), whose old field is assigned in other than one place, or whose initializer is not an invocation or
  object creation, is refused `HolderNotSupported` per site (listed in `Refused`). Only simple-receiver sites are considered (a `NonSimpleReceiver` site is the retargeter's). Edits are `TextChange`s on the original
  text; return `IntroductionPlan` rows so Step 8 can resolve against the planned names.
- Done when: `Build` 0 errors. (Tests T14-T17b in Step 15.)
- Effort: M, lane `implementer-senior`
- Done: c09ab996 (a site in a nested or derived type of the holder, and a holder with a second old field needing the same engine type, are refused `HolderNotSupported`; `HolderNotSupported` is checked before `MissingInitializerTemplate`)

### Step 10 - ForwarderCleanup body (D5, D17, D18)
- Files: `RoslynSentinel.Engines.Basic/ForwarderCleanup.cs`, `RoslynSentinel.Engines.Basic/MemberExtractionEngine.cs` (make `AddObsolete` at `:585` `internal static`, no other change)
- Depends on: 4, 7 (pairs with 11)
- Effect: text-neutral
- Change: implement `RunAsync` on the forked solution. Re-read the forwarders of `className` in `oldClassFile` from `solutionAfterRetarget` with `ForwarderShapeReader.Read` (same `memberNames`; symbols from
  the original snapshot are not valid here). (1) Each field of the old class's type declared in `touchedFiles` with zero `SymbolFinder` references, not counting the field's own declaration, initializer and
  assignment statement: remove the field and its assignment (`RemoveNodePreservingTriviaAsync(document, root, node, eol)`, `eol` from `workspaceManager.ResolveEolAsync(document, ct)`), report `RemovedHolderField`.
  (2) For each forwarder count references (calls, `cref`, `nameof`, method groups all count). `removeForwarders` and zero references: remove the declaration (`ForwarderDispositionKind.Removed`). Otherwise keep:
  `KeptUnresolvedCallers` when at least one remaining reference is a call-shaped use (an invocation, method group or `nameof` outside the forwarder's own body), `KeptReferencesRemain` when only doc-comment
  `cref`s remain, `KeptRemovalNotRequested` when `removeForwarders` is false; a kept forwarder lacking `[Obsolete]` gets `MemberExtractionEngine.AddObsolete(member, "Use <TargetType>.<Method>", eol)` and
  `ObsoleteAdded = true`. `AddObsolete` has one other caller (`MemberExtractionEngine.cs:529`); the change is accessibility only. `touchedFiles` is supplied by Step 11. Re-parse between removals in one
  document. Return the final `Solution`.
- Done when: `Build` 0 errors. (Tests T18, T19 in Step 16.)
- Effort: M, lane `implementer-senior`
- Done: 7f6ebcdd (kind precedence: remaining references decide `KeptUnresolvedCallers`/`KeptReferencesRemain` first, `KeptRemovalNotRequested` only at zero references with `removeForwarders` false; an old field is removed only when every reference is a plain `f = <creation|identifier|literal|default>;` assignment statement; `ForwarderName` is the bare name, `Name(ParamType, ...)` when the class has several overloads of it)

### Step 11 - Orchestrator body
- Files: `RoslynSentinel.Engines.Basic/ForwarderRetargetEngine.cs`
- Depends on: 4 (pairs with 10)
- Effect: text-neutral
- Change: implement `RetargetAsync` per "Engine algorithm". Read `S0` as `MemberEditEngine` does (`((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, ct)`, `DocumentLookup.RequireDocument`); solution
  root from `_workspaceManager.GetSolutionRoot()` (as `MemberMoveEngine.cs:1306`). Class not found throws `ToolNotFoundException(message, MissingTargetKinds.Class, className)`; `ForwarderReadResult.Forwarders` empty
  throws `ToolTargetIneligibleException` listing the members checked and the shapes recognised (facts and options only, CLAUDE.md error-text rule). Find the old class declaration in the file's syntax tree and get its symbol with `semanticModel.GetDeclaredSymbol`
  (not found: `MemberRefactoringNotFound.Class(className, root, filePath)`, a `ToolNotFoundException` with `MissingTargetKinds.Class`; `NameTargetLookup.RequireSingle` returns a `SyntaxNode?` and collapses partial parts to the first, so
  it is not used). A class whose symbol has more than one `DeclaringSyntaxReferences` entry is refused with `ToolTargetIneligibleException` (no partial forwarder class exists today; `Read` scans one declaration; no test, the
  refusal is a guard). Merge, fork, compute `touchedFiles` (the files of every `SiteEdit` and every introducer edit), call cleanup, and
  build `Changes` with `ExtractionSolutionOps.DiffAsync(original, final, solutionRoot, ct)` (internal static, `ExtractionSolutionOps.cs:53`, returns a `DocumentChangeSet` of the documents that differ). Assemble the
  lists of `ForwarderRetargetResult`, including `RefusedMembers` from the reader. Unresolved sites are the union of retargeter, introducer-refused and overlap drops, de-duplicated on (`FilePath`, `Line`, `CallExpression`): an
  introducer-refused row (`HolderNotSupported`, `MissingInitializerTemplate`) replaces the retargeter's `NoCandidateIntroducible` row for the same site; ordered by file and line. When `introduceInitializers` is null the
  introducer is not run.
- Done when: `Build` 0 errors. (Tests T20, T21 in Step 16.)
- Effort: M, lane `implementer-senior`
- Done: 30f5832a (two zero-width inserts at the same position count as overlapping; the overlap row's `CallExpression` is rebuilt from the original document)

### Step 12 - Tool-layer impl method and result DTO
- Files: `RoslynSentinel.Tools.Basic/CoreRefactoringImpl.cs`, `RoslynSentinel.Tools.Basic/RetargetForwarderCallersResult.cs` (new)
- Depends on: 4 (pairs with 13)
- Effect: text-neutral (no `[McpServerTool]` yet)
- Change: `public sealed record RetargetForwarderCallersResult` with `required AppliedChangeSummary Applied` plus the engine item lists (`Retargeted`, `Unresolved`, `Forwarders`, `IntroducedFields`, `RemovedHolderFields`)
  and `RefusedMembers` reused as is, no mirroring; `NEW-DTO` `Evaluated: ExtractClassWithForwardersResult - no site or forwarder lists; ForwarderRetargetResult - carries the full changed texts, not wire-safe`. No `[ResultRecords]`.
  In `CoreRefactoringImpl`: `public const string RetargetForwarderCallersToolName = "RetargetForwarderCallers";` (declared once; the tools class references it, a comment notes the deviation from the sibling's two private
  constants); an optional trailing constructor parameter `ForwarderRetargetEngine? forwarderRetargetEngine = null` (ctor at `:25`; falls back to `new ForwarderRetargetEngine(workspaceManager)` like `extractionEngine`;
  optional, so the `ActivatorUtilities` construction at `Tests.Support.Basic/TestTools.cs:119` keeps working); method
  `public async Task<SentinelCallToolResult<RetargetForwarderCallersResult>> RetargetForwarderCallersTool(ToolCallReason reason, string filePath, string className, string[]? memberNames = null, Dictionary<string, string>? callSiteFixups = null, Dictionary<string, string>? introduceInitializers = null, bool removeForwarders = false, bool dryRun = false, bool returnDiff = false, CancellationToken cancellationToken = default)`
  modelled on `ExtractClassWithForwardersTool` (`:734`, try/catch with `ToolErrorMapper.ToResultError`): call the engine, apply `result.Changes` (a `DocumentChangeSet` is a `Dictionary<FilePathWrapper,string>`) through the private
  `ValidateAndApplyAsync` (`:46`; parameters in order: `changes`, `string description`, `operationName`, `dryRun`, `returnDiff`, ...; read the full declaration), return `Applied` from it
  (`AppliedChangeSummary.From(...)` as `ExtractClassWithForwardersTool` does; an empty change set is a no-op with `Status` `no_changes`, `ValidateAndApplyHelper.cs:297`, when every site is unresolved). Partial application is the default (D7): unresolved sites go in `Unresolved`, never an error.
- Done when: `Build` 0 errors.
- Effort: S, lane `implementer` (2 files)
- Done: 87072b10

### Step 13 - Engine tests: sites
- Files: `RoslynSentinel.Tests.Basic/ForwarderRetargetSiteTests.cs` (new)
- Depends on: 6, 7, 8, 9, 10, 11 (pairs with 12)
- Effect: text-neutral
- Change: T1, T2, T5, T6, T7, T8 (`[TestCase]` per refusal shape), T9 as in the test table. Fixture: `InMemoryWorkspace.Create` with source text plus `TestEngines.ForwarderRetargetEngine(workspace.Manager)`; read results from the
  engine result's `Changes` (engine tests do not apply). Asserts: `UnresolvedSite.Reason`, counts, `RewrittenCallSite` new text and the resulting document text; never an error message. NUnit 5: `await` every async assert.
- Done when: all tests in the class pass.
- Effort: M, lane `test-writer`
- Done: 0f846e9d (14 tests pass; fixtures declare `[Obsolete]` on forwarders and keep a read-use of the old holder field, because cleanup adds `[Obsolete]` and removes an unused old field)

### Step 14 - Engine tests: detection
- Files: `RoslynSentinel.Tests.Basic/ForwarderDetectionTests.cs` (new)
- Depends on: 6, 7, 8, 9, 10, 11 (pairs with 15)
- Effect: text-neutral
- Change: T3, T4, T10 as in the test table (through `RetargetAsync`; assert via the dispositions and retargeted rows, which show which forwarders were detected and their targets).
- Done when: all tests in the class pass.
- Effort: S, lane `test-writer`
- Done: 340d9691 (12 tests pass)

### Step 15 - Engine tests: introduce
- Files: `RoslynSentinel.Tests.Basic/ForwarderIntroduceTests.cs` (new)
- Depends on: 6, 7, 8, 9, 10, 11 (pairs with 14)
- Effect: text-neutral
- Change: T14, T15, T16, T17, T17b, T17c as in the test table. The first fixture needs two target engine types (`MemberMoveEngine` and `MemberEditEngine`) with a map holding both; the `Setup`-assigned field and an inline-initializer field
  are both covered. Use `await Assert.ThrowsAsync` for the exception cases.
- Done when: all tests in the class pass.
- Effort: S, lane `test-writer`
- Done: fe273ac4 (10 tests pass)

### Step 16 - Engine tests: cleanup and whole-engine
- Files: `RoslynSentinel.Tests.Basic/ForwarderCleanupTests.cs` (new), `RoslynSentinel.Tests.Basic/ForwarderRetargetEngineTests.cs` (new)
- Depends on: 6, 7, 8, 9, 10, 11 (pairs with 17)
- Effect: text-neutral
- Change: T18, T19 in the first file; T20, T21 in the second, as in the test table.
- Done when: all tests in both classes pass.
- Effort: M, lane `test-writer`
- Done: 96c0d815 (6 tests pass)

### Step 17 - Tool method and registration
- Files: `RoslynSentinel.Tools.Basic/CoreRefactoringTools.cs`, `RoslynSentinel.Common/ToolsetCatalog.cs`, `RoslynSentinel.Common/ErrorPolicyIntentTable.cs` (the dispatcher's `RoslynSentinel.Tests.Server/ClaudeLeanModeTests.cs` baseline edit
  below is a fourth file, made by the dispatcher, not the implementer)
- Depends on: 11, 12 (pairs with 16; the tool is not registered until its bodies exist)
- Effect: behaviour-changing (a new tool appears in the surface and the tool-surface goldens)
- Change: in `CoreRefactoringTools`: optional trailing ctor parameter `ForwarderRetargetEngine? forwarderRetargetEngine = null` passed to `new CoreRefactoringImpl(...)` (ctor at `:29`; two tests call `new CoreRefactoringTools(`
  directly, `MoveMemberToolCollateralRefusalTests.cs:102` and `MoveMemberToolMultiAgentRefusalTests.cs:72`; the optional parameter keeps them compiling), and the tool method beside `ExtractClassWithForwarders` (`:67-70`) copying its
  attribute pattern: `[McpServerTool(Name = CoreRefactoringImpl.RetargetForwarderCallersToolName)]`, `[Produces(DataTag.ResultOnly)]`, a `[Description]` stating: receiver-only retarget, partial application (resolved sites applied, the rest
  listed with a typed reason), `introduceInitializers` (simple type name to template; placeholders written with the `const` strings `FixtureFieldIntroducer.ArgPlaceholderPrefix`/`ArgPlaceholderSuffix` and
  `OldArgsPlaceholder` in a constant interpolated string, because a method call such as `ArgPlaceholder(n)` is not allowed in an attribute argument, CS0182), `removeForwarders` semantics, `dryRun` first, doc-comment `cref`s are not
  retargeted and keep a forwarder, and that reflective or string-name callers and projects outside the loaded solution are not seen. Description text uses the constants, facts and options only; each parameter gets a `[Description]`.
  `ErrorPolicyIntentTable.cs` entries are alphabetical: insert after the entry that sorts before `RetargetForwarderCallers`. `ToolsetCatalog.cs` entry is data in `Common` like its siblings (`ExtractClassWithForwarders` at `:45`). Parameters use the same `[Consumes]`/`[ToolOption(ToolOptionTag.DryRun|ReturnDiff)]` tags as the sibling.
  `ToolsetCatalog.cs:45`: add `"RetargetForwarderCallers"` to the `moveExtract` list (and the summary string at `:77`). `ErrorPolicyIntentTable.cs:66` pattern: `["RetargetForwarderCallers"] = Fixed(E),` (one data line in `Common`, justified: the
  table is the single source and `Common` cannot see the Tools constant). No `ToolClassRegistry` change (`CoreRefactoringTools` is already registered, `ToolClassRegistry.cs:76,92`).
  Dispatcher then: edits `ClaudeLeanModeTests.ClaudeAdvancedBaseline` (`RoslynSentinel.Tests.Server/ClaudeLeanModeTests.cs:45`, one list entry; the claude mode includes `CoreRefactoringTools`, `ToolClassRegistry.cs:269`), regenerates the
  tool-surface goldens (`ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1`; `RoslynSentinel.Tests.Harness/ToolSurfaceGolden/` and `RoslynSentinel.Tests.ModelEval/ToolSurfaceGolden/`, the files that list `ExtractClassWithForwarders`) and
  `docs/generated` (`ROSLYNSENTINEL_UPDATE_GENERATED_DOCS=1`, `scripts/Generate-ArchitectureMap.ps1`); a regenerating run writes the files and fails once, rerun to confirm green.
- Added in practice (plan gap found in Batch C): the `McpToolsetControl` description in `RoslynSentinel.Tools.Basic/ToolsetControlTools.cs` must also name the new tool
  (`McpToolsetControlTests.Catalog_EveryToolIsDeclared_AndTheDescriptionNamesEverySetAndTool`); done in 5c868815.
- Done when: `Build` 0 errors; T26 green (`ErrorPolicyIntentTableTests.EveryDeclaredTool_HasATableEntry`, the golden tests, `ArchitectureDocFreshnessTests`, `ClaudeLeanModeTests`, `ClaudeLeanSchemaBudgetTests`, `McpToolsetControlTests`).
- Effort: S, lane `implementer`, then dispatcher edit and regeneration
- Done: 5c868815 (committed with Step 18; `McpToolsetControlTools.cs` description also had to name the tool, `Catalog_EveryToolIsDeclared_AndTheDescriptionNamesEverySetAndTool`; the `ToolsetCatalog.cs` entry landed earlier inside 662d2855)

### Step 18 - Tool boundary tests and the D4 test
- Files: `RoslynSentinel.Tests.Tools.Basic/RetargetForwarderCallersToolTests.cs` (new), `RoslynSentinel.Tests.Server/ClaudeLeanModeTests.cs` (edit)
- Depends on: 7, 8, 9, 10, 11, 12, 17 (commits with 17)
- Effect: text-neutral
- Change: T22, T23, T25 in the new class through `TestTools.CoreRefactoringTools(workspace.Manager).RetargetForwarderCallersTool(...)` (pattern: `ExtractClassWithForwardersToolTests`); asserts `ToolErrorCode`, `Applied` fields, `Unresolved.Count`
  and file text, never message text. T24 `RetargetForwarderCallers_IsOnDemandOnlyInClaudeLean` in `ClaudeLeanModeTests` (pattern `ChangeNamespace_IsRegisteredInModeMap_AndOnDemandOnlyInClaudeLean`).
- Done when: the new class and T24 pass.
- Effort: S, lane `test-writer`
- Done: 5c868815 (5 tool tests and T24 pass)

### Step 19 - Stub check, full baseline
- Files: none (dispatcher run)
- Depends on: 18
- Effect: text-neutral
- Change: `Search(mode: text, query: "NotImplementedException")` over `RoslynSentinel.Engines.Basic/Forwarder*.cs`, `FixtureFieldIntroducer.cs` and `ReceiverCandidateLookup.cs` returns nothing. `Build` 0 errors, warnings compared with
  `docs/known-build-warnings.*.txt`; full `RunTest` 0 failures.
- Done when: no stub left, 0 failures. Then commit and restart the server (CLAUDE.md, Verification).
- Effort: S

### Step 20 - Live dry run on the repo (fresh session)
- Files: none (writes nothing; results recorded in this plan)
- Depends on: 19 plus a restarted server and a fresh agent session
- Effect: text-neutral (`dryRun: true` only)
- Change: `McpToolsetControl(moveExtract on)`, then `RetargetForwarderCallers(dryRun: true, returnDiff: true)` for `MemberRefactoringEngine.cs` with an `introduceInitializers` map built from the fixtures' factory calls
  (`MemberEditEngine`, `MemberMoveEngine`, `DeclarationModifierEngine`, `SignatureEditEngine`, `StaticConversionEngine` entries, each from the `TestEngines.*` signatures) and for `BasicRefactoringEngine.cs` with a `SignatureEditEngine` entry.
  Compare with the Q13 and Q15 census: about 227 retargeted field-held sites plus the 54 `ChangeSignatureAsync` sites, about 114 refused (helper/tuple/local-held `HolderNotSupported`, the 11 `NonSimpleReceiver`). Outcome classes:
  MATCH (each census figure within 10 sites: the dry run is accepted and recorded), DEVIATION (any figure off by more than 10: investigated and written up as a finding before any real apply; the real apply is split-plan
  Step 16, not this plan), FAIL (the tool errors or proposes edits outside the named files: blocker doc).
- Done when: both dry runs recorded in this plan (counts per reason, outcome class) and compared with the census.
- Effort: S
- Done 2026-11-29, in the implementing session (the new method on `CoreRefactoringTools` appeared after `McpToolsetControl(moveExtract)` without a fresh chat), served sha 033daa29.
  Outcome class **MATCH** for both runs; both validated (`dry_run_ok`, no new compiler errors). Templates must be fully qualified
  (`global::RoslynSentinel.Tests.Battery.Basic.TestEngines.X({arg1})`): the first attempt with `Basic.TestEngines.X(...)` failed the compile gate (CS0234/CS0103) because the receiver text is resolved inside each holder's own namespace.
  - `MemberRefactoringEngine.cs`: retargeted 228 (census 227); unresolved 125 = `HolderNotSupported` 102 + `NonSimpleReceiver` 11 + `InsideOldClass` 12 (113 holder-side, census about 114); 19 fields introduced, 13 old holder fields removed, 14 holder files.
  - `BasicRefactoringEngine.cs`: retargeted 53 (census 54); unresolved 2 (`DocCommentReference` 1, `HolderNotSupported` 1); 13 fields introduced, 13 old holder fields removed.
  - Finding fixed in 033daa29: the first run removed 0 old holder fields because `ForwarderCleanup` only treated creation/identifier/literal/default right-hand sides as removable, while every real fixture assigns the old engine from a factory call; an invocation is now removable (D17).
  - Note for split-plan Step 18: holders that still use a member that stays on the old class keep their old field; the unresolved list and `Search(mode: callers)` on the kept forwarders give the manual worklist.

### Step 21 - Docs and close
- Files: `docs/current/proposals/proposal_retarget_forwarder_callers_tool.md`, `docs/current/TODO.md`, this plan
- Depends on: 20
- Effect: text-neutral
- Change: proposal Status IMPLEMENTED with the commit hashes, stale anchors and counts corrected (Q11 default) and moved to `proposals/closed/` with relative links fixed (`ProjectDoc` `close`); `TODO.md` line for the split plan
  (Steps 16/18/19 now use the tool, with the census numbers and the 114 manual helper-held sites); this plan Status IMPLEMENTED and moved to `plans/closed/`. A peer message to the session running the split plan is optional
  (`peer-coordination`).
- Done when: the docs match the built tool; `Git(status)` shows no unexpected files of this plan.
- Effort: S

## Out of scope
- Retyping helper-, tuple- and local-held fixtures, the 11 `CreateEngine(workspace).X` sites, reflective constructor callers, the `RefactoringStructuralImpl` constructor swap (split-plan Step 14).
- The real apply on the repo's test projects (split-plan Steps 16, 18, 19).
- `InlineDeprecatedCalls`, `ChangeSymbolType`, `RedirectCalls` (unrelated designs, Q10).
- Splitting `MemberMoveEngine.cs` (2,263 lines; this plan only shrinks it by the extraction).

## Risks and open decisions
- R1: pass 2 on a forked solution depends on `Solution.WithDocumentText` plus `RemoveNodePreservingTriviaAsync(Document, ...)`; if an edited document is awkward, Step 10 may re-parse per document (allowed there).
- R4: the live dry run (Step 20) is the only check against the real fixtures; text-based census counts may differ from the semantic ones.
- R5: a peer session may be editing the split plan or `MemberMoveEngine.cs`; coordinate before Steps 2 and 21.
- R6: closed: `DocumentChangeSet` is `public sealed class DocumentChangeSet : Dictionary<FilePathWrapper,string>` in `RoslynSentinel.Common/DocumentChangeSet.cs:9` (gate round 2).
- R7: tests T1, T2, T14, T15, T17c, T19 assert generated source text. Justification: the produced code is the behaviour under test; every other assert is on typed fields.
- R8: `OverlappingEdit` (the merge guard of Step 11) has no reachable fixture: receiver spans of distinct simple-receiver sites cannot overlap and the introducer inserts beside, not over, existing code. It is a
  defensive guard with no test; if a reviewer finds a reachable case, add a test then.
- Baseline (Step 1, run at HEAD fdb60916 with the filter `FullyQualifiedName~MoveMember|FullyQualifiedName~PreviewInstanceMove`, suite fast): 277 passed, 0 failed, per test project:
  `Tests.Basic` 39 (`MoveMemberCallBindingTests`, `MoveMemberCarriesUsingsTests`, `MoveMemberInsertionTextTests`), `Tests.Battery.Basic` 129 (of which
  `PreviewInstanceMoveCallSitesTests` 30, measured alone; the rest are `MoveMemberCollateralTripwire*`, `MoveMemberForwarderTests`, `MoveMemberInstanceCrefTests`,
  `MoveMemberOverload*`, `MoveMemberPreservesUntouchedTextTests`, `PreviewInstanceMoveOverloadRefusalTests`), `Tests.Server` 5, `Tests.Tools.Basic` 104. `RunTest` rows carry no class
  name, so per-class counts are recorded only for `PreviewInstanceMoveCallSitesTests`; the per-project totals are the comparison figures for Steps 2 and later. The solution-scope run
  also reported `Tests.Asyncify` as a RunError from another session's in-progress `ToolErrorDetail.ToStructuredDetail` compile error (`Tools.Basic/WorkspaceReadNavigationImpl.cs`); not this plan's.
- Closed by the gate: the multi-project fixture (`TestSolutionBuilder.CreateTwoProjectSolution`), the class constant (`MissingTargetKinds.Class`), the error mapping (`ToolTargetIneligibleException` to `ToolErrorCode.TargetIneligible`).

Grounding 2026-11-29 (explore-tier2, HEAD 06fc275f): the proposal was stale. Production callers of the old engine are 0 (split-plan Step 14); test sites 217 text lines on `_memberRefactoringEngine` plus 23 other receivers;
37 factory calls in 33 files; the lookup lives in `MemberMoveEngine.cs` (2,263 lines, nothing left to move it); the 3 overriding test subclasses derive from `MemberMoveEngine`; most test receivers are locals or helper returns, so no
new-typed receiver is in scope until fixtures change; tool-surface goldens, `ClaudeLeanModeTests.ClaudeAdvancedBaseline` and `docs/generated` pin a new tool.

Investigation results 2026-11-29:
- Q15: split-plan Steps 16 and 18 require moving the `BasicRefactoringEngine.ChangeSignatureAsync` callers: 54 test sites in 14 files (0 production). The other 15 `BasicRefactoringEngine` forwarders have 0 callers. Receivers are instance
  fields typed `BasicRefactoringEngine`; no `SignatureEditEngine` in scope anywhere; about 21 fixtures need a new field.
- Q13: `MemberRefactoringEngine` has 341 call sites (217 `_memberRefactoringEngine`, 102 `engine`, 11 `CreateEngine(workspace).X`, 10 `_memberEngine`, 1 static) in 33 holder files (30 with calls); 0 have a new-engine receiver in scope.
  Holding style: 15 files private field (227 sites), 8 static tuple helper (76), 5 helper return (24), 3 inline `CreateEngine(workspace).X` (11), 2 local var (2). Engines needed per file: 23 files need 1 (144 sites), 5 need 2 (31), 2 need 3
  (166). 197 vs 217 in the split plan: Search lines whose preview is cut before the method name (hypothesis).
- Q10: `InlineDeprecatedCalls` (design only) skips every instance forwarder site (the inlined body uses a private member) and has no source for an in-scope receiver; `ChangeSymbolType` (unbuilt) keeps the member name and relies on the compile gate.
  Neither subsumes this tool.
- Readiness gate: rounds 1 to 3 (independent sonnet reviews) found issues now fixed in this version; round 4 pending. Open minor points accepted: `memberNames` concrete user is slice runs and forced
  selection of a forwarder the detector would skip; the `RewrittenCallSite` doc comment describes MoveMember's use (reused for its shape only); `ValidateAndApplyAsync`'s `description` text is the implementer's.

Not checked: peers have not been asked who owns the split plan or `MemberMoveEngine.cs` (peers 9a and c7 were idle on 2026-11-29); `plan_unknown_parameter_rejection_reduction` and `plan_error_codes_follow_cause` activity.
