# Typed response pipeline: the envelope travels to the end, one swappable wire writer

**Status:** IMPLEMENTED 2026-12-14 as the three plans of the step 8 decision below (design APPROVED 2026-12-06, then parked until step 8; plan 3: [plan_result_envelope_step8_wire_shapes.md](../../plans/closed/plan_result_envelope_step8_wire_shapes.md)). It was parked because the layering cleanup went first and it was to be decided again at step 8 of [proposal_result_envelope_ownership_and_flat_wire.md](../proposal_result_envelope_ownership_and_flat_wire.md) (D60), and the "Order" section below is not the current order. The envelope travels typed through one stage chain to one swappable wire writer; split
out of the result envelope proposal by its D47, ordered by its D50; readiness review clean (decision log of the result
envelope proposal). Roadmap Phase 4.1e.

**Step 8 decision, 2026-12-13:** build it in three plans, with no writer class: the envelope keeps its
`[JsonPropertyName]` attributes and a shape is an ordered list of JSON-tree transforms (S8-D15, S8-D16 of
[plan_result_envelope_step8.md](../../plans/closed/plan_result_envelope_step8.md), which implemented the response slot).
Where this document says `IWireShapeWriter`, `NestedWriter` or explicit key mapping, that plan wins.

**Plan 2 (typed stages) landed 2026-12-13** (commits d290f428..18335ac2, `plan_result_envelope_step8_typed_stages.md`):
one SDK call-tool filter over an ordered stage list, but serialization stays inside the tool invocation (owner decision
Q1). Stages record stamps and one emit stage (`ResponseEmit`) writes them into the text. So where this document says the
writer or serialization moves to the outermost filter, the marshal hook returns a placeholder, or body producers store
envelopes ("Shape of the pipeline", "Order" steps 1-2), plan 2 did not do that; it also kept the `ToolError` stage and
left the transcript inside the echo. The tasks-path holder flow (open question 1) is tested (`TasksResponseSlotTests`).
Plan 3 (wire shapes) landed 2026-12-14. Current behaviour: [reference_tool_response_pipeline.md](../../references/reference_tool_response_pipeline.md).

## Motivation

Changing what reaches the model is expensive because the response is text from early on and every later stage reads or
rewrites JSON keys by name.

- The tool's typed `SentinelCallToolResult<T>` becomes text at `ToolResultMarshaller.cs:102` (`Passthrough`, runtime-type
  serialization); the SDK wraps the string as one `TextContentBlock` (SDK 2.4.1 `AIFunctionMcpServerTool.cs:338-343`).
  No typed object survives past that point; only async-local side state (`ToolCallContext.cs:16` and similar holders).
- 16 call-tool filters plus 2 optional ones run around the call (`BuildCallToolFilterRegistrations`,
  `Server.Advanced/ServiceRegistrationExtensionsBasic.cs:309-349`; first registered is outermost). 10 of them are
  shape-aware: they parse the body and read or write keys by name.

| Filter | Reads | Writes |
| --- | --- | --- |
| ToolCallEcho (`ToolCallEcho.cs:82-133`) | body | `toolCall` first key, one-shot `ReplaceSnippetLimits` key, wraps non-object text; re-serializes JSON bodies with `SharedJsonOptions.Compact` |
| ToolTelemetry (`ToolTelemetryRecorder.cs:23-98`) | `errorData.errorCode` or top-level `errorCode` | nothing |
| LoopLatch (`LoopLatchFilter.cs:23-116`) | `errorData.errorCode/message/structuredDetail`, top-level `message`/`error` | own refusal body |
| HaltStamp (`HaltStamp.cs:27-76`) | body | 4 `sessionHalt*` keys at positions 0-3, wraps non-JSON text as `{..., message}` |
| WorkspaceStaleStamp (`WorkspaceStaleStamp.cs:28-82`) | body | 3 `workspaceStale*` keys at positions 0-2, same wrap rule |
| ToolError (`ServiceRegistrationExtensionsBasic.cs:627-678`) | top-level `isError` | protocol `IsError` |
| ErrorPolicy, optional (`ErrorPolicyFilter.cs:92-181`) | `isError`, `errorCode` | trailing text block (`:138`) |
| LargeResultOffload (`LargeResultOffloadFilter.cs:58-250`) | length, `isError`, `listSummary`, `totalRecords`, `successData`, `statusMessage`, `errorData.*` | pointer body |
| WirePathRelativize (`ServiceRegistrationExtensionsBasic.cs:722-771`, `WirePathRewriter.cs`) | whole tree | file paths, `solutionRoot` first key |
| OrientationBreaker (`ServiceRegistrationExtensionsBasic.cs:803-877`) | `ListAll` `totalRecords` | plain-text refusal |

