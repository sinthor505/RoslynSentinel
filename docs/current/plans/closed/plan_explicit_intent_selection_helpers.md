# Plan: selection intent is explicit in code, part A: helper family, tool extension, pick classification

**Status:** IMPLEMENTED 2026-12-12. Steps 1-5 done (8abf193d, 8dad331e, e367160e, 5ffa40b6, closing commit); full test run 0 failures. Part A of the intent-selection programme: 5 steps, owner decisions Q21-Q26 settled, independent readiness review clean after 4 rounds; part B (`plan_explicit_intent_selection_migration`) is gated on it.

**Part of:** the intent-selection programme; part B is plan `plan_explicit_intent_selection_migration` (migration, ban rollout, ratchet retirement; gated on this plan; referenced by id, not by link, because plans move to `closed/`). Follows [plan_resolver_write_residue](./plan_resolver_write_residue.md) (resolver plan 5, IMPLEMENTED 2026-12-11, closing commit `810988a5`; built H1 `CandidateSymbolPick.FromSymbolInfo` and H2 `SingleElement.OrAmbiguous` in `RoslynSentinel.Engines.Core.Resolution`).

## Problem

Bare `First`, `FirstOrDefault`, `Last`, `Single` and friends do not say whether the code means "the one", "any one" or "the
first in a meaningful order". Resolver plans 1-5 found most wrong-target writes were such a pick over symbols or syntax nodes.
`FirstMatchRatchetTests` can only count suspicious shapes, and it cannot tell a deliberate pick from an accidental one. Owner
direction (2026-12-11): move every usage to intent-named helpers, then ban the bare calls with an analyzer so a new accidental
pick fails the build and a deliberate one is named.

Source idea: [idea_explicit_intent_selection_helpers](../../ideas/closed/idea_explicit_intent_selection_helpers.md).

Success: (1) the helper family exists and covers every banned form; (2) `SemanticFindReplace(replaceInvocation)` can retarget
extension-syntax calls, so the roughly 800 production sites move by tool calls, not hand edits; (3) every baselined pick has a
reviewed intent class, so part B never renames an accidental pick by blanket. Part B (not this plan) migrates, bans and retires the
ratchet.

Non-goals: the migration itself, the ban, ratchet changes (part B); blanket `SingleOrDefault` (rejected in the idea doc);
changes to H1 or H2.

### Grounding (2026-12-11, HEAD `a6b69d52` unless noted)

- Production call lines `First*/Last*/Single*`: about 794 in 150 files at HEAD `a6b69d52`, before plan 5's migrations (a reviewer's regex on
  2026-12-12 found 763 lines in 150 files; the figures are not comparable). By layer (sum 793): Engines.Basic 398, Engines.Advanced 262,
  Services 37, Common 48, Engines.Core 22, Git 10, Server 6, other 10. Counts are re-measured at each wave start in part B.
- Baselines after plan 5 (2026-12-12, re-counted): `docs/known-symbol-picks.txt` 214 picks in 163 members; rule 1 `Baseline` dictionary
  in `FirstMatchRatchetTests.cs` 27 entries (14 keys are shared between the two, so the union is 176 members, recounted by a reviewer 2026-12-12). These two member sets are the
  classification input (Step 3).
- `SemanticFindReplace(operation: replaceInvocation)` implementation (explore-tier2, 2026-12-11): `SemanticFindReplaceTools.cs` (55
  lines) -> `SemanticFindReplaceService.cs` (314) -> `SemanticReplaceEngine.ReplaceInvocationAsync` (`SemanticReplaceEngine.cs:1523`, 1543
  lines) -> `InvocationReplacer.PlanAsync(Solution, string symbolId, string factoryId, string? projectFilter, string methodHint,
  Func<string,string,string> retryCall, CancellationToken)` (`InvocationReplacer.cs:29`, 477 lines, `RoslynSentinel.Engines.Basic`; callers:
  `SemanticReplaceEngine.cs:1526` and `ReplacerDuplicateIdTests.cs:180`). The skip is at `InvocationReplacer.cs:202-205` (an `else if` on
  `bound.MethodKind == MethodKind.ReducedExtension`, ahead of `GetSkipReason` at about `:247-330`, which holds the guards: sites inside the target's
  containing types, accessibility, named-argument ordinals, comments in the callee, the speculative bind). Both symbol and factory must be
  `MethodKind.Ordinary` static methods on a non-generic container; `DescribeSignatureDifference` (`:353-414`) compares generic arity, parameter
  types, ref kinds, params, defaults; a mismatch refuses the whole operation (`TargetIneligible`; the TODO at `:95` records that there is no typed
  reason field, an existing gap this plan does not widen). The engine adds no usings: the callee is rewritten as the minimal qualified name, tried first
  with `ToMinimalDisplayString`, then `global::`, each speculatively bound with `ParseExpression(candidate + ArgumentList)`; the edit span is `callee.Span`
  and `after = newCallee + ArgumentList`.
- Tests: `RoslynSentinel.Tests.Tools.Basic/SemanticFindReplaceConstructionTests.cs` (854 lines; in-memory solution; replaceInvocation
  section from :612); one test asserts the extension skip: `ReplaceInvocation_ExtensionSyntax_IsSkipped` (:757); `ReplacerDuplicateIdTests`
  (`RoslynSentinel.Tests.Engines.Basic`, 240 lines) calls `InvocationReplacer.PlanAsync` directly.
