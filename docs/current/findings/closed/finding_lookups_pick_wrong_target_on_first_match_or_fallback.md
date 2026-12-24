# Finding: symbol lookups can act on the wrong target through first-match picks and silent fallbacks

**Status:** CLOSED (closed in the 2026-12-24 doc cleanup). Resolver plans 1-5 are implemented; plan 5 is [plan_resolver_write_residue](../../plans/closed/plan_resolver_write_residue.md). The Advanced and Experimental picks are an approved exception (finding_write_capable_symbol_picks_remaining).

Earlier status: IN PROGRESS 2026-12-11. Resolver plans 1-4 are implemented (the four worst cases, the wrong-target write paths, narrowing parameters, the read side and a wider ratchet); the open Basic write-side picks wait for plan 5 (`plan_resolver_write_residue`, not written).

Parent plan: [plan_shared_symbol_resolver_refuses_wrong_targets](../../plans/plan_shared_symbol_resolver_refuses_wrong_targets.md)
(its "D6 check" says what is left). Closed plans: [1](../../plans/closed/plan_resolver_foundation.md),
[2](../../plans/closed/plan_resolver_writing_tools.md), [3](../../plans/closed/plan_resolver_selector_parameters.md),
[4](../../plans/closed/plan_resolver_reads_and_ratchet.md). Current baselined picks:
[finding_write_capable_symbol_picks_remaining](finding_write_capable_symbol_picks_remaining.md). The site list below is the
2026-12-08 audit as written; it was not re-checked site by site, so do not read a line there as still open.

## Context

An `InspectSymbol(aspect: blastRadius)` call on a positional record parameter line resolved the line's
type instead of the member (session `06e917d4`, 2026-12-08). A read-only audit of production lookups
followed (session `d2dfa314`).

Owner direction, 2026-12-08: one shared resolver is the standard for this repo. A resolver verifies the
hit matches what was asked, and returns an error instead of falling back or taking the first of several.

Three defects from the original call are fixed separately, not by this finding's recommendation:
blast-radius declared-name resolution, positional record properties in by-name lookups, and the
edit-effect note's type scoping.

## What is broken

About 65 reachable decision points can pick a wrong target, about 40 of which can write code, plus about
18 in engine methods with no production caller. Nothing was reproduced live. Line numbers are as of
2026-12-08 with other work in flight, so they may have shifted.

