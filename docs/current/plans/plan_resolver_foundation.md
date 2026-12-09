# Plan: resolver foundation - shared home, test corpus, exact containers, no silent preference

**Status:** DRAFT 2026-12-08. plan-design phase 8: steps written; readiness review running; Q25 open.

**Part of:** [plan_shared_symbol_resolver_refuses_wrong_targets](./plan_shared_symbol_resolver_refuses_wrong_targets.md), plan 1 of 3.

## Problem

Lookups act on targets the caller did not name. See the
[finding](../findings/finding_lookups_pick_wrong_target_on_first_match_or_fallback.md).

## Decision

The parent's Decision log is binding; this plan builds D7, D8, D9, D10, D15, D22, D29, D30 and the
source-text selectors of D24.

- **Design choice (simplest version):** the shared resolver is `NameTargetLookup` plus `SyntaxTargetResolver`,
  moved to `Engines.Core` and hardened in place. No new request or result API: replacing about 110 call sites
  has no one-step tool route, and hardening the two helpers changes the behaviour in one place.
- `RequireSingle` gains typed `AmbiguousCandidate` lists (it throws message text only today).

## Execution rules

Run mode: Batched - 15 steps over 5 projects.

Overlap: starts only after the result envelope plan finishes (D23). Before Step F1, re-check every line
number below with `Search`; they were read on 2026-12-08 in a tree with uncommitted edits.

- Tests assert `ToolErrorCode` and `StructuredDetail`, never message text (`MessageTextRatchetTests`).
- Each behaviour step adds its own test file in `RoslynSentinel.Tests.Resolution`.
- The empty-candidate-list route stays: `RemoveMemberAsync` needs `null`, not NotFound, to reach type deletion.
- `StaticConversionEngine` and `DeclarationModifierEngine` change in one commit.

| Step | Slice | Lane | Effort |
| --- | --- | --- | --- |
| F1 | widen `BuildDeclarationCandidates` | implementer D0 | S |
| F2 | split tool-naming builders out | implementer-senior | M |
| F3 | move both helpers to `Engines.Core` | implementer-sweep S3 | S |
| F4 | new test project | implementer D1 | S |
| F5 | shared ambiguity corpus | test-writer | M |
| F6 | exact container matcher | implementer-senior | M |
| F7 | enum probe takes the container | implementer D1 | S |
| F8 | Member replace and remove strict | implementer-senior | M |
| F9 | Member view and ReadFile strict | implementer-senior | M |
| F10 | summary comments strict | implementer D1 | S |
| F11 | modifiers, attributes, signature edits | implementer D1, two slices | M |
| F12 | async engines' container filter strict | implementer-senior | M |
| F13 | selectors for tools that lack them | not yet written | - |
| F14 | remove the interface preference | implementer-senior | M |
| F15 | read-side preferences and cleanup | implementer-senior | M |

Pairs: F4 with F2 (disjoint projects); F7 with F10; F11 with F12. Everything else is sequential.

## Steps

### Step F1 - widen BuildDeclarationCandidates
- Files: `RoslynSentinel.Engines.Basic/SyntaxTargetResolver.cs`
- Depends on: none
- Effect: text-neutral
- Change: make `internal BuildDeclarationCandidates` public (called at `SymbolNavigationEngine.cs:1685,2070`).
- Done when: Build 0 errors.
- Defaults: unspecified behaviour is a RESCOPE.

### Step F2 - split the tool-naming builders out
- Files: `SyntaxTargetResolver.cs`, `RoslynSentinel.Engines.Basic/SyntaxTargetMessages.cs` (new), callers
  `MemberEditEngine.cs`, `SymbolNavigationEngine.cs`,
  `RoslynSentinel.Services.Basic/Navigation/WorkspaceReadNavigationService.cs`, and tests
  `GenericContainerNameTests`, `OverloadAmbiguityHintTests`, `PathCaseCallerSuppliedTests`
- Depends on: F1
- Effect: text-neutral
- Change: move `BuildContainerNotFoundMessage` (both), `BuildContainerNotFoundMessageAsync`,
  `BuildContainerMissDetailAsync`, `BuildContainerMissDetailCore`, `BuildOverloadHintForCandidates` and
  `DeclarationLine` to `SyntaxTargetMessages` with `MoveMember`. 8 production and 18 test sites.
- Done when: Build 0 errors; those three test classes pass.
- Defaults: `MoveMember` was not probed on this set; if it refuses, add to the new class, repoint callers, then
  remove the old members. Report the refusal as a `TOOL-GAP:`.