- Schema budget: claude-lean budget test `RoslynSentinel.Tests.Server/ClaudeLeanSchemaBudgetTests.cs`; last report headroom 194
  characters (`.roslynsentinel/schema-sizes/claude-lean-Advanced.txt`, a prior run). `SemanticFindReplace` description does not
  mention the extension limitation, so a no-description-change step has no budget delta.
- Common placement: `CommonFamilyNamespaceRatchetTests` accepts a new file in an existing family folder; `Utilities` is the family-map
  home for generic helpers (`DelimitedListParser`, `SharedJsonOptions`). `Common` references `Microsoft.CodeAnalysis`.
- Overlaps: part B (this programme). `plan_central_engine_throw_and_lookup_helpers` (DRAFT) and `plan_error_codes_follow_cause` (IN
  PROGRESS) touch engine files and rule 1 keys; they matter for part B, not for this plan's new files (Steps 1-2) or read-only
  classification (Step 3). Plan 5's session ("Resolver write residue plan", tab id `1a89f1e4`) is done.

## Decision

Owner decisions (2026-12-11), all by their stable labels in the Decision log:

- **D1: baseline shrinks / bare picks go away.** Success is every bare pick named by intent and the ratchet's `First*` rules retired (part B).
- **D2: migrate every usage to the helpers, then ban the bare calls (BannedApiAnalyzers), per project at zero** (reopened 2026-12-11,
  settled by the probes in the Decision log).
- **Q21: four helper families** `AnyOne*`, `FirstInOrder*`, `LastInOrder*`, `ExactlyOne*`.
- **Q22: extend `SemanticFindReplace(replaceInvocation)` for extension syntax** (this plan, Step 2).
- **Q23: classify the symbol and syntax picks in a reviewed table with an owner checkpoint** (Steps 3-4), never a blanket `AnyOne`.
- **Q24: per-project ban rollout at zero warnings** (part B).
- **Q25: keep a slim ratchet for indexer picks** (part B).
- **Q26: two plans** (this one and part B).
- **D3 replaced:** progress is the per-project `RS0030` count; no timestamped inventory generator.

Design defaults recorded here (implementer defaults, owner may reclassify): **D4** the mechanical mapping of bare calls to helpers is
given in part B's Decision (`First*` -> `FirstInOrder*` in both forms, `Last*` -> `LastInOrder*`, `Single*` -> `ExactlyOne*`); `AnyOne*` is
written only by a reviewer (the classification), never by the mechanical mapping. To make every `First*` form a drop-in, the keyed form is
named `FirstInOrderBy` (not an overload of `FirstInOrder`, which would be ambiguous with the predicate overload). **D10** the extension path binds
through a speculative model of the enclosing statement (so `a?.First()` and `x?.Items.First()` work); a site with no speculative model is
skipped with the existing "would not bind" reason, never a guess. **D5** a project-level global using
`RoslynSentinel.Common.Utilities` makes the helpers visible to the tool (part B). **D6** `ElementAt*` and the
`System.Linq.ImmutableArrayExtensions` forms are not banned in v1 (cheapest safe: 2 `ElementAt` sites in the largest project,
`ImmutableArray` sites unmeasured; noted in an XML comment in `Directory.Build.props`, part B Step 1).

## Tests and measurement

Layers: helper tests in `RoslynSentinel.Tests` (precedent `DelimitedListParserTests`); tool tests in `RoslynSentinel.Tests.Tools.Basic`
(in-memory solution, no host). All in-process, no processes, no model (checklist items 9-10). Asserts are on values, types, counts and
site records, never message text (item 11).

