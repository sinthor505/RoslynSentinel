# Plan: one tool call that extracts members into a new class and leaves attributed forwarding members behind

**Status:** IMPLEMENTED 2026-11-28. Steps 1-22 (505b987d..18aeb19b); tool `ExtractClassWithForwarders` in toolset `moveExtract`; LIVE dry run on `NamedArgumentsTools` Ideal (Decision log). Earlier: APPROVED 2026-11-28. Independent readiness review clean at 8b0fd436: a new tool `ExtractClassWithForwarders` (22 steps, steps 1-15 text-neutral): design reworked around the rename-and-copy pipeline (D-pipeline, owner). All owner
questions settled (Q1, Q8, Q12, Q21, Q22, Q24, Q25, Q26, Q27); implementer defaults Q6, Q14-Q16, Q23, Q28, Q29 sit in the steps. Superseded by D-pipeline: Q3, Q7, Q9, Q18, Q19, Q20.

## Problem

Splitting a tool class into an MCP surface (`*Tools`) and an implementation (`*Impl`) is a repeated job (18 Basic tools still
unsplit, three `*Impl` classes over 1,500 lines, `PersistentWorkspaceManager` at 3,958 lines) and no tool does it as one semantic
operation. Three dry runs on `NamedArgumentsTools.cs` were refused by `MoveMember` (keep mode applies to every listed member; private
companions not moved) and `ExtractMethod` (extracted method not made async). Source:
[proposal_extract_class_with_forwarding_members_tool.md](../../proposals/closed/proposal_extract_class_with_forwarding_members_tool.md).

Goal: one call renames the source class to a unique temporary name, copies it to a new target file, turns the listed methods into
attributed forwarders in the source, prunes what became unreferenced, renames the source back, and compile-gates the whole change (all or
nothing). Companions, fields, constructor and usings come along because the copy is the whole class; nothing is rebuilt member by member,
and the source constructor signature does not change.

Non-goals (from the proposal): properties and nested types in a first version, a target in another project (cross-project step left to
`MoveFile`), changing the source constructor signature, a knob on `ExtractMethod`, a fourth `MoveMember` `oldMember` value.

Success: the `NamedArgumentsTools` extraction (one tool method, four private fields, one helper, one constant) succeeds in one call:
the new Impl file holds the logic without MCP attributes, `NamedArgumentsTools` keeps its tool method as a forwarder and its constructor
signature, and no caller changes. Conversion to the DI-injected Impl shape of the 13 existing pairs
(`plans/closed/plan_split_workspace_refactoring_tools_for_di.md`) is a separate repo-specific step, out of scope here.

## Decision

D-pipeline (owner, 2026-11-27): the tool is a composition of whole-class operations, run on one in-memory solution fork with one compile
gate and one write (one `changeId`):

1. Pick a sentinel name `Source_<8 base36 chars>` (valid identifier); confirm it occurs nowhere in the solution.
2. Semantic rename `Source` to the sentinel. Every caller, constructor declaration, `typeof`, `nameof` and `cref` moves with it.
3. Create the target file (`<target class name>.cs`, beside the source file) from the sentinel class's text: replace the sentinel token with the target name, strip the
   attributes only the Tools side needs, keep only members reachable from the listed methods (the roots), prune unreferenced private
   members.
4. In the sentinel class: replace each listed method body with a forwarder (expression body `=> _impl.M(args);`, `async` dropped, attributes and
   signature kept), add the `_impl` field, assign `_impl = new Target(<constructor parameters>)` in the constructor, prune members that
   became unreferenced because of this call (never pre-existing dead code).
5. Semantic rename the sentinel back to `Source`.
6. Compile gate once, write once. Post-check: each listed Impl method has exactly one caller, the forwarder (asserted by the end-to-end
   test, not checked in code).

Result: the source keeps its public surface, so callers (including unloaded projects and reflection users) work unchanged. Each step
moves everything at once, so no per-member in-flight bookkeeping exists.

Fork (D-Q22 = A, owner): the engine is pure and does no I/O. It reads the committed `Solution` once
(`GetSolutionAsync(ReadSource.Committed)`) and chains immutable solutions: S0 (committed) -> S1 (renamed to the sentinel) -> S2 (target
document added) -> S3 (forwarders, `_impl` field, constructor line) -> S4 (pruned) -> S5 (renamed back). It returns `diff(S0, S5)` as
path-to-text changes plus the warnings list. The tool layer sends the changes through `ValidateAndApplyAsync`: one compile gate, one
write, one `changeId`, then the fold into the in-memory solution. If a step or the gate fails, nothing was written, so no rollback
exists. The server (`PersistentWorkspaceManager`, `ReadSource.IncludeStaged`) is not touched. Because the rename moves every caller with
it, each intermediate solution is expected to compile (only string or reflection references and inactive `#if` code keep the old name);
slice 1 confirms this, and the single end gate is the contract either way.

Engine surface (static methods of the new `internal static class ExtractionSolutionOps`, Engines.Basic; Solution in, Solution out, no
I/O; D-Q25 and the Q46 admission rule keep single-flavor code in its flavor, so nothing goes to Engines.Core):
- `RenameTypeAsync`: calls
  `Renamer.RenameSymbolAsync` directly with comment and string renaming off, as `BasicRefactoringEngine.RenameSymbolAsync` does
  (1619-1672). Never call the tool-level `RenameSymbol`: it renames files with no opt-out (`RefactoringSignatureImpl.cs` ~178-215); the
  engine path never renames files.
- `AddImplDocumentAsync`: built from the sentinel class's own text (usings, namespace, class): replace the sentinel token with the target
  name (safe because the sentinel is unique; it reaches constructors, `typeof`, `nameof` and `cref`), strip the Tools-only attributes,
  trim to the members reachable from the roots, then add the document (pattern: `MoveSetEdgeAnalyzer.cs:105`).
  `MoveMemberTextEdits.BuildNewClassFileText` (`MoveMemberTextEdits.cs:373`, public static) may build the file shell. The target path must
  lie under a project folder (`MoveMemberCallBindingCheck.cs:159` rule), or the gate never compiles it.
- `ForwardMethodsAsync`: a body-only edit that keeps attributes and signature. The forwarder expression comes from
  `MoveMemberTextEdits.BuildForwarder` (`MoveMemberTextEdits.cs:258`; it emits a whole signature-only member without attributes, so only
  its expression body is taken); new: the field and constructor-statement inserts.
- `FindUnreferencedMembersAsync` and `PruneAsync` (D-Q25 = A): a new reference count over `SymbolFinder` in Engines.Basic. The existing
  `DeadCodeEngine.FindUnusedPrivateMembersAsync` (Engines.Advanced, 0 production callers, explicit `private` only, methods and properties
  only) is not touched. Scoped to members that became unreferenced because of this call; fields, constants, methods, properties;
  iterative.
- `DiffAsync(S0, S5)`: changed and added documents as a `DocumentChangeSet` (path to full text).
- Not used: `MoveMember` routes (`RequireMoveKeepsCallBindingsAsync` trial-compiles; `RequireKeepModeEligible` refuses private, virtual,
  extension and interface methods) and the instance `ValidateChangesWithCandidateAsync` (writes a failure blob).

Warnings, not refusals (owner): when the result is correct but incomplete, the call succeeds and returns a typed `ExtractionWarning` list (D-Q12):
- `#if` regions that mention the type name (not renamed in the copy): file and line, for manual edit.
- A companion still used by a staying member and also kept in the Impl: kept in the source marked `[Obsolete("Duplicated in <Target>; move or remove the staying callers")]`
  so the compiler keeps warning until the staying caller is fixed (D-Q21; the Impl copy keeps its own accessibility).

Refusals kept (typed): static source class, primary constructor, several instance constructors (D-Q4, v1 narrowing), a listed member that
is not a method (D-Q11), a mutable or static field referenced by both classes after pruning (shared state; carried from the proposal,
D-Q24: the refusal names the field and both classes).

Tool name (D-Q1): `ExtractClassWithForwarders`.

`errorPolicy` (D-Q8): enum `rejectAll` (default) / `keepValid`. Under `rejectAll` any listed member that fails eligibility refuses the
whole call. Under `keepValid` that member stays in the source untouched, is reported as an `ExtractionWarning`, and the valid listed
methods are the roots of the copy. Reopens the proposal's "no modes" line (owner request).

Result (D-Q12): `AppliedChangeSummary` plus a new serialized list of `ExtractionWarning` (kind enum, member name, file, line, detail;
kinds at least `HashIfRegion`, `DuplicatedCompanion`, `LeftBehindMember`). Justification, to be repeated in the slice brief and the
commit:
```
NEW-DTO: ExtractionWarning (Item, Engines.Basic)
Evaluated: SkippedCallSite - call-site-only, no kind or member, extending it changes MoveMember output; ItemFailure - Failed/Blocked items only, async-specific FailureReason, no line; Finding - text only; DocumentEditResult.Warnings / WarningDetails - plain strings
Wire impact: new tool output field(s)
```

Refusal reasons (D-Q26 = A, owner): a new `ExtractionRefusedException : ToolException` (Engines.Basic) carries an
`ExtractionRefusalReason` enum; `ErrorCode` reuses `ToolErrorCode.TargetIneligible`; one message template per reason, in the exception.
Owner-decided reasons: `StaticSource`, `PrimaryConstructor`, `SeveralConstructors`, `ListedMemberNotMethod`, `SharedMutableState`.
Implementer defaults added by the steps (Q28): `UnsupportedMethodShape` (iterator, ref-returning, abstract, extern, or partial method
without a body), `UnsupportedSourceShape` (partial, nested, generic, or a class with a base list), `TargetAlreadyExists`.

Shared-state rule (D-Q24 clarified at plan time, Q29): after pruning, a field referenced from both classes is allowed only when it is
`const`, or `readonly` and assigned only from a constructor parameter (identity preserved by the pass-through constructor). Anything
else (non-readonly, static, or readonly with a creating initializer such as `new List<int>()`) refuses with `SharedMutableState`,
naming the field and both classes.

Prune placement (D-Q25 = A, owner): see "Engine surface".

