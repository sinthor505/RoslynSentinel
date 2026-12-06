# Plan: Render engine hints in one layer above the tools

**Status:** IMPLEMENTED 2026-12-04. d3a36706, 0b817235, 610bb39c, cf65302a, 8a659e3d, 04b50398, bec36d55, 18045ee9, c710c264,
d51a2535, edbb42a9, 331db51f, 15c298b0, 9899f012, 8be9d42e, 3760249e, 3b3b3b11. Hints render in `RoslynSentinel.Rendering` from typed
facts; [plan_git_hints_onto_fact_channel.md](plan_git_hints_onto_fact_channel.md) runs next. Review items from the run: see
"Risks and open decisions". 2026-12-06: D39/D40 (error facts appended to `message`) are reopened by
[proposal_result_envelope_ownership_and_flat_wire.md](../../proposals/proposal_result_envelope_ownership_and_flat_wire.md) D35:
error facts render into `hints` at step 6 of its D50 order.

## Problem

Hint sentences (the next step a caller can take, naming a tool) are rendered in `Services.*` today: `ToolResultBuilder` applies hints
for results, `ToolErrorMapper` renders exception facts, and renderers read an ambient `HintRenderContext` that the server sets per
call. Renderers need the active tool surface and tool signatures, which only the top of the stack has, so they reach upward
(ambient state, by-name assembly loads). That breaks the architecture rule D17 (recorded in the Git plan's Decision log).

Source decisions (Git plan, 2026-12-03): D16 (render in a new project between `Tools.*` and `Server.*`), D17, D18 (mode `off` shows no
hint sentences), D19 (this plan runs before Phase 4.1c), D20 (typed call-argument types beside their tools). Investigation I3 in the
Git plan holds the pipeline facts and blockers.

## Decision

Carried over (owner, 2026-12-03): D16, D17, D18, D19, D20.

- **2026-12-03, R1 (owner): the project is `RoslynSentinel.Rendering`.**
- **2026-12-03, R2 (owner): typed call-argument types are named `<Tool>CallArgs`** (for example `GitRemoteCallArgs`); planner
  defaults for the rest: interface `IToolCallArgs` (static abstract tool name), argument type `CallArg<TTool>`.
- **2026-12-03, Q13 (owner): roadmap, layering proposal and CLAUDE.md updated now** (roadmap Decision entries and Phases 4.1r and 4.1c;
  proposal amendment entry; CLAUDE.md "Inputs flow down" line). The CLAUDE.md layering line gains `Rendering` in the step that creates
  the project.
- **2026-12-03, Q24 (owner): two-tier taxonomy, D24.** Generic key: error code plus a typed `TargetKind` enum, carried by a generic
  fact record (`TargetNotFound(Kind, Name, Candidates, Snippet) : IEngineHint`); area facts (`GitHint`, `DocHint`, ...) keep their own
  renderers. Each exception subtype keeps its typed payload (typed-exceptions proposal Q2) and exposes it as facts through a new
  virtual `PayloadFacts` (default empty); constructors and the 189 `ToolNotFoundException` throw sites are unchanged. `ResultError`
  gains a wire-ignored facts list; `ToolErrorMapper.ToResultError` copies `PayloadFacts` plus `EngineHints` into it instead of
  rendering; hand-built errors attach their facts the same way. The renderer in `Rendering` is the table (a switch on the fact's key
  that returns a `<Tool>CallArgs` call, or none when the tool is not callable). Wire JSON shape unchanged. Why: facts travel up
  unrepackaged, so the wire text is rendered from data, not inferred. `proposal_tool_error_code_taxonomy.md` is folded into this and
  closed in the closing doc pass.
- **2026-12-03, Q25 (owner): A, D25.** Key shape fixed now; 4.1r builds the fact record, the `TargetKind` enum (mapped from today's
  33 strings, merging "document" and "file") and the table on today's codes. Code unification in slices: Git codes in 4.1c, legacy
  literals plus the `EngineError` fold in a small plan, not-found builders (`DocumentLookupResult` extras as fact fields) in Phase 5.
- **2026-12-03, Q26 (owner): A, D26.** Call arguments are not passed to the render points until a hint needs them.
- **2026-12-03, Q27 (owner): A, D27.** `IOperationResult` and `IOperationError` each gain `IReadOnlyList<IEngineHint> Facts`
  (default empty on `IOperationResult`, so the 70 implementers do not change). Removed: `IHasEngineHints` and `HintsRendered`, the
  separate `ToolException.EngineHints` (folds into `Facts`), `GitResult`'s internal `Hints` (overrides `Facts` in 4.1c). The D24 slot on
  `ResultError` is its `Facts`. The envelope builder collects `SuccessData.Facts`; a reflection test requires any `IOperationResult`
  with an `IOperationResult`-typed property to override `Facts`. `IEngineHint` keeps its name (a rename to `IFact` is a separate
  cleanup). Why: one member read at the render point; no carrier-specific paths.
- **2026-12-03, R3 (owner): C, D28.** Renderers derive from `FactRenderer<TFact>` (in `Rendering`; implements a non-generic
  `IFactRenderer` with `FactType` and `Render(IEngineHint, RenderContext)`). `AddRendering()` scans only the `Rendering` assembly for
  non-abstract `IFactRenderer` types and registers each as a singleton; `FactRenderDispatcher` takes `IEnumerable<IFactRenderer>`,
  builds a frozen map by fact type (a duplicate fails at startup) and is injected into the marshaller and `CallToolFailureHandler`.
  A test asserts every `IEngineHint` type in the loaded assemblies has exactly one renderer. Replaces `HintDiscovery` (by-name load,
  generic invokers) and `IResultHintApplier<T>`. Why: one class per renderer, no static state, injectable, no upward load.
- **2026-12-03, R4 (owner): defaults, D29.** The fold sets `ResultError.Facts = result.Facts`; `ToolErrorMapper` copies payload facts
  first, then attached facts; no de-duplication (the renderer table decides what yields a sentence).
- **2026-12-03, R5 (owner): A, D30.** `IToolCallArgs` and `CallArg<TTool>` live in `Common` under a narrow namespace
  (`RoslynSentinel.Common.ToolSurface.CallArgs`, folder `Common/ToolSurface/CallArgs/`), beside `ToolEnums` and the signature catalog
  they are checked against; the `Call<TTool>` builder (callable check, formatting) lives in `Rendering`. Owner rule: a lower-layer
  home is an acceptable intermediate step when the namespace is narrow, so a later move is mechanical.
- **2026-12-03, R8 (investigation I5, explore-tier2 sonnet): settled, no design change.** One `ActiveToolSurface` instance in both
  hosts: singleton at `Server.Advanced/ServiceRegistrationExtensionsBasic.cs:458`; the marshaller is a root singleton (`:95`) resolved
  from the root provider (`ToolRegistry.cs:39`, `SentinelToolFactory.cs:184`); stdio (`ServerStdio.cs:95,111`) and HTTP
  (`ServerHttp.cs:63,82`) share `AddRoslynSentinelToolsBasicCore`; stateless HTTP hands filters a request scope
  (csharp-sdk v2.4.0 `StreamableHttpHandler.cs:594`), which resolves the same singleton. The SDK does not catch before the filters
  (`AIFunctionMcpServerTool.InvokeAsync:297-315` has no catch; the catch in `McpServerImpl.cs:1696-1711` is outside the pipeline), so
  `CallToolFailureHandler` (wrapped at `ServiceRegistrationExtensionsBasic.cs:612-616`) sees every thrown exception except a client
  cancel (rethrown, `CallToolFailureHandler.cs:41-44`) and exceptions from filters outside it. Not checked: wrapping by
  Microsoft.Extensions.AI before the filters (covered by a seam test that throws a fact-carrying exception through the live pipeline).
  Also found: in mode `off` `CallToolFailureHandler` still runs (unconditional filter list), so thrown exceptions would get sentences
  while results would not (Q28).
- **2026-12-03, R6 (owner): five-step order, D31.** (1) `Rendering` project, `FactRenderer<T>`, dispatcher, `Facts` members (D27) and
  the CallArgs types the renderers name (`ProjectDoc`, `GetMethodSource`, `ListSolutionItems`, `Search`), wired but not called;
  (2) the two renderers move as `FactRenderer<T>`, `HintRoles` replaced by `ProjectDocCallArgs`; (3) results flip: decorating
  marshaller renders and the `ToolResultBuilder` applier call is removed in the same step; (4) exceptions flip: `CallToolFailureHandler`
  renders and `ToolErrorMapper` copies facts (D29) in the same step; (5) delete `HintRenderContext`, `HintDiscovery`, `IHasEngineHints`,
  `IResultHintApplier`, `HintRenderingGuard` and the setter check. Wire text unchanged at every step. Each flip removes the old render
  for its path in the same step (no double sentence). Tests: engine and tool tests assert `Facts`; renderer tests per table row with a
  fake `RenderContext` (callable and not); one seam test per path (result, thrown, caught) through the real marshaller and handler,
  asserting the sentence appears once; the D28 coverage test replaces the guard tests; `LeakDetectorSetUp` loses `Strict`; renderer
  and seam tests live in `Tests.Server`.
- **2026-12-03, R7 (owner): default, D32.** The step creating the project changes the CLAUDE.md layering line to
  `` `Tools.*` <- `Rendering` <- `Server.*` `` (+15 bytes) and trims at least as much elsewhere; `scripts/Test-GuidanceHygiene.ps1`
  passes; detail goes to `reference_architecture_map.md`.
- **2026-12-03, Q28 (owner): A, D33.** `CallToolFailureHandler` skips rendering when `ROSLYNSENTINEL_RESULT_MARSHALLER` is `off`, read per
  call; all three paths are sentence-free in `off` (D18). Covered by a seam test.
- **2026-12-03, R9 (owner): out of scope, D34.** Next-step categories are not part of 4.1r; the R9a-c recommendations are recorded under
  Out of scope as the starting shape for the first plan that needs them (Phase 5 not-found builders).
- **2026-12-03, Q29 (owner): B, D35. Reopens D25 (partly).** `TargetNotFound`, `TargetKind` (with the mapping from the 33 strings) and
  `PayloadFacts` move to the first Phase 5 not-found slice, which fills a table row and strips that builder's inline text in one step
  (D31 rule). 4.1r keeps the D24 shape in Current design. Downstream: D31 step 1 builds only `ProjectDocCallArgs` and
  `GetMethodSourceCallArgs`; seam tests use the existing facts (`DocHint` for results, `ThreadSafetyHint` for thrown and caught).
  Why: no unconsumed code in 4.1r (checklist item 7); a row rendered now would double the inline next step.
- **2026-12-03, Q30 (owner): B, D36. Amends D30's namespace.** `IToolCallArgs` and `CallArg<TTool>` declare the target-home namespace
  `RoslynSentinel.Tools.Core.CallArgs` while their files sit in `Common/ToolSurface/CallArgs/`, matching the hint pilot
  (`Common/ToolCallHint.cs` declares `RoslynSentinel.Services.Core.Hints`). A later `Tools.Core` project is then a file move only.
- R10 is settled by D24 (table keyed by the fact in `Rendering`; categories stay R9, later).
- **2026-12-03, Q31 (owner): C2, D37 (slot and record amended by D39). Reopens D31's "wire text unchanged" for the success path only.** Renderers return a structured
  `NextStep(string Tool, IReadOnlyDictionary<string, string> Arguments, string Purpose)` instead of text. Success: the envelope gains
  a `nextSteps` list (emitted only when non-empty, same pattern as `findings`); the only success hint today, `IdNotFound` on
  `DocTrailerIdResult` (`ProjectDoc(action: validate)`, `DocTrailerEngine.cs:331`), moves out of `Message` into it. Errors: each
  `NextStep` is formatted to text by the single formatter (`ToolCallHint`) and appended to the error message as today. Guidance
  telemetry reads tool names from the rendered `NextStep`s; the unused `GuidanceHint` (`SentinelCallToolResult.cs:372`) and
  `ForwardGuidance` go. No tool publishes an output schema (`ToolResultMarshaller.cs:54`), so no schema-budget delta. Error hints
  moving into the slot too is a Phase 5 question (Out of scope). Why: a next step is not evidence (`findings`); a structured slot
  lets a caller act on `tool` and `arguments` without parsing (checklist item 6).
- **2026-12-03, Q32 (owner): A, D38. Amends D27.** `IHasEngineHints` is renamed `IHasFacts` (member `EngineHints` renamed `Facts`,
  `HintsRendered` dropped); `IOperationResult` (default empty `Facts`) and `IOperationError` extend it. `DocTrailerIdResult` and
  `DocCloseResult` stay non-`IOperationResult` and implement `IHasFacts`. The envelope collects `(SuccessData as IHasFacts)?.Facts`,
  and T2's wrapper rule reads `IHasFacts`. Why: one interface read at every render point, no forced `IOperationResult` on two
  engine results.
- **2026-12-03, Q33 (owner): A, D39. Amends D37.** No `nextSteps` slot and no `NextStep` record: the envelope's existing `Hints`
  (`IReadOnlyList<ResponseHint>?`, `SentinelCallToolResult.cs:423`, omitted when null) carries success next steps.
  `ResponseHint(ResponseHintKind Kind, string Text)` (`Common/ResponseHint.cs:19`) gains optional `Tool` (string) and `Arguments`
  (`IReadOnlyDictionary<string, string>`), both omitted from JSON when null and set only for kind `NextCall`; for `NextCall`, `Text`
  is the purpose. Renderers return `ResponseHint?`. Wire example:
  `"hints": [{"kind": "NextCall", "text": "to list the docs and trailer IDs in use.", "tool": "ProjectDoc", "arguments": {"action": "trailers"}}]`.
  The `DoNotRepeat` producers (`RefactoringSignatureService.cs:312`, `WorkspaceFileEditService.cs:1418`) keep their wire shape.
  Why: reuse the typed advice slot (checklist items 1-3) and keep the call structured (item 6).
- **2026-12-03, Q34 (owner): A, D40.** One sentence form for every hint: the error path formats each `NextCall` hint with the
  `ToolCallHint.Next` overload (`Next: <call> <purpose>`, `Common/ToolCallHint.cs:140`), and every purpose is an infinitive
  ("to ..."). The thread-safety error sentence changes from `GetMethodSource(filePath: x, methodName: y) shows the method as
  declared.` to `Next: GetMethodSource(filePath: x, methodName: y) to see the method as declared.` The doc sentences are unchanged on
  the error path. Why: a single formatter (checklist item 2) and no form flag (item 7).
- **2026-12-03, Readiness (plan-design): independent review clean at c674428a** (explore-tier2 sonnet, 4 rounds: 28, 7, 3 and 0
  findings, all plan defects fixed in place; see Risks).

## Current design (from I3)

- Results: a decorating `IToolResultMarshaller` renders, then delegates (`Common/SentinelToolFactory.cs:176-186` passes the raw object;
  modes `on` and `passthrough`). A success result gets `NextCall` entries in the envelope's `hints`; an error result gets the
  formatted sentence appended to its error message (D37, D39, D40).
- Exceptions: `CallToolFailureHandler.InvokeAsync` renders the live exception's facts.
- Caught exceptions and folded failures: facts ride on a new wire-ignored list on `ResultError`; the 146 tool-level catches attach
  facts instead of rendering; the fold copies facts onto the error and the top layer appends the sentence.
- The forgotten-render check moves from the `SuccessData` setter to the render point.
- Removed: `HintRenderContext`, the render step in `ToolErrorMapper`, hint application in `ToolResultBuilder`, the by-name load in
  `HintDiscovery`.
- Kept until Phase 5: the reflection catalog behind `ToolCallHint` (408 lower-layer call lines).
- Simplest version (checklist item 7, 2026-12-03): render inside the existing `ToolResultMarshaller` and keep the renderers in
  `Services.*`. Rejected because `ToolResultMarshaller` lives in `Common` and the renderers need the tool surface and the CallArgs
  beside the tools, which only a layer above `Tools.*` can see without ambient state (D16, D17). The chosen design adds one decorator
  (a single `MarshalAsync`) and one call in `CallToolFailureHandler`, reuses the envelope's `hints` slot (D39) and the one formatter
  (D40), and deletes more machinery than it adds (Step 9b removes 10 files).

## Call flow and error facts (I4, 2026-12-03, explore-tier2 sonnet)

Today (traces: RenameSymbol and Member symbol-not-found, GetDiagnostics and ReadFile file-not-found, Git stage failure):

| Layer | Down | Up | Facts that survive | Tool text written here |
| --- | --- | --- | --- | --- |
| Server | tool name, raw args (filters only) | JSON text | code only (filters parse text) | `CallToolFailureHandler.cs:99-144` |
| Tool | typed params | envelope | as below | `IntelligenceTools.cs:263-264` |
| Service | typed params, sometimes `isCallable` | `ResultError(code, message, Detail?, StructuredDetail?)` | code; candidates and snippet only via `StructuredDetail`; target kind only ambient | `RefactoringSignatureService.cs:~96-114`, `GitService.cs`, `GitHintText.cs` |
| Engine | typed params, sometimes `isCallable` | typed exception with the full message; `GitResult` (code, key, text); `EngineError` (code, text) | exception type, code, rarely `Candidates` | `DeclarationNotFoundDetail.cs:28,42`, `SyntaxTargetResolver.cs`, `SnippetErrorFormatter.cs:166-167` |
| Common helpers | solution, path, name | message text | none: `DocumentLookupResult` candidates, moved-to, folder names are rendered into text and dropped | `FileNotFoundMessage.cs:88-247`, `SymbolNotFoundDetail.cs` |

Carriers to the wire: thrown `ToolException` (about 585 throw sites) mapped at 146 catches; hand-built `ResultError` (Git, legacy
literals); `EngineError` in `SymbolResolution` (D-Q57 fold not built). Vocabularies: 12, including `ToolErrorCode` (34 strings,
`SentinelCallToolResult.cs:79-247`), `GitErrorCodes` (19), ad hoc `"InvalidArguments"` (16), legacy literals (`"FileNotFound"`,
`"MethodNotFound"`, ...), `EngineErrorCode` (5), `ResultStatus` (10, derived only for 6 code groups; Git and legacy codes fall to
`Failed`), `MissingTargetKind` strings (33, ambient; "document" and "file" for one situation), `IEngineHint` keys, `GitHintKey`,
error-policy kinds, `FailureReason`, `BatchEditFailure` free codes; `TestInstanceException` takes a free code.

At the render points: the failing tool's name is available; call arguments are not (`SentinelToolFactory.cs:185`,
`CallToolFailureHandler`); typed situation data mostly does not exist above the Common helpers.