| Test (class.method) | Behaviour | Asserts | Pass criterion |
| --- | --- | --- | --- |
| `IntentSelectionHelperTests.AnyOne_ReturnsFirstElement`, `AnyOne_Empty_Throws`, `AnyOneOrDefault_Empty_ReturnsDefault`, `AnyOne_Predicate_ReturnsFirstMatch`, `AnyOneOrDefault_PredicateNoMatch_ReturnsDefault` | `AnyOne*` equals `First*` (Q13, Q15) | element, `InvalidOperationException` type, default | equal to the BCL result on the same input |
| `IntentSelectionHelperTests.FirstInOrder_ReturnsFirst`, `FirstInOrder_Predicate_ReturnsFirstMatch`, `FirstInOrder_Empty_Throws`, `FirstInOrderOrDefault_Empty_ReturnsDefault`, `FirstInOrderOrDefault_PredicateNoMatch_ReturnsDefault`, `FirstInOrderBy_ReturnsLowestKey_StableOnTies`, `FirstInOrderBy_Empty_Throws`, `FirstInOrderByOrDefault_Empty_ReturnsDefault` | `FirstInOrder*` equals `First*` (Q1, Q21); `FirstInOrderBy*` takes the first by a key | element, tie keeps source order, exception type, default | `FirstInOrder*` equal to the BCL result; `FirstInOrderBy*`: lowest key, first of tied keys |
| `IntentSelectionHelperTests.LastInOrder_ReturnsLast`, `LastInOrder_Predicate_ReturnsLastMatch`, `LastInOrder_Empty_Throws`, `LastInOrderOrDefault_Empty_ReturnsDefault`, `LastInOrderOrDefault_PredicateNoMatch_ReturnsDefault` | `LastInOrder*` equals `Last*` (Q21) | element, exception type, default | equal to the BCL result |
| `IntentSelectionHelperTests.ExactlyOne_One_ReturnsIt`, `ExactlyOne_Two_Throws`, `ExactlyOne_Empty_Throws`, `ExactlyOne_Predicate_OneMatch_ReturnsIt`, `ExactlyOneOrDefault_Empty_ReturnsDefault`, `ExactlyOneOrDefault_Two_Throws` | `ExactlyOne*` equals `Single*` (Q21) | element, `InvalidOperationException` type, default | equal to the BCL result |
| `InvocationReplacerExtensionTests.Extension_FactoryIsExtension_RewritesNameOnly` (new class, `RoslynSentinel.Tests.Engines.Basic`, calling `InvocationReplacer.PlanAsync` as `ReplacerDuplicateIdTests` does) | extension-style call retargeted (Q22) | `SemanticReplaceOutcome` site lists (rewritten vs skipped) and each rewritten site's `after` text | `5.Twice()` planned as `5.Double()`; receiver and arguments untouched; no site skipped |
| `InvocationReplacerExtensionTests.Extension_ExplicitTypeArguments_AreKept` | `recv.Name<T>()` | `after` text | `recv.NewName<T>()` |
| `InvocationReplacerExtensionTests.Extension_FactoryNotExtension_IsSkipped` | a plain static factory keeps the old skip | skipped list | site skipped with a non-empty reason, no edit planned |
| `InvocationReplacerExtensionTests.Extension_FactoryNamespaceNotInScope_IsSkipped` | no using, no rewrite | skipped list | skipped with a non-empty reason |
| `InvocationReplacerExtensionTests.Extension_InsideTargetContainingType_IsSkipped` | the existing containing-type guard still applies on the extension path (helper bodies calling `source.First()` must not become self-recursion) | skipped list | skipped |
| `InvocationReplacerExtensionTests.Extension_ConditionalAccessChain_IsRewritten` | `a?.Name()` and `x?.Items.Name()` (member-binding receivers; D10) | `after` text | name replaced, `?.` chain untouched |
| `SemanticFindReplaceConstructionTests.ReplaceInvocation_ExtensionSyntax_ExtensionFactory_RewritesCall` (new, own seed with an extension `New.Double`) | tool-level: preview then apply reaches the file text | written file text | extension call rewritten, others unchanged |
| `SemanticFindReplaceConstructionTests.ReplaceInvocation_ExtensionSyntax_IsSkipped` (existing, renamed `_FactoryNotExtension_IsSkipped`; behaviour unchanged) | a plain static factory still skips | `UnsupportedReason` is a string | unchanged |
| `CommonFamilyNamespaceRatchetTests` (existing) | helpers in an accepted family | file/namespace sets | passes with no baseline edit |

Every behaviour in the Decision log maps to a row: Q13, Q15, Q1, Q21 (helper rows), Q22 (tool rows), Q12 and Q18 (family test).
Q23 is verified by Step 3's coverage check, not a unit test (the classification file is a work list deleted at the end of part B).

Size (2026-12-11): the helper class starts with 0 callers. Blast radius of `InvocationReplacer.PlanAsync`: one caller
(`SemanticReplaceEngine.ReplaceInvocationAsync`, :1526) and `ReplacerDuplicateIdTests` (:180); tests asserting the old extension-skip
behaviour: exactly one (`ReplaceInvocation_ExtensionSyntax_IsSkipped`, which stays valid because its factory `New.Double` is a plain static method; Step 2
only renames it). No tool description, schema or response
shape change: default is not to edit the description (headroom is 194 characters); if an implementer adds text it must stay under the
headroom and trigger the doc-freshness regeneration, otherwise it is a RESCOPE.

Measurement thresholds (agreed now): Step 2 keeps if all its tests pass and the existing replaceInvocation tests still pass
unchanged except the one renamed; Step 3 keeps if its coverage check passes (below); the live probe of the extended tool is part B's
pilot (Step 4 there), because the factory helpers must be built and the server restarted first; if more than 10% of a project's sites
skip for a reason other than a missing using, part B stops and reports (RESCOPE of Step 2 here).

## Execution rules

Run mode: Batched (orchestrator). Step 3 fans out to read-only classifiers and Step 4 is an owner checkpoint, so the run needs
supervision. Steps 1 and 2 are independent (disjoint files) and may run as a pair; the dispatcher builds once after both lanes finish.