Tool result (D-Q27 = A, owner): the tool returns a new `ExtractClassWithForwardersResult` (Tools.Basic) holding the
`AppliedChangeSummary` and the `ExtractionWarning` list. The engine returns `MemberExtractionResult(DocumentChangeSet Changes,
IReadOnlyList<ExtractionWarning> Warnings)`. NEW-DTO blocks (repeat in the step brief, the call `reason` and the commit):
```
NEW-DTO: MemberExtractionResult (Result, Engines.Basic)
Evaluated: MoveMemberResult - carries SkippedCallSites, ledger entries and fixups this pipeline never produces; DocumentChangeSet - changes only, no warnings
Wire impact: none (engine-internal)

NEW-DTO: ExtractClassWithForwardersResult (Result, Tools.Basic)
Evaluated: AppliedChangeSummary - no warnings parameter, shared by many tools and lives in Common (ExtractionWarning would have to move there); SentinelCallToolResult<T> - envelope only
Wire impact: new tool output field(s)
```

Refusal reason on the wire (readiness review, checklist item 6): `ExtractionRefusedException` overrides `StructuredDetail`
(`IReadOnlyList<object>?`, `ToolException.cs:28`) to return one `ExtractionRefusalDetail(ExtractionRefusalReason Reason, string
Detail)`, so a caller tells the reasons apart without parsing text. NEW-DTO block:
```
NEW-DTO: ExtractionRefusalDetail (Item, Engines.Basic)
Evaluated: the Candidates and Snippet details of other ToolExceptions - candidate lists, not a reason enum; FailedHunks - patch hunks; ExtractionWarning - a success-path item with a kind and file/line, not a refusal
Wire impact: new structured-detail object on the error result
```

## Decision log

