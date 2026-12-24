# Plan: writing tools refuse wrong or ambiguous targets (resolver plan 2 of 3)

**Status:** IMPLEMENTED 2026-12-09. All 18 steps done; full suite at `c8d5954a`: 0 failed. Steps 1-17 (9a69da25, 3af7ff4c, 0b8b071d, 66069b25, 50988f35, 1dff0bfb, 36152ae5, ebab5eed, aa1373e3, 7312aad5, 618ade62, 581e685b, caf13d91, 9fbca839, 60da5d01, 49cee039, 902c6577; fixes 45befcf0, e3dcf7e6, 074bae94, f41190a3, a67cff59, ce0520bd, 8ece04d7, 0c9239dc); Step 18: 4077bde2, 46d23c89, c8d5954a. Owner confirmed all 12 overnight
ASSUMED choices (Q3, Q4, Q6, Q8, Q15, Q18, Q20-Q25), Batched mode, owner away. Staleness review at `8fb955c9`: nothing stale, no overlap.
The independent readiness review is clean (3 rounds, `3275c28`).

**Part of:** [plan_shared_symbol_resolver_refuses_wrong_targets](../plan_shared_symbol_resolver_refuses_wrong_targets.md), plan 2 of 3.

## Problem

Plan 1 ([plan_resolver_foundation](./plan_resolver_foundation.md), implemented 2026-12-09) moved the resolver to
`Engines.Core`, added exact container matching and fixed SafeDelete, InlineMethod, InlineClass and Member
replace/remove. Write paths remain that take a first match, a preferred candidate or a fallback, and one that keys the
edit by the wrong path. Evidence and site list:
[finding_lookups_pick_wrong_target_on_first_match_or_fallback](../../findings/closed/finding_lookups_pick_wrong_target_on_first_match_or_fallback.md).

Reproduced 2026-12-09 at `640c0d68` (probe Q5): `Member(operation: replace, filePath: "DocumentLookup.cs",
dryRun: true, returnDiff: true)` reports `affectedFiles: ["DocumentLookup.cs"]` and a diff of `@@ -0,0 +1,562 @@`
against `<solution root>\DocumentLookup.cs` (a new file); the real `RoslynSentinel.Common\DocumentLookup.cs` would stay
unchanged and the compile check says "no loaded project contains this path". The same bare name through
`Member(view)` resolves correctly.

## Decision

The parent's Decision log (D1-D38) is binding. This plan builds D11, D12, D13, D14 (residue), D16, D18, D20, D21 with
the ExtractLocalVariable side defect, and the Member/path-keying defect behind D13 (parent Q6); a selector for
`Inline` (D36, reopened); the shared docCommentId resolver for the four `SemanticFindReplace` sites; and the
`MoveMember` base-type re-find. It leaves D19 to plan 3 (Q2). Every other low-use write site gets a `// TODO:` marker
and an INBOX line (Q1). D32 groups (code transforms, `AnalyzeMethod`, `GetMethodComplexity`, asyncify) are not touched.

### Decision log (2026-12-09)

Owner answers (given in the session):

- Intake confirmed: goal, non-goals and "it worked" as in the Problem and "Done when" of this plan.
- Classification accepted: owner decisions Q1-4, 6, 8, 9, 15, 19; probes and investigations Q5, 14, 16, 17, 18;
  implementer defaults Q7, 10-13.
- **Q1: used tools plus the D-items.** Fix MoveMember, SemanticFindReplace and its docCommentId sites, D11-D21 and
  the side defect; every other low-use site gets `// TODO:` plus an INBOX line in the D32 style. Why: usage per
  `finding_tool_surface_usage_review` (MoveMember 47 calls, SemanticFindReplace 332; ExtractLocalVariable,
  ExtractMethod, Inline, BulkComment, NamedArguments, Introduce* near zero).
- **Q9: D21 covers ExtractLocalVariable only,** settled by Q1 (IntroduceVariable, IntroduceField,
  IntroduceParameter, `AdvancedStructuralEngine.cs:666,760,826`, become TODOs).
- **Q17: settled by Q1.** `CodeGenerationEngine.cs:1031`, `AdvancedStructuralEngine.cs:75,2442`,
  `CommentingEngine.cs:721,754`, `DeclarationModifierEngine.cs:531,828` and the ExtractMethod/ExtractConstant
  re-finds (`MsToolAugmentEngine.cs:1874,1183,1131`) are low-use: TODO plus INBOX, not built here.
- **Q2: D19 moves to plan 3** (read-only tool; plan 3 owns the read sites).
- **Q19: this plan runs first;** `plan_shared_tool_execution_pipeline` and `plan_error_codes_follow_cause` rebase
  onto it.

Owner confirmation 2026-12-09 (implement-plan session): all 12 choices below (Q3, Q4, Q6, Q8, Q15, Q18, Q20-Q25) confirmed as written,
Step 17 stays in. Run mode Batched, owner away during the run (decisions deferred to the tracker with a recommendation).

Confirmed (originally ASSUMED overnight, owner away: "assume recommended choices"):

- **Q3: A.** Optional `containerName`, `contextSnippet`, `lineBefore`, `lineAfter` on `Inline` for the kinds method,
  field and variable; `parameter` stays NotImplemented. Reopens D36 (its premise, a selector for `InlineParameter`,
  was moot: the kind throws NotImplemented after resolving). Evidence: `Inline` has no selector for any kind.
- **Q4: D13 path-keying stays in this plan** (no split; D28 stays at three plans).
- **Q6: option D, narrowed.** A write-side resolver of the real document path plus a `FileResolved` finding, applied
  at the write entries of the Services.Basic refactoring services, `CoreRefactoringService`, `AdvancedRefactoringTools`
  and `WriteFile(ReplaceFile)`; plus a guard in `ValidateAndApplyService` that refuses a new file whose bare name equals
  an existing loaded document, as the last, cut-able step. The guard covers refactoring tools only: `WriteFile`,
  `CreateFile`, `ApplyDiff` and `ReplaceSnippet` bypass it.
- **Q8: A.** With two or more instance constructors the snippet parameters select the constructor, otherwise
  Ambiguous with typed candidates.
- **Q15: option 1.** A docCommentId with several distinct source declarations is Ambiguous listing the project
  names; linked copies of one file merge by file path; `projectFilter` narrows it and selects which symbol is
  resolved; invertBoolean passes it on. Sites: `SemanticReplaceEngine.cs:57`, `ConstructionReplacer.cs:506,148`,
  `NullForgivingRemover.cs:116`, `InvocationReplacer.cs:127`. `NamedArgumentsEngine.cs:218` and
  `EditImpactAnalyzer.cs:291` become TODOs (Q1).
- **Q18:** pass the resolved base declaration to `MoveMembersToBaseTypeAsync` instead of re-finding by name.
- **Q20: D11 and `ConvertExpressionBody`.** `ConvertExpressionBodyAsync` is reachable only from
  `CodeTransformTools.cs:500` (Tools.Experimental, a D32 group). Member replace becomes strict (a mismatching
  `contextSnippet` is an error, also with one candidate). `ConvertExpressionBody` keeps today's behaviour through an
  `[Obsolete]` helper, so the `trustSingleCandidate` parameter leaves `ResolveBySnippetWithWarning` and
  `ResolveBySnippetOrThrow`.
- **Q21: D14 residue is smaller than the parent says.** Member replace never targets a type
  (`MemberEditEngine.cs:~466-481` resolves over members only; a class declaration as source is refused), so replace
  gets no `preferredTarget` and `ReplaceMember_Constructor_ReplacesConstructorBody` stays. The class-line-snippet
  case is closed by D11. The enum probe's `PreferConstructorOverType` (`SymbolNavigationEngine.cs:2903`) is a no-op
  there (type kinds are filtered out first) and is removed.
- **Q22: D20 is strict.** Several top-level types and no `targetTypeName` is Ambiguous even when one type already
  matches the file name; the `BUG_61_SyncTypeAndFilename_*` tests flip.
- **Q23: D16 does not count static constructors** (they cannot take parameters). Two or more instance constructors
  with no selecting snippet: Ambiguous; a snippet selecting a static constructor: `ToolTargetIneligibleException`.
  The constructor is chosen once and passed to the cascade.
- **Q24: exception types.** D18 `ToolNotFoundException` listing the actual names; D21 `ToolInvalidArgumentException`
  listing the whole expressions; D12 a wrong arity filters the method out so the ranked NotFound stands.
- **Q25: D21 side defect** uses a typed `[JsonIgnore]` init property on `DocumentEditResult` (precedent
  `BackingFieldRemoved`), not text parsing.

Readiness (plan-design): independent review (fresh `explore-tier2`, sonnet, three rounds: 13 failures, then 5, then 0
blocking) clean at `3275c28` on 2026-12-09. The owner confirmed the assumed choices unchanged on 2026-12-09, so the
review stands. Re-run the check if any of them is reopened.

Defaults settled without a question (implementer defaults, each stated in its step): Q7 (D11 removal of
`trustSingleCandidate`, with Q20), Q10 (top-level types only count for D20), Q11 (D12 wrong arity refused, preview
reports the note), Q12 (D14, see Q21), Q13 (D18 errors list the names).

## Current design

Built: a write-side path resolver (`WriteTargetResolver`) so a bare file name edits the real file and says so, applied
at the write entries, plus a refusal guard; a docCommentId resolver that refuses several declarations; strict
snippets, constructors, parameter and expression targets (D11, D12, D14 residue, D16, D18, D20, D21); selectors on
`Inline`; the `MoveMember` base re-find fixed. Left out: D19, the low-use sites (TODO plus INBOX), D32 groups,
`ReplaceSnippet`, `ReplaceRange`, `ApplyDiff` (already resolve to the real path). Exceptions to the checklist: none
requested. Simplest version (checklist 7): per-entry resolution plus a finding merge, no ambient success-side
finding channel in the marshaller (that would be a pipeline change on the hot path, `ToolResultMarshaller.cs:170`),
and no change to `ResolveFromWire` itself, which `CreateFile` and `WriteFile` need to stay path-only.

## Execution rules

Run mode: Batched. 18 steps across 10 projects, many edits in files over 1500 lines; an orchestrator per batch.