Overlap and baseline pin: Steps 1-2 add new members and edit `InvocationReplacer.cs` and its test (no peer holds them as of
2026-12-11; check `Git status` and `ListAgents` at the step start). Step 3 reads `docs/known-symbol-picks.txt` and
`FirstMatchRatchetTests.cs` as of the commit that closed plan 5 (`810988a5` or later; the step records the HEAD hash it classified
against in the file's first line). A baseline edited by another session before part B starts is handled by part B's re-measure.

Tool routes: C# through `Member`, `CreateFile`, `ReplaceSnippet`; builds and tests through `Build` and `RunTest`; Markdown and text through
Edit/Write. Probe record (2026-12-11): `SemanticFindReplace(replaceInvocation, mode: preview)` of
`M:System.Linq.Enumerable.FirstOrDefault``1(System.Collections.Generic.IEnumerable{``0})` to `...LastOrDefault...` in
`RoslynSentinel.Engines.Basic` found 124 sites and skipped all 124 (extension syntax): the TOOL-GAP Step 2 fixes. No other tool route is
new.

Sizing (`.claude/implementer-tiers.json`, 0-indexed; depth tier 1: 3 files, 15 edits, 1 acceptance, 35 tool calls):

| Step | Files | Edits | Call sites | Projects | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 | 2 (new) | 2 creates | 0 | 2 | implementer |
| 2 | 3 (1 new) | about 9 | 2 callers | 2 | implementer-senior (engine logic, speculative binding) |
| 3 | 1 new data file + scratch shards | 1 create | 0 | 0 | orchestrator batch of `general-purpose` classifiers (read-only on the repo, write only their scratch shard) |
| 4 | 0 | 0 | 0 | 0 | dispatcher, owner checkpoint |
| 5 | 3 (docs) | 3 | 0 | 0 | implementer |

Steps 3 and 4 touch no code and are independent of Steps 1-2; they may start first or run beside them.

## Steps

### Step 1 - Intent selection helpers in Common
- Files: `RoslynSentinel.Common/Utilities/IntentSelection.cs` (new), `RoslynSentinel.Tests/IntentSelectionHelperTests.cs` (new).
- Depends on: none.
- Effect: text-neutral (new members, no callers).
- Change: `namespace RoslynSentinel.Common.Utilities;` `public static class IntentSelection` (file-scoped namespace, as
  `DelimitedListParser.cs`) with these extension methods on `IEnumerable<T>` (all `public static`, bodies delegate to `Enumerable`
  unless stated):
  `T AnyOne<T>(source)`, `T AnyOne<T>(source, Func<T,bool> predicate)`, `T? AnyOneOrDefault<T>(source)`, `T? AnyOneOrDefault<T>(source,
  Func<T,bool> predicate)` (equal to `First`/`FirstOrDefault`; claim: every candidate is equivalent);
  `T FirstInOrder<T>(source)`, `T FirstInOrder<T>(source, Func<T,bool> predicate)`, `T? FirstInOrderOrDefault<T>(source)`, `T?
  FirstInOrderOrDefault<T>(source, Func<T,bool> predicate)` (equal to `First`/`FirstOrDefault`; claim: the sequence's own order is meaningful),
  and `T FirstInOrderBy<T,TKey>(source, Func<T,TKey> key)`, `T? FirstInOrderByOrDefault<T,TKey>(source, Func<T,TKey> key)` (claim: the key
  orders the candidates; sort with `OrderBy` and take the first, so ties keep source order; empty throws `InvalidOperationException` / returns default);
  `T LastInOrder<T>(source)`, `T LastInOrder<T>(source, Func<T,bool> predicate)`, `T? LastInOrderOrDefault<T>(source)`, `T?
  LastInOrderOrDefault<T>(source, Func<T,bool> predicate)` (equal to `Last`/`LastOrDefault`; claim: the sequence's own order is
  meaningful);
  `T ExactlyOne<T>(source)`, `T ExactlyOne<T>(source, Func<T,bool> predicate)`, `T? ExactlyOneOrDefault<T>(source)`, `T?
  ExactlyOneOrDefault<T>(source, Func<T,bool> predicate)` (equal to `Single`/`SingleOrDefault`; claim: exactly one, zero or one for
  `OrDefault`; more than one throws). 18 methods in total. XML summary on each states the claim (Q13), no reason argument. The keyed form is
  `FirstInOrderBy`, not an overload of `FirstInOrder` (a `Func<T,bool>` and a `Func<T,TKey>` lambda would be ambiguous). Do not name any method
  `Prefer*`. Create the helper file first, then the test file (`using RoslynSentinel.Common.Utilities;` is needed in the test: `RoslynSentinel.Tests`
  references `RoslynSentinel.Common`, `RoslynSentinel.Tests.csproj:64`, whose global using is `RoslynSentinel.Common` only). Tests:
  `IntentSelectionHelperTests` with the method names in "Tests and measurement" (24 tests), asserting values, exception types
  (`Assert.Throws<InvalidOperationException>`) and defaults, never text.
- Done when: `Build` 0 errors; `RunTest(scope: project, scopeName: RoslynSentinel.Tests, filter: FullyQualifiedName~IntentSelectionHelperTests)`
  passes; then a second `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Engines.Basic, filter:
  FullyQualifiedName~CommonFamilyNamespaceRatchetTests)` passes with no baseline edit.
- Defaults: unspecified behaviour is a RESCOPE; no constant-key check in `FirstInOrderBy`; the helper bodies call `Enumerable.First*` and so
  will need a `[SuppressMessage("ApiDesign", "RS0030:Do not use banned APIs", Justification = "...")]` in part B (not added here);
  `ImmutableArray<T>` receivers use the `IEnumerable<T>` overloads (boxing is acceptable); no `defaultValue` overloads (D6). The bodies call
  `Enumerable` in static style (`Enumerable.First(source)`, not `source.First()`) so a later extension-syntax sweep over `Common` cannot turn a helper into a call to itself.
- Effort: S
- Done: 8abf193d

### Step 2 - SemanticFindReplace retargets extension-syntax calls
- Files: `RoslynSentinel.Engines.Basic/InvocationReplacer.cs`, `RoslynSentinel.Tests.Engines.Basic/InvocationReplacerExtensionTests.cs` (new),
  `RoslynSentinel.Tests.Tools.Basic/SemanticFindReplaceConstructionTests.cs`.
- Depends on: none (independent of Step 1; its tests seed their own extension classes, not `IntentSelection`).
- Effect: tool behaviour change: a call the tool used to skip is now rewritten. No wire, schema or description change.
- Change: in `InvocationReplacer.PlanAsync`, the `MethodKind.ReducedExtension` else-if (`:202-205`) no longer skips unconditionally. When the
  unreduced source method and the unreduced target method are both extension methods (`IsExtensionMethod`) and the existing signature check has
  passed, the site goes through the same guards as an ordinary site (containing-type guard, accessibility, named-argument ordinals, comments).
  `GetSkipReason` (`:247-330`) mixes those guards with the static-style probe (`Qualifier.Method<T>(ArgumentList)`, which cannot bind an extension
  call because the receiver is not in the argument list), so first split it: extract the guards into a method both paths call, leaving the
  probe in the ordinary path (text-neutral refactor, covered by the existing tests). On the extension path the comment guard looks only at the
  trivia of the invocation's name token, not at the receiver. The edit span is the invocation's `SimpleNameSyntax` only (`Name` or `Name<T>`);
  the replacement is the target method name (the `@` prefix rule for keywords stays) plus the original type-argument list; the receiver and
  argument list are untouched, so `a?.Name()` and `x?.Items.Name()` (member-binding callees; 67 production matches in 27 files by a 2026-12-12
  review search) take the same route. Bind by rewriting the name inside the original tree (`root.ReplaceNode(name, newName)`), creating a
  speculative semantic model for the enclosing statement or expression body (`model.TryGetSpeculativeSemanticModel`; follow the precedent at `AdvancedStructuralEngine.cs:2082-2090`: statement, arrow body or initializer), and requiring the new
  invocation's `GetSymbolInfo().Symbol` to equal the target (`targetHere.OriginalDefinition` equal to `(method.ReducedFrom ??
  method).OriginalDefinition`); a standalone `ParseExpression` cannot parse a member-binding receiver. If no speculative model can be created
  or the call does not bind (no using for the target's namespace, another overload wins) skip the site with the existing "rewritten call would
  not bind to ..." reason (D10). When the target is not an extension method, keep the old skip text.
  Static-style calls (`Enumerable.First(x)`) keep the existing path. Update the remark at `InvocationReplacer.cs:21` that says extension
  syntax is skipped, and the sentence at `:19` ("only the callee expression is replaced"). Tests: create `InvocationReplacerExtensionTests`
  (the six engine tests in "Tests and measurement", seeded like `ReplacerDuplicateIdTests` with the in-memory `TestSolutionBuilder`, each with
  its own small `Old`/`New` extension classes, one generic extension pair, and a target in a second namespace); in
  `SemanticFindReplaceConstructionTests` rename `ReplaceInvocation_ExtensionSyntax_IsSkipped` to `_FactoryNotExtension_IsSkipped` (no other change)
  and add `ReplaceInvocation_ExtensionSyntax_ExtensionFactory_RewritesCall` with its own seed constants (an extension `New.Double`), leaving the
  shared `CalleesSource` untouched.
- Done when: `Build` 0 errors; `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Engines.Basic, filter:
  FullyQualifiedName~InvocationReplacerExtensionTests)` and (a second `RunTest`) `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Engines.Basic,
  filter: FullyQualifiedName~ReplacerDuplicateIdTests)` pass; `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Tools.Basic, filter:
  FullyQualifiedName~SemanticFindReplaceConstructionTests)` passes.
- Defaults: no tool description or parameter change; a mixed project where the receiver type has its own same-named instance method
  is skipped by the speculative-binding check, not special-cased; a skipped site keeps the existing skip structure; behaviour the step
  does not specify is a RESCOPE. Tool error text carries facts only (the namespace to import), no policy; the existing missing typed-reason gap
  (TODO at `InvocationReplacer.cs:95`) is not widened.
- Effort: M
- Done: 8dad331e (the speculative model covers the invocation expression or its enclosing `?.` chain, not the whole statement, to avoid redeclared-local noise; part B's pilot is the real check)

### Step 3 - Classify the baselined picks (read-only fan-out)
- Files: `docs/pick-intent-classification.txt` (new, written by the dispatcher from the shards); shards under
  `<scratch root>\plan_design_selection_helpers\classify\` (written by the classifiers).
- Depends on: none (reads source as of the HEAD recorded in line 1; part B reads the result).
- Effect: text-neutral (a work list).
- Change: the dispatcher builds the member list: the union of keys in `docs/known-symbol-picks.txt` (163 members at 2026-12-12) and the keys of
  the `Baseline` dictionary in `FirstMatchRatchetTests.cs` (rule 1, 27 entries; 176 distinct members in the union), as `file::member`, minus
  members that no longer have a baseline row. It splits them into batches of at most 25 members grouped by project (about 8 batches) and
  dispatches one `general-purpose` agent (`model: sonnet`; it needs Write for its shard, which `explore-tier2` lacks) per batch, at most two at
  once, each with the same brief: read the repo only (`GetMethodSource`, `ReadFile`), write only its shard file under the scratch folder. For every
  pick site in each member (the detector's matches: `First`, `FirstOrDefault`, `Last`, `LastOrDefault`, `ElementAt(0)`, `[0]`, `?[0]`, `Prefer*`,
  `RequireSinglePreferringInterfacePair`, `ResolveBySnippetTrustingSingleCandidate`; for rule 1 members, the name-keyed `First/Single`
  lambdas), emit one row `file::member<TAB>ordinalInMember<TAB>snippet<TAB>class<TAB>rewrite<TAB>why`. The snippet is the verbatim source
  text of the call expression with every run of whitespace (tabs, line breaks) collapsed to one space; `why` has no tabs. `class` is one of:
  `ANY` (candidates equivalent; rewrite `AnyOne*`, keeping the predicate if any), `ORDERED-SEQ` (the sequence order is meaningful; rewrite
  `FirstInOrder*` or `LastInOrder*`, keeping the predicate if any, so a predicate site is a drop-in), `ORDERED-KEY` (rewrite `FirstInOrderBy*`
  with the key expression named; a predicate becomes `Where(pred).FirstInOrderBy(key)`), `UNIQUE` (exactly one expected: rewrite `ExactlyOne*`,
  which keeps the old throw-on-empty behaviour; the rewrite is `SingleElement.OrAmbiguous` only when the code already handles a null result,
  because `OrAmbiguous<T>(IEnumerable<T>, string kind, string name) where T : class` returns null for an empty sequence and throws on more than
  one), `H1` (the idiom `Symbol ?? CandidateSymbols.FirstOrDefault()`; `CandidateSymbolPick.FromSymbolInfo`), `NAME-LOOKUP` (rule 1 name-keyed pick;
  `NameTargetLookup.RequireSingleWithParts` or `ExactlyOne*`), `GUARDED-INDEX` (an index behind a count check; list pattern), `NAMED-PICK`
  (a `Prefer*`, `RequireSinglePreferringInterfacePair` or `ResolveBySnippetTrustingSingleCandidate` call; left as is, the slim ratchet keeps counting
  it), `INDEXER` (an `ElementAt(0)`, `[0]` or `?[0]` pick; left as is, the slim ratchet keeps counting it), `FALSE-POSITIVE` (not a symbol or syntax
  pick; rewrite `mechanical`, meaning part B's mapping), `UNCLEAR` (the reason in `why`). The key for a site is `file::member` plus the
  normalised snippet plus ordinal; line numbers are never stored. Each classifier states its confidence per row; an uncertain site is `UNCLEAR`,
  never guessed. The dispatcher concatenates the shards into `docs/pick-intent-classification.txt` (line 1 `# classified at <HEAD hash>`, then
  rows sorted ordinal by key) and runs the coverage check below.