## Tests (phase 6 draft, 2026-12-03)

Wording asserts (T10, T12, T13) are allowed by checklist item 11 because the wording is under test; they build the expected text
with `CallBuilder.Format` from the renderer's output or public purpose constant, never a literal.

| # | Test (class.method) | Covers | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| T1 | `ResultErrorFactsTests.Facts_AreNotSerialized` (Tests.Basic) | D24, D27 wire shape | none | serialized JSON property set equals today's (`errorCode`, `message`, `detail`, `structuredDetail`) | equal sets |
| T2 | `OperationResultFactsTests.WrapperResults_OverrideFacts` (Tests.Server) | D27, D38 forwarding | reflection over production assemblies (names not starting `RoslynSentinel.Tests`) | offenders (a wrapper, property or collection element, whose inner type declares its own `Facts`, without its own `Facts`) | empty |
| T3 | `DocumentationFoldFactsTests.Envelope_CarriesSuccessDataFacts`, `.Fold_CopiesResultFactsOntoError` (Tests.Tools.Basic; not on `ToolResultBuilder`, which Step 9b deletes) | D27, D29, D38 fold | envelope over a `DocTrailerIdResult` carrying a `DocHint`; `ProjectDoc` validate with an invalid ID through the documentation service | envelope `Facts` contains the same instance; `ErrorData.Facts` contains a `DocHint` with key `InvalidDocId` | both hold |
| T4 | `ToolErrorMapperFactsTests.ToResultError_CopiesFactsWithoutRendering` (Tests.Server: its Step 8 assert names a `Rendering` constant, which `Tests.Tools.Basic` cannot see) | D29 | `ToolException` with a `ThreadSafetyHint` | `Facts` equals `[fact]` (Step 7); `Message` does not contain `ThreadSafetyHintRenderer.Purpose` (added in Step 8) | both hold |
| T5 | `FactRendererCoverageTests.EveryFactType_HasExactlyOneRenderer` (Tests.Server) | D28 | reflection over production assemblies (test fakes such as `FakeFact` excluded) plus `AddRendering()` container | fact types vs renderer `FactType` set; duplicates | equal sets, 0 duplicates |
| T6 | `FactRenderDispatcherTests.DuplicateRenderer_Throws`, `.EmptyFacts_ReturnsSharedEmpty`, `.UnrenderedFact_IsSkipped`, `.AppendSentences_NoHints_ReturnsMessage`, `.AppendSentences_EmptyMessage_ReturnsJoinedOnly`, `.AppendSentences_Message_JoinsWithOneSpace` (Tests.Server) | D28, hot path, separator contract (Step 5a) | fake renderers; two hints | exception type; `ReferenceEquals` to the shared empty list; count; result string built from `CallBuilder.Format` of each hint | as named; no leading space, no double space |
| T7 | `CallArgsCatalogTests.EveryCallArgsType_MatchesCatalog` (Tests.Server) | D20, R2 | reflection over `Tools.*` for `IToolCallArgs` | `ToolName` in `ToolSignatureCatalog`; each argument a parameter; enum values valid | 0 mismatches |
| T8 | `DocHintRendererTests.Render_Callable` (case per `DocHintKey`), `.Render_ToolNotCallable_ReturnsNull` (Tests.Server) | D31, D39 | fake `RenderContext` | `Kind == NextCall`, `Tool == ProjectDocCallArgs.ToolName`, `Arguments` equal `{action: trailers}`, `Text` equals the renderer's purpose constant; null | equal; null |
| T9 | `ThreadSafetyHintRendererTests` (same two shapes) (Tests.Server) | D31, D39, D40 | fake `RenderContext` | as T8 with `GetMethodSourceCallArgs` and `{filePath, methodName}` from the fact | as T8 |
| T10 | `CallBuilderTests.Call_UncallableTool_ReturnsNull`, `.Format_MatchesToolCallHintNext` (Tests.Server) | single formatter (item 2), D40 | fake `RenderContext` | null; `CallBuilder.Format(hint)` equals `ToolCallHint.Next(tool, purpose, pairs)` | as named |
| T11 | `RenderSeamTests.ReturnedResult_NextCallHintOnce` (Tests.Server) | D37, D39 | success `DocTrailerIdResult` (`IdNotFound`) through `RenderingResultMarshaller` over the real `ToolResultMarshaller` | `NextCall` entries in wire `hints`; purpose constant in `successData.message` | exactly 1; 0 |
| T12 | `RenderSeamTests.ThrownException_SentenceAppendedOnce` (Tests.Server) | D31; R8 unchecked wrap | in-process server pipeline (`CallToolFailureFilterTests` harness) with a probe tool throwing a `ThreadSafetyHint`-carrying `ToolException` (heavier: needed to prove the SDK and Microsoft.Extensions.AI deliver the live exception to the handler) | occurrences of `CallBuilder.Format(expected hint)` in the wire error message | exactly 1 |
| T13 | `RenderSeamTests.CaughtException_SentenceAppendedOnce` (Tests.Server; converted `ThreadSafetyEngineMissTests`) | D31, D40 | `CodeTransformTools` miss through `RenderingResultMarshaller` | occurrences | exactly 1 |
| T14 | `RenderSeamTests.OffMode_NoSentence` (case per path: result, thrown, caught; `[NonParallelizable]`, it sets the env var `ROSLYNSENTINEL_RESULT_MARSHALLER=off`, which `ResultMarshallerOptions.Mode` re-reads on every access, and restores it) | D33, D18 | result and caught: a container built by the public `AddRoslynSentinelToolsBasic` with mode `off` (no `IToolResultMarshaller` is registered, `ServiceRegistrationExtensionsBasic.cs:93`); thrown: the T12 pipeline with mode `off` | no `IToolResultMarshaller` resolves; thrown-path sentence occurrences | none resolves; 0 |
| T15 | `RenderSeamTests.UncallableTool_NoHint` (replaces `RestrictedSurfaceHintTests`) | D31, callable check | real `ActiveToolSurface` with `ProjectDoc` inactive | `hints` entries and sentence occurrences | 0 |
| T16 | Converted `DocumentationPinTests` (3 pins), `DocCloseTests:396-397`, `DocTrailerEngineTests:311-312` | D27, D31 | unchanged | `Facts` contains `DocHint` with the expected key; no `HintsRendered` | as named |
| T17 | `scripts/Test-GuidanceHygiene.ps1` (out-of-process: it is the budget check itself) | D32 | none | exit code | 0 |
| T18 | `NoFactsMemberReachableFromWireSchema` (moved from `ServicesHintInfrastructureTests.NoHintMemberReachableFromWireSchema` into `OperationResultFactsTests`, Tests.Server) | D27, D38 wire safety | roots: every concrete type in the production assemblies implementing `IHasFacts` (after 3a this includes the `IOperationResult`/`IOperationError` implementers) | public instance properties whose type is or holds an `IEngineHint` without `[JsonIgnore]` | none |
| T19 | `RenderSeamTests.RenderedTool_ReachesGuidanceCollector` (case per path: result, thrown) | D37 telemetry | as T11, T12 with an open `ToolGuidanceCollector` | recorded tool names | contain the hint's `Tool` exactly once |
| T20 | `ResponseHintsWireShapeTests.Serialize_NextCall_EmitsToolAndArguments`, `.Serialize_DoNotRepeat_OmitsToolAndArguments` (RoslynSentinel.Tests, existing file) | D39 wire shape | envelope with one hint | JSON property names of the hint | `kind, text, tool, arguments`; `kind, text` |

