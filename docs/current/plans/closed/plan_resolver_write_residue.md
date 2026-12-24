# Plan: Basic writing tools stop picking the first of several matches (resolver plan 5)

**Status:** IMPLEMENTED 2026-12-11. All 25 steps done: 04555a45, e2ac61b9, 9eeb8ca9, 3a30c7ef, f4a569d2, 2153a047, a8ce6735, f47b6fed, 9efd2061, 789e68a2, 21e31201, 45ee33d3, a266442c, a6dee313, a702873d, 68f7756f, 63aa7ab3, 85ce6635, 9b9b8825, f72f6869, 123f7893, 1a17d256, 8798a734, 23abe969; Step 24 docs 532646ed; Step 25 verification below. Closing commit carries `Closes: plan_resolver_write_residue`. Was: 25 steps in 14 waves fix the real wrong-target writes among the Basic picks, migrate 35 ad-hoc picks onto shared helpers and classify the rest of the Basic table; readiness review clean after three rounds.

**Part of:** [plan_shared_symbol_resolver_refuses_wrong_targets](../plan_shared_symbol_resolver_refuses_wrong_targets.md), row 5 of its Progress table.

## Problem

Parent success criterion D6 (2), "every write-capable site is on the shared resolver or an approved exception", does not hold:
[finding_write_capable_symbol_picks_remaining](../../findings/closed/finding_write_capable_symbol_picks_remaining.md) lists 123 baselined
picks in 89 members reachable from a Basic writing tool. The write defects known before this design are listed in
"Plan 5 inputs" of [plan_resolver_reads_and_ratchet](./plan_resolver_reads_and_ratchet.md).

Success: every real wrong-target write among those picks either resolves exactly or refuses (parent D2), correctly targeted
calls behave as before with no new mandatory parameter (parent D6 (4)), and the rest of the Basic table is classified so that
parent D6 (2) can be marked as holding or its exceptions recorded.

Non-goals: parent D3 and D32; Advanced and Experimental write picks (plan 4 Q9), subject to Q2 below.

### Grounding (2026-12-11, `00c09160`, from source; nothing run or reproduced)

Classification of the 89 members: 10 real defects (A), 6 wrong refusal or message (B), 67 guarded or harmless (C), 4 out of
scope by D3 (D), 2 unclear (E). Three more A sites are outside the 89: `ApplyAttributeBatchAsync`, `ExtractConstantSafeAsync`,
`NamedArgumentsEngine.ResolveTargetAsync`.

A sites (Engines.Basic unless noted; "new" = not in "Plan 5 inputs"):

| Site | Trigger and effect |
| --- | --- |
| `StructuralRefinementEngine.SafeDeleteSymbolAsync:449,:144` (new) | partial type with two parts in one file: the first part is deleted, not the selected one |
| `SignatureEditEngine.RemoveConstructorParameterAsync:365,:408` (new) | expression-bodied constructor dropped before the count, wrong one edited; `int a, b;` field removed whole |
| `ChangeSignaturePrimaryConstructor.FindTypeWithPrimaryConstructor` | ignores `containerName` and `contextSnippet`, edits another type |
| `MemberMoveEngine.MoveMembersToBaseTypeAsync:931` | ignores `targetFilePath` for a partial base |
| `AttributeTextEditBuilder.ParseAttributeList:39`, `DeclarationModifierEngine.AddAttributeAsync:716` (new) | `[A][B]`: only the first list is written, success reported |
| `DeclarationModifierEngine.ReplaceAttributeAsync:794`, `ApplyAttributeBatchAsync:540` | first duplicate attribute replaced; extra new attributes dropped |
| `MemberEditEngine.ResolveReplaceTargetAsync:475`, `BuildRemovalCandidates:1083` (new) | snippet inside a local function selects the outer method of the same name |
| `SyntaxTargetResolver.ResolveBySnippetWithWarning:776` (new, order unverified) | nested same-named types: the outer one wins |
| `NamedArgumentsEngine.ResolveTargetAsync:219` | doc-comment id in two projects: calls to both are converted |
| `MsToolAugmentEngine.ExtractConstantSafeAsync:1135` | snippet over several literals extracts the first; reached only by Advanced `Introduce` |

B sites: `NameTargetLookup.RequireSingleCore:29` (member in a second partial part reported not found);
`MsToolAugmentEngine.ExtractMethodSafeAsync:1879` (method goes into the first same-named type, compile gate refuses);
`CompilerErrorLookupHelper.DescribeCs0122Async:995` and `DescribeDuplicateDefinitionAsync:1155`, `MoveSetPlanner.KeptNamespace:231`,
`SymbolNavigationEngine.GetFileUsingContextAsync:1059` (hint or fact text only).

E sites: `SyntaxTargetResolver.PreferKind:69`, `BasicRefactoringEngine.ResolveSummaryTargetAsync:1584` (Q11).

Stale claims in "Plan 5 inputs": `ExtractConstant` is not a Basic write site; `NamedArguments` over-converts rather than taking the
first project; the raw `ResolveFromWire` calls in `NamedArgumentsService` and `QualifyCrefsService` cause no wrong write, only a
lost `FileResolved` note; the shared retry renderer cannot express the `existingAttribute`, `scope` or `targetFilePath` retries.

Placement: `SignatureEditEngine` (2511 lines), `MemberMoveEngine` (2309), `MsToolAugmentEngine` (1937) and
`RefactoringStructuralService` (1611) are over 1500 lines. New `CandidateSelection` keys would add to `Common`.

Reuse: `SyntaxTargetResolver.ContainerMatches` and `BuildDeclarationCandidates`, `ResolveBySnippetOrThrow`,
`CandidateSelectionBuilder.Build`, `DocCommentIdResolver.RequireSingle`, `ToolAmbiguousMatchException`.

Overlaps: uncommitted edits by another session in `MsToolAugmentEngine.cs` and `BasicRefactoringEngine.cs` (2026-12-11);
`plan_error_codes_follow_cause` IN PROGRESS touches `MsToolAugmentEngine`; `finding_roslyn_features_engine_audit` and the draft
`plan_roslyn_features_host_adapter` name `ExtractMethodSafe` and `ExtractConstantSafe` as Roslyn replacement candidates.

## Decision

Inherited: parent D1-D38; plan 4 Q9, Q16-Q23, Q26, Q28, Q29.

- Plan 4 Q18: the `MoveMember` dependency precheck (`MemberMoveEngine`) keeps its TODO.
- Plan 4 Q19: `existingAttribute` also accepts argument text, so a retry can pick one of duplicate attributes.
- Plan 4 Q20: an `ExtractConstant` snippet over several literals is Ambiguous, with one checked snippet per literal (see Q2).
- Plan 4 Q21: a `NamedArguments` doc-comment id in two projects with `scope: solution` is Ambiguous, one retry per project.

Owner decisions (2026-12-11):

- **Q1: A.** Fix the 12 Basic write defects (the A table in Grounding, without the Advanced-only `ExtractConstant`, which Q2 covers) and the
  two wrong refusals that make a correct call fail: `RequireSingleCore` for a member in a second partial part, and
  `ExtractMethodSafeAsync` with two same-named types. The four hint-text-only B sites (`DescribeCs0122Async`,
  `DescribeDuplicateDefinitionAsync`, `KeptNamespace`, `GetFileUsingContextAsync`) get a `// TODO:` line and an INBOX line.
- **Q2: A.** Keep the `ExtractConstantSafeAsync` fix although the tool is Advanced (reopens plan 4 Q20, which stays as decided).
  Source read 2026-12-11 (`MsToolAugmentEngine.cs:1099-1215`): the fix is small (S). Collect the literals under the snippet node;
  more than one distinct literal is Ambiguous with one checked snippet per literal; track the containing type with a
  `SyntaxAnnotation` instead of re-finding it by simple name.

- **Q3: A (counts superseded by Q31).** Migrate 25 of the 26 harmless picks in the groups "only one possible element", "extraction path" and "candidates share a
  type or the compile gate catches them": four class lookups to `NameTargetLookup.RequireSingle`, twelve `CandidateSymbols` picks to
  helper H1, about eight `SingleOrDefault` forms through H2 (Q21). `ResolveRoots` (error text only) is an approved exception.
- **Q19: A (counts superseded by Q31: 22 with no lookup plus 14 excluded).** The 26 members with no lookup to migrate (error or hint text only 12, ordering, paging and PATH order 8, approved 2,
  D3 out of scope 4) are approved exceptions to parent D6 (2); the classification goes into the findings doc.
- **Q20: A.** The 67 Advanced-only members stay under plan 4 Q9; the tool-family table (draft grounding, 2026-12-11) is the record.
  No classification pass.

- **Q4: A.** `DeleteUnusedSymbol` and `Member(remove)` on a partial type with several parts and no selector are Ambiguous, one row per
  part with a checked `contextSnippet` retry; a selector deletes that part only (Q24 is the bug fix that makes it work).
- **Q5: A.** `MoveMember` into a partial target without `targetFilePath`: parts in different files or different projects are
  Ambiguous, one row per part with a checked `targetFilePath` retry; parts all in one file proceed. A base-type move honours
  `targetFilePath` (it is passed down). `NameTargetLookup.RequireSingleCore` keeps the list of parts instead of discarding it, which
  also fixes the Q1 wrong refusal for a member in a second part. Caller count of the collapse is measured at design review.

- **Q6: B.** `ModifyAttribute`/`Declaration` add writes every attribute list in `newAttribute`; replace puts all of them in the
  replaced attribute's place (`[Old, Keep]` becomes `[A, B, Keep]`). Fallback if replace proves hard in the step: refuse more than one
  attribute for replace only, and report it as a RESCOPE.
- **Q7: B.** `remove` keeps removing every same-named attribute, single and batch; argument text in `existingAttribute` (plan 4 Q19)
  narrows it to one; replace on duplicates uses the same narrowing and is Ambiguous without it. Owner requirements (2026-12-11): the
  tool description states that all same-named attributes are removed, and the tool output reports it, grouped into "single
  attribute" (one removed) and "multiple same-named attributes" (name, count, each removed attribute), so it is visible and not
  silent. **Amended (owner, 2026-12-11):** the report is `OtherData` text for now, so this plan does not wait for a typed slot; the
  typed field is the TODO.md entry "Typed removed-attribute report for `ModifyAttribute`", and the step leaves a `// TODO:` comment
  at the report site (checklist item 6 exception, approved by this decision). Grounded 2026-12-11 (from source): `ModifyAttribute`
  is `RefactoringStructuralTools.cs:95` -> `RefactoringStructuralService.ModifyAttribute:1228`; remove and replace return
  `AppliedChangeSummary` (`Common/AppliedChangeSummary.cs:19-31`), which has an `OtherData` list (text items) but no typed list, and
  the engines return `DocumentEditResult` with no removed-attribute list (Q33: the report rides in its `Warnings` text for now). The success text is
  built at `RefactoringStructuralService.cs:1333-1334`; the batch route reports applied indexes only (`:513-520`). Description text:
  `ToolParams.AttributeNameClause` and `NewAttributeClause` (`Common/ToolParams.cs:199-205`), pinned by
  `MergedToolDescriptionSyncTests`; `docs/generated/architecture_tools.md:87` shows only the tool summary (`ArchitectureDocFreshnessTests`);
  budget `ClaudeLeanSchemaBudgetTests` measures `claude-lean` only, which lists neither tool (Step 9 has the handling).