- Done when: a read-only check (PowerShell or `Search`, results reported by the dispatcher) shows: every member in the union appears; per member,
  the number of rows is at least the larger of the member's rule 1 count (from the dictionary) and rule 2 count (from the file); a
  site both rules count is one row, so for the 14 members in both baselines the lower bound is the maximum, not the sum; no row has an empty class; the class counts are reported (expected from the Q11 sample: ORDERED
  about 38%, UNIQUE 25%, ANY 21%, UNCLEAR 16%).
- Defaults: one row per detected site; a member the classifier cannot open is reported, not skipped; reading uses `GetMethodSource`
  and `ReadFile`, no edits.
- Effort: M (dispatcher time and tokens; flag high-token to the owner before starting per CLAUDE.md)
- Done: e367160e (419 rows over all 176 members, coverage check passed, 8 sonnet classifiers about 944k tokens; ORDERED-SEQ 124, GUARDED-INDEX 100, NAMED-PICK 50, ANY 47, FALSE-POSITIVE 23, NAME-LOOKUP 23, UNIQUE 23, H1 12, INDEXER 12, ORDERED-KEY 4, UNCLEAR 1; 124 rows carry a medium/low confidence note in `why` instead of UNCLEAR)

### Step 4 - Owner checkpoint on the classification
- Files: none.
- Depends on: Step 3.
- Effect: text-neutral.
- Change: the dispatcher shows the owner the class counts, all `UNCLEAR` rows (with `why`), and a random sample of 15 rows from the
  other classes (seeded by line count). The owner approves, edits or rejects rows; the dispatcher applies the owner's edits to
  `docs/pick-intent-classification.txt`. Remaining `UNCLEAR` rows after the checkpoint are assigned `FALSE-POSITIVE`
  only if the owner says so; otherwise they stay as `UNCLEAR` and part B rewrites them with the cheapest safe form
  (`FirstInOrder*`/`LastInOrder*`/`ExactlyOne*` per their BCL call, the part B mapping), leaving `// TODO: confirm intent` at the site.
