# Plan: resolver foundation - shared home, test corpus, exact containers, no silent preference

**Status:** IMPLEMENTED 2026-12-09. All 19 steps done, code HEAD `e6e0b312`, full suite green there (0 failed); baseline `1c083d5f`. Commits: 26f7aba9, 4d52c0fb, 0fc0405e, e9039df0, 2ae2fc5a, dea629c2, c1761350, ad9b17be, 8cba13d3, cc86a00a, c6cdcdca, 643cab6b, 15353340, c26f6592, 66dd2e86, 809dc1a8, edf6d0bc, d66443c1, 7897b48f, 0091ec7f, 3719f19d, 03e87b2d, 9c8b7340, 4e1d42b0, 370ff17f, e6e0b312.

**Part of:** [plan_shared_symbol_resolver_refuses_wrong_targets](../plan_shared_symbol_resolver_refuses_wrong_targets.md), plan 1 of 3.

## Problem

Lookups act on targets the caller did not name. See the
[finding](../../findings/closed/finding_lookups_pick_wrong_target_on_first_match_or_fallback.md).

## Decision

- 2026-12-08, Readiness (plan-design): independent review clean at `ad025794718f9596c6d78d7f4c36620533800d77`;
  owner approved the plan the same day.
- 2026-12-08, implement-plan: staleness review clean at `1c083d5f` (envelope plan closed; the two commits after
  `410df6c8` are docs and a script only, so HEAD is the test baseline). Owner present; mode Batched, with
  implementer-senior used wherever it is faster than splitting to Haiku tiers.

The parent's Decision log (D1-D38) is binding. This plan builds D7, D8, D9, D10, D15, D22, D29, D30, D31, D32,
D33, D37, D38, the D6 tests for SafeDelete, InlineMethod, InlineClass and Member replace/remove, and (for SafeDelete only)
D11. Owner scope (2026-12-08):

- The tool-naming builders split out; `NameTargetLookup` and `SyntaxTargetResolver` move to `Engines.Core`.
- A resolver test project with a shared ambiguity corpus.
- Exact container matching for Member replace, remove and view, ReadFile, summary comments and the enum probe.
- Member(remove) and attribute edits no longer prefer a type over its own constructor; Member(remove) honours
  `preferredTarget` (D33). SummaryComment add and remove lose their constructor default (D37).
- No interface-or-implementation pick for callers that already take a selector.
- Callers in the code transforms, `AnalyzeMethod`, `GetMethodComplexity` and asyncify tools keep today's
  behaviour through an `[Obsolete]` helper. Nothing else changes in those four groups.
- Three wrong-target write fixes: SafeDelete first (the only one likely in use), InlineMethod and InlineClass
  late.

**Simplest version (checklist 7):** the shared resolver is `NameTargetLookup` plus `SyntaxTargetResolver`, moved
and hardened in place. No new request or result API: replacing about 100 call sites has no one-step tool route.

## Execution rules

Run mode: Batched - 19 steps over several projects.

- Tests assert exception type, `ToolErrorCode`, typed candidate fields, `StructuredDetail` or parsed syntax,
  never message text (`MessageTextRatchetTests`).
- The candidate query keeps returning an empty list and never throws: `RemoveMemberAsync` needs `null`, not
  NotFound, to reach type deletion.
- Typed candidates attach to an ambiguity error only when `ResolveBySnippetOrThrow` gets `filePath:`. Every
  call that loses a preference or fallback in Steps 9-13 passes it.
- `DeclarationModifierEngine` and `StaticConversionEngine` change in one commit (`TryApplyStaticConversionAsync`
  is safe only while both resolve the same way).
- Tool error and hint text carries facts and options only, never policy; a not-found error states what was
  searched and names the next call (`plan-design` skill, "Tool authoring rules").
- Implementers never run tests or `scripts/Generate-ArchitectureMap.ps1` (it runs `dotnet test`). The dispatcher
  runs the "Done when" tests, one `Build`/`RunTest` at a time, regenerates files under `docs/generated/` when a
  freshness test asks, and edits the `docs/current/` files a step lists.
- After Step 5 the dispatcher reloads the solution (`LoadSolution`) before Step 6.
- Tool-description and schema changes (Steps 8, 10, 12, 18) change the tool-surface goldens in `Tests.Harness` and
  `Tests.ModelEval` (28 cases red from Step 8 on). The dispatcher regenerates them once after Step 13 and again after
  Step 18 per `reference_changing_claude_lean_tools.md` (`ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1`, then
  re-run without it) and commits the golden files with `Plan:`.
- New `CS0618` warnings are expected from Step 7 on; compare other warnings with
  `docs/known-build-warnings.*.txt`.
- Additions to files over 1500 lines (checklist 4): `SymbolNavigationEngine`, `BasicRefactoringEngine`,
  `SignatureEditEngine`, `StructuralRefactoringEngine`, `RefactoringStructuralService` and
  `WorkspaceReadNavigationService` get in-place edits. The one new member there (Step 14) is private and used
  only by its neighbour.

Overlap and baseline (D23): starts only after
[plan_result_envelope_status_message_warnings_findings](./plan_result_envelope_status_message_warnings_findings.md)
reads IMPLEMENTED (Steps 12-16 were open on 2026-12-08, with uncommitted edits in `Services.Basic` BuildTest and
GitOps). Before Step 1 the dispatcher takes the HEAD hash with `Git(operation: log, count: 1)` after that plan's
closing commit, writes it into the run tracker as the baseline, and runs the full suite there once if that plan
recorded no run at that hash. Line numbers below were read on 2026-12-08 between `c2d0d645` and `56867256`; find
sites by member name, not by line.

Short names: EC = `RoslynSentinel.Engines.Core`, EB = `RoslynSentinel.Engines.Basic`,
EA = `RoslynSentinel.Engines.Advanced`, SB = `RoslynSentinel.Services.Basic`,
TR = `RoslynSentinel.Tests.Resolution` (new), TEB = `RoslynSentinel.Tests.Engines.Basic`,
TEA = `RoslynSentinel.Tests.Engines.Advanced`, TTB = `RoslynSentinel.Tests.Tools.Basic`,
TTA = `RoslynSentinel.Tests.Tools.Advanced`.

### Sizing

Tiers from `.claude/implementer-tiers.json` (D0: 3 files, 10 edits; D1: 3 files, 15 edits; S2: 2 ops, 25 files,
100 sites, 3 projects; S3: 2 ops, 200 files, 500 sites, 14 projects). The file limit counts `.cs` files. Edit
counts are estimates.

| Step | `.cs` files | Edits | Call sites | Projects | Limit | Lane | Effort |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 SafeDelete target | 2 | 6 | 0 | 2 | D0 | implementer | S |
| 2 prepare the split | 1 | 11 | 0 | 1 | D1 | implementer | S |
| 3 split the builders | 8 (+ 1 txt) | 2 ops | 26 | 3 | S2 | implementer-sweep | S |
| 4 move to Engines.Core | about 40 | 2 ops | about 120 | 7 | S3 | implementer-sweep | S |
| 5 test project | 3 (+ csproj, slnx) | 6 | 0 | 1 | over D1 | implementer-senior | S |
| 6 corpus | 3 | new | 0 | 1 | n/a | test-writer | M |
| 7 skeleton | 2 | 7 | 0 | 1 | D0 | implementer | S |
| 8 container matcher | 10 | about 22 | 9 | 5 | over D1 | implementer-senior | M |
| 9 Member replace, enum probe | 5 | about 12 | 3 | 4 | over D1 | implementer-senior | M |
| 10 Member remove | 8 | about 25 | 6 | 4 | over D1 | implementer-senior | M |
| 11 view and ReadFile | 3 | 6 | 1 | 3 | D1 | implementer | S |
| 12 summary comments | 6 | about 18 | 0 | 6 | over D1 | implementer-senior | S |
| 13 modifiers, attributes, signatures | 6 | about 25 | 13 | 3 | over D1 | implementer-senior | M |
| 14 ChangeSignature pair | 2 | 3 | 1 | 2 | D0 | implementer | S |
| 15 callers to the obsolete helper | 16 | 42 | 42 | 2 | S2 | implementer-sweep | S |
| 16 strict RequireSingle | 6 | about 13 | 0 | 4 | over D1 | implementer-senior | M |
| 17 InlineMethod | 3 | 4 | 0 | 3 | D0 | implementer | S |
| 18 InlineClass | 4 | 9 | 1 | 4 | over D1 | implementer-senior | S |
| 19 close | 1 (+ docs) | 4 | 0 | 1 | D0 | implementer | S |

