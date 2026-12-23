# Engines report typed facts; the tool layer names tools and writes the text

**Amended 2026-12-03** (render point, architecture rule, Git text; see the last Decision entry). The render-point, architecture-rule and `<Tool>CallArgs` amendments are built (2026-12-04, roadmap Phase 4.1r, 3760249e; the Git text amendment is Phase 4.1c); body text below that describes `Services.*` rendering is history. **Status:** APPROVED 2026-11-29; Phase 4.1 (the docs-engine pilot) implemented 2026-12-02 ([plan](../plans/closed/plan_services_docs_engine_pilot.md)), Phase 4.1b (the exception channel) implemented 2026-12-02 ([plan](../plans/closed/plan_services_exception_channel_pilot.md)), Phase 5.2 (the Basic services move) implemented 2026-12-03 ([plan](../plans/closed/plan_move_basic_services_into_services_basic.md)), Phase 4.1c (Git hints) implemented 2026-12-05 ([plan](../plans/closed/plan_git_hints_onto_fact_channel.md)). The layering design is settled (82 questions; Q89 moved to the tool-list review session, Q93-Q96 deferred
to before Phase 5 ends) and readiness-reviewed clean at df2b36b7; the Phase 4.0 and 4.1 plans are written from it. Phase 3 of
[plan_roadmap_layering_and_project_splits.md](../plans/plan_roadmap_layering_and_project_splits.md); design only, no implementation steps.

## Motivation

The core of the problem: engines, and the engine-like code in `Common`, name MCP tools in the text they write. Callers of the naming machinery
therefore sit below the tool layer, so the machinery itself (`ToolCallHint`, `ToolSignatureCatalog`, the tool-surface types, the not-found text
builders, `ToolErrorMapper`) has to sit below them, in `Common`. That is the inversion of the roadmap's Problem 2. The callable check is a
consequence, not the cause: a lower layer that names tools correctly has to ask what the caller can call.

Size, measured 2026-11-27 (text searches over non-test code; method and anchors in the Decision entries Q77 and Q80 and in the grounding reports
named under Related):

- About 138 engine lines name a tool, in about 80,000 lines of engine code: 81 `ToolCallHint` call lines (Engines.Basic 75, Engines.Advanced 4,
  Engines.Core 2) and 57 bare tool names in string literals (Engines.Basic 56, Engines.Core 1). They are concentrated: `EditImpactAnalyzer`
  (7 hint calls, 13 bare names), `MemberRefactoringEngine` (11, 9), `SymbolNavigationEngine` (11, 4), `BasicRefactoringEngine` (9 bare names),
  `TestInstanceLauncher` (5 hint calls). Engines.Advanced is nearly clean. Caveat (readiness review, 2026-11-29): raw `ToolCallHint` text hits
  are higher (Engines.Basic 132, Engines.Advanced 17 in 11 files, Common 44; they include declarations, comments, `using` lines and multi-line
  calls); the call-line counts above are a lower bound and each area plan re-measures its own.
- A few shared builders carry most of the volume: `DocumentLookup.RequireDocument` (200 call sites; its text comes from `FileNotFoundMessage`),
  `DeclarationNotFoundDetail.Build` (71 sites, one embedded `GetFileOutline` call), `SnippetErrorFormatter`.
- The callable check has real use in six engine files (`SymbolNavigationEngine`, `EditImpactAnalyzer`, `BuildEngine`, `EditImpactGate`,
  `CompilerErrorLookupHelper`, `MemberRefactoringEngine`); the 99 matches in 11 files include declarations and comments. `Common`: 77 matches in
  11 files.
- `ToolException` family: 24 classes (the base and 23 subclasses), 632 constructions (`throw new`: Engines.Basic 336, Engines.Advanced 238, Common 21, Tools.Basic 8,
  Tools.Advanced 1; Engines.Core builds 10 and returns them). At most about a third carry tool text, directly or through a shared builder.
- `Common` holds 37 `ToolCallHint` call lines and 84 bare-name lines in 18 files (31 are the keys of `ErrorPolicyIntentTable`).
- Not counted separately: how many of the 229 `new ResultError(` / `ToolErrorCode.` matches in engines carry tool text (the 57 bare-name lines
  should include them).

What it costs today:

1. `Common` cannot shed its tool-layer code (about 6,600 lines; roadmap, Appendix B) while lower code calls it. The engine edits are the gate;
   the mass is the Phase 6 moves.
2. Hints name tools the caller may not have. Most engine hints carry no check: `RequireDocument` passes none, `SnippetErrorFormatter` and
   `DeclarationNotFoundDetail` name tools unconditionally, and `ToolCallHint` renders from the reflection catalog of all loaded tools. The fix
   inside the engines is to push the check into every site that names a tool; that spread had begun (about ten engine files, 2026-11-12 to
   2026-11-14) and deepens the inversion.
3. Tool-layer helpers sit in Engines.Basic because the tool projects cannot see each other: `RefactoringToolHelpers` (271 lines, 6 consumer
   files in 3 tool projects), `RejectedContentClassifier` (55 lines, one consumer), `ViewResults`.
4. The one function every error passes through renders nothing and sits in `Common`: `ToolErrorMapper.ToResultError` (146 non-test references in
   28 files: the tool-level catches and `CallToolFailureHandler`).

What it does not cost: nothing fails to compile, and an engine area can be split into its own project with the inversion still in it. The
roadmap's figures (323 and 234 throws, about 260 builder call sites) count throws and call sites, not lines that name tools; they overstate the
engine side.

Target (owner, 2026-11-26): engines report what went wrong and which kind of next step resolves it, as typed facts; only the tool layer knows the
caller's tool surface, names tools and writes the text. Engines never take a callable check and never call `ToolCallHint`.

One built instance of the target exists: the Git split (2026-11-24). `Git/GitHintTypes.cs` holds `GitHintKey`, `GitHintSlot`, `GitHintFacts` and
`GitHint`; `Tools.Basic/GitHintText.cs` renders them; `GitHintApplyingOperations` decorates `IGitOperations`. It covers results only, not
exceptions, and its keys are call-shaped (`GitStatusCall`), not kinds of next step.

This proposal settles the design that Phases 4.1, 4.2, 5 and 6 of the roadmap build on. It worked when the Phase 4.1 plan (`DocTrailerEngine`
pilot) can be written from it with no new mechanism question; names, files, tests, fixtures and site lists are settled by each phase plan's
own grounding (D-Q116).

## Decision

Dated entries; later entries do not override earlier ones unless they say so. Q-numbers continue the roadmap (last used there: Q47).

- **2026-11-27, deliverable (owner):** one proposal, not a plan. Rollout steps belong to the plans of Phases 4.1, 4.2, 5 and 6. This doc carries a
  rollout outline and the pilot's test approach only.
- **2026-11-27, inputs (owner):** `plan_error_codes_follow_cause.md` and `proposal_throw_typed_exceptions_not_failure_results.md` are read as inputs
  now (the Phase 0.3 fold of the first into the second is not awaited).
- **2026-11-27, constraints carried from earlier owner decisions (not re-asked):**
  - C1 target layering, Common rule, mechanical splits (roadmap, 2026-11-26).
  - C2 no change to wire text, DTO properties or tool schemas (roadmap, Out of scope). Consequence: a fact never appears on the wire; fact
    properties are `[JsonIgnore]` or internal, as in the Git split.
  - C3 typed payload properties per exception subtype, not a common details object; contracts `IOperationResult`/`IOperationError`; member name
    `ErrorCode` (typed-exceptions proposal, Q2 and Q6b).
  - C4 area exceptions move with their area; the exception base stays in `Common` while `Common` throws it (Build/RunTest draft, Q31 and Q36).
  - C5 no renderer delegate is injected into an engine, and no engine holds a format string (Git split, D-c).
  - C6 tool text carries facts and options, never policy; a tool is named only when callable; no mode or flag changes tool text for evals only
    (facts/options reference).
  - C7 ratchets are shrink-only: growth fails, a decrease passes with a message (house rule D10).
  - C8 `Engines.Core` admission rule (Q46) and the CLAUDE.md wording (Q47).
- **2026-11-27, Q72 (investigation, done):** the three callable rules are INBOX lines of 2026-11-24. R8: `ActiveToolSurface.IsCallable` did not
  count runtime-toolset tools (held, options in `plans/closed/plan_tool_surface_controller_stage_e.md`; fixed 2026-11-24, e622f7cb, b4661b98). R10: `WriteToolAdviceHelper.IsExposed` is
  a second startup-only rule. R11: `CallToolFailureHandler.UnknownToolError` names two tools with no surface check.
- **2026-11-27, Q74 (investigation, done):** the S1-S24 site table is not in the on-hold Build/RunTest draft; only the Q34 channel summary is
  (`plan_isolate_build_test_area_into_own_project.md:169-176`). The Phase 4.2 plan re-derives the sites.
- **2026-11-27, Q70 (investigation, done):** where typed information is still reachable.
  - Thrown exception: caught by `CallToolFailureHandler` (`CallToolFailureHandler.cs:28-43`), registered as the `WorkspaceNotLoaded` filter, 10th
    of 16 (`ServiceRegistrationExtensionsBasic.cs:244-262`, `:543-544`). It holds the live exception; the filter lambda can reach the tool name,
    the arguments and DI (`ActiveToolSurface` included). Today `ToolErrorMapper.ToResultError` (`ToolException.cs:335-351`) keeps only the code,
    the message, a detail and `StructuredDetail`. A thrown error skips the marshaller and the offload and path-relativize filters.
  - Returned result: the typed DTO exists only inside the tool method and in `ToolResultMarshaller.MarshalAsync` (`ToolResultMarshaller.cs:86-148`),
    which already reads `[JsonIgnore]` properties (`SentinelCallToolResult.cs:353,361,372`). The marshaller has no `ActiveToolSurface`, skips tools
    not built by the factory and does nothing in mode `passthrough` or `off`. Every filter sees serialized text only.
  - Git: `GitHintApplyingOperations` is wrapped by hand in the tool constructors (`GitTools.cs:22`, `GitRemoteTools.cs:25`), renders inside the
    tool method and uses no callable check.
  - Deleting a tool-level catch is not text-neutral: the context prefix falls back to the tool name, `JsonException` and cancellation map to
    other codes, the marshaller is skipped and partial results are lost (`WholeFileWriteTools.cs:488-501`, `AsyncifyTools.cs:3962-3965`).
  - No tool returns a bare string. `ToolCallHint.Current` is assigned only by tests.
  - Anchor update 2026-11-29: Phase 5.1 moved these tool bodies into `GitService`, `GitRemoteService` and `WholeFileWriteService`; the decorator is now
    built at `GitService.cs:16` and `GitRemoteService.cs:20`.