Paths: `Common\`, `Engines.Basic\` and so on mean `RoslynSentinel.<name>\`. W = can write, R = read-only.

### Worst cases (all write)

1. `Engines.Advanced\AdvancedStructuralEngine.cs:2247` InlineMethod: removal takes the first method
   with that name, including interface declarations that selection (:2087-2092) excluded. Verified.
2. `Engines.Basic\StructuralRefinementEngine.cs:~205` SafeDelete: the first candidate containing the
   snippet wins, so a snippet on a constructor selects the class. A single candidate ignores the snippet (:~192).
3. `Engines.Basic\MemberEditEngine.cs:425,428,764,869,875,925,960` Member replace/remove: a
   `containerName` that matches nothing is dropped, so a same-named member of another type is changed.
4. `Engines.Advanced\AdvancedStructuralEngine.cs:206,229` InlineClass: the target is the first other
   class in the source file, or the first class in the target file. Verified.

### Shared helpers

Caller counts come from text search.

| Flawed helper | Callers | Problem |
| --- | --- | --- |
| `Common\NameTargetLookup.cs:45` `RequireSingle` | 110 | An interface member plus one other same-named declaration returns `matches[0]` with no relation check; pinned by `NameTargetLookupTests.cs:40` |
| `SyntaxTargetResolver.ResolveBySnippetOrThrow:706`, `WithWarning:725` | 42, 3 | :787 picks the first (outer) candidate containing the snippet |
| `SyntaxTargetResolver.PreferNonInterfaceMember:93` | ~18 | Drops interface members with no relation check |
| `SyntaxTargetResolver.FilterByContainingType:110` | 15 | A container that matches nothing returns all candidates |
| `Engines.Advanced\AsyncOptimizationEngine.cs:1726` `NarrowByContainingType` | ~11 | Same widening |
| `Engines.Basic\SnippetSymbolLocator.cs:30-50` plain overload | part of ~7 | Fallback chain, no name check |
| `Common\ContextHelper.cs:40` `AdvanceToLastIdentifier` | 2 | Moves to a different identifier |

Helpers that already refuse correctly and can be the model: `Common\ProjectLookup.cs`,
`Common\DocumentLookup.cs`, `Engines.Core\SnippetMatching\SnippetLookup.cs:87` `ResolveOrThrow`,
`SnippetSymbolLocator.cs:123-168` (`expectedName` overload, the best model for verifying the hit),
`SyntaxTargetResolver.FilterByContainingTypeStrict:281`, GetMethodSource
(`Services.Basic\Navigation\WorkspaceReadNavigationService.cs:~420`). Caveat: `DocumentLookup` can
resolve a unique bare file name, or a missing path directly under the solution root, to a same-named
file elsewhere, including for writes.

### Sites by pattern

**Container ignored or widened**
- `MemberEditEngine.cs` lines above (W).
- `Engines.Basic\BasicRefactoringEngine.cs:1312,1458` summary add/remove (W), :1503 (R).
- `Services.Basic\Refactoring\RefactoringStructuralService.cs:693` Member view (R).
- `Engines.Basic\SymbolNavigationEngine.cs:~3090,~3135` (R).
- `AsyncOptimizationEngine.cs:3744-3754` an unmatched type removes flags from all same-named methods (W).
- `Engines.Advanced\CommentingEngine.cs:~721,~736-754` widens, then takes the first (W).

**Same-name collapse across unrelated types**
- `NameTargetLookup.cs:45` and `PreferNonInterfaceMember` (W).
- `SymbolNavigationEngine.cs:1517-1533` merges equal signatures, and all properties and fields, across
  classes, then takes the first at :1671 and :2078 (R, and the Member remove precheck).
- `RefactoringStructuralService.cs:804` omits `containerName` in that precheck.

**Snippet resolves to something never verified**
- `Engines.Basic\ImpactAnalyzer.cs:~54-72` (R; part of the separate fix).
- `SymbolNavigationEngine.cs:418-446` symbol info (R).
- `Engines.Basic\DiscoveryEngine.cs:~566` rename preview (R).
- `BasicRefactoringEngine.cs:1019,1061` the snippet overrides the method name (latent; only caller passes null).
- `SyntaxTargetResolver.cs:787`, `StructuralRefinementEngine.cs:~205` (W).
- Nearest expression or first literal: `BasicRefactoringEngine.cs:~845`, `AdvancedStructuralEngine.cs:~783`,
  `Engines.Basic\MsToolAugmentEngine.cs:~1132` (W).

**Re-find by simple name after resolving (W)**
- `MsToolAugmentEngine.cs:1874` (ExtractMethod), :1183.
- `Engines.Basic\MemberMoveEngine.cs:941`.
- `AdvancedStructuralEngine.cs:2247`.
- `AsyncOptimizationEngine.cs:2672`.

**First node of a kind, no selector (W)**
- `AdvancedStructuralEngine.cs:206,229,2392`.
- `Engines.Basic\SignatureEditEngine.cs:99,200` first constructor (:445 is the read variant).
- `Engines.Basic\DeclarationModifierEngine.cs:528,820` first of a repeated attribute.
- `StructuralRefinementEngine.cs:75`.
- On-demand experimental tools: `SyntaxUpgradeEngine.cs:134,472`, `Engines.Advanced\CodeStyleEngine.cs:183,195`,
  `Engines.Basic\ProjectStructureEngine.cs:41`, `AdvancedStructuralEngine.cs:74`,
  `Engines.Basic\ThreadSafetyEngine.cs:148`.

**First type with this name across projects**
- `SymbolNavigationEngine.cs:644,720,820,886,2240,3358,3511` (R).
- `Engines.Advanced\CodeGenerationEngine.cs:767` (W).
- `CloneDetectionEngine.cs:100`.

**Other**
- `SymbolNavigationEngine.cs:~1737,~2140` stop at the first matching file (R).
- `DiscoveryEngine.cs:678` can emit another overload's `DocCommentId`, which can feed rename or delete.
- `SymbolNavigationEngine.cs:~2398` variable trace takes the first, with a warning (R).
- `Engines.Advanced\PathDrivenTestEngine.cs:63` takes `methods[0]`.
- `AdvancedStructuralEngine.cs:~1307` defaults to the class (W).

**No production caller found, risky if wired up**
- `CodeHealingEngine.cs:85,164`; `AdvancedStructuralEngine.cs:342,354,370,429,448,465`;
  `LogicOptimizationEngine.cs:641,686,838,919,963`; `BasicRefactoringEngine.cs:712,758`;
  `DependencyInjectionEngine.cs:263`; `ControlFlowEngine.cs:~178,~273`; `SyntaxUpgradeEngine.cs:106`.

### Added by design grounding (2026-12-08, from source, not reproduced)

- Enum-member probe (`SymbolNavigationEngine.cs:~2900`): `containerName` is never passed
  (`RefactoringStructuralService.cs:723,823`), so Member replace/remove can act on `E.Name` when `C` was
  asked; with both and no selector its Ambiguous is swallowed and `C.Name` is edited (W). Probe re-read.
- `docCommentId` declared by two projects: `SemanticReplaceEngine.cs:56` (re-read) and
  `ConstructionReplacer.cs:506` take the first project (W). `NullForgivingRemover.cs:116`,
  `NamedArgumentsEngine.cs:218`, `ConstructionReplacer.cs:148` and `InvocationReplacer.cs:127` also rewrite
  the other project's same-id sites (W). `EditImpactAnalyzer.cs:291` can suggest the wrong rename.
- `FilterByContainingType` also skips narrowing with fewer than two candidates, so a lone member in the
  wrong type is accepted. `ContainingTypeMatches` compares only the last name segment, ignoring case.

### Evidence limits

- "Verified" above means re-read in the main session. The other entries come from the audit agent, which
  read the shared helpers and most sites.
- Judged partly or wholly from search previews: caller counts, the benign classification (about 750 of 800
  `First*`/`Last*`/`Single*` hits), "no production caller", and `SymbolNavigationEngine.cs:886,3511`,
  `SignatureEditEngine.cs:445`, `DeclarationModifierEngine.cs:528`, `MsToolAugmentEngine.cs:1183`,
  `SyntaxUpgradeEngine.cs:106`.
- Not checked: whether tools or services pre-validate input before the engine methods; first-hit loops,
  `Take(1)` and first-wins dictionaries; `Server.*`, `AgentLoop`, `Git`, `Rendering`, `Utilities`.
- No build or test run.

## Root cause

- Shared helpers widen or collapse the candidate set instead of refusing.
- Picks by node kind or position, where the caller has no parameter to choose.
- Targets re-found by simple name after they were already resolved.
- `FirstMatchRatchetTests` (34 keys, 40 picks) only catches `First`/`Single` with a lambda comparing a
  name-like member to a non-literal. It misses `.Where().First()`, bare `First()`, `[0]`, `??`, kind or
  line picks and loop breaks, and does not scan `Server.*` or `AgentLoop`.

## Why it matters

The caller gets a success result for a target it did not name, and for writing tools the wrong code is
changed. Compiler validation does not catch a wrong choice that still compiles.

## Recommendation

In order of leverage; none of these is planned yet.

1. **Strict container.** Finish Steps 5c-5g of
   [plan_unknown_parameter_rejection_reduction](../../plans/plan_unknown_parameter_rejection_reduction.md)
   (paused; they cite the old `MemberRefactoringEngine.cs`, and `MemberRefactoringTests.cs:297` pins the
   view fallback), or make `FilterByContainingType` strict. Pass the container into the Member remove precheck.
2. **Shared declaration chokepoint.** `RequireSingle`, `PreferNonInterfaceMember` and the overload key
   merge candidates only when semantically related; the snippet owner picks the innermost declaration;
   SafeDelete uses the same rule.
3. **Position and name picks.** Separate small slices for the kind picks, name re-finds and type-by-name sites.
4. **Enforcement.** Widen the ratchet with a baseline. A flat ban on `First*` is impractical at about 800 hits.

**Open decision.** These deliberate fallbacks conflict with "error instead". Recommended: make them errors
wherever the tool writes.

- Member replace and expression-body conversion write despite a mismatching snippet when there is one
  candidate, with a warning.
- A `docCommentId` with no parameter list auto-resolves a sole method.
- Bare file name resolution.
- Class over interface, and constructor over type.
- Adding a constructor parameter takes the first constructor.
- ReplaceRange: an ambiguous `lastLineText` takes the first match after the first anchor and says so
  (`Services.Basic\FileEdits\WorkspaceFileEditService.cs:~2046`; documented as an owner rule).
- IntroduceParameterObject, variable trace, SyncTypeAndFilename and ExtractLocalVariable defaults.

**Prior work to read before planning**
- [plan_first_match_ambiguity_audit](../../plans/closed/plan_first_match_ambiguity_audit.md): shipped
  2026-10-25; left container widening, untriaged ratchet rows and 5 async re-finds.
- [proposal_universal_symbol_resolver](../../proposals/proposal_universal_symbol_resolver.md): a candidate
  query must not throw on zero matches; an earlier attempt broke the member-then-type fallback and was reverted.
- `plans/plan_ambiguity_selected_hash.md` (draft, nothing built), `plans/plan_central_engine_throw_and_lookup_helpers.md`
  (parked), `plans/closed/plan_error_codes_follow_cause.md` (closed).