Pairs (disjoint files; the lanes edit, the dispatcher builds once): 1 with 2; 15 with 10; 12 with 14; 17 with 11.
Everything else is sequential.

## Steps

### Step 1 - SafeDelete refuses a snippet that does not select the named symbol
- Done: 26f7aba9, 4d52c0fb (BUG_73 test passed a wrong `lineBefore` the old path ignored)
- Lane: implementer; effort S
- Files: `EB/StructuralRefinementEngine.cs`, `TEB/SafeDeleteTargetTests.cs` (new)
- Depends on: none
- Effect: behaviour-changing. A `contextSnippet` outside every declaration of `symbolName` is NotFound, also
  with one declaration. A snippet inside a nested same-named declaration (a constructor) selects it, not the
  enclosing type.
- Change: in `SafeDeleteSymbolAsync(FilePathWrapper, string, string?, string?, string?, CancellationToken)`
  (about `:168`): a non-blank snippet is always resolved, whatever `candidates.Count` is (0 candidates keeps
  today's not-found).
  - Use `SnippetLookup.Resolve(sourceText, contextSnippet, lineBefore, lineAfter)` and look at all of
    `result.Matches`. No match at all: `SnippetLookup.ResolveOrThrow(...)` throws as today.
  - The extent of a candidate is the `FullSpan` (doc comment included) of the node itself, or of the declaration's
    parent (field or local statement) for a `VariableDeclaratorSyntax`. The owner of a match is the candidate
    (not `declared`) with the shortest extent containing the match's first non-whitespace position.
  - Matches with no owner are ignored. Exactly one distinct owner: that is the target. Two or more distinct
    owners: `SnippetLookup.ResolveOrThrow(...)` (Ambiguous). None: the existing `ToolNotFoundException`.
  - Delete the `// TODO: align ...` comment. The blank-snippet path is unchanged.
- Tests: `SafeDeleteTargetTests`: `SingleCandidate_SnippetOutsideIt_IsNotFound`,
  `SnippetOnOwnConstructor_RemovesOnlyTheConstructor`, `SnippetOnClassLine_RemovesTheClass`,
  `SnippetAlsoMatchingElsewhere_RemovesTheNamedSymbol`, `SnippetOnDocCommentLine_RemovesThatSymbol`
- Done when: `Build` 0 errors; `SafeDeleteTargetTests`, `BugFixTests`, `DeepFunctionalVerificationTests`,
  `RemoveNodeCharacterizationTests`, `MemberRefactoringTests` pass.
- Defaults: unspecified behaviour is a RESCOPE.

### Step 2 - prepare the builder split
- Done: 0fc0405e
- Lane: implementer; effort S
- Files: `EB/SyntaxTargetResolver.cs`
- Depends on: none
- Effect: text-neutral
- Change: (a) make `BuildDeclarationCandidates` (internal), `IsTopLevelType` and `NamespaceOf` (private)
  public. (b) Prefix `SyntaxTargetResolver.` to every unqualified call from the seven members moved in Step 3
  to a member that stays: `NormalizeTypeName` (2), `ContainingTypeMatches` (2),
  `PreferNonInterfaceMember(ResolveCandidates(...))` (1), `BuildDeclarationCandidates` (1),
  `BuildHintForCandidates` (1). Needed because `MoveMember` does not qualify them (probe record below).
  (c) In `BuildOverloadHintForCandidates`' doc comment (about `:490`), qualify
  `<see cref="SyntaxTargetResolver.BuildHintForCandidates"/>`.
- Done when: `Build` 0 errors.
- Defaults: unspecified behaviour is a RESCOPE.

### Step 3 - split the tool-naming builders out
- Done: e9039df0 (`MoveMember` refused; the Defaults fallback ran; TOOL-GAPs in TODO.md)
- Lane: implementer-sweep; effort S
- Files: `EB/SyntaxTargetResolver.cs`, `EB/SyntaxTargetMessages.cs` (new), `EB/MemberEditEngine.cs`,
  `EB/SymbolNavigationEngine.cs`, `SB/Navigation/WorkspaceReadNavigationService.cs`,
  `TEB/GenericContainerNameTests.cs`, `TEB/OverloadAmbiguityHintTests.cs`, `TEB/PathCaseCallerSuppliedTests.cs`,
  `docs/known-services-namespace-users.txt`
- Depends on: 2
- Effect: text-neutral
- Change: `MoveMember(sourceClassName: "SyntaxTargetResolver", targetClassName: "SyntaxTargetMessages",
  memberNames: ["BuildContainerNotFoundMessage(SyntaxNode, string)",
  "BuildContainerNotFoundMessage(SyntaxNode, string, bool)", "BuildContainerNotFoundMessageAsync",
  "BuildContainerMissDetailCore", "BuildContainerMissDetailAsync", "BuildOverloadHintForCandidates",
  "DeclarationLine"])`. Then change `public class SyntaxTargetMessages` to `public static class`, remove
  `using RoslynSentinel.Services.Core.Hints;` from `SyntaxTargetResolver.cs`, and in the baseline replace the
  `EB/SyntaxTargetResolver.cs` line with `EB/SyntaxTargetMessages.cs`. Sites: 8 production, 18 test.
- Done when: `Build` 0 errors; `GenericContainerNameTests`, `OverloadAmbiguityHintTests`,
  `PathCaseCallerSuppliedTests`, `LayeringRatchetTests` pass.
- Defaults: if `MoveMember` refuses, `CreateFile` the new class with the seven members copied, repoint the 26
  sites with `ReplaceSnippet` batches, remove the old members with `Member(operation: remove)`, and report
  `TOOL-GAP:`.

### Step 4 - move both helpers to Engines.Core
- Done: 2ae2fc5a (one two-file `MoveFile`: 48 files, 720 references)
- Lane: implementer-sweep; effort S
- Files: `RoslynSentinel.Common/NameTargetLookup.cs` and `EB/SyntaxTargetResolver.cs` to `EC/Resolution/`
  (about 40 caller files rewritten by the tool); `docs/known-services-namespace-users.txt` (remove the
  `NameTargetLookup` line); `docs/known-common-root-namespace-files.txt` (remove `NameTargetLookup`);
  `docs/current/references/reference_architecture_map.md`, `reference_common_family_map.md`,
  `reference_not_found_error_inventory.md`
- Depends on: 1, 3
- Effect: text-neutral
- Change: first remove `NameTargetLookup`'s `using RoslynSentinel.Services.Core.Hints;` and the
  `<see cref="ToolCallHint.Call(...)"/>` in its `retryCall` doc comment (write the name as plain text). Then
  `MoveFile(moves: [both], namespaceHandling: update, addProjectReferences: true)`. New namespace:
  `RoslynSentinel.Engines.Core.Resolution`.
- Done when: `Build` 0 errors; `LayeringRatchetTests`, `CommonFamilyNamespaceRatchetTests`,
  `ErrorPolicyKindRatchetTests`, `FirstMatchRatchetTests`, `ToolHintRatchetTests`, `NameTargetLookupTests`,
  `ArchitectureDocFreshnessTests` pass.
- Defaults: if the two-file call is refused, move one file per call (`NameTargetLookup` first). A new
  accessibility error is fixed by widening only the named member. Baselines are edited only for these entries.

### Step 5 - resolver test project
- Done: dea629c2
- Lane: implementer-senior; effort S
- Files: `RoslynSentinel.Tests.Resolution/` (new): `RoslynSentinel.Tests.Resolution.csproj` (shape of
  `RoslynSentinel.Tests.Engines.Advanced.csproj`), `AssemblyInfo.cs`, `LeakDetectorSetUp.cs` (both as there),
  `SmokeTests.cs`; `RoslynSentinel.slnx`; `docs/generated/architecture_projects.md` (the dispatcher regenerates
  it after the build)
- Depends on: none (not paired with another step: the solution file changes)
- Effect: text-neutral
- Change: project references: Common, Engines.Core, Engines.Basic, `RoslynSentinel.Tests`
  (`FakeWorkspaceManager`, `TestSolutionBuilder`), `Tests.Support.Basic`. No Advanced reference. Namespace
  `RoslynSentinel.Tests.Resolution`.
- Tests: `SmokeTests.Project_Loads`
- Done when: `Build` 0 errors; `SmokeTests`, `TestNamespaceRatchetTests`, `ArchitectureDocFreshnessTests` pass.
- Defaults: check with `git check-ignore` that no new path is ignored.

### Step 6 - shared ambiguity corpus (D7)
- Done: c1761350 (19 rows; the interface cases wait for Step 16, the wrong-case and wrong-qualifier cases for Step 8)
- Lane: test-writer; effort M
- Files: `TR/Corpus/AmbiguityCorpus.cs`, `TR/Corpus/ResolverAdapters.cs`, `TR/ResolverConformanceTests.cs` (all new)
- Depends on: 4, 5
- Effect: text-neutral
- Change: sources built with `TestSolutionBuilder.CreateSolution(root, params TestProjectSpec[])`. Records
  `AmbiguityCase(string Id, string Name, string? Container, string? Snippet, ExpectedOutcome Expected,
  IReadOnlyList<ExpectedTarget> Targets, ExpectedOutcome? SingleExpected = null)`,
  `ExpectedTarget(string FilePath, int Line)`, enum `ExpectedOutcome { Resolved, NotFound, Ambiguous }`.
  NEW-DTO: test-only corpus rows; no existing type holds an input plus its expected outcome.
  - `Expected` and `Targets` describe the candidate query. `SingleExpected` overrides `Expected` for the
    `RequireSingle` adapter where it differs (partial types: `Resolved`, any one of `Targets`).
  - Cases: overloads; same member name in unrelated types; interface member against implementation including
    explicit (added in Step 16); positional record properties including `R(Foo Foo)`; same type name in two
    namespaces and two projects; partial and nested types; constructor against type name; `int a, b;`; local
    function against method.
  - Count to outcome, all adapters: 0 NotFound, 1 Resolved, 2+ Ambiguous.
  - Adapter 1 (cases without a snippet), over every document:
    `ResolveCandidates(..., includeLocalFunctions: true, includePositionalRecordProperties: true)` then
    `FilterByContainingTypeStrict`.
  - Adapter 2 (cases without a snippet): that candidate set's nodes into `NameTargetLookup.RequireSingle`
    (null = NotFound).
  - Adapter 3 (cases with a snippet): per document that has candidates, `ResolveBySnippetOrThrow` with
    `hintBuilder` `(_, _, _) => string.Empty`. Across documents a `ToolNotFoundException` counts as zero, a
    returned candidate as one, and any `ToolAmbiguousMatchException` makes the case Ambiguous.
- Tests: `ResolverConformanceTests.CandidateQuery_MatchesCorpus`, `RequireSingle_MatchesCorpus`,
  `SnippetResolution_MatchesCorpus` (`TestCaseSource` over the corpus)
- Done when: all `TR` tests pass.
- Defaults: a case that fails today is left out and named in the report with the step that adds it.

### Step 7 - skeleton: new resolver signatures
- Done: ad9b17be
- Lane: implementer; effort S
- Files: `EC/Resolution/SyntaxTargetResolver.cs`, `EC/Resolution/NameTargetLookup.cs`
- Depends on: 4
- Effect: text-neutral
- Change: one `batchEdits` write per file. In `SyntaxTargetResolver`, each body
  `throw new NotImplementedException(); // TODO: implement (Step n)`:

  ```csharp
  public static bool IsNamedContainer(BaseTypeDeclarationSyntax type, string requestedContainer)      // Step 8
  public static bool ContainerMatches(SyntaxNode declaration, string requestedContainer)              // Step 8
  public static bool ContainerMatches(ISymbol symbol, string requestedContainer)                      // Step 8
  public static List<SyntaxNodeCandidate> FilterByContainerKeepingNamedType(
      List<SyntaxNodeCandidate> candidates, string? containerName, bool preferType)                   // Step 8
  public static List<SyntaxNodeCandidate> IncludeOwnTypeBesideConstructors(
      List<SyntaxNodeCandidate> memberMatches, List<SyntaxNodeCandidate> typeMatches)                 // Step 10
  public static SyntaxNodeCandidate DescribeNode(SyntaxNode node, string name, SourceText sourceText,
      CandidateKind? kind = null, string? enclosingMemberName = null)                                 // Step 16
  ```

  In `NameTargetLookup`, move the current body into
  `private static T? RequireSingleCore<T>(IReadOnlyList<T> matches, string kind, string name,
  Func<string, string>? retryCall, bool collapseInterfacePair) where T : SyntaxNode` (the interface-pair
  `return matches[0]` runs only when the flag is true). `RequireSingle` keeps its signature and passes `true`.
  Add beside it, passing `true`, fully implemented:

  ```csharp
  [Obsolete("Use RequireSingle. Keeps the interface-or-implementation pick for callers without a selector.")]
  public static T? RequireSinglePreferringInterfacePair<T>(IReadOnlyList<T> matches, string kind, string name,
      Func<string, string>? retryCall = null) where T : SyntaxNode
  ```
- Done when: `Build` 0 errors; `NameTargetLookupTests` passes.
- Defaults: no other member changes.

### Step 8 - exact container matcher (D9, D29)
- Done: 8cba13d3 (also moved `LeakDetectorSetUp` in `TR` to the global namespace, as in `TEA`)
- Lane: implementer-senior; effort M
- Files: `EC/Resolution/SyntaxTargetResolver.cs`, `EB/SyntaxTargetMessages.cs`, `EB/MemberNotFoundDetail.cs`,
  `EB/SnippetSymbolLocator.cs`, `SB/Navigation/WorkspaceReadNavigationService.cs`,
  `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs`, `TEB/GenericContainerNameTests.cs`,
  `TTB/ReadFileTests.cs`, `TR/ContainerMatchingTests.cs` (new), `TR/Corpus/AmbiguityCorpus.cs`,
  `docs/current/references/reference_removed_code.md`
- Depends on: 6, 7
- Effect: behaviour-changing. A wrong-case or wrong-qualifier container matches nothing in every strict path:
  `ReadFile(memberName)`, `GetMethodSource`, and (read-only, sharing the filter) caller and implementation
  search with `filePath` plus `containingType`. Container-miss candidate lists now include interface
  declarations.
- Change:
  - Matching rule: split the request on dots outside angle brackets, drop a leading `global::`, apply
    `NormalizeTypeName` to each segment, compare ordinally; an empty segment never matches. The request must
    equal the tail of the declaration's chain = namespace segments, then enclosing type names (outermost first).
    So a member needs its declaring type (`Type`, `Outer.Inner`, `Ns.Type`), and a type target accepts its
    namespace or outer type. A local function also matches the chain plus its enclosing member's name.
    `IsNamedContainer`: the chain includes the type itself. The symbol overload builds the same chain from
    `ContainingNamespace` and `ContainingType`.
  - `FilterByContainerKeepingNamedType(candidates, containerName, preferType)`: a blank container returns the
    input. Otherwise `strict` = the candidates that pass `ContainerMatches` and `named` = the type declarations
    that pass `IsNamedContainer`. Return `strict` plus `named` when `preferType` is true, listing each node once (a
    type in a namespace of its own name is in both), else `strict`, or `named` when `strict` is empty. Apply it once to the whole candidate set (members and types together), never
    to each kind list separately. Steps 10-12 use it with `preferType` = (`preferredTarget` is `class`), so a
    container naming the type itself selects the type when asked for, or when nothing else matches (a type with
    no declared constructor), as today.
  - `CandidateMatchesContainer` and `FilterByContainingTypeStrict` call `ContainerMatches(c.Node, ...)`.
  - Delete `ContainingTypeMatches(string?, string)` and `LastSegment` and log both in
    `reference_removed_code.md` (same commit). Callers: `MemberNotFoundDetail.BuildAsync`
    (`:61` looks up the type node with `IsNamedContainer`; `:69` uses `ContainerMatches` on a new
    `SyntaxNode Node` field of its private `Entry` record), `SnippetSymbolLocator.FindSymbolAtSnippetAsync`
    (symbol overload), `GetMethodSource` (`:355`, node overload), the two `containerExists` checks in
    `SyntaxTargetMessages` (`IsNamedContainer`).
  - In `SyntaxTargetMessages.BuildContainerMissDetailCore`, remove the `PreferNonInterfaceMember` call around
    `ResolveCandidates` (it would hide interface declarations from the candidate list).
  - Wording: in `SyntaxTargetMessages`, "case ignored" becomes "case-sensitive". In the `GetMethodSource`
    `containerName` description, "'Outer.Inner' means Inner" becomes "every given segment of 'Outer.Inner' must
    match, case included" (+37 characters; claude-lean headroom 736 per
    `.roslynsentinel/schema-sizes/claude-lean-Advanced.txt`, 2026-12-08).
  - Rewrite the five `ContainingTypeMatches_*` tests (`GenericContainerNameTests` `:473-542`) onto parsed nodes,
    inverting the case-insensitive and unverified-qualifier expectations.
  - Invert `ReadFile_ContainerNameCaseDiffers_ResolvesAsync` (`ReadFileTests.cs:688`) to expect NotFound and
    rename it `..._IsNotFoundAsync`.