- Tests assert exception type, `ToolErrorCode`, typed candidate fields, `StructuredDetail`, a parsed result or an
  unchanged file, never message text. `MessageTextRatchetTests` fails any new test file with a message-text check
  (baseline `docs/known-long-message-pins.txt`); a flipped test that drops its `Warnings[0]` checks lowers its
  baseline, which is allowed (refresh with `ROSLYNSENTINEL_UPDATE_LONG_MESSAGE_BASELINE=1`).
- Typed candidates attach to an ambiguity error only when `ResolveBySnippetOrThrow` gets `filePath:`; every call that
  gains an Ambiguous path passes it.
- Tool error and hint text carries facts and options only, never policy; a not-found error states what was searched
  and names the next call (`plan-design` skill, "Tool authoring rules"). A hint that names a parameter uses
  `ToolCallHint.Call(...)` so the name is real.
- Implementers never run tests or `scripts/Generate-ArchitectureMap.ps1`. The dispatcher runs the "Done when" tests,
  one `Build`/`RunTest` at a time, and edits `docs/current/` files a step lists.
- Description changes (Steps 6, 7, 8, 9, 11, 13) move tool-surface goldens in `Tests.Harness` and `Tests.ModelEval`.
  The dispatcher regenerates them once, in Step 18, per `reference_changing_claude_lean_tools.md`
  (`RunTest` with `ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1`, then re-run without it) and commits them with `Plan:`.
  Goldens stay red between Step 6 and Step 18; the dispatcher does not treat that as a regression.
- New `CS0618` warnings are expected from Step 3 on; compare other warnings with `docs/known-build-warnings.*.txt`.
- Additions to files over 1500 lines (checklist 4): `SymbolNavigationEngine` (3839), `AdvancedStructuralEngine` (2513),
  `SignatureEditEngine` (2294), `MemberMoveEngine` (2289), `BasicRefactoringEngine` (2034), `WorkspaceFileEditService`
  (2614), `WorkspaceReadNavigationService` (2281), `WholeFileWriteService` (1596), `RefactoringStructuralService`
  (1576), `SemanticReplaceEngine` (1549) get in-place edits only (Step 1 replaces three inline strings in the two
  read services by a call to one factory, a net shrink); the new logic lives in new files in `Engines.Core` (`WriteTargetResolver`,
  `DocCommentIdResolver`). Net growth per file is a few lines, and the D14 residue step shrinks `SymbolNavigationEngine`.
- Line numbers below come from the working tree on 2026-12-09 (HEAD `640c0d68`, server binary stale); find sites by
  member name.

Overlap and baseline: no other session holds these files (peer `roslynsentinel-e6` works on the roadmap-layering
plan, docs only). `plan_shared_tool_execution_pipeline` (DRAFT) and `plan_error_codes_follow_cause` (IN-PROGRESS since
2026-10-19) mention the same files and rebase onto this plan (Q19). Before Step 1 the dispatcher records the HEAD hash
with `Git(operation: log, count: 1)` in the run tracker as the baseline and runs the full suite there once (plan 1
recorded 0 failed at `e6e0b312`; docs-only commits since).

Short names: EC = `RoslynSentinel.Engines.Core`, EB = `Engines.Basic`, EA = `Engines.Advanced`,
SB = `Services.Basic`, TA = `Tools.Advanced`, TR = `RoslynSentinel.Tests.Resolution` (references Common, EC, EB,
Tests, Tests.Support.Basic), TEB = `Tests.Engines.Basic`, TEA = `Tests.Engines.Advanced`, TTB = `Tests.Tools.Basic`,
TTA = `Tests.Tools.Advanced`, TS = `Tests.Server`.

### Tool probes (2026-12-09, `640c0d68`, working tree)

- **Member dry run through a bare name** (the defect): see Problem. Note: with `returnDiff: true` the new-file dry
  run returned a 29 KB diff; a step test must not request a diff.
- **ReplaceSnippet sweep route.** `ReplaceSnippet(action: validate, filePath:
  RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs, oldContent: "FilePathWrapper
  filePathResolved = _workspaceManager.ResolveFromWire(filePath);")` returned Ambiguous with 7 candidates, each with
  its `withinMember` and `matchLine` (Member 636, TypedMember 1097, ModifyEnum 1156, ModifyAttribute 1263,
  ModifyModifier 1368, ModifyBaseType 1479, SyncTypeAndFilename 1534). A `batchEdits` call takes at most 20 edits and
  resolves them against the original text, so one call per file with `matchLine` per item is the sweep route.
- Active in claude-lean per `McpServerStatus`: ReplaceSnippet, ReplaceRange, Member, ChangeSignature,
  SemanticFindReplace, MoveMember, UsingDirective, RenameSymbol. Inactive (implementers editing C# only need the
  active ones; the tests build the tool classes in process): `ParameterEdit`, `Declaration`, `Inline`,
  `ConstructorParameter`, `SyncTypeAndFilename`, `ExtractLocalVariable`, `IntroduceParameterObject`.
- Not probed (no step relies on a call-site-updating tool): `ChangeSignature`, `MoveMember`, `RenameSymbol`. Step 14
  includes tracing whether those entries are wire-keyed.

### Sizing

Tiers from `.claude/implementer-tiers.json` (D0: 3 files, 10 edits; D1: 3 files, 15 edits; S2: 2 ops, 25 files, 100
sites, 3 projects). Counts are estimates; "over D1" steps go to `implementer-senior`.

| Step | `.cs` files | Edits | Call sites | Projects | Limit | Lane | Effort |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 write-target resolver | 5 | 9 | 3 | 5 | over D1 | implementer-senior | S |
| 2 docCommentId resolver | 4 (+ test builder) | new | 0 | 3 | over D1 | implementer-senior | M |
| 3 D11 strict snippet | 3 + 3 test files | 14 | 2 | 4 | over D1 | implementer-senior | M |
| 4 D12 generic arity | 3 + 3 test files | 10 | 3 | 4 | over D1 | implementer-senior | S |
| 5 D14 enum probe | 1 | 2 | 0 | 1 | D0 | implementer | S |
| 6 D16 constructor choice | 3 + 2 test files | 10 | 3 | 3 | over D1 | implementer-senior | M |
| 7 D18 IntroduceParameterObject | 2 + 1 test | 5 | 0 | 2 | D0 | implementer | S |
| 8 D20 SyncTypeAndFilename | 2 + 3 test files | 6 | 0 | 3 | over D1 | implementer-senior | S |
| 9 D21 ExtractLocalVariable | 4 + 2 test files | 9 | 1 | 3 | over D1 | implementer-senior | S |
| 10 Q18 MoveMember base | 1 + 1 test | 4 | 1 | 2 | D0 | implementer | S |
| 11 Q3 Inline selectors | 5 + 3 test files | 16 | 1 | 4 | over D1 | implementer-senior | M |
| 12 Q15 construction and invocation | 2 + 2 test files | 10 | 3 | 3 | over D1 | implementer-senior | M |
| 13 Q15 null-forgiving and invertBoolean | 4 + 3 test files | 12 | 2 | 3 | over D1 | implementer-senior | M |
| 14 D13 sweep: RefactoringStructuralService | 1 + 1 test | about 30 | 0 | 2 | over D1 | implementer-senior | M |
| 15 D13 sweep: the other services | 4 + 1 test | about 25 | 0 | 2 | over D1 | implementer-senior | M |
| 16 D13 sweep: AdvancedRefactoringTools and WriteFile | 2 + 2 test | about 16 | 0 | 3 | over D1 | implementer-senior | S |
| 17 guard (cut-able) | 6 + 1 test | about 10 | 14 | 4 | over D1 | implementer-senior | M |
| 18 markers, goldens, close | 0-1 | n/a | 0 | 0 | dispatcher | dispatcher | S |

Pairs (disjoint files; the lanes edit, the dispatcher builds once): 1 with 2; 4 with 5; 6 with 8; 10 with 12.
Everything else is sequential: Steps 3, 7 and 11 all edit `AdvancedStructuralEngine`, Steps 9 and 15 both edit
`RefactoringExtractionDocsService`, Steps 7, 11 and 16 all edit `AdvancedRefactoringTools`, Steps 12 and 13 both edit
the Q15 replacer files and `ReplacerDuplicateIdTests`.

## Steps

### Step 1 - Write-target resolver and one FileResolved finding
- Files: `Common/OtherDataItem.cs` (add `Sources.FileResolved` and a message factory), `EC/Resolution/WriteTargetResolver.cs`
  (new), `SB/FileEdits/WorkspaceFileEditService.cs` and `SB/Navigation/WorkspaceReadNavigationService.cs` (the three read
  sites use the factory), `TR/WriteTargetResolverTests.cs` (new)
- Depends on: none (pairs with Step 2)
- Effect: text-neutral. The read sites keep the same message text; no tool calls the resolver yet. No csproj edit:
  `Tools.Advanced` already reaches `Engines.Core` through `Engines.Advanced` (`docs/generated/architecture_projects.md:10,38`),
  and a new `ProjectReference` would make `ArchitectureDocFreshnessTests` fail until regeneration.
- NEW-DTO: WriteTargetPath (Result, Engines.Core.Resolution)
  Evaluated: FilePathWrapper - a path only, no finding; FileCandidate - a ranked candidate for a not-found error; SymbolResolution - a symbol plus note for docCommentId resolution, engine plumbing
  Wire impact: none (in-process; the finding reaches the wire as an existing `OtherDataItem` in `otherData`)