- **2026-11-27, Q77 (investigation, done):** sizes (text searches; per-line regex, comments and `ToolCallHint.`/`nameof(` lines dropped).
  - Bare tool names in string literals: Engines.Basic 56 lines in 15 files (`EditImpactAnalyzer` 13, `BasicRefactoringEngine` 9,
    `MemberRefactoringEngine` 9), Engines.Advanced 0, Engines.Core 1 (`SnippetErrorFormatter.cs:949`), Git 3 (`GitEngine.cs:1986, 1987, 2002`),
    Common 84 lines in 18 files (31 are the keys of `ErrorPolicyIntentTable`). With the 81 hint call lines and the 99 callable-check matches,
    about 240 engine lines depend on the tool surface, against 632 exception constructions and 229 engine `ResultError` matches in total.
  - `ToolHintRatchetTests` already scans every non-test project for hand-written call text (a tool name followed by `(` or after a trigger
    word); its baseline `docs/known-handwritten-tool-hints.txt` has one entry. `MessageTextRatchetTests` scans tests only (149 long text pins in
    66 test files, `docs/known-long-message-pins.txt`).
  - Wording passed down into engines: about 42 engine methods (Engines.Basic about 36, Engines.Advanced 5, Engines.Core 1) take `paramName`,
    `hint` or a message-building `Func` (hand-classified, about +-10). `Func` builders: `SyntaxTargetResolver.cs:699, 718`,
    `ConstructionReplacer.cs:517`. `MemberRefactoringNotFound.cs:87-229` holds 17 factories that take `paramName`.
  - Parameter names in `ToolInvalidArgumentException` messages (sample of 40 in 12 files): 0 quote a parameter name, 13 mention one unquoted
    (`callSiteFixups`, `contextSnippet`, `projectName`), 13 quote a value.
  - Wire fields: `ImpactVerdict.SuggestedTool` (`EditImpactResult.cs:106`; the grounding's `EditImpactVerdict` was the wrong name) is a tool-name
    literal set in the engine (`EditImpactAnalyzer.cs:634, 642, 659-669`) and travels in `errorData.structuredDetail`.
    `AppliedChangeSummary.Note` (`AppliedChangeSummary.cs:115-151`, Common) is a computed, serialized property that renders an `UndoChange` call and
    names `dryRun` and `returnDiff`. `ItemFailure.SuggestedTool` is a structured `ToolHint` set only in `Tools.Advanced/AsyncifyTools.cs:1927, 1966`.
    `GuidanceHint.SuggestedToolNames` is `[JsonIgnore]` and has no production setter.
- **2026-11-27, Q80 (investigation, done):** the `*Services` layer and the Advanced projects (text searches; tool counts from
  `docs/generated/architecture_tools.md`).
  - `*Service` classes: 12 in `Tools.Basic` (DI singletons, `ToolServiceCollectionExtensionsBasic.cs:35-46`), 2 in `Tools.Advanced`. No MCP
    attributes; they build `SentinelCallToolResult<>` and `ResultError`, and hold 67 `ToolCallHint` lines and 76 callable-check lines. 51 of the 69
    Basic tools forward to a Service; 2 of the 51 Advanced tools and none of the 4 Experimental tools do. `ToResultError` calls: Basic 56 in Service and
    15 in tool classes; Advanced 61 and Experimental 10, all in tool classes. Three Service classes exceed 1,500 lines (`WorkspaceFileEditService` 2,707,
    `WorkspaceReadNavigationService` 2,266, `RefactoringStructuralService` 1,519). Origin: `plans/closed/plan_split_workspace_refactoring_tools_for_di.md`,
    Decision 1 amendment. Update 2026-11-29: `Tools.Basic` has 18 `*Service` classes since Phase 5.1 (D-Q85 slices 2-5).
  - Every tool the dog-food rule names is in `Tools.Basic`, except `MoveType` (`Tools.Advanced`).
  - No mechanism builds the server without the Advanced projects: `Server.Advanced.csproj:26-31` references both, `ToolClassRegistry.cs:107-110`
    lists 11 of their classes (plus mode rows and a validation), `scripts/build.ps1:62` offers `Advanced` and `Solution` only. Five test projects
    reference `Tools.Advanced` directly; four more reach it through the server.
  - What the Advanced tool projects take from members this refactor changes: `new SymbolNavigationEngine(..., isCallable)` at 2 sites
    (`AdvancedRefactoringTools.cs:35`, `GenerationTools.cs:34`), `EditImpactGate.Describer` at 2, `DocumentLookup.Describe(IsCallable)` at 3,
    `RefactoringToolHelpers` at 34 (31 are `GuardEngineResult` in `CodeTransformTools`), `CompilerErrorLookupHelper` 1, `ProjectNotFoundDetail.Build` 1.
  - What `Engines.Advanced` takes: `DocumentLookup.RequireDocument` 99 sites (throws; its signature need not change),
    `DeclarationNotFoundDetail.Build` 58 (returns a string that is concatenated into a `ToolNotFoundException` message and embeds a `GetFileOutline`
    call, `AdvancedStructuralEngine.cs:58`), snippet lookup 10, `ProjectNotFoundDetail` 1. Unreconciled: 17 `ToolCallHint.` text lines there
    against 4 call lines in the first grounding.
- **2026-11-27, Q84 (investigation, done in part):** feasibility of an `[Obsolete]` ledger.
  - Build: no `TreatWarningsAsErrors`, `WarningsAsErrors` or `NoWarn` in the props, targets, project files or `.editorconfig`; every project
    targets `net10.0`. No `[Obsolete]` uses `DiagnosticId` today (25 declarations, 3 in engines). No banned-symbol analyzer is referenced.
  - Baseline: `scripts/build.ps1` writes `docs/known-build-warnings.*.txt` and is the only comparer (`:182-231`). Its key is
    `SEVERITY ID relpath:line` (`:196`), so an edit that shifts lines shows one new and one fixed warning. The Solution baseline has 15 lines, 10 of
    them CS0618 (3 of those no longer point at a call).
  - Hidden warnings: several test projects set `WarningLevel` 0 or 1 (`Tests.Battery.Basic`, `Tests.Git`, `Tests.Tools.Basic` at 0;
    `Tests.Basic`, `Tests` at 1), which hides obsolete warnings there.
  - Run time: nothing reads `[Obsolete]` in schema, description or doc generation. Tool results serialize through reflection
    (`SharedJsonOptions.cs:19`; corrected 2026-11-29: the wire options are `SentinelToolFactory.WireSerializerOptions`,
    `SentinelToolFactory.cs:73-83`, see D-Q125), which does not skip obsolete members; `[JsonIgnore]` is the only per-member wire control.
  - Callable-check members: 67 non-test members in 23 files take a `Func<string, bool>` check (Common, Engines.Basic, Server.Advanced,
    Tools.Basic). Engines.Basic: `EditImpactAnalyzer.cs:79, 334, 566, 607` and static `:659, :750, :840`; `CompilerErrorLookupHelper.cs:204, 277,
    1026`; `BuildEngine.cs:46, 187, 202, 238`; `SymbolNavigationEngine.cs:163` (constructor) and static `:2832, :2869, :2947`;
    `MemberRefactoringEngine.cs:2999` (instance). `ActiveToolSurface.IsCallable` has 39 non-test reference sites (Tools.Basic 27, Tools.Advanced 5,
    Server.Advanced 3, Common 2, Engines.Basic 2).
  - Not done: the inventory of engine result members that carry hint text (only `AppliedChangeSummary.Note` was traced: mixed, serialized
    as-is, 33 test readers, no production reader found), and instance-or-static for most of the 67 members. Each area plan inventories its own.
- **2026-11-27, Q71 (investigation, done):** `EngineError` is live but narrow. One producer, `SymbolWireResolver` (`:52-55`, `:83-86`, `:94-97`),
  with two of the five codes (`SymbolNotResolved`, `MissingParameterListOverloads`); it travels on `SymbolResolution.Error`
  (`SymbolResolution.cs:9`). Three readers: `SymbolWireResolver.ToResultError` (`:117-124`, called by `RefactoringSignatureService.cs:117` and
  `WorkspaceProjectManagementService.cs:1047`) and `DiscoveryEngine.cs:546-547`, which turns it into `ToolNotFoundException` /
  `ToolInvalidArgumentException`. `General`, `StaleSession` and `BuildNotRun` have no production use; the three appear only as `[TestCase]`
  inputs at `ErrorPolicySymbolWireResolverRouteTests.cs:37-39`. `ToToolResponse()` has no production caller found.
- **2026-11-27, Q73 (investigation, done):** no test pins the three `DocTrailerEngine` hint texts through the tool. Every pin calls the engine
  directly and checks substrings: `DocTrailerEngineTests.cs:292-303` (`:312` text: "docs/", "without its extension", "case-sensitive",
  "ProjectDoc"), `:305-313`, `:329-337` (`:810-812` text), `DocCloseTests.cs:377-379` (`:406` text: "ProjectDoc"), `:387-389`. The tool-level
  tests (`DocumentationToolsTests.cs:367-382`) assert `Exists` and `IsError` only. Consequence for the pilot: full-sentence pins through
  `DocumentationTools` are written first, against today's text, before the text moves (golden files outside `.cs` were not searched).

- **2026-11-27, Q75 = A (owner). D-Q75: the engine keeps the diagnosis sentence.** An engine writes what went wrong in code terms; its text
  holds no tool name, toolset, mode or call syntax (parameter labels: Q76). Only the next-step part becomes a typed fact that the tool layer
  renders. Why: a diagnosis sentence does not depend on the tool surface, and about 138 engine lines change instead of 632 constructions and 229
  error results. Moving an area's whole text later stays possible.
- **2026-11-27, Q48 = A (owner). D-Q48: one exception family.** The existing `ToolException` hierarchy is the family; no second hierarchy. The
  base and the general subclasses stay in `Common` as kernel error types; area exceptions live with their area (C4); the base gains the
  next-step list (shape: Q37). Owner follow-up, exceptions into sub-namespaces: answered under Q82.
- **2026-11-27, Q54 = A (owner). D-Q54: the tool layer fills wire fields that name a tool.** The fields stay on the wire (C2).
  `ImpactVerdict.SuggestedTool`: the engine reports a typed remedy and the tool layer fills the field, in the edit-impact area plan.
  `AppliedChangeSummary.Note`: computed by the tool layer, moves with result delivery (Phase 6). `ItemFailure.SuggestedTool`: already set
  tool-side, no change. `GuidanceHint.SuggestedToolNames`: no production setter, recorded as a dead-code finding.

- **2026-11-27, Q76 = A (owner). D-Q76: labels stay, wording goes.** An engine may name its own parameters, and may echo a parameter label the
  caller passes (the calling tool's parameter name, where it differs from the engine's). Hint strings and message-building functions passed into
  engines are removed (`SyntaxTargetResolver.cs:699, 718`, `ConstructionReplacer.cs:517`, the `hint` parameters); the engine reports a fact and
  the tool layer adds the wording. A label that names a parameter the caller does not have is a finding when met. Not measured: how many call
  sites pass a label from a tool.

- **2026-11-27, Q37 = B (owner). D-Q37: per-area fact records on one kernel slot.** The exception base gains a slot whose type is a kernel
  interface (owner direction; name: Q86); results carry the same slot type behind one interface, `[JsonIgnore]`. Each area declares its own
  records that implement it, with a key enum named for the situation, never for a tool. The tool layer owns the whole hint sentence. Why: the
  Git split already works this way and rejected engine-held hint wording (C5); a missing tool then changes the sentence in one layer.
  Implementer default: the slot is a read-only list, empty by default (some sites carry several steps: Git's `Hints`, the `BuildEngine`
  ladder). Cost accepted: a new hint is an edit in two layers.
- **2026-11-27, Q65 = A (owner). D-Q65: fact types are public and live beside their emitter.** The carrier (interface, slot on the exception
  base, result interface) is in `Common`; each area's records sit beside the code that emits them. One test checks that no fact type is
  reachable from a wire schema. Owner follow-up (do namespaces keep the wire-level tool classes from seeing engine facts?): a namespace makes a
  use visible, it does not prevent it; a `using` of an engine-facts namespace in a tool class is the detectable violation. The compiler enforces
  it only when a tool project stops referencing the engine projects and turns off transitive project references, which needs every tool of that
  project to go through the layer and no tool method signature to name an engine type (see Q85).
- **2026-11-27, Q78 = A (owner). D-Q78: the Advanced projects are converted last, on master.** The Basic side is converted first and is the
  blueprint; `Tools.Advanced`, `Tools.Experimental` and `Engines.Advanced` keep compiling against the old signatures (Q81) until their own pass.
  No branch.
- **2026-11-27, Q79 = B (owner). D-Q79: the layer project is the `*Services` layer.** It holds the render function, the hint builders and the
  shared tool-side helpers, and the 12 Basic `*Service` classes (18 plus `DocumentationService` since Phase 5.1) move into it as their own mechanical split after the pilot. Nothing waits for that
  split. Limit: the layer cannot take text out of an engine unless that engine site changes to report a fact. Renderers are per-area classes,
  not additions to the three `*Service` classes over 1,500 lines. Owner follow-up (extract the remaining 18 Basic tools): Q85.

- **2026-11-27, Q85 probe (done):** can a tool turn a tool method into an `*Service` body plus a thin wrapper?
  - Request: two `MoveMember` dry runs on `Tools.Basic/NamedArgumentsTools.cs` (one tool method, four private fields, one private helper, one
    private constant), `targetClassName: NamedArgumentsService` (does not exist), `oldMember: keepDelegator`, `dryRun: true`.
  - Run 1, members `NamedArgumentsTool` and `InvalidArgument`: refused, `TargetIneligible`: "oldMember 'keepDelegator' cannot forward
    'InvalidArgument': it is Private, so the forwarder in 'NamedArgumentsTools' could not call it on 'NamedArgumentsService' (CS0122)".
  - Run 2, `NamedArgumentsTool` alone: refused, `InvalidArgument`: "their bodies reference private/internal member(s) [DefaultMinParameters,
    InvalidArgument, _engine, _logger, _validationEngine, _workspaceManager] of 'NamedArgumentsTools' that are not included in this move".
  - Reading: the tool has the pieces (`keepDelegator`, `fieldMap`, `forwarderReceiver`, creation of a new target class) but two gaps block a
    one-call extraction: the keep mode applies to every listed member, so private helpers cannot travel with the method; and `fieldMap` maps
    only to fields that already exist on the target, so the `*Service` class, its fields and constructor and the source's `_service` field have to
    exist first. Untested (no dry run got that far): whether MCP attributes and parameter defaults stay on the forwarder. Recorded in INBOX.
  - `ExtractMembers` (`Tools.Advanced/AdvancedRefactoringTools.cs:416`) extracts into an interface or a partial class only; its class mode was
    removed in favour of `MoveMember`.
  - Run 3, the two-step route (owner idea): `ExtractMethod` dry run on the whole body of `NamedArgumentsTool` (121 lines pasted as
    `exactSourceBlock`), `newMethodName: NamedArgumentsCore`. Refused by the compile gate, `ValidationFailed`: "CS4032 (x2): The 'await' operator
    can only be used within an async method ... at NamedArgumentsTools.cs:97, :149". The extracted method is not made `async Task<T>`, so
    no async body can be extracted today. Recorded in INBOX.
  - Two routes once the tools are fixed. Route A: `MoveMember` with `keepDelegator` (needs a keep mode per member or private companions that
    travel without a forwarder, attribute placement on the forwarder, and creation of the target's fields and constructor). Route B:
    `ExtractMethod` on the whole body, which leaves the attributed tool method as a one-line call by construction, then `MoveMember` with
    `oldMember: remove` for the extracted method and its private companions (needs the `ExtractMethod` async fix, in practice a whole-body
    selector, and the same creation of target fields and constructor, or a hand-written `*Service` skeleton per class). Not yet shown for route B:
    which parameters the extracted method keeps (an unused `reason` would be dropped) and how the wrapper's call is rewritten to go through
    `_service`.
  - Update, from `proposals/closed/proposal_movemember_keep_delegator_and_same_class_calls.md` (IMPLEMENTED 2026-10-18) and
    `proposals/proposal_parallel_change_deprecated_wrappers.md` (owner pointed to both):
    - Route A points the wrong way for this job, by decided design. In keep modes the member's attributes travel with the moved member and
      the forwarder left behind has none (section 1, "Forwarder shape": `[McpServerTool]`, `[Description]`, `[Produces]` stay on the moved
      member). It was built to move a tool out of the `WorkspaceTools` facade into another tool class. A keep-mode move into a new class is
      limited to stateless methods (forwarder `new global::Ns.NewClass().M(args)`), which matches run 2.
    - Route B's second step is already built. `MoveMember` with `oldMember: remove` rewrites a bare same-class call to a moved member into
      `this.<receiver>.M(...)` and reports it (slice 7); `forwarderReceiver` is honoured in `remove` mode for that. The intended way to give
      the target its dependencies is the constructor-parameter tool plus `fieldMap` (that proposal, "Moved from TODO.md": "`ConstructorParameter`
      plus `fieldMap` covers it"); `ConstructorParameter` (`RefactoringSignatureTools.cs:81`) and `ParameterEdit` (`ParameterEditTools.cs:25`)
      are declared today.
    - So route B needs one fix, the `ExtractMethod` async defect of run 3, and in practice a whole-body selector. Sequence per tool class:
      create the `*Service` class, add its constructor parameters and the tool class's `_service` field, `ExtractMethod` each tool body, then one
      `MoveMember` (`remove`, `fieldMap`, `forwarderReceiver: _service`) for the extracted methods and their private companions.
  - Prior art: `plans/closed/plan_split_workspace_refactoring_tools_for_di.md`, Decision 1 amendment: bodies verbatim into `*Service`, one-line
    delegates, every MCP attribute on the wrapper only, `reason` on both layers, one `*Service` per tool class. It names no tool for the move. Its
    Decision 3 kept tool-class constructor signatures stable because tests construct tool classes directly (18 call sites then). Its deferred
    idea (the wrapper catches and builds the envelope, `*Service` returns plain types) is not what D-Q79 does: there the `*Services` layer builds the
    envelope and renders.

- **2026-11-27, Q49 = `RoslynSentinel.Services.Core` (owner). D-Q49: the layer is `Service`; its shared project is `RoslynSentinel.Services.Core`.** It
  holds the render function, the hint machinery and the shared tool-side helpers, for both flavors and the server. Refines D-Q79 in one
  detail: the 12 Basic `*Service` classes (18 plus `DocumentationService` since Phase 5.1) move to `RoslynSentinel.Services.Basic`, not into the shared project (roadmap Q40: the flavors do not depend
  on each other, shared code gets a home of its own). A later `RoslynSentinel.Services.Advanced` can hold renderers for Advanced-engine facts,
  where both `Tools.Advanced` and `Tools.Experimental` can see them. Layering becomes `Common` <- `Git` <- `Engines.*` <- `Services.*` <- `Tools.*`
  <- `Server.*`; the CLAUDE.md wording changes in the plan that creates the project. What each `Service` project holds and references: Q87.
- **2026-11-27, Q82 = A (owner). D-Q82: namespace-first, pilot on the hint machinery.** Tool-layer types that sit in `Common` and Engines.Basic
  get their `RoslynSentinel.Services.Core.<Area>` namespace before any file leaves its project; a `using` of it below the `Services` layer is a
  violation to sweep, and a later project move rewrites no references. Pilot: `ToolCallHint` and the signature catalog; the other roles of
  `Common` are decided after the pilot. Rules: no global `<Using>` for these namespaces; a file holding several concepts is split first; each
  rename checks for full type names used as strings (reflection lookups, log categories, test filters, persisted JSON). Limits: a `using` is
  per file, not per use; string literals and `Func<string, bool>` parameters need none and stay invisible. `ToolException.cs` splits three
  ways: the kernel family gets no namespace of its own (every layer uses it legitimately), area exceptions take their area's namespace,
  `ToolErrorMapper` takes the layer's.
- **2026-11-27, Q81 = A (owner). D-Q81: old signatures live on as shims in the `Services` layer.** When a callable-check parameter leaves an engine
  member, the engine's own overload is deleted in the same slice and the old signature is kept in the layer: an extension method for an
  instance member, a plain static class for a static helper, a wrapper class that holds the engine and the surface for
  `SymbolNavigationEngine` (check stored by the constructor, `:163`). Interfaces stay where they exist (Git); there is no interface-per-engine
  rule. Why: a wrapper can only reference downward (`proposal_parallel_change_deprecated_wrappers.md`), so an old signature can only survive
  above the engine; a caller that cannot see the layer fails to compile, which lists what is left. Known: at least six of the Engines.Basic
  members are static (`EditImpactAnalyzer.cs:659, :750, :840`; `SymbolNavigationEngine.cs:2832, :2869, :2947`). `ChangeSignature` already has
  `oldSignature: remove | keepAsDeprecatedWrapper | auto`; the migrate step `InlineDeprecatedCalls` is not declared.
- **2026-11-27, Q83 = A (owner). D-Q83: marked members are the ledger.** Members that carry tool-naming text and are wrong for every caller
  (hint-only result properties, callable-check overloads, string-returning hint builders, `SuggestedTool` on the exception) are marked
  `[Obsolete]` area by area, as each area plan starts. The ledger is the count of references to each marked member (symbol search); build
  warnings are a secondary signal (`proposal_parallel_change_deprecated_wrappers.md`, "The source is the ledger"). Forwarding wrappers use the
  existing `RSDEPRECATED` ID; other marked members get a second ID (implementer default: `RSTOOLTEXT`), so a later `InlineDeprecatedCalls` does
  not try to inline them. Not marked: mixed fields (`Error`, `Message`) and exception messages. A result that a tool returns as-is is invisible
  to this ledger (the serializer reads the property); each area's inventory finds those. Replaces the default Q68.

- **2026-11-27, Q88 (investigation, done):** survey of the ten `Tools.Basic` classes whose tools do not forward to an `*Service` (full report:
  scratch root, `plan_design_layering_proposal\survey_unsplit_tool_classes_2026-11-27.md`; searches, no build).
  - The count holds: 18 tools in ten classes, of 69 Basic tools in 23 tool classes.
  - Shared state is not the obstacle: every shared field is `readonly` and assigned once from a constructor parameter. One exception, a test
    seam: `WholeFileWriteTools.BetweenEdgeGateAndApply` (`:546-549`, an `internal` settable property that two tests set).
  - Constructor shape must stay: tests construct these classes directly at 58 sites and through `ActivatorUtilities` factories, and call the
    tool methods directly at about 560 sites. No production code constructs them outside DI.
  - Per class. Straightforward: `NamedArgumentsTools`, `SemanticFindReplaceTools`, `ToolsetControlTools` (its `*Service` would be pass-through).
    Need a rule: `GitTools` and `GitRemoteTools` (a field built in the constructor, `new GitHintApplyingOperations(new GitEngine(...))`),
    `CoreRefactoringTools` (two constructors, a public record and a public static member that tests use), `WholeFileWriteTools` (the test seam,
    24 private helpers, a dead `_workspaceTools` field). Special: `DocumentationTools` (the tool method is already two statements; the logic
    is in the public `ProjectDocCore`, `:432-615`, with 25 test callers), `AdminTools` and `ServerStatusTools` (an MCP SDK parameter
    `RequestContext<CallToolRequestParams>?`, public statics and nested enums that tests use, no engine logic in `ServerStatusTools`).
  - Existing convention (three pairs): `XTool` forwards to `X`; `reason` and `cancellationToken` pass through; the `*Service` method repeats the
    defaults and carries no attributes; the forwarder is not `async` and returns the task; the field is `_service`. `RenameSymbol` already passes
    `RequestContext<CallToolRequestParams>?` into its `*Service`, so an SDK type as an `*Service` parameter has precedent. Two ways of getting the
    `*Service` coexist: a constructor parameter from DI, and `new` inside the constructor (`WorkspaceTools`, to keep its constructor stable).

- **2026-11-28, Q85 probe 2 (done):** `ExtractClassWithForwarders` (built 2026-11-28, `plans/closed/plan_extract_class_with_forwarding_members.md`)
  dry runs, `dryRun: true`, `errorPolicy: rejectAll`, target `<Name>Service`, on the seven classes of the Q88 reading (report: scratch root,
  `plan_design_layering_proposal\probe_q85_extract_dryruns_2026-11-28.md`). The tool's design: the source builds its `*Service` with `new` in its
  constructor (signature unchanged), no DI line, same project only.
  - Ideal (gate passes, only the two files change, constructor unchanged): `NamedArgumentsTools`, `SemanticFindReplaceTools`,
    `DocumentationTools` (`ProjectDocTool` and `ProjectDocCore` both stay as forwarders, so the 25 test callers are untouched). About 12 s each.
  - Validated with silent hazards: `WholeFileWriteTools` (5 tools). The test seam `BetweenEdgeGateAndApply` is duplicated into the Service with no
    warning, so the two tests that set it on the wrapper (`MoveFileProjectEdgeTests.cs:306, :346`) would compile but stop firing; two percent
    helpers stay behind as dead copies; only `CountActiveCodeLines` gets a `DuplicatedCompanion` warning.
  - Typed refusal: `CoreRefactoringTools` (5 tools), `TargetIneligible`/`SeveralConstructors`.
  - Gate failures (tool defects): `GitTools` and `GitRemoteTools`. The forwarder drops the `@` of `string? @ref` (CS0839); in `GitTools` the
    generated field `_gitService` also collides with the existing `IGitOperations _gitService` (CS0102/CS0229), reported as plain `ValidationFailed`.
  - Cosmetic in all validated runs: `[Produces]` and parameter attributes copied to the Service, Service methods mis-indented, class doc comment
    duplicated. The three defects are INBOX lines of 2026-11-28.

- **2026-11-28, Q85 = A (owner). D-Q85: the 14 unsplit Basic tools get an `*Service` as their own roadmap item, in slices.** Why: the tool
  layer may render, so this is not a layering fix; it gives every Basic tool class one shape, which the compile-enforced boundary of the D-Q65
  follow-up needs. Slices, in order: (1) `DocumentationTools` as the first step of the Phase 4.1 plan, so the pilot's renderer is called from
  `DocumentationService`; (2) `NamedArgumentsTools`, `SemanticFindReplaceTools` (one call each, Ideal in probe 2); (3) a small tool-fix plan for
  the three `ExtractClassWithForwarders` INBOX defects of 2026-11-28 (escaped `@` names, wrapper-field collision as a typed refusal or a fresh
  name, a warning for every duplicated companion, properties included); (4) `GitTools`, `GitRemoteTools`, `WholeFileWriteTools` (the test seam
  `BetweenEdgeGateAndApply` needs a rule in that plan: moves to the Service with the two tests, or stays on the wrapper and passes through);
  (5) `CoreRefactoringTools` (the tool learns several constructors, or the second constructor is folded first). New classes are created in
  `Tools.Basic` with `new` in the wrapper's constructor (the `WorkspaceTools` convention), no DI change, and move to `Services.Basic` with the
  other 12. `AdminTools`, `ServerStatusTools`, `ToolsetControlTools` stay as they are until Phase 6. Rejected: B (only the clean three), C (none).

- **2026-11-28, Q86 = `IEngineHint` (owner). D-Q86: the carrier interface of D-Q37 is `IEngineHint`.** One name for both channels (the
  slot on the exception base and the default member on results); matches Git's `GitHint` naming.

- **2026-11-28, Group 2 = row 1 (owner): Q52 = B, Q63 = A, Q64 = A.**
  - **D-Q52: situation keys map to shared roles; a role resolves to a callable tool.** Each area renderer maps its key (D-Q37) to a role; one
    role enum and one role-to-tools table (ordered) live in `Services.Core`; the render uses `ToolCallHint.Call`. Why: each tool name lives in one
    place, and the table can replace the four hand-kept classifications (`FailureRouter`/`ItemFailure.SuggestedTool`,
    `GuidanceHint.SuggestedToolNames`, `ToolsetCatalog.ToolsBySet`, `WriteToolAdviceHelper`) one at a time. Rejected: A (direct names per area
    renderer, item-2 exception), roles on the fact (ruled out by D-Q37). The roles come from `proposal_tool_role_attribute.md`, whose attribute
    home becomes `Services.Core`, not `Common`. Role count is a hypothesis: the pilot needs about one; each area plan adds its own.
  - **D-Q63: ladder, then omit.** The renderer tries the role's tools in table order and, if none is callable, omits the next-step sentence and
    keeps the diagnosis. Matches today's `BuildEngine` ladder (`ListAll` -> `ListSolutionItems` -> dropped) and the role proposal. Rejected: B
    (generic wording), C (omit without a ladder).
  - **D-Q64: `ActiveToolSurface.IsCallable` as it is.** Keeps the migration text-neutral; R8 (runtime-toolset tools counted as not callable)
    stayed its own item (fixed 2026-11-24, e622f7cb, b4661b98, in the one rule). Rejected: B (R8 first).
  - Consequence, verified: engine sites that name a tool with no callable check today (`RequireDocument`, `SnippetErrorFormatter`,
    `DeclarationNotFoundDetail`) change text when the tool is not callable (a C6 defect today); pins run on the full surface. Whether that
    counts as text-neutral is Q55.
  - New: Q89.

- **2026-11-28, Q90 (investigation, done; explore-tier2):** render plumbing.
  - `ToolErrorMapper` (`Common/ToolException.cs:323`) is `public static`, one overload `ToResultError(Exception, ISolutionProvider, string)`
    (`:335`; the provider is unused, `CallToolFailureHandler` passes `null!`); it already reads `ToolCallContext.Current` (`:339`). 146 non-test
    references: Tools.Advanced 61 (all in tool classes), Tools.Basic 72 (56 in the 12 `*Service`, 16 in tool classes), Tools.Experimental 10,
    Common 2 (`ValidateAndApplyHelper.cs:133, 193`), `CallToolFailureHandler.cs:70` 1, engines 0.
  - `CallToolFailureHandler` (`Server.Advanced/CallToolFailureHandler.cs:18`) is static, no DI; the filter lambda
    (`ServiceRegistrationExtensionsBasic.cs:538-544`) passes only the exception and tool name; three other filters reach the surface through
    `context.Server.Services?.GetService<ActiveToolSurface>()` (`:749, :1085, :1218`).
  - `ActiveToolSurface` is a DI singleton (`:418-422`) injected as an optional constructor parameter (14 constructors); engines get
    `surface.IsCallable` as a delegate (`EngineServiceCollectionExtensionsBasic.cs:65`). No static accessor for the surface or the provider.
    Ambient slots exist and are `AsyncLocal`: `ToolCallContext` (`Common/ToolCallContext.cs:13`, `Current` `:41`, has `ToolName`; set per call at
    `Server.Advanced/AgentIdentityCapture.cs:87`; `:101` clears it only when identity capture fails, so each call overwrites it; ambient "because there are roughly 50 chokepoint call sites"),
    `ToolGuidanceCollector`, `NearMissRecorder`.
  - `ToolCallHint` (`Common/ToolCallHint.cs:11`) is static; its catalog is a lazy reflection scan (`ToolSignatureCatalogReflection.cs:50`: loads
    the three tool assemblies by name, then scans the AppDomain); never assigned in production; tests override it `[NonParallelizable]`. It
    never consults the surface.
  - `GitHintText.Render` uses only static `ToolCallHint.Call`, no surface; applied by the hand-built decorator `GitHintApplyingOperations`
    (22 sites) and called directly at `GitTools.cs:122, 216, 237, 238`, `GitRemoteTools.cs:93, 142` (since Phase 5.1: `GitService.cs:90, 184,
    205, 206`, `GitRemoteService.cs:64, 113`).
  - Tests: `TestEngines.CreateProvider` and `TestTools` build `*Service` through DI plus `ActivatorUtilities`, with no `ActiveToolSurface`
    registered (it resolves to null); about 29 direct `new` of an `*Service` in at least 20 test files.
  - Registration precedents: AppDomain reflection scan (`McpToolSchemaPatcher.DiscoverToolMethods`, `:226`, 7+ callers), DI enumerable
    (`IToolSchemaPatch`, `:385`), a Common static slot filled at registration (`RepoQueryProvider.Current`, `RepoQuery.cs:49`, set at
    `EngineServiceCollectionExtensionsBasic.cs:50`). No `[ModuleInitializer]`.
  - No `FromException` or other factory on `SentinelCallToolResult<T>` (`:476-478`); `plan_shared_tool_execution_pipeline.md:36` cites a stale
    anchor (`:453`).

- **2026-11-28, Q50 = B (owner). D-Q50: C8 stays, with three clauses.** (1) Lowest common home: logic goes to the lowest project all its
  users can see, among `Engines.Core`, the flavors and area projects (`Engines.BuildTest`); example `MsBuildPins` stays in Engines.Basic.
  (2) No hubs: a class is admitted to `Engines.Core` only if its dependencies are already in `Engines.Core` or `Common`; a hub that both flavors
  need (`SymbolNavigationEngine`, `BasicRefactoringEngine`) is reached through an interface in `Engines.Core` and stays put. (3) Common callers
  first: engine logic in `Common` moves up only once no `Common` code calls it (`DocumentLookup.RequireDocument`: Phase 6). Why: C8 admits by
  usage, so without (2) a hub drags its closure into Core and makes it a second Common; (1) and (3) close the cases C8 left silent. Known bend:
  `SnippetErrorFormatter` entered `Engines.Core` in Phase 2 with 2 `ToolCallHint` lines; Phase 5 fixes it. Rejected: A (case by case).
- **2026-11-28, D-Q50 addendum (owner): families get sub-namespaces in `Common` and `Engines.Core`.** Going forward, code in both projects
  uses the project name as root plus one sub-namespace per family, so families become visible in `using` lines and can be reviewed later.
  Settles Q53 for `Common` and `Engines.Core` (Q53 narrowed to the other projects). Follows D-Q82's limits: no global `<Using>` for a family
  namespace (it would hide the use), a file holding several concepts is split first, full type names used as strings are checked. Scope of
  "going forward": Q91.

- **2026-11-28, Group 3 = row 1 (owner): Q38, Q62, Q61, Q60, Q51, Q87, Q66 = A.** Evidence: Q70, Q90.
  - **D-Q38: the mapper renders.** `ToolErrorMapper.ToResultError` gains the render step (reads the exception's `IEngineHint` list, renders,
    appends); every tool-level catch and `CallToolFailureHandler` already call it, so the wire output stays the same (owner direction
    2026-11-27). It takes the `Services.Core` namespace in Phase 4.0 and moves in 4.1b (D-Q67).
    Premise, hypothesis: its 2 `Common` callers (`ValidateAndApplyHelper.cs:133, 193`) can be cut or moved up in that plan.
  - **D-Q62: ambient render context.** The server filter adds the surface (or its callable check) to `ToolCallContext`, which already carries
    the tool name; no context means everything is callable (today's test behaviour, surface null). Why: 146 static call sites and the Q88
    constructor constraint rule out an explicit parameter; `AsyncLocal` is parallel-safe. Rejected: B (explicit).
  - **D-Q61: renderers found by a reflection scan.** A lazy, cached scan of a named assembly list (`Services.Core`, `Services.Basic`, later
    `Services.Advanced`), the `ToolSignatureCatalogReflection` pattern; works in tests built without DI. A coverage test asserts every `IEngineHint`
    record type has exactly one renderer. Rejected: a static slot filled at DI registration (about 29 test sites build with `new` and would lose
    rendering), one shared pattern match (needs both flavors' types), a render member on the fact (C5).
  - **D-Q60: explicit `Apply` for result facts.** The `*Service` or tool method calls `Apply(result)` (the `GitHintText.Apply<T>` shape); it holds
    the concrete result type, so the renderer fills the right field. Git's decorator stays. Rejected: marshaller (no surface, skipped in
    `passthrough`/`off`), filter (text only). Amended 2026-11-29 (owner, D-Q117, D-Q119): the `*Service` builds its envelope through the shared
    result builder in `Services.Core`, which calls `ApplyHints`.
  - **D-Q51: one mechanism.** A future `FromException` (shared-pipeline plan, not built) calls the mapper; the 134 tool-level catches stay (Q70).
    The pipeline plan is reshaped: its Step 4 (callable check into an engine helper) goes; its `SentinelCallToolResult.cs:453` anchor is stale.
  - **D-Q87: `Services.Core` references `Common` only.** It holds the mapper, the render entry points over `IOperationError`/`IOperationResult`,
    discovery, the role enum and table (D-Q52), renderers for facts emitted by `Common`, and later `ToolCallHint`. Renderers for Engines.Basic
    facts live in `Services.Basic`, for Engines.Advanced facts in `Services.Advanced`. `Tools.Advanced` references `Services.Basic` (as it references
    `Engines.Basic` today), so the Basic renderers are present in its outputs. Amended 2026-11-29 (D-Q118): the entry point is
    `Render(IReadOnlyList<IEngineHint>)` over `IHasEngineHints` and the exception base, not over `IOperationError`/`IOperationResult`.
  - **D-Q66: Phase 4.1 creates `Services.Core` and `Services.Basic`.** `Services.Core` gets the entry points, discovery and roles; `Services.Basic`'s first
    resident is the `DocTrailerEngine` renderer, so no renderer ever lives in `Tools.*`. `DocumentationService` is created in `Tools.Basic`
    (`ExtractClassWithForwarders` is same-project) and moves with the others in Phase 5.2. Rejected: B (`Services.Core` only).
- **2026-11-28, Q43 = A (owner). D-Q43: `Engines.Advanced` stops referencing `Engines.Basic`, as a goal reached through Phase 5.** Each Basic
  type it uses moves to `Engines.Core` once it passes C8 and D-Q50 (`DeclarationNotFoundDetail` and `RequireDocument` first; they are the Phase 5
  shared builders); the hubs `SymbolNavigationEngine` and `BasicRefactoringEngine` are reached through interfaces in `Engines.Core` (D-Q50
  clause 2; size unmeasured, each Phase 5 plan measures). The reference is cut in the slice that moves the last one; a Phase 5 "Done when" line
  records it. Rejected: B (stay additive), C (cut now, violates C8).

- **2026-11-28, Q59 = B (owner). D-Q59: the `ToolException` family rename is deferred until after Phase 6.** Why: it fixes a name, not a
  coupling (22 classes, 1,747 name matches, 623 exact-type asserts); after Phase 6 the family's final home is known. Phase 5's "Done when" loses
  the rename (roadmap change 5). Rejected: A (drop), C (now).
- **2026-11-28, Q55 = A (owner). D-Q55: known text defects get their own slice, right after the move slice, in the same plan.** The move slice
  stays provably text-neutral (pins unchanged); each defect slice changes its own pins. Applies to the four Appendix D defects of Phase 4.2 and
  to defects met later. Rejected: B (same slice).
- **2026-11-28, Q56 = A (owner). D-Q56: `StructuredDetail` stays** as structured facts built with the exception; a tool name inside it is filled
  by the tool layer per D-Q54 (`ImpactVerdict.SuggestedTool`). Rejected: B (render product).
- **2026-11-28, Q57 = B (owner). D-Q57: `EngineError`/`EngineErrorCode` fold into the exception family.** `SymbolWireResolver` (`:52-55`,
  `:83-86`, `:94-97`) throws typed exceptions instead of returning `SymbolResolution.Error`; its four readers
  (`SymbolWireResolver.ToResultError`, `RefactoringSignatureService.cs:117`, `WorkspaceProjectManagementService.cs:1047`, `DiscoveryEngine.cs:546-547`)
  catch or let the throw travel; `EngineError`, `EngineErrorCode` and the three unused codes go, with the `[TestCase]` inputs at
  `ErrorPolicySymbolWireResolverRouteTests.cs:37-39`. Why: one error carrier (D-Q48, typed-exceptions proposal). Placement (planner, not yet
  confirmed): a small Phase 5 plan of its own, with pins on the two tool paths first. Rejected: A (keep as result record, trim codes), C (leave).
- **2026-11-28, Q67 = A (owner). D-Q67: an exception-channel pilot, Phase 4.1b.** A small plan after 4.1 builds the exception plumbing (the
  mapper moves to `Services.Core` with the `ValidateAndApplyHelper` cut, the ambient context of D-Q62, discovery for exception facts) and converts
  one exception site from a tier-1 area, chosen by that plan. Phase 4.2 then carries no infrastructure. Rejected: B (4.2 proves it).
- **2026-11-28, Q53 = A (owner). D-Q53: every project uses "project root plus one sub-namespace per area" for new and moved code.** Existing
  code outside `Common` is not swept. Rejected: B (only `Common`, `Engines.Core`, `Services.*`).
- **2026-11-28, Q91 = B (owner). D-Q91: a family-by-family namespace sweep of `Common`, after Phase 4.0.** First slice: a family map (each
  `Common` file to its family, from roadmap Appendix B) committed as a reference doc. Then one text-neutral slice per family, easiest first
  (pure data, line endings, child process and paths): split multi-concept files first (`MoveType`), one `ChangeNamespace` (a folder move first
  where the family is not folder-aligned, hypothesis), check full type names used as strings, `HOLD` per slice. Why: the `using` lines show
  every cross-family dependency early, which is the evidence Phase 6 needs. Cost accepted: noisy diffs per family. Rejected: A (new and moved
  code only).

- **2026-11-28, Q92 = A (owner). D-Q92: text-neutral means identical output on the full surface.** On a restricted surface, a sentence that
  names an uncallable tool may switch to the next callable tool of its role or be dropped (both C6 fixes). Consequences: (1) per site, the
  role must resolve on the full surface (tests: surface null, all callable) to the tool the site names today, so role granularity follows
  today's pins and each area plan checks it per site; (2) each area plan adds one restricted-surface test per site kind. With D-Q55 this
  settles roadmap change 7. Rejected: B (strictly neutral, each site touched twice).
- **2026-11-28, Q89 deferred to the Phase 4.1 plan (owner).** The role-to-tools table is the starting shape; the 4.1 plan decides when the
  `[ToolRole]` attribute replaces it and whether the four hand-kept classifications go in the same plan. Superseded later on 2026-11-28
  (owner): Q89 moved to the tool-list review session (TODO.md; D-Q102); the 4.1 plan starts from the table and does not decide Q89.

- **2026-11-28, Group 6 deferred (owner).** The dead-end checks (Q93 emitter data, Q94 test rule, Q95 live check at startup and toolset
  enablement with its R8 dependency, Q96 direct tool naming in the tool layer) wait; they must be designed and built before Phase 5 ends (the strict test
  belongs to its "Done when"). Nothing decided so far depends on them. Two guardrails keep them buildable, stated as implementer defaults Q97
  and Q98. Planner sketch for the later session (not decided): a generated emitter map from a Roslyn call-graph pass, a co-location rule
  (a tool of role R is exposed whenever a tool that can emit R is), a shrink-only ratchet from Phase 4.1b, the live check logging gaps and
  listing them in `McpServerStatus`, R8 fixed first. **Superseded 2026-12-16:** designed and built as
  [plan_dead_end_checks.md](../plans/closed/plan_dead_end_checks.md) (no emitter map, no roles; R8 was already fixed; Q97 and Q98 dropped; Q96 stays out of scope).

- **2026-11-28, design review (plan-design phase 5).** Items 1-7 checked; result: items 3, 5, 7 pass; item 1 gap (renderer contract and
  result slot unnamed, default Q103); item 2 gaps (Git hints, Q101; the role table beside the existing lists, Q102; the scanned assembly list,
  default Q105); item 4 failure (render context on `ToolCallContext` adds tool-surface code to `Common`, Q99); item 5 hot-path check (default
  Q104); item 6 gap (where the rendered sentence goes, Q100). Item 7: the simplest version that meets the target is facts on the exception, the
  mapper renders, renderers name tools directly; roles (item 2, C6 ladder), shims (D-Q81), reflection discovery (about 29 `new` test sites) and
  the ambient context (146 static call sites) each answer a recorded constraint; the enabling refactors are already early steps (4.0, 4.1 pins
  and `DocumentationService`, 4.1b `ValidateAndApplyHelper` cut).
- **2026-11-28, Group 7 = A (owner): Q99, Q100, Q101, Q102.**
  - **D-Q99: the render context lives in `Services.Core`, not on `ToolCallContext`.** Reopens D-Q62 in part: an `AsyncLocal` ambient in
    `Services.Core` (implementer default name `HintRenderContext.Current`) holds the callable check; the server sets it per call beside
    `ToolCallContext` (`AgentIdentityCapture.cs:87`; corrected 2026-11-29: `:101` clears only on a failed identity capture, so each call
    overwrites the value rather than clearing it); no context means everything is callable. D-Q62's other parts stand (ambient, not
    explicit). `Common` gains nothing. Consequence: the mapper renders exception facts only once it sits in `Services.Core` (4.1b); Phase 4.1
    needs results only. Rejected: B (`Func` on `ToolCallContext`, item-4 exception), C (surface object on `ToolCallContext`).
  - **D-Q100: append only.** The rendered next-step sentence is appended after the diagnosis. Each area plan counts its sites whose next-step
    text is not at the end today; those get a re-order slice after the move slice that changes their pins (the D-Q55 pattern). The 4.1 pilot
    checks the three `DocTrailerEngine` sites first. Rejected: B (two-part message), C (placement on the fact, against C5).
  - **D-Q101: Git hints converge, in a small plan after Phase 4.1b and before Phase 5 ends.** `GitHint` implements `IEngineHint`, keys are
    renamed to situations, `GitHintText` renders through roles with the callable check, the decorator stays (D-Q60); the Git goldens pin the
    output on the full surface. Roadmap item added. Rejected: B (leave, item-2 exception), C (inside the 4.1 pilot).
  - **D-Q102: the role table beside the existing tool lists is an owner-approved, bounded item-2 exception.** Each area plan that adds a role
    checks the lists of [finding_hand_kept_tool_classification_lists.md](../findings/closed/finding_hand_kept_tool_classification_lists.md); the
    tool-list review session (TODO.md, 2026-11-28, which also takes Q89) removes the duplicates. Rejected: B (the 4.1 plan replaces one list).

- **2026-11-28, Group 8 = A (owner): Q106, Q107, Q108** (owner question: can carrying and building the hint keep more out of `Common`?).
  Building is already outside `Common` (renderers, roles, render context, the mapper from 4.1b); what stays is the carrier (`IEngineHint`, the
  slot on the exception base and on results), facts emitted by `Common` code, and until Phase 6 `ToolCallHint`, the catalog and
  `ActiveToolSurface`.
  - **D-Q106: no kernel project below `Common` in this proposal.** A project holding the exception base, `IEngineHint` and the result contract
    is the only way to move the carrier out of `Common`; it is recorded as an option for the Phase 6 proposal (whether `Common` ends as a
    kernel or dissolves). Rejected: B (create it before Phase 4.1).
  - **D-Q107: move a shared builder up before converting it, when no `Common` code calls it.** Phase 5 rule: such a builder moves to
    `Engines.Core` first, so its fact records are born outside `Common`; a builder that `Common` still calls is converted in place. Evidence:
    `DocumentLookup.RequireDocument` has no caller in `Common` (text search 2026-11-28: only its declaration, `DocumentLookup.cs:295`);
    `FileNotFoundMessage` is called by `DocumentLookup.Describe` (`:123`). Corrects D-Q50's example ("`RequireDocument`: Phase 6"); clause 3
    stands. Rejected: B (convert everything in place).
    Evidence corrected 2026-11-29 (readiness review; the rule stands): `RequireDocument` is a one-line forwarder; the throw point is
    `DocumentLookupResult.GetDocumentOrThrow` (`DocumentLookup.cs:87-99`), and it and `Describe` (`:108-123`, which calls
    `FileNotFoundMessage`) have `Common` callers (`:303`, `:486`). So `RequireDocument` does not qualify and is converted in place; D-Q50's
    example ("Phase 6") holds after all.
  - **D-Q108: the result-side slot stays uniform (confirms D-Q37 and the Q103 default).** One `EngineHints` slot on the result contract lets a
    generic check catch hints that no `Apply` rendered. Rejected: B (per-area properties, no generic check).

- **2026-11-29, readiness review round 1 (plan-design phase 8; fresh `explore-tier2`, sonnet):** "ready after fixes". Mechanical fixes applied
  (stale anchors after Phase 5.1, counts, the `AgentIdentityCapture.cs:101` reading, internal contradictions, roadmap "Done when" lines and
  status, reshape-list nits); D-Q107's evidence corrected (rule stands); eight design questions, Q109-Q116, settled below.
- **2026-11-29, Q109-Q116 = A (owner, all as recommended).**
  - **D-Q109: only fact-carrying results carry the slot.** Reopens D-Q108 and the Q103 default in part. Finding: the pilot's result records
    (`DocTrailerIdResult`, `DocCloseResult`, `DocTrailerScanResult`) are `init`-only and do not implement `IOperationResult`; about 70 types
    implement it with no shared base; `[JsonIgnore]` on an interface member is not inherited, and a default interface member cannot store a
    list. Design: a small interface `IHasEngineHints` in `Common`; each fact-carrying result implements it and declares its own `[JsonIgnore]`
    `EngineHints` property. `Apply` returns a `with` copy with the text filled in and `EngineHints` emptied, so an empty list means rendered. A
    result that reaches the marshaller with hints still in it is a forgotten `Apply`: tests fail on it, production logs a warning. D-Q108's
    generic check stands, through this interface. Rejected: B (the slot on `IOperationResult` across about 70 types, plus a rendered flag).
    Amended 2026-11-29 by D-Q121, D-Q124: the list is never emptied; a `HintsRendered` flag marks rendering (the rejected B was a flag on
    every `IOperationResult` type; the flag itself is now adopted on `IHasEngineHints` only); the check runs in the `SuccessData` setter,
    not the marshaller.
  - **D-Q110: a throw site attaches facts through an `init` property on the exception base.** Shape:
    `throw new ToolNotFoundException(msg) { EngineHints = [new DocHint(DocHintKey.IdNotFound)] }`; no subclass constructor changes. No wrapping
    constructor exists (the base has only `ctor(string)`), so a re-throw site copies the old exception's `EngineHints` itself when its area
    converts (Phase 5; reworded 2026-12-02 by D-Q5 of `plans/closed/plan_services_exception_channel_pilot.md`; makes the Q58 default concrete). The
    sites are listed in `references/reference_exception_wire_routes.md`. Rejected: B (an optional constructor parameter through
    the 23 subclasses).
    Anchors moved since this proposal was written (checked 2026-12-02 at aee5ea57): the two `Common` mapper callers
    (`ValidateAndApplyHelper.cs:133, 193`) are now kernel calls at `ValidateAndApplyService.cs:75, 135`; `BatchEditFailure` is at
    `ToolException.cs:346` and is built in `DeclarationModifierEngine.cs`; the render context is set at
    `ServiceRegistrationExtensionsBasic.cs:1032`.
  - **D-Q111: Phase 4.0 splits `ToolErrorMapper` out of `ToolException.cs`; every exception-to-wire-text route is inventoried in 4.1b.**
    `ToStructuredDetail` stays in `Common` as a kernel helper (callers `ToolException.cs:96`, `:200`, Engines.Basic
    `RefactoringToolHelpers.cs:101, 179, 192`, Tools.Basic `WorkspaceReadNavigationService.cs:286, 399`). `ToResultError` and `ToErrorMessage`
    (caller `AsyncifyTools.cs:3964`, bypasses `ToResultError`) take the `Services.Core` namespace in 4.0 and move in 4.1b. The 4.1b plan starts
    with an inventory of every route from an exception to wire text (known: `ToErrorMessage`; the two `WorkspaceReadNavigationService` callers,
    which build a `ResultError` without a throw; `BatchEditFailure` items, record at `ToolException.cs:413`, whose messages are built from
    `ex.ErrorCode` and `ex.Message` at 24 sites in `MemberRefactoringEngine.cs`, for example `:1051`, `:1556`); each route renders hints or is
    listed as an accepted gap. Rejected: B (move the whole mapper in 4.1b).
  - **D-Q112: Git placement is the renderer's choice for results; append-only (D-Q100) applies to exception messages.** Narrows D-Q100. Finding:
    `GitHintKeySlots` (`Git/GitHintTypes.cs:203-263`) maps each key to a slot (error detail, note prefix or suffix, inline `[[hint:Key]]`
    tokens in the middle of message text); the Git types are `internal`. Design: the key-to-slot map moves from `Git` to the Git renderer in
    `Services.Basic` (which references `Git`), so Phase 4.1c stays text-neutral; the Git fact types become public; Q98's Git exemption ends with
    4.1c. The 4.1c plan decides the inline tokens (keep, or replace with prefix/suffix), the about 25 key names and the three bare tool names
    at `GitEngine.cs:1986, 1987, 2002`. Rejected: B (append-only for Git too, with pin changes in 4.1c).
  - **D-Q113: a role-table entry is a named record; a missing renderer omits and warns.** An entry holds the tool name plus fixed arguments that
    belong to the tool (for example `ProjectDoc` with `action: "trailers"`, `DocTrailerEngine.cs:312, 406, 812`); facts supply the dynamic
    arguments by name. A fact with no renderer at run time: the next-step sentence is omitted and a warning logged, never a throw on the error
    path; the coverage test (D-Q61) catches it in CI. Project references: `Services.Core` -> `Common` (D-Q87); `Services.Basic` -> `Services.Core`,
    `Engines.Basic`, `Git`; `Tools.Basic` and `Tools.Advanced` -> `Services.Basic`; `Server.Advanced` -> `Services.Core` directly (to set the render
    context). Rejected: B (names only; each renderer adds the fixed arguments).
  - **D-Q114: checklist item-11 exception (owner-approved): migration pins are literal full sentences.** The Q73 pins are golden text through
    the tool; pinning against the renderer's own constant would be circular. They live at tool level only; once an area is done its tests
    assert facts (Q69). Rejected: B (pins reference shared constants).
  - **D-Q115: checklist item-5 exception (owner-approved): a new hint is an edit in two layers** (the fact in the engine, the renderer in
    `Service`). The cost D-Q37 accepted, now recorded as its own exception. Rejected: B (reject, which reopens D-Q37).
  - **D-Q116: the proposal settles mechanisms; each phase plan settles names, files, tests, fixtures and site lists.** The success criterion
    reads "no new mechanism question" (Motivation). Left to the 4.1 plan's grounding: the pilot's key enum and records, test class names and
    fixtures, the restricted-surface fake; to the 4.1b plan: the tier-1 site. The pilot's own policy wording ("then correct the ID",
    `DocTrailerEngine.cs:312`; "then retry with the exact ID", `:406`) is a defect slice of the 4.1 plan under D-Q55. Rejected: B (the proposal
    also fixes the pilot's names and test table).

- **2026-11-29, readiness review round 2 (same reviewer):** "ready after fixes". Round-1 findings fixed except two counts (now fixed: the
  family is 24 classes, the base and 23 subclasses; the Basic `*Service` count is 18 plus `DocumentationService`). New: the forgotten-`Apply` check
  at the marshaller cannot see results that `DocumentationTools.ToToolResult` (`:645-693`) folds into a `ResultError`, which is the path of
  two of the three pilot sites (`DocTrailerEngine.cs:406`, `:812`), and the marshaller is skipped in `passthrough`/`off` (Q117); `Apply` was
  described both as the in-place `GitHintText.Apply<T>` (`GitHintText.cs:72-134`) and as a `with` copy, and the entry points still named
  `IOperationResult`/`IOperationError` (Q118); the D-Q111 route list missed two callers and cited `BatchEditFailure` at its record only
  (fixed in D-Q111).
- **2026-11-29, Q117-Q121 (owner).**
  - **D-Q117 (B): a shared result builder in `Services.Core`, built in Phase 4.1 and adopted area by area.** The `*Service` turns a fact-carrying
    result into its envelope (success or error fold) only through the builder; the builder finds the result type's `ApplyHints` (discovery,
    D-Q61) and runs it, so the hint step cannot be skipped by code that uses the builder. The pilot replaces `DocumentationTools.ToToolResult`
    with it. Only fact-carrying types need it, so there is no sweep: each area plan routes its own results through it, the Advanced tool
    classes in their own pass (D-Q78). Residual: an envelope built by hand for a fact-carrying type; the `HintsRendered` check (D-Q121) catches
    it in the `SuccessData` setter (D-Q124), the tool-level pins (Q73) on the error path. Overlap: the builder is the first piece of
    `plan_shared_tool_execution_pipeline.md` (reshape list). Rejected: A (pins plus a best-effort marshaller check, B as a follow-up; the pilot
    would build the hand-written fold twice), C (pins only). Amended 2026-11-29: the builder finds the applier through
    `IResultHintApplier<TResult>` (D-Q122) and accepts every result type (Q126).
  - **D-Q118 (A): one render entry point; per-type `ApplyHints` in the area renderer.** `Services.Core` exposes `Render(IReadOnlyList<IEngineHint>)`
    returning the sentences in fact order, nulls dropped. The mapper joins and appends them to the exception message (D-Q100). Each fact-carrying
    result type has an `ApplyHints` in its area's renderer class in `Services.Basic` (example: `DocTrailerHintRendering.ApplyHints(DocCloseResult r)
    => r with { Error = ..., HintsRendered = true }`), called by the builder (D-Q117). "The `GitHintText.Apply<T>` shape" means only an explicit
    call on the concrete type; Phase 4.1c decides whether Git results switch to copies or keep being filled in place. The entry points work over
    `IHasEngineHints` and the exception base, not `IOperationResult`/`IOperationError`. Rejected: B (one generic `Apply<T>` with a placement
    registered per renderer). Amended 2026-11-29 (D-Q122): `ApplyHints` is an implementation of `IResultHintApplier<TResult>`
    (`TResult ApplyHints(TResult result)`) on the area renderer class, not a static method.
  - **D-Q119: the per-type method is named `ApplyHints`** (plural: a result can carry several facts). Replaces "`Apply`" in D-Q60, D-Q109 and the
    Proposal section.
  - **D-Q120: the marshaller stays unaware of the tool surface** (owner question; planner answer, no objection raised). Only the code that
    writes a sentence needs the callable check, and with D-Q117 that is the builder reading the render context (D-Q99). The marshaller is in
    `Common`, which must not see the render context; it is skipped in `passthrough`/`off` and for tools the factory did not build, and it never
    sees folded errors, so it would be a second, partial render point. (The `HintsRendered` check moved from the marshaller to the
    `SuccessData` setter, D-Q124.)
  - **D-Q121: a `HintsRendered` flag marks rendering; `EngineHints` is never emptied.** Reopens D-Q109 in part. `IHasEngineHints` carries
    `EngineHints` (set by the engine, never cleared; an empty list means "no next step") and `bool HintsRendered` (set to `true` only by
    `ApplyHints`), both `[JsonIgnore]`. The forgotten-render check is `EngineHints.Count > 0 && !HintsRendered`: tests fail, production logs a
    warning. Why (owner): emptying gave one property two meanings and lost the facts after rendering, so tool-level tests could not assert which
    fact was rendered and logs could not record it. Exceptions carry no flag; every exception-to-wire route is inventoried in 4.1b and either
    renders hints or is listed as an accepted gap (D-Q111). `ApplyHints` returns its input unchanged when `HintsRendered` is already `true`, so a
    second call cannot append the sentence twice. Where the check runs: D-Q124.

- **2026-11-29, readiness review round 3 (same reviewer):** "ready after fixes". Earlier findings fixed. Three mechanism gaps (Q122-Q124) and
  stale wording (P:202 count, D-Q87 and D-Q109 without amendment notes, Q103 without `HintsRendered`, an Alternatives row naming `Apply`,
  roadmap 4.1 "Done when", `ApplyHints` idempotence, D-Q121's "only route" claim), fixed here. Q125 raised by the owner's wire-risk question.
- **2026-11-29, Q122-Q125 = A (owner, dialog).**
  - **D-Q122: `ApplyHints` is found through an interface.** `IResultHintApplier<TResult> where TResult : IHasEngineHints`, one method
    `TResult ApplyHints(TResult result)`, in `Services.Core`; area renderer classes in `Services.Basic` implement it; the D-Q61 discovery scan (same
    assembly list, Q105) finds them. A coverage test asserts every `IHasEngineHints` type has exactly one applier. No applier at run time: the
    builder logs a warning and returns the result unrendered, so the `HintsRendered` check reports it. Rejected: B (a static method found by
    name through reflection; fails silently on a typo or signature change).
  - **D-Q123: the `*Service` passes the error rule to the builder.** Shape:
    `Build(r, error: x => x.Error is null ? null : new ErrorFold(ToolErrorCode.InvalidArgument, x.Error))`, with `ErrorFold` a small named
    record (code, message). The builder runs `ApplyHints` first, then the rule, so the error message already holds the next-step sentence;
    `null` means success (`SuccessData = result`). The per-type knowledge in today's `DocumentationTools.ToToolResult` (`:645-693`) moves
    into these rules; result types gain no members, so the wire is untouched (C2). The `ProjectDoc(action: "list")` sentence that
    `ToToolResult` writes itself is tool-layer text and stays as direct naming until Q96 is settled (Q98 binds fact renderers only). A wrong
    rule that returns `null` for an error is caught by the tool-level pins, which assert `IsError` and the message (Q73). Rejected: B (results
    implement an interface supplying code and message; an implicit public member would put it on the wire).
  - **D-Q124: the forgotten-render check runs in the `SentinelCallToolResult<T>.SuccessData` setter** (`Common`, which sees
    `IHasEngineHints`): a fact-carrying object with `HintsRendered == false` throws in Debug builds and logs a warning in Release. It catches
    hand-built envelopes everywhere, tool-level tests included; the marshaller check is dropped. A hand-built error fold (DTO text copied into
    a `ResultError`) escapes it; the pins cover that. Premise (hypothesis, the 4.1 plan verifies): tests build Debug and the launched server
    Release; otherwise the switch is an explicit static flag that the test setup turns on. Rejected: B (marshaller only, server-level tests
    only).
    Cite corrected 2026-11-29: `SuccessData` is declared on the two-parameter base `SentinelCallToolResult<TSuccess, TError>` as an `init`
    auto-property (`SentinelCallToolResult.cs:339-342`); the check needs a backing field and a custom `init` accessor, which also runs on
    deserialization and on every object initializer (the 4.1 plan confirms deserialization does not hit it with unrendered facts).
  - **D-Q125: a central serializer guard keeps the fact members off the wire.** `SharedJsonOptions` (`Common`, `SharedJsonOptions.cs:19`,
    which serializes tool results) gets a type-info modifier that drops the `IHasEngineHints` members (`EngineHints`, `HintsRendered`) from
    every type, so a forgotten `[JsonIgnore]` is harmless; a test serializes every `IHasEngineHints` type and asserts neither key appears.
    Complements D-Q65's schema test, which does not check serialized responses. Rejected: B (the test only).
    Anchor corrected 2026-11-29 (readiness round 4; the decision stands): `SharedJsonOptions` does not carry tool results on the wire (its
    `Default` serves `LargeResultHelper` and `PersistentWorkspaceManager`, `Compact` the stamps, echo and path rewriter). The known wire
    options are `SentinelToolFactory.WireSerializerOptions` (`SentinelToolFactory.cs:73-83`, built from `McpJsonUtilities.DefaultOptions`;
    passed to `ToolResultMarshaller.MarshalAsync`, `:91`; used by `LargeResultOffloadFilter.cs:268`); which options the SDK uses for a result
    the marshaller skips is unverified. So the modifier goes on every options object that serializes tool results; the 4.1 plan inventories
    them first, and the serialization test runs through the real tool-call path, not against one options object.
- **2026-11-29, readiness review round 4 (same reviewer):** "ready after one fix". Round-3 items fixed. F1, the D-Q125 anchor, corrected
  above; F2, the `SuccessData` cite, corrected in D-Q124's note; F3 became Q126; F4, two stale references to the static-looking `ApplyHints`,
  got amendment notes in D-Q117 and D-Q118.
- **2026-11-29, Q126 (implementer default, stated here): one fold path.** The shared result builder accepts every result type
  (`Build<T>(T result, Func<T, ErrorFold?> error) where T : class`) and calls an applier only when `T` implements `IHasEngineHints`, so
  `DocumentationTools.ToToolResult` goes entirely, including the three non-fact types (`DocReadResult`, `DocWriteResult`, `DocListResult`),
  and no second fold path stays beside it. `ProjectDocCore` returns a bare `object`, so the builder resolves the applier by the result's
  runtime type (the discovery map is keyed by type), not by the static `T`; a call with `T = object` still renders.
- **2026-11-29, Readiness (plan-design): independent review clean at df2b36b7.** Round 5 of the same `explore-tier2` (sonnet) reviewer:
  "ready", no blocking or should-fix finding. Its one plan-level nit (runtime-type dispatch for `object` results) is folded into Q126 above;
  the other (body text under correction notes in D-Q117 and D-Q125) follows the file's note-after-body pattern and stays.
- **2026-12-03, amendments from the Phase 4.1c design session (owner).** Full entries and evidence:
  [plan_git_hints_onto_fact_channel.md](../plans/closed/plan_git_hints_onto_fact_channel.md) (labels D16-D20 there) and
  [plan_render_hints_at_top_layer.md](../plans/closed/plan_render_hints_at_top_layer.md).
  - **Architecture rule (D17).** Inputs flow down, results and typed facts flow up; no layer reads state from above at run time; call
    identity for logging, telemetry and attribution (`ToolCallContext`) is the one ambient exception. Now in CLAUDE.md "Architecture".
  - **Render point moves up (D16, D18).** Hints render in a new project `RoslynSentinel.Rendering` between `Tools.*` and `Server.*`:
    results in a decorating `IToolResultMarshaller`, exceptions in `CallToolFailureHandler`, with the surface passed explicitly. This
    supersedes, once the render plan is built: D-Q60 (render in the `*Service`; its rejection of the marshaller was partly stale: the
    hook runs in `passthrough`, only `off` skips it), D-Q38 (the mapper renders; it now attaches facts), D-Q62 and D-Q99
    (`HintRenderContext`), D-Q66 and D-Q87 (renderers in `Services.*`), D-Q117 and D-Q118 (the builder applies hints; it now folds
    and copies facts), and the `SuccessData`-setter check of D-Q124 (moves to the render point). Mode `off` shows no hint sentences
    (accepted: it exists to see raw SDK responses).
  - **Typed call arguments (D20).** Each tool gets a `<Tool>CallArgs` type beside it in `Tools.*` (interface `IToolCallArgs`,
    arguments `CallArg<TTool>`), so renderers build calls without string names; one test checks every such type against the tool
    catalog. How this relates to roles (D-Q52, Q98) and `proposal_tool_role_attribute.md` is open in the render plan.
  - **Git text (Phase 4.1c only).** D-Q92's "identical on the full surface" is replaced for Git by "same information" (same error
    code, diagnosis facts and next steps; wording and field free; new text pinned verbatim; old versus new compared once in a table).
    D-Q112's slot-map move is replaced by removing the inline tokens and the slot map. Other phases choose per plan.

- **2026-12-17, addendum to D-Q50 (owner, roadmap Q18): clause 2 is dropped.** `*.Core` is the foundation, sliced vertically
  (workspace management and simple navigation), so a hub that is foundation code moves into `Engines.Core` instead of being
  reached through an interface: `SymbolNavigationEngine` moved there (bfcdd649f). Why: the interface would pull the result
  types into `Core` anyway. Clause 1 (lowest common home) stays. Wherever this doc says hubs stay put or are reached through
  interfaces (D-Q43, Current design), this entry wins.

## Current design

**Partly superseded.** The end state is "Target state" in
[plan_roadmap_layering_and_project_splits.md](../plans/plan_roadmap_layering_and_project_splits.md) (owner, 2026-12-15); it wins where
this section differs. No longer true below:

- `ApplyHints`, `HintsRendered`, `IHasEngineHints` and rendering in `Services.*`: hints are rendered by `RoslynSentinel.Rendering` (amended
  2026-12-03), and results carry facts through `IHasFacts`.
- Tool roles and the fallback ladder (D-Q52, D-Q63, D-Q102, D-Q113, Q97, Q98): never built, dropped.
- Identical text on the full surface (D-Q92): text, wire and golden changes toward the target state are fine, and are listed.
- The kernel project below `Common` (D-Q106): closed, `Common` stays.
- The `ToolException` rename after Phase 6 (D-Q59): replaced by the exception taxonomy, Phase 5.3.

- **Built (read with the note above):**
  - Engines keep their diagnosis sentences and stop naming tools (D-Q75); parameter labels stay, wording passed into engines goes (D-Q76).
  - Next steps travel as per-area fact records on one kernel slot (`IEngineHint`, D-Q86), on the one existing exception family and on results (D-Q37, D-Q48); the
    types are public, the carrier is in `Common`, area records sit beside their emitter (D-Q65).
  - Wire fields that name a tool are filled by the tool layer from a fact (D-Q54).
  - A new `Services` layer sits between the engines and the MCP tool classes. `RoslynSentinel.Services.Core` holds the render function, the hint
    machinery and the shared helpers; the Basic `*Service` classes later move to `RoslynSentinel.Services.Basic` (D-Q79, D-Q49).
  - Tool-layer types get their `Services.Core` namespace before they move, starting with a pilot on the hint machinery (D-Q82).
  - When a callable check leaves an engine, the old signature lives on as a shim in the layer (D-Q81).
  - Remaining violations are tracked by marking members `[Obsolete]` and counting references (D-Q83).
  - The Basic side is converted first; the Advanced projects last, on master (D-Q78).
  - The 14 unsplit Basic tools get an `*Service` in five slices, `DocumentationTools` first with the pilot (D-Q85).
  - `Engines.Core` admits by C8 plus three clauses: lowest common home, no hubs (interfaces instead), Common callers first; `Common` and
    `Engines.Core` use one sub-namespace per family (D-Q50).
  - `ToolErrorMapper.ToResultError` is the render point for exceptions and moves to `Services.Core`; results render through `ApplyHints`, called by the shared result builder; the render
    context is ambient; renderers are found by a reflection scan of the `Services.*` assemblies; `Services.Core` references only `Common`; Phase 4.1
    creates `Services.Core` and `Services.Basic` (D-Q38, D-Q60, D-Q62, D-Q61, D-Q87, D-Q66); `FromException` will reuse the mapper and the tool-level
    catches stay (D-Q51).
  - `Engines.Advanced` loses its `Engines.Basic` reference through Phase 5: helpers move to `Engines.Core`, hubs get interfaces (D-Q43).
  - The tool layer maps each situation key to a shared role; the role's tools are tried in order with `ActiveToolSurface.IsCallable`, and the
    next-step sentence is omitted when none is callable (D-Q52, D-Q63, D-Q64).
  - The render context is an `Services.Core` ambient beside `ToolCallContext`, not on it (D-Q99, reopens D-Q62 in part); the rendered sentence is
    appended, and sites with mid-message next steps get re-order slices (D-Q100); Git's hints converge onto `IEngineHint` and roles after 4.1b
    (D-Q101).
  - `Common` keeps only the carrier (D-Q106 defers a kernel project to Phase 6); a shared builder with no `Common` caller moves to
    `Engines.Core` before it is converted (D-Q107; `RequireDocument` does not qualify).
  - Only fact-carrying results implement `IHasEngineHints` (D-Q109, reopens D-Q108 in part); the `*Service` builds their envelope through a
    shared result builder in `Services.Core`, which calls the type's `ApplyHints` (D-Q117, D-Q119); `ApplyHints` returns a copy with the text
    filled in and `HintsRendered = true`, the facts kept; facts present and not rendered is a forgotten render (D-Q121). One render entry point
    returns the sentences (D-Q118). `ApplyHints` is found through `IResultHintApplier<TResult>` (D-Q122); the `*Service` passes the error rule
    (`ErrorFold`) to the builder (D-Q123); the check runs in the `SuccessData` setter (D-Q124); every tool-result serializer options object drops the fact members
    centrally (D-Q125). The marshaller stays unaware of the tool surface (D-Q120). Throw sites attach facts through an `init`
    property on the exception base; a re-throw site copies them when its area converts (D-Q110).
  - Phase 4.0 splits `ToolErrorMapper` out of `ToolException.cs` (`ToStructuredDetail` stays in `Common`); 4.1b inventories every
    exception-to-wire-text route (D-Q111).
  - Git result placement is the Git renderer's choice; its key-to-slot map moves to `Services.Basic` (D-Q112, narrows D-Q100).
  - Role-table entries are named records (tool plus fixed arguments); a fact with no renderer is omitted with a warning (D-Q113).
  - Known text defects get their own slice after the move slice (D-Q55); `StructuredDetail` stays (D-Q56); `EngineError` folds into the
    exception family (D-Q57); an exception-channel pilot (Phase 4.1b) precedes Phase 4.2 (D-Q67); the `ToolException` rename waits until
    after Phase 6 (D-Q59).
  - Namespaces: project root plus one sub-namespace per area for new and moved code everywhere (D-Q53); `Common` gets a family-by-family
    sweep after Phase 4.0, starting with a family map (D-Q91).
  - Text-neutral means identical output on the full surface; a restricted surface may switch or drop a sentence naming an uncallable tool
    (D-Q92).
  - Facts carry their key as an enum literal at construction; renderers name tools only through roles (Q97, Q98; both dropped, roles were never built).
  - The proposal settles mechanisms; phase plans settle names, files, tests and site lists (D-Q116).
- **Left out:** moving every sentence to the tool layer; a second exception hierarchy; a branch that severs the Advanced projects; `*Service`
  extraction as a prerequisite; an interface per engine; a text-search ratchet as the main ledger.
- **Exceptions to the design checklist (owner-approved):** three. D-Q102 (item 2: the role table beside the existing tool lists, bounded by
  the tool-list review); D-Q114 (item 11: literal full-sentence migration pins at tool level); D-Q115 (item 5: a new hint is an edit in two
  layers).
- **Deferred:** the role table's future (Q89, moved 2026-11-28 from the Phase 4.1 plan to the tool-list review session, owner); dead-end checks, test and live (Q93-Q96, before Phase 5 ends).
- **Still open:** none.
- **Progress since the decisions:** D-Q85 slices 2-5 are built (roadmap Phase 5.1 complete, 2026-11-28); slice 1 (`DocumentationTools`) stays
  in the Phase 4.1 plan.

## Proposal

All of this section is decided; labels point at the Decision entries. It covers the five topics of roadmap Phase 3, the rollout outline, the
pilot's test approach and the reshape list.

### Target in one paragraph

An engine (or engine-like code in `Common`, or `Git`) writes what went wrong in code terms and attaches typed next-step facts; it never names
a tool, never takes a callable check and never calls `ToolCallHint` (D-Q75, D-Q76). The `Services` layer, between the engines and the MCP tool
classes, turns each fact into a role, picks the first callable tool of that role, and writes the next-step sentence after the diagnosis; if no
tool of the role is callable, the sentence is left out (D-Q52, D-Q63, D-Q100). On the full surface the wire text is identical to today's
(D-Q92).

### (a) How facts travel

- **Carrier.** `IEngineHint` (D-Q86), a kernel interface in `Common` (D-Q65; D-Q106 leaves a kernel project below `Common` to Phase 6).
- **Exceptions.** The existing `ToolException` hierarchy is the one family (D-Q48). Its base gains an `EngineHints` list, empty by default,
  set by the throw site through an `init` property (`throw new ToolNotFoundException(msg) { EngineHints = [...] }`); no subclass constructor
  changes (D-Q37, Q103, D-Q110). Area exceptions live with their area (C4); typed payload properties per subtype stay (C3). A re-throw
  copies the old exception's hints when its area converts (Q58, D-Q110 as reworded; no wrapping constructors exist). `SuggestedTool` on `ToolTargetIneligibleException` is marked `[Obsolete]` and goes (D-Q83).
  `EngineError`/`EngineErrorCode` fold into the family (D-Q57). The family keeps its name until after Phase 6 (D-Q59).
- **Results.** A result type that carries facts implements `IHasEngineHints` (`Common`) and declares its own `[JsonIgnore]` `EngineHints`
  and `HintsRendered` properties, never serialized (C2). The engine sets `EngineHints`; nothing clears it; an empty list means "no next step".
  `ApplyHints` returns a `with` copy with the text filled in and `HintsRendered = true` (unchanged if already rendered). A result with facts and
  `HintsRendered == false` assigned to `SuccessData` is a forgotten render (Debug throws, Release logs a warning) (D-Q109, D-Q121, D-Q124,
  D-Q108). Every serializer options object that carries tool results (known: `SentinelToolFactory.WireSerializerOptions`) drops both members
  from every type, so a forgotten `[JsonIgnore]` cannot leak them (D-Q125).
- **Fact records.** Public, per area, beside the code that emits them (D-Q65). Each area has a key enum named for the situation, never for a
  tool (D-Q37); a fact is built with its key as an enum literal at the construction site (Q97, dropped: no static emitter analysis). One test checks that no fact type is reachable
  from a wire schema (D-Q65).
- **Diagnosis text.** Stays in the engine, with no tool name, toolset, mode or call syntax; an engine may name its own parameters and echo a
  label the caller passes; hint strings and message-building functions passed into engines go (D-Q75, D-Q76).
- **Wire fields that name a tool** (`ImpactVerdict.SuggestedTool`, `AppliedChangeSummary.Note`) stay on the wire and are filled by the tool
  layer from a fact (D-Q54); `StructuredDetail` stays as structured facts (D-Q56).

### (b) The projects

- **Layering** becomes `Common` <- `Git` <- `Engines.*` <- `Services.*` <- `Tools.*` <- `Server.*` (D-Q49). The CLAUDE.md line changes in the
  plan that creates the first `Service` project (Phase 4.1).
- **`RoslynSentinel.Services.Core`** references `Common` only (D-Q87). It holds the exception mapper, the render entry point
  (`Render(IReadOnlyList<IEngineHint>)`, D-Q118), the shared result builder (D-Q117), renderer discovery, the role enum and role table, the render context, renderers for facts emitted by
  `Common`, and later `ToolCallHint` and the signature catalog.
- **`RoslynSentinel.Services.Basic`** holds renderers for Engines.Basic and Git facts and, from Phase 5.2, the Basic `*Service` classes (D-Q79, D-Q49,
  D-Q112). `Tools.Advanced` references it, as it references `Engines.Basic` today.
- **References** (D-Q113): `Services.Core` -> `Common`; `Services.Basic` -> `Services.Core`, `Engines.Basic`, `Git`; `Tools.Basic` and `Tools.Advanced`
  -> `Services.Basic`; `Server.Advanced` -> `Services.Core` directly, to set the render context. A later `Services.Advanced` holds renderers for Engines.Advanced facts.
  Phase 4.1 creates `Services.Core` and `Services.Basic`, so no renderer ever lives in `Tools.*` (D-Q66). Renderers are per-area classes, never
  additions to the `*Service` classes over 1,500 lines (D-Q79).
- **`Engines.Core`** admits by C8 plus three clauses: lowest common home, no hubs (a hub both flavors need is reached through an interface in
  `Engines.Core`), `Common` callers first (D-Q50). A shared builder that no `Common` code calls moves to `Engines.Core` before it is converted
  (D-Q107). `RequireDocument` does not qualify: its throw point `DocumentLookupResult.GetDocumentOrThrow` has `Common` callers, so it is
  converted in place.
- **`Engines.Advanced`** stops referencing `Engines.Basic` through Phase 5: the Basic types it uses move to `Engines.Core` once they pass D-Q50,
  the hubs get interfaces, and the reference is cut in the slice that moves the last one (D-Q43).
- **Every Basic tool class** forwards to an `*Service` (D-Q85; slices 2-5 built, slice 1 in Phase 4.1; `AdminTools`, `ServerStatusTools`,
  `ToolsetControlTools` wait for Phase 6).

### (c) The render points

- **Exceptions:** `ToolErrorMapper.ToResultError` renders: it reads the exception's `EngineHints`, renders each and appends the sentences
  (D-Q38, D-Q100). Every tool-level catch and `CallToolFailureHandler` already call it, so none of its 146 call sites change. Phase 4.0 splits
  `ToolErrorMapper` out of `ToolException.cs`; the mapper renders through the one entry point and appends the joined sentences (D-Q118).
  `ToStructuredDetail` stays in `Common` as a kernel helper (`Common` exceptions and
  `RefactoringToolHelpers` call it); `ToResultError` and `ToErrorMessage` take the `Services.Core` namespace and move to `Services.Core` in Phase 4.1b,
  after the two `Common` callers (`ValidateAndApplyHelper.cs:133, 193`) are cut or moved up (D-Q111, D-Q67; that the cut is possible is a
  hypothesis of the 4.1b plan). The 4.1b plan first inventories every route from an exception to wire text (`ToErrorMessage`,
  `BatchEditFailure` per-item messages, `ToolException.cs:413`); each renders hints or is listed as an accepted gap (D-Q111).
- **Results:** the `*Service` turns a fact-carrying result into its envelope (success or error fold) through the shared result builder in
  `Services.Core`; the builder finds the type's `IResultHintApplier<TResult>` (D-Q122) and calls its `ApplyHints`, which lives in the area's
  renderer class and returns a copy with the text filled in and `HintsRendered = true`; then it applies the error rule the `*Service` passed
  (`ErrorFold` or null for success, D-Q123) (D-Q60 as amended, D-Q117, D-Q118, D-Q119, D-Q121). Adoption is per area: only fact-carrying
  types need the builder. Git's decorator stays; 4.1c decides whether Git results switch to copies. Append-only (D-Q100) binds exception messages; for a result, where the
  sentence goes is the renderer's choice, since `ApplyHints` fills fields of a known type (D-Q112).
- **`FromException`** of `plan_shared_tool_execution_pipeline.md`, if built, calls the mapper; the 134 tool-level catches stay (D-Q51).
- **Render context:** an `AsyncLocal` ambient in `Services.Core` (default name `HintRenderContext.Current`) holding the callable check, set per
  call by the server beside `ToolCallContext` (`AgentIdentityCapture.cs:87`); no context means everything is callable, which is how
  tests run (D-Q62, D-Q99). The callable rule is `ActiveToolSurface.IsCallable` as it is (D-Q64; R8 was its own item, fixed 2026-11-24).
- **Discovery:** renderers implement `IEngineHintRenderer<TFact>` (one method returning the sentence or null) and are found by a lazy, cached
  reflection scan of one constant list of `Services.*` assemblies (D-Q61, Q103, Q105). A coverage test asserts that every `IEngineHint` record
  type has exactly one renderer. No reflection per call (Q104). A fact with no renderer at run time is omitted with a logged warning, never a
  throw on the error path (D-Q113).

### (d) The vocabulary for "kind of next step"

Each area renderer maps its situation key to a role; one role enum and one ordered role-to-tools table live in `Services.Core`; the render uses
`ToolCallHint.Call` (D-Q52). A table entry is a named record: the tool name plus fixed arguments that belong to the tool (`ProjectDoc` with
`action: "trailers"`); facts supply the dynamic arguments by name (D-Q113). The renderer tries the role's tools in table order and omits the next-step sentence when none is callable
(D-Q63). Fact renderers name tools only through roles (Q98). Roles come from `proposal_tool_role_attribute.md`; the pilot needs about one,
each area plan adds its own, and per site the role must resolve on the full surface to the tool the site names today (D-Q92). The table sits
beside the existing hand-kept tool lists as an owner-approved, bounded item-2 exception (D-Q102); when the `[ToolRole]` attribute replaces the
table is settled by the tool-list review session (Q89, TODO.md). Git's hints converge onto this vocabulary in Phase 4.1c (D-Q101): the Git
fact types become public, the key-to-slot map moves to the Git renderer in `Services.Basic`, and Q98's Git exemption ends (D-Q112).

### (e) The namespace convention

- Every project uses "project root plus one sub-namespace per area" for new and moved code; existing code outside `Common` is not swept
  (D-Q53).
- `Common` gets a family-by-family sweep after Phase 4.0, starting with a family map as a reference doc (D-Q91); `Common` and `Engines.Core`
  use one sub-namespace per family (D-Q50 addendum).
- Namespace first: tool-layer types in `Common` and Engines.Basic take their `RoslynSentinel.Services.Core.<Area>` namespace before they move; a
  `using` of an `Service` namespace below the layer is the visible violation (D-Q82). Pilot: `ToolCallHint` and the signature catalog. No global
  `<Using>` for these namespaces; a multi-concept file is split first; each rename checks full type names used as strings. `ToolException.cs`
  splits three ways: the kernel family keeps its namespace, area exceptions take their area's, `ToolErrorMapper` takes the layer's (split out
  and renamespaced in Phase 4.0, moved in 4.1b, D-Q111).

### Migration mechanics

- **Old signatures as shims.** When a callable-check parameter leaves an engine member, the engine's own overload is deleted in the same slice
  and the old signature lives on in the `Services` layer: an extension method, a static class, or for `SymbolNavigationEngine` a wrapper holding the
  engine and the surface (D-Q81).
- **Ledger.** Members that carry tool-naming text and are wrong for every caller are marked `[Obsolete]` per area as its plan starts (forwarding
  wrappers `RSDEPRECATED`, others `RSTOOLTEXT`); the ledger is the reference count of each marked member; `ToolHintRatchetTests` keeps covering
  call text in string literals (D-Q83, Q68).
- **Order.** Basic first as the blueprint; `Tools.Advanced`, `Tools.Experimental` and `Engines.Advanced` keep compiling against the shims until
  their own pass, on master (D-Q78).
- **Text-neutral** means identical output on the full surface; a restricted surface may switch to the next callable tool of the role or drop
  the sentence (D-Q92). Known text defects get their own slice right after the move slice (D-Q55); so do sites whose next step is not at the
  end of the message today (D-Q100).

### Rollout outline (roadmap phases; each plan is written when its gate is met)

| Phase | What it does here | Decisions |
| --- | --- | --- |
| 4.0 | `ToolCallHint` and the signature catalog take their `Services.Core` namespace in `Common`; `ToolErrorMapper` split out of `ToolException.cs`, `ToResultError` and `ToErrorMessage` take the `Services.Core` namespace, `ToStructuredDetail` stays a `Common` kernel helper | D-Q82, D-Q38, D-Q111 |
| 4.0b | `Common` family map, then one namespace slice per family | D-Q91 |
| 4.1 | Pins through `DocumentationTools`; `DocumentationService`; creates `Services.Core` (entry points, discovery, roles, render context) and `Services.Basic`; `IHasEngineHints`; the shared result builder (replaces `DocumentationTools.ToToolResult`); `DocTrailerEngine` reports facts, rendered through `ApplyHints`; then a defect slice for the pilot's policy wording (`:312`, `:406`) | D-Q66, D-Q85 slice 1, Q73, D-Q109, D-Q117, D-Q118, D-Q121, D-Q55, D-Q116 |
| 4.1b | Inventory of exception-to-wire-text routes; mapper moves to `Services.Core` with the render step; `init` slot on the exception base; exception discovery; one tier-1 exception site converted | D-Q67, D-Q38, D-Q99, D-Q110, D-Q111 |
| 4.1c | Git hints converge; key-to-slot map moves to the Git renderer in `Services.Basic` | D-Q101, D-Q112 |
| 4.2 | Build/RunTest: 24 sites report facts, `isCallable` leaves `BuildEngine`, defect slices after the move | D-Q55, Q74 |
| 5 | Shared builders (moved up first where D-Q107 allows), then the concentrated files; `EngineError` fold; Advanced reference cut | D-Q43, D-Q57, D-Q107 |
| 5.0 | Dead-end checks designed and built before Phase 5 ends | Q93-Q96 |
| 5.2 | Basic `*Service` classes move to `Services.Basic` | D-Q79 |
| 6 | Tool-layer code leaves `Common`; kernel-project option weighed | D-Q106 |
| 7 | `ToolException` family rename, if still wanted | D-Q59 |

### Pilot test approach (Phase 4.1; the pattern for every area plan)

1. Before any text moves: full-sentence pins through the tool (`DocumentationTools`) against today's text, on the full surface (Q73). These
   pins are literal sentences, not references to the renderer's constants (owner-approved item-11 exception, D-Q114), and do not change in
   the move slice.
2. Engine tests assert facts (key enum, typed fields); an engine-direct test that pins hint text moves to the tool level or changes its assert
   in the slice that moves the text (Q69).
3. One restricted-surface test per site kind: the sentence switches to the next callable tool of its role or is dropped (D-Q92, D-Q63).
4. Infrastructure tests, written once in 4.1 (results) and 4.1b (exceptions): every `IEngineHint` type has exactly one renderer (D-Q61); no fact
   type is reachable from a wire schema (D-Q65); no render context means all callable (D-Q99); the discovery test records the first-scan time
   (Q104); assigning a result with facts and `HintsRendered == false` to `SuccessData` throws in a Debug test run (D-Q121, D-Q124); a fact
   with no renderer is omitted with a warning (D-Q113); the shared result builder calls `ApplyHints` for every fact-carrying type (D-Q117);
   every `IHasEngineHints` type has exactly one `IResultHintApplier` (D-Q122); a tool response carrying an `IHasEngineHints` result, taken through
   the real tool-call path, contains neither `engineHints` nor `hintsRendered` (D-Q125).
5. Per site, the plan states whether the next step is at the end of the message today; the three `DocTrailerEngine` sites are checked first
   (D-Q100; for results, placement is the renderer's choice, D-Q112).
6. Test class names, fixtures and the restricted-surface fake are settled by the 4.1 plan's own grounding (D-Q116).

### Reshape list (docs marked "reshape" in roadmap Appendix C)

| Doc | Change |
| --- | --- |
| `plans/plan_shared_tool_execution_pipeline.md` | The shared result builder of D-Q117 (built in Phase 4.1) is its first piece; `FromException` calls the mapper (D-Q51); Step 4 (callable check into an engine helper) is dropped; Step 16 (delete the tool-level catches) is dropped, the catches stay (D-Q51, Q70); the `SentinelCallToolResult.cs:453` anchor is stale (`:476-478`) |
| `plans/plan_central_engine_throw_and_lookup_helpers.md` | Helpers throw with `IEngineHint` facts (D-Q110); wording moves to `Service` renderers; placement by D-Q50 and D-Q107. New constraint (the plan never mentioned a callable check): helpers take none |
| `proposals/proposal_tool_role_attribute.md` | Roles are the "kind of next step" vocabulary (D-Q52); the attribute's home is `Services.Core`, not `Common`; the table comes first, the attribute's timing is settled by the tool-list review (Q89) |
| `plans/plan_json_toolset_definitions.md` (+ proposal) | New tool-surface types take an `Services.Core` namespace, not a `Common` one (D-Q82, D-Q53, Common rule); set membership is in scope of the tool-list review; still ordered against Phase 4.2 |
| `proposals/proposal_throw_typed_exceptions_not_failure_results.md` | Its `SuggestedTool` payload is replaced by `IEngineHint` facts on the exception base (D-Q37, D-Q83); remaining items (S4, S5, Q4b, Q6d, Q9) unchanged |
| `references/reference_tool_error_text_facts_options_policy.md` | Rule 2: the callable check is read only in the `Services` layer, through the render context; engines never take it (D-Q99, target) |
| `findings/finding_engine_layer_anonymous_and_untyped_returns.md` | `RefactoringToolHelpers` (tool envelope from Engines.Basic) moves to the `Services` layer (D-Q79, D-Q87) |
| `proposals/proposal_dto_ownership_role_lineage.md` | Namespace convention reconciled to D-Q53: its feature sub-namespaces are the per-area sub-namespaces |
| `findings/finding_core_change_cost_causes_and_non_split_remedies.md` | Its remedies that give each idiom a single owner get a layer: next-step wording in `Service` renderers, tool names in the role table |

Each reshaped doc's Status line points here once this proposal is APPROVED (roadmap Phase 3, "Done when").

### Roadmap changes implied (applied to the roadmap 2026-11-28, owner; item 5 as D-Q59, item 7 as D-Q55 and D-Q92, plus Phases 4.0b, 4.1b, 7 from D-Q91, D-Q67, D-Q59)

Follows from the measured size (Motivation). No item is pending any more (items 5 and 7 settled 2026-11-28).

1. **Problem 2 restated:** the core is "engines name tools, which keeps the hint machinery in `Common`"; the callable check is a consequence.
   The counts are replaced by the measured ones.
2. **Appendix A re-ranked** by lines that name tools, not by throws. By that measure the work sits in the shared builders and about five
   files; the tiers built on throw counts (member edit 137, structural refactoring 77, modernization 78) overstate their areas.
3. **Phase 5, Change:** "tier 4 files are broken up before their text moves" is dropped; converting about 20 lines in a 6,000-line file does
   not need the file split first. Order: shared builders (`FileNotFoundMessage`/`RequireDocument`, `DeclarationNotFoundDetail`,
   `SnippetErrorFormatter`), then the concentrated files.
4. **Phase 5, Effort:** from "L (several plans)" to a few M plans.
5. **Phase 5, Done when:** loses "the `ToolException` family is renamed" (settled, D-Q59: deferred until after Phase 6, roadmap Phase 7).
6. **Phase 4.1:** the "shared tool-layer home" it creates is `RoslynSentinel.Services.Core` (D-Q79, D-Q49); its first step writes full-sentence pins
   through `DocumentationTools` against today's text (Q73). Anchors corrected to `:312`, `:406`, `:812`.
7. **Phase 4.2:** the S1-S24 table is re-derived (Q74); the "text-neutral" label and the three defect fixes are reconciled (settled, D-Q55 and D-Q92).
8. **Appendix D:** the `EngineError` row reads "live, one producer, two of five codes used" (Q71); the `SuggestedTool` anchor is `:533`.
9. **Advanced projects:** converted last, on master (D-Q78). New roadmap items: the move of the 12 Basic `*Service` classes (18 plus
   `DocumentationService` since Phase 5.1) into
   `RoslynSentinel.Services.Basic` (D-Q79, D-Q49), and the extraction of the remaining 14 Basic tools in the five slices of D-Q85 (slice 1 inside
   Phase 4.1; slice 3 is a tool-fix plan for `ExtractClassWithForwarders`).
10. **Namespace-first step** before any project move, starting with a pilot on the hint machinery (D-Q82). The layering line in the roadmap
    and in CLAUDE.md gains the `Services` layer (D-Q49).
11. **Phase 0.3:** `TODO.md:10` still said Phase 2 was running. Obsolete: TODO.md no longer mentions Phase 2 (checked 2026-11-29).

## Alternatives considered, not pursued

| Alternative | Why it lost | Decision |
| --- | --- | --- |
| Push the callable check into every engine site that names a tool | Deepens the inversion; the spread had begun 2026-11-12..14 | Target (owner, 2026-11-26) |
| Move every sentence, diagnosis included, to the tool layer | 632 constructions and 229 results change instead of about 138 lines; the diagnosis does not depend on the surface | D-Q75 |
| A second, engine-only exception hierarchy | Two error carriers; the existing family already reaches every layer | D-Q48 |
| One common details object on the exception | Typed payload per subtype was already decided | C3 |
| A renderer delegate injected into engines, or wording held by engines | Ruled out by the Git split | C5 |
| A render member on the fact | Same as above: puts wording below the layer | C5, D-Q61 |
| Area renderers naming tools directly | Each tool name in many places (item 2) | D-Q52 |
| Generic wording when no tool of a role is callable; omit without a ladder | Loses today's `BuildEngine` ladder; generic text carries no option | D-Q63 |
| Fix R8 (runtime toolsets callable) first | Not needed for a text-neutral migration; a one-place fix once all rendering uses one rule (done 2026-11-24) | D-Q64 |
| An explicit render-context parameter | 146 static call sites and the tool-constructor constraint | D-Q62 |
| Render context on `ToolCallContext` in `Common` | Adds tool-surface code to `Common` | D-Q99 |
| Renderers registered in a static slot at DI time | About 29 test sites build `*Service` with `new` and would lose rendering | D-Q61 |
| Render results in the marshaller or a filter | The marshaller has no surface and is skipped in `passthrough`/`off`; filters see text only | D-Q60 |
| Per-area fact properties on results with no shared interface | Loses the generic check for a forgotten render | D-Q108 |
| Find `ApplyHints` as a static method by name | Fails silently on a typo or signature change | D-Q122 |
| Results supply their own error code and message through an interface | An implicit public member would change the wire | D-Q123 |
| The forgotten-render check only in the marshaller | Tool-level tests never reach it; skipped in `passthrough`/`off` | D-Q124 |
| Only a serialization test for the fact members | Catches a forgotten `[JsonIgnore]` late instead of making it harmless | D-Q125 |
| A forgotten-render guard of pins plus a best-effort marshaller check, shared builder later | The pilot would build the hand-written fold twice; a builder makes the step impossible to skip | D-Q117 |
| One generic `Apply<T>` with a placement registered per renderer | More machinery than a per-type `ApplyHints` for one pilot | D-Q118 |
| A surface-aware marshaller that renders | `Common` must not see the render context; skipped in `passthrough`/`off`; never sees folded errors | D-Q120 |
| Empty the fact list to mark a result rendered | One property with two meanings; the facts are lost for tests and logs | D-Q121 |
| The `EngineHints` slot on `IOperationResult` | About 70 types would each declare storage; the pilot's records do not implement it; an interface `[JsonIgnore]` is not inherited | D-Q109 |
| A constructor parameter for facts on every exception class | 23 classes to thread; an `init` property needs none | D-Q110 |
| Move the whole mapper to `Services.Core` in 4.1b | `ToStructuredDetail` has `Common` and Engines.Basic callers | D-Q111 |
| Append-only placement for Git results | Git's inline and prefix slots would change pins in 4.1c | D-Q112 |
| Role-table entries as bare tool names | Fixed arguments (`action: "trailers"`) would be repeated in every renderer | D-Q113 |
| Migration pins that reference the renderer's constants | Circular: the pin would check the renderer against itself | D-Q114 |
| The proposal fixes the pilot's names and test table | Names and fixtures come from the plan's own grounding | D-Q116 |
| A two-part message, or a placement field on the fact | A second text field on every exception, or layout in facts | D-Q100 |
| Leave Git's hints as they are | A second mechanism with no callable check | D-Q101 |
| The `Service` classes and renderers in one shared project | The flavors must not depend on each other | D-Q49, D-Q66 |
| A branch that severs the Advanced projects | Master stays buildable through shims | D-Q78 |
| An interface per engine for the shims | A wrapper can reference only downward; shims above the engine suffice | D-Q81 |
| A text-search ratchet as the main ledger | `[Obsolete]` reference counts are exact per member | D-Q83 |
| Strictly text-neutral on every surface | Each site would be touched twice; the restricted-surface change is a C6 fix | D-Q92 |
| Defect fixes in the move slice | The move slice could not prove text-neutrality | D-Q55 |
| `Engines.Core` admission case by case | A hub would drag its closure in and make a second `Common` | D-Q50 |
| `Engines.Advanced` stays on `Engines.Basic`, or cuts it now | Additive forever keeps the coupling; cutting now violates C8 | D-Q43 |
| Rename the `ToolException` family now | Fixes a name, not a coupling; the final home is unknown until Phase 6 | D-Q59 |
| Keep `EngineError` as a result record | A second error carrier with one producer | D-Q57 |
| Extract only the clean three unsplit Basic tools, or none | Every Basic tool class needs one shape for the compile-enforced boundary | D-Q85 |
| Sweep namespaces only for new and moved code in `Common` | The `using` lines of a full sweep are the evidence Phase 6 needs | D-Q91 |
| A kernel project below `Common` now | A Phase 6 question, not a hint question | D-Q106 |
| Convert every shared builder in place | Puts fact records into `Common` only to move them again | D-Q107 |
| The 4.1 plan replaces one hand-kept tool list | Belongs to the tool-list review session | D-Q102 |

## Open questions

Numbers are fixed for the session. Rounds settle one group at a time, in the order below.

### Owner decisions

Group 2, vocabulary: settled (D-Q52, D-Q63, D-Q64) except
- **Q89:** when and how the role-to-tools table of D-Q52 gives way to the `[ToolRole]` attribute of `proposal_tool_role_attribute.md`
  (first area plan, a later sweep, or never), and whether the table replaces `ToolsetCatalog.ToolsBySet` and the other three classifications in
  the same plan. Moved 2026-11-28 (owner) to the tool-list review session (TODO.md); the 4.1 plan starts from the table.

Groups 3, 4 and 5 settled.

Group 6, dead-end checks (owner request 2026-11-28; DEFERRED 2026-11-28, owner, to a session before Phase 5 ends):
- **Q93:** where the "which tool can emit which hint key" data comes from (static call-graph analysis into a generated map, declared per
  tool, or recorded at run time).
- **Q94:** the rule the end-state test enforces (enumerate surfaces, or a co-location rule per tool and role) and when it becomes strict.
- **Q95:** the live check: when it runs, where it reports, and how it treats R8 (runtime-enabled tools counted as not callable; fixed 2026-11-24, so no special case).
- **Q96:** whether tool-layer code may still name a tool directly (`ToolCallHint.Call` with a literal) once the rollout ends, or all
  tool naming goes through roles so the check sees it.

Group 7, design review: settled 2026-11-28 (D-Q99, D-Q100, D-Q101, D-Q102). Group 8, what stays in `Common`: settled 2026-11-28 (D-Q106,
D-Q107, D-Q108). Readiness review round 1 (Q109-Q116): settled 2026-11-29 (D-Q109 to D-Q116). Round 2 (Q117-Q121): settled
2026-11-29 (D-Q117 to D-Q121). Round 3 (Q122-Q125): settled 2026-11-29 (D-Q122 to D-Q125).

### Investigations

- Q70, Q71, Q72, Q73, Q74, Q77, Q80, Q84, Q88: done, see Decision (Q84 in part).
- Q90: done 2026-11-28, see Decision.

### Implementer defaults (stated here, no longer open unless reclassified)

- **Q58:** an exception that wraps another carries the inner facts forward (today `BuildEngine.cs:333-336` and `TestRunEngine.cs:223-226` drop them).
- **Q68:** replaced by D-Q83 and D-Q82: the ledger is the reference count to marked members, and a `using` of an `Service` namespace below the
  layer is the file-level check. The existing `ToolHintRatchetTests` keeps covering call text written into string literals.
- **Q97 (guardrail for group 6; dropped 2026-12-16, no static emitter analysis, see plan_dead_end_checks.md):** every fact is constructed with its key as an enum literal at the construction site
  (`new BuildHint(BuildHintKey.SolutionNotBuilt)`), never computed or passed through variables, so a static emitter map stays possible.
- **Q98 (guardrail for group 6; roles dropped 2026-12-15):** fact renderers name tools only through roles (D-Q52), never with a direct `ToolCallHint.Call` and a literal
  tool name. Existing direct naming in the tool layer (the `*Service` classes) stays until Q96 is settled; Git's exemption ends with Phase 4.1c
  (D-Q112).
- **Q103 (item 1):** renderer contract `IEngineHintRenderer<TFact> where TFact : IEngineHint`, one method returning the sentence or null
  (null = omit); discovery (D-Q61) finds closed implementations. Result side: replaced 2026-11-29 by D-Q109 and D-Q121 (`IHasEngineHints`,
  implemented only by fact-carrying results, each with its own `[JsonIgnore]` `EngineHints` and `HintsRendered`; found by
  `IResultHintApplier<TResult>`, D-Q122); the exception base uses the same `EngineHints` name (D-Q110).
- **Q104 (item 5, hot path):** the renderer scan is lazy and cached once per process; no reflection per call; the mapper renders only on the
  error path; `ApplyHints` returns at once on an empty list. The 4.1 plan's discovery test records the first-scan time (no gate).
- **Q105 (item 2):** the scanned assembly list is one constant in `Services.Core`; the coverage test reads the same constant.
- **Q69:** engine tests assert facts (typed fields); full-sentence text pins live at the tool level only. An engine-direct test that pins hint
  text today moves or changes its assert in the slice that moves the text.

### Findings to place (not questions)

- `SuggestedTool` on `ToolTargetIneligibleException` (`ToolException.cs:224`) is set and never read; `TestInstanceLauncher.cs:533` sets it to
  rendered call text.
- `ErrorPolicyClassifier.cs:20-23` hand-mirrors two Git error codes.
- "Fix the argument and call again." in `CallToolFailureHandler` may be policy text under C6 (hypothesis); so may
  `CallToolFailureHandler.UnknownToolError` ("Call ... and retry.") and the text at `TestInstanceLauncher.cs:532`.
- `AgentLoop` declares `RoslynSentinel.Common.AgentLoop` and `RoslynSentinel.Common` namespaces, none of its own.
- Three tool constructors build `SymbolNavigationEngine` themselves with the callable check, beside the DI path.
- Remaining items of the typed-exceptions proposal (S4 error-field retirements, S5, Q4b, Q6d, Q9).
- `proposal_parallel_change_deprecated_wrappers.md` (PROPOSED 2026-10-09) lists the `ChangeSignature` wrapper mode as proposed; the code has it
  (`ChangeSignatureOldSignature` in `ToolEnums.cs`, `ChangeSignatureWrapper.cs`), under the parameter name `oldSignature`.
- Ratchets and scripts that read moved text or project lists: `ToolHintRatchetTests`, `MessageTextRatchetTests`, `ErrorPolicyKindRatchetTests`,
  `FirstMatchRatchetTests`, `ToolReturnShapeRatchetTests`, the Git goldens, `Get-SlipCounts.ps1`, `AgentToolErrorAssertions.cs:115-139`.

## Cost / risk

- **Size.** Several plans over months (roadmap, risk 8). About 138 engine lines name a tool (a lower bound: raw `ToolCallHint` hits are
  higher, see Motivation) and about 42 engine methods take wording or a label to change (Q77); 67 non-test members take a callable check (Q84). The mapper's 146 call sites do not change (D-Q38). Each area plan
  re-measures its own sites (roadmap risk 6).
- **Wire.** Identical on the full surface (D-Q92). A restricted surface changes: a sentence naming an uncallable tool switches or disappears
  (a C6 fix). Defect and re-order slices change their own pins (D-Q55, D-Q100).
- **Runtime coupling by name.** Discovery loads `Services.*` assemblies by name from `Services.Core`, an upward reference the compiler does not see
  (the `ToolSignatureCatalogReflection` pattern). Guard: the coverage test (D-Q61) and the single assembly-list constant (Q105).
- **Ambient state.** The render context is an `AsyncLocal`; a missing set means "all callable", so a server path that forgets it names a tool
  the caller may not have (today's behaviour, not a regression). Set per call at one point beside `ToolCallContext` (D-Q99). Code that
  builds its envelope through the shared result builder cannot skip rendering (D-Q117); an envelope built by hand for a fact-carrying type is caught by the
  `HintsRendered` check in the `SuccessData` setter (D-Q121, D-Q124), or on the error-fold path by the tool-level pins. The fact members
  never reach the wire: the tool-result serializer options drop them centrally (D-Q125; the 4.1 plan inventories every such options object).
- **Hot path.** The mapper renders on the error path only; `ApplyHints` returns at once on an empty list; the scan runs once per process (Q104).
- **Temporary duplication.** The role table beside the hand-kept tool lists until the tool-list review (D-Q102); shims and `[Obsolete]`
  warnings (CS0618) during the migration (D-Q81, D-Q83); Advanced projects on shims until their pass (D-Q78).
- **Hypotheses the plans must check.** The mapper's two `Common` callers can be cut (D-Q38, 4.1b); per site, the role resolves on the full
  surface to today's tool (D-Q92); the hub interfaces of D-Q43 are small enough (Phase 5 measures).
- **Deferred.** The dead-end checks (Q93-Q96) must be designed and built before Phase 5 ends (designed in plan_dead_end_checks.md; R8 was fixed 2026-11-24, so
  runtime-enabled tools count as callable in rendered hints).
- **Makes harder.** A new hint is an edit in two layers (accepted, D-Q37; owner-approved item-5 exception, D-Q115); each new role is a table row plus a check of the hand-kept lists
  (D-Q102).

## Related

- [plan_roadmap_layering_and_project_splits.md](../plans/plan_roadmap_layering_and_project_splits.md) (Appendix C lists the docs this proposal reshapes).
- [plan_isolate_build_test_area_into_own_project.md](../plans/closed/plan_isolate_build_test_area_into_own_project.md) (implemented 2026-12-13; Q33-Q38).
- [reference_tool_error_text_facts_options_policy.md](../references/reference_tool_error_text_facts_options_policy.md).
- [reference_design_review_checklist.md](../references/reference_design_review_checklist.md).
- Grounding reports of 2026-11-27: scratch root, `plan_design_layering_proposal\grounding_code_2026-11-27.md` and `grounding_docs_2026-11-27.md`.