- Tests: `ContainerMatchingTests`: `WrongQualifier_DoesNotMatch`, `WrongCase_DoesNotMatch`,
  `PartialSuffix_Matches`, `Namespace_MatchesTypeTargetOnly`, `LocalFunction_MatchesEnclosingMember`,
  `SymbolOverload_AgreesWithNodeOverload`, `KeepingNamedType_PreferType_KeepsTheTypeTheContainerNames`,
  `KeepingNamedType_NothingElseMatches_KeepsTheNamedType`; corpus gains a wrong-case and a wrong-qualifier case.
- Done when: `Build` 0 errors; `TR`, `GenericContainerNameTests`, `LocalFunctionCandidateTests`,
  `MemberNotFoundDetailTests`, `ReadFileTests`, `GetMethodSourceTests`, `SnippetDeclaredNameResolutionTests`,
  `ClaudeLeanSchemaBudgetTests`, `ArchitectureDocFreshnessTests` pass.
- Defaults: a test asserting a last-segment or case-insensitive match, or a hidden interface candidate, is
  inverted. The by-name caller search (`SymbolNavigationEngine.cs:1732`, `:2114`) is not changed (plan 3). A
  schema budget failure raises the constant to measured + 300 rounded up to 500.

### Step 9 - Member(replace) and the enum probe respect the container (D9, D10, D22)
- Done: cc86a00a, c6cdcdca (a Tools.Basic test relied on the removed pick)
- Lane: implementer-senior; effort M
- Files: `EB/MemberEditEngine.cs`, `EB/SymbolNavigationEngine.cs`,
  `SB/Refactoring/RefactoringStructuralService.cs`, `TEB/MemberRefactoringTests.cs`,
  `TTB/MemberTargetToolTests.cs` (new)