- Change:
  - `OtherDataItem.Sources.FileResolved` (the literal `"FileResolved"` currently sits inline at
    `WorkspaceFileEditService.cs:927`, `WorkspaceReadNavigationService.cs:334` and `:508`) plus one factory
    `OtherDataItem.FileResolved(string requestedPath, string resolvedPath)` producing today's text
    `'{requested}' resolved to {resolved} (the only loaded file with that name)` with severity Info. The three read
    sites call it.
  - `public sealed record WriteTargetPath(FilePathWrapper Path, OtherDataItem? Finding)` and
    `public static class WriteTargetResolver` with
    `public static Task<WriteTargetPath> ResolveAsync(IWorkspaceManager workspace, string? wirePath, CancellationToken ct)`
    in `RoslynSentinel.Engines.Core.Resolution`. Behaviour: `workspace.ResolveFromWire(wirePath)`; return it unchanged with
    no finding when there is no loaded solution, when `GetDocumentAsync` finds the exact document, or when the lookup is
    NotFound or Ambiguous (the engines keep reporting their own errors). Otherwise call
    `DocumentLookup.TryResolveUniqueBareName(solution, wirePath)` (`Common/DocumentLookup.cs:544`, accepts only names
    with no directory part) and, on a hit, return `workspace.ResolveFromWire(candidate.Path)` with the factory's
    finding. "No loaded solution" means `workspace.GetSolutionAsync(...)` throws `SolutionNotLoadedException`
    (`IWorkspaceReader.cs:67`, `FakeWorkspaceManager.cs:113-118`; it returns a non-nullable `Solution`): catch it and
    return the requested path unchanged. Use the same `ReadSource` the read services pass (the implementer reads
    `WorkspaceFileEditService.cs:~915-927` for it). Also add a generic
    helper on `WriteTargetPath`, `TResult WithFinding<TResult>(TResult result) where TResult : IOtherDataResult`, that
    returns the result unchanged when `Finding` is null, else `(TResult)result.WithOtherData(...)` with the finding
    appended (`IOtherDataResult.WithOtherData` returns `object`, hence the cast; `Common/OtherDataItem.cs:40-43`;
    `OtherDataItem.Merge` takes two lists, so pass a one-item list). It serves `AppliedChangeSummary` (Steps 14, 15) and `ApplyChangesResult` (Step 16,
    `WriteFile`) alike; if either does not implement `IOtherDataResult`, add the interface to it (RESCOPE if more).
- Placement (checklist 3, 4): `Engines.Core` is the lowest layer that needs it, because engine-layer write sites
  (`MsToolAugmentEngine`, `LogicOptimizationEngine`) key by the wire path too; a Services-only home would need a
  second copy. Nothing goes into top-level `Common` except the one constant and factory next to `OtherDataItem`.
- Tests (`TR/WriteTargetResolverTests`, fixture: `FakeWorkspaceManager.ReadWrite()` (the constructor is not public)
  with `TestSolutionBuilder`, `SolutionPath` set so the root is known; assert `Path` and `Finding` fields):
  `BareNameOfUniqueFileInSubfolder_ReturnsRealPathAndFinding`, `ExactPath_ReturnsSameWithoutFinding`,
  `BareNameMatchingTwoFiles_ReturnsRequestedPathUnchanged`, `UnknownBareName_ReturnsRequestedPathUnchanged`,
  `NoSolutionLoaded_ReturnsRequestedPathUnchanged`.
- Done when: `Build` 0 errors; `WriteTargetResolverTests`, `FileBareNameAutoResolveTests` and
  `DocumentLookupBareNameTests` pass.
- Defaults: the finding text is the existing read text, unchanged. Unspecified behaviour is a RESCOPE.
- Effort: S
- Done: 9a69da25, fix 45befcf0. As built: `DocumentLookup.TryGetDocument` returns Found for a unique bare name at another
  path, so the resolver returns the path unchanged only for Ambiguous or an exact-path hit and otherwise calls
  `TryResolveUniqueBareName` (the "NotFound or Ambiguous" wording above is superseded). `AppliedChangeSummary` and
  `ApplyChangesResult` already implement `IOtherDataResult`.

### Step 2 - docCommentId resolver with typed candidates
- Files: `EC/Resolution/DocCommentIdResolver.cs` (new), `Common/AmbiguousCandidate.cs` (one init property),
  `RoslynSentinel.Tests/TestSolutionBuilder.cs` (a per-file path override on `TestSourceFile`, so one file can be linked
  into two projects), `TR/DocCommentIdResolverTests.cs` (new)
- Depends on: none (pairs with Step 1; the files are disjoint)
- Effect: text-neutral (no caller yet). The `AmbiguousCandidate` JSON gains `projectNames` only when set.
- NEW-DTO: ResolvedDeclaration (Result, Engines.Core.Resolution)
  Evaluated: SymbolResolution - one symbol plus a note, no project set; AmbiguousCandidate - the error-side view, no symbol or compilation
  Wire impact: none (in-process)
- NEW-DTO: DocCommentIdResolveResult (Result, Engines.Core.Resolution)
  Evaluated: SymbolResolution - one symbol, cannot hold several declarations; MissingParameterListResolver tuple - overload ids only
  Wire impact: none (in-process; the error side is the existing `ToolAmbiguousMatchException` candidates)