### Step F3 - move the helpers to Engines.Core
- Files: `RoslynSentinel.Common/NameTargetLookup.cs` and `SyntaxTargetResolver.cs` to
  `RoslynSentinel.Engines.Core/Resolution/`; `docs/known-services-namespace-users.txt` (remove both entries);
  `docs/known-common-root-namespace-files.txt` (remove `NameTargetLookup`);
  `docs/current/references/reference_architecture_map.md`, `reference_common_family_map.md`,
  `reference_not_found_error_inventory.md`
- Depends on: F2
- Effect: text-neutral
- Change: `MoveFile(namespaceHandling: update, addProjectReferences: true)`; first remove `NameTargetLookup`'s
  Services `using` and its XML `cref`. Dry run before F2 (2026-12-08): 36 files, 120 references for
  `NameTargetLookup`.
- Done when: Build 0 errors; Layering, CommonFamilyNamespace, ErrorPolicyKind, FirstMatch and ToolHint
  ratchets and `NameTargetLookupTests` pass.
- Defaults: baseline files are updated by hand only for the moved entries.

### Step F4 - new test project
- Files: `RoslynSentinel.Tests.Resolution/` (new): csproj copied in shape from
  `RoslynSentinel.Tests.Engines.Advanced.csproj`, `AssemblyInfo.cs`, `LeakDetectorSetUp.cs`, one smoke test;
  `RoslynSentinel.slnx`; `docs/generated/architecture_projects.md` via `scripts/Generate-ArchitectureMap.ps1`
- Depends on: none
- Effect: text-neutral
- Change: references Common, Engines.Core, Engines.Basic, Engines.Advanced, `RoslynSentinel.Tests`,
  Tests.Support.Basic. Namespace starts with the project name.
- Done when: Build 0 errors; smoke test, `TestNamespaceRatchetTests`, `ArchitectureDocFreshness` pass.
- Defaults: check the new paths are not git-ignored.

### Step F5 - shared ambiguity corpus
- Files: `RoslynSentinel.Tests.Resolution/Corpus/AmbiguityCorpus.cs` (new),
  `ResolverAdapters.cs` (new), `ResolverConformanceTests.cs` (new)
- Depends on: F3, F4
- Effect: text-neutral
- Change: corpus source built with `TestSolutionBuilder.CreateSolution(root, TestProjectSpec...)` covering
  every D7 case; each case states selector input and expected outcome (symbol, NotFound, Ambiguous with
  exactly these candidates); one adapter per resolver entry point. Only cases that pass today.
- Done when: the new project passes.
- Defaults: a case that fails today is listed in the report for the step that fixes it, not committed red.

### Step F6 - exact container matcher (D9, D29)
- Files: `Engines.Core/Resolution/SyntaxTargetResolver.cs`, `MemberNotFoundDetail`, `SnippetSymbolLocator.cs`,
  `WorkspaceReadNavigationService.cs` (`:355`), `SymbolNavigationEngine.cs` (`:1732`, `:2114`),
  `GenericContainerNameTests`, `ContainerMatchingTests.cs` (new)
- Depends on: F5
- Effect: behaviour-changing: a wrong-case or wrong-qualifier container is NotFound.
- Change: `ContainingTypeMatches` and `CandidateMatchesContainer` match every given segment case-sensitively
  against the declaring chain; a partial suffix is allowed; generic arguments stay optional; for a type
  target the namespace counts as container.
- Tests: `ContainerMatchingTests`: `WrongQualifier_IsNotFound`, `WrongCase_IsNotFound`,
  `PartialSuffix_Resolves`, `NamespaceContainer_PicksTheType`.
- Done when: Build 0 errors; `ContainerMatchingTests`, `GenericContainerNameTests`, `ReadFileTests`,
  `GetMethodSourceTests` pass.
- Defaults: tests asserting last-segment or case-insensitive matches are inverted.

### Step F7 - enum probe takes the container
- Files: `SymbolNavigationEngine.cs` (`TryGetEnumMemberContainerNameAsync`, about `:2885`),
  `RefactoringStructuralService.cs` (`:723`, `:823`), `EnumMemberTargetTests.cs` (new)
- Depends on: F6
- Effect: behaviour-changing: replace and remove no longer cross between an enum and a class member.
- Change: pass `containerName` to the probe; an ambiguity propagates instead of becoming null.
- Tests: `WrongContainer_WritesNothing`, `EnumAndClassMemberSameName_IsAmbiguous`.
- Done when: Build 0 errors; `EnumMemberTargetTests` passes. Remove the TODO at the probe.