- Depends on: 8
- Effect: behaviour-changing. A container holding no declaration of the name refuses; replace no longer picks
  the implementation over the interface member; replace and remove no longer cross between an enum member and a
  class member.
- Change:
  - New in `MemberEditEngine`:
    `public Task RequireContainerMatchAsync(FilePathWrapper filePath, string memberName, string? containerName,
    string operation, CancellationToken cancellationToken = default)`. It throws `ToolNotFoundException`
    (`MissingTargetKinds.Member`, typed candidates) when the container is non-blank, the file declares the name
    (`ResolveCandidates` with `includeLocalFunctions: true`) and
    `FilterByContainerKeepingNamedType(..., preferType: false)` returns none of those; otherwise it returns. (The
    strict filter alone would refuse a container naming a type that has no declared constructor.) Message and
    candidates come from
    `SyntaxTargetMessages.BuildContainerMissDetailAsync(..., includeTypeKinds: true)` with retry template
    `ToolCallHint.Call("Member", ("filePath", "{file}"), ("operation", operation), ("memberName", "{member}"),
    ("containerName", "{container}"))`. Share the check with the engine through a private method.
  - `ResolveReplaceTargetAsync` (`:405`): run the check after `allNameCandidates`; `memberMatches` and
    `typeMatches` use `FilterByContainingTypeStrict`; remove `PreferNonInterfaceMember` and the TODO at `:424`;
    keep its `ResolveBySnippetWithWarning` call (`trustSingleCandidate: true`; it already passes `filePath:`).
  - `MemberReplaceAsync`: call `RequireContainerMatchAsync(..., "replace", ...)` before the enum probe.
  - `TryGetEnumMemberContainerNameAsync`: add `string? containerName = null` after `lineAfter`; filter with
    `FilterByContainingTypeStrict` before `PreferConstructorOverType`; remove `PreferNonInterfaceMember`; pass
    `filePath:`; rethrow `ToolAmbiguousMatchException` only when there are two or more candidates and one is an
    `EnumMember` (with a single candidate the same exception only means the snippet is elsewhere, for example on a
    same-named class), other `ToolException`s still return null; remove its TODO. Both callers
    (`MemberReplaceAsync`, `MemberRemoveAsync`) pass `containerName`. Step 10 then limits when
    `MemberRemoveAsync` calls it at all; between the two steps a class-line snippet beside an enum member and a
    same-named class with a constructor is refused, so a run does not end between Step 9 and Step 10.
  - `ReplaceMember_WholeClassOverSameNamedConstructor_ThrowsInvalidArgument` (`:3073`): `containerName` "N"
    becomes "Foo".
- Tests: `MemberTargetToolTests`: `Replace_WrongContainer_IsNotFoundAndWritesNothing`,
  `Replace_InterfaceAndImplementation_NoContainer_IsAmbiguous`,
  `Replace_ContainerNamesTheInterface_EditsTheInterfaceMember`,
  `Replace_EnumAndClassMemberSameName_NoContainer_IsAmbiguous`,
  `Replace_ClassContainer_LeavesTheEnumMember`
- Done when: `Build` 0 errors; `MemberTargetToolTests`, `MemberRefactoringTests`,
  `MemberOutcomeFollowsCauseTests`, `DeclarationModifierTests`, `BasicRefactoringTests`,
  `MemberValidatedFlagTests` pass.
- Defaults: replace keeps ignoring type declarations as targets (D14 is plan 2). Unspecified behaviour is a
  RESCOPE.

### Step 10 - Member(remove): exact container, no preference, type against constructor (D9, D10, D15, D33, D38)
- Done: 643cab6b
- Lane: implementer-senior; effort M
- Files: `EB/MemberEditEngine.cs`, `EB/MemberEditEffectFacts.cs`, `EC/Resolution/SyntaxTargetResolver.cs`,
  `SB/Refactoring/RefactoringStructuralService.cs`, `RoslynSentinel.Tools.Basic/RefactoringStructuralTools.cs`,
  `TTB/MemberRemoveTests.cs`, `TTB/MemberTargetToolTests.cs`, `TTB/EditEffectEmitterTests.cs`
- Depends on: 9
- Effect: behaviour-changing. Wrong container refuses; a bare type name that also has a declared constructor is
  Ambiguous unless `preferredTarget` says which; interface plus implementation without a container is
  Ambiguous; an enum member beside a same-named class with no constructor is Ambiguous without a selector
  (today the enum member is removed). `containerName` = the type selects its constructor, or the type itself
  when it declares none or `preferredTarget` is `class`; the namespace or a `contextSnippet` of the class line
  selects the type.
