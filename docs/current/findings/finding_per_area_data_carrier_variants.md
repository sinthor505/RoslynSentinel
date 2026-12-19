# Finding: each tool area grew its own way to carry facts, errors and next-step text from engine to wire

**Status:** OPEN 2026-12-09. Phase 4.2 inventory filled in; backfilled the same day for docs, thread safety, Git, the exception mappers, batch edits,
the shared message builders and the result envelope (tree at HEAD 27087c94 plus uncommitted edits; counts are text searches). No fix decided beyond the
per-phase plans. **Living doc:** later sessions update it when a phase changes a carrier (see the roadmap, "Execution rules").

## Context

Found while designing Phase 4.2 (Build/RunTest extraction, [plan_build_runtest_facts_extraction.md](../plans/closed/plan_build_runtest_facts_extraction.md)).
The owner's observation: the old inversion (engines writing tool-surface text) and the lack of enforced layering and shape let each group of tools
develop its own bespoke way of passing data. This doc lists the variants so the later phases (Phase 4.1e step 7, Phase 5) converge them on one
route instead of rediscovering them area by area.

Backfilled 2026-12-09 from the closed roadmap plans (`plans/closed/`: `plan_services_docs_engine_pilot`, `plan_services_exception_channel_pilot`,
`plan_render_hints_at_top_layer`, `plan_git_hints_onto_fact_channel`, the `plan_result_envelope_*` family, `plan_read_tool_metadata_envelope`) and
`references/reference_exception_wire_routes.md`, with `file:line` re-checked against the tree. Several plan and reference anchors had moved; the
current ones are used here. Not covered yet: the Phase 5 areas that no plan has converted (only counted below), the contents of the ~955 envelope
construction sites, and the `ToolCallContext` ambient writers.

## What is broken

The same kind of information (what went wrong, which tool call resolves it) travels by different carriers per area. Phase 4.2 inventory (HEAD 1c083d5f,
2026-12-08):

