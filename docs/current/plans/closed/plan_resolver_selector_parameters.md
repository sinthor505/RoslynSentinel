# Plan: resolver plan 3 - GetMethodSource and ChangeSignature pick an overload by signature, FindReferences takes a container, the Member(remove) precheck honours the container, selector gaps documented

**Status:** IMPLEMENTED 2026-12-10. 5f907241, c74551b1, 6ea743a0, 891089b6, eebb1e86, a133810a, 6ae575ea, c9bd996f, 6374f99d, baf917e7, 97257312, f6670a40; full suite 0 failed. Eleven steps: signature-in-`methodName` for `GetMethodSource` and `ChangeSignature`, `containerName` on `ChangeSignature`, `containingType` on `FindReferences`, the D35 precheck fix, a selector-gap reference doc and `CLAUDE.md` line; the hash selector is dropped.

**Part of:** [plan_shared_symbol_resolver_refuses_wrong_targets](../plan_shared_symbol_resolver_refuses_wrong_targets.md), plan 3 of 4
(Q2 split the parent's plan 3 in two; plans 1 and 2 are closed). Sibling: [plan_resolver_reads_and_ratchet](./plan_resolver_reads_and_ratchet.md).

## Problem

Plans 1 and 2 made lookups refuse ambiguity (D9, D10). A refusal only helps if the caller has a parameter to narrow with.
[finding_recorded_ambiguous_results_are_mostly_overloads](../../findings/closed/finding_recorded_ambiguous_results_are_mostly_overloads.md)
(probe P2, 150 distinct real Ambiguous cases): 57% were overloads in one type, 25% the same name in different types, 15% a type
name against a same-named member. `GetMethodSource` is the largest single source: 49 of its 53 distinct cases were same-type
overloads, 48 of its 105 events already carried a `containerName` that could not help, and it has no way to name an overload.
Callers recover through a `ReadFile` line range from the error (63 of 105 events), but 13 of the 16 events that retried
`GetMethodSource` failed again. `ChangeSignature` has snippet selectors only (3 of its 10 recorded calls were Ambiguous);
`FindReferences` has no container although its service already takes one (7 of 188 recorded calls were Ambiguous). This plan lets
`GetMethodSource` and `ChangeSignature` take the overload's signature inside `methodName` (and `ChangeSignature` a
`containerName`), exposes `containingType` on `FindReferences`, fixes the `Member(remove)` precheck that ignores `containerName`
(D35; it can refuse a correct removal), and records selector gaps as a documented known issue instead of sweeping the tool surface.
Evidence for the wider audit:
[finding_lookups_pick_wrong_target_on_first_match_or_fallback](../../findings/closed/finding_lookups_pick_wrong_target_on_first_match_or_fallback.md).

## Decision

Owner decisions of this session, 2026-12-09 (the parent's D1-D38 apply and are not repeated).

- **Q1: D25 (engines throw facts, the tool layer writes the text) is not built here.** Owner: "all of this is largely
  untested/unproven, so I don't want to build a lot of complex machinery where it's not needed (i.e. repo-wide)." D25/D34 go back
  to roadmap Phase 5 (reopens D34). No lookup fact type, renderer or `retryCall` twin.
- **Q2: two plans.** This plan and plan 4 ([plan_resolver_reads_and_ratchet](./plan_resolver_reads_and_ratchet.md): read-side
  picks, D19, helper deletion, ratchet, and the `Search(references/callers)` selectors). The parent gets a plan 4 row and D28 is
  amended at finalize.
- **Q3: helper deletion A (belongs to plan 4).** Delete `PreferNonInterfaceMember`, `FilterByContainingType` and the
  `requireContainerMatch` flag; keep `RequireSinglePreferringInterfacePair` and `ResolveBySnippetTrustingSingleCandidate` as the
  D32 legacy helpers.
- **Q9: the hash selector is dropped.** Owner: "The extra overhead of adding a whole new candidate/hash selector system seems much
  more complex for and unproven success, versus just giving the model more optional params for narrowing." Amends D24 (the
  `selectedHash` half) and removes D26 (setting, hidden parameter, `Hash` field, hint text). The `candidateId` design is parked in
  [idea_short_symbol_ids](../../ideas/idea_short_symbol_ids.md) as an arm for the selector eval (D27).
- **Q14: a signature is accepted inside `methodName`** (`Run(int x)`), not as a separate tool parameter. Owner: a separate
  `signature` parameter "just adds duplication and will become a trap". (Engine methods may take the parsed entry as an internal
  parameter; no tool does.)
- **Q15: three frequent tools now, the rest when they bite.** Owner: "It would be much easier to have tools reject ambiguities
  with a clear error and then we can fix tools as it occurs, rather than over-engineering and trying to apply across the large
  tool surface"; after probe P2 the owner chose: "include ChangeSignature and FindReferences". In this plan: `GetMethodSource`
  (signature in `methodName`), `ChangeSignature` (`containerName` and signature in `methodName`), `FindReferences`
  (`containingType`). `Search(references/callers)` (signature in `query`, honour `symbolKind`) goes to plan 4, which rewrites that
  lookup. Not built: `GetCallGraph`, and every other tool.
- **Q16: selector gaps are a documented known issue.** One line in `CLAUDE.md` (an imperative: do not sweep the surface to add
  selectors; add the missing optional parameter to the one tool that bit) and a new reference doc listing the narrowing options.
- **Readiness (plan-design): independent review clean at fd68f006, 2026-12-09.** Three fresh-reviewer rounds (14, 17 and 4 findings),
  every finding fixed or accepted as stated in this plan; accepted: the three error codes for one cause (Risks), the untested effect
  `containerName` forward (Risks), the `ToolParams` constant (a constant in the existing home), the `Try...` helper shape.

## Current design