- Change:
  - `preferredTarget` becomes `PreferredTarget? preferredTarget = null` on `MemberTool` and
    `RefactoringStructuralService.Member`, so "not given" can be told from `constructor`. View uses
    `preferredTarget ?? PreferredTarget.constructor` (unchanged behaviour). New description: "Picks between a
    type and its same-named constructor. view with memberName: constructor when omitted. remove: ambiguous when
    omitted." (about the same length; the nullable enum changes the schema shape slightly).
  - Remove passes the value through `MemberRemoveAsync` to `RemoveMemberAsync`, `IsTypeRemovalTargetAsync`,
    `IsLocalFunctionRemovalTargetAsync`, `IsDeclarationStillPresentAsync`, `RequireRemovalTargetAsync` and
    `RecordRemovedEffectAsync`, each as an optional `PreferredTarget? preferredTarget = null`.
  - `IncludeOwnTypeBesideConstructors`: when `memberMatches` holds a `Constructor` and `typeMatches` is not
    empty, return members then types (members first, so a snippet inside the constructor selects it); otherwise
    `memberMatches`.
  - `BuildRemovalCandidates` (`:918`): no `PreferNonInterfaceMember`, no `PreferTypeOverOwnConstructors`; first
    apply `FilterByContainerKeepingNamedType` (`preferType` = `class`) to all name candidates, split into members
    and types, then `IncludeOwnTypeBesideConstructors`. When the result holds both a type and a constructor:
    `class` drops the constructors, `constructor` drops the types, null keeps both. When there is no member
    candidate the types are left to the type-deletion path below.
  - The ambiguity message for a type plus its constructor states that `preferredTarget: class` or
    `preferredTarget: constructor` selects one.
  - `RemoveMemberAsync`: run the container check after `allNameCandidates`; pass `filePath:` to
    `ResolveBySnippetOrThrow`; a resolved `BaseTypeDeclarationSyntax` goes to `SafeDeleteSymbolAsync`; the
    type-only path uses the same container filter.
  - `IsTypeRemovalTargetAsync`: true when the resolved removal candidate is a type, or there is no member
    candidate and a deletable type passes the container filter; any `ToolException` gives false.
  - `IsDeclarationStillPresentAsync`: the same container filter; empty gives false. With `preferredTarget:
    constructor` it ignores type candidates, so removing a constructor raises no "still resolves" warning.
  - New `public Task<SyntaxNode?> RequireRemovalTargetAsync(FilePathWrapper filePath, string memberName,
    string? contextSnippet, string? lineBefore, string? lineAfter, string? containerName,
    PreferredTarget? preferredTarget = null, CancellationToken cancellationToken = default)`: the container
    check, then `ResolveBySnippetOrThrow` (with `filePath:`) over the removal candidates **plus** the
    `EnumMember` candidates that pass the container filter, **plus** the deletable types when there is no member
    candidate; it returns the resolved node (null when the set is empty). Order the set members, then enum
    members, then types, because the snippet resolver takes the first candidate containing the match and a type's
    span can contain the others. `MemberRemoveAsync` calls it first, so a miss or ambiguity is reported before the
    caller precheck. Without the enum members a snippet on an enum
    member's line fails whenever a class also declares the name; without the types a snippet on a
    constructor-less class line fails whenever an enum member has the name.
  - `MemberRemoveAsync` runs the enum probe (`TryGetEnumMemberContainerNameAsync`) only when that node is an
    `EnumMemberDeclarationSyntax`; otherwise it goes straight to `RemoveMemberAsync`. Without this, a snippet on
    the class line beside `enum Kind { Circle }` and a class `Circle` with a constructor leaves the probe with two
    candidates and it refuses, where today the class is removed.
  - D38: `preferredTarget: constructor` where a type of that name passes the container filter and no
    `Constructor` candidate does: throw `ToolNotFoundException` (`MissingTargetKinds.Constructor`) naming the
    type and stating that `preferredTarget: class` targets the type. Say that the type declares no constructor
    only when that is so; when it has one that `containerName` filtered out (a namespace was given), say the
    constructor's container is the type name. The same wording rule applies to the summary-comment step.
    `RequireRemovalTargetAsync` and `RemoveMemberAsync` share the check; the post-removal presence check does not
    apply it. An omitted `preferredTarget` still resolves the type.
  - `MemberRemoveAsync` skips the caller and implementation precheck when that node is a
    `ConstructorDeclarationSyntax`, as it does for a local function; the engine's semantic usage check still
    applies. The precheck resolves by name alone and throws Ambiguous for a type and its constructor in a struct,
    record or nested type (`GetOverloadKey`, `SymbolNavigationEngine.cs:1518`, `:1681`). The precheck is
    otherwise unchanged (D35).
  - `DescribeExistingAsync` (`MemberEditEffectFacts.cs`): add `PreferredTarget? preferredTarget = null` after
    `cancellationToken`. Candidates = `FilterByContainerKeepingNamedType` (`preferType` = `class`) over all
    candidates, types and enum members included, ordered with constructors before types: the snippet resolver
    takes the first candidate containing the match, so a snippet inside the constructor must find the constructor
    before the enclosing type. Apply the "type or constructor" block only when both are present and no
    `contextSnippet` is given: `constructor` drops the types, otherwise the constructors are dropped (as today, so
    the ChangeSignature and MoveMember callers in `CoreRefactoringService` need no change).
  - Existing tests: `RemoveMember_OnClassDeclaringItsOwnConstructor_RemovesTheClassNotTheConstructor` now expects
    Ambiguous and an unchanged file (rename to `..._IsAmbiguous`);
    `RemoveMember_HasImplementationOnly_SkipPrecheckTrue_BypassesToolLevelCheck` passes
    `containerName: "Greeter"` on both calls.
- Tests: `MemberTargetToolTests`: `Remove_WrongContainer_IsNotFoundAndWritesNothing`,
  `Remove_WrongContainer_SkipPrecheck_IsNotFound`, `Remove_TopLevelTypeWithNamespaceContainer_DeletesIt`,
  `Remove_TypeAndOwnConstructor_IsAmbiguousWithBoth`, `Remove_TypeContainer_RemovesTheConstructor`,
  `Remove_SnippetOnClassLine_RemovesTheType`, `Remove_PreferredTargetClass_RemovesTheType`,
  `Remove_PreferredTargetConstructor_RemovesTheConstructor`,
  `Remove_EnumAndClassMemberSameName_SnippetOnEnumLine_RemovesTheEnumMember`,
  `Remove_EnumMemberBesideSameNamedClass_SnippetOnClassLine_RemovesTheClass` (`enum Kind { Circle }` beside a
  class `Circle` with no constructor), `Remove_RecordConstructor_PreferredTargetConstructor_RemovesTheConstructor`,
  `Remove_ContainerNamesCtorlessType_RemovesTheType`,
  `Remove_EnumMemberBesideClassWithConstructor_SnippetOnClassLine_RemovesTheClass`,
  `Remove_PreferredTargetConstructor_NoDeclaredConstructor_IsNotFound`; `EditEffectEmitterTests`:
  `Remove_SnippetInsideConstructor_RecordsTheConstructor`
- Done when: `Build` 0 errors; `MemberTargetToolTests`, `MemberRemoveTests`, `MemberRefactoringTests`,
  `DeepFunctionalVerificationTests`, `MemberLocalFunctionRemoveTests`, `MemberValidatedFlagTests`,
  `EditEffectEmitterTests`, `EditEffectSliceFourTests`, `ClaudeLeanSchemaBudgetTests`,
  `ArchitectureDocFreshnessTests` pass.
- Defaults: `preferredTarget` only chooses between a type and its constructors; it changes nothing else. A test
  that relied on a removed pick gets a `containerName`. A schema budget failure follows the Step 8 rule.

### Step 11 - Member(view) and ReadFile strict (D22)
- Done: c26f6592
- Lane: implementer; effort S
- Files: `EB/SymbolNavigationEngine.cs`, `SB/Refactoring/RefactoringStructuralService.cs`,
  `TEB/MemberRefactoringTests.cs`
- Depends on: 10
- Effect: behaviour-changing. `preferredTarget: class` and the type fallback check the container; view refuses a
  non-matching container; a container naming an interface returns its member.
- Change:
  - `GetMemberSourceAsync` (signature unchanged): when `requireContainerMatch` and the container is non-blank,
    right after `allNameCandidates`: apply `FilterByContainerKeepingNamedType` (`preferType` = `preferredTarget`
    is `class`; a container naming the type selects the type when asked for or when nothing else matches); if
    empty, throw the existing miss (message built as today's `requireContainerMatch` branch,
    `includeTypeKinds: true` when the name is a type); else continue with the narrowed set as
    `allNameCandidates`, computing `typeNameCandidates` from it. The `classTarget` branch then takes
    `typeNameCandidates` directly (no second `FilterByContainingType`). Delete the old `else if` branch. This
    also puts the container filter before the kept `PreferNonInterfaceMember` (read-side, plan 3).
  - `MemberViewAsync` passes `true`; replace the TODO about the flag (the first of the two, about `:691`) with
    `// TODO: remove requireContainerMatch and the lenient branch, no production caller passes false`. Keep the
    4-tuple TODO below it.
  - Replace `GetMemberSource_WrongContainerWithoutStrictFlag_StillFallsBack` with the first test below.
- Tests: `MemberRefactoringTests`: `GetMemberSource_WrongContainerWithStrictFlag_RefusesAsync`,
  `GetMemberSource_ClassTargetWrongContainer_RefusesAsync`,
  `GetMemberSource_ClassTargetContainerNamesTheType_ReturnsTheTypeAsync`,
  `GetMemberSource_ContainerNamesTheInterface_ReturnsItsMemberAsync`,
  `GetMemberSource_ContainerNamesCtorlessType_ReturnsTheTypeAsync`
- Done when: `Build` 0 errors; `MemberRefactoringTests`, `MemberNotFoundDetailTests`, `ReadFileTests`,
  `SymbolNavigationMissTests`, `MemberAddReplaceViewTests`, `MemberLocalFunctionViewTests` pass.
- Defaults: the 4-tuple return stays. Unspecified behaviour is a RESCOPE.