- Done when: the owner has approved the table; the file has no `UNCLEAR` row without an owner note.
- Defaults: the sample is not a gate by itself; a sample error rate of 20% or more (3 or more of 15) sends that class back to its classifier
  for a re-run of the affected members.
- Effort: S
- Done: 5ffa40b6 (owner approved the table as is, 2026-12-12; the single UNCLEAR row, `ResourceSafetyEngine.cs::DetectMemoryLeaksAsync` #1, stays UNCLEAR with an owner note; the 15-row sample had at most 1 questionable row)

### Step 5 - Reference doc, TOOL-GAP closure and hand-off
- Files: `docs/current/references/reference_selection_helpers.md` (new), `docs/current/plans/plan_explicit_intent_selection_helpers.md`,
  `docs/current/TODO.md`.
- Depends on: Steps 1, 2 and 4.
- Effect: text-neutral.
- Change: the reference (per `templates/README.md`, never read other docs for style) states which helper to use: exactly one with a null-safe
  structured error -> H2 `SingleElement.OrAmbiguous` (`Engines.Core` and above); exactly one otherwise -> `ExactlyOne*`; candidate symbols from
  `SymbolInfo` -> H1 `CandidateSymbolPick.FromSymbolInfo`; equivalent candidates -> `AnyOne*`; sequence order meaningful -> `FirstInOrder*`;
  by a key -> `FirstInOrderBy*`; last in order -> `LastInOrder*`; and how the ban is applied (part B). Plan Status becomes IMPLEMENTED with commit
  hashes. TODO.md: close part A's `[READY]` line and record the closed TOOL-GAP (`SemanticFindReplace` extension syntax); keep part B's line.
- Done when: the reference exists, this plan's Status reads IMPLEMENTED and `TODO.md` has part A's line closed and the TOOL-GAP line recorded.
- Defaults: ASCII only; the reference links, never copies, the plan.
- Effort: S
- Done: 5ffa40b6 (reference), closing commit (Status, move to `closed/`, TODO.md). Full run on `e367160e`: 0 failures in every project (1,337 s).

## Out of scope

- The migration, the ban rollout and ratchet retirement (part B).
- Blanket `SingleOrDefault`; `ElementAt*` and `System.Linq.ImmutableArrayExtensions` bans (D6).
- Changes to H1 and H2 beyond reusing them.

## Risks and open decisions

None open. Risks:

- Step 2 behaviour on the real tree is only probed in part B's pilot; the fallback is a RESCOPE of Step 2 and, if the tool cannot be fixed
  cheaply, a TOOL-GAP report (about 800 `ReplaceSnippet` edits are the discouraged alternative).
- A `UNIQUE` rewrite to `ExactlyOne*` is not behaviour-preserving when the old call was `First*` over more than one candidate: it now throws
  `InvalidOperationException` instead of silently picking one. That is the intent (the old pick was the hazard), but a project test may expose
  such a site; part B reverts that member and records it as a non-equivalent pick rather than stopping.
- The classification is a sample-checked judgement; an `ANY` misclassification is a behaviour-preserving rename (the helper equals
  the BCL call), so the downside is an unverified claim, not a runtime change.
- Step 3's `ANY` rate may be lower than the Q11 sample (21%); that only shifts rows to `ORDERED-*` or `UNIQUE` (more reviewed work in
  part B), not the plan's shape.