Built: a signature matcher in `MemberSelection` (next to the existing `SignatureOf`; its existing private `NameOf` becomes the
public bare-name helper), signature-in-`methodName` for `GetMethodSource`, container and signature narrowing inside the
`ChangeSignature` target lookup (`FindChangeSignatureTargetAsync`, so every one of its three resolutions agrees, and the
interface-pair refusal, D31, runs on the narrowed set), a forwarded `containingType` on `FindReferences`, the D35 precheck fix, the
known-issue reference doc and `CLAUDE.md` line. Left out: any hash or candidate id; lookup facts and a renderer (Phase 5);
`Search`, `GetCallGraph`, `QuerySymbolRelationships` and `GetTypeInfo` selectors (plan 4 or when they bite); the selector eval
(D27). Simplest version (checklist item 7): this is it; `MemberSelection` already parses signature entries, the service already
takes `containingType`. Rejected for `ChangeSignature`: rewriting the narrowed candidate into `contextSnippet`/`lineBefore` and
reusing the snippet path (review round 2: it resolves against every same-named declaration in the file, so two same-line
declarations in different types stay ambiguous). Exceptions: none.

## Execution rules

Run mode: Batched (eleven steps; an orchestrator per batch drives the lanes, the main session verifies).

Baseline: 0 failing tests at `fd68f006` (the commit this design was grounded on; the parent's execution rules). Compare build
warnings with `docs/known-build-warnings.*.txt`. No eval or live run (D27 is a separate plan). The tool-surface goldens go red when
Step 3 changes a tool description and stay red until Step 11 regenerates them (the same arrangement as plan 2, Step 18); the
dispatcher does not count that as a regression. Steps 9 and 10 land as one commit (Step 9's two tests are red by design until Step 10),
so no commit carries a failing test.

Overlap: no peer session was running at design time (`ListAgents`, 2026-12-09) and the tree was clean apart from these plan
docs. No plan in progress splits `WorkspaceReadNavigationService.cs` (2281 lines), `SignatureEditEngine.cs` (2349 lines),
`RefactoringStructuralService.cs` (1609 lines) or `CoreRefactoringService.cs` (852 lines). Roadmap Phase 5,
`plan_error_codes_follow_cause` and `plan_unknown_parameter_rejection_reduction` (IN PROGRESS; its Steps 5c-5g moved to the
parent as D22) also name some of these files: re-check `Git(status)` and those plans' Status lines before Steps 3 and 5.

Tool authoring rules for every step that changes an error, hint or not-found text: no raw exception text or internal paths in a
`ResultError`; a not-found rules out scope, name-shape, container and kind mistakes before claiming absence, states what was
searched and names the next call; text carries facts and options only, never policy; hand-written tool-call strings use
`ToolCallHint.Call/Next` (`ToolHintRatchetTests`).

Sizing (`.claude/implementer-tiers.json`, depth tier 1: 3 files, 15 edits, 1 acceptance, 35 tool calls):

| Step | Files | Edits | Call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 2 (reference doc new, `CLAUDE.md`; the finding already exists) | 2 | 0 | 0 | n/a | main session (non-C#) |
| 2 | 2 (`MemberSelection.cs`, new test file) | about 5 members plus 8 tests (13) | `NameOf`: 3 internal callers (accessibility only) | 2 | within tier 1 (15 edits) | implementer |
| 3 | 3 (`WorkspaceReadNavigationService.cs`, `WorkspaceReadNavigationTools.cs`, `ToolParams.cs`) | about 12 | 1 production caller of the service method | 3 | within tier 1 | implementer |
| 4 | 1 (`GetMethodSourceTests.cs`) | 10 tests | 0 | 1 | within tier 1 | test-writer |
| 5 | 2 (`SignatureEditEngine.cs`, `docs/current/INBOX.md`) | about 8 | `ChangeSignatureAsync` 1 production caller, 56 test calls (one positional through `oldSignature`); `GetChangeSignatureTargetShapeAsync` 1; `FindChangeSignatureTargetAsync` 2 | 1 | within tier 1 | implementer |
| 6 | 2 (`CoreRefactoringService.cs`, `CoreRefactoringTools.cs`) | about 8 | service method 1 production caller (the tool); the tool has 27 test calls | 2 | within tier 1 | implementer |
| 7 | 1 (`SymbolRelationshipTools.cs`) | 2 | 0 production callers (reflection) | 1 | within tier 1 | implementer |
| 8 | 3 (`AmbiguousNameTargetCoreToolTests.cs`, `ChangeSignatureDescriptionAndRefusalTests.cs`, new `FindReferencesToolContainingTypeTests.cs`) | 13 tests | 0 | 1 | within tier 1 (3 files) | test-writer |
| 9 | 1 (`MemberTargetToolTests.cs`) | 3 tests | 0 | 1 | within tier 1 | test-writer |
| 10 | 1 (`RefactoringStructuralService.cs`) | 2 | 1 | 1 | within tier 1 | implementer |
| 11 | goldens, docs, plan docs | n/a | n/a | n/a | n/a | main session |

Pairs (disjoint files, one build at a time): Steps 1 and 2; Steps 3 and 5; Steps 4 and 7; Steps 8 and 9.

## Steps

### Step 1 - the known-issue reference doc and the CLAUDE.md line
- Done: 5f907241
- Files: `docs/current/references/reference_selector_gap_options.md` (new, from `templates/reference.md`), `CLAUDE.md`
- Depends on: none (pairs with Step 2)
- Lane: main session (non-C#)
- Effect: text-neutral (documentation only)
- Change:
  - Create the reference doc: Purpose (why a refusal without a narrowing parameter is intended; links
    [finding_recorded_ambiguous_results_are_mostly_overloads](../../findings/closed/finding_recorded_ambiguous_results_are_mostly_overloads.md)),
    How it works (one table of the narrowing options, each with the tools that have it today and when to add it: container
    `containerName`/`containingType`; a signature inside `methodName` (`GetMethodSource` and `ChangeSignature` after Steps 3 and 6;
    the matcher is `MemberSelection.MatchesSignature`, next to the entry parser `MoveMember` and `ExtractMembers` use); `contextSnippet`
    with `lineBefore`/`lineAfter`; `preferredTarget`; `filePath` and `projectName`; `docCommentId` from `Search(mode: symbol)`; the
    parked `candidateId` in [idea_short_symbol_ids](../../ideas/idea_short_symbol_ids.md)), Usage (to close a gap: add the optional
    parameter on the one tool that bit, expose an existing service parameter before writing new matching, add a test, regenerate the
    goldens; never sweep the surface), Gotchas (a lean-core tool pays schema characters: the budget is the
    `AdvancedTotalBudget` constant in `RoslynSentinel.Tests.Server/ClaudeLeanSchemaBudgetTests.cs` and the measured headroom is in the
    local, git-ignored `.roslynsentinel/schema-sizes/claude-lean-Advanced.txt`; a signature in `methodName` is preferred over a new
    `signature` parameter, Q14).
  - Add one bullet to `CLAUDE.md` under `## Working conventions` (imperative form): do not sweep the tool surface to add selectors;
    a tool that refuses an ambiguous or wrong target with no parameter to narrow it is a known gap, and the fix is the missing optional
    parameter on that one tool, per the reference doc (as a markdown link, not a backticked path).
- Done when: both files exist and read correctly; `pwsh scripts/Test-GuidanceHygiene.ps1` reports no new SIZE or CLAUDE finding
  (`CLAUDE.md` is 13,126 bytes before; the budget is 15,360).
- Defaults: ASCII only; `CLAUDE.md` gains one bullet of at most 350 bytes; unspecified content is a RESCOPE.
- Effort: S

### Step 2 - MemberSelection can match a method or constructor against a signature entry
- Done: c74551b1
- Files: `RoslynSentinel.Engines.Basic/MemberSelection.cs`, `RoslynSentinel.Tests.Engines.Basic/MemberSelectionSignatureTests.cs` (new)
- Depends on: none (pairs with Step 1)
- Lane: implementer
- Effect: text-neutral (new members, no callers yet)
- Change: `MemberSelection` is a public static class that already has `IsSignatureEntry(string)` (`:37`, true when the entry
  contains `(`), `Normalize(string)` (`:43`), `SignatureOf(MethodDeclarationSyntax)` (`:71`, prints `Name<T>(mods type, ...)` with
  parameter names and defaults dropped), `NormalizeSignatureEntry(string)` (`:91`, whitespace only, it does not drop parameter
  names) and a private `NameOf` (`:253`, the text before `(` and before any `<`). Do not change the existing behaviour. Then:
  - Make `NameOf` public (it is the bare-name helper; no second one). `Run(int x)`, `Run<T>(T)` and `Run` all give `Run`.
  - Add `public static bool MatchesSignature(BaseMethodDeclarationSyntax declaration, string signatureEntry)`: take the text between
    the first `(` and the last `)` of the entry, parse it with `SyntaxFactory.ParseParameterList("(" + inner + ")")`, and compare the
    sequence of per-parameter keys with the declaration's `ParameterList.Parameters`, ordinal. A key is the parameter's significant
    modifiers (`ref`, `out`, `in`, `params`, `this`) plus the whitespace-normalised type text
    (`Normalize(p.Type?.ToString() ?? p.Identifier.Text)`, so a types-only entry whose parser output has no `Type` still works). The
    name before `(` is ignored (the caller already matched the bare name). No `(` and `)` in the entry returns false. Operators and
    destructors return false.
  - Add `public static string? SignatureEntryOf(BaseMethodDeclarationSyntax declaration)`: `Name(key, key, ...)` with the same keys (name
    is the method or constructor identifier, without type parameters); null for operators, conversions and destructors. It is the
    form retry hints and not-found lists print.
  - Add `public static string? TrySplitSignature(string memberName, out string bareName)`: sets `bareName = NameOf(memberName)` and
    returns `memberName` when `IsSignatureEntry(memberName)` (the entry), else null. Steps 3 and 6 use it, so the capture idiom is
    written once.
  - Why a second matcher: `SignatureOf` prints the type parameters and `NormalizeSignatureEntry` keeps parameter names, which is
    what `MoveMember` and `ExtractMembers` entries (and their pinned tests) rely on, so those two stay as they are; callers of
    `MatchesSignature` write loose entries (`Run(int x)`, `Run(int)`).
  - Write the 8 tests of `MemberSelectionSignatureTests` in this step (the implementer writes them; the dispatcher runs them).
- Done when: `Build` 0 errors; the dispatcher runs `MemberSelectionSignatureTests`, `MoveMemberOverloadSelectionTests`
  (`Tests.Tools.Basic`) and the `ExtractMembers` tests: all pass (no `Tests.Engines.Basic` test references `MemberSelection` today).
- Defaults: types compare as written after whitespace normalisation (`int` and `System.Int32`, or `string?` and `string`, are
  different; a miss is NotFound with the real signatures listed, parent D2); parameter names and default values are ignored;
  `ref`/`out`/`in`/`params`/`this` are significant; type parameters of a generic method are not compared. Hypothesis to confirm with
  a test first: `ParseParameterList("(int)")` and `("(Foo)")` give a parameter whose `Type` is the written type with no identifier;
  if Roslyn parses it differently, the `?? p.Identifier.Text` fallback in the key covers it. Behaviour not specified here is a RESCOPE.
- Effort: M

### Step 3 - GetMethodSource accepts a signature in methodName
- Done: 6ea743a0, d5afc8ad. As built: the signature retry keeps `containerName` and is offered only when that signature is unique among the candidates.
- Files: `RoslynSentinel.Services.Basic/Navigation/WorkspaceReadNavigationService.cs`,
  `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs`, `RoslynSentinel.Common/ToolParams.cs`
- Depends on: Step 2 (pairs with Step 5)
- Lane: implementer
- Effect: behaviour-changing: `methodName: "Run(int x)"` or `"Run(int)"` selects that overload; an Ambiguous error among overloads of
  one type also offers the signature retry; a signature that matches no overload returns a not-found that lists the real signatures;
  the tool schema's `methodName` gains a description on a lean-core tool.
- Change:
  - `ToolParams` (the existing home of every shared parameter description; a constant, not logic, and no new top-level `Common`
    type): add one const `MethodNameWithSignature` with the text
    `The method or constructor name. For overloads add the parameter types: Run(int, string).` (88 characters; the same text is
    used by `ChangeSignature` in Step 6, one definition).
  - `WorkspaceReadNavigationTools.GetMethodSourceTool` (`:35`): `[Description(ToolParams.MethodNameWithSignature)]` on `methodName`.
    Leave the tool description's first sentence unchanged so `docs/generated/architecture_tools.md` is unaffected.
    `WorkspaceTools.GetMethodSourceTool` (`WorkspaceTools.cs:323`) is a delegator with the same parameters and needs no change.
  - In `WorkspaceReadNavigationService.GetMethodSource(ToolCallReason, string filePath, string methodName, string? containerName = null,
    CancellationToken)` (`:300`), at the top, before any lookup: `var signatureEntry = MemberSelection.TrySplitSignature(methodName,
    out var bareName); methodName = bareName;`. Every later path (the name match at `:358`,
    the case-insensitive fallback at `:361`, `FindLocalFunctions` at `:375`, `BuildMethodNotFoundErrorAsync` at `:411`,
    `BuildContainerMissDetailAsync` at `:416`) then sees the bare name, so none reports `Run(int x)` as a missing method name and the
    `lastDot` branch cannot misread a dotted parameter type.
  - After the name match and fallback (`:358-362`) and before the interface-yield rule (`:364-368`): remember
    `bareMatchCount = matches.Count`; when `signatureEntry` is not null keep only the matches where
    `MemberSelection.MatchesSignature(match, signatureEntry)`. If that leaves none while `bareMatchCount > 0`, return a new not-found:
    `ToolErrorCode.MethodNotFound` (the code `BuildMethodNotFoundErrorAsync` and `:421` use), `StructuredDetail` the same-named
    declarations as `AmbiguousCandidate` rows, the text naming the bare name, the entry searched, the declared signatures
    (`MemberSelection.SignatureEntryOf`) and a retry call built with `ToolCallHint.Call("GetMethodSource", ...)`. With a signature
    entry present the local-function fallback (`:375`) is skipped (a local function cannot be selected by signature), so a bare-name
    miss is the normal not-found for the bare name.
  - Extract the `AmbiguousCandidate` row construction from `BuildAmbiguousMethodError` (`:254`, `internal static`, one caller at
    `:430`; rows at `:263-272`) into one private static helper `BuildCandidateRows(...)` used by it and by the new not-found builder
    `BuildSignatureNotFoundError(...)` (no copy), and promote its local `const int candidateCap = 10` (`:256`) to a private const
    field used by both.
  - `BuildAmbiguousMethodError`: when every candidate shares one containing type (the overload case), add beside the `ReadFile` range
    retry a retry whose `methodName` is `MemberSelection.SignatureEntryOf(first candidate)` built with `ToolCallHint.Call`. When the
    candidates span types the existing `containerName` retries stay as they are (a signature retry there could re-select the same
    ambiguity). The existing candidate lines (`BuildSignature`, `:1729-1741`, `public void Run(int x)` form) are pinned by
    `GetMethodSourceTests.cs:335-364` and do not change.
  - Placement (checklist item 4): the service file is 2281 lines. The new code is the capture and reassignment at the top, the
    filter at the existing match site, one small builder and one extracted helper beside the existing builder; the signature logic
    lives in `MemberSelection` (Step 2). No plan in progress splits the file.
- Done when: `Build` 0 errors; the dispatcher then runs the Step 4 tests and `ClaudeLeanSchemaBudgetTests` (both must pass).
- Defaults: a plain-identifier `methodName` behaves exactly as today (`Run<T>` without parentheses now also finds `Run`, because the
  bare-name helper cuts at `<`; intended); a signature with a `containerName` applies both; constructors match through
  the class name as today (`GetMethodOrCtorName`, `:1722`); operators and destructors never match (unchanged); a partial method's
  definition and implementation both match and give Ambiguous (hypothesis, untested; leave it); unspecified behaviour is a RESCOPE.
- Effort: M

### Step 4 - tests for Step 3
- Done: 891089b6, 448d0d44
- Files: `RoslynSentinel.Tests.Tools.Basic/GetMethodSourceTests.cs`
- Depends on: Step 3 (pairs with Step 7)
- Lane: test-writer
- Effect: text-neutral
- Change: add the `GetMethodSourceTests` rows of the test table. Rows marked `*` must fail on the tree before Step 3.
- Done when: the ten new tests and the nine existing overload and ambiguity tests pass; for the `*` rows the report says why each fails
  on the earlier tree (argued from the code, not run).
- Defaults: asserts use `ErrorCode`, `StructuredDetail` candidates and source text, never message wording (checklist item 11).
- Effort: S

### Step 5 - the ChangeSignature target lookup narrows by container and signature
- Done: eebb1e86, a7f79fb9
- Files: `RoslynSentinel.Engines.Basic/SignatureEditEngine.cs`, `docs/current/INBOX.md`
- Depends on: Step 2 (pairs with Step 3)
- Lane: implementer
- Effect: text-neutral (new optional parameters that nothing passes yet)
- Change: all in `SignatureEditEngine` (2349 lines; the lookup itself lives here, so the narrowing belongs here; no plan splits it):
  - `FindChangeSignatureTargetAsync(Document, CompilationUnitSyntax, FilePathWrapper, string methodName, string? contextSnippet,
    string? lineBefore, string? lineAfter, CancellationToken)` (`internal static`, `:1042`, 2 callers at `:1140` and `:1165`) gains
    two trailing optional parameters `string? containerName = null, string? signatureEntry = null`. Right after `methodMatches` is
    built (the name match over `BaseMethodDeclarationSyntax`), when either is set: keep the matches where
    `SyntaxTargetResolver.ContainerMatches(match, containerName)` (when the container is not blank) and
    `MemberSelection.MatchesSignature(match, signatureEntry)` (when the entry is set). If that empties a non-empty set, throw
    `ToolNotFoundException` (the same exception type the snippet not-found in this lookup throws, so it maps to `NotFound`): message
    naming the bare name, the container, the entry and the declared signatures (`MemberSelection.SignatureEntryOf`), and a next call
    built with `ToolCallHint.Call("ChangeSignature", ...)` using the first declared entry; candidates built with
    `await document.GetTextAsync(...)` and, per unfiltered match, `SyntaxTargetResolver.DescribeNode(match, name, text)` (public,
    `:369`) passed to `SyntaxTargetResolver.BuildDeclarationCandidates(list, text, filePath.ToString())` (the pattern at
    `NameTargetLookup.cs:68-72`). If the set was empty before filtering, change nothing (the existing null return stays). Everything
    after that point is unchanged, so the interface-pair refusal
    (`FindInterfaceDeclarationOfPairAsync`) and `NameTargetLookup.RequireSingle` run on the narrowed set; in the snippet path restrict
    `candidates` to those whose `Node` is in the narrowed set before `ResolveBySnippetOrThrow`.
  - `ChangeSignatureAsync` (`:1145`) and `GetChangeSignatureTargetShapeAsync` (`:1130`) gain the same two trailing optional parameters
    (after `oldSignature` for `ChangeSignatureAsync`; after `cancellationToken` for the other) and pass them to
    `FindChangeSignatureTargetAsync`. `ChangeSignatureAsync` has 56 test callers, one of which passes positionally through
    `oldSignature` (`ChangeSignatureCallBindingTests.cs:31`), so trailing optional parameters break none.
  - Primary-constructor fallback (`ChangeSignatureAsync` calls `FindTypeWithPrimaryConstructor`, `:1173`, when the lookup returns
    null): a container does not narrow it, so leave a
    `// TODO: containerName does not narrow the primary-constructor path (two types with a primary constructor of the same name)`
    at that call and append one line to `docs/current/INBOX.md` (format in its header). A signature entry must not be silently
    ignored there: when `signatureEntry` is set, the lookup returned null and `FindTypeWithPrimaryConstructor` finds a type, throw
    `ToolNotFoundException` stating facts and options: that type's constructor is primary (its parameters), a signature entry selects
    declared methods and constructors only, and the same call without the signature edits the primary constructor (name the call
    with `ToolCallHint.Call`). When no such type is found, the existing refusal (`Refuse(...)` at `:1185`, with its
    `DeclarationNotFoundDetail` near-miss suggestions and its code) runs unchanged, so a misspelled name with a signature gets the
    same help as without one. The same wording note applies when the container or signature filter empties a non-empty set and the
    type also has a primary constructor: the declared-signatures list is of declared constructors, and the message says the primary
    constructor is not selectable by signature.
  - The existing ambiguity hint of the no-snippet path (`RequireSingle` with its `retryCall`, `:1066-1067`, which offers
    `contextSnippet`) is unchanged; callers learn the signature and container forms from the schema descriptions (Step 6).
- Done when: `Build` 0 errors; the dispatcher then runs the existing `ChangeSignature*` tests (all pass).
- Defaults: container and signature combine as AND filters; a null container and null entry leave behaviour exactly as today;
  unspecified behaviour is a RESCOPE.
- Effort: M

### Step 6 - ChangeSignature takes a container and a signature in methodName
- Done: a133810a
- Files: `RoslynSentinel.Services.Basic/Refactoring/CoreRefactoringService.cs`, `RoslynSentinel.Tools.Basic/CoreRefactoringTools.cs`
- Depends on: Steps 3 (the `ToolParams.MethodNameWithSignature` const) and 5
- Lane: implementer
- Effect: behaviour-changing: `ChangeSignature(methodName: "Run(string)", ...)` or `containerName: "Second"` selects that target; a
  container or signature that selects none returns a not-found listing the candidates; a container that still leaves several is
  Ambiguous; the tool schema gains `containerName` and a `methodName` description on a lean-core tool. Calls with neither behave
  exactly as today.
- Change:
  - `CoreRefactoringTools.ChangeSignatureTool` (`:27`) and `CoreRefactoringService.ChangeSignatureTool` (`:271`): add
    `string? containerName = null` after `oldSignature`, before `cancellationToken`. Tool: `[Description(ToolParams.ContainerName)]` with
    the same `[Consumes]` attribute `MemberTool.containerName` carries (`RefactoringStructuralTools.cs:37-38`), and
    `[Description(ToolParams.MethodNameWithSignature)]` on `methodName` (the const from Step 3). The one production call at
    `CoreRefactoringTools.cs:30` passes `oldSignature, cancellationToken` positionally: make both named and add
    `containerName: containerName`.
  - Service, inside the existing `try` (it opens at `:280`; `resolvedFilePath` is at `:279`): `var signatureEntry =
    MemberSelection.TrySplitSignature(methodName, out var bareName); methodName = bareName;`; pass `containerName` and
    `signatureEntry` by name to `ChangeSignatureAsync`
    (`:304`) and `GetChangeSignatureTargetShapeAsync` (`:313`), and `containerName` to `RecordSignatureChangedEffectAsync` (`:345`),
    which forwards it to `MemberEditEffectFacts.DescribeExistingAsync` (its `containerName` parameter, currently passed null at
    `:92`). The effect lookup swallows `ToolException` (`MemberEditEffectFacts.cs:84-87`), so an overload chosen by signature falls
    back to the docId-less effect; accepted. Messages at `:347` and `DescribeSignatureChange` then use the bare name.
  - Placement: `CoreRefactoringService.cs` is 852 lines. `RecordSignatureChangedEffectAsync` is private with one caller; the new
    `containerName` parameter goes last.
- Done when: `Build` 0 errors; the dispatcher then runs the Step 8 ChangeSignature tests, every existing `ChangeSignature*` test and
  `ClaudeLeanSchemaBudgetTests` (all pass).
- Defaults: a bare `methodName` and no container behave exactly as today; the not-found and ambiguous texts follow the tool authoring
  rules above; unspecified behaviour is a RESCOPE.
- Effort: M

### Step 7 - FindReferences exposes containingType
- Done: 6ae575ea
- Files: `RoslynSentinel.Tools.Basic/SymbolRelationshipTools.cs`
- Depends on: none (pairs with Step 4)
- Lane: implementer
- Effect: behaviour-changing: `FindReferences` accepts an optional `containingType` and forwards it; the tool is not lean-core, so
  0 of the schema headroom.
- Change: `FindReferencesTool` (`:64`) gains `string? containingType = null` with `[Description(ToolParams.ContainerName)]`, placed
  after `lineAfter` and before `includeTests` (the service's order); the call at `:76` names it: `containingType: containingType`.
  `SymbolRelationshipService.FindReferences` (`:352`) already takes and forwards it to `FindCallersWithTargetAsync` and
  `FindImplementationsForMemberAsync` for all three kinds, so no service change. The tool's `includeTests` default (`false`) differs
  from the service's (`true`); the call already names it.
- Done when: `Build` 0 errors; the dispatcher then runs the Step 8 FindReferences tests and the 16 existing `FindReferencesTool`
  test calls (named arguments after `kind`): all compile and pass.
- Defaults: a null or blank value behaves as today; the by-name engine branch compares the simple type name (`SymbolNavigationEngine.cs:1733`,
  `:2115`) and is plan 4's; unspecified behaviour is a RESCOPE.
- Effort: S

### Step 8 - tests for Steps 6 and 7
- Done: c9bd996f, 7f25f9f7
- Files: `RoslynSentinel.Tests.Tools.Basic/AmbiguousNameTargetCoreToolTests.cs`,
  `RoslynSentinel.Tests.Tools.Basic/ChangeSignatureDescriptionAndRefusalTests.cs` (the interface-pair test only),
  `RoslynSentinel.Tests.Tools.Basic/FindReferencesToolContainingTypeTests.cs` (new)
- Depends on: Steps 6 and 7 (pairs with Step 9)
- Lane: test-writer
- Effect: text-neutral
- Change: add the `ChangeSignature` rows to `AmbiguousNameTargetCoreToolTests` (fixture `InMemoryWorkspace.Create` with
  `Support.Basic.TestTools.CoreRefactoringTools`; its tests are at `:32`, `:47`, `:91`) and the `FindReferences` rows in a new file
  built on the `FindReferencesAmbiguityToolTests` fixture (`FakeWorkspaceManager.ReadWrite()`, `TestSolutionBuilder`), constructing
  the tool with `TestTools.SymbolRelationshipTools(IWorkspaceManager)` (`Tests.Support.Basic/TestTools.cs:139`) so the tool-level
  parameter is exercised. The same-name-in-two-types ChangeSignature fixture must use first lines that are identical in both types
  (this is the case the rejected snippet rewrite could not handle).
- Done when: the new tests pass and the existing ChangeSignature and FindReferences tests stay green.
- Defaults: asserts use `ErrorCode`, `StructuredDetail` candidates and file text, never message wording.
- Effort: S

### Step 9 - D35 tests first: the sibling-type precheck cases
- Done: 6374f99d (committed with Step 10)
- Files: `RoslynSentinel.Tests.Tools.Basic/MemberTargetToolTests.cs`
- Depends on: none (pairs with Step 8)
- Lane: test-writer
- Effect: text-neutral
- Change: add the three D35 rows of the test table using the existing `RemoveAsync` helper (`:203`). Caller fixture: class `B`
  declared first with `Foo(int x)` and a method `Use()` that calls `Foo(1)`, then class `A` with `Foo(int x)` and no callers; remove
  `Foo` with `containerName: "A"`. Implementation fixture: `B` declared first with `virtual Foo()` and a subclass `C : B` that
  overrides it, then `A` with `virtual Foo()` and no override; same removal. Declaration order matters (the file-scoped lookup takes
  the first same-keyed declaration; order inferred, not verified).
- Done when: both `..._IsNotRefused` tests FAIL with an InvalidArgument refusal on the unfixed tree and the control passes; the
  report quotes the failures. Steps 9 and 10 land as one commit, so the red tests never reach the baseline.
- Defaults: if the caller test already passes, stop with RESCOPE (D35's premise does not hold for this shape; check with the owner,
  do not run Step 10); if only the implementation test passes, report it and continue. Assert `ErrorCode` and file text only.
- Effort: S

### Step 10 - the Member(remove) precheck passes the container (D35)
- Done: 6374f99d, 16d0889f
- Files: `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs`
- Depends on: Step 9
- Lane: implementer
- Effect: behaviour-changing: removing `A.Foo` with `containerName: A` is no longer refused for callers or implementations of an
  unrelated `B.Foo`.
- Change: in `MemberRemoveAsync` (`:810`, lines `:840-841`) add `containingType: containerName` to the named arguments of
  `_symbolNavigationEngine.FindCallersAsync(...)` and `FindImplementationsForMemberAsync(...)` (both take `containingType` as the
  sixth parameter after `lineAfter`; the file-scoped engine branch applies `FilterByContainingTypeStrict`,
  `SymbolNavigationEngine.cs:1627` and `:2039`). Placement: a two-line edit in a 1609-line file.
- Done when: `Build` 0 errors; the Step 9 tests pass; `MemberRemoveTests` and `MemberTargetToolTests` stay green.
- Defaults: a null or blank `containerName` passes null (behaviour unchanged); the by-name branch (`:1732`) is not reached from this
  precheck and is plan 4's.
- Effort: S

### Step 11 - regenerate pins and close
- Done: f6670a40 and the closing commit. claude-lean schema total 50708 of 51000. Added with the owner during the run: baf917e7 (the `ChangeSignature` signature-miss retry keeps `containerName`), 97257312 (precheck test for an implemented interface member).
- Files: tool-surface goldens, `docs/known-long-message-pins.txt` if it moves, this plan, the parent plan, `docs/current/TODO.md`,
  `docs/current/plans/closed/plan_resolver_reads_and_ratchet.md`
- Depends on: Steps 1-10
- Lane: main session
- Effect: text-neutral
- Change:
  - Run `.\scripts\Test-ClaudeLeanSurface.ps1`; add `-Regenerate` only if a doc is stale (no description first sentence changes, so
    `architecture_tools.md` should not move). Record the new total against the 51000 budget.
  - Regenerate the tool-surface goldens once: `RunTest(scope: project, scopeName: RoslynSentinel.Tests.Harness, filter:
    "FullyQualifiedName~ToolSurface", environment: {ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN: "1"})` (it writes the files and fails by
    design; re-run without the variable), then the same for `RoslynSentinel.Tests.ModelEval` with filter
    `FullyQualifiedName~EvalToolSurfaceParityTests` (quoted from `plans/closed/plan_json_toolset_definitions.md:527-530`; confirm the
    filter still selects tests). Review each diff: only `GetMethodSource`, `ChangeSignature` and `FindReferences` lines change.
  - `MessageTextRatchetTests` and `docs/known-long-message-pins.txt`: refresh only for a flipped or added pin.
  - No contract skeleton is used (each step lands complete code, and Step 2 precedes every user of its members), so there is no stub
    sweep.
  - Parent plan: the D24, D26, D28 and D34 amendments and the plan 3 and 4 Progress rows were written when this plan was approved;
    now set row 3 to done and row 4 to next. TODO.md: remove the plan 3 `[READY]` line (the plan closes) and keep plan 4's. Plan 4's
    stub already carries the `Search` signature and `symbolKind` items and the `QuerySymbolRelationships`/`GetTypeInfo`
    `containerName` items.
  - Run the full suite once; compare with the baseline (0 failed). Close this plan to `plans/closed/`.
- Done when: full suite 0 failed; `Build` 0 errors; the plan reads IMPLEMENTED.
- Defaults: a golden diff touching any other tool is a RESCOPE.
- Effort: S

## Test table

Fixtures are in-process. `TFB` = `FakeWorkspaceManager.ReadOnly()` with `TestSolutionBuilder.CreateSolutionWithProject`
(`GetMethodSourceTests.Setup`, overload fixture class `A` with `Run(int x)` and `Run(string s)` at `:343`; each test sets its own
solution with `SetTestSolution`); `IMW` = `InMemoryWorkspace.Create` with `Support.Basic.TestTools.CoreRefactoringTools` (ChangeSignature)
or `RefactoringStructuralTools` (Member) and the `RemoveAsync` helper (`MemberTargetToolTests.cs:203`); `FRW` = `FakeWorkspaceManager.ReadWrite()`
with `TestSolutionBuilder`; `P` = parsed syntax trees. `*` = would fail on the tree before the step that makes it pass (argued from the
code and stated in the test step's report; only the Step 9 tests are actually run red, because they land before their fix).

| Test (class.method) | Behaviour | Fixture | Asserts | Pass criterion |
| --- | --- | --- | --- | --- |
| `MemberSelectionSignatureTests.NamesIgnored_BothFormsMatch` (Step 2) | `Run(int x)` and `Run(int)` match `int Run(int x)` | P | bool | both true |
| `MemberSelectionSignatureTests.DifferentTypes_DoNotMatch` | `Run(string)` against `Run(int x)` | P | bool | false |
| `MemberSelectionSignatureTests.Constructor_Matches` | `Svc(int)` against `public Svc(int a)` | P | bool | true |
| `MemberSelectionSignatureTests.GenericMethod_BareParameterTypes_Match` | `Run<T>(T)` and `Run(T)` | P | bool | true |
| `MemberSelectionSignatureTests.RefOutParams_AreSignificant` | `Run(ref int)` against `Run(ref int x)` yes, against `Run(int x)` no | P | bool | as stated |
| `MemberSelectionSignatureTests.DottedType_Matches` | `Run(System.Text.StringBuilder)` | P | bool | true |
| `MemberSelectionSignatureTests.SignatureEntryOf_RoundTripsThroughMatchesSignature` | each overload's entry matches itself and only itself | P | bool per overload | true, others false |
| `MemberSelectionSignatureTests.NameOf_StripsSignatureAndTypeParameters` | `Run(int x)`, `Run<T>(T)`, `Run` | P | string | `Run` each |
| `GetMethodSourceTests.SignatureInMethodName_SelectsTheNamedOverload`* (Step 4) | `Run(int x)` returns the `int` overload | TFB | `IsError` false, source text | `Run(int x)` body, not `Run(string s)` |
| `GetMethodSourceTests.SignatureWithoutParameterNames_SelectsTheOverload`* | `Run(string)` | TFB | source text | the `string` overload |
| `GetMethodSourceTests.SignatureMatchesNothing_ReturnsMethodNotFoundListingSignatures`* | `Run(double)` | TFB | `ErrorCode` MethodNotFound, `StructuredDetail` two candidates | both overloads listed |
| `GetMethodSourceTests.SignatureForUnknownName_StaysMethodNotFound` (control, passes before and after) | `Missing(int)` | TFB | `ErrorCode` MethodNotFound, no candidates | pass |
| `GetMethodSourceTests.ConstructorSignature_SelectsOneOfTwoConstructors`* | `Svc(int)` | TFB | source text | the `int` constructor |
| `GetMethodSourceTests.SignatureWithContainerName_AppliesBoth`* | two types each with `Run(int)`, container plus signature | TFB | source text | the named type's `Run(int)` |
| `GetMethodSourceTests.DottedParameterType_SelectsTheOverload`* | `Run(System.Text.StringBuilder)` | TFB | source text, no qualified-name refusal | the overload |
| `GetMethodSourceTests.GenericMethodSignature_SelectsTheOverload`* | `Run<T>(T)` | TFB | source text | the generic overload |
| `GetMethodSourceTests.InterfaceAndImplementation_WithSignature_ReturnsTheImplementation`* | interface-yield with a signature | TFB | source text | implementation |
| `GetMethodSourceTests.OverloadAmbiguity_OffersASignatureRetryCall`* | the Ambiguous error among same-type overloads offers a `GetMethodSource(` call with `methodName: "Run(int)"`-style signature; call shape is what is under test (same precedent as `ChangeSignature_OverloadsWithoutSnippet_AmbiguousHintIsAValidChangeSignatureCall`) | TFB | message contains the call head and `ToolCallHint.Validate("GetMethodSource", ...)` is empty | pass |
| `AmbiguousNameTargetCoreToolTests.ChangeSignature_SignatureInMethodName_ChangesOnlyThatOverload`* (Step 8) | `Run(string)` against `Worker.Run(int)`/`Run(string)` | IMW | file text: only the `string` overload changed | pass |
| `AmbiguousNameTargetCoreToolTests.ChangeSignature_ContainerName_ChangesTheNamedTypesMethod`* | `First.Calc` and `Second.Calc` with identical first lines, `containerName: Second` | IMW | file text | only `Second.Calc` changed |
| `AmbiguousNameTargetCoreToolTests.ChangeSignature_ContainerAndSignature_Combine`* | two types, each two overloads | IMW | file text | only the named type's named overload changed |
| `AmbiguousNameTargetCoreToolTests.ChangeSignature_ContainerStillLeavesOverloads_IsAmbiguousAndWritesNothing`* | container with two overloads, no signature | IMW | `ErrorCode` Ambiguous, file unchanged | pass |
| `AmbiguousNameTargetCoreToolTests.ChangeSignature_SignatureMatchesNothing_IsNotFoundListingSignatures`* | `Run(double)` | IMW | `ErrorCode` NotFound, `StructuredDetail` candidates, file unchanged | pass |
| `AmbiguousNameTargetCoreToolTests.ChangeSignature_ConstructorSignature_ChangesThatConstructor`* | `Svc(int)` | IMW | file text | only that constructor changed |
| `AmbiguousNameTargetCoreToolTests.ChangeSignature_ContainerPlusSnippet_NarrowsBoth`* | container and a snippet into the declaration | IMW | file text | the one declaration changed |
| `AmbiguousNameTargetCoreToolTests.ChangeSignature_SignatureOnPrimaryConstructorType_IsNotFound`* | a signature entry for a type whose only constructor is primary (a `ToolNotFoundException`, not the generic near-miss refusal) | IMW | `ErrorCode` NotFound, file unchanged | pass |
| `AmbiguousNameTargetCoreToolTests.ChangeSignature_MisspelledNameWithSignature_KeepsTheNearMissRefusal` (control) | `Rnu(int)` still gets the existing declaration-not-found refusal and its code | IMW | `ErrorCode` same as the bare misspelled name, file unchanged | pass |
| `ChangeSignatureDescriptionAndRefusalTests` interface-pair test (`:280`, existing) plus new `ChangeSignature_SignatureOnInterfacePair_StillRefusedAsTargetIneligible` | D31 still applies after narrowing | IMW | `ErrorCode` TargetIneligible, file unchanged | pass |
| `FindReferencesToolContainingTypeTests.FindReferences_ContainingType_ResolvesTheNamedTypesMember`* (Step 8) | two types with `Run()`, `containingType: First`, no `filePath` | FRW | not an error, references of `First.Run` | pass |
| `FindReferencesToolContainingTypeTests.FindReferences_ContainingTypeWithFilePath_ResolvesTheNamedTypesMember`* | same with `filePath` | FRW | not an error | pass |
| `FindReferencesToolContainingTypeTests.FindReferences_NoContainingType_StillAmbiguous` (control) | same fixture without it | FRW | `ErrorCode` Ambiguous | pass |
| `MemberTargetToolTests.Remove_SameNameCallerOnSiblingTypeDeclaredFirst_WithContainer_IsNotRefused`* (Step 9, fixed by Step 10) | D35, callers | IMW | `IsError` false, after text keeps `B.Foo` and loses `A.Foo` | pass |
| `MemberTargetToolTests.Remove_SameNameImplementationOnSiblingTypeDeclaredFirst_WithContainer_IsNotRefused`* | D35, implementations | IMW | `IsError` false, file text | pass |
| `MemberTargetToolTests.Remove_CallerOnTargetType_WithContainer_IsStillRefused` (control) | the precheck still refuses real callers | IMW | `ErrorCode` InvalidArgument, file unchanged | pass |

Existing tests to keep green: the nine overload and ambiguity tests in `GetMethodSourceTests` (`:227`, `:283`, `:314`, `:335`,
`:366`, `:389`, `:419`, `:443`, `:462`), including `GetMethodSource_QualifiedName_MessageAsksForBareNameAsync` (`:185`); the
`ChangeSignature` tests in `AmbiguousNameTargetCoreToolTests` (method lines `:32`, `:47`, `:91` and the snippet tests);
`FindReferencesAmbiguityToolTests`; `MemberRemoveTests` (`:156`, `:185`, `:240`, `:698`). Blast radius: `GetMethodSource` 1 production
caller, 35 test calls of the tool (all pass `containerName` by name) and 3 direct service calls; `ChangeSignature` service method 1
production caller (the tool) and the tool 27 test calls (everything after `parameters` by name), `ChangeSignatureAsync` 56 test calls;
`FindReferencesTool` 0 production callers and 16 test calls (named after `kind`). The corpus project (parent D7) hosts adapters for
candidate-query resolvers; these tools resolve in their own paths and are not adapters, so their selection is covered by the tests
above. Not tested: the retry call in the signature-not-found messages of `GetMethodSource` and `ChangeSignature` (hand-written calls built
with `ToolCallHint.Call`, checked by `ToolHintRatchetTests`; asserting them needs message text, checklist item 11). The Ambiguous
retry call of `GetMethodSource` is tested (row `OverloadAmbiguity_OffersASignatureRetryCall`, where the call shape is the subject).

Schema delta (claude-lean, headroom 646 characters for both the Advanced and the Basic report, 28 tools each):
`GetMethodSource.methodName` description 88 plus property overhead, `ChangeSignature.methodName` description 88 plus overhead,
`ChangeSignature.containerName` 84 plus property overhead (`ToolParams.ContainerName`), `FindReferences` 0 (not lean-core). Estimated
about 400 in total including JSON overhead; the measured figure is recorded in Step 11, and the 646 spare is the limit (raise rule below).

## Tool probes

No semantic move, rename or `MoveMember` route is used: each C# step is a direct edit in existing files through `Member` or
`ReplaceSnippet`. Step 11 uses `RunTest` with an `environment` parameter, as plan 2 Step 18 did. No other route needs a probe.

## Out of scope

Parent D3 and D32; plans 1 and 2; plan 4 (read-side picks, D19, helper deletion, ratchet, `Search` selectors,
`QuerySymbolRelationships` and `GetTypeInfo` selectors); the hash selector (parked idea); lookup facts and a renderer (Phase 5);
`GetCallGraph` and every other tool's selectors (add when they bite, per the Step 1 doc); the selector eval (D27); a signature
selector on `FindReferences` (its by-name path is plan 4's); a container filter on `ChangeSignature`'s primary-constructor path
(TODO plus INBOX line in Step 5).

## Risks and open decisions

- No owner decision is open.
- Hypotheses to confirm in the steps: `SyntaxFactory.ParseParameterList` on a types-only list (Step 2); a partial method's definition
  and implementation both matching (Step 3); the file-scoped precheck taking the first same-keyed declaration in document order
  (Step 9).
- `ChangeSignature` effect facts: an overload chosen by signature gets the docId-less edit effect, because the effect lookup swallows
  its ambiguity (Step 6); accepted, revisit if edit-effect notes matter there. The `containerName` forwarded to that lookup is
  untested (the swallow makes it unobservable).
- Error codes for one cause now differ by tool (`GetMethodSource` `MethodNotFound`, `ChangeSignature` narrowing `NotFound` like the
  snippet not-found in the same lookup, the existing `ChangeSignature` name-miss `TargetIneligible`); unifying them belongs to
  `plan_error_codes_follow_cause`.
- Schema budget: claude-lean total 50354 of 51000 (headroom 646, local report `.roslynsentinel/schema-sizes/claude-lean-Advanced.txt`,
  2026-12-09; tracked source: `AdvancedTotalBudget = 51000`, `ClaudeLeanSchemaBudgetTests.cs:49`); if the measured total exceeds
  51000, raise to the measured size rounded up to the next 500 per `references/reference_changing_claude_lean_tools.md`.