### Step 12 - summary comments strict, writes need class or constructor (D9, D10, D22, D37, D38)
- Done: 809dc1a8
- Lane: implementer-senior; effort S
- Files: `EB/BasicRefactoringEngine.cs`, `SB/Refactoring/RefactoringExtractionDocsService.cs`,
  `RoslynSentinel.Tools.Basic/RefactoringExtractionDocsTools.cs`, `TR/SummaryCommentContainerTests.cs` (new),
  `TEB/BasicRefactoringTests.cs`, `TTB/UsingDocsTypedMemberTests.cs`
- Depends on: 8
- Effect: behaviour-changing. A wrong `containingTypeName` refuses (add, remove, view); no
  implementation-over-interface pick; add and remove on a type name that also has a declared constructor are
  Ambiguous with both candidates until `preferredTarget`, `containingTypeName` or `contextSnippet` selects one. A
  type with no declared constructor still resolves, but an explicit `preferredTarget: constructor` on it is
  refused for add and remove. View keeps its constructor default.
- Change:
  - `preferredTarget` becomes `PreferredTarget? preferredTarget = null` on `SummaryCommentTool`,
    `RefactoringExtractionDocsService.SummaryComment`, `AddSummaryCommentAsync`, `AddSummaryCommentCoreAsync`
    and `RemoveSummaryCommentAsync`. `GetSummaryCommentAsync` keeps its signature; the service passes
    `preferredTarget ?? PreferredTarget.constructor` for view. Add the parameter description (it has none today):
    "Picks between a type and its same-named constructor. view: constructor when omitted. add/remove: ambiguous
    when omitted."
  - In the three engine methods (`:1313`, `:1459`, `:1504`): resolve all candidates, apply
    `FilterByContainerKeepingNamedType` (`preferType` = `preferredTarget` is `class`, so a container naming the
    type targets the type when asked for or when nothing else matches); then call `PreferKind` only when there is
    a preference (always for view); remove `PreferNonInterfaceMember` and `FilterByContainingType`; pass
    `filePath:` to `ResolveBySnippetOrThrow`.
  - In add and remove with no preference, order constructors before types before resolving. The snippet resolver
    takes the first candidate that contains the match, so without this a snippet on the constructor's line selects
    the enclosing type. `CommentingEngine.CommentFileAsync` (the other caller of `AddSummaryCommentCoreAsync`)
    passes no preference and selects by snippet, so it depends on this order and needs no edit.
  - The ambiguity message for a type plus its constructor states that `preferredTarget: class` or
    `preferredTarget: constructor` selects one.
  - D38, add and remove only: `preferredTarget: constructor` where a type of that name passes the container
    filter and no `Constructor` candidate does throws `ToolNotFoundException` (`MissingTargetKinds.Constructor`),
    naming the type and `preferredTarget: class`. Check before `PreferKind`. View never applies it.
  - When the container empties a non-empty set, throw `ToolNotFoundException`
    (`MissingTargetKinds.Declaration`, candidates) from `BuildContainerMissDetailAsync` with
    `includeTypeKinds: true` and a retry template `ToolCallHint.Call("SummaryComment", ("filePath", "{file}"),
    ("operation", <the operation>), ("targetName", "{member}"), ("containingTypeName", "{container}"))`.
  - Existing tests: invert `SummaryComment_PreferredTargetOmitted_AddsToConstructor` to Ambiguous and an
    unchanged file (rename `..._OnTypeWithConstructor_IsAmbiguous`);
    `SummaryCommentTool_PreferredTargetParameter_IsEnumDefaultingToConstructor` and
    `SummaryCommentImpl_PreferredTargetParameter_IsEnumDefaultingToConstructor` now expect the nullable enum with
    a null default (rename `..._IsNullableDefaultingToNull`);
    `AddSummaryComment_PreservesBlankLineBeforeTargetAndIndentsDocComment` passes
    `preferredTarget: PreferredTarget.constructor`;
    `AddSummaryComment_PreferredTargetConstructor_NoConstructor_TargetsClass` now expects `ToolNotFoundException`
    (D38; rename `..._IsNotFound`).
- Tests: `SummaryCommentContainerTests`: `Add_WrongContainer_IsNotFound`, `Remove_WrongContainer_IsNotFound`,
  `View_RightContainer_ReturnsTheSummary`, `Add_ContainerNamesTheInterface_CommentsItsMember`,
  `Add_ClassTargetContainerNamesTheType_CommentsTheType`, `Add_ContainerNamesCtorlessType_CommentsTheType`,
  `Add_TypeAndOwnConstructor_NoPreference_IsAmbiguousWithBoth`,
  `Remove_TypeAndOwnConstructor_NoPreference_IsAmbiguous`,
  `Add_SnippetOnConstructorLine_NoPreference_CommentsTheConstructor`,
  `View_TypeAndOwnConstructor_NoPreference_ReturnsTheConstructorSummary`,
  `Add_PreferredTargetConstructor_NoDeclaredConstructor_IsNotFound`,
  `Remove_PreferredTargetConstructor_NoDeclaredConstructor_IsNotFound`
- Done when: `Build` 0 errors; `SummaryCommentContainerTests`, `BasicRefactoringTests`,
  `UsingDocsTypedMemberTests`, `DryRunWordingTests`, `BasicRefactoringNameMissTests`,
  `CommentFilePerItemFailureTests`, `StaleReadCommentingTests`, `WriteChokepointGuardrailTests`,
  `ClaudeLeanSchemaBudgetTests`, `ArchitectureDocFreshnessTests` pass.
- Defaults: `SummaryComment` is on claude-lean on demand only, so the startup schema budget delta is 0; the full
  schema grows by about 130 characters (the new description plus the nullable shape). Confirm the emitted schema
  still lists both enum values. A budget failure follows the Step 8 rule.

### Step 13 - modifier, attribute, signature and static-conversion edits (D10, D15)
- Done: d66443c1, 7897b48f (two tests relied on the removed pick); goldens regenerated in 0091ec7f
- Lane: implementer-senior; effort M
- Files: `EB/DeclarationModifierEngine.cs`, `EB/StaticConversionEngine.cs`, `EB/SignatureEditEngine.cs`,
  `EC/Resolution/SyntaxTargetResolver.cs`, `TEB/MemberRefactoringTests.cs`, `TR/EditPreferenceTests.cs` (new),
  `docs/current/references/reference_removed_code.md`
- Depends on: 10, 14, 15 (15 edits `StaticConversionEngine` too)
- Effect: behaviour-changing. Interface plus implementation without a selecting snippet is Ambiguous in these
  edits; the attribute edits (add, replace, remove, batch) are Ambiguous for a type with a declared constructor.
- Change:
  - Remove `PreferNonInterfaceMember` at its 13 sites: `DeclarationModifierEngine` 7 (`ApplyModifierBatchAsync`,
    `ApplyAttributeBatchAsync`, `AddModifierAsync`, `RemoveModifierAsync`, `AddAttributeAsync`,
    `ReplaceAttributeAsync`, `RemoveAttributeAsync`), `SignatureEditEngine` 5 (`GetMethodParametersAsync`,
    `AddMethodParameterAsync`, `RemoveMethodParameterAsync`, `ChangeAccessibilityAsync`,
    `AddRemoveParamsAsync`), `StaticConversionEngine.ConvertMembersToStaticAsync` 1. The
    `ResolveBySnippetOrThrow` call fed by each of the 13 passes `filePath:`.
  - In the four attribute methods pass the member candidates through
    `IncludeOwnTypeBesideConstructors(memberCandidates, typeCandidates)`. Delete
    `PreferTypeOverOwnConstructors` (no callers left) and log it in `reference_removed_code.md`.
  - Invert `AddAttribute_BareTypeNameWithOwnConstructor_TargetsType` (`:1752`) and
    `RemoveAttribute_BareTypeNameWithOwnConstructor_TargetsType` (`:1894`) to expect
    `ToolAmbiguousMatchException`; `AddAttribute_SnippetOnOwnConstructor_TargetsConstructor` stays.
- Tests: `EditPreferenceTests`: `AddModifier_InterfaceAndImplementation_IsAmbiguous`,
  `AddMethodParameter_SnippetPicksTheImplementation`, `AddAttribute_TypeAndOwnConstructor_IsAmbiguousWithBoth`,
  `ReplaceAttribute_SnippetOnConstructor_EditsTheConstructor`,
  `AttributeBatch_TypeAndOwnConstructor_ReportsAmbiguousItem`
- Done when: `Build` 0 errors; `EditPreferenceTests`, `MemberRefactoringTests`, `DeclarationModifierTests`,
  `ParameterEditToolTests`, `MethodSignatureCallSiteTests` pass.