- Outside the body: argument validation appends alias-note text blocks (`ServiceRegistrationExtensionsBasic.cs:1234`),
  ErrorPolicy appends a block, `NearMissRecordFilter.cs:69-70` writes `CallToolResult.Meta`, and the transcript recorder
  logs all text blocks joined (`ToolCallTranscriptRecorder.JoinText`).
- Five places build bodies outside the marshaller, each serializing on its own: `CallToolFailureHandler.cs:79-94`,
  `BreakerFilters.BuildErrorResult` (`BreakerFilters.cs:20-35`, used by LoopLatch and ConfigurationHalt), and plain-text
  refusals at `BreakerFilters.cs:102`, `ServiceRegistrationExtensionsBasic.cs:831` and `:1312`. Exception and refusal
  bodies skip the marshaller, offload and path relativizing today. Three serializer option sets are in play
  (`WireSerializerOptions`, `NullOmittingSdkOptions`, `SharedJsonOptions.Compact`).
- The marshaller family and some domain code embed wire paths in strings: `ResultPager` (`:88`), `SequencePager` (`:37`,
  `:119-148`, `:251-254`), `SequenceMessages`, `ToolResultMarshaller.DetachAsync` (`:413`), `LargeResultHints.FetchCall`
  messages (`ToolResultMarshaller.cs:282, 356, 479`; `WorkspaceReadNavigationService.cs:1800, 1889`), `OutlineGrouper.cs:14`
  (an engine), `ResidualMentionSummarizer` (`:43`, `:87`), `AppliedChangeSummary.cs:202` (`successData.changedFiles` in
  domain text).
- Out-of-process readers parse the shape too: about 5 AgentLoop files (`AgentTranscript.cs:598-600`, `LoopAssist.cs:291-293`,
  `SubAgentEvalResult.cs:182, 218-253`, `ModelAgentRunner.cs:971, 1053, 1064, 1105`), `ToolLoopLatch.cs:205-210`,
  `AdminTools.cs:532`, `SubAgentChildServerLauncher.cs:490`, scripts under `scripts/` (`successData|errorData`: 12 files,
  49 occurrences, 2026-12-06; broader key patterns find up to 18 files), `.claude/hooks/journal-log-call.ps1`, 5 goldens in
  `Tests.Server/Resources/Golden/`.
- Filter order is pinned in four places (`ToolTelemetryFilterOrderTests.cs:45-48, 87-92, 110-113`, `LoopLatchTests.cs:354-357`,
  `NearMissRecordTests.cs:141-142`, `ErrorPolicyFilterTests.cs:384-387`); `Tests.Server` has about 179 key-level assert lines
  in 23 files (regex count, 2026-12-05).

The result envelope design needed several readiness rounds largely because every wire-shape choice (flat or nested, rename
filter, path rewrite, rollout option, transcript position) had to be threaded through these stages. Source: read-only
investigation 2026-12-05 recorded under Q63 of the result envelope proposal, re-checked by readiness round 5.

## Proposal

### Decided (owner, recorded in the result envelope proposal's Decision log)

