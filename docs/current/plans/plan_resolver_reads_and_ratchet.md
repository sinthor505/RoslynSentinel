# Plan: resolver plan 4 - read-side lookups refuse wrong or ambiguous targets, type lookups take a container, and the ratchet catches pick patterns

**Status:** DRAFT 2026-12-10. plan-design phase 8: first readiness review returned "not ready"; resolutions are in "Review amendments" (they override the steps and are not yet folded in or re-reviewed). Decisions Q1-Q15 are assumed (recommended option) and await owner review.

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
  plus `CloneDetectionEngine.cs:100` and `CodeGenerationEngine.cs:765` (writes). A dotted type name silently finds nothing.
- `Search(references/callers)` gets the most recorded Ambiguous results (93 distinct cases in plan 3's probe P2) and has no way to
  name an overload; it ignores `symbolKind`.

## Decision

Inherited: parent D1-D38; plan 3 Q1 (no lookup facts or renderer; D25 stays with roadmap Phase 5), Q3 (delete
`PreferNonInterfaceMember`, `FilterByContainingType`, `requireContainerMatch`; keep `RequireSinglePreferringInterfacePair` and
`ResolveBySnippetTrustingSingleCandidate`), Q9 (narrowing parameters, no hash).

This plan's decisions. All were taken as the recommended option while the owner was away (2026-12-10) and are open to change on
review.

- **Q1: usage search follows D10 in both the file-scoped and by-name paths.** Distinct declared symbols are Ambiguous, including an
  interface member and its implementer; partial parts are one symbol. The `containingType` retry narrows.
- **Q2: a type name that also matches its own constructors resolves to the type** in all three usage modes (today file-scoped caller
  search picks the constructor). A signature or `symbolKind: method` selects a constructor.
- **Q3: `GetMethodSource` loses the case-insensitive fallbacks and the interface-yields-to-implementation rule;** the local-function
  fallback stays (an exact name of a different declaration kind), refusing several.
- **Q4: symbol info and blast radius refuse a multi-identifier snippet.** The last-identifier fallback runs only when the snippet span
  holds one distinct identifier; blast radius loses its walk up to the enclosing declaration.
- **Q5: variable trace uses the exact line.** Declarators and parameters on that line: one traces, several are Ambiguous, none is
  NotFound listing the lines that declare the name (no 5-line widening).
- **Q6: a bare type name means the non-generic type when one exists** (C# meaning); `Foo<T>` selects arity 1; a dotted type name is
  split into container and name.
- **Q7: usage target resolution moves to one class first** (text-neutral), so each rule is written once.
- **Q8: the ratchet is a syntax rule with a shrink-only baseline file.** Excluded: ancestor chains, `Locations`, position lambdas.
  **Exception to D6 criterion 3:** first-hit `foreach` loops and `??` fallbacks stay undetected.
- **Q9: write-capable picks outside this plan are recorded as the approved exception to D6 criterion 2.** The ratchet baseline holds
  them and Step 13 lists the write-capable ones in a finding. No further fix steps here.
- **Q10: the signature and `symbolKind` narrowing apply to `references`, `callers` and `implementations`** (one code path), so
  `FindReferences` accepts the signature too.
- **Q11: the `Member(remove)` precheck searches from the declaration the removal resolved,** not by name again.
- **Q12: the constructor view is in scope:** static constructors are skipped and several instance constructors are Ambiguous (D16).
- **Q13: one plan.** No part depends on another part's measured result.
- **Q14: usage-search candidates are not filtered by `includeTests`** (it keeps filtering results only), so a test fake can make a
  name Ambiguous.
- **Q15: the call graph applies D10;** a callee that does not bind to exactly one symbol is left out.
- **Implementations mode keeps its eligibility filter** (`PreferImplementableMember`, renamed): a member that cannot have
  implementations is not a candidate while an eligible one exists. This is a kind check, not a preference (part of Q1).
- **No selector eval or live run here** (parent D27).

## Current design

Built: `UsageTargetResolver` (one place for usage-target resolution) with strict D9/D10 rules, signature and `symbolKind`
narrowing; strict member reads and call graph; one `TypeNameLookup` for type-by-name with `containerName` on
`QuerySymbolRelationships` and `GetTypeInfo`; strict variable trace, symbol info, blast radius, rename preview, attribute row ids and
constructor view; helper deletion; a wider ratchet.
Left out: D3 and D32; new selectors on other tools; the 42 callers of `RequireSinglePreferringInterfacePair` (kept helper);
`symbolKind` on `FindReferences`; foreach, pattern and `out var` variables in the trace.
Simplest version (checklist item 7): patch the two resolution branches in place. Rejected: every rule would be written twice in a
3839-line class; the extraction is the enabling step.
Exceptions: Q8 and Q9.

## Execution rules

Run mode: Batched (fourteen steps; most edit `SymbolNavigationEngine.cs`, so they run in order).

Baseline: 0 failing tests at plan 3's closing commit; Step 1 starts from a clean tree and records the hash. Compare build warnings
with `docs/known-build-warnings.*.txt`. Tool-surface goldens go red when Step 3 or Step 10 changes a description and stay red until
Step 14; that is not a regression.

Overlap: `plan_unknown_parameter_rejection_reduction` (IN PROGRESS) names `WorkspaceReadNavigationService.cs`; re-check `Git(status)`
and its Status line before Step 6. Re-run `ListAgents` at the start.

Tool authoring rules for every step that changes an error, hint or not-found text: no raw exception text or internal paths in a
`ResultError`; a not-found rules out scope, name-shape, container and kind mistakes before claiming absence, states what was searched
and names the next call; text carries facts and options only, never policy; hand-written tool-call strings use
`ToolCallHint.Call/Next`. Ambiguous errors carry `AmbiguousCandidate` rows and each names the `containerName`/`containingType` that
selects it.

Steps 1-14 use line numbers from `f6670a40`; find members by name.

| Step | Files | Edits | Projects | Lane |
| --- | --- | --- | --- | --- |
| 1 | 2 (`SymbolNavigationEngine.cs`, `UsageTargetResolver.cs` new) | large move | 1 | implementer-senior |
| 2 | resolver plus pinned tests and a corpus adapter (about 5) | about 25 | 4 | implementer-senior |
| 3 | 3 | about 12 | 3 | implementer |
| 4 | 2 | about 6 | 2 | implementer |
| 5 | engine, resolver, 2 service callers, 4 test files | about 30 | 5 | implementer-senior |
| 6 | 2 | about 10 | 2 | implementer |
| 7 | 2 | about 10 | 2 | implementer |
| 8 | 2 (new helper, new tests) | about 15 | 2 | implementer |
| 9 | 3 | about 12 | 2 | implementer |
| 10 | 4 plus tests | about 15 | 3 | implementer-senior |
| 11 | 2 | about 8 | 2 | implementer |
| 12 | 5 plus tests | about 20 | 3 | implementer-senior |
| 13 | ratchet test, baseline file, finding | about 10 | 1 | implementer-senior |
| 14 | goldens, docs | n/a | n/a | main session |

Pairs (disjoint files, one build at a time): Steps 6 and 8; Steps 7 and 8; Step 3 and 8.

## Steps

### Step 1 - move usage target resolution into UsageTargetResolver
- Files: `RoslynSentinel.Engines.Basic/SymbolNavigationEngine.cs`, `RoslynSentinel.Engines.Basic/UsageTargetResolver.cs` (new)
- Depends on: none
- Lane: implementer-senior
- Effect: text-neutral (same results, same message text)
- Change: the target-resolution halves of `FindCallersWithTargetAsync` (from the solution fetch to just before
  `SymbolFinder.FindReferencesAsync`) and `FindImplementationsForMemberAsync` (about `:1945` to the same point) move into one
  `internal` class `UsageTargetResolver`. Its request is a record `UsageTargetQuery(string? FilePath, string SymbolName, string?
  ContextSnippet, string? LineBefore, string? LineAfter, string? ContainingType, UsageTargetPurpose Purpose)` and its result a record
  `UsageTarget(ISymbol? Symbol, Solution Solution, ...)` carrying what the callers read afterwards (including the implementations
  branch's `scopedResolutionFailure`). NEW-DTO: both are in-process boundary types that replace seven loose parameters and a tuple; no
  existing record carries them. `Purpose` is `Callers` or `Implementations` and keeps today's differences (preference function,
  message prefix, next-call text). Private helpers used only by resolution move with it; shared ones become `internal static`. The
  type-name fallback at about `:2240` looks unreachable: delete it, and RESCOPE if any test turns red.
- Done when: `Build` 0 errors; the dispatcher runs `Tests.Engines.Basic`, `Tests.Engines.Advanced` and `Tests.Tools.Basic`: all green;
  keys in `docs/known-long-message-pins.txt` that name moved members are re-keyed, not re-worded.
- Defaults: no rule changes; anything that cannot move without changing behaviour is a RESCOPE.
- Effort: M

### Step 2 - usage search refuses what D9 and D10 call ambiguous
- Files: `UsageTargetResolver.cs`, `RoslynSentinel.Tests.Engines.Advanced/BugFixTests.cs`,
  `RoslynSentinel.Tests.Engines.Basic/MemberRefactoringTests.cs`, `RoslynSentinel.Tests.Resolution/Corpus/ResolverAdapters.cs`
- Depends on: 1
- Lane: implementer-senior
- Effect: behaviour-changing: searches that silently picked one of several now return Ambiguous with candidates.
- Change:
  - File-scoped: remove the class-member preference set and the overload-key collapse. Candidates are distinct by declared symbol
    (`SymbolEqualityComparer`, a partial method's parts as one). A type plus its own constructors is the type (Q2), through the same
    `SplitTypeAndMemberMatches`/`ResolveTypeNameMatch` pair the by-name path uses.
  - Implementations purpose: keep the eligibility filter (rename `PreferImplementableMember` to `EligibleForImplementations`); keep
    the interface-member-over-positional-parameter rule only if it is the same eligibility rule, otherwise Ambiguous.
  - By name, callers purpose: remove `PreferClassMember` (delete the method).
  - By-name `containingType`: match with `SyntaxTargetResolver.ContainerMatches(symbol, containingType)` (exact chain, D9), not
    `ContainingType.Name`.
  - By name with a snippet: try every candidate document; distinct resolved symbols are Ambiguous.
  - Fix the XML doc of `FindCallersAsync` (it says all candidate locations are searched).
  - Corpus: add a `UsageTargetAsync` adapter (file-scoped and by-name) and mark which cases apply (parent D7).
  - Flip the pinned tests that assert preference (`BugFixTests` about `:1350-1400` and `:1484-1520`,
    `MemberRefactoringTests.FindImplementations_InterfaceAndImplementerSameSignatureNoSnippet_DoesNotThrow` where the new rule
    changes it).
- Done when: `Build` 0 errors; the Step 2 tests and the corpus pass.
- Defaults: a pinned test that fails for a reason not listed here is a RESCOPE, not an edit.
- Effort: M

### Step 3 - usage search takes a signature in the name and honours symbolKind
- Files: `UsageTargetResolver.cs`, `RoslynSentinel.Services.Basic/Navigation/SymbolRelationshipService.cs`,
  `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs`
- Depends on: 2
- Lane: implementer
- Effect: behaviour-changing: `Search(mode: callers, query: "Run(int)")` selects that overload; `symbolKind` filters usage modes.
- Change:
  - `SymbolRelationshipService.FindReferences`: `MemberSelection.TrySplitSignature(symbolName, out var bareName)` at the top; pass the
    bare name on, plus `signatureEntry` and `symbolKind` into `UsageTargetQuery`. `DispatchSearch` passes `symbolKind` and uses the
    bare name for `AddZeroHitEvidence`; delete the "symbolKind is ignored" note.
  - Resolver: with a signature, keep candidates whose `DeclaringSyntaxReferences` contain a `BaseMethodDeclarationSyntax` that
    `MemberSelection.MatchesSignature` accepts, and skip type folding (so `Foo(int)` is that constructor). With `symbolKind`, filter by
    the same mapping `Search(mode: symbol)` uses (read it; `method` includes constructors; `property` includes positional record
    properties). If a filter empties a non-empty set: NotFound listing the candidates with their signatures
    (`MemberSelection.SignatureEntryOf`) and kinds, and a retry built with `ToolCallHint.Call`.
  - An overload Ambiguous also offers the signature retry when the signature is unique among the candidates.
  - `Search` `query` description: append `references/callers/implementations: Run(int) selects an overload.` Headroom is 292
    characters (claude-lean 50708 of 51000, `f6670a40`); record the new total.
- Done when: `Build` 0 errors; Step 3 tests and `ClaudeLeanSchemaBudgetTests` pass.
- Defaults: a bare name and `symbolKind: any` behave as after Step 2; if the total exceeds 51000, shorten the sentence before raising.
- Effort: M

### Step 4 - Member(remove) precheck searches from the resolved declaration
- Files: `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs`, `SymbolNavigationEngine.cs`
- Depends on: 2
- Lane: implementer
- Effect: behaviour-changing: the precheck can no longer count usages of a different symbol or refuse as Ambiguous after the target
  resolved.
- Change: add engine members that take the declared symbol of `removalNode` (field: its variable declarator; positional parameter:
  the property) and run the same reference and implementation search; `MemberRemoveAsync` uses them instead of the two by-name calls
  (about `:840-841`). The refusal text is unchanged.
- Done when: `Build` 0 errors; `MemberRemoveTests`, `MemberTargetToolTests` and the Step 4 test pass.
- Defaults: if the symbol cannot be obtained from the node, keep refusing (report "precheck could not resolve the declaration"), never
  skip the check.
- Effort: S

### Step 5 - member view and ReadFile are strict; delete the lenient helpers
- Files: `SymbolNavigationEngine.cs`, `RoslynSentinel.Engines.Core/Resolution/SyntaxTargetResolver.cs`, the two callers
  (`RefactoringStructuralService.cs` about `:721`, `WorkspaceFileEditService.cs` about `:876`), tests (`MemberRefactoringTests.cs`,
  `MemberNotFoundDetailTests.cs`, `GenericContainerNameTests.cs`, `OverloadAmbiguityHintTests.cs`, `ResolverAdapters.cs`)
- Depends on: 2
- Lane: implementer-senior
- Effect: behaviour-changing: `Member(view)` and `ReadFile(memberName)` return Ambiguous for an interface member plus a class member.
- Change: `GetMemberSourceAsync` drops `PreferNonInterfaceMember`, the `requireContainerMatch` parameter (always strict) and every
  `FilterByContainingType` call (use `FilterByContainingTypeStrict`); several local functions of one name are Ambiguous. Delete
  `PreferNonInterfaceMember` and `FilterByContainingType` and their tests; `RequireSingle` stays the final check. The constructor
  default (D14) stays.
- Done when: `Build` 0 errors; the listed test classes pass; `Search(mode: text, query: "PreferNonInterfaceMember|requireContainerMatch")`
  finds nothing in non-doc files.
- Defaults: `MemberRefactoringTests` cases that pin "container names the type itself" stay green unchanged.
- Effort: M

### Step 6 - GetMethodSource stops preferring and widening
- Files: `RoslynSentinel.Services.Basic/Navigation/WorkspaceReadNavigationService.cs`,
  `RoslynSentinel.Tests.Tools.Basic/GetMethodSourceTests.cs`
- Depends on: none (pairs with Step 8)
- Lane: implementer
- Effect: behaviour-changing: wrong case is MethodNotFound; interface plus implementation is Ambiguous.
- Change: remove the case-insensitive member and local-function fallbacks (about `:401`, `:1798`) and the interface-yield rule
  (about `:411`). The not-found lists a case-only near match as a candidate with a retry call. Update the tests about `:229`, `:445`,
  `:780`.
- Done when: `Build` 0 errors; `GetMethodSourceTests` pass.
- Defaults: the local-function fallback and the signature rules of plan 3 are unchanged.
- Effort: S

### Step 7 - call graph refuses instead of preferring
- Files: `SymbolNavigationEngine.cs`, `RoslynSentinel.Tests.Engines.Advanced/BugFixTests.cs`
- Depends on: 2
- Lane: implementer
- Effect: behaviour-changing: `GetCallGraph` is Ambiguous for an interface plus class pair without a snippet.
- Change: `ResolveCallGraphMethod` (about `:1200`) drops the class-over-interface preference and calls `NameTargetLookup.RequireSingle`
  (its `AntiPatternEngine` caller gets the same rule). `BuildCallGraphNodeAsync` uses `Symbol`, else `CandidateSymbols` only when it
  holds exactly one. Update tests about `:1302-1390`.
- Done when: `Build` 0 errors; the call-graph tests pass.
- Defaults: other `RequireSinglePreferringInterfacePair` callers are untouched.
- Effort: S

### Step 8 - one lookup for "the type named X"
- Files: `RoslynSentinel.Engines.Core/Resolution/TypeNameLookup.cs` (new),
  `RoslynSentinel.Tests.Resolution/TypeNameLookupTests.cs` (new)
- Depends on: none
- Lane: implementer
- Effect: text-neutral (no callers yet)
- Change: `public static class TypeNameLookup` with a candidate query that never throws, and a `FindSingleAsync(solution, typeName,
  containerName, projectName, Func<INamedTypeSymbol,bool>? kind)` that returns null for none and throws
  `ToolAmbiguousMatchException` with `AmbiguousCandidate` rows (namespace and project in the signature text) for several.
  Rules: source declarations only; one declaration seen by several projects or frameworks counts once (key: file path and span);
  partial parts are one type; a dotted `typeName` is split at the last dot outside `<>` and the prefix is a container;
  `containerName` matches the containing-type chain or namespace (D29, via `ContainerMatches`); Q6 arity rule.
  Not reused: `NotFoundMemberInventory.FindContainerTypeAsync` is `internal` to `Common` and returns no candidates.
- Done when: `Build` 0 errors; `TypeNameLookupTests` pass.
- Defaults: a null or blank `containerName` or `projectName` does not filter.
- Effort: M

### Step 9 - the type-name picks use TypeNameLookup
- Files: `SymbolNavigationEngine.cs`, `RoslynSentinel.Engines.Advanced/CloneDetectionEngine.cs`,
  `RoslynSentinel.Engines.Advanced/CodeGenerationEngine.cs`
- Depends on: 2, 8
- Lane: implementer
- Effect: behaviour-changing: several same-named types are Ambiguous; a dotted name now resolves.
- Change: replace the picks in `FindAllImplementationsAsync`, `GetTypeMembersDetailAsync`, `VerifyInterfaceCompletenessAsync`,
  `FindExtensionMethodsAsync` (one lookup over the solution, replacing the per-project first hit; a metadata type name keeps today's
  name-string matching), `GetTypeHierarchyAsync`, `FindStructuralInterfaceMatchesAsync` (hint only: no result when several),
  `CloneDetectionEngine` and `CodeGenerationEngine` (derive generated names from `symbol.Name`). Add an optional `containerName`
  parameter to the four engine methods Step 10 forwards to.
- Done when: `Build` 0 errors; Step 9 tests pass.
- Defaults: a zero-match keeps each method's current empty or not-found result.
- Effort: M

### Step 10 - QuerySymbolRelationships and GetTypeInfo take containerName
- Files: `RoslynSentinel.Tools.Basic/SymbolRelationshipTools.cs`, `.../SymbolNavigationTools.cs`,
  `RoslynSentinel.Services.Basic/Navigation/SymbolRelationshipService.cs`, `.../SymbolNavigationService.cs`
- Depends on: 9
- Lane: implementer-senior
- Effect: behaviour-changing: an optional parameter on two non-lean tools (0 claude-lean characters).
- Change: `string? containerName = null` with `[Description(ToolParams.ContainerName)]` on both tools, forwarded to the engine. On
  `QuerySymbolRelationships` it applies to `implementorsOf` and `extensionsFor`; with another `searchKind` it is InvalidArgument naming
  those two. The broaden-on-empty pass keeps swallowing errors from the other kinds.
- Done when: `Build` 0 errors; Step 10 tests pass.
- Defaults: null behaves as today.
- Effort: S

### Step 11 - variable trace is strict (parent D19)
- Files: `SymbolNavigationEngine.cs`, `RoslynSentinel.Tests.Battery.Advanced/BatteryThirtyFiveTests.cs`
- Depends on: 2
- Lane: implementer
- Effect: behaviour-changing: Q5.
- Change: in `TraceVariableLifetimeAsync` (about `:2346`) collect declarators and same-line parameters named `variableName` on the exact
  line; one traces; several throw `ToolAmbiguousMatchException`; none throws `ToolNotFoundException` listing every line in the file
  that declares the name, each as an `AmbiguousCandidate`. Remove the 5-line widening and `declarators[0]` picks. Confirm the tool
  class maps `ToolException` to a structured error; add the mapping used by sibling tools if not.
- Done when: `Build` 0 errors; trace tests pass.
- Defaults: no support for foreach, pattern or `out var` variables (leave a `// TODO:` and an INBOX line).
- Effort: S

### Step 12 - snippet and row picks: symbol info, blast radius, rename preview, attribute rows, constructor view
- Files: `SnippetSymbolLocator.cs`, `SymbolNavigationEngine.cs`, `ImpactAnalyzer.cs`, `DiscoveryEngine.cs`,
  `SignatureEditEngine.cs` (all `RoslynSentinel.Engines.Basic`), tests
- Depends on: 2
- Lane: implementer-senior
- Effect: behaviour-changing.
- Change:
  - One shared method on `SnippetSymbolLocator` for symbol info and blast radius: declared name, else node at start, else the single
    distinct identifier in the span; several distinct identifiers throw `ToolAmbiguousMatchException` listing them. `ImpactAnalyzer`
    loses the ancestor walk (about `:63-69`); its NotFound branch covers null. Both callers keep their current error DTO shape, with
    `ErrorCode` Ambiguous.
  - `PreviewRenameImpact` (`DiscoveryEngine.cs` about `:566`): resolve with the `expectedName` overload of
    `FindSymbolAtSnippetAsync`; a mismatch is NotFound naming what the snippet resolved to; report the resolved symbol's name.
  - Attribute usage rows (about `:687`): fill `DocCommentId`, namespace and project only when exactly one symbol matches the row's
    location; otherwise leave them null.
  - `GetConstructorParametersAsync` (about `:501`): ignore static constructors; several instance constructors are Ambiguous listing
    each signature and the `GetMethodSource(methodName: "Type(int)")` call that reads one. Remove the INBOX line it closes.
- Done when: `Build` 0 errors; Step 12 tests pass.
- Defaults: `public void Foo()` and a usage snippet with one identifier behave as today.
- Effort: M

### Step 13 - the ratchet catches symbol picks
- Files: `RoslynSentinel.Tests.Engines.Basic/FirstMatchRatchetTests.cs`, `docs/known-symbol-picks.txt` (new),
  `docs/current/findings/finding_write_capable_symbol_picks_remaining.md` (new)
- Depends on: 1-12
- Lane: implementer-senior
- Effect: text-neutral (test only)
- Change: add test `SymbolPicks_AreOnlyInTheBaseline`, a syntax scan of every production project (including `Server.*`, `AgentLoop`,
  `Utilities.*`). It counts per `file::member`: `First*`, `Last*`, `[0]` or `ElementAt(0)` whose receiver chain text contains
  `OfType<..Syntax|..Symbol>`, `GetSymbolsWithName`, `GetMembers`, `GetTypeMembers`, `DescendantNodes`, `DescendantTokens`,
  `CandidateSymbols`, `DeclaringSyntaxReferences`, `GetTypeByMetadataName`, `LocateSymbol`, or an identifier ending in
  `matches`, `candidates`, `decls`, `declared`, `declarators` or `symbols` (any case); and every call to a `Prefer*` method,
  `RequireSinglePreferringInterfacePair` or `ResolveBySnippetTrustingSingleCandidate`. Excluded: chains through `Ancestors*`,
  `FirstAncestorOrSelf` or `.Parent`; chains through `Locations`; lambdas reading `Span`, `SpanStart`, `GetLocation` or
  `GetLineSpan`. The baseline file is shrink-only (a count above or below the file fails; the failure prints the new line). Also fix
  the existing test so `string.Equals(a, b)` inspects both arguments. The finding lists every baselined entry reachable from a writing
  tool, with the tool.
- Done when: both ratchet tests pass; temporarily adding a `.Where(..).First()` pick over `candidates` fails the new one.
- Defaults: the estimate is about 150-200 picks (sampled 2026-12-10); above 300, RESCOPE rather than baseline.
- Effort: M

### Step 14 - pins, docs, close
- Files: tool-surface goldens, `docs/current/references/reference_selector_gap_options.md`, the finding, the parent plan,
  `docs/current/TODO.md`
- Depends on: 1-13
- Lane: main session
- Effect: text-neutral
- Change: `.\scripts\Test-ClaudeLeanSurface.ps1`; regenerate goldens (plan 3, Step 11 commands) and check only `Search`,
  `QuerySymbolRelationships`, `GetTypeInfo` and `FindReferences` lines moved; update the selector-gap doc; finding Status; parent Progress
  and D6 check (including the Q8 and Q9 exceptions); full suite once.
- Done when: full suite 0 failed; `Build` 0 errors; plan IMPLEMENTED and closed.
- Defaults: a golden diff on another tool is a RESCOPE.
- Effort: S

## Review amendments

Readiness review of 2026-12-10 (fresh `explore-tier2`, source read only). Each item overrides the step it names. Next session: fold
them into the steps, then re-run the readiness gate with a fresh reviewer.

Changes to assumed decisions (owner to confirm):

- **Q5 (Step 11):** two hits on one line (two lambda parameters `x`) cannot be narrowed by line, so `TraceVariableLifetime` gains an
  optional `contextSnippet` (tool not claude-lean).
- **Q6 (Steps 8-10):** `global::Foo` selects the global-namespace type. `SyncInterface` and `Generate` have no `containerName`, so
  their candidates advertise the dotted-name form.
- **Q12 (Step 12):** a `contextSnippet` inside a constructor declaration selects that constructor for the view (today it selects only
  the class); otherwise several instance constructors are Ambiguous.
- **Q2 (Step 3):** `symbolKind: method` in the `Search(mode: symbol)` mapping excludes constructors (`SymbolNavigationEngine.cs:398`;
  `MatchesKindFilter` is private). Usage modes define their own mapping: `type` named types; `method` ordinary, explicit
  implementation and constructor; `property` including positional; `field`; `event`. A primary constructor cannot be selected by
  signature; the NotFound says so.

Step corrections:

- **Step 1:** add `FirstMatchRatchetTests.cs` (re-key the moved baseline entry). Contract: the resolver takes the workspace manager
  and the callable-tool predicate; `UsageTarget(ISymbol? Symbol, Solution Solution, string? ScopedResolutionFailure, bool
  FailureNamesCandidates)`. The resolver ends at the resolved symbol; eligibility checks stay in the engine. Record the call-site
  counts of `FindCallers*`/`FindImplementations*` first.
- **Step 2:** flip tests by name, including `FindCallersAsync_NoFilePath_ClassInSameFileAsInterface_StillResolves`; any pinned test
  asserting preference may be flipped and is named in the report. New tests go in `Tests.Engines.Basic/UsageTargetSearchTests.cs`
  through the public engine (the resolver is `internal`). The corpus test class is `ResolverConformanceTests`; add
  `AmbiguityCorpus.cs` and it to Files, with an optional per-adapter expected outcome on `AmbiguityCase`. File-scoped Ambiguous gets
  its own text offering `contextSnippet` (it must not say "across the solution" or ask for `filePath`; a public `M()` plus explicit
  `IFoo.M()` can only be split by snippet). The positional-parameter special case is dropped (eligibility covers it). With a
  snippet, one document resolving and another ambiguous is Ambiguous. Partial methods count once
  (`PartialDefinitionPart ?? symbol`). By-name candidates are de-duplicated by file path and span (linked and multi-targeted files).
- **Step 3:** also `SymbolNavigationEngine.cs` and a test file; `FindCallersWithTargetAsync` and `FindImplementationsForMemberAsync`
  gain `string? signatureEntry = null, SymbolKindFilter symbolKind = SymbolKindFilter.any`. Lane `implementer-senior`.
- **Step 4:** members `FindCallersOfDeclarationAsync(FilePathWrapper, TextSpan, CancellationToken)` and
  `FindImplementationsOfDeclarationAsync(...)`, same committed snapshot as the removal; event field uses the variable declarator;
  ineligible for implementations counts as zero. Add `MemberTargetToolTests.cs`. Write a case that fails first; if none can be
  built, drop this step (the interface-pair case already passes today).
- **Step 5:** also fix the comments naming the deleted helpers (`WorkspaceReadNavigationService.cs:411`,
  `SyntaxTargetResolver.cs:545`) and make the `ReadFile` ambiguity text offer `containerName`
  (`SymbolNavigationEngine.cs` about `:3166`).
- **Step 6:** `FindLocalFunctions` also feeds the not-found builder (`:159`); keep case-only suggestions there.
- **Step 8:** the arity rule applies after the container filter; a dotted prefix and `containerName` must both match; the first
  project in solution order survives de-duplication; candidate `Signature` is the fully qualified name.
- **Step 9:** add `CompilerErrorLookupHelper.cs` (about `:447-512`): pass full names instead of the last segment, handle Ambiguous
  per candidate so one clash does not empty the hint list, and test it.
- **Step 11:** keep the `DescribeVariableMiss` text and the tool's `GetFileOutline` hint for the no-declaration case; add
  `SymbolNavigationMissAdvancedTests.cs` and `AmbiguousNameTargetToolTests.cs`. Lane `implementer-senior`.
- **Step 12:** rename preview resolves a second time without the expected name only to word the mismatch (snippet path only).
  Blast radius lets the Ambiguous exception reach the tool boundary, as today. Shared method
  `SnippetSymbolLocator.ResolveForInspectionAsync(Document, contextSnippet, lineBefore, lineAfter, CancellationToken)`; "distinct
  identifier" means distinct identifier token texts fully inside the span. `SnippetPickTests` goes in `Tests.Engines.Basic`.
- **Step 13:** exact method names `First`, `FirstOrDefault`, `Last`, `LastOrDefault`, `ElementAt(0)`; baseline lines are
  `count<TAB>file::member`; the `string.Equals` fix may add in-code baseline entries (with reasons); prove detection with
  parse-snippet unit tests, not a temporary production edit.
- **Tests to add:** call-graph callee with two candidates (Q15); signature in `implementations` mode; two local functions of one
  name (Step 5); two same-named interfaces for `Generate` (the writing site).
- **Placement (checklist item 4):** edits to `SymbolNavigationEngine.cs` and `SignatureEditEngine.cs` after Step 1 change existing
  members in place; the new logic lives in `UsageTargetResolver`, `TypeNameLookup` and `SnippetSymbolLocator`.

## Test table

Fixtures are in-process (`FakeWorkspaceManager`, `TestSolutionBuilder`, `InMemoryWorkspace`). Asserts use `ErrorCode`,
`StructuredDetail` candidates, DTO fields and source text, never message wording.

| Step | Test (class.method) | Asserts |
| --- | --- | --- |
| 1 | existing usage-search tests | unchanged and green |
| 2 | `UsageTargetResolverTests.FileScoped_SameNameUnrelatedTypes_IsAmbiguous` | `Ambiguous`, 2 candidates (fails today) |
| 2 | `UsageTargetResolverTests.ByName_InterfaceAndImplementer_Callers_IsAmbiguous` | `Ambiguous` (fails today) |
| 2 | `UsageTargetResolverTests.ByName_InterfaceAndImplementer_Implementations_Resolves` | resolves the interface member |
| 2 | `UsageTargetResolverTests.ByName_DottedContainer_ExactChain` | named type's member; wrong namespace NotFound |
| 2 | `UsageTargetResolverTests.ByName_SnippetMatchingTwoDocuments_IsAmbiguous` | `Ambiguous` |
| 2 | `UsageTargetResolverTests.FileScoped_TypeWithOwnConstructor_ResolvesType` | references include non-`new` uses |
| 2 | `AmbiguityCorpusTests` via the `UsageTargetAsync` adapter | corpus outcomes |
| 3 | `SearchUsageSelectorTests.Callers_SignatureInQuery_SelectsOverload` | only that overload's call sites |
| 3 | `SearchUsageSelectorTests.Callers_SignatureMiss_ListsSignatures` | `NotFound`, candidates |
| 3 | `SearchUsageSelectorTests.Callers_SymbolKindPicksTypeOverMember` | resolves the type |
| 3 | `SearchUsageSelectorTests.FindReferences_SignatureInSymbolName` | same through `FindReferences` |
| 4 | `MemberTargetToolTests.Remove_InterfacePairSameFile_PrecheckUsesResolvedTarget` | counts only the removed member's callers |
| 5 | `MemberRefactoringTests.View_InterfaceAndClassMember_IsAmbiguous` | `Ambiguous` |
| 6 | `GetMethodSourceTests.WrongCase_IsNotFoundWithCandidate`, `.InterfaceAndImplementation_IsAmbiguous` | code, candidates |
| 7 | `BugFixTests.CallGraph_InterfacePair_IsAmbiguous` | `Ambiguous` |
| 8 | `TypeNameLookupTests` (two namespaces; two projects; linked file once; partial once; arity; dotted; container) | symbol, null or candidates |
| 9 | `TypeNameLookupToolTests.Hierarchy_TwoNamespaces_IsAmbiguous` | `Ambiguous` |
| 10 | `TypeNameLookupToolTests.ContainerName_SelectsNamespace`, `.ContainerName_WrongKind_IsInvalidArgument` | result; code |
| 11 | `BatteryThirtyFiveTests.Trace_*` (off-line, two on one line, parameter plus local) | code, candidate lines |
| 12 | `SnippetPickTests` (return statement with two names; `return;` blast radius; rename mismatch; attribute row with overloads; two constructors) | code or null fields |
| 13 | `FirstMatchRatchetTests.SymbolPicks_AreOnlyInTheBaseline` | baseline |

## Tool probes

No semantic move or rename route is used: Step 1 rewrites method bodies with `Member` and `CreateFile`. Step 14 reuses plan 3's
`RunTest(environment: ...)` golden route (run 2026-12-10, `f6670a40`).

## Out of scope

Parent D3 and D32; control and data flow; the selector eval (D27); new selectors on other tools; `RequireSinglePreferringInterfacePair`
callers other than the call graph; write-side picks outside the sites named here (Q9).

## Risks and open decisions

- **Q1-Q15 are assumed, not owner decisions yet.** Changing Q1, Q3 or Q4 changes Steps 2, 6 or 12 only; changing Q7 changes Steps 1-4.
- **Q1 raises the Ambiguous rate on the tool that already has the most.** Every by-name caller search of an interface member with an
  implementation or a test fake needs a `containingType` retry. D10 asked for this; no measurement says how often it happens.
- **Step 1 is a large hand move** in a 3839-line class. Mitigation: text-neutral, full engine tests before Step 2.
- Hypotheses to confirm in the steps: the type fallback near `:2240` is unreachable (Step 1); `GetSymbolsWithName` finds nothing for a
  dotted name (Step 8); `ToolErrorMapper` maps `ToolAmbiguousMatchException` on the trace tool (Step 11).
- Ratchet noise was sampled (about 72 hits classified by line), not measured; Step 13 has a stop at 300.