- 2026-11-27, D-engine-name (owner): the orchestration class is `MemberExtractionEngine` in Engines.Basic, a new class outside the
  6,120-line `MemberRefactoringEngine`. Search found no existing `MemberExtraction*` symbol. Settles the proposal's "own class" line;
  does not settle Q9 (how `MoveMember`'s private pieces are shared) or Q1/Q2 (tool name, home).
- 2026-11-27, classification (owner): Q1-Q18 classes accepted as listed in "Risks and open decisions".
- 2026-11-27, Q10 (investigation, explore-tier2): no reusable "readonly + ctor-param-assigned" analysis exists. Closest:
  `MemberRefactoringEngine.RequireCtorAssignedFieldsNotMoved` (4052-4085, private static; resolves the assignment left side
  semantically, never reads the right side). `GetConstructorParametersAsync` and `RemoveConstructorParameterAsync` match `_x = x` only
  (miss `x ?? throw`), take the first constructor, ignore primary constructors. The companion analysis (3650-3946, ~220 lines,
  `MovedSymbolsOf`, `RequireNoUnmovedDependencies`, `CollectTransitiveCompanions`, `SymbolsReferencedBy`, `CompanionDisplayName`) is
  private static with no instance state and lifts cleanly; `CollectTransitiveCompanions` returns only a `Shared` bool, not the list of
  staying users the refusal needs. Constructor shapes: `NamedArgumentsTools` 1 ctor, 4 plain fields; `WholeFileWriteTools` 1 ctor, 7
  plain; `CoreRefactoringTools` 2 ctors (convenience ctor builds engines with `new`); `AdminTools` 1 ctor, two fields computed
  (`?? new`, `hostOptions?.Respawn ?? Auto`). Consequence: the proposal's "assigned from a constructor parameter" rule would refuse
  `CoreRefactoringTools` and `AdminTools`; raised as Q19.
- 2026-11-27, Q13 (investigation, explore-tier2): a new tool name needs no attribution, ledger or undo bookkeeping. The edit
  attribution ledger and the write chokepoint (`ValidateAndApplyHelper`: one `changeId`, one operation blob over all files,
  `UndoChange` deletes the created file) are keyed off `ToolCallContext`, not a name list. `AgentIdentityCapture.cs:76` feeds only
  the in-memory edit-effect index's not-found note for `MoveMember`; without it a new name loses only that note. `RecordMovedEffectAsync`
  is skipped for keep-style moves (`CoreRefactoringTools.cs:652`), so a forwarder extraction records no effect (precedent:
  `ExtractMembers`). No scoped-operation-ledger entry and no multi-agent refusal: the forwarders keep every old name, so there are no
  pending call sites. Required for a new tool name: an `ErrorPolicyIntentTable` entry (`Common/ErrorPolicyIntentTable.cs`, `Fixed(E)`;
  `ErrorPolicyIntentTableTests.EveryDeclaredTool_HasATableEntry`), regenerated `docs/generated/architecture_tools.md`
  (`ArchitectureDocFreshnessTests`), a `ToolsetCatalog.ToolsBySet[moveExtract]` entry for on-demand exposure, and an update of the
  `ClaudeAdvancedBaseline` in `ClaudeLeanModeTests.Claude_Mode_StillExposesItsPreExistingToolSet` when the tool lands in a class of the
  "Claude" mode row (`CoreRefactoringTools` is one). A new tool class additionally needs `ToolClassRegistry` rows and
  `AddRoslynSentinelToolClassesBasic` (`ToolClassRegistrationTests`). Optional: `expectedEdits` (collateral tripwire) and
  `recordEffects` (`Added` for the new class; low value). Not checked: Tools.Advanced DI block, `McpToolsetControlTests` counts for
  `moveExtract`. Implementer defaults 14-16 unaffected.
- 2026-11-27, Q9 = A (owner): D-Q9 extract-first. `MoveMember`'s companion analysis and keep-mode eligibility checks move to a new
  internal static class as a text-neutral Step 1; both engines use it. `CollectTransitiveCompanions` gains a named result type that
  lists the staying users (checklist item 1).
- 2026-11-27, Q17 = A (owner): D-Q17 one plan; extraction is Step 1.
- 2026-11-27, Q2 = B (owner): D-Q2 the tool is a new method on `CoreRefactoringTools`, in toolset `moveExtract`, not in the claude-lean
  core set. Consequences recorded from Q13: `ErrorPolicyIntentTable` entry, `ClaudeAdvancedBaseline` update, regenerated
  `architecture_tools.md`, `ToolsetCatalog.ToolsBySet[moveExtract]` entry. No `ToolClassRegistry` row.
- 2026-11-27, finding (verified by read): the 13 split `*Tools` classes take their Impl as a constructor parameter, for example
  `RefactoringStructuralTools(RefactoringStructuralImpl impl)`, and the Impl is a DI singleton
  (`ToolServiceCollectionExtensionsBasic.AddRoslynSentinelToolImplsBasic`, lines 26-47). The proposal's "September split kept
  signatures stable" does not match. Direct `new` of unsplit tool classes in tests: `AdminTools` 7 sites in 6 files,
  `CoreRefactoringTools` 2 (plus a parameterless `new CoreRefactoringTools()` in `TestPlacementRatchetTests.cs:146`),
  `NamedArgumentsTools` 1, `WholeFileWriteTools` 0. Split classes have no direct `new` in tests. This reopens the proposal's
  constructor-signature line as Q3 and makes Q19 depend on Q3.
- 2026-11-27, Q3 = B (owner): D-Q3 the source receives the target as a constructor parameter, like the 13 existing pairs. The new
  Impl is a DI singleton; the source constructor is rewritten (parameters whose fields moved and have no staying users are dropped;
  the Impl parameter is added). Direct constructions of the source in tests must be updated (AdminTools 7, CoreRefactoringTools 2,
  NamedArgumentsTools 1 sites at grounding time). Fallback if the first slice finds B too heavy: A (source constructs the target),
  recorded then as a reopened decision.
- 2026-11-27, Q11 = A (owner): D-Q11 only methods are listed members in v1; fields, constants, helpers and nested types move only as
  companions of a listed method; properties as listed members are refused.
- 2026-11-27, Q19 settled by Q3 = B: the proposal's rule stands. A duplicated readonly field must be assigned only from a source
  constructor parameter, because DI gives the Impl its own instance and a computed field (`?? new ...`) would become two instances.
  The simplification offered in Q19 is only valid under Q3 = A. Accepted assignment forms are an implementer default: `_x = x;`,
  `this._x = x;`, `_x = x ?? throw ...`; every other form is refused with the field and the form named. Q7 (DI registration of the new
  Impl) moves from implementer default to owner decision, because a source that takes an unregistered Impl compiles but fails at
  first resolution. Q20 added (call-site rewrite of direct constructions).
- 2026-11-27, Q4 = A (owner): D-Q4 v1 refuses, with a typed refusal, a source class that has several instance constructors, a primary
  constructor, or is static. `CoreRefactoringTools` itself is split by hand or in a v2.
- 2026-11-27, Q7 = A (owner): D-Q7 the same all-or-nothing call adds `services.TryAddSingleton<XImpl>();` to
  `AddRoslynSentinelToolImplsBasic` (`Tools.Basic/ToolServiceCollectionExtensionsBasic.cs`). The tool method (Tools.Basic) computes that
  edit, not the engine. v1 sources are Tools.Basic classes only; any other project is refused with a typed reason.
- 2026-11-27, Q20 = A (owner): D-Q20 the tool rewrites plain `new Source(args)` call sites in the same call (arguments for moved
  parameters wrapped into `new Impl(...)`, named arguments mapped by parameter symbol); a site that is not a plain creation refuses
  with the site list; the compile gate covers the test projects.
- 2026-11-27, grounding for Q12 (read): `Finding` is `(string Source, string Message, FindingSeverity Severity)`, text only, so it
  cannot carry a typed member and reason. `AppliedChangeSummary` (Common) carries the applied-change facts and a non-serialized
  `Findings` list. Today's refusals are `ToolTargetIneligibleException(message, suggestedTool)`, a message string only
  (`Common/ToolException.cs:214-218`).
- 2026-11-27, grounding for Q4 (Search, mode constructor on Tools.Basic): of the 10 unsplit classes, 9 have exactly one constructor
  and none uses a primary constructor; `CoreRefactoringTools` (4 tools) has two.

- 2026-11-27, D-pipeline (owner): replaces the member-by-member rebuild with the rename-and-copy pipeline in "Decision". Origin: owner
  review of this draft ("a series of renames and moves"). Grounded by read: in the existing pairs the Tools method forwards to an Impl
  method (`RefactoringStructuralTools.cs:64`, `_impl.Member(...)`), and `RefactoringStructuralImpl.cs` has no `McpServerTool` or
  `Description(` text, so the copy strips the Tools-only attributes. Supersedes: Q3 = B (the D-Q3 fallback A is taken: the source
  constructs the target and passes its own constructor parameters, signature unchanged); Q7 (no DI line, so the Tools.Basic-only
  restriction is lifted; DI conversion is a separate step); Q9 and plan Step 1 (no extraction from `MoveMember`, which stays untouched);
  Q18 (constructor is copied, not generated); Q19 (no field-duplication analysis; shared state is a reference check after pruning); Q20
  (callers need no change); the attribute-switch part of Q14 (bodies are replaced in place, attributes stay). Keeps D-engine-name, Q2,
  Q4, Q11, Q13, Q17.
- 2026-11-27, sentinel (owner): the temporary class name is `Source_<8 base36 chars>`, not a fixed suffix; the earlier `FooWrapperRs`
  idea was dropped for collision risk. No `Impl` suffix on method names: the Impl keeps the source method names and parameter lists
  (settles Q5).
- 2026-11-27, warnings direction (owner): where the result is correct but incomplete, the call succeeds and reports a typed warnings
  list instead of refusing; `#if` regions are reported for manual editing; a duplicated companion kept for a staying caller is marked
  `[Obsolete]` so the compiler keeps warning. Bears on Q8 (`errorPolicy`) and Q12 (result shape), which stay open and now assume a
  warnings list.

- 2026-11-27, Q22 (investigation, explore-tier2): no existing engine entry point composes on a fork. Every route reads
  `GetSolutionAsync(ReadSource.Committed)` and returns text or writes; the primitives underneath (`Renamer.RenameSymbolAsync`,
  `SymbolFinder`, `ValidationEngine.ValidateChangesAgainstBaselineAsync`) already take a `Solution`. Evidence: rename
  `BasicRefactoringEngine.cs:1619-1672` (Renamer at 1647); new-file text `MemberRefactoringEngine.cs:4336-4395`; forwarder
  `MoveMemberTextEdits.cs:230-246, 258-297`; dead-code core `DeadCodeEngine.cs:19-68`; gate and write `ValidateAndApplyHelper.cs:80`,
  `ValidationEngine.cs:137-206`. The engine `RenameSymbolAsync` never renames files; the tool `RenameSymbol` does
  (`RefactoringSignatureImpl.cs` ~160-200). The server has no staging layer: the chokepoint compiles a private fork, writes to disk and
  folds into the in-memory solution (`PersistentWorkspaceManager.ApplyProposedChangesCoreAsync`), and `ReadSource.IncludeStaged` is a
  placeholder identical to `Committed`. Not checked: exact lines of `TypeFileRename.FindMatchingFiles` and the `preValidatedAgainst`
  skip; whether `Renamer` rewrites `cref` with comment renaming off; the write chokepoint's handling of a new path key.
- 2026-11-27, Q22 = A (owner): D-Q22 Option A, a fork local to the call: the engine chains immutable `Solution` values and returns
  texts; the tool layer gates and writes once. Rejected: committing each step through the chokepoint (`validateChanges: false` exists,
  but each step would take the write lock, add its own `changeId` and blob, need a call-scoped transaction to restore pre-images on
  failure, and could not dry-run) and a server-level staged layer (`ReadSource.IncludeStaged`; far larger, touches the write path and
  peer sessions). Fallback if the rename round-trip slice fails: token-binding rewrite of the copy with no renames (the target text
  comes from replacing source identifier tokens, the prune is computed on the committed solution).

- 2026-11-27, Q1 = A (owner): D-Q1 the tool is `ExtractClassWithForwarders`. Rejected: `ExtractClass` (the IDE refactoring that leaves no
  forwarders), `SplitClass` (hides forwarders and the copy-whole-class behaviour).
- 2026-11-27, Q8 = B (owner): D-Q8 `errorPolicy` enum, default `rejectAll`, plus `keepValid` (see "Decision"). Rejected: no parameter;
  `keepValid` always (a typo silently gives a partial extraction).
- 2026-11-27, Q12 = A (owner): D-Q12 new typed `ExtractionWarning` list beside `AppliedChangeSummary`. The owner asked for an existing
  DTO to be checked first; none fits (`SkippedCallSite`, `ItemFailure`, `Finding`, `DocumentEditResult.Warnings`, `OperationSummary`
  evaluated; see the NEW-DTO block in "Decision"). Rejected: `SkippedCallSite` for `#if` sites plus string notes (untyped companions
  and left-behind members).
- 2026-11-27, Q21 = A (owner): D-Q21 a source companion kept for a staying member while the Impl also holds a copy is marked
  `[Obsolete("Duplicated in <Target>; move or remove the staying callers")]`. No visibility change to the Impl copy. Rejected: `Use
  <Target>.X instead` (needs the Impl copy internal); no `[Obsolete]`. CS0618 warnings from this are expected until the staying callers
  are fixed.
- 2026-11-27, Q24 (new, owner) = A: D-Q24 a non-readonly or static field still referenced by both classes after pruning refuses the call
  with a typed reason naming the field and both classes. Rejected: warn and proceed (silent behaviour change). Splits the shared-state
  part out of Q8.

- 2026-11-28, grounding (phase 2, explore-tier2): corrections applied above. `BuildNewClassFileText` is in `MoveMemberTextEdits.cs:373`,
  not `MemberRefactoringEngine`. `BuildForwarder` (`MoveMemberTextEdits.cs:258`) emits a new member without attributes. `ExtractMembers`
  (`Tools.Advanced`) is interface or partial extraction only; the shape precedent is `MoveMember` keepDelegator on `CoreRefactoringTools`.
  Q46 (`plan_roadmap_layering_and_project_splits.md:55`): single-flavor engine code stays in its flavor. Reuse candidates: `RenameLifter.cs:134`
  (Solution-in `Renamer`), `MoveSetEdgeAnalyzer.cs:105` (`AddDocument`). `ValidateAndApplyAsync` (`ValidateAndApplyHelper.cs:80`) is the single
  gate; `preValidatedAgainst` stays unused (the fork is not validated separately). Sizes: `CoreRefactoringTools.cs` 762 lines,
  `BasicRefactoringEngine.cs` 3043, `MemberRefactoringEngine.cs` 6120 (untouched). Blast radius: `BasicRefactoringEngine.RenameSymbolAsync` 1
  production caller (untouched); `DeadCodeEngine.FindUnusedPrivateMembersAsync` 0 production callers, 10 test callers (untouched).
  Registration is wider than Q13 listed: also the ToolSurface goldens (`Tests.Harness/ToolSurfaceGolden.cs`), the claude-lean schema budget
  check and the `ToolsetControlTools.cs:26` wording; `CoreRefactoringTools` is already registered (`ToolClassRegistry.cs:101`, `:76`), so no
  class registration. Overlap: no plan IN PROGRESS or APPROVED has the touched files as subject; `plan_error_codes_follow_cause` and
  `plan_unknown_parameter_rejection_reduction` are IN PROGRESS and mention the area (bodies not read for conflicts).
- 2026-11-28, Q25 = A (owner): D-Q25 the prune is a new Engines.Basic reference count; `DeadCodeEngine` untouched. Rejected: shared
  Engines.Core core that `DeadCodeEngine` also calls (rewrites an Advanced engine with heavier-fixture tests, for no production gain).
- 2026-11-28, Q26 = A (owner): D-Q26 `ExtractionRefusedException : ToolException` with an `ExtractionRefusalReason` enum, `ErrorCode`
  `TargetIneligible`. Rejected: the sealed message-only `ToolTargetIneligibleException` (reasons untestable without text asserts, checklist
  item 11).
- 2026-11-28, Q27 = A (owner): D-Q27 new `ExtractClassWithForwardersResult` in Tools.Basic holding `AppliedChangeSummary` and the warnings.
  Rejected: a nullable warnings list on `AppliedChangeSummary` (Common, shared by many tools).
- 2026-11-28, design review (phase 5, checklist 1-7): item 1 failed once (a tuple return on `PruneAsync`; fixed: it returns a `Solution`
  only, the engine returns the named `MemberExtractionResult`); items 6 raised Q26 and Q27, both settled; items 2-5 pass (one enum per
  value set, reuse listed in "Engine surface", nothing added to `Common`, `MemberRefactoringEngine` or `BasicRefactoringEngine`, new
  code has no callers). Item 7, simplest version: copy the whole class and forward the listed methods, with no pruning, no `errorPolicy`
  and no warnings, leaving dead members for IDE cleanup. Kept because pruning replaces companion analysis and `errorPolicy` was an owner
  request; no enabling refactor needed.
- 2026-11-28, migration-first constructor (plan-writer): the `CoreRefactoringTools` DI constructor gets an optional trailing
  `MemberExtractionEngine? extractionEngine = null` that falls back to `new MemberExtractionEngine(workspaceManager)`, so no test
  construction site (`TestTools.cs:117`, 2 direct, the parameterless one in `TestPlacementRatchetTests.cs:146`) changes in this plan.

- 2026-11-28, readiness review round 1 (phase 8, explore-tier2 sonnet): NOT READY, 8 blocking items, all fixed in the plan text without a
  new owner decision: Step 16 constructor claim corrected (the convenience constructor assigns every field); `RenameLifter.cs:134` is not
  reusable (call `Renamer` directly) and `DiffAsync` gained `solutionRoot`; Steps 11 and 12 use the `MemberRefactoringNotFound` factories
  (missing-target-kind ratchet) and `DocumentLookup.RequireDocument`; Step 7 parses the `BuildForwarder` text and `ForwardMethodsAsync`
  gained `eol`; `errorPolicy` members are lowercase (`rejectAll`, `keepValid`, precedent `MoveMemberOldMember`); the refusal reason now
  reaches the wire through `StructuredDetail` and a third NEW-DTO `ExtractionRefusalDetail` (design change inside D-Q26, owner may veto);
  Steps 16-20 are one commit unit (registration tests red between); Steps 4, 5, 7, 11, 13, 15 marked implementer-senior, Step 14 split
  (14b); Step 20 and the test table name every test; five missing behaviours got tests (overloads and constructor shapes, class not
  found, tool pass-through, gate failure writes nothing). Known limit, not pre-checked: a moved method that uses `this` as the source type
  fails the compile gate (atomic, nothing written; asserted by `Tool_GateFailure_WritesNothing`).

- 2026-11-28, Readiness (plan-design): independent review clean at 8b0fd436 (round 3 of the explore-tier2 sonnet reviewer; the findings of
  rounds 1 and 2 are fixed, see the round 1 entry). Owner approved the plan on 2026-11-28, including the third NEW-DTO
  `ExtractionRefusalDetail` and the stricter shared-state rule (Q29).

- 2026-11-28, Run setup (owner, implement-plan session 55d7c3f6): Batched mode, five batches (A: Steps 1-3, B: 4-10, C: 11-14b,
  D: 15-20, E: 21); owner away during the run, so mid-run decisions (for example Step 8's forwarder-or-refuse choice) are deferred to
  the tracker with a recommendation. Staleness check: no commit since 8b0fd436 besides the approval commit 085be63f; the two IN PROGRESS
  plans in "Execution rules" are paused and do not touch Step 1's files (re-check before Step 16).

- 2026-11-28, Step 21 LIVE outcome (session 55d7c3f6): **Failure** (gate failure, nothing written), elapsed 37 s. Server served
  704fcaf7; the tool surfaced after the restart without a reconnect. Call: `NamedArgumentsTools.cs`, class `NamedArgumentsTools`,
  `methodNames: [NamedArgumentsTool]`, target `NamedArgumentsImpl`, dry run. Error: `CS1503 at NamedArgumentsTools.cs:26: Argument 4:
  cannot convert from 'ILogger<NamedArgumentsTools>' to 'ILogger<NamedArgumentsImpl>'` on
  `_namedArgumentsImpl = new NamedArgumentsImpl(engine, validationEngine, workspaceManager, logger);`. Cause: Step 4's blanket sentinel
  replace (`ExtractionSolutionOps.AddImplDocumentAsync`) also retypes the `ILogger<Source>` constructor parameter and field of the copy,
  while the source still passes its own `ILogger<Source>`. Every `*Tools` class takes `ILogger<Self>`, so the success criterion is not
  met until Step 22 lands. Second finding: the `methodNames` description promises overload signatures (`"Save(int)"`, copied from
  `MoveMember`), but the engine takes plain names and forwards every overload. Both have `// TODO` markers and INBOX lines.

- 2026-11-28, Step 21 gate failure (owner): option A. Inside generic type arguments of field and constructor parameter types the Impl
  keeps the source class name (`ILogger<NamedArgumentsTools>`); every other sentinel occurrence becomes the target name. Step 22.

- 2026-11-28, Step 22 LIVE outcome: **Ideal**. Dry run on `NamedArgumentsTools` at 18aeb19b validated in 38 s; changed files exactly
  `NamedArgumentsTools.cs` and `NamedArgumentsImpl.cs`; constructor signature unchanged; no warnings. Cosmetic follow-ups (INBOX,
  `// TODO Impl copy cosmetics`): `[Produces]` kept on the Impl method, doubled indent on its attribute and signature lines, an unused
  `using System.ComponentModel;`. Applying the change to `NamedArgumentsTools` stays a separate owner decision.

## Current design (after round 2)

- Built: new class `MemberExtractionEngine` (Engines.Basic) composing the pipeline in "Decision"; the tool is a new method on
  `CoreRefactoringTools`, exposed on demand in toolset `moveExtract` (D-Q2). `MoveMember` and `MemberRefactoringEngine` are not touched.
- One plan; the pipeline is the first slice. Slice 1 proves the rename-and-back round trip on a fork (Q22 = A: pure engine over
  immutable solutions, one gate and one write in the tool layer; the server is not touched).
- Source keeps its constructor signature and public surface; it constructs the Impl itself. No DI registration, no call-site rewrites.
- Listed members: methods only (D-Q11). Source classes: not static, no primary constructor, one instance constructor (D-Q4); any project
  in the solution, target file beside the source.
- Left out: new tool class, other-project target, properties and nested types as listed members, several or primary constructors,
  conversion to the DI-injected Impl shape.
- Exceptions: none so far.
- Tool `ExtractClassWithForwarders` (D-Q1); `errorPolicy` `rejectAll` / `keepValid` (D-Q8); typed `ExtractionWarning` list (D-Q12);
  `[Obsolete]` duplication note on kept companions (D-Q21); shared mutable or static state refuses (D-Q24).
- Still open: no owner question; Q6, Q14-Q16, Q23, Q28, Q29 (implementer defaults) are spelled out in the steps.

## Execution rules

- At most two implementing agents at once (the pairs below, under the `dispatch-implementer` skill's concurrent-agent rule); `Build` and
  `RunTest` calls are staggered, one at a time (they share `bin/`/`obj/`). Implementers run `Build` only; the dispatcher runs the named tests after
  each step. The test baseline is 0 failures.
- Every call that creates a type carries `NEW-DTO:` (blocks in "Decision") or `DTO-EXEMPT: <why>` (enums, the exception, the static class)
  in its `reason`.
- Contract skeleton first (Step 1); stubs are `throw new NotImplementedException(); // TODO implement (Step n)`; Step 21 finds none left.
- New code lives in `RoslynSentinel.Engines.Basic` (new files) and `RoslynSentinel.Tools.Basic`. No new code in `Common` (the two one-line table entries in `ErrorPolicyIntentTable.cs` and `ToolsetCatalog.cs` are required data, not
  logic); nothing is added to
  `MemberRefactoringEngine`, `BasicRefactoringEngine` or `DeadCodeEngine`. Do not route through `MoveMember` routes or the instance
  `ValidationEngine.ValidateChangesWithCandidateAsync` (see "Engine surface").
- A new `[McpServerTool]` method on an existing class needs a server restart and an MCP reconnect before the LIVE step; the tool is on
  demand (toolset `moveExtract`), so also call `McpToolsetControl` to enable it.
- Steps 1-15, 17 and 18 add members with no callers or only tests (text-neutral); Steps 16, 19, 20 make the tool visible (behaviour-changing). Steps 16-20, including Step 18 (it needs Step 16's code), form one commit
  unit: the registration tests are red from Step 16 until Step 20, so the dispatcher commits only after Step 20 is green and runs those
  tests only then. Step 17 may commit alone.
  Plans IN PROGRESS that mention the area (`plan_error_codes_follow_cause`, `plan_unknown_parameter_rejection_reduction`): the dispatcher
  checks their status and the touched files before Step 1 and before Step 16.

## Tests and measurement

All tests are in-process on `InMemoryWorkspace` (`RoslynSentinel.Tests/Fakes/InMemoryWorkspace.cs`; `FakeWorkspaceManager`, no
`PersistentWorkspaceManager`, no out-of-process work). Engine tests live in `RoslynSentinel.Tests.Basic` (`Engines.Basic` grants
`InternalsVisibleTo`); tool tests in `RoslynSentinel.Tests.Tools.Basic` (`TestTools.CoreRefactoringTools(workspace.Manager)`). Asserts are
structured fields (enum, count, symbol, compilation diagnostics), never text.

| Test (class.method) | Covers | Asserts and pass criterion | Step |
| --- | --- | --- | --- |
| `MemberExtractionRenameTests.RenameRoundTrip_ProducesEmptyDiff` | rename to the sentinel and back | S1 compiles with zero errors and has a type named the sentinel; `DiffAsync(S0, S5, root, ct).Count == 0` | 3 |
| `MemberExtractionRenameTests.Sentinel_IsValidIdentifierAndAvoidsTakenNames` | sentinel generator | `SyntaxFacts.IsValidIdentifier` true; not in the taken set; two calls differ | 3 |
| `MemberExtractionImplCopyTests.ImplCopy_StripsToolsAttributesAndRenamesSelfReferences` | copy | no `McpServer*`/`Description` attribute on class, methods, parameters; constructor, `typeof`, `nameof`, `cref` use the target name; Impl compiles | 6 |
| `MemberExtractionImplCopyTests.ImplCopy_KeepsOnlyMembersReachableFromListedMethods` | trim | non-listed unreferenced members absent; helper, constant, fields used by the listed method present; constructors kept | 6 |
| `MemberExtractionImplCopyTests.ImplCopy_WorksWithFileScopedAndBlockNamespaces` | copy, both namespace forms | for a source in a file-scoped namespace and for one in a block namespace, the Impl file keeps the same namespace form and compiles | 6 |
| `MemberExtractionForwarderTests.Forwarders_KeepAttributesAndSignature_DropAsync` | in-place forwarders | attributes kept; `async` modifier gone; parameters and return type equal; constructor parameter list equal; `_impl` field and assignment present | 8 |
| `MemberExtractionForwarderTests.Forwarders_HandleOverloadsStaticCtorShapesAndRefParameters` | forwarder edge shapes | every overload of a listed name forwarded; a static method forwards to the target type; each constructor shape (block, expression-bodied, none) gets the `_impl` assignment; a generic method and a method with `ref`, `out` and `in` parameters compile after forwarding | 8 |
| `MemberExtractionPruneTests.Prune_RemovesOnlyMembersUnreferencedByThisCall` | prune | members used only by forwarded bodies removed (with constructor assignments); pre-existing dead member kept; member used by a staying method kept | 10 |
| `MemberExtractionEngineTests.Extract_NamedArgumentsShape_EndToEnd` | one method, four fields, one helper, one constant | changed keys are exactly {source, Impl}; compilation of the result has zero errors; source constructor signature unchanged; the Impl method has one caller (the forwarder); warnings empty | 14 |
| `MemberExtractionRefusalTests.Refusals_CarryTypedReason` | class and member shape refusals | each of `StaticSource`, `PrimaryConstructor`, `SeveralConstructors`, `UnsupportedSourceShape`, `TargetAlreadyExists`, `ListedMemberNotMethod`, `UnsupportedMethodShape` throws `ExtractionRefusedException` with that `Reason` and `ErrorCode == TargetIneligible` | 14b |
| `MemberExtractionRefusalTests.Extract_ClassNotFound_ThrowsNotFoundWithMissingTargetKind` | missing class | throws `ToolNotFoundException` carrying the class missing-target kind | 14b |
| `MemberExtractionEngineTests.ErrorPolicy_RejectAllVsKeepValid` | D-Q8 | `rejectAll` throws; `keepValid` extracts the valid method and returns a `LeftBehindMember` warning naming the other; a missing name throws `ToolNotFoundException` under both | 14 |
| `MemberExtractionWarningTests.SharedCompanion_WarnsAndMarksObsolete` | D-Q21 | `DuplicatedCompanion` warning; source member carries `ObsoleteAttribute`; Impl copy has none | 17 |
| `MemberExtractionWarningTests.SharedMutableField_RefusesWithTypedReason` | D-Q24 | `SharedMutableState` for a mutable field, a static field and a readonly field with a `new` initializer; a readonly field assigned from a constructor parameter and a `const` pass | 17 |
| `MemberExtractionWarningTests.HashIfRegion_ReportedAsWarning` | `#if` regions | `HashIfRegion` warning with the file and the directive line | 17 |
| `ExtractClassWithForwardersToolTests.Tool_DryRunWritesNothing_RunWritesBoth` | tool level | dry run: `ReadText` of both paths unchanged and a diff returned; run: Impl file exists and source changed | 18 |
| `ExtractClassWithForwardersToolTests.Tool_RefusalMapsToTargetIneligibleCode` | refusal at the tool boundary | `ResultError.ErrorCode == ToolErrorCode.TargetIneligible` and `StructuredDetail` holds an `ExtractionRefusalDetail` whose `Reason` equals the thrown reason | 18 |
| `ExtractClassWithForwardersToolTests.Tool_PassesWarningsAndErrorPolicyThrough` | tool pass-through of D-Q8 and D-Q12 | a `keepValid` call with one valid and one ineligible method: `Warnings` holds a `LeftBehindMember` entry naming the ineligible one; `Applied` lists the changed files | 18 |
| `ExtractClassWithForwardersToolTests.Tool_GateFailure_WritesNothing` | all-or-nothing | fixture: the moved method passes `this` to a method on a separate class that takes the source class, so the Impl copy does not compile (a helper inside the same class would be retyped by the sentinel replace and compile); the result is an error, no Impl file exists and `ReadText` of the source is unchanged | 18 |

Existing tests that cover registration, run by the dispatcher after Step 20 (Steps 16-20 are one commit unit; `ErrorPolicyIntentTableTests` may run after Step 16): `ErrorPolicyIntentTableTests`
(`EveryDeclaredTool_HasATableEntry`, `TableNamesNoToolThatIsNotDeclared`), `ErrorPolicyKindRatchetTests` (also after Step 1, for the new
exception), `ClaudeLeanModeTests.Claude_Mode_StillExposesItsPreExistingToolSet`, `ArchitectureDocFreshnessTests`, the ToolSurface golden test
and the claude-lean schema budget test.

Baseline: none (not a hot path). Measurement: one LIVE dry run on the real `NamedArgumentsTools` (Step 21). Outcome classes: Ideal (gate
passes; changed files are exactly `NamedArgumentsTools.cs` and the new Impl file; constructor signature unchanged; no warnings), Limit (a
typed refusal: record the reason and file an INBOX line), Failure (unexpected error, gate failure or wrong diff). Elapsed time is recorded
(two solution-wide renames); informational, over 60 seconds opens a TODO.

## Steps

Lanes: `implementer` (depth tier 1: 3 files, 15 edits, 1 acceptance), `implementer-senior` where noted, `test-writer` for test steps.
Paths are relative to the repo root. Engine project folder: `RoslynSentinel.Engines.Basic/`.

### Step 1 - Contract skeleton
- Files: `RoslynSentinel.Engines.Basic/MemberExtractionTypes.cs` (new), `RoslynSentinel.Engines.Basic/MemberExtractionEngine.cs` (new),
  `RoslynSentinel.Engines.Basic/ExtractionSolutionOps.cs` (new)
- Depends on: none
- Effect: text-neutral (no callers)
- Change: three `CreateFile` calls, definitions before users, each compile-green. `MemberExtractionTypes.cs` (namespace
  `RoslynSentinel.Engines.Basic`): enums `ExtractionErrorPolicy { rejectAll, keepValid }` (lowercase members like `MoveMemberOldMember.keepDelegator`: the wire value is the member name), `ExtractionWarningKind { HashIfRegion,
  DuplicatedCompanion, LeftBehindMember }`, `ExtractionRefusalReason { StaticSource, PrimaryConstructor, SeveralConstructors,
  ListedMemberNotMethod, SharedMutableState, UnsupportedMethodShape, UnsupportedSourceShape, TargetAlreadyExists }`, each with
  `[JsonConverter(typeof(JsonStringEnumConverter))]` as in `RoslynSentinel.Common/OperationOutcome.cs`; `public record
  ExtractionWarning(ExtractionWarningKind Kind, string MemberName, FilePathWrapper FilePath, int Line, string Detail)`; `public record
  MemberExtractionResult(DocumentChangeSet Changes, IReadOnlyList<ExtractionWarning> Warnings)`; `public sealed class
  ExtractionRefusedException : ToolException` (mirror `ToolTargetIneligibleException`, `RoslynSentinel.Common/ToolException.cs:214`):
  constructor `(ExtractionRefusalReason reason, string detail)`, property `Reason`, `ErrorCode => ToolErrorCode.TargetIneligible`, message
  from one `switch` in a private static `MessageFor(reason, detail)` (implemented, not a stub). It also overrides `StructuredDetail` (`IReadOnlyList<object>?`, `ToolException.cs:28`) to
  return one `public sealed record ExtractionRefusalDetail(ExtractionRefusalReason Reason, string Detail)`, defined in this file, so the reason reaches
  the wire through `ToolErrorMapper.ToResultError`. The file needs `using System.Text.Json.Serialization;`. `MemberExtractionEngine.cs`: `public class
  MemberExtractionEngine` with constructor `(IWorkspaceManager workspaceManager)` and `public Task<MemberExtractionResult>
  ExtractAsync(FilePathWrapper filePath, string className, IReadOnlyList<string> methodNames, string targetClassName,
  ExtractionErrorPolicy errorPolicy, CancellationToken cancellationToken = default)` (stub). `ExtractionSolutionOps.cs`: `internal static
  class ExtractionSolutionOps` with these final signatures (stubs): `string NewSentinelName(string typeName, IReadOnlySet<string>
  takenNames)`; `Task<Solution> RenameTypeAsync(Solution solution, INamedTypeSymbol type, string newName, CancellationToken
  cancellationToken)`; `Task<DocumentChangeSet> DiffAsync(Solution original, Solution changed, string? solutionRoot, CancellationToken cancellationToken)`;
  `Task<Solution> AddImplDocumentAsync(Solution solution, DocumentId sourceDocument, string sentinelName, string targetClassName,
  IReadOnlyList<string> rootMethodNames, CancellationToken cancellationToken)`; `Task<Solution> ForwardMethodsAsync(Solution solution,
  DocumentId sourceDocument, string sentinelName, IReadOnlyList<string> methodNames, string targetClassName, string implFieldName, string eol,
  CancellationToken cancellationToken)`; `Task<IReadOnlySet<string>> FindUnreferencedMembersAsync(Solution solution,
  IReadOnlyList<DocumentId> documents, CancellationToken cancellationToken)` (documentation-comment ids); `Task<Solution>
  PruneAsync(Solution solution, IReadOnlyList<DocumentId> documents, IReadOnlySet<string> preexistingUnreferenced, CancellationToken
  cancellationToken)`; and `internal static readonly IReadOnlySet<string> ToolsOnlyAttributeNames` = `McpServerToolType`,
  `McpServerTool`, `Description` (matching also the `Attribute`-suffixed forms is the matcher's job, Step 4). Use the NEW-DTO blocks and
  DTO-EXEMPT lines from "Decision" and "Execution rules" in each call's `reason`.
- Done when: `Build` 0 errors. Dispatcher checks: `Search(mode: text, query: "TODO implement (Step")` over the three files shows only stubs; the dispatcher
  runs `ErrorPolicyKindRatchetTests` and it passes with the new exception.
- Effort: S (lane implementer)
- Done: 505b987d

### Step 2 - Rename core, sentinel generator, diff
- Files: `RoslynSentinel.Engines.Basic/ExtractionSolutionOps.cs`
- Depends on: Step 1
- Effect: text-neutral
- Change: implement `NewSentinelName` (`<typeName>_` plus 8 characters from `[0-9a-z]` drawn with `RandomNumberGenerator`, repeated until
  not in `takenNames`), `RenameTypeAsync` (call `Renamer.RenameSymbolAsync` directly; `Engines.Basic/RenameLifter.cs:134` is an inline loop inside `PlanAsync`, not reusable;
  with `RenameInComments = false` and `RenameInStrings = false`, as
  `BasicRefactoringEngine.RenameSymbolAsync` at `BasicRefactoringEngine.cs:1636-1647` does; it must not rename files) and `DiffAsync`
  (for each changed document and each added document, key `new FilePathWrapper(document.FilePath, solutionRoot)` as
  `BasicRefactoringEngine.cs:1636-1672` does when it builds its `DocumentChangeSet`, value the full new text; a removed document throws
  `InvalidOperationException`).
- Done when: `Build` 0 errors
- Effort: S (lane implementer)
- Done: 27360183, f98138ba (DiffAsync skips documents whose text is unchanged: Roslyn `GetChanges` reports a text-identical rename
  round trip as changed)

### Step 3 - Tests for Step 2
- Files: `RoslynSentinel.Tests.Basic/MemberExtractionRenameTests.cs` (new)
- Depends on: Step 2
- Pairs with: Step 4 (disjoint files)
- Effect: text-neutral
- Change: `RenameRoundTrip_ProducesEmptyDiff` (fixture: a class `Foo` with a constructor, `typeof(Foo)`, `nameof(Foo)`, a `cref`, plus a
  second file that calls `new Foo()`; get S0 from `InMemoryWorkspace.Manager`, rename to a generated sentinel and back) and
  `Sentinel_IsValidIdentifierAndAvoidsTakenNames`, as in the test table.
- Done when: `Build` 0 errors; the dispatcher runs `MemberExtractionRenameTests` and both pass
- Effort: S (lane test-writer)
- Done: e981d549

### Step 4 - Impl copy: copy, rename, strip attributes
- Files: `RoslynSentinel.Engines.Basic/ExtractionSolutionOps.cs`
- Depends on: Step 2 (same file)
- Pairs with: Step 3
- Effect: text-neutral
- Change: implement `AddImplDocumentAsync` without the trim: from the sentinel class in `sourceDocument`, build a file with all the
  compilation unit's `using` directives, the same namespace form (file-scoped or block) and the class declaration with every occurrence
  of the sentinel text replaced by `targetClassName` (a plain string replace is safe: the sentinel is unique); remove attribute lists
  whose name (last segment, with or without the `Attribute` suffix) is in `ToolsOnlyAttributeNames` from the class, its methods and
  their parameters; keep all members for now. Add the document to the source project in the source file's directory as
  `<targetClassName>.cs` (it must lie under a project folder; other types in the source file are not copied). If the target file path
  already exists, throw `InvalidOperationException` (the engine's pre-check in Step 11 is the one place that throws `TargetAlreadyExists`).
- Done when: `Build` 0 errors
- Effort: M (lane implementer-senior; usings, both namespace forms, attribute strip at three levels)
- Done: 7ff43e74 (one senior unit with Step 5; the file shell is built locally because `BuildNewClassFileText` always writes `public class`)

### Step 5 - Impl copy: reachability trim
- Files: `RoslynSentinel.Engines.Basic/ExtractionSolutionOps.cs`
- Depends on: Step 4
- Effect: text-neutral
- Change: extend `AddImplDocumentAsync` with the trim. Roots are the methods named in `rootMethodNames` (all overloads of each name) plus
  every constructor. Keep the closure over S1 semantics: every member of the same class referenced from a kept member's body,
  expression body, field initializer or attributes. A field referenced only by assignment statements inside constructors does not count
  as referenced: remove the field and those assignment statements (constructor parameters stay). Remove every other member (non-listed
  methods, properties, events, nested types).
- Done when: `Build` 0 errors
- Effort: M (lane implementer-senior; semantic reachability closure)
- Done: 7ff43e74 (with Step 4)

### Step 6 - Tests for Steps 4 and 5
- Files: `RoslynSentinel.Tests.Basic/MemberExtractionImplCopyTests.cs` (new)
- Depends on: Step 5
- Pairs with: Step 7 (disjoint files)
- Effect: text-neutral
- Change: `ImplCopy_StripsToolsAttributesAndRenamesSelfReferences`, `ImplCopy_KeepsOnlyMembersReachableFromListedMethods` and `ImplCopy_WorksWithFileScopedAndBlockNamespaces`, as in the test
  table. Fixture: a `[McpServerToolType]` class with one `[McpServerTool]` method taking a `[Description]` parameter, four fields assigned
  in the constructor, a private helper and a constant used by the method, plus one non-listed public method.
- Done when: `Build` 0 errors; the dispatcher runs `MemberExtractionImplCopyTests` and all three pass
- Effort: S (lane test-writer)
- Done: 0cf03397

### Step 7 - Forwarders, field and constructor line
- Files: `RoslynSentinel.Engines.Basic/ExtractionSolutionOps.cs`
- Depends on: Step 5 (same file)
- Pairs with: Step 6
- Effect: text-neutral
- Change: implement `ForwardMethodsAsync` on the sentinel class: for each method named in `methodNames` (all overloads) replace the body
  with an expression body, keeping attributes, doc comments and signature and removing an `async` modifier. The expression comes from
  `MoveMemberTextEdits.BuildForwarder(method, qualifiedReceiver: implFieldName, deprecated: false, targetDisplayName: targetClassName,
  eol)` parsed with `SyntaxFactory.ParseMemberDeclaration`, taking only its `ExpressionBody` (`eol` is the new `eol` parameter; the engine gets it
  from `IEolResolver`, which `IWorkspaceManager` includes; for a `static` method the receiver is `targetClassName`; an `async void` or
  `async Task` method simply loses `async`). Insert `private readonly
  <targetClassName> <implFieldName>;` after the last existing field (or at the class start) and, as the last statement of the single
  instance constructor, `<implFieldName> = new <targetClassName>(<the constructor's parameter names in order>);` (an expression-bodied
  constructor becomes a block; a class with no explicit instance constructor gets a field initializer `= new <targetClassName>()`).
- Done when: `Build` 0 errors
- Effort: M (lane implementer-senior; three constructor shapes, parsing the `BuildForwarder` text)
- Done: e5fef375 (`BuildForwarder` unchanged)

### Step 8 - Tests for Step 7
- Files: `RoslynSentinel.Tests.Basic/MemberExtractionForwarderTests.cs` (new)
- Depends on: Step 7
- Pairs with: Step 9 (disjoint files)
- Effect: text-neutral
- Change: `Forwarders_KeepAttributesAndSignature_DropAsync` and `Forwarders_HandleOverloadsStaticCtorShapesAndRefParameters`, as in the test table (the first with an `async Task<string>` method and a `void`
  method).
- Done when: `Build` 0 errors; the dispatcher runs `MemberExtractionForwarderTests` and both pass (if the generic or `ref`/`out`/`in` case fails because `BuildForwarder` cannot forward it, the dispatcher decides between fixing the forwarder and adding an `UnsupportedMethodShape` check in Step 12)
- Effort: S (lane test-writer)
- Done: c1df45ba (generic and `ref`/`out`/`in` shapes forward and compile; Step 12 needs no extra `UnsupportedMethodShape` case)

### Step 9 - Prune
- Files: `RoslynSentinel.Engines.Basic/ExtractionSolutionOps.cs`
- Depends on: Step 7 (same file)
- Pairs with: Step 8
- Effect: text-neutral
- Change: implement `FindUnreferencedMembersAsync`: for each class in the given documents, the private members (explicit `private` or no
  accessibility modifier) that are fields, constants, methods or properties, excluding overrides, interface implementations and members
  with any attribute; a member is unreferenced when `SymbolFinder.FindReferencesAsync` finds no reference location outside its own
  declaration, not counting a field's assignment statements inside constructors of the same class; return documentation-comment ids.
  Implement `PruneAsync`: loop { compute the unreferenced set; candidates are that set minus `preexistingUnreferenced`; remove their
  declarations and the constructor assignment statements of removed fields; stop when no candidate is left }. The baseline is computed
  by the engine on S1 (sentinel names appear in both ids).
- Done when: `Build` 0 errors
- Effort: M (lane implementer-senior; the fixpoint and the reference rule)
- Done: b86cfbd4; ratchet baseline entries for the new code fff67527

### Step 10 - Tests for Step 9
- Files: `RoslynSentinel.Tests.Basic/MemberExtractionPruneTests.cs` (new)
- Depends on: Step 9
- Pairs with: Step 11 (disjoint files)
- Effect: text-neutral
- Change: `Prune_RemovesOnlyMembersUnreferencedByThisCall`, as in the test table. Build the post-forward solution with
  `ForwardMethodsAsync` first (arguments: the fixture text's end-of-line string as `eol`, field name `_impl`).
- Done when: `Build` 0 errors; the dispatcher runs `MemberExtractionPruneTests` and it passes
- Effort: S (lane test-writer)
- Done: 58ff55f8

### Step 11 - Engine: pipeline and class-shape refusals
- Files: `RoslynSentinel.Engines.Basic/MemberExtractionEngine.cs`
- Depends on: Steps 2, 5, 7, 9
- Pairs with: Step 10
- Effect: text-neutral
- Change: implement `ExtractAsync`: get S0 with `_workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken)`
  (`IWorkspaceManager` includes `IWorkspaceReader`, `Common/IWorkspaceManager.cs:16`); resolve the class by `filePath` and `className`
  (`DocumentLookup.RequireDocument(Solution, FilePathWrapper)` for the file, then the class by name from its semantic model; a missing class
  throws the `ToolNotFoundException` built by `MemberRefactoringNotFound.Class`, `MemberRefactoringNotFound.cs:95`, never a bare throw:
  `ErrorPolicyKindRatchetTests.ToolNotFoundException_InProductionCode_AlwaysCarriesAMissingTargetKind` scans Engines.Basic). Get
  `solutionRoot` from `_workspaceManager.GetSolutionRoot()` and `eol` from `IEolResolver` (implemented by `IWorkspaceManager`). Refuse with `ExtractionRefusedException`:
  `StaticSource` (static class), `PrimaryConstructor`, `SeveralConstructors` (more than one instance constructor),
  `UnsupportedSourceShape` (partial, nested, generic, or a base list), `TargetAlreadyExists`. Then: sentinel = `NewSentinelName(className,
  all type names in S0)`; S1 = `RenameTypeAsync` (class to sentinel); baseline = `FindUnreferencedMembersAsync(S1, [source document])`;
  S2 = `AddImplDocumentAsync`; S3 = `ForwardMethodsAsync` (passing `eol`; field name `_` plus the target name in camel case); S4 = `PruneAsync(S3,
  [source document], baseline)`; S5 = `RenameTypeAsync` (sentinel class, re-resolved by name, back to `className`); return
  `MemberExtractionResult(await DiffAsync(S0, S5, solutionRoot), [])`. All listed methods are roots; eligibility comes in Step 12.
- Done when: `Build` 0 errors
- Effort: M (lane implementer-senior; six solutions, five refusals, helper lookup)
- Done: 7a301773

### Step 12 - Engine: listed-member eligibility and errorPolicy
- Files: `RoslynSentinel.Engines.Basic/MemberExtractionEngine.cs`
- Depends on: Step 11
- Effect: text-neutral
- Change: before the pipeline, check each name in `methodNames`: no member of that name throws the `ToolNotFoundException` built by `MemberRefactoringNotFound.Method` (`MemberRefactoringNotFound.cs:111`; never a bare throw, see Step 11) (listing the
  class's method names; under both policies); a member of that name that is not a method throws/records `ListedMemberNotMethod`; a method
  that is abstract, extern, a partial method without a body, an iterator (contains `yield`) or ref-returning throws/records
  `UnsupportedMethodShape`. `rejectAll`: throw `ExtractionRefusedException` for the first failing member, all failing names in `detail`.
  `keepValid`: failing members are left out of the roots and of `ForwardMethodsAsync`, and each adds an `ExtractionWarning(LeftBehindMember,
  name, file, declaration line, reason)`; if no valid member remains, throw for the first failure.
- Done when: `Build` 0 errors
- Effort: S (lane implementer)
- Done: 772513d3

### Step 13 - Engine: shared-state refusal and duplicated companions
- Files: `RoslynSentinel.Engines.Basic/MemberExtractionEngine.cs`
- Depends on: Step 12
- Pairs with: Step 14 (disjoint files)
- Effect: text-neutral
- Change: on S4 (before the rename back to S5; the `[Obsolete]` edit below is also made on S4), for every field of the source class that also exists by name in the Impl and is referenced (not only by constructor
  assignments) from members of both classes: allowed when `const`, or `readonly` and assigned only from a constructor parameter;
  otherwise throw `ExtractionRefusedException(SharedMutableState, ...)` naming the field and both classes (D-Q24, Q29). For every method or
  constant kept in both classes and still referenced by a staying member of the source: add
  `[Obsolete("Duplicated in <Target>; move or remove the staying callers")]` to the source member (one constant for the message, built
  with the target name) and add an `ExtractionWarning(DuplicatedCompanion, member, file, line, detail)` to the result.
- Done when: `Build` 0 errors
- Effort: M (lane implementer-senior; shared-field analysis and attribute insertion)
- Done: 75743531

### Step 14 - Tests for Steps 11 and 12
- Files: `RoslynSentinel.Tests.Basic/MemberExtractionEngineTests.cs` (new)
- Depends on: Step 12
- Pairs with: Step 13
- Effect: text-neutral
- Change: `Extract_NamedArgumentsShape_EndToEnd` and
  `ErrorPolicy_RejectAllVsKeepValid`, as in the test table. The end-to-end fixture mirrors `NamedArgumentsTools`: one `[McpServerTool]`
  method, four private fields assigned in the constructor, one private helper, one constant, plus a caller file; assert the result
  compilation has zero errors by applying `Changes` to a copy of the solution.
- Done when: `Build` 0 errors; the dispatcher runs `MemberExtractionEngineTests` after Step 13 has landed (the end-to-end test covers the whole engine) and both pass
- Effort: M (lane test-writer)
- Done: 3a02d49a

### Step 14b - Refusal tests
- Files: `RoslynSentinel.Tests.Basic/MemberExtractionRefusalTests.cs` (new)
- Depends on: Step 12 (runs after Step 13 has landed, like Step 14)
- Pairs with: none (runs alone)
- Effect: text-neutral
- Change: `Refusals_CarryTypedReason` (the seven reasons of Steps 11 and 12, one fixture each) and
  `Extract_ClassNotFound_ThrowsNotFoundWithMissingTargetKind`, as in the test table.
- Done when: `Build` 0 errors; the dispatcher runs `MemberExtractionRefusalTests` and both pass
- Effort: S (lane test-writer)
- Done: ca80c255; ratchet fix bafc9a25 (`LocateSourceClassAsync` uses `NameTargetLookup.RequireSingle`, so a same-named nested class gives `ToolAmbiguousMatchException` rather than `UnsupportedSourceShape`; sentinel and target lookups and `AddObsolete` got baseline entries)

### Step 15 - Engine: `#if` warning
- Files: `RoslynSentinel.Engines.Basic/MemberExtractionEngine.cs`
- Depends on: Step 13
- Pairs with: Step 16 (disjoint files and projects)
- Effect: text-neutral
- Change: scan the source class's span in S0 for conditional-compilation regions that are inactive in the current compilation (directive
  trivia whose branch is not taken) and whose disabled text contains the original class name as an identifier; add one
  `ExtractionWarning(HashIfRegion, className, file, directive line, detail)` per region. They are warnings only (the Impl copy carries
  the regions unchanged).
- Done when: `Build` 0 errors
- Effort: M (lane implementer-senior; disabled-text trivia scan). Commit only this step's file; Step 16's files stay uncommitted until Step 20.
- Done: 477b36ab (only the opening directive of an inactive branch is scanned; a name in a comment or string inside disabled text also warns)

### Step 16 - Tool method, result type, intent table
- Files: `RoslynSentinel.Tools.Basic/CoreRefactoringTools.cs`, `RoslynSentinel.Tools.Basic/ExtractClassWithForwardersResult.cs` (new),
  `RoslynSentinel.Common/ErrorPolicyIntentTable.cs`
- Depends on: Step 1 (signatures); the engine behaviour arrives with Steps 11-15
- Pairs with: Step 15
- Effect: behaviour-changing: a new tool `ExtractClassWithForwarders` (on demand, toolset `moveExtract`)
- Change: (a) `ExtractClassWithForwardersResult` (new, `sealed`, properties `Applied` of type `AppliedChangeSummary` and `Warnings` of type
  `IReadOnlyList<ExtractionWarning>`). (b) `CoreRefactoringTools`: add the optional trailing parameter `MemberExtractionEngine?
  extractionEngine = null` to the DI constructor (`CoreRefactoringTools.cs:48`), stored as `extractionEngine ?? new
  MemberExtractionEngine(workspaceManager)`, with a comment that the optional parameter keeps existing construction sites unchanged;
  the convenience constructor (`:38`) assigns every field itself (lines 38-46), so it also assigns
  `_extractionEngine = new MemberExtractionEngine(workspaceManager)`. Add the tool method `ExtractClassWithForwardersTool` with the
  `MoveMemberTool` shape (`CoreRefactoringTools.cs:631-660`: `[Description(ToolParams.Reason)] ToolCallReason reason`, `[Consumes(...)]`
  string inputs `filePath` and `className`, `[ExternalInputRequired(DataTag.ClassName, required: true)] targetClassName` (a class that does
  not exist yet, as `MoveMemberTool` declares it, `CoreRefactoringTools.cs:634`), `string[] methodNames`, `ExtractionErrorPolicy errorPolicy =
  rejectAll`, `[ToolOption(ToolOptionTag.DryRun)] bool dryRun`, `[ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff`,
  `CancellationToken`; `autoStage` a local `true`, no `expectedEdits`, no `recordEffects`). Body: call `ExtractAsync`, send `Changes`
  through the private `ValidateAndApplyAsync` wrapper (`:65`) with `description` a short sentence naming source and target, operation name `ExtractClassWithForwarders`, and the tool's `dryRun` and
  `returnDiff` forwarded; build the summary with
  `AppliedChangeSummary.From(apply, changes.Keys.ToList(), note, changedContent: changes, validated: true, editSpans: null)`, return
  `SentinelCallToolResult<ExtractClassWithForwardersResult>`; catch with `ToolErrorMapper.ToResultError(ex, _workspaceManager,
  "ExtractClassWithForwarders")`. `[Description]` texts are literals as in `MoveMemberTool`, except `ToolParams.Reason`, `ToolParams.DryRun` and `ToolParams.ReturnDiff`; the
  tool name is one constant used for the attribute, the apply operation name and the `ToResultError` context; the table key in `ErrorPolicyIntentTable.cs` stays a literal (`Common` cannot
  reference a `Tools.Basic` constant; `ErrorPolicyIntentTableTests` catches drift). (c)
  `ErrorPolicyIntentTable.cs`: add `["ExtractClassWithForwarders"] = Fixed(E),` after `["ExternalFileDrift"]` (alphabetical).
- Done when: `Build` 0 errors; the dispatcher runs `ErrorPolicyIntentTableTests` and both table tests pass; the other registration tests (Step 20) are expected red until Step 20 and are not run here (Steps 16-20 are one commit unit)
- Effort: M (lane implementer-senior; tool wiring and attributes)
- Done: 704fcaf7 (commit unit with Steps 18-20; no `autoStage` local, it would raise CS0219)

### Step 17 - Tests for Steps 13 and 15
- Files: `RoslynSentinel.Tests.Basic/MemberExtractionWarningTests.cs` (new)
- Depends on: Step 15
- Pairs with: Step 18 (disjoint projects)
- Effect: text-neutral
- Change: `SharedCompanion_WarnsAndMarksObsolete`, `SharedMutableField_RefusesWithTypedReason` and `HashIfRegion_ReportedAsWarning`, as in
  the test table.
- Done when: `Build` 0 errors; the dispatcher runs `MemberExtractionWarningTests` and all three pass
- Effort: M (lane test-writer)
- Done: 48017fb4

### Step 18 - Tool tests
- Files: `RoslynSentinel.Tests.Tools.Basic/ExtractClassWithForwardersToolTests.cs` (new)
- Depends on: Step 16 and Step 15
- Pairs with: Step 17
- Effect: text-neutral
- Change: `Tool_DryRunWritesNothing_RunWritesBoth`, `Tool_RefusalMapsToTargetIneligibleCode`, `Tool_PassesWarningsAndErrorPolicyThrough` and
  `Tool_GateFailure_WritesNothing`, as in the test table, with
  `TestTools.CoreRefactoringTools(workspace.Manager)` (`RoslynSentinel.Tests.Support.Basic/TestTools.cs:117`) and `InMemoryWorkspace`.
- Done when: `Build` 0 errors; the dispatcher runs `ExtractClassWithForwardersToolTests` and all four pass
- Effort: M (lane test-writer)
- Done: 704fcaf7

### Step 19 - Registration: toolset catalog, wording, DI
- Files: `RoslynSentinel.Common/ToolsetCatalog.cs`, `RoslynSentinel.Tools.Basic/ToolsetControlTools.cs`,
  `RoslynSentinel.Engines.Basic/EngineServiceCollectionExtensionsBasic.cs`
- Depends on: Step 16
- Effect: behaviour-changing: `McpToolsetControl` can enable the tool in toolset `moveExtract`
- Change: add `ExtractClassWithForwarders` to `ToolsBySet[moveExtract]` (`ToolsetCatalog.cs:43-50`, beside `ExtractMembers`) and to the
  `moveExtract` summary text (`:77`); adjust the "Extract*" wording at `ToolsetControlTools.cs:26` only if it would otherwise omit the
  tool; register the engine in DI in the style of the `MemberRefactoringEngine` line (`EngineServiceCollectionExtensionsBasic.cs:58`).
- Done when: `Build` 0 errors
- Effort: S (lane implementer)
- Done: 704fcaf7 (`ToolsetControlTools.cs` wording unchanged: "Extract*" already covers the tool)

### Step 20 - Test baselines and generated docs
- Files: `RoslynSentinel.Tests.Server/ClaudeLeanModeTests.cs`, generated: `docs/generated/architecture_tools.md`, the ToolSurface golden
  files (`RoslynSentinel.Tests.Harness/ToolSurfaceGolden.cs` names the update variable `ROSLYNSENTINEL_UPDATE_TOOL_SURFACE_GOLDEN`)
- Depends on: Step 19
- Effect: behaviour-changing for the pinned tool listings only
- Change: add `ExtractClassWithForwarders` to `ClaudeAdvancedBaseline` (`ClaudeLeanModeTests.cs:46-59`). The dispatcher regenerates
  `docs/generated/architecture_tools.md` (`scripts/Generate-ArchitectureMap.ps1`) and the ToolSurface goldens, then runs
  `ClaudeLeanModeTests.Claude_Mode_StillExposesItsPreExistingToolSet`, `ArchitectureDocFreshnessTests`, `ToolSurfaceParityTests.ModeAll_Advanced_MatchesGolden`, `ToolSurfaceParityTests.Case_MatchesGolden`
  (Tests.Harness), `EvalToolSurfaceParityTests.EvalSurface_MatchesGolden` (Tests.ModelEval),
  `McpToolsetControlTests.Catalog_SetsAreDisjoint_AndExcludeCoreTools`,
  `McpToolsetControlTests.OnDemandClasses_AreConstructibleFromTheLeanContainer` (Tests.Server) and the
  `ClaudeLeanSchemaBudgetTests` (Tests.Server); a red schema budget is a finding to settle with the owner, not to loosen.
- Done when: the named tests pass; `Git(status)` shows only the generated files and the baseline test changed
- Effort: S (lane implementer for the baseline edit; the dispatcher for regeneration)
- Done: 704fcaf7

### Step 21 - Stub search, full run, LIVE dry run
- Files: none edited (a report)
- Depends on: Steps 1-20
- Effect: none
- Change: (a) `Search(mode: text, query: "NotImplementedException")` over `MemberExtractionTypes.cs`, `MemberExtractionEngine.cs`,
  `ExtractionSolutionOps.cs`, `CoreRefactoringTools.cs`, `ExtractClassWithForwardersResult.cs`; any hit fails the step. (b) The dispatcher
  runs every test named in "Tests and measurement" once. (c) LIVE: commit, restart the server instance (check `lastLaunch.servedSha`),
  reconnect, enable `moveExtract` with `McpToolsetControl`, then call `ExtractClassWithForwarders` with `dryRun: true, returnDiff: true`
  on `RoslynSentinel.Tools.Basic/NamedArgumentsTools.cs`, class `NamedArgumentsTools`, its single `[McpServerTool]` method (find it with
  `GetFileOutline`) and `targetClassName: NamedArgumentsImpl`. Report the outcome class from "Tests and measurement" and the elapsed
  time. Applying the change to `NamedArgumentsTools` is a separate owner decision.
- Done when: stubs none, named tests green, the LIVE outcome class recorded in this plan's Decision log
- Effort: S (lane dispatcher)
- Done: stubs none; LIVE outcome Failure recorded (Decision log, 2026-11-28); full run at 704fcaf7 green except six Harness
  ToolSurface golden cases Step 20 had not regenerated, fixed in c2e3c9b3

### Step 22 - Keep the source type in the Impl's constructor parameter and field types (owner chose A, 2026-11-28)
- Files: `RoslynSentinel.Engines.Basic/ExtractionSolutionOps.cs`, `RoslynSentinel.Tests.Basic/MemberExtractionEngineTests.cs`,
  `RoslynSentinel.Tools.Basic/CoreRefactoringTools.cs` (the `methodNames` description), plus regenerated ToolSurface goldens
- Depends on: Step 21 finding; owner decision (see "Risks and open decisions", item "Step 21 gate failure")
- Effect: behaviour-changing (the Impl copy's types; a tool description)
- Change (recommended option): in `AddImplDocumentAsync`, a sentinel occurrence inside a generic type argument of a field or constructor
  parameter type becomes the source class name (`ILogger<NamedArgumentsTools>`), every other occurrence the target name; replace the
  string replace with a syntax-aware rewrite. Reword the `methodNames` description to "Method names; every overload of a name is
  extracted." Add an `ILogger<Source>` constructor parameter to the end-to-end fixture. Remove both `// TODO` markers and their INBOX
  lines. Re-run the Step 21 LIVE dry run.
- Done when: `Build` 0 errors; `MemberExtractionEngineTests` and the ToolSurface golden tests pass; LIVE dry run outcome Ideal
- Effort: M (lane implementer-senior)
- Done: 18aeb19b (source name derived as the sentinel minus its `_<8 chars>` suffix; LIVE dry run re-run: Ideal, 38 s)

## Out of scope

- Properties and nested types as extracted members (first version).
- Target in another project.
- Conversion of an extracted pair to the DI shape of the 13 existing pairs (Impl as constructor parameter, `TryAddSingleton` line in
  `AddRoslynSentinelToolImplsBasic`, update of direct constructions in tests): a separate repo-specific step.
- The `ExtractMethod` async defect (tracked separately in INBOX, 2026-11-27).

## Risks and open decisions

Open after the run (2026-11-28):

- Step 21 gate failure: how should the Impl copy type a constructor parameter or field whose type mentions the source class (`ILogger<Source>`)? Options: (A, recommended, M) keep the source name inside generic type arguments of field and parameter types, target name elsewhere (the Impl logs under the Tools category until the DI conversion); (B, S) refuse with a typed reason (defeats the success criterion: every `*Tools` class takes `ILogger<Self>`); (C, M) retype to the target and have the forwarder construct the logger it needs (needs an `ILoggerFactory` the source does not have). Step 22 assumes A.

Doc questions (numbering fixed for the session):

1. Tool name.
2. Home: new tool class, method on `CoreRefactoringTools`, or mode of `ExtractMembers`; which toolset exposes it.
3. Source constructs the target in its constructor, or receives it as a constructor parameter.
4. Several constructors, primary constructor, static source class.
5. Moved member's name and parameter list; parameter defaults; unused parameters such as `reason`.
6. XML doc comments on both members or one; whether the forwarder drops `async`.
7. DI registration of the new class in scope; test-fixture handling of the bare-name compile-gate skip.
8. Owner request: an `errorPolicy` enum (`rejectAll` / `keepValid`) for members that fail eligibility. Proposal says "all or nothing, no
   modes"; reopens that. Settled by: owner decision after grounding (needs the engine's per-member refusal points).

From grounding (2026-11-27):

9. Sharing `MoveMember`'s private pieces (`RequireNoUnmovedDependencies`, `CollectTransitiveCompanions`, `RequireKeepModeEligible`,
   `CollectFieldMapRewriteEdits`, all private in the 6,120-line `MemberRefactoringEngine`): extract to a shared internal class first,
   or copy.
10. Shared-state rule ("readonly field assigned from a constructor parameter"): no analysis code exists; what is reusable.
11. Listed member kinds in v1: methods only, with fields/constants/helpers only as companions.
12. Result shape: reuse `AppliedChangeSummary` plus a typed list of refused / left-behind members (ties to Q8; NEW-DTO question).
13. Edit attribution (`AgentIdentityCapture.cs:76` special-cases `MoveMember`) and `RecordMovedEffectAsync` for a new tool name.
14. `BuildForwarder` attribute switch (optional parameter, default off; 7 references).
15. Compile-gate access: reuse `ValidateAndApplyHelper` via the host class's private wrapper (a new tool class adds a fourth copy).
16. New-file location check (`MoveMemberCallBindingCheck.cs:159`) reused so the gate never skips the target file.
17. One plan or several (enabling extraction of `MoveMember` pieces vs the tool).
18. Constructor generation: which arguments the source passes to the target constructor, field order, and the source-constructor edit
    (no existing writer fits: `AddConstructorParameterToDocumentAsync` adds a parameter and takes the first constructor).

19. (from Q10) Shared-state rule strictness: the proposal allows duplicating a `readonly` field only if assigned from a constructor
    parameter. Simplest alternative: any `readonly` instance field is passed by value from the source field to the target constructor
    (the source creates the target after its own assignments), so how the field was assigned does not matter. Owner decision.

20. (from Q3 = B) Direct `new Source(args)` call sites (tests): rewritten by the tool in the same all-or-nothing call, or left to the
    caller. Owner decision.

21. (from D-pipeline) What `[Obsolete]` marks and how the message reads. Candidate: a source-side companion that stays because a staying
    member uses it while the Impl also holds a copy; message `Use <Target>.X instead`. Concern: an Impl copy that is private cannot be
    called from the source, so either the message is a plain "duplicated in <Target>" note, or the Impl copy becomes internal. Owner
    decision.

22. (from D-pipeline) Composition: can the rename (twice), target-file creation, in-place forwarder rewrite and prune run on one
    in-memory solution fork with one compile gate and one write? Which `MemberRefactoringEngine` / `RenameSymbol` entry points accept a
    `Solution` and do not write; whether `RenameSymbol` also renames the file (so step 3 must read the document after step 2). If it
    cannot compose, fall back to a token-binding rewrite of the copy with no extra renames. Investigation (explore-tier2).
    SETTLED 2026-11-27: no entry point composes today; Option A (fork local to the call, Solution-in cores) chosen. See "Decision"
    and the Q22 log entries.

23. (from D-pipeline) Pruning and sentinel rules: roots are the listed methods; keep the transitive closure; prune only members that
    became unreferenced because of this call; unused constructor parameters stay in v1; sentinel format `Source_<8 base36 chars>` with a
    solution-wide uniqueness check; which attributes count as Tools-only (`McpServerToolType`, `McpServerTool`, `Description` on methods
    and parameters). Implementer default.

24. (from D-pipeline, split out of Q8) A non-readonly or static field still referenced by both classes after pruning: refuse with a
    typed reason, or warn and proceed. Owner decision. SETTLED 2026-11-27: refuse (D-Q24).

25. (from phase 5) Where the prune lives. Owner decision. SETTLED 2026-11-28: new Engines.Basic reference count, `DeadCodeEngine`
    untouched (D-Q25).

26. (from phase 5, checklist item 6) How refusals carry a reason. Owner decision. SETTLED 2026-11-28: `ExtractionRefusedException` with an
    `ExtractionRefusalReason` enum (D-Q26).

27. (from phase 5, checklist item 6) How the tool result carries warnings. Owner decision. SETTLED 2026-11-28: new
    `ExtractClassWithForwardersResult` in Tools.Basic (D-Q27).

28. (from the steps) Extra refusal reasons beyond the owner's five: `UnsupportedMethodShape`, `UnsupportedSourceShape`,
    `TargetAlreadyExists`, and the member shapes each covers (Steps 4, 11, 12). Implementer default, stated in the steps.

29. (from the steps) D-Q24 stated precisely: a field referenced from both classes after pruning is allowed only when `const`, or
    `readonly` and assigned only from a constructor parameter; a readonly field with a creating initializer refuses. Implementer
    default, a clarification of the owner's D-Q24 (Step 13); the owner may widen or narrow it at plan review.

Unverified at plan time (each is checked by the step named): whether
`BuildForwarder` copes with generic, `ref`, `out` and `in` methods (Steps 7, 12); whether `Renamer` rewrites `cref` with comment
renaming off (Step 3 test); whether the new exception disturbs `ErrorPolicyKindRatchetTests` (Step 1); the contents of the ToolSurface
goldens and the claude-lean schema budget (Step 20); the write chokepoint's handling of a new path key (low risk: `MoveMember` creates files the same way; Step 18
`Tool_DryRunWritesNothing_RunWritesBoth` covers it); conflicts with the two IN PROGRESS plans named in "Execution rules".

Classification update 2026-11-27 (round 2): Q3, Q7, Q9, Q18, Q19, Q20 superseded by D-pipeline; Q5 settled by D-pipeline; Q21 owner
decision; Q22 settled (investigation done, owner chose Option A); Q23 implementer default. Q1, Q8, Q12, Q21, Q24 settled by the owner
(see the log); no owner question remains.

Classification (original, Q19 added: owner decision):

| Class | Questions |
| --- | --- |
| owner decision | 1, 2, 3, 4, 8, 9, 11, 12, 17 |
| investigation | 10, 13 |
| implementer default | 5, 6, 7 (DI registration stays out unless Q2 says otherwise), 14, 15, 16, 18 |
| probe | none |