- **D46:** only the end wire shape matters; intermediate shapes between steps are not a constraint.
- **D47:** this proposal. `SentinelCallToolResult<T>` is the typed response through the whole pipeline; no new response
  type. One outermost SDK filter hosts an internal stage chain over a per-call holder; one swappable writer serializes.
- **D48 as corrected by D58:** the budget measures the neutral serialization of the body (data, hints, paging, error)
  without stamps and trailing blocks, as today's budget counts it except `workspaceVersion`, `launchWarning` and
  `isServerBinaryStale`, which become stamps (tens of characters); the writers' wrapper-key difference is a constant of a
  few characters inside the existing `ToleranceFactor` 1.25 (`LargeResultHelper.cs:20`).
- **D49:** one paired wire reader: C# in `Common` and one PowerShell helper.
- **D50:** merged step order across both proposals (section "Order"). `NestedWriter` (today's shape) stays until step 6.
- **D51:** only green tests per commit matter between steps.
- **D52:** the three plain-text refusals become `Fail(code, message)` envelopes.
- **D55:** the swap is checked by the same eval at the commit before step 6 and at the swap commit.
- **D56:** the data-path prefix comes from `WirePathPrefix.Data(inner)` in `Common`, set once at startup from the selected
  writer (checklist item 4 exception).
- **D57:** every envelope enters the node phase, including exception and refusal bodies.
- **D59:** this proposal states principles and design defaults; each step's plan-design session refines the defaults and
  runs its own readiness gate.
- End shape (from D44, kept): transport fields at the top level, all tool data under one key `data` (payload, or the
  `ResultError` body when no domain object exists), top-level `errorCode` on every error and not repeated inside `data`,
  paths inside responses prefixed `data.`. Wire keys are unique among themselves (one constant set).
- No runtime shape option and no dual-shape server output (D46; former Q58). A second shape later is one writer class plus a
  startup setting at that time.

### Shape of the pipeline

```
model  <- text phase       record-only: ToolCallTranscript (now records what the model sees, toolCall included)
       <- layout           IWireShapeWriter: keys, order, slot; protocol IsError from the envelope; trailing blocks; Meta
       <- node phase       body serialized once (neutral options) to a JsonNode; shape-neutral processors:
                           file-path relativizing, budget and offload decision (D58), paging cut; every envelope (D57)
       <- typed phase      stages on ISentinelResult, in today's order (table below)
       <- tool returns SentinelCallToolResult<T>; the marshal hook parks it in the per-call holder
```

Design defaults (D59; each names the step whose plan refines it):

- **Envelope contract (step 1).** `IFindingsEnvelope` (`SentinelCallToolResult.cs:252-271`) is renamed (working name
  `ISentinelResult`) and becomes the stage contract: `IsError`, `Code`, `Hints`, a `Transport` record, and for the node
  phase and writer only `object? Data` and `ResultError? Error`. One `WithTransport(Func<Transport, Transport>)` member
  keeps the interface small. `Transport` holds: halt (4 fields), stale (3), `solutionRoot`, the `toolCall` echo, the
  one-shot `ReplaceSnippetLimits`, `workspaceVersion`, `isServerBinaryStale`, `launchWarning`, the `largeResult` pointer
  (`LargeResultInfo` exists, `SentinelCallToolResult.cs:526-617`), `TrailingBlocks` (typed list: kind and text; alias
  notes, the error-policy block) and `Meta` (NearMiss). The budget excludes stamps and trailing blocks (D58).
- **The envelope stops owning the top-level layout (step 1).** Its top-level `[JsonPropertyName]`/`[JsonIgnore]`
  attributes move into the writer, which maps typed members to keys explicitly. Payload DTOs keep their attributes.
- **Holder (step 1).** The per-call holder is the existing `ToolCallContext` (`Common/ToolCallContext.cs`, already
  async-local, already the `IDetachedPayloadSource`), gaining a response slot and the `[InlineBudget]` metadata the marshal
  hook reads from the tool's `MethodInfo` (`ToolResultMarshaller.cs:98`). The host filter makes sure it exists before
  `next` (an async-local value set by an inner filter is not visible outside it after `next`,
  `ServiceRegistrationExtensionsBasic.cs:1005-1013`; `AgentIdentityCapture.Enter` replaces it today, `ToolCallContext.Set(new ...)`, and
  sets null on failure, `:99-103`): the host creates the instance first and `Enter` fills its identity fields instead of
  replacing it, so the marshal hook and the host share one instance. The marshal hook (`SentinelToolFactory.cs:138-151`; no request context) stores the envelope and
  returns a placeholder. Body producers store an envelope instead of serializing. A client abort is rethrown as today
  (`CallToolFailureHandler.cs:44-47`). A foreign `CallToolResult` (none known) passes through the writer unchanged.
- **Stage contract (step 1).** `ValueTask<ISentinelResult> InvokeAsync(StageContext context, StageNext next)`, with
  `StageContext` holding the tool name, the request parameters with their mutable arguments (argument validation rewrites
  them; the transcript copies them first), the service provider, the cancellation token and the `ToolCallContext`. One
  ordered list in one place replaces the SDK registration order and its four pin sites; optional stages are inserted by
  configuration as today.
- **Placement of every filter (steps 1-2):**

| Today's filter (order) | Becomes | Notes |
| --- | --- | --- |
| AgentIdentity (0) | first typed stage | strips identity arguments, fills `ToolCallContext` |
| ToolCallEcho (1) | typed stage | sets `Transport.ToolCall` and the one-shot `ReplaceSnippetLimits` |
| ToolCallTranscript (2) | text phase | records the final text; now includes `toolCall` (intended) |
| ToolTelemetry (3) | typed stage | reads `IsError`, typed `Code`; records `CodeSource` once |
| NearMissRecord (optional) | typed stage | writes `Transport.Meta` |
| LoopLatch (4, flag) | typed stage, input and output | refusal is a `Fail` envelope; reads the typed error |
| ArgumentValidation (5) | typed stage, input | refusal `Fail(InvalidArgument)` (D52); alias notes into `TrailingBlocks` |
| HaltStamp (6), WorkspaceStaleStamp (7) | typed stages | set `Transport` halt and stale fields; the writer places them first |
| ToolError (8) | removed | the writer sets protocol `IsError` from the envelope |
| ErrorPolicy (optional) | typed stage | adds a `TrailingBlocks` entry |
| WorkspaceNotLoaded (9) | typed stage at today's position | maps an exception thrown by the tool or an inner stage (Drift, the breakers, ConfigurationHalt) to a `Fail` envelope |
| Drift (10) | typed stage | side effect after `next`, unchanged |
| LargeResultOffload (11) | node phase | budget per D58; every envelope (D57) |
| WirePathRelativize (12) | node phase | file paths in the body; `Transport.SolutionRoot` |
| OrientationBreaker (13) | typed stage | reads the count from the payload (shared count DTO after step 4); refusal `Fail` (D52) |
| UnrecoverableBreaker (14), ConfigurationHalt (15) | typed stages, input | refusal `Fail` (D52) |

- **Node phase (step 4).** The body is serialized once with one neutral option set into the internal form: today's
  `successData`/`errorData` roots, named through the key constants, independent of the wire shape. Processors work on
  that node; paging (`ResultPager.cs:49`, `SequencePager.cs:37`) and detach keep their logic and root keys. The stored file
  of an offloaded result holds the internal form without stamps, so its layout never changes with the writer:
  `SubAgentEvalResult.ResolveOffloadedResult` (`:218-230`) and stored files of any age (7-day retention,
  `LargeResultHelper.cs:163`) read as today. Only the paths a caller sees carry the wire prefix: sentences take it from
  `WirePathPrefix` (D56), and `GetLargeResult` maps a wire-prefixed path (`data.x` or `successData.x`) to the internal root.
- **Writers (steps 1 and 6).** `IWireShapeWriter` and its implementations live in `Rendering` (presentation; they depend
  only on `Common` types). `NestedWriter` reproduces today's bytes, including key order and stamp positions;
  `SingleSlotWriter` is added in step 6. Key names come from the wire-key constants in `Common` (result envelope D31),
  shared with the reader. At startup the server sets `WirePathPrefix` (D56, `Common`) from the selected writer.
- **Paths (step 4).** Structured paths are stored relative to the data (`PagingHints.RecordsPaths` already accepts a bare
  name, `PagingHints.cs:21-24`). Every sentence that embeds a data path calls `WirePathPrefix` for the body kind
  (`Data(inner)` for a payload, `Error(inner)` for an error-only body, as today's pager pages both roots) (D56): the
  pager sentences (`ResultPager`, `SequencePager`, `SequenceMessages`), `LargeResultHints.FetchCall`, `LargeResultInfo`
  messages, `AppliedChangeSummary.NotEchoedHint`, `ResidualMentionSummarizer`. `OutlineGrouper.cs:14` stops owning a wire
  prefix and takes it from the same provider.
- **Reader (D49, step 6).** `WireReader` in `Common` returns typed `WireFacts` (`isError`, `errorCode`, `message`, data
  node, transport fields) for: the nested envelope, the single-slot envelope, legacy wrapped bodies (halt- or
  echo-wrapped `{..., message}`), harness-built `{"isError":true,"error":...}` (`ModelAgentRunner.cs:1053, 1064`), and raw
  text (message only). AgentLoop, harness readers, `ToolLoopLatch`, `AdminTools` and `SubAgentChildServerLauncher` use it
  for live responses and logs; stored files keep the internal form (node phase) and need no reader. One PowerShell helper does the same for the scripts and the hook. The reader is written once, at step 6.
- **Placement summary:** `Transport`, `WireFacts`, `WireReader`, `WirePathPrefix`, `CodeSource` and the key constants in
  `Common` (result envelope D26, D31, D56: they attach to the envelope family, and AgentLoop sees only `Common`);
  `StageContext`, `StageNext`, the stages and the stage list in `Server.Advanced`, where the filters live; the writers in
  `Rendering`.
- **Rules for sites (D54).** Every stage that reads a body key reads the typed member instead; every place that builds a
  body builds an envelope; every string that embeds a data path uses `WirePathPrefix`; every out-of-process reader goes
  through the paired reader. Each step's plan inventories the sites.

### Order (D50) and this proposal's share

| Step | This proposal's share | Wire diff |
| --- | --- | --- |
| 1 | Envelope contract (`ISentinelResult`, `Transport`), holder on `ToolCallContext`, host filter with the stage list, `NestedWriter`, all body producers store envelopes | none from the pipeline share (byte-equality gate); the D52 refusal bodies are the ownership share |
| 2 | Filters become typed stages per the table; ToolError removed; telemetry, latch, error policy read typed facts | none on the wire; the transcript now records `toolCall` |
| 3 | (status rules, result envelope proposal only) | see that proposal |
| 4 | Node phase: marshaller, pagers, offload and `GetLargeResult` on neutral paths, budget per D58, relativizing as a node processor, D56 prefix provider, D57 every envelope | exception and refusal bodies relativized and offload-measured (D57); stored-file layout unchanged |
| 5 | (Phase 4.2b) | Build, RunTest |
| 6 | `SingleSlotWriter` and the switch; `WireReader` and the PowerShell helper; readers in AgentLoop, scripts, hook; goldens and key-level tests rewritten once; eval per D55 | the swap |

Each step keeps the build green and the test baseline at 0 failures (D51). The byte-equality gate covers only the
pipeline refactor share of steps 1, 2 and 4; test expectations change only where a wire-diff cell (here or in the result
envelope proposal's step table) lists a change.

### Tests

| Test | Step | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| existing goldens and key-level tests (`Tests.Server`, 23 files) | 1, 2, 4 | the refactor share is byte-neutral | as today | unchanged expectations except listed wire diffs | all pass |
| new `WriterEquivalenceTests` (Tests.Server) | 1 | `NestedWriter` equals today's output | envelopes covering every producer (marshaller, failure handler, `BuildErrorResult`, offload pointer) and every `Transport` field | byte equality with goldens recorded from the pre-change code at the start of step 1 | equal for all cases |
| new `StageOrderTests` (Tests.Server) | 1 | one list owns order | in-process stage list | names and positions from the list's constants; optional stages inserted where configured | replaces the four order pins |
| new `ResponseHolderFlowTests` (Tests.Server) | 1 | the typed envelope reaches the writer | in-process host with fake stages | success, `Fail`, thrown exception, each D52 refusal, client abort (rethrown, nothing written), holder absent before the host (lazy creation) | each case writes exactly one body from the envelope |
| new `TransportFieldsTests` (Tests.Server) | 2 | stamps as typed fields | in-process | halt, stale, `toolCall`, `ReplaceSnippetLimits`, `solutionRoot`, trailing blocks and `Meta` emitted by `NestedWriter` at today's positions | equal to the step-1 goldens |
| new `NodePhaseEntryTests` (Tests.Server) | 4 | D57 | in-process | an exception envelope with an absolute path is relativized; an oversized error body is offloaded | both hold |
| new `NeutralBudgetTests` (Tests.Server) | 4 | D58 | in-process envelopes near the threshold, plus a test-only writer with different wrapper keys | same offload decision for both writers; stamps and trailing blocks not counted | identical decisions |
| new `NeutralPathTests` (Tests.Server, Tests.Tools.Basic; `[NonParallelizable]` with teardown restore, because `WirePathPrefix` is static startup state) | 4 | D56 | in-process, `WirePathPrefix` set to two values | `largeResult.omitted[].path`, fetch and pager sentences, `NotEchoedHint` use the provider; `GetLargeResult` maps both prefixes to the internal root; the stored file keeps the internal form | consistent for both values |
| new `WireReaderTests` (Tests.Basic) and a Pester test for the PowerShell helper | 6 | D49 | JSON samples of every recognised shape | typed facts equal for equivalent responses; legacy shapes give `isError` and `message` | equal |
| new `SingleSlotWriterTests` (Tests.Server) | 6 | end shape | in-process | `data` holds payload or error; top-level `errorCode` on every error and not inside `data`; no `successData`/`errorData` | all hold |
| eval (D55) | 6 | the swap on models | pinned commits before and at step 6 | outcome classes per `reference_model_eval_procedure.md` | thresholds set in the step-6 plan |

The Pester test is out-of-process work by nature (the helper runs only in PowerShell); scripts already have Pester tests
(`Get-SlipCounts`, `eval-review/EvalRunReader`), so it adds no new fixture kind. Performance check (checklist item 5, hot
path): median per-call pipeline overhead before step 1 and after step 2 on one fixed workload; today several filters
re-parse the body per call (count unmeasured), the new pipeline serializes once. Measurement and threshold are set in the
step-1 plan.

## Alternatives considered, not pursued

- **Outermost JSON rename filter** (result envelope D13/D44 mechanism): one filter renames `successData`/`errorData` to
  `data`. Rejected at the time because "every other stage stays key-aware"; corrected 2026-12-06: if inner filters always
  see one fixed internal form, the next shape change touches only that filter. Considered again as option B of result
  envelope Q72 and not chosen (D60); a candidate again if step 8 changes the wire shape.
- **Runtime shape option with dual-shape readers** (result envelope D22, Q58): lost to D46; nothing uses intermediate shapes.
- **`StructuredContent` or `Meta` as the internal carrier:** both are JSON DOMs serialized to the client unless cleared,
  `Meta` is used by `NearMissRecordFilter.cs:69-70`, `structuredContent` was trialled and dropped
  (`proposals/closed/proposal_structuredcontent_rollout.md`), and refusals and exceptions have no carrier. At most a debug
  mirror.
- **A new `ToolResponse` type or a new holder class:** the envelope already carries data, error, outcome, hints, facts,
  paging and transport fields, and `ToolCallContext` already is the per-call async-local holder (checklist item 3).
- **Sentence building moved up to Rendering** (Q68 B): M-L for no behaviour gain; lost to D56.
- **Writer-aware budgeting** (Q65 B) and **a `Data`-only budget** (Q70 B): lost to D48/D58.
- **Per-shape out-of-process readers** (Q66 B): each swap would edit the readers again; lost to D49.
- **SDK `CallToolWithAlternateFilters`:** experimental (MCPEXP002).

## Open questions

1. Tasks extension path: the SDK runs call-tool filters in a background `Task.Run` with a new `RequestContext` over the same
   request (`McpTasksBuilderExtensions.cs:158-196`, SDK 2.4.1). Holder flow there is inferred, not run: a probe in the
   step-1 plan, then a `ResponseHolderFlowTests` case.

Closed by readiness round 5 from source: telemetry reads no size fields, so no stage needs the final text except the
transcript; the echo filter re-serializes every JSON-object body with `SharedJsonOptions.Compact` (relaxed encoder), so the
apostrophe-escaping difference shows only for bodies the echo skips, and the step-1 goldens record today's bytes per
producer.

## Cost / risk

- About 30 production files in 8 projects (Server.Advanced about 11, Common about 10, Services.Basic 2, Rendering 1-2,
  Engines.Basic 1, AgentLoop 4-5, Tools.Basic 1, Tools.Advanced 1; estimate from the investigation), about 23 test
  fixtures in `Tests.Server`, harness readers, the scripts, 1 hook, 5 goldens. Steps 1 and 4 are L, step 2 M, the step-6
  share M. Step 1 is split into slices in its plan.
- Riskiest part: step 4. Budget, paging, stored files and `GetLargeResult` work on serialized nested JSON inside the tool
  invocation today, and the stamps are deliberately added after the budget and never counted
  (`reference_tool_response_pipeline.md`, Budget section). D58 keeps that: stamps and trailing blocks are added at layout,
  outside the measured body.
- Test seams change signature: the static `InvokeAsync(..., next)` seams of `LoopLatchFilter`, `ToolTelemetryRecorder`,
  `ErrorPolicyFilter`, `LargeResultOffloadFilter`, `ToolCallTranscriptRecorder`, `NearMissRecordFilter`,
  `CallToolFailureHandler`.
- Makes easier: any later shape change (flat, renamed keys, key order) is one writer plus goldens; stamp and hint changes
  stop touching JSON.

## Related

- `proposals/proposal_result_envelope_ownership_and_flat_wire.md` (D44-D59; ownership rules; builds on this proposal).
- `proposals/proposal_marshaller_owns_echo_and_stamps.md`: its remaining part (one finalizer for HaltStamp,
  WorkspaceStaleStamp and ToolError) is superseded by steps 1-2 here.
- `plans/plan_shared_tool_execution_pipeline.md` (parked): its Step 2 factories and Step 15 (catch-all innermost, here D57)
  overlap steps 1, 2 and 4; about 10-15% overlap otherwise.
- `plans/closed/plan_render_hints_at_top_layer.md` (Phase 4.1r fact channel), `plans/closed/plan_git_hints_onto_fact_channel.md` (Phase 4.1c).
- `references/reference_tool_response_pipeline.md`, `references/reference_architecture_map.md`.
- `plans/plan_roadmap_layering_and_project_splits.md` Phase 4.1e and 4.2b.
- INBOX 2026-12-05 01:56: loop latch and orientation breaker redesign (they become stages here).