- Defaults: modifier edits look at members only (they have no type fallback), and that does not change. A test
  that relied on a removed pick gets a `contextSnippet`.

### Step 14 - ChangeSignature reports the pair refusal directly (D31)
- Done: edf6d0bc
- Lane: implementer; effort S
- Files: `EB/SignatureEditEngine.cs`, `TTB/ChangeSignatureDescriptionAndRefusalTests.cs`
- Depends on: 4
- Effect: text-neutral outcome: the pair still ends in the existing TargetIneligible refusal (the interface
  wording, whichever declaration comes first). Guards Step 16.
- Change: new `private static Task<BaseMethodDeclarationSyntax?> FindInterfaceDeclarationOfPairAsync(
  Document document, IReadOnlyList<BaseMethodDeclarationSyntax> matches, CancellationToken cancellationToken)`.
  It returns the interface method when there are 2+ matches, exactly one is declared in an interface, and every
  other one is its implementation (`ContainingType.FindImplementationForInterfaceMember`, explicit included);
  else null. In `FindChangeSignatureTargetAsync` (`:986`), no-snippet branch, return it before `RequireSingle`.
- Tests: `ChangeSignature_PairImplementationFirst_IsTargetIneligibleAndWritesNothing` (new; fixture
  `InMemoryWorkspace` plus `TestTools.CoreRefactoringTools`). The interface-first case already exists:
  `ChangeSignature_InterfaceMember_IsTargetIneligibleAndWritesNothing`.
- Done when: `Build` 0 errors; `ChangeSignatureDescriptionAndRefusalTests`, `ChangeSignatureWrapperTests` pass.
- Defaults: changing both together stays the TODO.md entry (D31).

### Step 15 - callers without a selector move to the obsolete helper (D32)
- Done: 15353340 (42 sites in 16 files; a text `Search` omits the generic definition)
- Lane: implementer-sweep; effort S
- Files (42 sites, 16 files):
  - EA: `AdvancedStructuralEngine` (`InlineParameterAsync`, `ConvertMethodToIndexerAsync`,
    `ConvertTupleToClassAsync`), `AntiPatternEngine` (`DetectUnreachableCodeAsync`), `AsyncBatchEngine` (4),
    `AsyncOptimizationEngine` (10), `CodeGenerationEngine` (`ConvertPropertySafeAsync`), `CodeStyleEngine` (1),
    `InstrumentationEngine` (the 3 `Method` lookups), `LogicOptimizationEngine` (6), `ModernizationEngine`
    (`ConvertMethodToExpressionBodyAsync`, `UseSpanForParsingAsync`), `OutParamRefactoringEngine` (1),
    `TestingEngine` (`CalculateComplexityAsync`)
  - EB: `BasicRefactoringEngine` (`AnalyzeControlFlowAsync`, `AnalyzeDataFlowAsync`,
    `UpdateXmlDocsFromSignatureAsync`), `StaticConversionEngine` (`MakeMethodStaticAsync`),
    `SyntaxUpgradeEngine` (`ConvertSwitchToExpressionAsync`, `UseExceptionExpressionsAsync`),
    `ThreadSafetyEngine` (2), `SymbolNavigationEngine` (`ResolveCallGraphMethod`)
- Depends on: 7
- Effect: text-neutral
- Change: at each listed site only, `RequireSingle(` becomes `RequireSinglePreferringInterfacePair(`
  (`ReplaceSnippet` batches). Type, field, variable and constructor lookups stay on `RequireSingle` (the pick
  cannot apply to them). `ChangeSignature`, SafeDelete, `IntroduceParameterObject` stay on `RequireSingle`.
- Done when: `Build` 0 errors; `Search(mode: text, query: "RequireSinglePreferringInterfacePair(")` shows 42 call
  sites plus the definition.
- Defaults: a count other than 42 is reported with the extra or missing sites before editing them.