Deleted, replaced by the rows above: `ServicesHintInfrastructureTests`, `HintContextAndDiscoveryTests`, `SuccessDataRenderCheckTests`,
`ToolExceptionHintsTests`, `ToolErrorMapperRenderTests`, `ThreadSafetyHintRenderingTests`, `RestrictedSurfaceHintTests`; the `Strict` line
in both `LeakDetectorSetUp` classes. Payload-first ordering (D29) has no 4.1r test: `PayloadFacts` arrives in Phase 5 (D35).

Measurement: none; the baseline is the full suite at 0 failures. Wire changes are limited to the flip step: the `IdNotFound` next
step moves from `successData.message` to a `hints` entry (D37, D39) and the thread-safety error sentence gains the `Next:` form
(D40). Both are one sentence each with no eval or golden file containing them (I5), so there is no eval. No tool description or
parameter changes, and no tool publishes an output schema (`ToolResultMarshaller.cs:54`), so no schema-budget delta. `LayeringRatchetTests.PilotTypes_LiveInServicesCoreNamespaces`
pins `ToolCallHint`, the catalog and `ToolErrorMapper` namespaces; none of them move.

## Execution rules

Run mode: Batched - 16 slices over 10 steps, two of them `implementer-senior`; the flip (Step 8) needs a production slice and a
test slice in one commit.