## Current design (2026-12-12, after Q21-Q26)

- Built: `IntentSelection` in `RoslynSentinel.Common.Utilities` (18 extension methods in four
  families, drop-in names for every `First*`/`Last*`/`Single*` form, no reason label) (Q1, Q12, Q13, Q15, Q18, Q21); the `replaceInvocation` extension-syntax fix (Q22); a
  reviewed intent-class table for every baselined pick (Q23).
- Part B: migration by project, ban per project at zero, ratchet retired to the indexer rule (Q24, Q25, Q26).
- Left out: reason labels, `// pick:` markers, an inventory generator (D3), `ElementAt*` and `ImmutableArrayExtensions` bans (D6).
- Exceptions: helpers in `Common` (Q12, owner-approved; sub-namespace, rehome when the layering roadmap finishes). The helper tests
  live in `RoslynSentinel.Tests` (family precedent).
- Simplest version (checklist item 7): rename every call to `AnyOne` by tool and ban the BCL calls; rejected by Q23 because it declares every
  site equivalent unchecked. A smaller change that enables this design: `FirstInOrder` carrying all of `First`'s overloads (D4), so the
  mechanical rename needs no judgement and `AnyOne` stays a reviewer's claim.

## Decision log

- **Run settings (owner, 2026-12-12, /implement-plan dialog):** owner present for the run; mode Batched; Step 3's high-token classifier fan-out approved (about 8 sonnet agents, 2 at a time). Review was staleness only: no commits since approval `8ee2c8ff`, tree clean, no peer holding the plan's files.
- **Readiness (plan-design): independent review clean at 810988a5 (2026-12-12).** Four rounds by a fresh `explore-tier2` (sonnet), the same reviewer resumed after each fix list: round 1 found 7
  blocking (Step 2 guards and test layer, predicate-form gap, shard mechanics, Step 5 Done-when), round 2 found 2 blocking (guard/probe split, `?.` chains) plus count errors, round 3
  found 2 (member count, TODO anchor), round 4 CLEAN. Accepted unverified hypotheses (the reviewer could not run Roslyn): a `ReplaceNode`d statement binds in a speculative model
  at the original position (Step 2's unit tests are the check), `ReplaceSnippet` matches whitespace-collapsed snippets, `TestSolutionBuilder` can seed a second namespace.
- **Q21-Q26 and D3 (owner, 2026-12-11, dialog):** Q21 four families (`AnyOne*`, `FirstInOrder*`, `LastInOrder*`, `ExactlyOne*`, `ElementAt`
  left out, D6); Q22 extend the tool; Q23 classify with a checkpoint (not a blanket `AnyOne`); Q24 per project at zero, `SuppressMessage`
  with a justification, helper bodies suppressed, a test that every banned line resolves; Q25 keep a slim ratchet for indexer picks; Q26
  two plans; D3 replaced by the `RS0030` count (no generator, no timestamped file). Reopens and supersedes: Q5 (proving batch), Q6
  (sequencing against plan 5, which is closed), Q7 (rule 1 file move), Q8, Q9 (generator scan), Q10 (`Single*` left out of rule 2: the
  ban covers it), Q14, Q16, Q17-Q20 (comparer, candidate baselines, env var), D3 (generator); the 12-step plan and its readiness round 1
  findings are void with them.
- **Plan 5 closed (2026-12-11, message from "Resolver write residue plan"):** `plan_resolver_write_residue` IMPLEMENTED and moved to
  `plans/closed/`; baselines now 214 picks in 163 members in `docs/known-symbol-picks.txt` (re-counted by the dispatcher); H1 and H2 exist
  (`Search`, 2026-12-11: `SingleElement.OrAmbiguous<T>(IEnumerable<T>, string, string)` with `where T : class`, `CandidateSymbolPick.FromSymbolInfo(SymbolInfo)`,
  both in `RoslynSentinel.Engines.Core/Resolution`). `OrAmbiguous` is `where T : class` and lives in `Engines.Core`, so `Common` and `Git`
  use `ExactlyOne*`.
- **Probes for the reopened D2 (2026-12-11, HEAD `a6b69d52`, scratch root `plan_design_selection_helpers\analyzer_probe\`, nothing in the repo).**
  - **BannedApiAnalyzers (general-purpose agent, spike plus a throwaway worktree):** `Microsoft.CodeAnalysis.BannedApiAnalyzers` 5.6.0
    restores from nuget.org; `BannedSymbols.txt` (AdditionalFiles) bans by doc-comment ID, one line per overload (no all-overloads
    form; about 36 lines for First/FirstOrDefault/Last/LastOrDefault/Single/SingleOrDefault/ElementAt on `Enumerable` plus the
    `System.Linq.ImmutableArrayExtensions` forms; a wrong ID bans nothing silently). RS0030 fires on extension, static and
    `ImmutableArray` calls, inside lambdas; it cannot ban `[0]` or `list[0]`. `[SuppressMessage("ApiDesign", "RS0030:...",
    Justification=...)]` on a method or class suppresses it, `#pragma warning disable RS0030` works, a custom marker attribute does
    nothing. `.editorconfig` `dotnet_diagnostic.RS0030.severity = error` turns all sites into errors. Repo facts: no analyzer package
    in production, no central package management, no `TreatWarningsAsErrors`; `Directory.Build.props` exists (no `PackageReference`),
    `.editorconfig` has per-path severity sections. Cost on `Engines.Basic` alone: 374 distinct RS0030 sites in 64 files
    (`FirstOrDefault` about 297, `First` 39, `Last` 19, `Single` 8, `SingleOrDefault` 6, `ElementAt` 2); build 4.0 s to 5.7 s.
    `scripts/build.ps1` keys warnings by `SEVERITY ID path:line` and fails on any key not in `docs/known-build-warnings.*.txt`, so
    `RS0030` cannot be baselined; the rule must be at zero per project when it is enabled.
  - **TOOL-GAP: `SemanticFindReplace(operation: replaceInvocation)` on extension-syntax calls.** Preview of `Enumerable.FirstOrDefault<T>(IEnumerable<T>)`
    to `Enumerable.LastOrDefault<T>(IEnumerable<T>)` in `RoslynSentinel.Engines.Basic` found 124 sites, rewrote 0 and skipped all 124 with
    "call uses extension-method syntax; the receiver would have to move into the argument list". No other tool retargets a BCL method
    (`RenameSymbol` cannot rename a metadata symbol). Measured: about 374 sites in one project, about 800 in production. Step 2 fixes it.
- **Q11 (2026-12-11, explore-tier2 reading source, nothing run):** every 5th of the then-201 lines of `docs/known-symbol-picks.txt` (40
  members plus 2), 56 picks classified by intent: ORDERED 21 (38%, 9 are `RequireSinglePreferringInterfacePair`), UNIQUE 14 (25%), ANY 12
  (21%), UNCLEAR 9 (16%, 6 the idiom `Symbol ?? CandidateSymbols.FirstOrDefault()`), POSITIONAL 0. A natural sort key exists in 25 of 56.
  Used only as the expectation for Step 3; the baseline has since fallen (plan 5).
- **Q18: namespace `RoslynSentinel.Common.Utilities` (2026-12-11).** Owner chose it over `Common.Resolution` and a new `Common.Selection`;
  files under `RoslynSentinel.Common/Utilities/`; `CommonFamilyNamespaceRatchetTests` accepts a new file in an existing family folder.
- **Q12: helpers live in Common (owner-approved exception, 2026-12-11).** Accepted because the helpers are small, generic and used at every
  layer, and `Common` and `Git` cannot see `Engines.Core`. Conditions: sub-namespace `RoslynSentinel.Common.Utilities` (never top-level),
  noted for rehoming when the layering roadmap finishes.
- **Q13: drop-in intent-named methods, no label (2026-12-11).** The name is the claim; a reason string would be unverified.
- **Q15: `AnyOne*` gets predicate overloads (owner request, 2026-12-11).** 510 parameterless and 293 predicate-form lines, so a
  parameterless-only helper would leave a third of the sites without a drop-in.
- **Q1: family of intents (2026-12-11).** Ordered-first plus any-one, over ordered-first alone, because Q11 found 21% any-one sites that
  would otherwise invent a key; extended to `LastInOrder*` and `ExactlyOne*` by Q21.
- **Q2: helper names only, no marker comment (2026-12-11).** Every layer can use a helper, so a `// pick:` marker is a second mechanism.