| Area | Carrier | Where | Reaches a render point? |
| --- | --- | --- | --- |
| Build/RunTest, exception | message text with `ToolCallHint` sentences | `BuildEngine.cs:95-101, 255, 295-298`; `TestInstanceLauncher.cs:443, 548, 554, 629` | converted: no `ToolCallHint` left in these engines (plan_workspace_leftovers_typed_facts, 2026-12-19) |
| Build/RunTest, exception | `SentinelException.Facts` (the target route) | none yet in this area | yes through `ToolErrorMapper` and `RenderingResultMarshaller` or `CallToolFailureHandler`, but only if the catch copies it |
| Build/RunTest, service catch | `new ResultError(code, message, StructuredDetail)` without `Facts` | `WorkspaceBuildTestService.cs:468, 577` (re-checked 2026-12-09; was `465-468, 574-577`) | no, facts dropped (the `NotFoundException` catches `:463, :572` use the mapper and keep them) |
| Build/RunTest, re-wrap | new exception built from `ex.Message` only | `TestRunEngine.cs:183`, `TestInstanceLauncher.cs:328`, gate-busy `BuildEngine.cs:339-341`, `TestRunEngine.cs:236-238` | no, facts and typed slots dropped |
| Build/RunTest, result field | text field inside a DTO | `LaunchedTestInstance.HowToCall.Note` (`TestInstanceLauncher.cs:~776`), `BuildResult.Detail`, `TestRunResult.Detail` | no, no render point rewrites DTO fields |
| Build/RunTest, returned string | static helper returns a sentence, service appends it to `otherData` | `TestSuiteFilter.ZeroMatchHint`, `AllSkippedNote` (`:70-124`); `WorkspaceBuildTestService.cs:~536-548` | no |
| Build/RunTest, finding | engine formats a finding with a tool call | `FullTestMarkerStore.StaleFindings` / `Describe` (`:161-179`), consumer `GitService.cs:191` | no |
| McpServerControl (launcher) | `ResultError` serialized to JSON text and parsed back | `Tools.Basic/AdminTools.cs:434-438, 521-537` (re-checked 2026-12-09; `295c2227`, a minimal-diff adapter, not a design) | no, `Facts` is `[JsonIgnore]` |
| Gate busy | plain `Exception` with typed slots, flattened to a message | `BuildGateBusyException.cs`, `BuildGate.cs:40` | no |
| Shared Common builder | text builder calling `ToolCallHint` from below the tool layer | `SolutionNotLoadedMessage` (`Common/NotFound/SolutionNotLoadedMessage.cs`), used by about 70 sites | converted: facts (`SolutionNotLoadedHint`), no tool name (plan_workspace_leftovers_typed_facts, 2026-12-19) |
| Wire, incomplete RunTest | same `Detail` text in `errorData.message`, `successData.detail` and `successData.projectSummaries[].detail` | `WorkspaceBuildTestService.cs:532` (hypothesis from reading the code, not a wire capture) | fixed 2026-12-12 (plan_build_runtest_result_dtos Step 8): payload only, `detail` names the projects |
| Wire, red build | build DTO under `successData` and a `ResultError` under `errorData` | `WorkspaceBuildTestService.cs:445, 456` | fixed 2026-12-12 (plan_build_runtest_result_dtos Step 3): payload only |
| Docs, tool layer | `ToolCallHint.Call` written into the message by the service | `Services.Basic/Docs/DocumentationService.cs:43, 243, 247` | converted: the three doc results and the thrown errors carry facts (plan_workspace_leftovers_typed_facts, 2026-12-19) |
| Thread safety, siblings | two throw sites in the engine still write `ToolCallHint` inline (only `:132` was converted to a `ThreadSafetyHint` fact) | `Engines.Basic/ThreadSafetyEngine.cs:50, 137` | no |
| Git, hand-built refusals | 16 `new ResultError(InvalidArgument, ...)` without facts, by design (the Git plan's "everything else is message" rule) | `Services.Basic/GitOps/GitService.cs:88, 104-151`; `GitRemoteService.cs:59, 69-94` | n/a, no next call exists |
| Server text | `UnknownToolError` and `JsonException` text, plus `ToolArgumentValidator` (13 `ToolCallHint` hits) and `ToolArgumentRewrites` (7) | `Server.Advanced/CallToolFailureHandler.cs:77, 129-172` | no facts; allowed server text |
| Exception mapper, string route | `ToolErrorMapper.ToErrorMessage` returns a bare string and drops facts (TODO in source; nothing produces facts on this route today) | `Services.Core/ToolErrorMapper.cs:46-48`; only caller `Tools.Advanced/AsyncifyTools.cs:3960` | no |
| Exception mapper, kernel | `ToolErrorDetail.ToResultError` copies no facts; `ValidateAndApplyService` copies them by hand | `Common/ToolErrorDetail.cs:26`; `Common/EditApplication/ValidateAndApplyService.cs:75-76, 136-137` | fixed: `ToResultError` copies `Facts` (plan_workspace_leftovers_typed_facts, 2026-12-19) |
| Hand-built `ResultError` from a `SentinelException` | built from `ex.Message`, no facts | `Tools.Advanced/AsyncifyTools.cs:160, 260`; `ScanTools.cs:1142`; `Services.Basic/Refactoring/RefactoringSignatureService.cs:542`; `ProjectAdmin/WorkspaceProjectManagementService.cs:883, 887-897` | no |
| Per-item results | `ex.Message` written into an item DTO field | `AsyncifyTools.cs:1526, 1744, 2660, 2668, 3224, 3232, 3434, 3442, 3731` (`AsyncBatchEngine` and `AsyncifyService` moved to the followed table, Steps 18 and 19) | no, no render point rewrites DTO fields |
| Engine DTO fields | exception message flattened into a result DTO at the catch | `Engines.Basic/ImpactAnalyzer.cs:131-134`; `Services.Basic/ProjectAdmin/WorkspaceHealthMiscService.cs:168` (`CommentingEngine` and `MsToolAugmentEngine` moved to the followed table, Steps 10, 16, 17) | no |
| Re-throw without facts (D-Q5) | new exception built from the old message | `Engines.Advanced/CodeGenerationEngine.cs:1303`; `Engines.Basic/SignatureEditEngine.cs:1918`; `MemberMoveEngine.cs:1850` (anchors from a 2026-12-15 text search, not re-traced; the files of Steps 7a, 7b, 8, 12, 13, 14 moved to the followed table) | no, and nothing checks it |
| Shared not-found and message builders (remainder) | next-step text written into the message from below the tool layer | `Engines.Basic/MemberRefactoringNotFound.cs` (`Common/NotFound/SymbolNotFoundDetail.cs` converted by plan_navigation_typed_facts, see the followed table) (the other tool-naming texts, kept as advice outside the builders with `// TODO:`); `Common/Snippets/BatchFailureMessage.cs:14` | no; Phase 5 leftover, not converted by plan_shared_text_builders_typed_facts |
| Not-found `ResultError` builders (remainder) | hand-built from a lookup result (the symbol resolver's former `EngineError` is now a thrown `NotFoundException` or `InvalidArgumentException`), plus the ambient target-kind side channel | `Common/Lookup/SymbolWireResolver.cs:~116-125` (line numbers are from before the EngineError deletion; the navigation services no longer have such builders, see the followed table) | no facts; `RecordMissingTarget` is ambient |
| Guard helpers | `GuardNothingToDo` and `GuardEngineFailure` build a `ResultError` with the hint text inline, from Engines.Basic | `Engines.Basic/RefactoringToolHelpers.cs:178, 191` | no |
| MoveFile / ChangeNamespace | `MoveFact` is typed (`Kind`, `Subject`) but its `Detail` is an engine-written sentence; the service lifts it into `OtherDataItem`; not an `IEngineHint` | `Engines.Basic/MoveSetPlanResult.cs:82`; `WholeFileWriteService.cs:520` (`LiftMoveFacts`); `CoreRefactoringService.cs:545` | partly: reaches the wire as `otherData`, written by the service, not by `Rendering` |
| Services write hints directly | `ResponseHint(...)` or `Hints` set by hand, bypassing facts | `WorkspaceFileEditService.cs:1266-1268, 1480-1563`; `RefactoringSignatureService.cs:307`; `SymbolNavigationService.cs:124`; `Tools.Advanced/QualityTools.cs:97` | yes, on the wire, but rendered text with no typed fact |
| Envelope, free-text items | `OtherDataItem(Source, Message, Severity)` lists replaced `statusMessage`, `warningDetails` and `findings` | `Common/OtherDataItem.cs:3-45`; merged at `ToolResultMarshaller.cs:174`, `CallToolFailureHandler.cs:88` | as payload data only; free text with no typed fact |
| Envelope, payload free-text notes | text fields left on DTOs (out of plan 2 by S4) | `AppliedChangeSummary.cs:146`; `Engines.Advanced/Data/GenerateToStringResult.cs:20`; `Engines.Basic/Data/VariableLifetimeReport.cs:46`; `DocumentEditResult.cs:84`; `SymbolResolution.cs:16` | no |
| Envelope, paging (tools) | `GetLargeResult` sets the envelope paging flags and the payload repeats them; 10 assignments in one file, held by a ratchet | `Services.Basic/Navigation/WorkspaceReadNavigationService.cs:1884-1904, 2014-2030`; `docs/known-transport-field-setters.txt:7-8` | yes |
| Envelope, paging (marshaller) | pager edits the parsed JSON tree by key name (`hasMoreData`, `nextOffset`, `readScope.isComplete`) | `Common/ToolResultMarshaller.cs:268`; `SequenceMessages.cs:60-105` | yes, by JSON key not by type; a key rename breaks it |
| Payload repeats envelope paging | `ComprehensiveHealthReport.HasMoreData` / `NextProjectOffset` serialized and set by the engine (proposal D32 planned to remove it) | `Engines.Advanced/Data/ComprehensiveHealthReport.cs:8-9`; `Engines.Advanced/HealthOrchestrationEngine.cs:171` | partly; the ratchet may not count this positional use (hypothesis) |
| Server stamps | string-splice stamp for version, staleness and launch warning; parse-and-insert stamps for halt, workspace-stale, echo and call id | `Server.Advanced/TransportStamp.cs:44-80`; `HaltStamp.cs:62-72`; `WorkspaceStaleStamp.cs:60-69`; `ToolCallEcho.cs:117-132` | yes; `TakeEnvelopeWarning` is now taken at send time but still once per process (`Common/Lifecycle/LaunchBuildMarker.cs:138-146`) |
| Trailing content blocks | a second `TextContentBlock` outside the JSON body | `Server.Advanced/ErrorPolicyFilter.cs:138` (reads the ambient `HasEditEffectFact`, `:112`); alias notes `ServiceRegistrationExtensionsBasic.cs:1244`; `_meta` near-miss `NearMissRecordFilter.cs:69-70` | outside the envelope body |
| Thrown failures | `CallToolFailureHandler.ToFailureResult` builds its own body with its own serializer (proposal D57 plans to route it through the marshaller) | `Server.Advanced/CallToolFailureHandler.cs:60-94` | yes, outside the marshaller |
| Cut and offload text | `largeResult.message` ("INCOMPLETE: ..."), `omitted[]`, `OffloadPointerResult` (keeps `Hints`, drops `otherData`) | `ToolResultMarshaller.cs:275-300, 348-375, 475-500`; `Common/OffloadPointerResult.cs:7-54` | yes, as pointer text |
| Read tools | `ReadEnvelope`/`readScope` on `MethodSourceResult` and `FileOutlineResult`; `FileSourceResult` has none (`startLine`, `endLine`, `totalLines` instead) | `Common/ReadEnvelope.cs:10-45`; `FileSourceResult.cs:9-16` | yes; the pager edits `readScope` by name |
| Ambient call context | `ToolCallContext` (`MissingTargetKind`, `HasEditEffectFact`, pending effects), `NotFoundEvidence.ForCurrentCall`, `ToolGuidanceCollector` feed text and hints without appearing on a DTO | `Common/CallContext/ToolCallContext.cs:136-274`; `ToolErrorDetail.cs:30`; `Common/ToolCallHint.cs:82` | partly; not traced writer by writer |
| Planned, not built | `PayloadFacts`, `TargetNotFound`, `TargetKind` (layering proposal D35 deferred them to Phase 5); `StructuredDetail` is still `IReadOnlyList<object>?` | `Common/ErrorVocabulary/SentinelException.cs:33` | the open channel |

### Carriers that already follow the target route (kept so a later session does not list them as variants)

| Area | Carrier | Where | Render point |
| --- | --- | --- | --- |
| Docs | `IHasFacts.Facts` holding `DocHint`; the old `IHasEngineHints`, `HintsRendered`, `ApplyHints`, `ToolResultBuilder` have 0 hits | `Engines.Basic/DocTrailerEngine.cs:111, 327, 827, 1012`; `DocHint.cs:19`; `Rendering/DocHintRenderer.cs:8`; error side `DocumentationService.cs:549` (`Fold`) | `Rendering/RenderingResultMarshaller.cs:42, 51, 55` |
| Thread safety | `SentinelException.Facts` (was `EngineHints`) carrying `ThreadSafetyHint`, one converted throw site | `Common/ErrorVocabulary/SentinelException.cs:36-37`; `Engines.Basic/ThreadSafetyEngine.cs:132`; `ThreadSafetyHint.cs:13` | caught: `Services.Core/ToolErrorMapper.cs:38` then the marshaller; escaped: `Server.Advanced/CallToolFailureHandler.cs:80-81, 99-115` |
| Git | `GitResult.Facts` holding `GitHint`; `[[hint:Key]]` tokens gone; `RoslynSentinel.Git` has 0 `ToolCallHint` uses | `Git/GitResult.cs:55`; `Git/GitHint.cs:61`; `Services.Basic/GitOps/GitResultErrors.cs:11, 18`; `GitService.cs:130, 200, 214`; `GitRemoteService.cs:118` | `Rendering/GitHintRenderer.cs:10` |
| Navigation (plan_navigation_typed_facts, 2026-12-19) | `RetryTargetHint`, `SymbolListHint`, `ReadTargetHint` (reported by `Common` and `Engines.Core`) and `RetryInputsHint` (`Services.Basic/Navigation`) carried on `NotFoundException.Facts`, `NotFoundText.Facts` and `IHasFacts.Facts` of the navigation results; services name no tool and take no callable check | `Common/NotFound/`, `Engines.Core/NotFound/`, `Services.Basic/Navigation/`; held by `ServiceToolNameRatchetTests` (`docs/known-service-tool-names.txt`) | `Rendering` fact renderers; `RenderContext.CallArguments` lets them repeat the caller's own call |
| Workspace, not-loaded, breakers, drift, ledger, load, health, docs, build, Git (plan_workspace_leftovers_typed_facts, 2026-12-19) | facts on `ResultError.Facts`, `ApplyChangesResult.Facts`, `OtherDataItem.Fact` (wire-ignored, on success findings), `HaltInfo.Facts` and the typed results (`ExternalFileDriftResult`, `LoadSolutionResult`, `WorkspaceHealthReport`, doc results); candidate rows stay raw in `Common` and get their call in `Rendering` | `Common/NotFound/`, `Common/WorkspaceManagement/`, `Common/CallGuards/`, `Common/OperationLedger/`, `Services.Basic/` | `Rendering` fact renderers and `CandidateRowRendering`, from `RenderingResultMarshaller` and `CallToolFailureHandler` |
| Envelope read point | `IHasFacts.Facts` default-empty on `IOperationResult` and `IOperationError`; the envelope returns success facts when non-empty, else error facts; `ResultError.Facts` is `[JsonIgnore]` | `Common/IOperationResult.cs:33`; `IOperationError.cs:36`; `SentinelCallToolResult.cs:488-489, 550` | `RenderingResultMarshaller.cs:42, 54` |
| Wrapper results | wrappers forward inner facts | `Engines.Basic/NamedArgumentsEngine.cs:37`; `SemanticReplaceTypes.cs:112`; `TestCategoryApplyEngine.cs:49, 73` | same |
| Mapper | `ToolErrorMapper.ToResultError` copies `Facts` and `StructuredDetail` (146 production call sites: Services.Basic 72, Tools.Advanced 61, Tools.Experimental 10, Tools.Basic 1, Server.Advanced 1, one unaccounted) | `Services.Core/ToolErrorMapper.cs:26, 34-39` | same |
| `ToolCall` wrapper | `ToolCall.RunAsync` wraps a value in `Ok` and maps an exception through the mapper; only `TypePlacementTools` uses it (the step 7 pilot) | `Tools.Core/ToolCall.cs:13-30`; `Tools.Basic/TypePlacementTools.cs:45, 56` | same |
| Server refusals | breaker, argument validation and loop-latch refusals became coded envelopes; they skip the marshaller (no offload, no path relativizing) | `Server.Advanced/BreakerFilters.cs:25, 50, 98`; `LoopLatchFilter.cs:74` | n/a |
| Failures as success | `isError` is payload-wins; top-level `errorCode` only when no `errorData` | `SentinelCallToolResult.cs:343-354, 380-382, 452-453` | n/a |
| Shared not-found builders (2026-12-15) | `FileNotFoundMessage.Compose`, `DeclarationNotFound` (`Describe`, `DescribeNoneDeclared`, `NotFound`, `NoneDeclared`), `MemberRefactoringNotFound.DeclarationDetail`/`BatchDetail` and `SnippetErrorFormatter` report `FileNotFoundHint`, `DeclarationNotFoundHint` and `SnippetHint` facts; the message states the diagnosis only | `Common/NotFound/FileNotFoundMessage.cs:28`, `FileNotFoundHint.cs`; `Engines.Core/NotFound/DeclarationNotFound.cs`; `Engines.Core/SnippetMatching/SnippetHint.cs`, `SnippetErrorFormatter.cs` (`FactsFor`) | `Rendering/FileNotFoundHintRenderer.cs`, `DeclarationNotFoundHintRenderer.cs`, `SnippetHintRenderer.cs` |
| Not-found `ResultError` (DocumentLookup, Step 25) | `GetDocumentOrThrow` and `ToResultError` set `Facts` from `DocumentLookupResult.DescribeWithFacts()` | `Common/Lookup/DocumentLookup.cs` | same three renderers |
| Batch edits, declaration modifiers (Step 9) | `BatchEditFailure` carries facts; `AddEngineFailures` gathers a distinct list onto each `ResultError` | `Common/EditApplication/BatchEditFailure.cs:8`; `Engines.Basic/DeclarationModifierEngine.cs`; `Services.Basic/Refactoring/RefactoringStructuralService.cs` | `DeclarationNotFoundHintRenderer` |
| ReplaceSnippet batch and single edit (Step 8) | re-throws copy `Facts`; the batch gathers a distinct fact list beside `perEditErrors` onto the `ResultError` | `Services.Basic/FileEdits/WorkspaceFileEditService.cs` | `SnippetHintRenderer`, `FileNotFoundHintRenderer` |
| Engine DTO fields (Steps 10, 16, 17) | `MsAugmentResult`, `SwitchConversionAnalysis`, `ForeachLinqAnalysis`, `MemberCommentOutcome` and `CommentingResult` carry `Facts`; consumers copy them to the `ResultError` | `Engines.Basic/MsToolAugmentEngine.cs:24`; `Engines.Advanced/CommentingEngine.cs:274, 354`; `Common/Data/CommentingResult.cs:11` | same three renderers |
| Per-item results (Steps 15, 18, 19) | `BatchResultSummary`, `UpliftSkippedInfo`, `BridgeSkippedInfo` carry `Facts`; `AsyncBatchEngine` and `AsyncifyService` catches copy them (Q21 migration flags keep the diagnosis only, `// TODO:`) | `Common/Migration/BatchTypes.cs:71`; `Engines.Advanced/AsyncBatchEngine.cs:82`; `Engines.Advanced/Migration/BridgeSkippedInfo.cs:15`; `Services.Advanced/Asyncify/AsyncifyService.cs` | same three renderers |
| Re-throws that copy facts (Steps 7a, 7b, 12, 13, 14) | `SyntaxTargetResolver.ComposeFailure`, `UsageTargetResolver`, `SemanticRefactoringEngine`, `SignatureEditEngine`, `SymbolNavigationEngine`, `AdvancedStructuralEngine` and `CodeGenerationEngine` copy `Facts` on re-throw | `Engines.Core/Resolution/SyntaxTargetResolver.cs`; `Engines.Basic/UsageTargetResolver.cs`; the engines named | same three renderers |

### Catch and re-wrap sites outside Build/RunTest (sizing for the guard question; text-search counts)

- Hand-built `ResultError` from a `SentinelException`, no facts: 6 (rows above).
- Re-throw or re-wrap without copying facts: 8.
- Message flattened to a string or DTO field at the catch: about 31 (14 catches, 17 `ex.Message` assignments into DTO fields).
- Copy facts correctly: the mapper, `ValidateAndApplyService.cs:76, 137`, `DocumentationService.cs:549`, `GitResultErrors.cs:11`.
- Build/RunTest adds 6 more: `WorkspaceBuildTestService.cs:468, 577`, `TestInstanceLauncher.cs:328`, `TestRunEngine.cs:183, 238`, `BuildEngine.cs:341`.

### Stale anchors in other docs (found while verifying; not fixed here)

- `references/reference_exception_wire_routes.md`: the `ValidateAndApplyService` catches are now `:75-76, 136-137` and copy `Facts`, not "un-rendered"; `WholeFileWriteService.cs:942` is now `:913` and catches `TimeoutException`, not a `SentinelException`;
  many anchors moved (`CallToolFailureHandler` `:99` to `:129`, batch catches `:304, 435, 563` to `:322, 452, 588`, `ReplaceSnippet` batch `:2503, 2512, 2586` to `:2356, 2365, 2441`).
- Name drift: `ToolException.EngineHints` (now `SentinelException.Facts`); `IFindingsEnvelope` is now `IErrorItemsEnvelope`. The reference, the exception-channel plan and layering proposal D-Q110 use the old names.
- `ReadEnvelope.cs:5, 50` points to `docs/current/spec-read-tool-metadata-envelope-v1.md`, which no longer exists (now `plans/closed/plan_read_tool_metadata_envelope.md`); the plan says `Envelope` and an `Error` member, the source has `ReadScope` and no `Error`.
- Result envelope proposal: D16/D20 (cut warnings become Caution hints) is not what the source does (`largeResult.message`); D19 `IPagedResult` not built; D32 `ComprehensiveHealthReport.hasMoreData` still serialized; D10 private constructor not done (597 tokens in `docs/known-envelope-references.txt`); the step 6 gate "both-set ratchet at 0" has no such ratchet and `WorkspaceBuildTestService.cs:456, 532` set both slots until plan_build_runtest_result_dtos (2026-12-12).
- `ToolErrorMapper.ToResultError` has a two-argument overload (`:34`) beside the `ISolutionProvider` one (`:26`) that the plans do not mention.

Also seen: text matching where a typed signal should exist (`WorkspaceBuildTestService.cs:~482`, `TestRunEngine.IsInvalidFilterDetail(detail)` picks the
hint from message text; checklist item 6).

## Root cause

Not traced beyond the observation above. Recorded origins: the roadmap Problem section (engines wrote tool text because "the engine knows what went wrong
and how to resolve it"); `AdminTools` JSON round trip added when the tool was wrapped in the envelope (`295c2227`, 2026-11-05, "keeps payload shape and
existing tests"). The layering rule that would have prevented it (inputs down, results and typed facts up) was written 2026-12-03.

## Why it matters

Every area needs its own fix pass, its own pins and its own wire changes. A fact added in one area silently disappears on the first catch or re-wrap that
does not copy it, so correct typed data can still produce no hint. Tests pin sentences instead of structured fields because there is no shared carrier
to assert on.

## Recommendation

- Decided (per phase plans): route facts through `SentinelException.Facts` / `Facts` on results and render once in `Rendering/`; Phase 4.2 does that for
  Build/RunTest.
- Open: whether a repo-wide guard (a ratchet that flags a `catch (SentinelException)` building a `ResultError` without `Facts`, or a re-throw that does not
  copy it) is worth adding once the areas have converged. Sized 2026-12-09 (text search): about 14 sites outside Build/RunTest build a `ResultError`
  or re-throw without copying facts, about 31 more flatten a message into a string or DTO field, 6 more in Build/RunTest (see the sizing list under the
  table). A guard that flags only the first two groups is small; the flattened-message group is Phase 5 conversion work, not a guard.
- Open: the result envelope still has several bespoke channels beside `Facts` (hand-set `Hints`, `OtherDataItem` free text, payload note fields, JSON-key
  paging edits, trailing content blocks); Phase 4.1e steps 7 and 8 decide how many survive.
- Open: the file, declaration and snippet builders are converted (plan_shared_text_builders_typed_facts); the remaining Phase 5 shared builders (`SolutionNotLoadedMessage`, `SymbolNotFoundDetail`, `BatchFailureMessage`) are the next carriers to converge.

## Out of scope

Result-envelope field ownership (Phase 4.1e) and the Build/RunTest DTO shape (Phase 4.2b); they have their own docs.