- `Build` 0 errors after every slice; one `Build`/`RunTest` at a time (the dispatcher builds, lanes only edit). Each step is one
  commit except where a step says otherwise; trailers `Plan: plan_render_hints_at_top_layer` and `Co-Authored-By`.
- Text-neutral until Step 8: no wire text changes before it, and Step 8 is the only behaviour-changing step (D31 single flip).
- Steps 2-7 leave the old render path (`HintDiscovery`, appliers, `ToolErrorMapper` render) working; nothing reads the new
  members until Step 8.
- All new public types in `Rendering` are `public` (no `InternalsVisibleTo`); `Tests.Server` sees them through `Server.Advanced`.
- New files: the `Services.Core.csproj` conventions; `.cs` files CRLF per `.editorconfig` (corrected 2026-12-03, the new csproj is
  LF); namespaces: `RoslynSentinel.Rendering` for the project,
  `RoslynSentinel.Tools.Core.CallArgs` for the two contract files in `Common/ToolSurface/CallArgs/` (D36).
- `ToolHintRatchetTests` is automatic: a new file calling `ToolCallHint.Call`/`Next` needs a baseline entry or `// hint-ok:`; a
  deleted call site is removed from the baseline in the same step.
- Overlap: `plan_stateless_http_toolset_enablement.md` (APPROVED, not started) also edits `ServiceRegistrationExtensionsBasic.cs`;
  if it starts first, Step 8 re-reads the anchors (`:93-95`, `:612-616`, `:1032-1034`) before editing. No baseline depends on it.

| Step | Files | Edits | Call sites | Projects | Tier limit | Lane |
| --- | --- | --- | --- | --- | --- | --- |
| 1a | 3 (+slnx) | 4 | 0 | 2 | D1: 3 files / 10 edits | dispatcher (`CreateProject`) + `implementer` |
| 1b | 3 C# (+1 txt by the dispatcher) | 6 | 0 | 3 | D1 | `implementer` |
| 1c | 3 | 3 | 0 | 1 | D1 | `implementer` |
| 1d | 2 md | 3 | 0 | 0 | direct | dispatcher |
| 2 | about 15 | 2 renames | about 30 | 7 | over S3 (7 projects) | `implementer-senior` |
| 3a | 3 | 7 | 0 | 1 | D1 | `implementer` |
| 3b | 3 | 3 | 0 | 1 | D1 | `implementer` |
| 4a | 3 new | 3 | 0 | 1 | D1 | `implementer` |
| 4b | 3 new | 3 | 0 | 1 | D1 | `implementer` |
| 5a | 2 + 2 tests | 6 | 0 | 2 | D1 (code) + `test-writer` | `implementer`, then `test-writer` |
| 5b | 3 | 5 | 0 | 2 | D1 | `implementer` |
| 6 | 4 new + 4 tests | 4 | 0 | 2 | D1 per pair of files | `implementer` (2 slices), then `test-writer` |
| 7 | 3 + 4 tests | 4 | 0 | 3 | D1 (code) + `test-writer` | `implementer`, then `test-writer` |
| 8 | 5 + about 10 tests | about 15 | 1 | 5 | over D1 | `implementer-senior`, then `test-writer`, one commit |
| 9a | about 10 tests | deletes | 0 | 3 | `test-writer` | `test-writer` |
| 9b | about 14 | deletes | about 10 | 5 | over D1 | `implementer-senior` |
| 10 | docs | - | - | - | direct | dispatcher |

## Steps

### Step 1a - Create the `RoslynSentinel.Rendering` project
- Done: d3a36706
- Files: `RoslynSentinel.Rendering/RoslynSentinel.Rendering.csproj` (new), `RoslynSentinel.slnx`,
  `RoslynSentinel.Server.Advanced/RoslynSentinel.Server.Advanced.csproj`
- Depends on: none
- Effect: text-neutral (empty project).
- Change: `McpToolsetControl(names: ["CreateProject"], enabled: true)`, then `CreateProject` for a class library
  `RoslynSentinel.Rendering` (route from the Git split, `reference_splitting_functionality_out_of_common.md` section 1). Edit the
  csproj to the `Services.Core.csproj` conventions (net10.0, `ImplicitUsings`, `Nullable`, `Configurations`
  `Debug;Release;DebugVisualStudio`, `<Using Include="RoslynSentinel.Common" />`) with one `ProjectReference` to
  `RoslynSentinel.Tools.Basic`. Add `<ProjectReference>` to Rendering in `Server.Advanced.csproj` beside the others (lines 26-32).
  Confirm the slnx lists it among the production projects (lines 28-47) with the same
  `<BuildType Solution="DebugVisualStudio|*" Project="Debug" />` child the `Services.*` entries carry (`RoslynSentinel.slnx:33`).
  Regenerate `docs/generated/architecture_projects.md` with `scripts/Generate-ArchitectureMap.ps1` (it gains the Rendering row and
  the `Server.Advanced -> Rendering` edge; `ArchitectureDocFreshnessTests` fails until it does).
- Done when: `LoadSolution(forceReload: true)` lists the project; `Build` 0 errors; dispatcher runs `ArchitectureDocFreshnessTests`: pass.
- Defaults: a restore failure on the new csproj gets one shell `dotnet restore RoslynSentinel.slnx`, reported as a bypass
  (reference section 4, "Restore"); delete any template `Class1.cs` with `DeleteFile`.
- Effort: S

### Step 1b - Server-source lists know the new project
- Done: 0b817235
- Files: `RoslynSentinel.Common/Lifecycle/ServerBinaryStaleness.cs` (`SourcePathPrefixes`, :45-54),
  `scripts/server-source-paths.txt` (:6-13), `RoslynSentinel.Engines.Basic/TestInstanceLauncher.cs` (`GetSourceRoots` :628,
  `ReadGitStamp` :754), and the test `TestInstanceLauncherTests.GetSourceRoots_PicksCommonGitEnginesToolsAndServerFoldersOnly`