### Step F8 - Member replace and remove strict (D22: old steps 5c, 5d)
- Files: `MemberEditEngine.cs` (`:426-431`, `:764`, `:870-876`, `:920-927`, `:961`),
  `MemberEditEffectFacts.cs` (`:51`), `RefactoringStructuralService.cs` (remove precheck passes
  `containerName`), `MemberRefactoringTests`, `MemberOutcomeFollowsCauseTests`
- Depends on: F6
- Effect: behaviour-changing: a container matching nothing refuses, also with one candidate.
- Change: use `FilterByContainingTypeStrict`; refusal built with `BuildContainerMissDetailAsync`, retry call
  from `ToolCallHint.Call`.
- Tests: `MemberRemoveContainerTests` (new): `Replace_WrongContainer_WritesNothing`,
  `Remove_WrongContainer_WritesNothing`, `Remove_TopLevelType_StillDeletes`.
- Done when: Build 0 errors; those three classes pass.

### Step F9 - Member view and ReadFile strict (old step 5e)
- Files: `SymbolNavigationEngine.cs` (`:3087-3145`), `RefactoringStructuralService.cs` (`:693`),
  `MemberRefactoringTests` (`:297` inverts), `MemberNotFoundDetailTests`
- Depends on: F8
- Effect: behaviour-changing: `preferredTarget: class` and the type fallback check the container.
- Done when: Build 0 errors; those classes and `ReadFileTests` pass.

### Step F10 - summary comments strict (old steps 5f, 5g)
- Files: `BasicRefactoringEngine.cs` (`:1314`, `:1460`, `:1505`), `BasicRefactoringTests`
- Depends on: F6
- Effect: behaviour-changing as above. `CommentingEngine` already passes a matching name; no change there.
- Done when: Build 0 errors; `BasicRefactoringTests` passes.

### Step F11 - modifiers, attributes, signature edits (with D15)
- Files, slice 1: `DeclarationModifierEngine.cs` (7 sites), `StaticConversionEngine.cs` (1), one test file.
  Slice 2: `SignatureEditEngine.cs` (5 sites), one test file.
- Depends on: F6
- Effect: behaviour-changing: strict container; attribute edits no longer prefer a type over its constructor.
- Tests: `ModifierTargetTests` (new): `WrongContainer_IsNotFound`, `TypeAndConstructor_IsAmbiguous`.
- Done when: Build 0 errors; the new tests and `DeclarationModifierTests` pass.

### Step F12 - async engines' container filter strict
- Files: `AsyncOptimizationEngine.cs` (`NarrowByContainingType` and its 6 sites), `AsyncBatchEngine.cs` (4),
  their tests
- Depends on: F6
- Effect: behaviour-changing: an unmatched `callerContainingType` selects nothing and is reported per item.
- Done when: Build 0 errors; `AsyncOptimizationRegressionTests`, `FlagMigrationCandidateTests` pass.
- Defaults: a caller that does not handle an empty result is fixed in this step.

### Step F13 - selectors for tools that lack them (D24)
Inventory (2026-12-08, from source): 46 member lookups; 10 unreachable, 6 already selectable, 16 expose
selectors but do not pass them down, 5 expose none, 9 are asyncify paths. No tool gaining a parameter is on
the core surface, so the schema budget cost is 0 (headroom 736, `.roslynsentinel/schema-sizes`, 2026-12-08).
New engine parameters are appended after `cancellationToken`. Reuse `ToolParams.ContextSnippet`,
`LineBefore`, `LineAfter`. `CodeTransformTools.cs` slices run in sequence. Tool-level tests stay in the
existing tool test projects. All slices: implementer D1; Done when: Build 0 errors and the named tests pass;
Defaults: unspecified behaviour is a RESCOPE.