- **Q26: A.** An attribute in `newAttribute` that the target already carries (exact duplicate, also a repeat inside `newAttribute`)
  is skipped, with no report: owner, it is harmless and the note would only inflate the output.
- **Q8: A.** `existingAttribute` is parsed once as attribute text: brackets stripped, the `Attribute` suffix accepted either way,
  optional argument text read (also needed by plan 4 Q19).

- **Q9: A, minimal (owner: extremely low priority, "just refuse until it bites").** A `NamedArguments` `targetSymbol` whose ID is
  declared at several distinct source locations (file and span, so multi-targeted or shared source is one declaration and never
  refused) is refused as Ambiguous with a fact naming the declaring projects; no new parameter, no rewriter change, no retry
  rendering. Left for when it bites: converting one declaration's callers across a whole solution (declaring-project parameter).
- **Q11: A.** An explicit `preferredTarget` is a filter, never a fallback: no match of that kind is NotFound naming the other
  candidates; omitted stays D37 (no preference). **Q28: C** (owner): the parameter keeps its name `preferredTarget` in this plan; the
  rename to `kind` over the existing `ListAllKind` enum is a TODO.md entry ("Rename `preferredTarget` to `kind`"). Q29 (`class`
  semantics) is moot.
- **Q10: B.** Retries for the two rare shapes (`MoveMember` `targetFilePath`, `existingAttribute` argument text) carry facts only in
  their rows (file and line, argument text) plus the existing orienting call; no renderer change.
- **Q27: B.** `NamedArgumentsService` and `QualifyCrefsService` resolve the file through `WriteTargetResolver` (D13) and return named
  result types that can carry the `FileResolved` finding (wire change, owner-approved).

Implementer defaults (2026-12-11, owner may reclassify):

- **Q13:** for a primary constructor, `containerName` means what it means for a declared constructor (the type and its
  containers).
- **Q14:** `RemoveConstructorParameterAsync` counts every constructor, then refuses unsupported shapes; it removes and
  reference-checks only the one field declarator.
- **Q15:** local-function precedence applies only without a `contextSnippet`; a snippet picks the smallest containing span.
- **Q16:** `ExtractMethod` tracks the source type with a `SyntaxAnnotation`, without waiting for the Roslyn adapter.
- **Q21:** a small sequence helper H2 throws `ToolAmbiguousMatchException` for several elements, so a duplicate in non-compiling code
  does not leak `InvalidOperationException` from `SingleOrDefault`; it sits beside H1 and is not named `Prefer*`.
- **Q24:** `SafeDeleteSymbolAsync(filePath, symbolName, contextSnippet, ...)` (`StructuralRefinementEngine.cs:178-238`) passes the
  node the snippet selected to the delete step, which today receives only its symbol and re-finds the first declaration of it
  (`:455-456`). A snippet that selects a partial part then deletes that part. Bug fix, no new parameter; verified by reading source
  2026-12-11, one-file case.
- **Q25:** argument text in `existingAttribute` matches the attribute's source text without brackets, whitespace normalised.
- **Q17:** every A fix starts with a test that fails; a case that cannot be reproduced is dropped and reported.

Implementer defaults added at step writing (2026-12-11, from the member inventory; owner may reclassify):

- **Q30:** Q11 (explicit `preferredTarget` is a filter) applies to the write callers only: `BasicRefactoringEngine.ResolveSummaryTargetAsync`
  and `Member` remove (`Member` replace has no `preferredTarget`; only the `class` half is new, the `constructor` half is D38). The read callers (`SyntaxTargetResolver.SelectForRead`, `GetMemberSource`) keep their fallback, and the
  existing test `GetMemberSource_PreferredTargetClass_NoTypeMatch_ReturnsMember` stays as is (reads are plan 4's).
- **Q31:** the migration list is the 35-member list in Steps 16-23 (inventory read from source 2026-12-11: 49 members fit a form,
  14 are excluded by rule after the readiness review). Also excluded: the `MoveMember` dependency precheck members
  `MemberMoveEngine.RequireNoUnmovedDependencies` and `.SymbolsReferencedBy` (plan 4 Q18 keeps their `// TODO:`; an H1 null would turn an
  ambiguous reference into "no dependency", not a refusal) and `MoveMemberCallBindingCheck.BuildPlanAsync` (a gate that reports through
  returned messages; an H2 throw would bypass that channel). Where it differs from the counts in Q3 and Q23 (41), the list wins. Excluded,
  with the rule: error or hint text only (`CompilerErrorLookupHelper.DescribeCallArityAsync`); a document lookup, D3
  (`DocumentationService.ReadFile`); one possible element, so no gain (`CopyAndObsoleteCallerRewrite.FindNameConflicts` and
  `.NamespaceExists`, `SymbolNavigationEngine.DescribeReadSelection`, `SignatureEditEngine.BuildCrefParameterList`); the picked symbol
  can be partial or overloaded, so H2 would refuse valid code or the pick is an existence test (`MemberMoveEngine.CompanionDisplayName`,
  `SnippetSymbolLocator.MapRecordParameterToProperty`, `SemanticReplaceEngine.ResolveBoolMemberAsync` which keeps its `// TODO:`,
  `SemanticReplaceEngine.CollectSitesAsync` where `GetMembers(newName)` is a collision test over overloads); not a resolved symbol
  (`EditImpactSymbolDiff.FindTakenMember` reads parsed-text records). Each of the 14 is an approved exception to parent D6 (2).
  **H2 rule:** only where the picked element is a field (one declaration) in code that may throw,
  i.e. `RefuseSharedMutableState`, `TryAddPlanAsync`, `ValidateFieldMap`,
  never over syntax descendants and never over a method, property or type that may be partial or overloaded
  (`CopyAndObsoleteCallerRewrite.PlanFileEditsAsync:708` and `CrefQualifier.QualifyDocumentAsync:165` stay;
  their baseline counts drop by the picks that migrate only). The swaps are behaviour-preserving except where H1 returns null for a
  cross-type candidate set that the old code took the first of; that is the intended refusal and no listed site relies on it.
- **Q32:** deleting one part of a partial type (Q4, Q24) runs the same reference checks as today; if they refuse, that is the result.
- **Q33 (owner, 2026-12-11: "leave it text for now, deal with the DTO later"):** no new DTO and no new field in this plan. The
  removed-attribute report travels as text in the existing `DocumentEditResult.Warnings` (non-fatal notes, not serialized; the service
  turns them into `OtherData` items). The engine builds the lines through one formatter (one wording definition, tests assert counts
  and the source tag, not text). Deferred, both in TODO.md: the typed carrier and wire field ("Typed removed-attribute report for
  `ModifyAttribute`": an engine-level wrapper such as `AttributeRemovalResult(DocumentEditResult Edit, IReadOnlyList<RemovedAttribute> Removed)`
  in `Engines.Basic`, plus a `ModifyAttribute`-specific result deriving from `AppliedChangeSummary`, serialization to be probed) and the
  `DocumentEditResult` clean-up ("Per-operation engine result types instead of `DocumentEditResult`", also an INBOX line). Supersedes
  the earlier Q33 (a `RemovedAttributes` list on `DocumentEditResult`).
- **Q34:** `NamedArgumentsService` returns a named record `NamedArgumentsResult` instead of today's anonymous `object` (same JSON field
  names; `IOtherDataResult` so `WriteTargetPath.WithFinding` applies); `QualifyCrefsSummary` (the public record in `QualifyCrefsReport.cs`) gains
  `OtherData` and `IOtherDataResult` (Q27).
- **Q35:** an H2 refusal has no retry row: the caller cannot narrow a duplicate in non-compiling code, so the message names kind and
  name only (cheapest safe refusal, parent D1).
- **Q36:** a retry row that cannot be rendered by the shared renderer (`targetFilePath`, attribute argument text) carries facts only
  (Q10 B); the `ExtractConstant` rows carry the snippet and line.

**Run mode (implement-plan, 2026-12-11):** owner away, Batched, one orchestrator per plan wave; baseline start commit `a6b69d52`;
tracker `.claude/handoff/2026-12-11_plan_resolver_write_residue_1a89f1e4.progress.md`.

**Readiness (plan-design): independent review clean at 50f806fc** (2026-12-11). A fresh reviewer found 8 blocking and 8 minor items in
round 1 and 1 blocking and 5 minor in round 2; round 3 found all fixed and only the Status line and a Step 7 wording residue, both
fixed afterwards. Not checked by the reviewer: the line anchors in `FirstMatchRatchetTests.cs`, the Step 6 (b) source re-route being
workable in `MemberMoveEngine` (the step has a stated fallback), and whether the optional parameters of `BuildRemovalCandidates` leave
its two boolean-predicate callers consistent (a hypothesis; the step says they must not throw).

## Current design (2026-12-11, all questions settled)