### Step 16 - RequireSingle never picks (D10, D30), with typed candidates
- Done: 3719f19d, 03e87b2d (`IntroduceParameterObject` keyed a generic interface family by the constructed member; it now uses `OriginalDefinition`, so the plan's "code unchanged" note was wrong for generic interfaces)
- Lane: implementer-senior; effort M
- Files: `EC/Resolution/NameTargetLookup.cs`, `EC/Resolution/SyntaxTargetResolver.cs`,
  `RoslynSentinel.Tests/NameTargetLookupTests.cs`, `TR/PreferenceTests.cs` (new), `TR/Corpus/AmbiguityCorpus.cs`,
  `TEA/BugFixTests.cs`
- Depends on: 6, 13, 14, 15
- Effect: behaviour-changing: SafeDelete and `IntroduceParameterObject` (two unrelated families) are Ambiguous
  where they took the first declaration. Every `RequireSingle` ambiguity now carries candidates.
- Change: `RequireSingle` passes `collapseInterfacePair: false`. In `RequireSingleCore`, throw
  `ToolAmbiguousMatchException(message, candidates)`; message text unchanged; candidates for the first 10 matches,
  each `BuildDeclarationCandidates([DescribeNode(node, name, text)], text, node.SyntaxTree.FilePath)`.
  `DescribeNode` fills a `SyntaxNodeCandidate` as `ResolveCandidates` does (containing type, 1-based lines, first
  line preview), and `ResolveCandidates`' local `Add` builds its candidates through it, passing its own `kind` and
  `enclosingMemberName`, so there is one builder and neither value is lost. When `kind` is null it comes from the
  node type: `VariableDeclaratorSyntax` and unknown kinds `Field`, `ParameterSyntax` `Property`.
  `IntroduceParameterObject` code is unchanged: it already builds one representative per family (D30).
  Rename and invert `RequireSingle_InterfaceMethodPlusOneImplementation_ReturnsFirstMatch`.
- Tests: `PreferenceTests`: `InterfaceAndImplementation_IsAmbiguousWithBothContainers`,
  `ObsoleteHelper_InterfaceAndImplementation_ReturnsFirst`, `UnrelatedSameSignature_IsAmbiguous`,
  `SafeDelete_InterfaceAndImplementation_NoSnippet_IsAmbiguous`; `BugFixTests`:
  `IntroduceParameterObject_InterfaceMemberAndUnrelatedMethod_IsAmbiguous`; corpus gains the interface cases.
- Done when: `Build` 0 errors; `TR`, `NameTargetLookupTests`, `AmbiguousNameTargetTests`, `BugFixTests`,
  `AdvancedStructuralFormatCharacterizationTests`, `SafeDeleteTargetTests` pass.
- Defaults: a failing test from one of the four D32 groups means a Step 15 site was missed: fix the site, not the
  test.

### Step 17 - InlineMethod removes the method it inlined
- Done: 66dd2e86
- Lane: implementer; effort S
- Files: `EA/AdvancedStructuralEngine.cs` (class `StructuralRefactoringEngine`), `TEA/BugFixTests.cs`,
  `TEB/FirstMatchRatchetTests.cs`
- Depends on: 15
- Effect: behaviour-changing: only the inlined declaration is removed.
- Change: in `InlineMethodAsync` (`:2081`) take the ordinal of `method` among
  `root.DescendantNodes().OfType<MethodDeclarationSyntax>()` and remove the declaration at that ordinal of
  `definingRoot` (call-site replacement adds no method declarations). Delete the TODO and the
  `...AdvancedStructuralEngine.cs::InlineMethodAsync` baseline entry.
- Tests: `BugFixTests.InlineMethod_InterfaceMemberDeclaredFirst_RemovesOnlyTheInlinedMethod`
- Done when: `Build` 0 errors; `BugFixTests`, `AdvancedStructuralNormalizeCharacterizationTests`,
  `FirstMatchRatchetTests` pass.
- Defaults: if this needs more than the ordinal lookup, stop with RESCOPE and keep the TODO; the plan closes
  without this step. Owner-accepted (only SafeDelete is a priority): the finding doc keeps the item open and a
  TODO.md entry records it.

### Step 18 - InlineClass does not pick the target by position (D6)
- Done: 9c8b7340; goldens 4e1d42b0
- Lane: implementer-senior; effort S
- Files: `EA/AdvancedStructuralEngine.cs`, `RoslynSentinel.Tools.Advanced/AdvancedRefactoringTools.cs`,
  `TTA/BatteryThirtyOneTests.cs`, `TEA/AdvancedStructuralNormalizeCharacterizationTests.cs`, `docs/generated`
  (regenerated by the dispatcher if `ArchitectureDocFreshnessTests` asks)
- Depends on: 16, 17
- Effect: behaviour-changing: with two or more possible target classes the call is Ambiguous until
  `targetClassName` names one. One candidate behaves as today.
- Change: `InlineClassAsync(string sourceFilePath, string targetFilePath, string className,
  CancellationToken cancellationToken = default, string? targetClassName = null)`. Candidates: classes of the
  target file, excluding (same file) the source class and classes nested in it; filtered by `targetClassName`
  when given. None: with a name, `ToolNotFoundException` (`MissingTargetKinds.Class`); without, today's
  `ToolTargetIneligibleException`. Two or more distinct names: `ToolAmbiguousMatchException` with `DescribeNode`
  candidates and a `ToolCallHint.Call("InlineClass", ("rawSourceFilePath", sourceFilePath),
  ("rawTargetFilePath", targetFilePath), ("className", className), ("targetClassName", <one candidate>))`.
  Otherwise `RequireSingle` (partials collapse; same-named classes in different namespaces stay Ambiguous, since
  `targetClassName` cannot separate them). Tool: optional `string? targetClassName = null` after `className`,
  description "Class to merge into; needed when the target file holds more than one other class." `InlineClass`
  is on claude-lean on demand only, so the startup schema budget delta is 0. Delete the TODO.
  In the three `InlineClass_SameFile_ByteExact` cases (about `:225`, three classes in one file) add the named
  argument `targetClassName: "Owner"`.
- Tests: `BatteryThirtyOneTests`: `InlineClass_TwoTargetCandidates_NoName_IsAmbiguous`,
  `InlineClass_TargetClassName_MergesIntoThatClass`
- Done when: `Build` 0 errors; `BatteryThirtyOneTests`, `AdvancedStructuralNormalizeCharacterizationTests`,
  `IntroduceInlineTests`, `ArchitectureDocFreshnessTests` pass.
- Defaults: a nested class in the target file counts as a candidate. If this grows past these files, stop with
  RESCOPE and keep the TODO; the plan closes without this step, with the same finding-doc and TODO.md record as
  Step 17.

### Step 19 - mark the lenient helpers, close
- Done: 370ff17f, e6e0b312 (two more tests relied on the Step 13 pick)
- Lane: implementer; effort S
- Files: `EC/Resolution/SyntaxTargetResolver.cs`; by the dispatcher: this plan, the parent's Progress table,
  `docs/current/TODO.md`, the finding doc
- Depends on: all
- Effect: text-neutral
- Change: `[Obsolete]` on `PreferNonInterfaceMember` and `FilterByContainingType` (remaining production callers
  are all in `GetMemberSourceAsync`; plan 3 deletes both).
- Done when: `Build` 0 errors; `Search(mode: text, query: "NotImplementedException")` finds no stub from Step 7;
  full test suite 0 failures.
- Defaults: unspecified behaviour is a RESCOPE.

## Tests

Fixtures: F = `FakeWorkspaceManager.ReadWrite()` with `TestSolutionBuilder.CreateSolutionWithProject`;
W = `InMemoryWorkspace.Create` plus `TestTools.RefactoringStructuralTools` (Member) or
`TestTools.CoreRefactoringTools` (ChangeSignature); P = parsed syntax tree or in-memory compilation;
S = `TestSolutionBuilder.CreateSolution` with two projects. All are in-process.
Pass criterion for every row: the named test passes after its step; rows marked * must fail before it.

| Test (class: method group) | Behaviour | Fixture | Asserts |
| --- | --- | --- | --- |
| `SafeDeleteTargetTests` (5)* controls: class line, elsewhere, doc line | D6, D11 for SafeDelete | F | exception type, `MissingTargetName`; which declarations remain in `UpdatedText` |
| `ResolverConformanceTests` (3) | D7 corpus | S | outcome kind; set of (file, line) |
| `ContainerMatchingTests` (8)* | D9, D29 | P | bool result or candidate set per request |
| `MemberTargetToolTests` replace (5)* except `Replace_ClassContainer_LeavesTheEnumMember` | D9, D10, enum probe | W | `ErrorCode` NotFound or Ambiguous; `StructuredDetail` candidates; file text unchanged or the edited declaration |
| `MemberTargetToolTests` remove (14); * only wrong container (both), type-and-constructor Ambiguous, `PreferredTargetConstructor` (both), record constructor; the rest are controls that pass today | D9, D15, D29, D33, D38 | W | `ErrorCode`; candidate kinds; which declarations remain |
| `EditEffectEmitterTests.Remove_SnippetInsideConstructor_...` (1)* | effect names the removed constructor | W | recorded effect's doc id |
| `MemberRefactoringTests` view (5); * only class target with wrong container and container naming the interface | D9 for view | F | exception type; `MemberSourceInfo.Kind` and start line |
| `SummaryCommentContainerTests` (12)* except the view cases, the two type-target controls and the constructor-line snippet | D9, D10, D37, D38 | F | exception type, candidate kinds; which node carries the doc trivia |
| `EditPreferenceTests` (5)* except the snippet cases | D10, D15 | F | exception type, candidate `Kind`/`ContainingType`; batch failure code; edited node |
| `ChangeSignature_PairImplementationFirst_...` (1) | D31 | W | `ErrorCode` TargetIneligible; file unchanged |
| `PreferenceTests` (4)* except the obsolete helper | D10, D30, D32 | P, F | exception type, `Candidates` containers; returned node |
| `IntroduceParameterObject_..._IsAmbiguous`* | D30 | F | exception type |
| `InlineMethod_InterfaceMemberDeclaredFirst_...`* | D6 | F | interface member present, class method gone |
| `BatteryThirtyOneTests` InlineClass (2)* | D6 | F | exception type, candidate names; members under the named class |

Baseline: 0 failing tests at the pinned commit (Execution rules).

## Tool probes

All dry runs, 2026-12-08, tree at `c2d0d645`; nothing written.

| Call | Result |
| --- | --- |
| `MoveFile` `Common/NameTargetLookup.cs` to `EC/Resolution/`, `update`, `addProjectReferences: true` | validated: 36 files, 120 references |
| `MoveFile` `EB/SyntaxTargetResolver.cs` to `EC/Resolution/`, same options | refused: CS0122 x2 only (`BuildDeclarationCandidates` at `SymbolNavigationEngine.cs:1685`, `:2070`); Step 2 widens it |
| `MoveMember` the seven builders to `SyntaxTargetMessages` | refused InvalidArgument: private/internal `BuildDeclarationCandidates`, `IsTopLevelType`, `NamespaceOf` |
| `MoveMember` five of them (without the two miss-detail members) | refused ValidationFailed: CS0103 x3, calls to staying public `NormalizeTypeName`, `BuildHintForCandidates` not qualified |
| `MoveMember` `BuildShadowedLocalFunctionHint` (route check, `returnDiff`) | validated; callers rewritten in 3 files; creates `public class`, not static |

Cannot be probed before Step 2 is written: the seven-member `MoveMember` and the resolver `MoveFile` after
widening. Fallbacks are in the Defaults of Steps 3 and 4.

## Out of scope

- Parent plan 2 (writing tools): fallback decisions D11 (beyond SafeDelete), D12, D13, D14 (beyond the
  Member(remove) and SummaryComment cases of D33 and D37), D16, D17, D18, D19, D20, D21; `InlineParameter` keeping the interface-or-implementation
  pick (D36); the member-before-type pick of attribute edits other than D15.
- Parent plan 3 (selectors and reads): D25 (D34); the Member(remove) caller precheck ignoring `containerName`
  (D35); read-side preference removal (`GetMemberSourceAsync`, `GetMethodSource`, caller search and
  implementation search including `GetOverloadKey` and the by-name container compare, call graph, control and
  data flow); deleting `RequireSinglePreferringInterfacePair`, `PreferNonInterfaceMember`,
  `FilterByContainingType` and the `requireContainerMatch` flag; the hidden `selectedHash`.
- [TODO.md](../../TODO.md) parked entry "Selectors for low-use tools' member lookups": code transforms,
  `AnalyzeMethod`, `GetMethodComplexity`, asyncify (D32), including their lenient containing-type filter.

## Risks and open decisions

- No open decisions: the three raised by the rewrite are settled in the parent as D34 (D25 goes to plan 3), D35
  (the caller precheck goes to plan 3) and D36 (`InlineParameter` goes to plan 2).
- Unverified: which existing tests rely on a removed pick in the modifier, signature and summary paths (only
  searched by test name); whether any ModelEval scenario removes a class that declares a constructor.
- Constraint: Step 14 must land before Step 16.