| Slice | Files | Change | Tests | Effect |
| --- | --- | --- | --- | --- |
| F13.0 (after F3) | `NameTargetLookup.cs`, `NameTargetLookupTests` | selector-aware `RequireSingle` overload (snippet, lineBefore, lineAfter) | `NameTargetLookupTests` | text-neutral |
| F13.1 | `ThreadSafetyEngine.cs` (`:35`,`:122`), `SyntaxUpgradeEngine.cs` (`:129`,`:691`), `CodeTransformTools.cs` | pass the tool's selectors down | `ThreadSafetyEngineMissTests`, `SyntaxUpgradeEngineMissTests` | behaviour: selectors take effect |
| F13.2 | `StaticConversionEngine.cs` (`:147`), `BasicRefactoringEngine.cs` (`:1778`), `CodeTransformTools.cs` | same | F13.7 | same |
| F13.3 | `LogicOptimizationEngine.cs` (`:68`,`:727`,`:762`,`:1144`), `CodeTransformTools.cs` | same | F13.7 | same |
| F13.4 | `AsyncOptimizationEngine.cs` (`:71`,`:144`,`:1112`,`:1703`), `CodeTransformTools.cs` | same | F13.7 | same |
| F13.5 | `AdvancedStructuralEngine.cs` (`:570`), `CodeStyleEngine.cs` (`:91`), `CodeTransformTools.cs` | same | F13.7 | same |
| F13.6 | `OutParamRefactoringEngine.cs` (`:81`), `CodeTransformTools.cs` | same | F13.7 | same |
| F13.7 (test-writer) | `RoslynSentinel.Tests.Server/CodeTransformSelectorTests.cs` (new) | one selector case per transform | itself | text-neutral |
| F13.8 | `AsyncifyTools.cs`, `AsyncBatchEngine.cs` | pass the bound containing type on handler paths | asyncify tests | text-neutral; check `ResolveCandidateContainingTypesAsync` visibility |
| F13.9 | `ScanTools.cs`, `AntiPatternEngine.cs` (`:2736`), `ScanToolsFailureTests` | `AnalyzeMethod` gains the three selectors; `BasicRefactoringEngine.cs` (`:1034`,`:1076`) stops falling back when the snippet does not resolve (D11) | `AmbiguousNameTargetToolTests` | behaviour |
| F13.10 | `QualityTools.cs`, `TestingEngine.cs` (`:61`), test | `GetMethodComplexity` gains the three selectors | `AmbiguousNameTargetToolTests` | behaviour |
| F13.11 | `Common/BatchTypes.cs`, `AsyncifyTools.cs`, `SentinelAsyncifyToolsTests` | `BatchTarget` gains `ContainingType` (bridge targets), matched with the F6 matcher | that class | behaviour |
| F13.12 | `Common/BatchTypes.cs`, `AsyncifyTools.cs`, `AsyncOptimizationEngine.cs` | `FlagCandidateTarget` gains `ContainingType`; tests follow in a separate slice | asyncify tests | behaviour |

F13.9 touches `BasicRefactoringEngine.cs` as a fourth file: split the fallback removal into its own slice.

### Step F14 - no interface preference (D10, D30), typed candidates
- Files: `Engines.Core/Resolution/NameTargetLookup.cs`, `SyntaxTargetResolver.cs`
  (`PreferNonInterfaceMember`, 22 sites; overload key), `NameTargetLookupTests`, `AmbiguousNameTargetTests`,
  `BugFixTests`
- Depends on: F13
- Effect: behaviour-changing: unrelated or unnamed same-named declarations are Ambiguous with candidates.
- Change: remove the interface collapse; `RequireSingle` throws with `AmbiguousCandidate` lists. The only
  family operation (D30) is `IntroduceParameterObject`, which builds its own set and needs no collapse.
  `ChangeSignature` on a family: see Q25.
- Tests: `PreferenceTests` (new): `InterfaceAndImplementation_IsAmbiguousWithBothContainers`,
  `IntroduceParameterObject_ChangesBoth`, `UnrelatedSameSignature_IsAmbiguous`. Revisit
  `AmbiguousNameTargetTests.cs:257`, `BugFixTests.cs:3289`, `GenericContainerNameTests.cs:242`.
- Done when: Build 0 errors; the four test classes pass.

### Step F15 - read-side preferences and cleanup
- Files: `SymbolNavigationEngine.cs` (`:1225-1230`, `:1668-1678`, `PreferClassMember` at `:1754`, `:1822`),
  `WorkspaceReadNavigationService.cs` (`:363-366`), tests; then remove `FilterByContainingType` and the
  `requireContainerMatch` flag
- Depends on: F9, F14
- Effect: behaviour-changing: caller search, call graph and GetMethodSource are Ambiguous where they picked.
- Done when: Build 0 errors; `BugFixTests`, `MemberRefactoringTests`, `GetMethodSourceTests` pass; no
  production reference to `FilterByContainingType` remains.
- Defaults: `PreferImplementableMember` (find implementations) is a family operation under D30 and stays.

## Out of scope

Wrong-target write paths and the fallback decisions D11-D21 (plan 2). The hidden `selectedHash`, remaining
read sites and the wider ratchet (plan 3).

## Risks and open decisions

- Q25: `ChangeSignature` must change an interface and its implementation together but refuses to
  (`SignatureEditEngine.cs`, after `:1055`); without the collapse a caller gets Ambiguous, retries and is then
  refused. Recommended: report that refusal directly for a family.
- `MoveMember` unprobed for F2 (fallback stated there).
- Whether strict `NarrowByContainingType` callers handle an empty result is unchecked (F12).