- Depends on: 1a
- Effect: text-neutral (a stale Rendering build now marks the server stale).
- Change: add `RoslynSentinel.Rendering/` (or the prefix form each list uses) to the three lists; extend the test's expected set.
  The implementer edits the three C# files (D1: 3 files); the dispatcher edits `scripts/server-source-paths.txt` directly in the
  same commit (non-C#).
- Done when: `Build` 0 errors; dispatcher runs `TestInstanceLauncherTests` and `ServerBinaryStalenessTests`: pass.
- Defaults: match each list's existing entry form exactly; the sync test between the C# list and the txt file is the arbiter.
- Effort: S

### Step 1c - Project-list ratchets cover the new project
- Done: 610bb39c
- Files: `ErrorPolicyKindRatchetTests` (`ScannedProjects`, literal `"RoslynSentinel.Services.Core"` at :28),
  `FirstMatchRatchetTests` (`IsProductionProject`, `StartsWith("RoslynSentinel.Services.")` / `("RoslynSentinel.Tools.")` at
  :25-26), `WhitespaceRatchetTests` (`IsProductionProject`, same shape at :179-180)
- Depends on: 1a
- Effect: text-neutral.
- Change: `ErrorPolicyKindRatchetTests`: add `"RoslynSentinel.Rendering"` beside the Services.Core literal. The other two: add
  `|| name == "RoslynSentinel.Rendering"` (the variable each method already tests) beside the `StartsWith` clauses. Not edited, by
  decision: `NewlineLiteralRatchetTests.IsInScopeProject` (:64) and `LayeringRatchetTests.IsScannedProject` (:264) scan only Common,
  Git and Engines.*, so Services and Tools are out of their scope too; `LayeringRatchetTests` has no allowed-reference map.
- Done when: `Build` 0 errors; dispatcher runs the three edited test classes: pass.
- Defaults: none.
- Effort: S

### Step 1d - CLAUDE.md and architecture map (D32)
- Done: cf65302a
- Files: `CLAUDE.md`, `docs/current/references/reference_architecture_map.md`
- Depends on: 1a
- Effect: text-neutral (guidance).
- Change: the CLAUDE.md layering line becomes `` `Common` <- `Git` <- `Engines.*` <- `Services.*` <- `Tools.*` <- `Rendering` <-
  `Server.*` `` (+15 bytes, no other added text); CLAUDE.md is at the 15 KB budget, so trim at least 15 bytes elsewhere (move detail
  to the map). Add `Rendering` (turns typed facts into hints and sentences) to the map's Layers table. Re-run
  `scripts/Generate-ArchitectureMap.ps1` if the map's generated part reads the layer text.
- Done when: `scripts/Test-GuidanceHygiene.ps1` exits 0 (T17); `ArchitectureDocFreshnessTests` pass.
- Defaults: the trim moves wording, never drops a rule; commit only the lines this step changed.
- Effort: S

### Step 2 - Rename `IHasEngineHints` to `IHasFacts` (D38)
- Done: 8a659e3d
- Files: `RoslynSentinel.Common/EngineHints/IHasEngineHints.cs` (renamed `IHasFacts.cs`), `RoslynSentinel.Common/ToolException.cs`
  (:36), `RoslynSentinel.Engines.Basic/DocTrailerEngine.cs` (:103, :111, :331, :831, :1008, :1016),
  `RoslynSentinel.Engines.Basic/ThreadSafetyEngine.cs` (:132), and every reader the renames update (`ToolErrorMapper.cs`,
  `DocTrailerHintRendering.cs`, `HintDiscovery.cs`, `HintRenderingGuard.cs`, the test fakes in `SuccessDataRenderCheckTests` and
  `ServicesHintInfrastructureTests`, and the tests asserting `EngineHints`)
- Depends on: none (pairs with Step 1)
- Effect: text-neutral (rename only; `HintsRendered` stays until Step 9b).
- Change: two operations. (1) `RenameSymbol` type `IHasEngineHints` -> `IHasFacts` (the tool renames the file when it is named
  after the type). (2) `RenameSymbol` member `EngineHints` -> `Facts` on `IHasFacts` (docCommentId
  `P:RoslynSentinel.Common.EngineHints.IHasEngineHints.EngineHints` before the type rename), then separately on `ToolException`
  (:36), which is not an implementer. Then two small edits: `HintsRendered` in `IHasFacts` gets the default body `=> false` (so
  Step 3a's `IOperationResult`/`IOperationError : IHasFacts` needs no new member on any implementer; removed in 9b),
  `DocumentationWireShapeTests.EngineOnlyNames` (:20) changes `"engineHints"` to `"facts"`, and two preparations for 3a, which
  widens `IHasFacts` to about 95 more types: `ToolException.Facts` gets `[JsonIgnore]`, and the type sets of
  `ServicesHintInfrastructureTests.EveryHintResult_HasExactlyOneApplier` (:65-73) and `.NoHintMemberReachableFromWireSchema`
  (:79-83) are restricted to concrete types implementing `IHasFacts` but neither `IOperationResult` nor `IOperationError` (today's
  set exactly: `DocTrailerIdResult` and `DocCloseResult`).
- Done when: `Build` 0 errors; `Search(mode: text, query: "EngineHints\\b", includeTests: true)` returns only comments and the
  `RoslynSentinel.Common.EngineHints` namespace.
- Defaults: namespace `RoslynSentinel.Common.EngineHints` and the name `IEngineHint` stay (D27); `[JsonIgnore]` attributes travel
  with the renamed members unchanged. Probe (2026-12-03, `RenameSymbol` dry run on the interface member): 11 files changed; the
  residual mentions were namespace lines, the separate `ToolException` member and its tests (`ToolErrorMapperRenderTests`,
  `ToolExceptionHintsTests`), and docs.
- Effort: S

### Step 3a - `Facts` on the outcome interfaces and the envelope (contract)
- Done: 04b50398
- Files: `RoslynSentinel.Common/IOperationResult.cs` (:15-25), `RoslynSentinel.Common/IOperationError.cs` (:7-32),
  `RoslynSentinel.Common/SentinelCallToolResult.cs`
- Depends on: 2
- Effect: text-neutral (no reader yet).
- Change:
  - `IOperationResult : IHasFacts` and `IOperationError : IHasFacts`, each with the default
    `IReadOnlyList<IEngineHint> IHasFacts.Facts => [];` so the 70 and 24 implementers do not change.
  - `ResultError` (:499-513): `[JsonIgnore] public IReadOnlyList<IEngineHint> Facts { get; init; } = [];`.
  - Envelope `SentinelCallToolResult<TSuccess, TError>` (:280): `[JsonIgnore] public IReadOnlyList<IEngineHint> Facts =>
    (SuccessData as IHasFacts)?.Facts ?? (ErrorData as IHasFacts)?.Facts ?? [];`.
  - `IFindingsEnvelope` (:253; `WithAddedFindings` at :264) gains `object WithAddedHints(IReadOnlyList<ResponseHint> extra)` and
    `object WithErrorMessageRewritten(Func<string, string> rewrite)`; the envelope implements both as
    `throw new NotImplementedException(); // TODO implement (Step 5b)`.
- Done when: `Build` 0 errors.
- Defaults: `ToolException.Facts` (Step 2) implements `IHasFacts.Facts` implicitly; `HintsRendered` has its Step 2 default; no
  implementer gains a member (no type declares `Facts` today: Search 0 hits).
- Effort: S

### Step 3b - `ResponseHint` call fields and the CallArgs contracts (D39, D30, D36)
- Done: bec36d55
- Files: `RoslynSentinel.Common/ResponseHint.cs`, `RoslynSentinel.Common/ToolSurface/CallArgs/IToolCallArgs.cs` (new),
  `RoslynSentinel.Common/ToolSurface/CallArgs/CallArg.cs` (new)
- Depends on: none (pairs with 3a: disjoint files)
- Effect: text-neutral (null fields are omitted, so the two `DoNotRepeat` producers keep their wire shape).
- Change:
  - `ResponseHint` gains `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Tool { get; init; }` and the
    same for `public IReadOnlyDictionary<string, string>? Arguments { get; init; }`; doc comment: set only for `NextCall`, where
    `Text` is the purpose.
  - `namespace RoslynSentinel.Tools.Core.CallArgs;` `public interface IToolCallArgs { static abstract string ToolName { get; } }` and
    `public readonly record struct CallArg<TTool>(string Name, string Value) where TTool : IToolCallArgs;`.
- Done when: `Build` 0 errors.
- Defaults: the folder `Common/ToolSurface/CallArgs/` is new; namespaces per D36 (target home), not the folder.
- Effort: S

### Step 4a - Rendering contract skeleton, part 1
- Done: 18045ee9
- Files (new, `RoslynSentinel.Rendering/`): `FactRenderer.cs`, `RenderContext.cs`, `CallBuilder.cs`
- Depends on: 1a, 3b
- Effect: text-neutral (no callers).
- Change (one `CreateFile` per file):
  - `FactRenderer.cs`: `public interface IFactRenderer { Type FactType { get; } ResponseHint? Render(IEngineHint fact, RenderContext
    context); }` and `public abstract class FactRenderer<TFact> : IFactRenderer where TFact : IEngineHint` with `FactType =>
    typeof(TFact)`, the interface method casting to `TFact`, and `protected abstract ResponseHint? Render(TFact fact, RenderContext
    context);` (real bodies; intentional two types in one file: the base and its interface).
  - `RenderContext.cs`: `public sealed record RenderContext(string? ToolName, Func<string, bool> IsCallable);`.
  - `CallBuilder.cs`: `public static class CallBuilder` with `public static ResponseHint? Call<TTool>(RenderContext context, string
    purpose, params CallArg<TTool>[] arguments) where TTool : IToolCallArgs` and `public static string Format(ResponseHint hint)`,
    both with the body `throw new NotImplementedException(); // TODO implement (Step 5a)`.
- Done when: `Build` 0 errors.
- Defaults: none beyond the signatures above.
- Effort: S

### Step 4b - Rendering contract skeleton, part 2
- Done: c710c264
- Files (new, `RoslynSentinel.Rendering/`): `FactRenderDispatcher.cs`, `RenderingResultMarshaller.cs`,
  `RenderingServiceCollectionExtensions.cs`
- Depends on: 4a
- Effect: text-neutral (not registered).
- Change (one `CreateFile` per file, stub bodies `throw new NotImplementedException(); // TODO implement (Step 5a|5b)`):
  - `public sealed class FactRenderDispatcher` with ctor `(IEnumerable<IFactRenderer> renderers)`,
    `public IReadOnlyList<ResponseHint> Render(IReadOnlyList<IEngineHint> facts, RenderContext context)` and
    `public static string AppendSentences(string message, IReadOnlyList<ResponseHint> hints)` (5a).
  - `public sealed class RenderingResultMarshaller : IToolResultMarshaller` with ctor `(IToolResultMarshaller inner,
    FactRenderDispatcher dispatcher, ActiveToolSurface? surface)` and the interface's `MarshalAsync` (5b).
  - `public static class RenderingServiceCollectionExtensions` with `public static IServiceCollection AddRendering(this
    IServiceCollection services)` (5b).
- Done when: `Build` 0 errors.
- Defaults: `IServiceCollection` reaches the project transitively (`ModelContextProtocol` 2.4.0 via `Common.csproj:24`); add no
  package reference unless the build says so, then `Microsoft.Extensions.DependencyInjection.Abstractions` at the version already
  resolved for `Common`.
- Effort: S

### Step 5a - Implement the call builder and the dispatcher
- Done: d51a2535
- Files: `RoslynSentinel.Rendering/CallBuilder.cs`, `RoslynSentinel.Rendering/FactRenderDispatcher.cs`; tests (new, Tests.Server):
  `CallBuilderTests.cs`, `FactRenderDispatcherTests.cs`
- Depends on: 4b
- Effect: text-neutral (no callers).
- Change:
  - `Call<TTool>`: null when `!context.IsCallable(TTool.ToolName)`; else `new ResponseHint(ResponseHintKind.NextCall, purpose) {
    Tool = TTool.ToolName, Arguments = <name -> value> }` (order not significant: the formatter orders by the tool's schema).
  - `Format`: `ToolCallHint.Next(hint.Tool!, hint.Text, <Arguments as (Name, Value) pairs>)`, the overload
    `Next(string, string, params (string Name, string Value)[])` at `ToolCallHint.cs:144` (the single formatter; it orders arguments
    by the tool's schema, reads the ambient `ToolCallHint.Current` catalog (:32, kept until Phase 5) and records guidance telemetry
    through `Call`, `ToolCallHint.cs:84`). Add `CallBuilder.cs` to the baseline `docs/known-handwritten-tool-hints.txt`
    (`ToolHintRatchetTests`).
  - Dispatcher ctor builds a `FrozenDictionary<Type, IFactRenderer>` by `FactType`; a duplicate `FactType` throws
    `InvalidOperationException` naming both renderer types. `Render` returns a shared static empty list when `facts` is empty, skips
    facts with no renderer or a null result. `AppendSentences(message, hints)`: `message` when `hints` is empty; else
    `joined = string.Join(" ", hints.Select(CallBuilder.Format))` and the result is `joined` when `message` is empty, otherwise
    `message + " " + joined` (one space, the separator today's appliers use, `DocTrailerHintRendering.cs:15`).
- Done when: `Build` 0 errors; dispatcher runs T6 and T10: pass.
- Defaults: an unknown fact type at render time is skipped, not thrown (T5 guarantees coverage at test time).
- Effort: S

### Step 5b - Implement the decorator, the envelope copies and `AddRendering`
- Done: edbb42a9
- Files: `RoslynSentinel.Rendering/RenderingResultMarshaller.cs`, `RoslynSentinel.Rendering/RenderingServiceCollectionExtensions.cs`,
  `RoslynSentinel.Common/SentinelCallToolResult.cs` (the two Step 3a stubs)
- Depends on: 5a
- Effect: text-neutral (not registered until Step 8).
- Change:
  - Envelope `WithAddedHints`: `this with { Hints = [.. Hints ?? [], .. extra] }`; `WithErrorMessageRewritten(rewrite)`: when
    `ErrorData` is a `ResultError re`, `this with { ErrorData = (TError)(object)(re with { Message = rewrite(re.Message) }) }`;
    otherwise `this`.
  - `MarshalAsync`: when `result` is an `IFindingsEnvelope` that is also `IHasFacts` with facts, build `RenderContext(toolName,
    surface is null ? _ => true : surface.IsCallable)` and render; no hints -> unchanged. Error envelope (`IsError`) ->
    `WithErrorMessageRewritten(m => FactRenderDispatcher.AppendSentences(m, hints))`; success -> `WithAddedHints(hints)` and
    `ToolGuidanceCollector.Record(hint.Tool, <the hint's "operation" or "action" argument, else null>)` per hint. Then delegate to
    `inner` with the possibly copied result.
  - `AddRendering()`: scan `typeof(RenderingServiceCollectionExtensions).Assembly` for non-abstract `IFactRenderer` types, register
    each as a singleton `IFactRenderer`, and register `FactRenderDispatcher` as a singleton.
- Done when: `Build` 0 errors (T5 is written in Step 6: `DocHint` and `ThreadSafetyHint` exist already, so it cannot pass before
  their renderers do).
- Defaults: a null surface means every tool is callable (today's behaviour when `HintRenderContext.Current` is null); the error path
  records telemetry only through `Format` (no second `Record`).
- Effort: S

### Step 6 - CallArgs types and the two renderers
- Done: 331db51f
- Files (new): `RoslynSentinel.Tools.Basic/ProjectDocCallArgs.cs` (beside `DocumentationTools.cs`),
  `RoslynSentinel.Tools.Basic/GetMethodSourceCallArgs.cs` (beside `WorkspaceReadNavigationTools.cs`),
  `RoslynSentinel.Rendering/DocHintRenderer.cs`, `RoslynSentinel.Rendering/ThreadSafetyHintRenderer.cs`; tests (new, Tests.Server):
  `FactRendererCoverageTests.cs` (T5, against an `AddRendering()` container), `CallArgsCatalogTests.cs` (T7), `DocHintRendererTests.cs` (T8), `ThreadSafetyHintRendererTests.cs` (T9)
- Depends on: 5b (T5 runs against an `AddRendering()` container) (slices: A = the two CallArgs files, B = the two renderers after
  A, then the tests)
- Effect: text-neutral (renderers registered by scan only once Step 8 calls `AddRendering`).
- Change:
  - Both CallArgs types are `public sealed` (`Tests.Server` has no `InternalsVisibleTo` from `Tools.Basic`, `Tools.Basic.csproj:19-21`).
    `ProjectDocCallArgs : IToolCallArgs` (`ToolName => "ProjectDoc"`) with `public static CallArg<ProjectDocCallArgs>
    Action(DocAction value)`; `GetMethodSourceCallArgs` (`"GetMethodSource"`) with `FilePath(string)` and `MethodName(string)`.
    Values are the wire spellings the tool accepts (`DocAction` members are lowercase, `Common/ToolEnums.cs:316`, so
    `value.ToString()`); T7 checks enum values against the catalog. Signatures checked against
    `ProjectDocTool` (`DocumentationTools.cs:42`) and `GetMethodSourceTool` (`WorkspaceReadNavigationTools.cs:32`).
  - `DocHintRenderer : FactRenderer<DocHint>`: public purpose constants `TrailersPurpose = "to list the docs and trailer IDs in use."`
    (keys `IdNotFound`, `InvalidDocId`) and `DocsPurpose = "to list the docs."` (`CloseIdNotFound`), each
    `CallBuilder.Call(context, purpose, ProjectDocCallArgs.Action(DocAction.trailers))` (today's role `HintRoles.Get(HintRole.DocTrailers)`).
  - `ThreadSafetyHintRenderer : FactRenderer<ThreadSafetyHint>`: `Purpose = "to see the method as declared."` (D40),
    `CallBuilder.Call(context, Purpose, GetMethodSourceCallArgs.FilePath(fact.FilePath), GetMethodSourceCallArgs.MethodName(fact.MethodName))`
    for key `MethodHasNoBlockBody`.
- Done when: `Build` 0 errors; dispatcher runs T5, T7, T8, T9: pass.
- Defaults: wording and argument sets copy `DocTrailerHintRendering.cs:51-61` and `ThreadSafetyHintRendering.cs` except the D40
  purpose; a key with no current sentence returns null.
- Effort: S

### Step 7 - Facts reach `ResultError` (D29)
- Done: 15c298b0. Deviation: T2 found four wrapper results in Engines.Basic; each now forwards its inner facts.
- Files: `RoslynSentinel.Services.Basic/Docs/DocumentationService.cs` (`Fold`, ~:537-553), `RoslynSentinel.Services.Core/ToolErrorMapper.cs`
  (`ToResultError`, :26); tests (new): `ResultErrorFactsTests.cs` (T1) in Tests.Basic; `OperationResultFactsTests.cs` (T2, T18) in
  Tests.Server (the only test project that sees every production assembly, Advanced included);
  `DocumentationFoldFactsTests.cs` (T3) in Tests.Tools.Basic; `ToolErrorMapperFactsTests.cs` (T4) in Tests.Server
- Depends on: 3a
- Effect: text-neutral (facts copied; `ToolErrorMapper` still renders until Step 8).
- Change: every `ResultError` the fold builds from an `IHasFacts` core sets `Facts = core.Facts`; `ToResultError` sets `Facts =
  ex is IHasFacts h ? h.Facts : []` on the error it returns (payload facts arrive in Phase 5, D35). T2 rule: a wrapper (property or
  collection element) whose inner type declares its own `Facts` declares its own `Facts` (13 wrappers today, none qualifying).
- Done when: `Build` 0 errors; dispatcher runs T1, T2, T3, T4, T18: pass. In this step T4 asserts only `Facts == [fact]` (the
  mapper still renders until Step 8, which adds T4's message assert: `Message` does not contain `ThreadSafetyHintRenderer.Purpose`).
- Defaults: T18 is added here beside the original, which Step 8 deletes.
- Effort: S

### Step 8 - The flip (behaviour-changing; one commit)
- Done: 9899f012. Deviation: T19's thrown case asserts one suggestion was counted, not that it names GetMethodSource.
- Files: `RoslynSentinel.Services.Core/ToolErrorMapper.cs` (render :50-51 and `ToErrorMessage`),
  `RoslynSentinel.Services.Core/ToolResultBuilder.cs` (applier call :18-26 and the guard call), `RoslynSentinel.Common/SentinelCallToolResult.cs`
  (setter check :347), `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs` (:93-95, `AddRendering()`),
  `RoslynSentinel.Server.Advanced/CallToolFailureHandler.cs` (after :78); tests: `RenderSeamTests.cs` (new, Tests.Server: T11-T15,
  T19, with a probe tool in the `CallToolFailureFilterTests` harness for T12), converted `DocumentationPinTests` (:65, :76, :87),
  `DocumentationWireShapeTests` (:49, :74), `ThreadSafetyEngineMissTests` (:27, :82, :93, now T13), `ToolErrorMapperFactsTests` (T4
  message assert); deleted (they assert the removed render or guard): `ToolErrorMapperRenderTests`, `ServicesHintInfrastructureTests`
  (T18 lives in Step 7) and `SuccessDataRenderCheckTests` (needs the setter check); `HintContextAndDiscoveryTests` calls the old
  machinery directly, stays green and goes in 9a
- Depends on: 5b, 6, 7
- Effect: behaviour-changing: the `IdNotFound` next step leaves `successData.message` and appears as one `NextCall` entry in `hints`
  (D37, D39); the thread-safety error sentence reads `Next: GetMethodSource(...) to see the method as declared.` (D40); all other
  sentences unchanged; mode `off` shows none (D33). `ToolErrorMapper.ToErrorMessage` (`ToolErrorMapper.cs:37-40`) no longer renders;
  its one caller (`AsyncifyTools.cs:3955`, `ExtractEventHandlers` per-item reason) never sees a fact today (only
  `ThreadSafetyEngine.cs:132` and the doc results produce facts), so nothing visible changes there; Phase 5 owns per-item facts.
- Change:
  - `ToolErrorMapper.ToResultError` and `ToErrorMessage` stop rendering (facts stay on `ResultError.Facts` from Step 7).
  - `ToolResultBuilder.Build` stops calling the applier and `HintRenderingGuard`; the envelope `SuccessData` setter drops
    `HintRenderingGuard.CheckRendered`.
  - Registration (`:93-95`, today `AddSingleton<IToolResultMarshaller, ToolResultMarshaller>()`): when mode != `Off`,
    `services.AddSingleton<ToolResultMarshaller>()` (DI keeps choosing among its three ctors, `ToolResultMarshaller.cs:66, :72, :79`,
    exactly as today) and `services.AddSingleton<IToolResultMarshaller>(sp => new RenderingResultMarshaller(
    sp.GetRequiredService<ToolResultMarshaller>(), sp.GetRequiredService<FactRenderDispatcher>(), sp.GetService<ActiveToolSurface>()))`;
    call `services.AddRendering()` unconditionally.
  - `CallToolFailureHandler`: after building the `ResultError` (:78), when `ResultMarshallerOptions.Mode` (`ResultMarshallerOptions.cs:32`,
    read at call time) is not `Off` and `services` resolves `FactRenderDispatcher`, replace the error with
    `error with { Message = FactRenderDispatcher.AppendSentences(error.Message, dispatcher.Render(error.Facts, new RenderContext(toolName,
    <ActiveToolSurface from services, else all callable>))) }` before the wire text is built.
  - Production slice (`implementer-senior`), then test slice (`test-writer`), then one commit.
- Done when: `Build` 0 errors; dispatcher runs T11-T16, T19 and the converted classes: pass; then the fast suite: 0 failures.
- Defaults: the `HintRenderContext.Current` assignment (:1032) and guard wiring (:1034) stay until 9b (harmless: nothing reads them
  after this step); pins assert facts on direct tool-method calls (T16) and wording only through the marshaller (T11-T13).
- Effort: M

### Step 9a - Delete the tests of the old machinery
- Done: 8be9d42e
- Files: `HintContextAndDiscoveryTests`, `ThreadSafetyHintRenderingTests`, `RestrictedSurfaceHintTests`
  (Tests.Tools.Basic); `ToolExceptionHintsTests` (Tests.Basic);
  `ToolGuidanceTrackingTests` (Tests.Server, the `GuidanceHint` cases at :275-298); `DocCloseTests` :396-397 and
  `DocTrailerEngineTests` :311-312 (drop the `HintsRendered` asserts); both `LeakDetectorSetUp` classes (the `HintRenderingGuard.Strict`
  lines, Tests.Basic :11, :12, :18 and the same in Tests.Tools.Basic)
- Depends on: 8
- Effect: text-neutral.
- Change: `DeleteFile` for whole classes; edit the rest.
- Done when: `Build` 0 errors; fast suite 0 failures.
- Defaults: a test in a deleted class that covers behaviour not in T1-T20 is reported, not kept silently.
- Effort: S

### Step 9b - Delete the old render machinery
- Done: 3760249e
- Files: `RoslynSentinel.Services.Core/HintRenderContext.cs`, `HintDiscovery.cs`, `IResultHintApplier.cs`, `IEngineHintRenderer.cs`,
  `HintRoleEntry.cs`, `ToolResultBuilder.cs` (its callers: `DocumentationService.cs:528`,
  `Tests.Tools.Basic/DocumentationResultMappingTests.cs:174-179` (6 calls), `DocumentationWireShapeTests.cs:26`, `:47` and the close
  case; each becomes the two-line envelope construction `Build` holds today after its applier block, `ToolResultBuilder.cs:31-34`:
  `var e = fold(core); return e is null ? new SentinelCallToolResult<object> { IsError = false, SuccessData = core } : new
  SentinelCallToolResult<object> { IsError = true, ErrorData = e };`, as a private helper in each file with more than one call);
  `RoslynSentinel.Services.Basic/DocTrailerHintRendering.cs`, `ThreadSafetyHintRendering.cs`;
  `RoslynSentinel.Common/EngineHints/HintRenderingGuard.cs`, `RoslynSentinel.Common/GuidanceHint.cs`; edits in `IHasFacts.cs` and
  `DocTrailerEngine.cs` (drop `HintsRendered`, :115, :1020), `SentinelCallToolResult.cs` (drop `GuidanceHint` with its doc block, :366-372),
  `ToolResultMarshaller.cs` (drop `ForwardGuidance` with the comment above it, :186-218, and its call :95), `ServiceRegistrationExtensionsBasic.cs` (:1032,
  :1034), `ToolTelemetryRecorder.cs:130` (comment), `DocumentationWireShapeTests.cs` (drop `"hintsRendered"` from
  `EngineOnlyNames` :20; rename the test methods at :23, :38, :61 and reword the comments at :13, :40, :65 that name `HintsRendered`),
  and the remaining mentions: the cref at `Services.Basic/Docs/DocumentationService.cs:532` (else CS1574), the comment at
  `DocumentationResultMappingTests.cs:166`, the comment at `Tests.Basic/LeakDetectorSetUp.cs:7` and the same comment in the
  `Tests.Tools.Basic` copy if present
- Depends on: 9a
- Effect: text-neutral.
- Change: `DeleteFile` per file, then the edits; remove the deleted call sites from `docs/known-handwritten-tool-hints.txt`.
- Done when: `Build` 0 errors (Solution flavor: `scripts/build.ps1 -Flavor Solution`); `Search(mode: text, query:
  "HintRenderContext|HintDiscovery|HintRenderingGuard|HintsRendered|GuidanceHint|IResultHintApplier|IEngineHintRenderer|HintRoles|ToolResultBuilder",
  includeTests: true)`: 0 hits (the search covers `.cs` files only).
- Defaults: `LayeringRatchetTests.PilotTypes_LiveInServicesCoreNamespaces` names none of the deleted types (verified: it pins
  `ToolCallHint`, the catalog types and `ToolErrorMapper`); a ratchet baseline naming a deleted file loses that entry.
- Effort: M

### Step 10 - Docs, stub sweep, full run
- Done: 3b3b3b11. Closing full run at 3b3b3b11 (2026-12-04): 6 failures - five that predate the run, and Coordinator_AppendsCompletedRowForFinishedPass (file lock), which passed alone.
- Files: `docs/current/references/reference_architecture_map.md` (render points, `Rendering` contents), `scripts/Generate-ArchitectureMap.ps1`
  output, `docs/current/references/reference_exception_wire_routes.md` (render step), this plan, the roadmap (Phase 4.1r done),
  `proposal_engines_report_facts_tool_layer_writes_text.md` (amendment status), TODO.md, INBOX.md
- Depends on: 9b
- Effect: text-neutral.
- Change: regenerate the architecture map (`scripts/Generate-ArchitectureMap.ps1`); update the docs above; `Search(mode: text,
  query: "NotImplementedException")` over the plan's files: 0 hits; full `RunTest`.
- Done when: stub search 0 hits; full suite 0 failures (or each failure reported as new); build warnings compared with
  `docs/known-build-warnings.*.txt`; plan Status `IMPLEMENTED`.
- Defaults: a failure seen only on the full/parallel run is reported with its test name, not retried into green.
- Effort: S

## Out of scope

- Converting lower-layer `ToolCallHint` calls (Phase 5); the Git hint conversion (Phase 4.1c).
- Next-step categories (D34). Starting shape for the first plan that needs them (Phase 5 not-found builders), from R9: the renderer
  maps the fact key to a step (only the top knows which tool failed); a tool joins a step by its `<Tool>CallArgs` implementing a step
  interface with a static method taking the fact's data, plus an order, with no attribute on the tool method; name `NextStep`, not
  `Category` (clashes with NUnit and System.ComponentModel). Relates to D-Q52 (roles) and `proposal_tool_role_attribute.md` (PROPOSED;
  it concluded a bare category cannot yield a printable call). Callable check (verified, `Common/ActiveToolSurface.cs`):
  `IsCallable(name)` is true when the tool's declaring class is active under `--mode` and the name passes the allow-list, or a runtime
  toolset row exists (`McpToolsetControl`); it answers false for the always-on `ServerStatusTools`.

## Migration inventory (I5, 2026-12-03)

Renderers `Services.Basic/DocTrailerHintRendering.cs` (86 lines;
  two `IResultHintApplier`s plus `IEngineHintRenderer<DocHint>`; names `ProjectDoc(action: trailers)` via `HintRoles`) and
  `ThreadSafetyHintRendering.cs` (28; literal `GetMethodSource`); infrastructure in `Services.Core` (`HintRenderContext` 23,
  `HintDiscovery` 181, the two interfaces); `HintRenderContext` set only at `ServiceRegistrationExtensionsBasic.cs:1032`. Tests: 8
  classes in the plan's scope (`ServicesHintInfrastructureTests` 5, `HintContextAndDiscoveryTests` 3, `ToolErrorMapperRenderTests` 4,
  `ThreadSafetyHintRenderingTests` 3, `RestrictedSurfaceHintTests` 2, `DocumentationWireShapeTests` 2 of 3, `SuccessDataRenderCheckTests`
  5, `ToolExceptionHintsTests` 1), plus `DocumentationPinTests` (3 exact pins, call the tool method directly), `ThreadSafetyEngineMissTests`
  (Tests.Server, exact `EndsWith`), `DocCloseTests:396-397` and `DocTrailerEngineTests:311-312` (assert `HintsRendered == false`), and
  `LeakDetectorSetUp` (sets `HintRenderingGuard.Strict`). No goldens or eval files contain the sentences.

## Risks and open decisions

- For owner review (run of 2026-12-03, owner away; recommendation for each: accept): the envelope `Facts` uses the success facts when
  non-empty, else the `ErrorData` facts (Step 3a's `??` chain hid error facts behind an empty list); four `Engines.Basic` wrapper
  results forward inner `Facts` (Step 7); T19's thrown case counts one suggestion without naming the tool (Step 8); no mapper-level
  test that a fact-less message is unchanged, and no direct default/init test for `ToolException.Facts`, after the old test classes
  were deleted; `CallBuilder.cs` needed no hint-baseline entry (Step 5a).
- Step-verification defaults (no owner decision, folded into Steps 7 and 8): T2's wrapper rule (13 wrappers today, none
  qualifying, so no baseline); `ToolErrorMapper.ToErrorMessage` (1 caller, `AsyncifyTools.cs:3955`) stops rendering in Step 8; T18
  re-targets the wire-schema guard to `Facts`; T19 checks guidance telemetry on the result and thrown paths.
- Tool routes: `CreateProject` plus csproj edits is the route recorded by the Git split (`reference_splitting_functionality_out_of_common.md`
  section 1, 2026-11-26; `CreateProject` is gated in toolset `projectAdmin`, and `McpToolsetControl` accepts the tool name);
  `RenameSymbol` probed by dry run 2026-12-03 (Step 2 Defaults); `DeleteFile` and `CreateFile` are routine.
- Readiness round 1 (2026-12-03, explore-tier2 sonnet): 28 findings, all plan defects (no owner question); fixed in place.
  Round 2: 26 of 28 confirmed fixed, 7 new (A-G: the 3a widening vs `ServicesHintInfrastructureTests`, T4 project, 9b residual
  mentions, a file path, named test cases, separator tests, T14 env var), all plan defects; fixed in place. Not
  checked by the reviewer and accepted as covered by tests: the telemetry collector being open at the handler (T19 thrown case),
  every tool passing through the marshaller (T11-T13 use the real pipeline), the Microsoft.Extensions.AI wrap (T12).
- Overlaps (checked 2026-12-03): `plan_stateless_http_toolset_enablement.md` (APPROVED, not started) edits
  `Server.Advanced/ServiceRegistrationExtensionsBasic.cs` (1339 lines; this plan adds one `AddRendering()` call and the handler
  wiring) and keeps toolset state shared (the singleton `ActiveToolSurface` R8 relies on); `plan_error_codes_follow_cause.md`
  (IN-PROGRESS, parked) owns the error-code slices D25 sequences; this plan changes no code.
- Carried from D24: the typed-exceptions proposal's "rich snippet guidance must not regress" applies when `SnippetErrorFormatter` text
  moves up (Phase 5); `finding_engine_layer_anonymous_and_untyped_returns.md` item 4 (`StructuredDetail` typed
  `IReadOnlyList<object>?`) is separate from the facts list.