Built: (1) shared helpers in `Engines.Core/Resolution`: H1 (symbol from a `SymbolInfo`, first candidate only when all share one
containing type, else null; never throws) and H2 (`SingleOrAmbiguous(kind, name)`: several elements throw
`ToolAmbiguousMatchException`, none returns null), plus a part-aware overload beside `NameTargetLookup.RequireSingle` that returns a
named result carrying every partial part (the 69 existing `RequireSingle` callers keep their behaviour); (2) migration of 35 members
off ad-hoc picks (4 to `RequireSingle`, 13 to H1, 3 to H2, 15 to list patterns; Q31 has the list rule) with the ratchet baselines
lowered in the same commits; (3) fixes with a failing test first: `ChangeSignature` primary constructor honours `containerName` and
`contextSnippet`; `RemoveConstructorParameterAsync` counts all constructors and removes one declarator; `MoveMember` partial target
(Ambiguous across files, `targetFilePath` honoured for a base type, a member in another part of the source class moved with that part's file); `SafeDelete` and
`Member(remove)` delete the selected part, several parts without a selector are Ambiguous; attributes (add writes every list, exact
duplicates skipped silently, replace places several attributes, `existingAttribute` parsed as attribute text with optional arguments,
remove deletes all same-named attributes and reports them as `OtherData` text grouped single and multiple, description updated);
local-function and nested same-name snippet precedence; `NamedArguments` refuses an ID with several distinct source locations and
`NamedArguments` and `QualifyCrefs` resolve the file through `WriteTargetResolver` with named results; `ExtractConstant` and
`ExtractMethod` re-find by annotation; explicit `preferredTarget` is a filter; (4) classification written into the findings doc and
the parent's D6 check.
Left out: the 36 harmless or out-of-scope members approved as exceptions (parent D6 (2); inventory 2026-12-11: 22 with no lookup to
migrate, including the D3 and text-only ones, plus the 14 excluded by Q31; 35 + 36 = 71; with the 18 A, B and E members that is the 89), the 67 Advanced-only members (plan 4 Q9), the `kind` rename, the typed removed-attribute field,
renderer keys for `targetFilePath` and attribute text, a declaring-project parameter, repo-wide `First*` replacement, the four
hint-text-only `B` sites (each gets a `// TODO:` and an INBOX line).
Exceptions: checklist item 6, attribute report as `OtherData` text (Q7, owner-approved with a TODO.md entry); no others.

### Design review (checklist 1-7)

1. Named types: H1 returns `ISymbol?`, H2 `T?`; the part-aware lookup returns a named result type (not a tuple), shape fixed in
   its step; `NamedArguments` and `QualifyCrefs` get named result records in `Services.Basic`. Pass.
2. One definition: new refusal facts use existing codes and `MissingTargetKinds`; the description sentence is one `ToolParams`
   clause; tests assert codes and structured rows, not text. Pass.
3. Reuse: `RequireSingle`, `ContainerMatches`, `ResolveBySnippetOrThrow`, `DocCommentIdResolver`, `WriteTargetResolver`,
   `CandidateSelectionBuilder`, `ToolAmbiguousMatchException`. H1 and H2 are new because no helper covers `SymbolInfo` or a
   plain sequence; they sit in `Engines.Core/Resolution` because `Engines.Basic` and `Engines.Advanced` both use the idiom
   (CLAUDE.md: shared engine logic goes to `Engines.Core`). Pass.
4. Layering and size: `SignatureEditEngine` (2511), `MemberMoveEngine` (2309), `MsToolAugmentEngine` (1937) and
   `RefactoringStructuralService` (1611) are over 1500 lines; every edit there is in place and about line-neutral, new logic lives
   in `Engines.Core`, so no extraction step. No new type in `Common` (Q10 B, Q33; one source-tag constant is added to the existing
   `OtherDataItem.Sources`). Overlap: `plan_error_codes_follow_cause` (IN-PROGRESS 2026-10-19, probably stale) touches
   `MsToolAugmentEngine`; the touched source files are clean in `git status` (checked again 2026-12-11), so the dispatcher re-checks
   before those steps (Execution rules). Pass with that sequencing note.
5. Blast radius: `RequireSingle` has 69 callers in 28 files (about 21 Basic) plus 12 test references, so the part-aware lookup is a
   new overload and the old one does not change; the next change to "what a partial type means" touches one overload. Other Basic
   `RequireSingle` callers keep "first part" (low-likelihood edge, `// TODO:`). Pass.
6. Structured information: refusals are typed exceptions with candidate rows; the attribute report is text (the approved
   exception above). Pass with the exception.
7. Simplicity: the simplest version fixes only the A defects and approves all 71 members as exceptions; the owner chose the
   migration (Q3, Q23 B) to retire the ad-hoc picks (35 after the Q31 rule), accepting about 8 extra steps. No enabling refactor is needed.

## Tests and measurement

No eval, no live run, no model host. Baseline: the test suite is green at 0 failures (`Verification` rule); build warnings compare
with `docs/known-build-warnings.*.txt`; `docs/known-symbol-picks.txt` is the shrink-only baseline (262 picks in 201 members at
`00c09160`, finding header).

| # | Layer | Test | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| T1 | engine (Core) | H1 over bound symbol, one candidate, two same-type, two cross-type candidates | `Tests.Resolution`, in-memory compilation | returned symbol or null | all four cases as stated |
| T2 | engine (Core) | H2 over 0, 1, 2 elements | `Tests.Resolution` | null, element, `ToolAmbiguousMatchException` with kind and name | as stated |
| T3 | engine (Core) | partial type with parts in two files, and the same file in two syntax trees; the part-aware lookup | `Tests.Resolution`, in-memory | `Parts` count and which nodes; `Node` is the first | all parts present; a same-file-and-span copy collapses |
| T4 | engine | `MoveMember` partial target: two files without `targetFilePath`; with it; same-file parts; base type with it; member declared in the other part of the source | `Tests.Engines.Basic`, fake workspace | exception type and row count; file written | Ambiguous rows 2 / written to named file / proceeds / honoured / moved with the other part's file as source |
| T5 | engine | `SafeDelete`: snippet selects part 2; no selector, two parts in one file; handle path with `filePath` of part 2; line/column inside part 2; single part; `Member(remove)` with two parts and no selector | `Tests.Engines.Basic` | resulting text per part; exception type and row count | part 2 only / Ambiguous with 2 rows / part 2 only / part 2 only / unchanged / Ambiguous |
| T6 | engine | primary-constructor `ChangeSignature`: container naming a type without one; two types with one and `containerName`; invalid snippet | `Tests.Engines.Basic` | NotFound / selected type edited / error | as stated |
| T7 | engine | `RemoveConstructorParameterAsync`: two constructors one expression-bodied; `int a, b;` | `Tests.Engines.Basic` | which constructor edited or refusal; only one declarator removed | as stated |
| T8 | engine | attributes: add `[A][B]`; add exact duplicate; replace with several; replace duplicates without and with argument text; remove duplicates; bracket and suffix names; batch parity | `Tests.Engines.Basic` | resulting text, exception type, removed-attribute report entries | each as decided (Q6-Q8, plan 4 Q19, Q25, Q26) |
| T9 | tool | `ModifyAttribute` remove of duplicates, single route and batch route, returns the report items; description carries the removal sentence | `Tests.Tools.Basic`, `Tests.Server` description sync | `OtherData` item count and source tag; clause present via the shared constant | items for single and for multiple same-named, both routes |
| T10 | engine | `Member(replace)` and `Member(remove)` with a local function sharing the method's name: snippet inside the outer and inside the local | `Tests.Engines.Basic` | which node changed | snippet decides |
| T11 | engine | `ResolveBySnippetWithWarning` nested same-named types | `Tests.Resolution` corpus | selected node | innermost containing |
| T12 | engine | `NamedArguments` ID at two distinct source locations; one source in two projects | `Tests.Engines.Basic` | Ambiguous / proceeds, files rewritten once | as stated |
| T13 | tool | `NamedArguments` and `QualifyCrefs` with a bare file name | `Tests.Tools.Basic` | `FileResolved` finding present, real file edited | as stated |
| T14 | engine | `ExtractConstantSafeAsync`: snippet over two literals; two same-named types | `Tests.Engines.Basic` | Ambiguous with a snippet per literal; constant in the right type | as stated |
| T15 | engine | `ExtractMethodSafeAsync` with two same-named types | `Tests.Engines.Basic` | method added to the right type | as stated |
| T16 | engine | explicit `preferredTarget: class` with a method-only name, for `SummaryComment` and `Member(remove)` (`Member(replace)` has no `preferredTarget`; the `constructor` half is D38 and already tested); omitted unchanged | `Tests.Engines.Basic` | NotFound with candidates; unchanged | as stated |
| T17 | engine | `MoveInstanceMembersAsync` receiver with a same-named type in another namespace (suspected, test first) | `Tests.Engines.Basic` | receiver chosen or refusal | reproduces or the fix is dropped (Q17) |
| T18 | existing | `FirstMatchRatchetTests` and the migrated members' own test classes | existing | green; baseline lowered | 0 failures |

Each behaviour in the Decision log maps to a row: Q1 and Q24 (T5, T6, T7, T10, T11, T15), Q2 (T14), Q4 (T5), Q5 (T3, T4), Q6-Q8, plan 4 Q19,
Q25, Q26 (T8, T9), Q9 (T12), Q11 (T16), Q27 (T13), Q3 and Q23 (T1, T2, T18), Q17 (T17). Out-of-process work: none. Schema and
description: the `ToolParams` attribute clauses change. `ClaudeLeanSchemaBudgetTests` measures the `claude-lean` surface only
(`AdvancedTotalBudget` and `BasicTotalBudget` 51885 characters), and that surface (`Common/ToolSurface/Shipped/claude-lean.json`) lists
neither `ModifyAttribute` nor `Declaration`, so no raise is expected; if the test fails anyway, raise to measured rounded up to the next
500. `docs/generated/architecture_tools.md` shows only the tool summary line, so `ArchitectureDocFreshnessTests` is run and the file
regenerated only if it fails.

## Execution rules

Run mode: Batched (25 steps over many files; an orchestrator per batch).

- **Fix protocol (Q17).** Every behaviour-changing step is two dispatches in order: `test-writer` writes the named tests, the
  dispatcher runs them and records red (a test that cannot be made red is reported and that fix dropped, Q17); then the step's lane
  makes the change and the dispatcher runs the tests green. Implementers never run tests. One `Build` or `RunTest` at a time.
- **Ratchet (the dispatcher owns the baselines).** `docs/known-symbol-picks.txt` (line `count<TAB>path::Member`) and the name-keyed
  dictionary in `FirstMatchRatchetTests.cs` (`:161-207`) are not in any lane's Files. After a step's lane has built, the dispatcher
  runs `FirstMatchRatchetTests`; its failure lists every key whose count differs in either direction and every stale line; the
  dispatcher edits exactly those lines (only the step's own members may appear; anything else is a defect to report) and re-runs
  it green in the same commit. In a pair the dispatcher applies both lanes' baseline changes after both have built. Every step that adds
  or moves a pick has `FirstMatchRatchetTests` in its Done-when.
- **Plan question numbers.** `Qn` is this plan's own; `plan 4 Qn` is the closed parent plan's.
- **Baseline.** Test suite 0 failures and build warnings equal to `docs/known-build-warnings.*.txt` at the pinned start commit (the
  dispatcher records `Git log -1` before Step 1). Layering check at the end: `scripts/build.ps1 -Flavor Solution`.
- **Overlap.** At plan time no touched source file is dirty (`TODO.md` and `INBOX.md` carry this session's edits). Before a step that edits `MsToolAugmentEngine.cs`,
  `BasicRefactoringEngine.cs` or `RefactoringStructuralService.cs`, the dispatcher runs `Git(status)` and `ListAgents`: these are named
  by `plan_error_codes_follow_cause` (status `IN-PROGRESS 2026-10-19`, probably stale) and `plan_unknown_parameter_rejection_reduction`
  (IN PROGRESS). A dirty file means `peer-coordination`, not a workaround.
- **File order.** `MemberEditEngine.cs` is edited by Steps 4, 10, 14, 22 in that order; `MemberMoveEngine.cs` by Steps 6, 20;
  `DeclarationModifierEngine.cs` by Steps 7, 8; `SignatureEditEngine.cs` by Steps 5, 22; `SyntaxTargetResolver.cs` by Steps 10, 14. Never two lanes in one file.
- **Size.** Files over 1500 lines (`SignatureEditEngine` 2511, `MemberMoveEngine` 2309, `BasicRefactoringEngine` 2070,
  `MsToolAugmentEngine` 1939, `RefactoringStructuralService` 1611, `SemanticReplaceEngine` 1547) are edited in place and about
  line-neutral; new logic goes to `Engines.Core` (Steps 1, 2) or a new file. No new type in `Common` (Q33); one source-tag constant is added to the
  existing `OtherDataItem.Sources` (Step 9).
- **Tool authoring rules** (plan-design skill): any new error or hint text carries facts and options only, rules out scope, name-shape,
  container and kind before claiming absence, and names the next call; no raw exception text in a `ResultError`; tests assert codes
  and structured rows, never text.
- **Verified anchors (2026-12-11, source).** Line numbers drift; search by member name. Corrections to Grounding: the `SafeDelete` re-find
  is `StructuralRefinementEngine.cs:449-450`; the `MoveInstanceMembersAsync` receiver filter is `MemberMoveEngine.cs:1451-1453` with the
  pick at `:1468` (guarded by `Count == 1`), and a second receiver pick at `:1754` compares symbols; `TryAddPlanAsync`'s only caller is
  `FixtureFieldIntroducer.PlanAsync:146`; `MsToolAugmentEngine.cs` is 1939 lines; `NameTargetLookup.RequireSingleCore` partial collapse is
  `:28-40`. The ratchet fails on a count that differs in either direction and on a stale baseline line.

Sizing (plan-writer section 3; `.claude/implementer-tiers.json` depth tier 1 allows 3 files, 10 edits, 1 acceptance, 25 tool calls; a
step over it, or one that needs design judgement, is `implementer-senior`):

| Steps | Files (src + test) | Edits | Call sites | Projects | Lane |
| --- | --- | --- | --- | --- | --- |
| 1, 2 | 2 new + 2 | under 10 | 0 | 1 | implementer |
| 3 | 3 new test files | 3 test classes | 0 | 1 | test-writer |
| 4-10, 12-14 | 2-5 | design work | see step | 1-3 | test-writer then implementer-senior |
| 11 | 2 | under 10 | 1 | 1 | test-writer then implementer |
| 15 | 3 | 4 comments | 0 | 1 | implementer |
| 16-23 | 1-3 | 3-9 swaps | 2-9 per file | 1 (23: 2) | implementer |
| 24, 25 | docs, build | - | - | - | dispatcher |

## Steps

Slice map (two lanes at most; a pair never shares a file; the dispatcher builds once per pair):

| Wave | Lane A | Lane B |
| --- | --- | --- |
| 1 | Step 1 helpers | Step 2 part-aware lookup |
| 2 | Step 3 tests for 1 and 2 | Step 15 hint-site markers |
| 3 | Step 4 SafeDelete | Step 5 ChangeSignature and RemoveConstructorParameter |
| 4 | Step 6 MoveMember partial (needs 2) | Step 7 attributes, add side |
| 5 | Step 10 local function and nested types (needs 4) | Step 8 attributes, replace and remove (needs 7) |
| 6 | Step 9 attribute report and description (needs 8) | Step 11 NamedArguments engine |
| 7 | Step 12 services file resolution | Step 13 ExtractConstant and ExtractMethod |
| 8 | Step 14 preferredTarget filter (needs 10) | Step 16 migration, class lookups (needs 1) |
| 9 | Step 17 | Step 18 |
| 10 | Step 19 | Step 21 |
| 11 | Step 20 (needs 6) | Step 22 (needs 5, 10, 14) |
| 12 | Step 23 | |
| 13 | Step 24 (needs 4-23) | |
| 14 | Step 25 | |

No contract skeleton: Steps 1 and 2 land fully implemented helpers with no stubs (the plan adds no interdependent half-built types), so
the last step does not search for `NotImplementedException`.

### Step 1 - Helpers H1 and H2 (new, text-neutral)
- Files: `RoslynSentinel.Engines.Core/Resolution/CandidateSymbolPick.cs` (new), `RoslynSentinel.Engines.Core/Resolution/SingleElement.cs` (new).
- Depends on: none.
- Effect: text-neutral (no callers yet).
- Change: namespace `RoslynSentinel.Engines.Core.Resolution`. `public static class CandidateSymbolPick { public static ISymbol? FromSymbolInfo(SymbolInfo info) }`:
  `info.Symbol` when set; else the first of `info.CandidateSymbols` only when every candidate has the same `ContainingType`
  (`SymbolEqualityComparer.Default`), else null; never throws (the rule at `CrefQualifier.cs:88-96`, which Step 19 later reuses).
  Write it with a list pattern (`info.CandidateSymbols is [var first, ..]`) and a loop, not `[0]` or `First*` over `CandidateSymbols`,
  so the ratchet (`FirstMatchRatchetTests.cs:277-280`, `:372-410`) counts no new pick in the helper.
  `public static class SingleElement { public static T? OrAmbiguous<T>(IEnumerable<T> items, string kind, string name) where T : class }`:
  none returns null, one returns it, several throw `ToolAmbiguousMatchException` (`RoslynSentinel.Common/ToolException.cs`) whose message
  names `kind` and `name` (Q35). Not named `Prefer*`.
- Done when: `Build` 0 errors and `FirstMatchRatchetTests` green with no baseline change.
- Defaults: unspecified behaviour is a RESCOPE; an H2 over a `struct` element is not needed (`where T : class`).
- Effort: S. Lane: implementer.
- Done: 04555a45

### Step 2 - Part-aware lookup (text-neutral)
- Files: `RoslynSentinel.Engines.Core/Resolution/NameTargetLookup.cs` (73 lines), `RoslynSentinel.Engines.Core/Resolution/PartialMatch.cs` (new).
- Depends on: none.
- Effect: text-neutral (`RequireSingle` keeps its behaviour for its 69 callers and the 12 test references).
- Change: `public sealed record PartialMatch<T>(T Node, IReadOnlyList<T> Parts) where T : SyntaxNode;` and
  `public static PartialMatch<T>? RequireSingleWithParts<T>(IReadOnlyList<T> matches, string kind, string name, Func<string, string>? retryCall = null) where T : SyntaxNode`
  next to `RequireSingle`. Same collapse and refusal rules as `RequireSingleCore` (`:16-65`), but the collapsed partial parts are kept in
  enumeration order in `Parts` (`Node` is the first). Refactor `RequireSingleCore` to return the parts and have `RequireSingle` return
  `Node`; nothing else changes. Which file or project a part belongs to is the caller's concern (a node's `SyntaxTree.FilePath`). Leave
  `// TODO: other Basic callers keep "first part" (plan_resolver_write_residue design review item 5)` at `RequireSingle`.
- Done when: `Build` 0 errors and `FirstMatchRatchetTests` green (the `RequireSingleCore` baseline of 4 is re-counted by the
  dispatcher if the refactor moves picks; Execution rules, Ratchet).
- Defaults: the collapse key stays as is; an interface pair keeps its current handling.
- Effort: S. Lane: implementer.
- Done: e2ac61b9

### Step 3 - Tests T1, T2, T3
- Files: `RoslynSentinel.Tests.Resolution/CandidateSymbolPickTests.cs` (new), `SingleElementTests.cs` (new), `NameTargetLookupPartsTests.cs` (new).
- Depends on: Steps 1, 2.
- Effect: text-neutral.
- Change: T1 (bound symbol, one candidate, two same-type candidates, two cross-type candidates), T2 (0, 1, 2 elements; the exception is
  `ToolAmbiguousMatchException`), T3 (partial type with parts in two files, and the same file and span twice; `Parts` holds the
  distinct parts, `Node` is the first, a same-file-and-span copy collapses). In-memory compilation, no workspace.
- Done when: the three classes pass (dispatcher runs `RunTest`).
- Defaults: assert type and structured fields only.
- Effort: S. Lane: test-writer. Pairs with: Step 15.
- Done: 9eeb8ca9

### Step 4 - SafeDelete and Member(remove) delete the selected part (Q4, Q24, Q32; T5)
- Files: `RoslynSentinel.Engines.Basic/StructuralRefinementEngine.cs` (470), `RoslynSentinel.Engines.Basic/MemberEditEngine.cs` (1442, caller `:897`),
  `RoslynSentinel.Tests.Engines.Basic/SafeDeletePartialTests.cs` (new).
- Depends on: Step 2 (the name overload uses `RequireSingleWithParts`).
- Effect: behaviour-changing: a snippet or a `filePath` that selects one part of a partial type deletes that part; several parts in
  the same file and no selector is `Ambiguous`. A call that today deletes the right part (handle path with the part's `filePath`)
  keeps working (parent D6 (4)).
- Change: the `ISymbol` overload `SafeDeleteSymbolAsync(FilePathWrapper, ISymbol, CancellationToken)` (`:418-468`, no test calls it;
  callers `WorkspaceProjectManagementService.cs:1072`, `MemberEditEngine.cs:897`, and the name overload at `:237`) keeps its signature
  and gains a sibling overload `SafeDeleteSymbolAsync(FilePathWrapper, ISymbol, SyntaxNode? selectedPart, CancellationToken)` (no
  optional parameter after `cancellationToken`; the old overload delegates with null). Part rule: the candidate parts are the symbol's
  declaring references in the syntax tree of the given `filePath`; a `selectedPart` wins; exactly one part is deleted (today's
  behaviour for the handle path, `:449-450`); more than one and no selector throws `ToolAmbiguousMatchException` built with
  `CandidateSelectionBuilder.Build`, one row per part (file, line) and a checked `contextSnippet` retry. The name overload
  (`:178-238`) resolves the type with `NameTargetLookup.RequireSingleWithParts` (today `RequireSingle` collapses same-file parts and
  returns the first, `NameTargetLookup.cs:27-36`) and passes the node its snippet selected (`:237`); `MemberEditEngine.cs:897` passes
  the node `Member(remove)` selected (with two parts and no selector `ResolveBySnippetWithWarning` already throws Ambiguous); the
  line/column overload's pick at `:144` selects the reference whose span contains the position. `DeleteUnusedSymbol` needs no edit.
  Tests, fail first (T5): snippet selects part 2; two parts in one file and no selector is `Ambiguous` with 2 rows; handle path
  with part 2's `filePath` deletes part 2; line/column inside part 2; single part unchanged; `Member(remove)` two parts, no selector.
  The existing `SafeDeleteSymbolAsync` references in tests (`RemoveNodeCharacterizationTests`, `SafeDeleteTargetTests`, `BugFixTests`,
  `DeepFunctionalVerificationTests`, `PreferenceTests`) stay green.
- Done when: `SafeDeletePartialTests` and the listed existing classes pass; `Build` 0 errors; `FirstMatchRatchetTests` green after
  the dispatcher lowers the `SafeDeleteSymbolAsync` baseline.
- Defaults: reference checks as today (Q32); a retry row that cannot be verified carries facts only.
- Effort: M. Lane: test-writer, then implementer-senior.
- Done: f4a569d2 (also: a same-file partial method definition/implementation pair is now Ambiguous without a selector; a line/column on a usage with several same-file parts is Ambiguous)

### Step 5 - Primary-constructor ChangeSignature and RemoveConstructorParameter (Q13, Q14; T6, T7)
- Files: `RoslynSentinel.Engines.Basic/ChangeSignaturePrimaryConstructor.cs` (88), `RoslynSentinel.Engines.Basic/SignatureEditEngine.cs` (2511),
  `RoslynSentinel.Tests.Engines.Basic/ChangeSignaturePrimaryConstructorTargetTests.cs` (new), `RemoveConstructorParameterTargetTests.cs` (new).
- Depends on: none.
- Effect: behaviour-changing: `ChangeSignature` on a primary constructor honours `containerName` and `contextSnippet`;
  `RemoveConstructorParameter` no longer drops an expression-bodied constructor before counting.
- Change: `FindTypeWithPrimaryConstructor(CompilationUnitSyntax root, string typeName)` (`:20-32`, 2 callers in `SignatureEditEngine.cs`:
  `:1133`, inside `BuildSignatureNarrowingMissAsync`, which has no snippet, and `:1277`, the real call) gains optional
  `string? containerName`, `SourceText? text` and `string? contextSnippet`. The container narrows with
  `SyntaxTargetResolver.ContainerMatches`; a snippet narrows the candidate types through `BuildDeclarationCandidates` and
  `ResolveBySnippetOrThrow` (the `:1277` caller passes the `SourceText` and snippet it has; `:1133` passes only what it has); a
  container naming a type without a primary constructor is `NotFound`. `RemoveConstructorParameterAsync` (`:338-466`): count every
  constructor (remove the `Body != null` filter at `:365`), then refuse unsupported shapes (an expression-bodied constructor) with
  the refusal this method already uses (`MemberRefactoringNotFound.ConstructorParameter`, ~`:380`, or the neighbouring ineligible
  exception; keep the existing code), and for `int a, b;` remove only the one `VariableDeclaratorSyntax` and reference-check only it
  (`:408`).
- Done when: both new test classes, `ChangeSignaturePrimaryConstructorTests`, `AmbiguousNameTargetCoreToolTests` (`:226`),
  `UsageSelectorEngineTests` (`:241`) and the existing `RemoveConstructorParameter` tests in `MemberRefactoringTests.cs` (`:2222`,
  `:3452-3597`) and `PathCaseCallerSuppliedTests.cs:69` pass; `Build` 0 errors; `FirstMatchRatchetTests` green after the dispatcher
  lowers the baselines (including the name-keyed entry for `RemoveConstructorParameterAsync`, `FirstMatchRatchetTests.cs:192`).
- Defaults: a container or snippet that is absent keeps today's behaviour.
- Effort: M. Lane: test-writer, then implementer-senior. Pairs with: Step 4.
- Done: 2153a047 (also: a non-matching `contextSnippet` on a single primary-constructor type is now NotFound; it was ignored)

### Step 6 - MoveMember into a partial target (Q1, Q5, Q10 B; T4, T17)
- Files: `RoslynSentinel.Engines.Basic/MemberMoveEngine.cs` (2309), `RoslynSentinel.Tests.Tools.Basic/MoveMemberRefusalTests.cs`,
  `RoslynSentinel.Tests.Engines.Basic/MoveMemberPartialTargetTests.cs` (new).
- Depends on: Step 2.
- Effect: behaviour-changing: a target with parts in different files and no `targetFilePath` is `Ambiguous`; a member in a
  second part of the source is found; a base-type move honours `targetFilePath`.
- Change, in two parts (the lookups at `:301`, `:1450`, `:1508`, `:1937` search the SOURCE class in the single document `filePath`; `:341`,
  `:434`, `:1965` look up the TARGET class; verify each against source first):
  (a) Target: use `NameTargetLookup.RequireSingleWithParts` at the target lookups. Parts in one file proceed; parts in two or more
  files (same file and span in two projects is one part, `NameTargetLookup.cs:20-26`) throw `ToolAmbiguousMatchException`, one row per
  part with file and line (facts only, Q10 B). `targetFilePath` selects the part. `MoveMembersToBaseTypeAsync` (`:923-994`, pick
  `:931`) receives `targetFilePath` (its only caller is `:394`) and picks the declaring reference with that path.
  (b) Source: when the requested member is declared in another part of the source class (the case the existing test
  `MoveMember_PartialClassSplitAcrossFiles_RequestedMemberInOtherPart_IsRefusedNotSkipped`, `MoveMemberRefusalTests.cs:68`, refuses),
  the move runs with that part's file as the source file and the result says which file was used (pick one action and state it).
  If the requested members sit in more than one part, refuse with a fact naming the files (one row per file). Change that test to
  assert the member is moved. If re-routing the source file proves unworkable in the engine, keep the refusal but make it factual,
  with a one-call retry naming `sourceFilePath` per part, and report a RESCOPE.
  T17 (test first): a receiver field whose type has the target class's simple name in another namespace (`:1451-1453`, pick
  `:1468`); fix by comparing the type symbol, or drop and report (Q17). Measure at the start of the step: callers of each changed
  lookup (design review item 5).
- Done when: the three test classes and every existing test class that references the changed MoveMember entry points
  (`Search(mode: references, includeTests: true)`; at least `MoveMemberRefusalTests`) pass; `Build` 0 errors;
  `FirstMatchRatchetTests` green after the dispatcher lowers the baselines.
- Defaults: refuse, never pick the first part; existing correct single-part calls unchanged.
- Effort: M. Lane: test-writer, then implementer-senior.
- Done: a8ce6735, f47b6fed (T17 reproduced and fixed; part (b) worked, no RESCOPE; adds `PartialPartsGuard.cs` in Engines.Core/Resolution and `FindSourcePartAsync` in MemberMoveEngine)

### Step 7 - Attributes: parse and add side (Q6 add, Q8, Q26; T8 part)
- Files: `RoslynSentinel.Engines.Basic/AttributeTextEditBuilder.cs` (231), `RoslynSentinel.Engines.Basic/DeclarationModifierEngine.cs` (1128),
  `RoslynSentinel.Tests.Engines.Basic/AttributeTextEditBuilderRenderTests.cs` (11 callers), `AttributeAddMultiListTests.cs` (new).
- Depends on: none.
- Effect: behaviour-changing: `newAttribute` `[A][B]` writes both lists (single and batch add); an attribute the target already
  carries is skipped silently, also a repeat inside `newAttribute`.
- Change: replace `ParseAttributeList(string)` (`:30-40`, pick `:39`; 2 production callers `DeclarationModifierEngine.cs:500,:525`,
  11 test callers in `AttributeTextEditBuilderRenderTests`) by `ParseAttributeLists(string)` returning every `AttributeListSyntax`;
  all callers are updated in this step. Add `ParseExistingAttribute(string)` returning a named record `ExistingAttributeText(string Name,
  string? ArgumentText)` (in `AttributeTextEditBuilder.cs`; name without brackets, `Attribute` suffix accepted either way, optional
  argument text) for Step 8 (Q8). `BuildAddEdit` (`AttributeTextEditBuilder.cs:48`) takes one `AttributeListSyntax`: call it once per
  list, in the order written, one list per line. `AddAttributeAsync` (`:695-771`, inline parse `:716`) writes every list; find the
  batch add route (where `newAttribute` is parsed for an add item; `:500` parses `ExistingAttribute` and the `:540`
  `newAttrList.Attributes.First()` is the replace path, which is Step 8; the batch add route is inside `ApplyAttributeBatchAsync`
  (`:416-592`): find where an add item's attribute text is parsed, which may be the `:500` parse) and make it write every list too. Duplicate test: attribute
  text without brackets, whitespace normalised (Q25).
- Done when: `AttributeAddMultiListTests`, `AttributeTextEditBuilderRenderTests`, the add tests in `MemberRefactoringTests.cs`
  (`:1808-1878`), `ApplyAttributeBatch_*` (`:872-904`), `ModifyAttributeBatchTests`, `MemberRefactoringMissTargetTests`,
  `DeclarationToolTests` and `EditPreferenceTests.AddAttribute_*` pass; `Build` 0 errors; `FirstMatchRatchetTests` green after the
  dispatcher lowers the baseline lines that exist (`AddAttributeAsync`, `ReplaceAttributeAsync`).
- Defaults: output ordering of added lists is the order written.
- Effort: M. Lane: test-writer, then implementer-senior. Pairs with: Step 6.
- Done: 9efd2061 (an add of only duplicate attributes returns `EditOutcome.AlreadyInTargetState` with a message; the replace path still takes the first list, `// TODO: Step 8`)

### Step 8 - Attributes: replace, remove, batch parity (Q6 replace, Q7, plan 4 Q19, Q25, Q33; T8)
- Files: `RoslynSentinel.Engines.Basic/DeclarationModifierEngine.cs`,
  `RoslynSentinel.Tests.Engines.Basic/AttributeReplaceRemoveTests.cs` (new).
- Depends on: Step 7.
- Effect: behaviour-changing: replace puts every attribute of `newAttribute` in the replaced one's place (`[Old, Keep]` becomes
  `[A, B, Keep]`); replace of duplicates is `Ambiguous` unless `existingAttribute` carries argument text; remove still removes every
  same-named attribute, and argument text narrows it to one.
- Change: `ReplaceAttributeAsync` (`:773-843`, pick `:794`), the remove path and the batch route use `ParseExistingAttribute`.
  Remove (single and batch, per file) sets the existing `DocumentEditResult.Warnings` (Q33) to the report lines: one line when one
  attribute was removed ("single attribute"), one line per name when several same-named attributes were removed (name, count, each
  removed attribute's source text), all built by one static formatter in `DeclarationModifierEngine.cs`. No new DTO and no change to
  `DocumentEditResult`. Remove the stale `// TODO: first-match by attribute name` comment at `:539` once the replace path is fixed. Ambiguous replace rows carry file, line and the argument text
  (Q10 B). Fallback if replace with several attributes proves hard: refuse more than one new attribute for replace only, and report a
  RESCOPE (Q6).
- Done when: `AttributeReplaceRemoveTests`, `RemoveAttribute_*` and `ReplaceAttribute_*` in `MemberRefactoringTests.cs`, the
  `EditPreferenceTests` attribute tests, `ApplyAttributeBatch_*` (`MemberRefactoringTests.cs:872-904`), `ModifyAttributeBatchTests`,
  `MemberRefactoringMissTargetTests` and the `Declaration_Attribute*` tests in `DeclarationToolTests` pass; `Build` 0 errors;
  `FirstMatchRatchetTests` green after the dispatcher lowers the baselines (the `:540` pick is Step 8's).
- Defaults: a replace whose `existingAttribute` has argument text matches the attribute's source text without brackets, whitespace
  normalised (Q25); no match is `NotFound` as today.
- Effort: M. Lane: test-writer, then implementer-senior.
- Done: 21e31201 (single-route replace now writes a minimal text edit like the batch route and rejects comments in `newAttribute` with `ToolInvalidArgumentException`; replace-with-several worked, no RESCOPE; INBOX line: batch remove with no match is a silent no-op)

### Step 9 - Attribute removal report, description and budget (Q7; T9)
- Files: `RoslynSentinel.Services.Basic/Refactoring/RefactoringStructuralService.cs` (1611; `ModifyAttribute` `:1228`, success text
  `:1333-1334`, batch route `:513-520`), `RoslynSentinel.Common/ToolParams.cs` (`:199-205`),
  `RoslynSentinel.Common/OtherDataItem.cs` (`Sources`, `:24-43`: add a `ModifyAttribute` source constant; no type is added),
  `RoslynSentinel.Tests.Server/ClaudeLeanSchemaBudgetTests.cs` (only if it fails), `docs/generated/architecture_tools.md` (only if stale),
  `RoslynSentinel.Tests.Tools.Basic/ModifyAttributeRemovalReportTests.cs` (new).
- Depends on: Step 8.
- Effect: behaviour-changing: remove returns an `OtherData` text item grouped "single attribute" (one removed) and "multiple same-named
  attributes" (name, count, each removed attribute); the tool descriptions state that every same-named attribute is removed and that
  argument text in `existingAttribute` narrows it.
- Change: turn the `DocumentEditResult.Warnings` lines of a remove into `OtherData` items (`ModifyAttribute` does not read `Warnings`
  today; only `MemberReplace` `:785` and `MemberRemove` `:897` do, so there is no duplicate), attach with `WithOtherData`
  (`AppliedChangeSummary`, `RoslynSentinel.Common/AppliedChangeSummary.cs:19`), source tag `OtherDataItem.Sources.<ModifyAttribute>`, and leave
  `// TODO: typed removed-attribute report (TODO.md "Typed removed-attribute report for ModifyAttribute")` at the report site
  (checklist item 6 exception, approved by Q7). The batch route reports the same. One sentence is added to
  `ToolParams.AttributeNameClause` (shared by `ModifyAttribute`, `DeclarationTools.cs:49,:51`, `RefactoringStructuralTools.cs:101,:105`;
  pinned by `MergedToolDescriptionSyncTests`). Run `CoreSurface_TotalSchemaSize_IsWithinBudget`: it measures `claude-lean` only, which
  lists neither tool, so no raise is expected; if it fails anyway raise `AdvancedTotalBudget` and `BasicTotalBudget` (51885 each) to
  the measured size rounded up to the next 500 and update the comment; per-tool budget stays 5000. Run `ArchitectureDocFreshnessTests`
  (`docs/generated/architecture_tools.md:87` shows the tool summary, not the clause) and regenerate only if it fails.
- Done when: `ModifyAttributeRemovalReportTests`, `MergedToolDescriptionSyncTests`, `ClaudeLeanSchemaBudgetTests`,
  `ArchitectureDocFreshnessTests` and `ModifyAttributeBatchTests` pass; `Build` 0 errors.
- Defaults: the budget is raised, never the sentence cut below stating both facts; ties go to the shorter wording.
- Effort: M. Lane: test-writer, then implementer-senior. Overlap check: `RefactoringStructuralService.cs` (Execution rules).
- Done: 45ee33d3 (plan gap found by the fast run: the changed `AttributeNameClause` also changes the `ModifyAttribute` hash in the tool-surface goldens of `Tests.Harness` and `Tests.ModelEval` (15 case files, 2 catalogs); regenerated with `ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN=1` in the commit after Step 21; budget and doc-freshness tests passed untouched, no raise or regeneration; the new test file uses the literal `"ModifyAttribute"` instead of the constant, harmless)

### Step 10 - Local-function precedence and nested same-named types (Q15; T10, T11)
- Files: `RoslynSentinel.Engines.Basic/MemberEditEngine.cs`, `RoslynSentinel.Engines.Core/Resolution/SyntaxTargetResolver.cs` (1135),
  `RoslynSentinel.Tests.Engines.Basic/LocalFunctionPrecedenceTests.cs` (new), `RoslynSentinel.Tests.Resolution/NestedTypeSnippetTests.cs` (new).
- Depends on: Step 4 (`MemberEditEngine.cs`).
- Effect: behaviour-changing: with a `contextSnippet` inside a local function, `Member(replace)` and `Member(remove)` target the local
  function, not the outer method of the same name; nested same-named types resolve to the innermost containing one.
- Change: `ResolveReplaceTargetAsync` (`MemberEditEngine.cs:446-486`, `:475`) and `BuildRemovalCandidates` (`:1077-1096`, `:1083`) apply
  `PreferMembersOverLocalFunctions` (`SyntaxTargetResolver.cs:419`) only without a snippet; with one, pick the smallest containing span.
  `GetMemberSourceAsync` and `IsDeclarationStillPresentAsync` call the same helper and keep today's behaviour (approved exceptions): the
  helper gains an optional flag the two A-site callers set. `ResolveBySnippetWithWarning` (`SyntaxTargetResolver.cs:723-819`, pick
  `:776`, `candidates.FirstOrDefault(c => c.Node.Span.Contains(position))`) picks the smallest containing span only among containing
  candidates of the same kind (nested same-named types, local function and method); a type-versus-own-constructor tie keeps today's
  order, which tests rely on. `BuildRemovalCandidates` has no snippet parameter and four callers (`RemoveMemberAsync:774`,
  `RequireRemovalTargetAsync:971`, `IsTypeRemovalTargetAsync:1011`, `IsLocalFunctionRemovalTargetAsync:1049`): it gains optional
  parameters (a snippet flag; Step 14 adds the explicit-`class` one) that default to today's behaviour; only `:774` and `:971` pass
  them, and the two boolean-predicate callers never start throwing. Blast radius: `ResolveBySnippetWithWarning` has about 59 references in 14 files (reviewer count; measure
  at the start of the step). T11 is test first; if the outer type does not win today, drop the fix and report (Q17).
- Done when: both test classes, `PreferenceTests`, `EditPreferenceTests`, `SafeDeleteTargetTests` and
  `AddAttribute_SnippetOnOwnConstructor_TargetsConstructor` pass; `Build` 0 errors; `FirstMatchRatchetTests` green after the dispatcher
  lowers the baselines.
- Defaults: a snippet that matches nothing keeps today's `NotFound`.
- Effort: M. Lane: test-writer, then implementer-senior. Pairs with: Step 8.
- Done: 789e68a2 (T11 corpus note: `class Outer { class Outer {} }` is illegal, CS0542; tests use `Outer<T>` containing `Outer`. `ResolveBySnippetWithWarning` has 8 direct references in 4 files, not about 59. The shadowed-local-function hint is null when a snippet keeps the local function.)

### Step 11 - NamedArguments refuses an id declared at several source locations (Q9; T12)
- Files: `RoslynSentinel.Engines.Basic/NamedArgumentsEngine.cs` (502), `RoslynSentinel.Tests.Engines.Basic/NamedArgumentsDuplicateIdTests.cs` (new).
- Depends on: none.
- Effect: behaviour-changing: a `targetSymbol` doc-comment id declared at two distinct source locations is `Ambiguous` with a fact naming
  the declaring projects; one source file loaded in two projects is not.
- Change: `ResolveTargetAsync` (`:213-235`, pick `:219`, one caller `:73`): count distinct (file path, span) of the declaring references
  across all projects before taking the symbol; more than one throws `ToolAmbiguousMatchException` whose message names the declaring
  projects. Count locally: `DocCommentIdResolver.ResolveAsync` groups by sorted file-path sets and `RequireSingle` writes "pass
  <parameterName>" into its message, which would imply a new parameter. No new parameter, no rewriter change, no retry row (Q9, low
  priority).
- Done when: `NamedArgumentsDuplicateIdTests` and the existing `NamedArgumentsEngineTests`, `NamedArgumentsToolTests`,
  `NamedArgumentsMissTests` pass; `Build` 0 errors; `FirstMatchRatchetTests` green after the dispatcher lowers the baseline.
- Defaults: add a `// TODO:` naming the declaring-project parameter for when it bites.
- Effort: S. Lane: test-writer, then implementer. Pairs with: Step 9.
- Done: a266442c (the refusal is a `ResultError` with code Ambiguous, since `ResolveTargetAsync` returns errors rather than throwing; INBOX line and `// TODO:` for the declaring-project parameter)

### Step 12 - NamedArguments and QualifyCrefs resolve the file through WriteTargetResolver (Q27, Q34; T13)
- Files: `RoslynSentinel.Services.Basic/Refactoring/NamedArgumentsService.cs` (166, `:65-66`), `RoslynSentinel.Services.Basic/Refactoring/QualifyCrefsService.cs`
  (250, `:60-61`), `RoslynSentinel.Services.Basic/Refactoring/NamedArgumentsResult.cs` (new), `RoslynSentinel.Services.Basic/Refactoring/QualifyCrefsReport.cs`
  (holds the public record `QualifyCrefsSummary`, `:69`; `QualifyCrefsReport` itself is an `internal static class`, `:132`), and the
  two test files below.
- Depends on: none.
- Effect: behaviour-changing (wire, owner-approved): a bare file name is resolved like other write tools and the result carries a
  `FileResolved` `OtherData` finding; the `NamedArguments` payload becomes a named record with the same JSON shapes.
- Change: replace `_workspaceManager.ResolveFromWire(...)` with `WriteTargetResolver.ResolveAsync(_workspaceManager, wirePath, ct)` and
  `writeTarget.WithFinding(result)` as at `RefactoringStructuralService.cs:1294,:1336-1337`. `NamedArgumentsService` today returns
  three anonymous shapes: preview (`:99-110`: `mode`, `filesAffected`, `totalCallSites`, `totalArguments`, `files`), nothing to convert
  (`:113-121`: `mode`, `message`, `filesChanged` = 0) and apply (`:143-156`: `mode`, `changeId`, `filesChanged`, `totalCallSites`,
  `totalArguments`, `files`), with `files` items `{file, callSites, arguments}`. Replace them with one record
  `NamedArgumentsResult` (nullable properties, `[JsonPropertyName]` camelCase as in `RenameSymbolView.cs:15`, omitted when null so each
  shape serializes as before; `filesChanged` stays written for the no-op) plus a record `NamedArgumentsFileEntry(file, callSites,
  arguments)`; it implements `IOtherDataResult` (Q34). `QualifyCrefsSummary` gains an `OtherData` property and `IOtherDataResult` the
  same way (the `OtherData` property and `WithOtherData` of `AppliedChangeSummary` are the pattern). `NamedArgumentsToolTests.cs:56-58` asserts `"totalCallSites":1` with
  default serializer options: it must still pass.
  Tests: `NamedArgumentsToolTests.cs` (Tools.Basic) and `QualifyCrefsToolTests.cs` (Tests.Services.Basic) get a bare-file-name case
  asserting the `FileResolved` finding and the real file edited.
- Done when: those two test classes, `NamedArgumentsMissTests` and `QualifyCrefsProjectMissTests` pass; `Build` 0 errors; the two
  `// TODO:` lines at `:65` and `:60` are gone.
- Defaults: JSON field names unchanged; a field not present in a shape is omitted, never `null`.
- Effort: M. Lane: test-writer, then implementer-senior (4 source files). Pairs with: Step 13.
- Done: a6dee313 (`NamedArgumentsFileEntry` kept as named in Q34 although dto-conventions discourages `*Entry`)

### Step 13 - ExtractConstant and ExtractMethod re-find the type by annotation (Q2, Q16; T14, T15)
- Files: `RoslynSentinel.Engines.Basic/MsToolAugmentEngine.cs` (1939), `RoslynSentinel.Tests.Engines.Basic/ExtractConstantMultiLiteralTests.cs` (new),
  `ExtractMethodSameNamedTypeTests.cs` (new).
- Depends on: none (overlap check first).
- Effect: behaviour-changing: `ExtractConstantSafeAsync` on a snippet over several distinct literals is `Ambiguous`, one row per
  literal with its snippet and line (Q36); the constant and the extracted method go into the right type when two types share a name.
- Change: `ExtractConstantSafeAsync` (`:1114-1215`, picks `:1135-1136`): collect the literals under the snippet node; more than one
  distinct literal throws `ToolAmbiguousMatchException`; track the containing type with a `SyntaxAnnotation` instead of re-finding it by
  simple name. `ExtractMethodSafeAsync` (`:1465-1896`, pick `:1879`): same annotation for the source type (Q16). Existing callers:
  21 references to `ExtractConstantSafeAsync` (19 tests, `AdvancedRefactoringTools.cs:335`), 41 to `ExtractMethodSafeAsync` (38 tests,
  `RefactoringExtractionDocsService.cs:308`, `AsyncifyTools.cs:2584,:3851`).
- Done when: both new classes and every existing test class that references `ExtractConstantSafeAsync` or `ExtractMethodSafeAsync`
  (the implementer lists them with `Search(mode: references, includeTests: true)`; known: `ExtractConstantSafeStrongTests`,
  `AugmentToolsTests`, `ExtractMethodAsyncHandlingTests`, `RealProjectPatternTests`, `BatteryEighteenTests`, `MemberRefactoringTests:1080`,
  both `RegressionTests` (Engines.Basic and Services.Basic), `MsToolAugmentExtractMethodMissTests`, `NewlineLiteralRatchetTests:54`)
  pass; `Build` 0 errors; `FirstMatchRatchetTests` green after the dispatcher lowers the baselines (name-keyed entries at
  `FirstMatchRatchetTests.cs:185` and the neighbouring `ExtractMethodSafeAsync` entry).
- Defaults: the tool is Advanced: no retry call beyond the row facts; edge cases beyond the two tests are `// TODO:`.
- Effort: M. Lane: test-writer, then implementer-senior. Pairs with: Step 12.
- Done: a702873d (`ExtractConstant` builds its Ambiguous rows by hand, not with `CandidateSelectionBuilder.Build`; Advanced-only, low priority)

### Step 14 - Explicit preferredTarget is a filter on write paths (Q11, Q30; T16)
- Files: `RoslynSentinel.Engines.Basic/BasicRefactoringEngine.cs` (2070, `ResolveSummaryTargetAsync` `:1561-1588`),
  `RoslynSentinel.Engines.Basic/MemberEditEngine.cs` (`Member(remove)`: `RequireDeclaredConstructor` `:919`, `BuildRemovalCandidates`
  `:1077-1096`; the `:908`, `:942` anchors are hint text), `RoslynSentinel.Engines.Core/Resolution/SyntaxTargetResolver.cs`,
  `RoslynSentinel.Tests.Engines.Basic/PreferredTargetFilterTests.cs` (new).
- Depends on: Step 10 (`MemberEditEngine.cs`, `SyntaxTargetResolver.cs`).
- Effect: behaviour-changing: `preferredTarget: class` with no type declaration among the same-named candidates is `NotFound` naming
  the other candidates, for `SummaryComment` and `Member(remove)`; omitted behaves as today (D37). The `constructor` half is already
  refused (D38; `MemberTargetToolTests.cs:365`, `SummaryCommentContainerTests.cs:225`), and `Member(replace)` has no
  `preferredTarget`.
- Change: `SummaryComment`: after `PreferKind` (`SyntaxTargetResolver.cs:69-86`, returns candidates unchanged for `class` without a
  constructor and type pair) in `ResolveSummaryTargetAsync` (`BasicRefactoringEngine.cs:1584`), an explicit `class` that left no type
  declaration throws `NotFound` with the candidate rows. `Member(remove)` never calls `PreferKind`: it narrows through
  `FilterByContainerKeepingNamedType(preferType:)` and the `BuildRemovalCandidates` switch (`MemberEditEngine.cs:1079`, `:1087-1090`),
  whose `@class` branch only drops constructors; after it, an explicit `class` with no type declaration left is `NotFound` with the
  candidate rows, via the optional parameter Step 10 adds (only `RemoveMemberAsync:774` and `RequireRemovalTargetAsync:971` pass it). The read
  callers (`SelectForRead` `:99`, `GetMemberSource`) keep the fallback (Q30); `GetMemberSource_PreferredTargetClass_NoTypeMatch_ReturnsMember`
  is unchanged. Not-found text follows the tool authoring rules and uses `MissingTargetKinds`.
- Done when: `PreferredTargetFilterTests`, `BasicRefactoringTests` (`:567-611`), `MemberReadScenarioTests`, `SummaryCommentContainerTests`
  and `MemberTargetToolTests` pass; `Build` 0 errors; `FirstMatchRatchetTests` green after the dispatcher adjusts the baseline lines
  the ratchet reports.
- Defaults: the rename to `kind` is not part of this step (TODO.md, Q28).
- Effort: M. Lane: test-writer, then implementer-senior. Pairs with: Step 16.
- Done: 68f7756f (new helper `SyntaxTargetResolver.RequireTypeForExplicitClass`; `BuildRemovalCandidates` takes the file path and member name as optional parameters instead of a bool; the class filter also applies to the `view` operation of `SummaryComment`, one resolver serves add, remove and view)

### Step 15 - Markers for the four hint-text-only sites (Q1)
- Files: `RoslynSentinel.Engines.Basic/CompilerErrorLookupHelper.cs` (`:995`, `:1155`), `RoslynSentinel.Engines.Basic/MoveSetPlanner.cs` (`:231`),
  `RoslynSentinel.Engines.Basic/SymbolNavigationEngine.cs` (`:1059`).
- Depends on: none.
- Effect: text-neutral (comments only; the four INBOX lines are written by the dispatcher in Step 24).
- Change: a `// TODO: first-match pick in hint or fact text only (plan_resolver_write_residue Q1)` line at each of the four members
  (`DescribeCs0122Async`, `DescribeDuplicateDefinitionAsync`, `KeptNamespace`, `GetFileUsingContextAsync`).
- Done when: `Build` 0 errors; four markers present.
- Defaults: no code change.
- Effort: S. Lane: implementer. Pairs with: Step 3.
- Done: 3a30c7ef

### Steps 16-23 - Migration of 35 ad-hoc picks (Q3, Q18, Q21, Q22, Q23, Q31; T18)
Each of Steps 16-23 is its own step with its own commit; the lines below are their Files and Change, and the common fields are
these. Effect: behaviour-preserving on every success path. The CL swaps change the failure path: where the old code threw
`InvalidOperationException` with its own text (`ExtractionSolutionOps.cs:96-97`, `MemberExtractionEngine.cs:373-374`) `RequireSingle`
throws `ToolNotFoundException` or `ToolAmbiguousMatchException`; an H1 null replaces a first-candidate pick only for a cross-type
candidate set. Defaults: a listed member whose pick does not fit its form stays and is reported (not a RESCOPE);
the dispatcher lowers the baselines (Execution rules, Ratchet; the 4 name-keyed entries `FirstMatchRatchetTests.cs:180-183` go
with Step 16). Done when: `Build` 0 errors, `FirstMatchRatchetTests` green, and the member's own test classes pass (the implementer
lists them with `Search(mode: references, includeTests: true)` on each member). Depends on: Step 1 (Step 16 needs only `RequireSingle`).
Lane: implementer. Effort: S each.
- H1 swap: `info.Symbol ?? info.CandidateSymbols.FirstOrDefault()` becomes `CandidateSymbolPick.FromSymbolInfo(info)`.
- H2 swap (fields and types found by name and arity only, Q31): `x.DeclaringSyntaxReferences.FirstOrDefault()` or `[0]` /
  `GetMembers(n).OfType<IFieldSymbol>().FirstOrDefault()` becomes `SingleElement.OrAmbiguous(..., kind, name)`.
- LP swap: a pick that follows a count guard becomes the list pattern `is [var x]` (behaviour-preserving; the ratchet does not count it).
- CL swap: the `OfType<ClassDeclarationSyntax>().FirstOrDefault(name)` lookup becomes `NameTargetLookup.RequireSingle`.

- **Step 16 (5 members):** `ExtractionSolutionOps.cs` (`AddImplDocumentAsync` `:96` CL, `ForwardMethodsAsync` `:450` CL), `MemberExtractionEngine.cs`
  (`LoadClassAsync` `:374` CL, `RenameSentinelBackAsync` `:344` CL, `RefuseSharedMutableState` `:419` H2). `ResolveRoots` stays (approved exception). Pairs with: Step 14. Done: 63aa7ab3 (all 5 migrated; "not found" stays `InvalidOperationException`, only an ambiguous class name is now `ToolAmbiguousMatchException`).
- **Step 17 (6 members):** `CopyAndObsoleteCallerRewrite.cs` (`CollectUsedTypes` `:940`, `LeftIsOldNamespace` `:1007`, `PlanFileEditsAsync` `:690` H1 only: count 2 to 1),
  `CopyAndObsoleteEdits.cs` (`CollectUsings` `:245`), `CopyAndObsoleteMigration.cs` (`ReferencedRewrittenAsync` `:284`, `FirstReferenceLineAsync` `:340`); all H1.
- **Step 18 (4 members):** `CallBindingCheck.cs` (`CaptureDocumentAsync` `:251` H1, `Describe` `:350` LP), `MoveMemberUsings.cs` (`BuildMissingUsingsEdit` `:111` H1),
  `MoveSetEdgeAnalyzer.cs` (`AnalyzeCoreAsync` `:212` H1).
- **Step 19 (4 members):** `StaticConversionEdits.cs` (`FindInstanceStateUses` `:147` H1), `TestCategoryTaggingEngine.cs` (`TryGetCategoryName` `:552`, `Resolve` `:961` H1;
  `Resolve` is a one-line helper and may be inlined away), `CrefQualifier.cs` (`QualifyDocumentAsync` `:92` H1, the rule's inline origin; `:165`
  stays, baseline 2 to 1).
- **Step 20 (3 members; after Step 6):** `MemberMoveEngine.cs` only (`ValidateFieldMap` `:813`, `:830` H2, `MoveInstanceMembersAsync` `:1468`, `:1754` LP,
  `PreviewInstanceMoveCallSitesAsync` `:2185` LP). Stay (Q31): `RequireNoUnmovedDependencies` and `SymbolsReferencedBy` (the precheck keeps its `// TODO:` lines at
  `:613` and `:699`, plan 4 Q18), `CompanionDisplayName`, `MoveMemberCallBindingCheck.BuildPlanAsync`, `EditImpactSymbolDiff.FindTakenMember`.
- **Step 21 (7 members):** `SemanticReplaceEngine.cs` (`DescribeDeclaration` `:340`, `:377`, `GetInverseAliasTargets` `:178`, `IsPassThrough` `:215`,
  `GetRecordPrimaryParameter` `:1158` LP; `CollectSitesAsync` and `ResolveBoolMemberAsync` stay, Q31),
  `SnippetSymbolLocator.cs` (`FindNamedSymbolInSnippetAsync` `:296` LP; `MapRecordParameterToProperty` stays),
  `FixtureFieldIntroducer.cs` (`FindInitializationSourceAsync` `:265` LP, `TryAddPlanAsync` `:424` H2; its only caller is `PlanAsync:146`).
- **Step 22 (4 members; after Steps 5, 10, 14):** `MemberEditEngine.cs` (`ResolveInsertAnchorIndex` `:134`, `ReplaceMemberWithAdditionsAsync` `:530` LP),
  `SignatureEditEngine.cs` (`FindInterfaceDeclarationOfPairAsync` `:1180` LP), `AddMemberCallBindingCheck.cs` (`LocateNewMembersAsync` `:241`, `:249` LP).
- **Step 23 (2 members):** `ForwarderSiteRetargeter.cs` (`ResolveInstanceReceiver` `:158` LP), `RoslynSentinel.Common/SymbolNotFoundDetail.cs` (`FindContainerFileAsync` `:94` LP; edit in place, no
  new code in `Common`).

Done: Step 17 85ce6635, Step 18 9b9b8825, Step 19 f72f6869, Step 20 1a17d256, Step 21 123f7893, Step 22 8798a734, Step 23 23abe969 (Step 20: `ValidateFieldMap` now throws `ToolAmbiguousMatchException` for several same-named fields, the intended Q35 refusal; final `docs/known-symbol-picks.txt` is 214 picks in 163 members; the helper swaps return null for a cross-type candidate set, the intended Q31 refusal; `TryAddPlanAsync` now returns null for a field with zero declaring references, which its only caller cannot reach).

Check: members 5 + 6 + 4 + 4 + 3 + 7 + 4 + 2 = 35 (4 CL, 13 H1, 3 H2, 15 LP); 35 + 36 exceptions + 18 A, B and E = 89.

### Step 24 - Classification and closure (docs)
- Files: `docs/current/findings/closed/finding_write_capable_symbol_picks_remaining.md`, `docs/current/plans/plan_shared_symbol_resolver_refuses_wrong_targets.md`
  (Progress row 5, D6 table), `docs/current/plans/closed/plan_resolver_reads_and_ratchet.md` ("Plan 5 inputs" stale claims: one line each),
  `docs/current/TODO.md`.
- Depends on: Steps 4-23.
- Effect: text-neutral.
- Change: the finding gets the classification of the 89 members (35 migrated, 10 A fixed, 6 B: 2 fixed and 4 marked, 2 E settled by Q11,
  36 approved exceptions with the reason of each, the three A sites outside the 89) and the baseline header counts as the ratchet reports
  them; the parent's D6 (2) row is marked holding or lists its exceptions; D6 (4) records the optional-parameter result. The dispatcher
  also appends one INBOX line per hint-text-only site marked in Step 15 (`DescribeCs0122Async`, `DescribeDuplicateDefinitionAsync`,
  `KeptNamespace`, `GetFileUsingContextAsync`), in the INBOX header's format.
- Done when: the four docs updated; no `[OPEN]` TODO.md line about this plan other than the two named (`kind` rename, typed report).
- Defaults: a fix dropped under Q17 is listed as "not reproduced" with its test name, not as fixed.
- Effort: S. Lane: dispatcher (docs).
- Done: 532646ed (no fix was dropped; TODO.md also keeps the open line "Per-operation engine result types instead of `DocumentEditResult`", deferred by Q33)

### Step 25 - Full verification
- Files: none.
- Depends on: Step 24.
- Effect: text-neutral.
- Change: `scripts/build.ps1 -Flavor Solution` (layering), `Build` 0 errors, full `RunTest` 0 failures, build warnings compared with
  `docs/known-build-warnings.*.txt`, `FirstMatchRatchetTests` green.
- Done when: all four hold; the plan closes (`IMPLEMENTED`) in the same commit as the last step.
- Defaults: any failing test is reported as new (baseline is 0).
- Effort: S. Lane: dispatcher.
- Done (2026-12-11, at 532646ed plus 1a925e3d): `scripts/build.ps1 -Flavor Solution` builds with 0 errors, layering holds, and its full test pass reports 0 failing tests in every project (Tests.Engines.Basic 3622 passed, Tests.Tools.Basic 1774, Tests.Git 1141, and the rest). Warnings: the script lists 202 "NEW" against `docs/known-build-warnings.Solution.txt`, but the baseline is from 2026-12-07 and 200 of them are CS0618 on the `[Obsolete]` `NameTargetLookup.RequireSinglePreferringInterfacePair` from resolver foundation step 16 (`3719f19d`, files this plan never touched); one CA2016 is at `StructuralRefinementEngine.SyncTypeAndFilenameAsync:75`, which this plan did not change; one RS1034 in this plan's `ExtractConstantMultiLiteralTests` was fixed in `1a925e3d`. The baseline file was not refreshed (`-UpdateBaseline` left to its owner). `FirstMatchRatchetTests` green (214 picks in 163 members). A separate worktree full run at `8c78b834` (Steps 1-8, 10) also had 0 failures.

## Out of scope

Parent D3 and D32; Advanced and Experimental write picks (plan 4 Q9) except the Q2 `ExtractConstant` fix; the 36 approved exceptions; the
`preferredTarget` to `kind` rename and the typed removed-attribute field (TODO.md); `targetFilePath` and attribute-text renderer keys; a
declaring-project parameter for `NamedArguments`; repo-wide `First*` replacement
([idea](../../ideas/closed/idea_explicit_intent_selection_helpers.md)); the C# 13 partial-property eligibility gap in `ResolveBoolMemberAsync`.

## Risks and open decisions

No owner decision is open: Q1-Q29 are settled (Q12, Q18, Q22 and Q23 in the notes below, the rest in the Decision log), Q30-Q36 are
implementer defaults. The notes below are the grounding record. The migration counts here are the early estimate (26 members, then
41); Q31 and Steps 16-23 hold the final list of 35.

- Scope, the 71 harmless or out-of-scope Basic-table members (parent D6 (2)); owner leans to migrating "only one possible element",
  "extraction path" and "candidates share a type" onto shared code to reduce one-off resolvers. Grounding of those 26 (2026-12-11,
  from source, not run): 4 are named class lookups that `NameTargetLookup.RequireSingle` takes (`AddImplDocumentAsync`,
  `ForwardMethodsAsync`, `LoadClassAsync`, `RenameSentinelBackAsync`); 12 are `SymbolInfo.CandidateSymbols` picks that one new helper
  H1 in `Engines.Core/Resolution` covers (symbol, else the first candidate only when all share one `ContainingType`, else null; the
  rule already at `CrefQualifier.cs:93-96`); 8 are member-by-name or declaring-reference picks over an already resolved symbol
  (`SingleOrDefault`); 2 are singletons; `ResolveRoots` is error text only. No other shared resolver fits any of the 26. The ratchet
  (`FirstMatchRatchetTests`) does not count `Single`, `SingleOrDefault` or list patterns, so the migrated forms pass. **Q18** (owner: "read first, then decide") is read, 2026-12-11,
  from source, not run: all 19 "count check precedes the pick" members are guarded on every path (0 defects). H1, H2 and
  `RequireSingle` fit none of them (they would change a deliberate "several candidates" report, or turn a returned failure into a
  throw); the only behaviour-preserving form is a list pattern (`is [var x]`), which the ratchet does not count. 16 are mechanical
  swaps (13 write-dependent by recount of the agent's table; it said 14), 3 are not lookups (`CloseDocCore`, `PairRenames`, `ReadMovePairsFromBlob`). Baseline: 16 lines and
  21 picks, or 19 lines and 25 picks for all. **Q23: B.** Swap all 16 mechanical members to list patterns (`is [var x]`); the 3 non-lookups
  (`CloseDocCore`, `PairRenames`, `ReadMovePairsFromBlob`) are approved exceptions. **Q22: B.** Build H1 and H2 only (Q3, Q21);
  no repo-wide replacement; the sweep idea is
  [idea_explicit_intent_selection_helpers](../../ideas/closed/idea_explicit_intent_selection_helpers.md). Blanket `SingleOrDefault` rejected.
  Suspected, not reproduced (Q17 default applies, so each starts with a failing test): `MemberMoveEngine.MoveInstanceMembersAsync:1457-1459`
  picks the receiver field by simple type name, so a same-named type in another namespace could be taken; `TryAddPlanAsync:424` has
  only an indirect guard through its caller (`:116`); `SemanticReplaceEngine.ResolveBoolMemberAsync` inspects one part of a
  C# 13 partial property (an eligibility gap, not a pick).
- Partial types: settled (Q4 A, Q5 A, Decision).
- Attributes: Q6, Q7, Q8 settled (Decision). Q26 settled (Decision).
- Q9 grounding (2026-12-11, source): the parameter is `targetSymbol` (optional doc-comment ID, `NamedArgumentsTools.cs`). `ResolveTargetAsync`
  (`NamedArgumentsEngine.cs:212-235`) looks the ID up in each project's compilation, takes the first symbol and returns only the ID
  string, so the rewriter matches by string. An ID carries no assembly, so a caller cannot name one project's declaration through
  `targetSymbol`. Two source declarations with one ID are valid C# only in assemblies that do not see each other (a vendored copy, a
  fixture); the common duplicate is one source file loaded in two project instances (multi-targeting, shared or linked files),
  where converting "both" is right and an Ambiguous refusal would be false. So any ambiguity rule counts distinct source
  locations, not projects. Frequency of the rare case is unmeasured (hypothesis).
- Q28 grounding (survey 2026-12-11, from source, not run): `preferredTarget` is the enum `PreferredTarget` (`Common/ToolEnums.cs:282`,
  values `constructor`, `class`) on `Member`, `ReadFile` and `SummaryComment`; 111 production and 97 test references in 17 production
  files, hint strings naming `preferredTarget: class|constructor` (`MemberEditEngine.cs:908,942`, `BasicRefactoringEngine.cs:1595`,
  `SymbolNavigationEngine.cs:2631,2700`), `CandidateSelection.PreferredTarget` as a string (`Common/Resolution/CandidateSelection.cs:16`),
  the `--member-read` setting (`MemberReadDefaultOptions.cs:33-34`), and tool-surface goldens. No existing enum has exactly those two
  values; `ListAllKind` (`ToolEnums.cs:199`, `all, namespace, class, interface, method, property, struct, record, enum, enum member,
  constructor, field`; `kind` on `GetFileOutline` and `ListAll`) is the nearest superset. Today `class` means "the type declaration",
  not only a `class`. Rename precedent: `containingType` to `containerName` (plan 4 Q35), no alias, `RenameSymbol` in project batches.
- Retries: Q9 (minimal refusal), Q10 B (facts only) and Q11 A (filter) are settled in the Decision log.

**Q12** is settled (investigation, 2026-12-11, from source, not run) and feeds Q5: with `targetFilePath` omitted, no
`MoveMember` kind reports Ambiguous for a partial target. Instance and static moves write into the first part
`NameTargetLookup.RequireSingleCore:27-40` keeps (project and document enumeration order); a base-type move writes into the first
declaring reference (`MemberMoveEngine.cs:931,:950-957`). The same collapse merges same-named partials in two projects. No test
covers a partial target.