- Change: in `RoslynSentinel.Engines.Core.Resolution`:
  - `public sealed record ResolvedDeclaration(ISymbol Symbol, Compilation Compilation, IReadOnlyList<string> DeclaringFilePaths, IReadOnlyList<string> SeenFromProjects)`
    and `public sealed record DocCommentIdResolveResult(string DocCommentId, IReadOnlyList<ResolvedDeclaration> Declarations)`
    with `ResolvedDeclaration? Single { get; }` and `ResolvedDeclaration RequireSingle(string parameterName, Func<string, string?>? retryCall)`
    (`parameterName` is the wire name of the filter the hint tells the caller to pass, `"projectFilter"`;
    `retryCall` builds the example call text from a project name)
    (throws `ToolAmbiguousMatchException` when `Declarations.Count > 1`, with one `AmbiguousCandidate` per declaration:
    `FilePath`/`Line` of its first declaration, `Kind`, `Signature`, `ProjectNames` = the declaring projects, hint
    built with `ToolCallHint.Call(..., ("projectFilter", <name>))`; NotFound when empty).
  - `public static class DocCommentIdResolver` with
    `Task<DocCommentIdResolveResult> ResolveAsync(Solution solution, string docCommentId, IReadOnlyCollection<string>? projectFilter, CancellationToken ct)`.
    One pass over `solution.Projects` collects every `GetSymbolsForDeclarationId` hit, groups hits by the sorted set of
    declaring file paths (a file linked into two projects collapses into one declaration; a symbol with no source is
    keyed by assembly identity), and records the projects that can see each. `projectFilter` keeps the declarations seen
    from at least one named project (so a filter naming only a consumer project still works, as the existing tests do).
  - `AmbiguousCandidate`: add `public IReadOnlyList<string>? ProjectNames { get; init; }` after `ContainingNamespace`,
    following the `IsTopLevel` precedent (dto-conventions: reuse; a project name cannot go in `ContainingNamespace`,
    which holds a type's namespace).
- Tests (`TR/DocCommentIdResolverTests`; fixture `TestSolutionBuilder.CreateSolution(root, TestProjectSpec[])` for two
  projects declaring the same type; a linked file needs a per-file path override, add it to the builder if missing;
  asserts on `Declarations.Count`, `SeenFromProjects`, `Candidates[i].ProjectNames`, `ErrorCode`):
  `SameFqnInTwoUnrelatedProjects_ReturnsTwoDeclarationsWithProjectNames`, `LinkedFileInTwoProjects_IsOneDeclarationSeenFromBoth`,
  `ProjectFilterNamingOneDeclaringProject_SelectsIt`, `ProjectFilterNamingOnlyAConsumer_SelectsTheDeclarationItSees`,
  `RequireSingle_TwoDeclarations_ThrowsAmbiguousWithProjectNames`, `RequireSingle_NoDeclaration_ThrowsNotFound`.
- Done when: `Build` 0 errors; `DocCommentIdResolverTests` pass.
- Defaults: reuse: `SymbolResolver`, `SymbolWireResolver`, `MissingParameterListResolver`, `SymbolValidator` and
  `MappingEngine.ResolveType` were checked and rejected (each resolves in one project, takes the first hit, or only
  builds text). Unspecified behaviour is a RESCOPE.
- Effort: M
- Done: 3af7ff4c, fix e3dcf7e6. As built: `ProjectNames` holds `SeenFromProjects` (declaring plus seeing projects), not
  declarers only; `RequireSingle` takes the example call text from the `retryCall` delegate (one project name), so the
  caller wraps `ToolCallHint.Call`; NotFound uses `MissingTargetKinds.Declaration`.

### Step 3 - D11: a mismatching contextSnippet is an error with one candidate
- Files: `EC/Resolution/SyntaxTargetResolver.cs`, `EB/MemberEditEngine.cs`, `EA/AdvancedStructuralEngine.cs`;
  tests edited: `TEB/MemberRefactoringTests.cs`, `TTB/DeclarationModifierTests.cs`, `TTB/MemberTargetToolTests.cs`
  (`TEA/BugFixTests.cs` and `TS/CodeTransformToolsOutcomeTests.cs` are run, not edited)
- Depends on: none
- Effect: behaviour-changing. Member replace with a snippet that matches nothing in the single candidate is NotFound
  (no write); a snippet matching only outside the candidate is Ambiguous with typed candidates; the "mismatching
  snippet" warning item disappears from Member replace.
- Change:
  - `SyntaxTargetResolver.ResolveBySnippetWithWarning` (`:735`) and `ResolveBySnippetOrThrow` (`:719`): delete the
    `trustSingleCandidate` parameter and the shortcut block (`:753-764`). Keep the tuple return of
    `ResolveBySnippetWithWarning` (`OutlineWalkerTests:152` deconstructs it).
  - Add `[Obsolete("D32: code-transform tools keep the single-candidate shortcut; remove with the tool")]`
    `ResolveBySnippetTrustingSingleCandidate(...)` in `SyntaxTargetResolver` holding the old shortcut for
    `AdvancedStructuralEngine.ConvertExpressionBodyAsync` (`:1745`); that call and its `Warnings` at `:1813` keep today's
    behaviour.
  - `MemberEditEngine.ResolveReplaceTargetAsync` (`:480`): call the strict form with `filePath:`; drop `snippetWarning`
    from the 6-tuple, from `ReplaceWarnings` (`:320`) and from `ReplaceLocalFunctionAsync` (`:273`).
  - Flip the four tests that pin the warn-and-write behaviour of Member replace (names in the test list); delete their
    `Warnings[0]` message checks. Update the two stale comments: the `trustSingleCandidate` text in the
    `SyntaxTargetResolver` doc comments and the `DocumentEditResult.Warnings` summary that mentions the snippet warning.
- Tests (flipped): `MemberRefactoringTests.ReplaceMember_SingleNonOverloadedMember_MismatchedContextSnippetIsIgnored` and
  `..._MismatchedContextSnippetWarnsOnce` (:2956, :2972) become errors (assert `ToolNotFoundException`, file text
  unchanged); `DeclarationModifierTests.ReplaceMember_SingleCandidateWithMismatchedContextSnippet_SurfacesMemberOtherDataItem`
  (:103) and `ChokepointAndOwnItems_BothKept` (~:122) lose the warning item. Kept as-is (they now exercise the Obsolete
  path): `BugFixTests.ConvertExpressionBody_UnambiguousMemberWithMismatchedContextSnippet_StillSucceeds` (:2548) and
  `..._WarnsOnce` (:2564), `CodeTransformToolsOutcomeTests.ApplyMethodCodeTransform_ConvertExpressionBodyWithWarning_CarriesCautionOtherDataItem`
  (:441). New (`TTB/MemberTargetToolTests`): `Replace_SingleCandidate_SnippetMatchesNothing_IsNotFoundAndWritesNothing`,
  `Replace_SingleCandidate_SnippetElsewhereInFile_IsAmbiguousWithCandidates` (assert `ErrorData.ErrorCode`,
  `StructuredDetail`, unchanged file). Passing: `..._MatchingContextSnippetHasNoWarning`, `..._BlankContextSnippetHasNoWarning`.
- Done when: `Build` 0 errors; the named tests, `GenericContainerNameTests`, `OverloadAmbiguityHintTests`,
  `OutlineWalkerTests`, `Tests.Resolution` and `MessageTextRatchetTests` pass.
- Defaults: the removed parameter has 2 production callers; the 10 test call sites in 4 files (`GenericContainerNameTests`
  5, `OverloadAmbiguityHintTests` 2, `Tests.Resolution/Corpus/ResolverAdapters.cs` 2, `OutlineWalkerTests` 1) do not
  pass the flag and keep compiling. Unspecified behaviour is a RESCOPE.
- Effort: M
- Done: 0b8b071d. As built: the two flipped `MemberRefactoringTests` assert the throw only (`ReplaceMemberAsync` never
  writes); the new NotFound test asserts `ErrorCode` but not `StructuredDetail` (INBOX line).

### Step 4 - D12: a wrong generic arity is refused; preview reports the note
- Files: `Common/MissingParameterListResolver.cs` (existing, 68 lines), `EB/DiscoveryEngine.cs`,
  `Common/OtherDataItem.cs` (a `Sources.ParameterListResolved` constant), `TEA/DiscoveryEngineTests.cs`,
  `TTB/RenameSymbolMissingParameterListTests.cs`, `MissingParameterListResolverTests.cs`
  (verify the last file's project with `Search`)
- Depends on: Step 1 (same file `OtherDataItem.cs`); pairs with Step 5
- Effect: behaviour-changing. ``M:Ns.C.Echo``2`` against a sole `Echo<T>` is NotFound (it resolved before);
  `PreviewRenameImpact` returns the same note rename and delete already show.
- Change: `MissingParameterListResolver.FindAsync` (`:55-60`): parse the `` ``n `` suffix of the name; when present
  and different from `m.Arity`, drop the method (the ranked NotFound stands). No suffix: a sole method still resolves
  (D12). The preview (`DiscoveryEngine.cs:553-556`, `symbol = resolution.Symbol!` drops `resolution.Note`) reports the
  note the way rename does (`RefactoringSignatureService.cs:120` reads `resolution.Note`): as an `otherData` item, not
  a prose field (`SymbolResolution.Note` is documented as engine plumbing, not a wire type; checklist 6/13).
  `RenameImpactPreview` (`DiscoveryEngine.cs:15`) is a plain positional record today with no carrier, so the step makes
  it implement `IOtherDataResult` with an `OtherData` list (precedent: `DiagnosticEngine`, `TypeMembersResult`,
  `SymbolSearchResult`) and adds `OtherDataItem.Sources.ParameterListResolved` (one definition, in
  `Common/OtherDataItem.cs`, beside the Step 1 constant). `SymbolRelationshipService.cs:236-241` returns the whole
  record, so it needs no edit.
- Tests: `MissingParameterListResolverTests.FindAsync_GenericMethodWrongArity_ReturnsNothing`;
  `RenameSymbolMissingParameterListTests` a wrong-arity case asserting `ToolErrorCode.NotFound`;
  `DiscoveryEngineTests.PreviewRenameImpact_MethodIdWithoutParameterList_ReportsNote` (asserts an `otherData` item of
  the note's source exists and the full id resolved). Stays: `FindAsync_GenericMethodIdWithAritySuffix_MatchesByBareName`.
- Done when: `Build` 0 errors; the named tests pass.
- Defaults: the note wording at `SymbolWireResolver.cs:75` is unchanged. Unspecified behaviour is a RESCOPE.
- Effort: S
- Done: 66069b25. As built: rename and delete still carry the note as the prose field `DocCommentIdNote` (existing TODO), not otherData.

### Step 5 - D14 residue: remove the enum probe's no-op preference
- Files: `EB/SymbolNavigationEngine.cs`
- Depends on: none (pairs with Step 4)
- Effect: text-neutral. At `:2903` `PreferConstructorOverType` runs after the type kinds were filtered out, so it
  changes nothing (verified from source).
- Change: delete the call in `TryGetEnumMemberContainerNameAsync` (`:2876-2922`). Two production callers
  (`RefactoringStructuralService.cs:725,834`) are unaffected.
- Done when: `Build` 0 errors; `MemberRefactoringTests` and the enum-member tests in `BasicRefactoringTests` (both in
  `Tests.Engines.Basic`) pass.
- Defaults: if removal breaks a test, RESCOPE (the "no-op" claim was wrong).
- Effort: S
- Done: 50988f35.

### Step 6 - D16: adding a constructor parameter chooses the constructor
- Files: `EB/SignatureEditEngine.cs`, tool descriptions in `Tools.Basic/RefactoringSignatureTools.cs` and
  `Tools.Basic/ParameterEditTools.cs` (the `className` text), `TTB/ConstructorSelectionTests.cs` (new),
  `TTB/ConstructorParameterCallSiteFixupTests.cs` (one test flips)
- Depends on: none (pairs with Step 8)
- Effect: behaviour-changing. A class with two or more instance constructors and no selecting snippet is Ambiguous
  (before: the first constructor, static ones included); a snippet inside a constructor selects it; a snippet selecting
  a static constructor is `TargetIneligible`.
- NEW-DTO: ConstructorTarget (Result, Engines.Basic, private nested in SignatureEditEngine)
  Evaluated: SyntaxNodeCandidate - one node with a snippet, no class/constructor pair; a tuple - banned across boundaries (checklist 1)
  Wire impact: none (in-process)
- Change: `ResolveAddConstructorTargetClass` (`:31-46`) and the two bodies (`AddConstructorParameterAsync` `:48`,
  `AddConstructorParameterWithCallSitesAsync` `:168`) resolve once to a `ConstructorTarget(TypeDeclarationSyntax Class,
  ConstructorDeclarationSyntax Constructor)` record (a private nested type of `SignatureEditEngine`, namespace
  `RoslynSentinel.Engines.Basic`) and pass it on; the
  cascade (`:201`, `:262`) no longer re-picks. Instance constructors only are counted; with two or more, resolve with
  `ResolveBySnippetOrThrow(..., filePath: ...)` over `BuildDeclarationCandidates` of the constructors, so the candidates
  carry the snippet to pass. One instance constructor still resolves without a snippet. Static: `ToolTargetIneligibleException`
  as the cascade does today. `GetConstructorParametersAsync` (`:446`, view) is not changed: `// TODO: view picks the first
  constructor` plus INBOX line. Description text: add "with several constructors the snippet selects the constructor".
- Tests (`TTB/ConstructorSelectionTests`, fixture `InMemoryWorkspace`): `AddConstructorParameter_TwoConstructors_NoSnippet_IsAmbiguousWithBoth`,
  `AddConstructorParameter_TwoConstructors_SnippetInSecond_EditsSecond`,
  `AddConstructorParameter_StaticAndInstanceConstructor_EditsTheInstanceOne`,
  `AddConstructorParameter_SnippetSelectsStaticConstructor_IsTargetIneligible`,
  `AddConstructorParameterWithCallSites_TwoConstructors_NoSnippet_IsAmbiguous`. Flips:
  `ConstructorParameterCallSiteFixupTests.<ThisInitializerInSameFile_MergesIntoOneText>` (`:236`; the class has
  `Svc(int a)` and `Svc() : this(7)` and passes no snippet; add a snippet naming the constructor to change). Stays: the
  6 `AddConstructorParameter_*` tests in `MemberRefactoringTests` (`:2772-2866`) and
  `..._UnmatchedContextSnippet_ThrowsToolNotFound` (`:3370`). The implementer also searches `ParameterEditToolTests`,
  `MethodSignatureCallSiteTests` and `RefactoringEngineFormatCharacterizationTests` for a class with two instance
  constructors and no snippet, and flips each such test the same way (report them).
  `RemoveConstructorParameterAsync` has the same first-constructor pick: `// TODO:` plus INBOX line (Step 18).
- Done when: `Build` 0 errors; the named tests and `MemberRefactoringTests` pass.
- Defaults: the entry points are `ConstructorParameter` and `ParameterEdit(operation: constructor)`; `ChangeSignature`
  does not reach this code. Unspecified behaviour is a RESCOPE.
- Effort: M
- Done: 1dff0bfb. As built: `ConstructorTarget.Class` is `ClassDeclarationSyntax`; the call-site cascade re-finds the
  constructor by position in the rewritten tree. No further tests needed flipping. Open (deferred decision): a class whose
  only constructor is static, with no selecting snippet, now gets a new instance constructor synthesized (before: the
  static one was edited and the cascade threw `TargetIneligible`).

### Step 7 - D18: IntroduceParameterObject errors on a snippet or name that matches nothing
- Files: `EA/AdvancedStructuralEngine.cs`, `TEA/AdvancedStructuralFormatCharacterizationTests.cs`, description of
  `parameterNames` in `AdvancedRefactoringTools.cs`
- Depends on: Step 3 (same engine file)
- Effect: behaviour-changing. A snippet matching no method in the family (`:~1344-1352`) is `ToolNotFoundException`
  (`MissingTargetKinds.Method`, as the 2+ family branch already does); a `parameterNames` entry matching no parameter
  (`:~1394-1403`) is `ToolNotFoundException` listing the actual parameter names.
- Change: as above; `CancellationToken` parameters stay excluded and do not count as unmatched.
- Tests: `IntroduceParameterObject_SnippetMatchesNothingInFamily_IsNotFound`, `..._ParameterNameMatchesNothing_IsNotFound`,
  `..._OnePartiallyWrongName_IsNotFound` (assert exception type and the unchanged text). The 35 existing call sites in 4
  files use valid names and stay.
- Done when: `Build` 0 errors; `AdvancedStructuralFormatCharacterizationTests`, `BugFixTests`, `FinalRegressionTests`,
  `AdvancedToolsTests` pass.
- Defaults: the new error carries the names as facts only. Unspecified behaviour is a RESCOPE.
- Effort: S
- Done: 36152ae5. The `parameterNames` description in `AdvancedRefactoringTools.cs` changed (moves a golden for Step 18).

### Step 8 - D20: SyncTypeAndFilename is Ambiguous with several types and no name
- Files: `EB/StructuralRefinementEngine.cs` (`SyncTypeAndFilenameAsync`, `:~75`), `Tools.Basic/RefactoringStructuralTools.cs`
  (`targetTypeName` text at `:~181`), `TTB/SyncTypeAndFilenameTests.cs`, `TEA/BugFixTests.cs`,
  `TEA/FinalRegressionTests.cs` (verify each file's project with `Search`)
- Depends on: none (pairs with Step 6)
- Effect: behaviour-changing. A file with several top-level types and no `targetTypeName` is `ToolAmbiguousMatchException`
  with one candidate per type (no write). Before: the first type was used.
- Change: when `targetTypeName` is null and `topLevelTypes.Count > 1`, throw with candidates from
  `BuildDeclarationCandidates`, the hint built with `ToolCallHint.Call("SyncTypeAndFilename", ("filePath", ...),
  ("targetTypeName", name))`. Update the parameter text ("omit only when the file declares one top-level type").
- Tests: flip `BugFixTests.BUG_61_SyncTypeAndFilename_PicksPrimaryType_UsesStaging` (:495) and
  `FinalRegressionTests.BUG_61_SyncTypeAndFilename_UsesStagingMechanism` (:49) to name the type; new
  `SyncTypeAndFilename_TwoTopLevelTypes_NoName_IsAmbiguousAndWritesNothing` and
  `SyncTypeAndFilename_TwoTopLevelTypes_NamedType_RenamesFile`. Stays: `..._TargetTypeName_SelectsNonFirstDeclaredTypeAsync`.
- Done when: `Build` 0 errors; the named tests pass.
- Defaults: top-level types only count; a nested type does not. `BuildDeclarationCandidates` takes
  `SyntaxNodeCandidate`s; wrap each top-level `BaseTypeDeclarationSyntax` the way `ResolveCandidates` does for a type,
  and if that is not possible build the `AmbiguousCandidate`s by hand (report it). Unspecified behaviour is a RESCOPE.
- Effort: S
- Done: ebab5eed, fix 074bae94 (`SyncTypeAndFilename_FileAlreadyMatchingItsType_...` flipped: its source declares three types).

### Step 9 - D21 and the summary defect: ExtractLocalVariable
- Files: `EB/BasicRefactoringEngine.cs` (`ExtractLocalVariableAsync`, `:~845`, `GetUniqueVariableName` `:~880`),
  `Common/DocumentEditResult.cs` (one typed `[JsonIgnore]` init property), `SB/Refactoring/RefactoringExtractionDocsService.cs`
  (`:263` and the description string near `:257` that echoes `variableName`), `Tools.Basic/RefactoringExtractionDocsTools.cs`
  (`exactExpressionText` text `:~76`), tests in `TEB/ExtractLocalVariableTests.cs` (both new tests; the typed property
  is visible to engine-level tests only, because the tool returns `AppliedChangeSummary` with no variable-name field)
- Depends on: none; sequential before Step 15 (same service file)
- Effect: behaviour-changing. A snippet that is only part of an expression is `ToolInvalidArgumentException` listing
  the whole expressions at that position (before: the nearest enclosing expression was extracted silently). The summary
  names the variable actually created.
- Change: remove the `?? ...AncestorsAndSelf().OfType<ExpressionSyntax>().FirstOrDefault()` fallback; when
  `exactMatch` is null throw, listing the expressions that start at the match or enclose the token. Add
  `DocumentEditResult.ExtractedVariableName` (precedent `BackingFieldRemoved`; `DocumentEditResult` lives in `Common`
  beside its siblings), set after `GetUniqueVariableName`; the service reads it instead of echoing `variableName`.
- Tests (`TEB/ExtractLocalVariableTests`): `ExtractLocalVariable_PartialExpressionText_IsRefusedAndWritesNothing`;
  `ExtractLocalVariable_NameCollision_ReportsTheActualVariableName` (asserts `DocumentEditResult.ExtractedVariableName`).
  The 14 existing tests pass whole expressions and stay (the implementer reads the 14th, `:432`, to confirm);
  `UniqueNameGeneration_AvoidingConflicts` pins `var result2` in `UpdatedText` and stays.
- Done when: `Build` 0 errors; `ExtractLocalVariableTests`, `ExtractLocalVariableSnippetMissTests`,
  `UsingDocsTypedMemberTests`, `BasicRefactoringTests` pass.
- Defaults: IntroduceVariable, IntroduceField and IntroduceParameter keep their fallback (`// TODO:` plus INBOX in Step
  18). Unspecified behaviour is a RESCOPE.
- Effort: S
- Done: aa1373e3. As built: the `// TODO:` markers for IntroduceVariable/Field/Parameter sit in `AdvancedStructuralEngine.cs`; the
  error text names `exactExpressionText` as plain text, not through `ToolCallHint.Call`.

### Step 10 - Q18: MoveMember to a base type uses the resolved declaration
- Files: `EB/MemberMoveEngine.cs`, `TTB/MoveMemberSuccessTests.cs`
- Depends on: none (pairs with Step 12)
- Effect: behaviour-changing. When the base file holds another same-named type (or the base is generic or partial), the
  member goes into the real base, not the first same-named declaration.
- Change: `MoveMembersToBaseTypeAsync` (`:~916`, private static, one caller `:390`): replace
  `FindClassOrRecords(baseRoot, baseType.Name).FirstOrDefault()` (`:941`) with the declaration from
  `baseType.OriginalDefinition.DeclaringSyntaxReferences` (for a partial base, the reference whose
  `SyntaxTree.FilePath` equals `baseFile`; none found keeps the existing `MemberRefactoringNotFound.Class` error at
  `:943`). Write that selection as a `foreach` or `Where(...).ToList()` with an explicit comparison, not a
  `First`/`FirstOrDefault` lambda comparing `.FilePath` to a non-literal: `FirstMatchRatchetTests`
  (`Tests.Engines.Basic/FirstMatchRatchetTests.cs`, `FindNameKeyedPicks` and `IsNameKeyedPair`, `:82-144`) flags that
  shape and `NameKeyedPicks_AreOnlyInTheBaseline` would fail. `targetIsBaseType` (`:317`): when `targetFilePath` is
  given it must match the base's file, else the target is the same-named class in that file.
- Tests (`TTB/MoveMemberSuccessTests`): `MoveMember_ToBaseClass_FileHoldsSameNamedTypeInAnotherNamespace_InsertsIntoTheRealBase`,
  `MoveMember_ToBaseClass_GenericAndNonGenericBase_InsertsIntoTheRightOne`,
  `MoveMember_TargetFilePathNamesOtherSameNamedClass_MovesIntoThatClass`. Stays: `MoveMember_ToBaseClass_PullsMemberUpIntoBaseClass`.
- Done when: `Build` 0 errors; `MoveMemberSuccessTests`, `MoveMemberCarriesUsingsTests`, `MoveMemberTargetFilePathTests`
  (`Tests.Tools.Basic`, exercises `targetFilePath`), `MoveMemberOverloadFallbackTests` (`Tests.Battery.Basic`),
  `MoveMemberRefusalTests` and `FirstMatchRatchetTests` pass.
- Defaults: whether `OriginalDefinition` is needed for a constructed generic base was not tested; if a generic-base
  test fails with the plain `DeclaringSyntaxReferences`, use `OriginalDefinition`. Other first-match lookups on the
  MoveMember path (`:923`, `:609`, `:695`, `:769`) get `// TODO:` markers only.
- Effort: S
- Done: 7312aad5, fixes f41190a3, a67cff59. As built: `MoveMemberCallBindingCheck` found its target by simple name and refused
  same-named or generic bases, so it gained an optional documentation-comment-id pin (from the base type on the base route,
  from the resolved target when `targetFilePath` is given); `PreviewInstanceMoveCallSitesAsync` now honours `targetFilePath`
  for every instance move that passes it.

### Step 11 - Q3: Inline takes selectors
- Files: `TA/AdvancedRefactoringTools.cs` (`Inline` tool, `:647-776`), `EA/AdvancedStructuralEngine.cs`
  (`InlineMethodAsync` `:2119`, `InlineFieldAsync` `:527`), `EB/SemanticRefactoringEngine.cs` (`InlineVariableAsync`
  `:32`), `Common/ToolParams.cs` (new `ContainerName` constant), `Tools.Basic/RefactoringStructuralTools.cs` (the `Member`
  `containerName` attribute at `:38` switches to the constant, same text), tests `TEA/BugFixTests.cs` (:3818, :3838),
  `AmbiguousNameTargetToolTests.cs`, a new `TTA/InlineSelectorTests.cs`
- Depends on: Steps 7 and 3 (same engine file)
- Effect: behaviour-changing. `Inline` gains optional `containerName`, `contextSnippet`, `lineBefore`, `lineAfter`
  (shared `ToolParams` text; `ToolParams` has `ContextSnippet` :51, `LineBefore` :56, `LineAfter` :59 but no container
  constant today, so this step adds `ToolParams.ContainerName` carrying the `Member` text unchanged, which keeps the
  claude-lean schema and goldens for `Member` identical); a name declared several times is `ToolAmbiguousMatchException` with typed candidates and
  a hint naming real parameters (before: `TargetIneligible` for methods, an unusable hint for fields); `kind: variable`
  on a field hit is `TargetIneligible` (before: unchanged text applied with no error).
- Change: resolve method and field candidates with `SyntaxTargetResolver.ResolveCandidates`,
  `FilterByContainingTypeStrict`, then `ResolveBySnippetOrThrow(..., filePath:)`. `InlineMethodAsync` replaces its
  hand-rolled count check. For `variable`, the candidates are the local declarators of the file; `containerName` names
  the type (as `Member`), a snippet selects a local between methods (`ContainerMatches` does not match an enclosing
  method name for a local; do not extend it). Copy the attribute pattern of `InvertAssignmentsTool`
  (`[Consumes(DataTag.ContextSnippet)]`, `[ExternalInputRequired(DataTag.LineBefore)]`). `parameter` stays
  NotImplemented. Tests build the tool class in process (`AdvancedRefactoringTools`), so no toolset enabling is needed.
- Tests: flip `BugFixTests.BUG_InlineMethod_OverloadedName_IsRefused` (:3818) and `..._SameNameInTwoTypes_IsRefused`
  (:3838) from `ToolTargetIneligibleException` to Ambiguous with candidates; `AmbiguousNameTargetToolTests.InlineSymbol_MethodNameDeclaredTwice`
  (:21; tolerant of either code today) is tightened to assert Ambiguous; `InlineSymbol_FieldNameDeclaredTwice_...` (:36)
  already asserts Ambiguous and stays; new `InlineSelectorTests`: `Inline_MethodOverloads_SnippetSelectsOne`,
  `Inline_FieldDeclaredInTwoTypes_ContainerSelectsOne`, `Inline_VariableTwoMethods_SnippetSelectsOne`,
  `Inline_VariableOnFieldHit_IsTargetIneligibleAndWritesNothing`. About 15 `InlineVariableTests` and 30 `BugFixTests`
  call the engines with the old signatures and stay green (new parameters are optional). Tests flipped or tightened
  in this step: 3.
- Done when: `Build` 0 errors; the named tests, `AmbiguousNameTargetStep9AdvancedTests` and `AmbiguousNameTargetStep9Tests` pass.
- Defaults: if a local declarator cannot be turned into a `SyntaxNodeCandidate` without extending the closed
  `CandidateKind` enum, build the Ambiguous candidates by hand from the declarators and report it (RESCOPE if more
  is needed). `Inline` is not in claude-lean, so the startup schema budget is unaffected (estimated +500 characters in
  the on-demand schema).
- Effort: M
- Done: 618ade62, fix ce0520bd (two Step9 tests pinned message text, now assert `ErrorCode` and candidate count; layering ratchet list
  `docs/known-services-namespace-users.txt` gained `InvocationReplacer`). As built: the variable candidate node is the whole
  `LocalDeclarationStatement` (a full-line snippet selects it); candidates are retagged `Kind` "local" instead of extending
  `CandidateKind`; with several same-named fields `InlineFieldAsync` rewrites usages only inside the selected field's type.

### Step 12 - Q15: construction and invocation replacers refuse several declarations
- Files: `EB/ConstructionReplacer.cs` (every `GetFirstSymbolForDeclarationId` lookup: `:94,148,154,506`),
  `EB/InvocationReplacer.cs` (`:127,133,449,450`), a new `TEB/ReplacerDuplicateIdTests.cs`; the existing
  `TTB/SemanticFindReplaceConstructionTests.cs` is run, not edited
- Depends on: Step 2 (pairs with Step 10)
- Effect: behaviour-changing. When the symbol id has two distinct source declarations and `projectFilter` does not
  select one, the plan is `ToolAmbiguousMatchException` listing the project names; with a filter, only the selected
  declaration's sites are rewritten (before: the first project's symbol was used and every project's same-id sites
  were rewritten).
- Change: `ConstructionReplacer.ResolveAsync` (`:506`) and the `PlanAsync` resolutions call
  `DocCommentIdResolver.ResolveAsync(...).RequireSingle("projectFilter", ...)`; the per-project visibility checks
  (`ConstructionReplacer.cs:148`, `InvocationReplacer.cs:127`) become `project.Name` in `chosen.SeenFromProjects`.
  The secondary ids (`factoryId`, the replacement target id) go through the same resolver with the same filter, so a
  duplicated factory id is Ambiguous too; the lookups at `ConstructionReplacer.cs:94,154` and
  `InvocationReplacer.cs:133,449,450` are the secondary ones.
- Tests (`TEB/ReplacerDuplicateIdTests`, fixture with two projects declaring one FQN):
  `ReplaceConstruction_DuplicateId_NoFilter_IsAmbiguousWithProjectNames`,
  `ReplaceConstruction_DuplicateId_FilterSelectsDeclaration_RewritesOnlyThatProject`,
  `ReplaceInvocation_DuplicateId_NoFilter_IsAmbiguous`. Existing
  `SemanticFindReplaceConstructionTests.ReplaceConstruction_ProjectFilter_OnlyRewritesNamedProject` (:461) and
  `ReplaceConstruction_ConstructorSymbol_OnlyRewritesThatOverload` (:445) must stay green.
- Done when: `Build` 0 errors; the named tests, `SemanticFindReplaceConstructionTests`, `SemanticReplaceEngineTests`
  (RecordInReferencedProject :1447, RecordSeenThroughRetargetingAssembly :1517) pass.
- Defaults: `projectFilter` names are matched case-insensitively as today. If the retargeting-assembly test fails
  because `DeclaringSyntaxReferences` differs, key those symbols by assembly identity (RESCOPE if not enough).
- Effort: M
- Done: 581e685b. As built: when `projectFilter` selects no declaration of an id, resolution falls back to the whole solution (so a
  factory outside the filtered projects still resolves); an unknown filter name returns InvalidArgument before NotFound.

### Step 13 - Q15: null-forgiving removal and invertBoolean refuse several declarations
- Files: `EB/NullForgivingRemover.cs` (`:40,116`), `EB/SemanticReplaceEngine.cs` (`ResolveBoolMemberAsync` `:27,37-57`,
  `InvertBooleanAndRenameAsync` `:1493`; delete the TODO at `:48`), `SB/Refactoring/SemanticFindReplaceService.cs`
  (`:124`), `Tools.Basic/SemanticFindReplaceTools.cs` (the `projectFilter` text `:51` and the `operation` text next to
  `:45`, both of which say invertBoolean takes no project filter), tests `NullForgivingRemoverTests.cs`,
  `SemanticReplaceEngineTests.cs`, `TEB/ReplacerDuplicateIdTests.cs`
- Depends on: Steps 2 and 12
- Effect: behaviour-changing. As Step 12 for `removeNullForgiving`; `invertBoolean` now accepts `projectFilter` and
  returns Ambiguous when the member id has several declarations and no filter selects one (before: the first project's
  member was renamed and inverted).
- Change: `NullForgivingRemover.PlanAsync` uses `DocCommentIdResolver`; `ResolveBoolMemberAsync` and
  `InvertBooleanAndRenameAsync` gain an optional `IReadOnlyCollection<string>? projectFilter = null` before the
  cancellation token (callers: `SemanticFindReplaceService.cs:124` and the tests in `SemanticReplaceEngineTests.cs`:
  5 `ResolveBoolMemberAsync` calls at :1058-1138, 6 more at :49-136 and 13 `InvertBooleanAndRenameAsync` calls at
  :830-1576, all of which keep compiling through the optional parameter; the existing tuple return of
  `ResolveBoolMemberAsync` stays and is not a new boundary type). Three internal calls pass the token positionally
  and need the argument order fixed: `SemanticReplaceEngine.cs:28` (`ResolveBoolMemberAsync(docCommentId, null, ct)`),
  `SemanticReplaceEngine.cs:1496` and `SemanticFindReplaceService.cs:124`. The
  `invertBoolean` call moves inside the service's try/catch so the exception becomes a tool error. The tool text: drop
  "not for invertBoolean" from `projectFilter`.
- Tests: `NullForgivingRemover_DuplicateId_NoFilter_IsAmbiguous`, `NullForgivingRemover_DuplicateId_FilterSelectsDeclaration_OnlyThatProjectChanges`,
  `InvertBoolean_DuplicateId_NoFilter_IsAmbiguous`, `InvertBoolean_DuplicateId_WithProjectFilter_RenamesOnlyThatSymbol`.
  Stays: `Plan_SameNameOnDifferentType_IsLeftUntouched` (`NullForgivingRemoverTests.cs:275`), the Lib+App tests (:131-137).
- Done when: `Build` 0 errors; the named tests pass; `ClaudeLeanSchemaBudgetTests` passes (the `SemanticFindReplace`
  `projectFilter` text grows by an estimated 60-110 characters against 714 headroom).
- Defaults: if the budget test fails, trim the wording of the new clause first; only then raise the total limit to
  measured + 100 and note it in the run tracker. Unspecified behaviour is a RESCOPE.
- Effort: M
- Done: caf13d91. As built: `ResolveBoolMemberAsync` also returns InvalidArgument for an unknown project name; the `SemanticFindReplace`
  text grew about 57 characters (budget unchanged); the first-match `ResolveSymbolAsync` and private `ResolveAsync` in
  `ConstructionReplacer` are deleted.

### Step 14 - D13 sweep: RefactoringStructuralService resolves the real file
- Files: `SB/Refactoring/RefactoringStructuralService.cs`, `TTB/MemberBareNameTests.cs` (new)
- Depends on: Step 1
- Effect: behaviour-changing. A write through a bare file name edits the real file and returns a `FileResolved`
  finding (before: a new file at the solution root, the real one untouched).
- Change: at each entry `FilePathWrapper filePathResolved = _workspaceManager.ResolveFromWire(filePath);` (Member
  `:636`, TypedMember `:1097`, ModifyEnum `:1156`, ModifyAttribute `:1263`, ModifyModifier `:1368`, ModifyBaseType
  `:1479`, SyncTypeAndFilename `:1534`, and the batch tools `:259`, `:290`, `:422`, `:560`) write
  `var writeTarget = await WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
  FilePathWrapper filePathResolved = writeTarget.Path;` so everything below keeps its variable, and at each success
  return that builds `AppliedChangeSummary.From(...)` wrap it with `writeTarget.WithFinding(...)`. The batch tools
  resolve per item before the `GroupBy`. Route: one `ReplaceSnippet` `batchEdits` call per file, at most 20 edits each,
  `matchLine` per item (probe above).
- Tests (`TTB/MemberBareNameTests`, fixture `InMemoryWorkspace.Create(("Sub/Target.cs", src))`, `Manager.SolutionPath =
  workspace.PathOf("Test.sln")`, `TestTools.RefactoringStructuralTools(workspace.Manager)`; no diff requested):
  `MemberReplace_BareFileName_EditsTheRealFileAndReportsFileResolved` (asserts `IsError` false, `ReadText("Sub/Target.cs")`
  changed, `GetDocumentIdsWithFilePath(<root>/Target.cs)` empty, `AffectedFiles` holds the `Sub` path, `OtherData` has an
  item with `Source == OtherDataItem.Sources.FileResolved`), `MemberReplace_FullPath_HasNoFileResolvedFinding`,
  `ModifyAttributeBatch_BareFileNames_EditTheRealFiles`.
- Done when: `Build` 0 errors; the named tests, `MemberTargetToolTests`, `DeclarationModifierTests`,
  `MemberAddReplaceViewTests`, `FileBareNameAutoResolveTests` pass.
- Defaults: a method with several success returns merges the finding at each; a missed return is caught by the tests
  above. Unspecified behaviour is a RESCOPE.
- Effort: M
- Done: 9fbca839, fix 8ece04d7 (the merge helper moved from `Engines.Core` into `RefactoringStructuralService` because the
  `SentinelCallToolResultReferences` ratchet counted the envelope reference; 3 shrunk baseline lines lowered). As built: the finding
  is merged at the `Member` dispatch rather than at each `AppliedChangeSummary.From`; a batch with several bare names merges one
  finding per distinct file; test names carry an `Async` suffix. Known gaps (INBOX 2d4b8515): view returns carry no `FileResolved`
  finding; `MoveMember` with the same bare name as source and target adds the finding twice.

### Step 15 - D13 sweep: the other refactoring services
- Files: `SB/Refactoring/RefactoringExtractionDocsService.cs` (`:80` UsingDirective, `:175`, `:245`, `:285`),
  `SB/Refactoring/RefactoringSignatureService.cs` (`:343`, `:432`, `:495`), `SB/Refactoring/CoreRefactoringService.cs`
  (`:538`, `:749`, `:797`, and the `ChangeSignature` entry `:277`, `MoveMember` entries `:619`, `:631`),
  `SB/.../WorkspaceProjectManagementService.cs` (`:1020`, DeleteUnusedSymbol), `TTB/ServiceBareNameTests.cs` (new)
- Depends on: Steps 1, 9 and 14 (Step 9 edits the same service file; Step 14 settles the merge shape)
- Effect: behaviour-changing, as Step 14, for UsingDirective, SummaryComment, ExtractLocalVariable, ExtractMethod,
  MethodSignature, ChangeAccessibility, ConstructorParameter, DeleteUnusedSymbol and the `CoreRefactoringService` tools.
- Change: first trace whether the claude-lean entries `ChangeSignature` (`CoreRefactoringService.cs:277`), `MoveMember`
  (`:619,631`) and `RenameSymbol` key a change set by the wire wrapper (`ChangeSignature` and `MoveMember` pass the
  wrapper to an engine and were not traced). Apply the Step 14 pattern to every entry that does; list the ones that do
  not in the report. Same route.
- Tests (`TTB/ServiceBareNameTests`): `UsingDirective_BareFileName_EditsTheRealFile`,
  `DeleteUnusedSymbol_BareFileName_DeletesInTheRealFile`, `ChangeSignature_BareFileName_...` and `MoveMember_BareFileName_...`
  only for the entries the trace finds wire-keyed.
- Done when: `Build` 0 errors; the named tests and the existing tests of each service pass.
- Defaults: an entry that already resolves the real path is left alone. `GenerationTools`, `CommentingTools`,
  `MsToolAugmentEngine.cs:630,787`, `AsyncifyTools` and `LogicOptimizationEngine` are not swept (Q1, D32); Step 18
  marks them.
- Effort: M
- Done: 49cee039. Trace result: wire-keyed and swept: `ChangeSignature`, `MoveMember` and the 8 listed service entries; not wire-keyed
  (left alone): `RenameSymbol` (no file path), `ChangeNamespace`, `ExtractClassWithForwarders`, `RetargetForwarderCallers` (all keyed by
  document path). `ServiceBareNameTests` has 5 tests.

### Step 16 - D13 sweep: AdvancedRefactoringTools and WriteFile
- Files: `TA/AdvancedRefactoringTools.cs` (13 entries `:85,130,131,166,252,306,412,417,545,654,790,1092,1100`; a
  `targetFilePath`/`targetFolder` entry such as `:131` and `:1100` that names a path which may not exist yet stays
  unchanged when the resolver finds no document), `SB/FileEdits/WholeFileWriteService.cs` (`WriteFile(ReplaceFile)`
  `:48-82`), `TTA/AdvancedToolsBareNameTests.cs` (new), `TTB/WriteFileBareNameTests.cs` (new)
- Depends on: Steps 1, 7 and 11 (Step 11 and Step 7 edit `AdvancedRefactoringTools`)
- Effect: behaviour-changing. As Step 14 for the on-demand advanced tools, and `WriteFile(ReplaceFile)` with a bare name
  of an existing file replaces that file instead of creating `<root>\Name.cs`.
- Change: same entry pattern; `WriteFile(ReplaceFile)` resolves only when the mode is ReplaceFile (`Create` keeps its
  path-only behaviour and still refuses an existing file). `Tools.Advanced` reaches `WriteTargetResolver` through its
  existing reference to `Engines.Advanced` (add a `using RoslynSentinel.Engines.Core.Resolution;`, no csproj edit).
  `WriteFile` checks `File.Exists` on disk (`:~50`) and `InMemoryWorkspace` paths are virtual, so the `WriteFile` test
  uses a real temp directory under the scratch root for the file that must exist, and a test double only for the
  workspace manager; the step states the fixture it chose in its report.
- Tests: `WriteFile_ReplaceFile_BareNameOfExistingFile_ReplacesTheRealFile` and
  `WriteFile_Create_BareName_StillCreatesAtRoot` (`TTB/WriteFileBareNameTests`, real temp directory because of
  `File.Exists`; justified out-of-process I/O: it proves the on-disk existence check, which an in-memory fixture cannot),
  `InvertAssignments_BareFileName_EditsTheRealFile` (`TTA/AdvancedToolsBareNameTests`, `InMemoryWorkspace`).
- Done when: `Build` 0 errors; the named tests and `WriteFile*` tests pass.
- Defaults: unspecified behaviour is a RESCOPE.
- Effort: S
- Done: 60da5d01. As built: 12 advanced entries plus `WriteFile(ReplaceFile)` resolve; `Create`, the `InlineClass` target and `MoveType`
  `targetFolder` stay path-only; the `WriteFile` test uses a real temp directory under the scratch root with `FakeWorkspaceManager`.
  The `SyncInterface` verify return does not merge the finding.

### Step 17 - Guard: a refactoring write may not create a file named like an existing one (cut-able)
- Files: `Common/ValidateAndApplyService.cs` (`ValidateAndApplyAsync` `:22`; the existing write chokepoint, so the
  guard has to sit here, a justified placement in `Common` for checklist 4: it is a few lines in an existing method,
  no new type), the creator callers: `WholeFileWriteService.cs:881` (MoveFile), `MoveFileCopyAndObsolete :73`,
  `CoreRefactoringService.cs:58,564`, `AdvancedRefactoringTools.cs:77`, `GenerationTools.cs:70`;
  `TTB/ValidateAndApplyGuardTests.cs` (new)
- Depends on: Steps 14, 15, 16
- Effect: behaviour-changing. A change set that creates a file (null pre-image) whose bare name equals a loaded
  document's name is refused (`ToolNotFoundException` naming the real path) unless the caller passes
  `createsFiles: true`. Covers only callers of `ValidateAndApplyService`; `WriteFile`, `CreateFile`, `ApplyDiff` and
  `ReplaceSnippet` bypass it. If the owner drops this step, Steps 14-16 stand alone.
- Change: add `bool createsFiles = false` to `ValidateAndApplyAsync`; after `ReadBeforeTextsAsync` check
  `beforeTexts[key] == null` entries against `solution` documents by name (ignoring deletes and renames); the creators
  (MoveFile, MoveFileCopyAndObsolete, ChangeNamespace and ExtractClassWithForwarders in `CoreRefactoringService`,
  MoveType/ExtractMembers/IntroduceParameterObject in `AdvancedRefactoringTools`, `GenerationTools`) pass `true`. Only
  the wrappers `CoreRefactoringService.cs:58` and `AdvancedRefactoringTools.cs:77` need a pass-through parameter; the
  other callers listed under Defaults keep the default and stay unchanged (about 10 edits in total). The fake needs no
  change (the guard is real code over the fake manager).
- Tests (`TTB/ValidateAndApplyGuardTests`): `NewFileWithNameOfExistingDocument_IsRefused`, `NewFileWithUniqueName_IsAllowed`,
  `CreatesFilesTrue_AllowsSameName`, `MoveFile_ToSameBareNameElsewhere_StillWorks`.
- Done when: `Build` 0 errors; the named tests, `RoslynSentinel.Tests/ValidateAndApplyServiceTests.cs` (3 tests) and
  the tests that call `ValidateAndApplyAsync` (about 14 call sites in 10 files) pass.
- Defaults: the creator classification of the 14 production callers was by tool role, not traced line by line; trace
  each one and list the callers in the report. The callers that do not create files and take the default
  (`QualifyCrefsService.cs:180`, `SemanticFindReplaceService.cs:213`, `NamedArgumentsService.cs:124`,
  `TestCategoryApplyEngine.cs:158`, `CodeTransformTools.cs:558`, `RefactoringExtractionDocsService.cs:63`,
  `RefactoringSignatureService.cs:72`, `RefactoringStructuralService.cs:88`) stay unchanged. Risk: a legitimate same-name file in another project (for example `Program.cs`) is
  refused; the error names `createsFiles`-capable tools as options. Unspecified behaviour is a RESCOPE.
- Effort: M
- Done: 902c6577, fix 0c9239dc (`docs/known-services-namespace-users.txt` gained `ValidateAndApplyService`, for the `ToolCallHint` using). As
  built: 13 production call sites traced (plus 3 private wrappers). Creators pass `createsFiles: true`: `MoveFile` (both paths),
  `MoveMember`, `MoveAllTypesToFiles`, `ExtractClassWithForwarders`, `MoveType` (own file), `ExtractMembers`, `ConvertAnonymousToNamed`,
  `GenerateMapping` (`GenerationTools` hardcodes `true` in its wrapper). `ChangeNamespace` and `IntroduceParameterObject` stay
  non-creators (they only rewrite existing documents; the plan listed them as creators). A change set with any removePaths or
  deletePaths skips the guard entirely (the narrower rule would have refused a rename onto a name another project already uses).
  The refusal hint names `CreateFile`, not `createsFiles` (not a tool parameter). About 14 edits, not 10.

### Step 18 - Markers, goldens, ratchets, close (dispatcher)
- Files: code files named below (markers only), `docs/current/INBOX.md`, `docs/current/TODO.md`, goldens, parent plan
- Depends on: Steps 1-17
- Effect: text-neutral.
- Change:
  - `// TODO: <issue>` at each deferred site, plus one INBOX line each (format in the INBOX header):
    `MsToolAugmentEngine.cs:1874,1183,1131` (re-finds; INBOX line 27 exists for `:1874`),
    `AdvancedStructuralEngine.cs:75,666,760,826,2442`, `CodeGenerationEngine.cs:1031`, `CommentingEngine.cs:721,754`,
    `DeclarationModifierEngine.cs:531,828`, `NamedArgumentsEngine.cs:218`, `EditImpactAnalyzer.cs:291`,
    `MemberMoveEngine.cs:923,609,695,769`, `SignatureEditEngine.cs:446` (view), `GenerationTools.cs:118,227,276`,
    `CommentingTools.cs:80`, `NamedArgumentsService.cs:65`, `QualifyCrefsService.cs:60`,
    `MsToolAugmentEngine.cs:630,787` (path-keyed, bypass the chokepoint at :787),
    `SignatureEditEngine.RemoveConstructorParameterAsync` (first constructor),
    `InlineParameterAsync` (NotImplemented), `DocumentLookup.cs:238` (replace the stale TODO with a pointer to
    `WriteTargetResolver`). The TODO at `SemanticReplaceEngine.cs:48` is deleted by Step 13.
  - `FirstMatchRatchetTests` (`Tests.Engines.Basic`, baseline dictionary at `:148-185`): none of this plan's changed
    members has an entry and Step 10's selection avoids the flagged shape, so nothing changes there unless the test
    reports a new pick; `docs/known-long-message-pins.txt`: refresh for the flipped tests.
  - Regenerate tool-surface goldens once (Harness and ModelEval) and `docs/generated` freshness
    (`.\scripts\Test-ClaudeLeanSurface.ps1 -Regenerate`); commit with `Plan:` trailers.
  - Search the plan's files for `NotImplementedException` stubs: none may remain (Steps 1-2 land complete code).
  - Parent plan: Progress row 2 `done`; add D19 move (Q2) and the D36 reopening to its Decision log; row 3 content gains
    `TraceVariableLifetime` (D19) and the D25/D35 items already listed; close this plan to `plans/closed/`.
  - Run the full suite once; compare with the baseline (0 failed).
- Done when: full suite 0 failed; `Build` 0 errors; the plan reads IMPLEMENTED.
- Defaults: a deferred site already carrying a TODO keeps one marker. Unspecified behaviour is a RESCOPE.
- Effort: S
- Done: 4077bde2 (markers: 17 added, the rest already marked by Steps 6, 9 and 10; 19 INBOX lines), 46d23c89 (goldens for the six changed
  descriptions: ConstructorParameter, SyncTypeAndFilename, ExtractLocalVariable, IntroduceParameterObject, Inline, SemanticFindReplace; `Member`
  unchanged; Harness and ModelEval green), c8d5954a (long-message pin baseline lowered). `docs/generated` needed no change. The parent plan's
  Progress row 2 and Decision log (D19 moved to plan 3, D36 reopened) are updated.

## Test table

| Test (class.method) | Behaviour | Fixture | Asserts | Pass criterion |
| --- | --- | --- | --- | --- |
| `WriteTargetResolverTests` (5) | bare name resolves to real path, others unchanged | `FakeWorkspaceManager` + `TestSolutionBuilder` (TR) | `Path`, `Finding` fields | all 5 pass |
| `DocCommentIdResolverTests` (6) | duplicate id Ambiguous, linked merge, filter | `TestSolutionBuilder` two projects (TR) | `Declarations.Count`, `ProjectNames`, `ErrorCode` | all 6 pass |
| `MemberTargetToolTests.Replace_SingleCandidate_*` (2, D11) | strict snippet | `InMemoryWorkspace` (TTB) | `ErrorCode`, `StructuredDetail`, unchanged file | NotFound / Ambiguous, no write |
| `MissingParameterListResolverTests.FindAsync_GenericMethodWrongArity_ReturnsNothing` (D12) | arity | in-process Roslyn | `unique` null | pass |
| `DiscoveryEngineTests.PreviewRenameImpact_MethodIdWithoutParameterList_ReportsNote` (D12) | preview note | TEA | an `otherData` item of the note's source | pass |
| `ConstructorSelectionTests` (5, D16) | constructor choice | `InMemoryWorkspace` (TTB) | exception type, candidates, file text | pass |
| `IntroduceParameterObject_*NotFound` (3, D18) | unmatched snippet/name | TEA | exception type, unchanged text | pass |
| `SyncTypeAndFilename_TwoTopLevelTypes_*` (2, D20) | Ambiguous / named | TTB | `ErrorCode`, candidates | pass |
| `ExtractLocalVariable_PartialExpressionText_IsRefusedAndWritesNothing`, `..._NameCollision_ReportsTheActualVariableName` (D21) | refusal, typed name | engine-level (TEB) | exception type, `ExtractedVariableName` | pass |
| `MoveMember_ToBaseClass_*` (3, Q18) | real base | TTB | file text of the real base | pass |
| `InlineSelectorTests` (4, Q3) | selectors | TTA | exception type, candidates, text | pass |
| `ReplacerDuplicateIdTests` (7, Q15) | duplicate id | two-project fixture (TEB) | `ErrorCode`, `ProjectNames`, changed files | pass |
| `MemberBareNameTests` (3), `ServiceBareNameTests`, `AdvancedToolsBareNameTests` (D13) | real file edited, finding | `InMemoryWorkspace` with `SolutionPath` | file text, no root document, `FileResolved` source | pass |
| `WriteFileBareNameTests` (2, D13) | ReplaceFile resolves, Create does not | real temp directory | file text on disk, no new root file | pass |
| `ValidateAndApplyGuardTests` (4) | guard | TTB | `ErrorCode`, `createsFiles` | pass |

Heavy fixtures: only `WriteFileBareNameTests` (real temp directory under the scratch root, because `WriteFile` checks
`File.Exists`; item 10: it proves the on-disk existence check an in-memory fixture cannot). Flipped or tightened tests,
by step: four for D11 (Step 3), one plus any found for D16 (Step 6), two for D20 (Step 8), three for Inline (Step 11).
Message-text checks: none new (item 11).

## Out of scope

D19 (plan 3), D25/D34, D35, the selectedHash, read sites, the ratchet widening (plan 3); D32 groups; every site marked
in Step 18; `ReplaceSnippet`/`ReplaceRange`/`ApplyDiff` (already canonical); an ambient success-side finding channel.

## Risks and open decisions

- No owner decision is open: the 12 overnight choices were confirmed 2026-12-09. Most consequential, for the record: Q6 (the
  guard Step 17 is optional and bypassable), Q20 (D11 leaves `ConvertExpressionBody` loose, D32), Q22 (D20 strict even for a
  file whose name already matches one type), Q3 (a selector on a barely used tool).
- Step 14-16 edit counts (about 70 across entries and returns) are estimates; each method's success returns must all
  merge the finding.
- Step 1 hypotheses: `InMemoryWorkspace` handling of a `Sub/` path through `ResolveFromWire`
  (`FakeWorkspaceManager.cs:458`) and `SolutionPath` being needed for the bug to reproduce in tests.
- Step 2: `DeclaringSyntaxReferences` on retargeting symbols may not match declaring file paths.
- Step 11: whether a local declarator fits `SyntaxNodeCandidate`/`CandidateKind`.
- Schema budget: claude-lean total 50286 of 51000 (headroom 714, `.roslynsentinel/schema-sizes` report 2026-12-09 00:44);
  only the `SemanticFindReplace` `projectFilter` text counts (+60-110 estimated). On-demand tools carry the rest.
- Peer `roslynsentinel-c8` (Build/RunTest facts extraction plan) was committing at `3275c280` during the design; its
  steps edit `Services.Basic` BuildTest files, not the files here, but re-check `Git(status)` before Step 1.
- Not committed: this plan and its notes are untracked until the owner approves; `TODO.md`, the source doc and the
  parent plan's Progress row were not changed (owner approval first).
- Not done: eval work (none planned, D27); the parent plan's Decision log edits (D19 move, D36 reopening) happen in Step 18.
