# Plan: envelope cleanups, error facts into hints, and the response slot (Phase 4.1e step 8, plan 1 of 3)

**Status:** IMPLEMENTED 2026-12-13. a353425c..bacbc804 plus the closing commit; plan 1 of 3 for Phase 4.1e step 8.

**Part of:** [proposal_result_envelope_ownership_and_flat_wire.md](../../proposals/proposal_result_envelope_ownership_and_flat_wire.md),
Phase 4.1e step 8.

## Problem

Steps 0-7 are implemented. Step 8 decides three parked pieces (D60):

1. Stamp filters that parse the response JSON and insert keys.
2. The typed response pipeline ([proposal](../../proposals/closed/proposal_typed_response_pipeline_wire_writer.md), D47).
3. The single `data` slot (D44).

Background: [finding_result_pipeline_accreted_wire_concerns.md](../../findings/closed/finding_result_pipeline_accreted_wire_concerns.md).

"It worked" means an APPROVED plan for the pieces worth building, or a recorded decision to drop them with both
proposals and the TODO line closed.

Non-goals: further `isError`, error code or paging changes; loop latch redesign.

## Decision log

- 2026-12-13, scope (owner): check all three pieces against current source, then decide each one.
- 2026-12-13, intent of the single `data` slot (owner): simplification, so only one slot has to be handled, partly
  because one slot can carry different success and error shapes. Its effort and tradeoffs must be weighed.

- 2026-12-13, goal for Q2 (owner, from earlier discussions not recorded in either proposal): response filters are
  redesigned as pluggable, typed filters in their own module, so the wire response can be changed by changing filters
  while tool, service and engine C# stays the same. Q2 is judged against this goal. (The only earlier record found is D8
  and the TODO.md latch item: a self-contained module for the latch and orientation breaker.)

- 2026-12-13, Q6 (owner): the module must support adding, removing and restructuring keys, and different response
  shapes per model.
- 2026-12-13, Q2: build, redesigned around the module (read from the Q6 answer to the recommendation).
- 2026-12-13, follow-on: Q3 (stamp filters) is absorbed by Q2. Q1 (single `data` slot) is no longer decided here; it
  becomes one possible layout that can be tried later.
- 2026-12-13, S8-D7 (Q7 A, owner): typed stages, then JSON-tree stages, then the writer. Typed stages (echo,
  telemetry, latch, halt and stale stamps, refusals, breakers) read typed facts only; JSON-tree stages (relativize,
  offload, then shape transforms that add, drop, rename or move keys, payload keys included) run on one parse; the
  writer owns the top-level layout. A shape = an ordered transform list plus a writer. Why: only transforms and the
  writer know key names; it is the reviewed pipeline proposal design. Rejected: typed-only (cannot touch payload keys
  without DTO C#), JSON-only (latch and telemetry stay key-coupled).
- 2026-12-13, S8-D8 (Q8 A, owner): the shape is selected per server process by a startup setting (`--wire-shape`,
  `ROSLYNSENTINEL_WIRE_SHAPE`, same pattern as `--schema-profile`), read through one per-call resolver on
  `ToolCallContext` so a per-`_agentType` override can be added later in one place. Claude Code subagents get the
  parent's shape until then.
- 2026-12-13, S8-D4 (Q4 A, owner): build D35 as an early standalone step: error facts render into `hints`, `message`
  keeps only the error text. Wire change for errors with facts. Evidence: `RenderingResultMarshaller.cs:48-51` (condition
  `:48`, append `:50`) appends them to `message`. Correction (readiness round 1): the error branch does record
  `ToolGuidanceCollector` today, indirectly (`AppendSentences` -> `CallBuilder.Format` -> `ToolCallHint.Next` ->
  `ToolGuidanceCollector.Record`, `ToolCallHint.cs:82`); once `AppendSentences` is gone the explicit record keeps the
  count unchanged.
- 2026-12-13, S8-D5 (Q5 A, owner): the cleanups are the plan's first, wire-neutral steps: collapse
  `SentinelCallToolResult<TSuccess,TError>` into one generic (21 lines in 7 files by the Step 1 pattern; the proposal's
  "52 lines, 11 files" counted `TError` uses), delete `MigrationEnvelope<T>` (test use only), fix the stale doc comments
  that name either, route duplicate wire-key literals through the key constants.
- 2026-12-13, S8-D9 (Q9 A, owner): this plan carries the cleanups (S8-D5), D35 (S8-D4) and module step 1 only
  (pipeline proposal step 1: stage contract, `Transport`, holder on `ToolCallContext`, host filter with one stage list,
  today's-bytes writer under a byte-equality gate). Two follow-up plans, each with its own plan-design and readiness
  gate (D59): filters as typed stages (proposal step 2); JSON-tree phase, shape transforms and `--wire-shape`
  (proposal step 4, S8-D7, S8-D8).
- 2026-12-13, S8-D10 (Q10 A, owner): shapes are C# classes, one per shape, listing transforms and the writer. No
  declarative shape files.
- 2026-12-13, S8-D11 (Q11 A, owner): the module lives in a `Response/` folder and namespace in `Server.Advanced`; no new
  project.
- 2026-12-13, S8-D13 (Q13 A, owner): D35 covers both error paths: `RenderingResultMarshaller` (returned errors) and
  `CallToolFailureHandler.RenderFacts` (thrown errors) put facts into `hints` and record `ToolGuidanceCollector`.
- 2026-12-13, S8-D14 (Q14 A, owner, "for now; fix the layering later"): `WireKeys` in `RoslynSentinel.Common.Envelope`.
  The owner's alternative (duplicate `IntentSelection` into AgentLoop and put the keys in the server layer) rests on
  AgentLoop using only `Common.Utilities.IntentSelection`; checked 2026-12-13: AgentLoop imports 7 `Common`
  sub-namespaces (ErrorPolicy, CallGuards, Llm, Configuration, Paths, AgentLoop, ContentHash) and reads wire keys itself
  (`ModelAgentRunner`, `SubAgentEvalResult`, `LoopAssist`), so A applies. AgentLoop layering logged in INBOX.
- 2026-12-13, S8-D15 (Q15 A, owner): step 1 keeps serialization where it is today: the marshaller,
  `CallToolFailureHandler` and `BreakerFilters.BuildErrorResult` serialize through one entry point and park the typed
  envelope on a response slot of `ToolCallContext`. No placeholder, no host filter, no stage list in this plan
  (`BuildCallToolFilterRegistrations` already is one named list). The writer moves outward in plan 2.
- 2026-12-13, S8-D16 (Q16 A, owner; reopens S8-D7 and S8-D10): no writer class. The envelope keeps its
  `[JsonPropertyName]` attributes and is serialized once; a shape is an ordered list of JSON-tree transforms (today's
  shape = empty list). S8-D7 now reads "typed stages, then JSON-tree stages, then serialize"; S8-D10 now reads "a shape
  class lists transforms". Dropped from the pipeline proposal: `IWireShapeWriter`, `NestedWriter`, the writer's
  explicit key mapping.
- 2026-12-13, S8-D17 (Q17 A, owner): moving the envelope family into namespace `RoslynSentinel.Common.Envelope` is its
  own plan after this one (TODO.md line). This plan only creates the namespace with `WireKeys` and `EnvelopeWire`.
- 2026-12-13, S8-D18 (Q18, owner): AgentLoop placement goes to the roadmap, Phase 6 (direction recorded there); not
  step 8.
- 2026-12-13, S8-D19 (Q19, owner): the client wire reader (pipeline proposal D49) is built in plan 3, with the first
  non-default shape.
- 2026-12-13, tool probe (collapse route): `ReplaceSnippet(action: validate)` with one 16-edit `batchEdits` call over
  `SentinelCallToolResult.cs`, `ToolResultMarshaller.cs`, `EnvelopeKeyRegistryTests.cs`,
  `McpServerStatusToolListingTests.cs`, `ToolReturnShapeRatchetTests.cs` (Appendix A) returned
  `validationReport.diagnostics: []`. Nothing written.
- 2026-12-13, tool probe (literal sweep route): no semantic tool turns a string literal into a constant reference
  (`SemanticFindReplace` has no such operation). `ReplaceSnippet(action: validate)` replacing
  `TryGetProperty("errorData", ...)` with `TryGetProperty(LargeResultHelper.ErrorDataKey, ...)` in
  `Common/CallGuards/ToolLoopLatch.cs` returned no diagnostics. Route: `ReplaceSnippet` batches per file.
- 2026-12-13, tool probe (member removal route): `Member(operation: remove, dryRun: true)` on record
  `MigrationEnvelope` refused `TargetIneligible` ("has 3 usages ... MigrationScanResultTests.cs:133, 141, 143") and on
  `FactRenderDispatcher.AppendSentences` refused `InvalidArgument` (5 callers, tests included). Route: rewrite or remove
  every caller, tests included, first; then `Member(remove)`. Steps 2 and 13 are ordered that way.
- 2026-12-13, Q12 (owner OK): one `explore-tier2` (sonnet) re-grounds the pipeline proposal anchors, step 1 in full,
  steps 2 and 4 at one line each.
- 2026-12-13, readiness round 1 (explore-tier2 sonnet, not ready, 2 blockers and 12 should-fix): all fixed in this
  revision: `WireKeys` test excludes `LargeResult` and states how the `ResultError` key set is computed; concrete
  `ToolInvalidArgumentException`; step order (D35 thrown after returned, sweep after collapse, text-neutral slot steps
  before D35); a new step registers the `RenderFactProbe` tool in the golden rig, because no wire golden carried a
  rendered fact (`A.Thrown.RenderFactProbe` recorded an unknown-tool error); `suite: full` for the OutOfProcess
  `GitHintRenderSeamTests`; usings, raw strings, escaped literals and `LargeResultHelper` self-uses in the sweep; one
  shared guidance-record helper; Step 1 batch written out (Appendix A); D35 thrown step within 3 files.
- 2026-12-13, readiness round 2 (same reviewer): round-1 items fixed; new should-fix N1 (the golden rig binds only
  static tool methods; `RenderFactProbe` was an instance method) and nits N2-N5, all fixed. Round 3: N1 verified against
  SDK 2.4.1 `WithTools<T>` (tag `v2.4.1`, static branch present) and the rig; verdict ready.
- 2026-12-13, Readiness (plan-design): independent review clean at 6bec2d8b.

## Current design

Build a response module: ordered, pluggable filters and one writer; tool, service and engine C# unchanged. The pipeline
proposal is the starting point.

End state over three plans: typed stages -> JSON-tree stages (relativize, offload, shape transforms) -> serialize
(S8-D7 as amended by S8-D16). A shape is a C# class listing transforms (S8-D10); today's shape is the empty list.
Selection per server process via `--wire-shape`, read through a per-call resolver on `ToolCallContext` (S8-D8). Module
code in `Server.Advanced/Response/` (S8-D11).

This plan (S8-D9):
- Built: `WireKeys` in `RoslynSentinel.Common.Envelope` with the literals routed through it (S8-D14, S8-D5); collapse
  `<TSuccess,TError>`, delete `MigrationEnvelope<T>`, stale doc comments (S8-D5); one serialize entry point for the
  three producers and a response slot on `ToolCallContext` holding the envelope (S8-D15); D35 on both error paths
  (S8-D4, S8-D13). Wire-neutral except D35.
- Left out: stage list, host filter, typed stages (plan 2); JSON-tree phase, transforms, `--wire-shape` (plan 3);
  per-`_agentType` selection; single `data` slot as a shipped shape.
- Exceptions: none (new `Common` code sits in the `Common.Envelope` sub-namespace).
- Still open: none.

Facts that constrain per-model shapes (read 2026-12-13):

- A call carries `_agentId`, `_agentType` and `_sessionId` (`AgentIdentityCapture.cs`), and no model name.
- D56 sets the data-path prefix (`WirePathPrefix`) once at startup; per-caller shapes would need it per call.
- AgentLoop, scripts and the journal hook read keys from the wire.
- Per-model surfaces today are per server process: `SchemaOptions.ProfileSetting` (`--schema-profile`,
  `ROSLYNSENTINEL_SCHEMA_PROFILE`, `SettingScope.Server`); every `StartupSetting` is process-wide. The server never
  reads MCP `clientInfo`. Eval runs and `SubAgentEval` start their own server; Claude Code subagents (other models)
  share the parent's stdio server and differ only by `_agentType`.
- `WirePathPrefix` (D56) is not built yet, so making it per call costs nothing extra today.

## Grounding (2026-12-13, source read, nothing built or run)

- `SentinelCallToolResult.cs`: `IsError` is derived (error data, else an `IOperationResult` payload, else the flag);
  `Ok`/`Fail` exist; a red build is a DTO in `successData` with `isError:true` and a top-level `errorCode`. Errors with
  no DTO are in `errorData`. D44 keeps two C# members and merges only the wire key.
- `Tools.Core/ToolCall.cs` `RunAsync` picks the slot: a returned value gives `Ok`, an exception gives `Fail`. It passes
  a `ResultErrorException`'s `ResultError` through unchanged.
- Hand-set slot lines in production: `SuccessData =` 92, `ErrorData =` 76; of those 78 and 45 are in
  `CodeTransformTools.cs` (Experimental; conversion parked in TODO.md).
- Cost of one key: about 3,800 typed `.SuccessData`/`.ErrorData` test lines (C# change only), 479 test lines naming the
  keys, 43 wire goldens plus 5 JSON goldens, 13 `.ps1` files. Three readers tell a red build from an error-only body by
  which key is present: `LargeResultHelper.cs:92`, `SubAgentEvalResult.TryReadSuccessData`,
  `scripts/Find-OffloadedResults.ps1:70`.
- Filters: 17 plus 2 optional. No reproducible defect found that needs a typed pipeline. LoopLatch and
  ArgumentValidation refusals sit outside `HaltStamp` and `WorkspaceStaleStamp`, so they carry neither stamp (read
  from registration order, not run). `HaltStamp` and `WorkspaceStaleStamp` are near copies and parse only when active.
- D35 is not built: `RenderingResultMarshaller.cs:48-51` still appends error facts to `message`.
- Definition used here: "stamp filters" are the filters that add keys to a finished body (`HaltStamp`,
  `WorkspaceStaleStamp`, `TransportStamp`, `ToolCallEcho`, `WirePathRelativize`).
- Peer check: the finished unwrap tool does not change the wire.

Re-grounding (Q12, explore-tier2 sonnet, 2026-12-13; proposal anchors from 2026-12-06):

- Filters: 17 fixed plus 2 optional, `BuildCallToolFilterRegistrations` at `ServiceRegistrationExtensionsBasic.cs:316-358`
  (names `:410`). New since the proposal: `TransportStamp` (pos 4, splices `workspaceVersion`, `isServerBinaryStale`,
  `launchWarning` onto the text, `TransportStamp.cs:16-22`). The three plain-text refusals are already coded envelopes
  through `BreakerFilters.BuildErrorResult` (2cca79da), so D52 is done.
- Body producers outside the marshaller: `CallToolFailureHandler.ToFailureResult` (`:66-101`) and
  `BreakerFilters.BuildErrorResult` (`:25-33`, callers LoopLatch, ConfigurationHalt, UnrecoverableBreaker,
  OrientationBreaker, ArgumentValidation); plus the offload pointer (`LargeResultOffloadFilter.cs:265`) and the
  echo/halt/stale wrap-and-reparse.
- `IFindingsEnvelope` is now `IErrorItemsEnvelope` (`SentinelCallToolResult.cs:299-331`, 9 members, no Hints/Data/
  Error/Transport). `ToolCallContext` moved to `Common/CallContext/ToolCallContext.cs` (286 lines), no response slot;
  constructor `ToolCallContext(agentId, agentType, toolName, reason, startSeq)` (`:35`). `AgentIdentityCapture.Enter`
  replaces the context at `:97` (1 production call `SRE:1041`). Marshal hook: `SentinelToolFactory.cs:143-150` /
  `MarshalResultAsync :191-200` (root provider, no request context).
- Line counts: none over 1500 (`ServiceRegistrationExtensionsBasic.cs` 1357, `SentinelCallToolResult.cs` 719,
  `ToolResultMarshaller.cs` 612). No IN PROGRESS plan splits them. No `Response/` folder and no name collisions.
- Cleanups: no tool returns the two-argument envelope. `MigrationEnvelope<T>`: only `Tests.Asyncify/
  MigrationScanResultTests.cs`. No wire-key constants class exists (D31 not built): 4 keys in
  `LargeResultHelper.cs:32-41` (also used inside that file at `:99, 104, 122`, crefs `:89, 112`), per-stamp constants,
  private duplicates in `ResultPager`, `SequencePager`, `SequenceMessages`, `WirePathRewriter`; about 40 production
  literals (top: `ToolResultMarshaller`, `ModelAgentRunner`, `SequenceMessages`, `SubAgentEvalResult`,
  `ResponseErrorCode`). `Common.csproj` global usings: `RoslynSentinel.Common`, `.Utilities` only.
- D35: the thrown path appends too (`CallToolFailureHandler.RenderFacts :126-149`, append at `:142`). Pinning tests
  (Tests.Server): `GitHintRenderSeamTests.MissingTagDelete_FailureMessageCarriesNextCall` (`[Category("OutOfProcess")]`),
  6 `ThreadSafetyEngineMissTests` methods (one exact pin), `RenderSeamTests.ThrownException_SentenceAppendedOnce`,
  `OffMode_NoSentence_ThrownPath`, `RenderedTool_ReachesGuidanceCollector_ThrownPath`. No wire golden carries a rendered
  fact (readiness round 1: 0 "Next:" matches in 43 wire and 5 JSON goldens); `A.Thrown.RenderFactProbe` calls a tool
  the rig does not register (`WireGoldenRig.cs:85-138` registers `GoldenThrow`, `GoldenHint`; the tool class is
  `RenderSeamTests.RenderFactProbeTool`, `RenderSeamTests.cs:273`).
- Byte-equality harness exists: `Tests.Server/WireGoldens/WireGoldenRig.cs` (in-process host over the real filter chain)
  with 43 wire goldens (`Resources/Golden/wire/`, including Thrown, ArgValidation, Orient, Config, Halt, Stale, Echo,
  Big) plus 5 JSON goldens; regenerate with env `ROSLYNSENTINEL_UPDATE_WIRE_GOLDENS=1` (`WireGoldenTests.cs:23`).
- Order pins: `ToolTelemetryFilterOrderTests` (17 Off, 18 pointer mode), `LoopLatchTests:355`,
  `NearMissRecordTests:136,141`, `ErrorPolicyFilterTests:386,389`.
- SDK 2.4.1 unchanged. The tasks extension is enabled (`ServerStdio.cs:121-123`, `ServerHttp.cs:83-85`, selector
  `Tools.Advanced/TaskEnabledToolsHelper.cs:25`); holder flow there is unprobed.
- `Common.csproj:28` grants `InternalsVisibleTo` to Tests.Server (so `ToolResultMarshaller.Passthrough` is testable).
  No `TreatWarningsAsErrors`/`WarningsAsErrors` in `Directory.Build.props` or the csproj files (CS0618 only warns).

## Design review (checklist items 1-7, 2026-12-13)

1. Named types: pass; no tuples; the slot is typed `IErrorItemsEnvelope?`.
2. One definition: pass after Steps 3-7 (`WireKeys`; `EnvelopeKeyRegistryTests` checks it) and Step 12 (one
   guidance-record helper for both error paths and the success path).
3. Reuse: pass. `ToolCallContext` is the holder, `WireGoldenRig` and its wire goldens are the byte-equality gate (no new
   `WriterEquivalenceTests`), `BuildCallToolFilterRegistrations` stays the one ordered list, `RenderFactProbeTool` is
   reused for the D35 golden.
4. Layering and size: pass. New code in `Common` sits in sub-namespace `RoslynSentinel.Common.Envelope`; `Common` is
   the lowest layer that needs it (the `Common` marshaller, AgentLoop). No touched file over 1500 lines.
5. Blast radius: pass. Parking is one reference write per call (no hot-path check needed); plan 2 reads the slot in one
   place; D35 changes one branch per error path.
6. Structured information: pass; D35 moves next-call text from `message` into `hints`.
7. Simplicity: the simplest version is cleanups, D35, and a slot that only holds the envelope. Dropped from the
   pipeline proposal's step 1: `Enter` filling instead of replacing the context (`AgentIdentity` is the outermost
   filter, so the context exists when the marshaller runs; needed only once a host filter exists, plan 2), the writer
   (S8-D16), the placeholder and the stage list (S8-D15).

## Execution rules

Run mode: Batched - 15 steps over four lanes; the D35 group must land as one commit.

- `Build` 0 errors before every commit. Test baseline 0 failures. One `Build`/`RunTest` at a time; lanes edit, the
  dispatcher builds and runs tests. Tests per step are named in its Done when and run with `RunTest(scope: project,
  scopeName: <project>, filter: "FullyQualifiedName~A|FullyQualifiedName~B")`; never an unfiltered solution-wide run.
- Commits: one per step, except Steps 12-14 (D35 code and its tests) land as one commit, so no commit has red tests.
- Wire goldens change only in Step 11 (fixture fix) and Step 14 (D35): `RunTest(scope: project, scopeName:
  "RoslynSentinel.Tests.Server", environment: {"ROSLYNSENTINEL_UPDATE_WIRE_GOLDENS": "1"}, filter:
  "FullyQualifiedName~WireGoldenTests")`, review the diff, then rerun without the variable. Every other step leaves
  them byte-equal.
- New `Common.Envelope` references: every file that gains `WireKeys` or `EnvelopeWire` also gains
  `using RoslynSentinel.Common.Envelope;` (in the same `ReplaceSnippet` batch, or `UsingDirective`); the
  `Common.csproj` global usings do not cover the sub-namespace.
- Overlap: no IN PROGRESS plan touches these files (readiness round 1, 2026-12-13). `docs/current/TODO.md` and
  `INBOX.md` had uncommitted edits from before this session; stage only this plan's lines (`Git(hunks)`).
- No tool description, parameter or schema changes: schema budget delta 0.
- Tier limits from `.claude/implementer-tiers.json` (depth tier 1: 3 files, 10 edits; sweep tier 3: 25 files, 100
  call sites, 3 projects).

| Step | Files | Edits / sites | Projects | Limit | Lane |
| --- | --- | --- | --- | --- | --- |
| 1 Collapse generic | 6 | 1 batch (16 edits, Appendix A) + 3 doc edits | Common, Tests.Server, Tests.Tools.Basic | over depth tier (atomic batch) | implementer-senior |
| 2 Delete `MigrationEnvelope<T>` | 2 | about 5 | Common, Tests.Asyncify | depth | implementer |
| 3 `WireKeys` | 2 (1 new) | 5 | Common | depth | implementer |
| 4 Literal sweep, Common + Server.Advanced | about 16 | about 40 | 2 | sweep tier 3 | implementer-sweep |
| 5 Literal sweep, Services + Tools.Basic | about 5 | about 8 | 3 | sweep | implementer-sweep |
| 6 Literal sweep, AgentLoop | 3 | about 9 | 1 | sweep | implementer-sweep |
| 7 Remove aliases, key test | 3 | about 6 | Common, Tests.Server | depth | implementer |
| 8 Slot and `EnvelopeWire` | 3 (1 new) | about 5 | Common | depth | implementer |
| 9 Producers through `EnvelopeWire` | 2 | 4 | Server.Advanced | depth | implementer |
| 10 Slot tests | 1 new | 5 tests | Tests.Server | test lane | test-writer |
| 11 Golden rig registers `RenderFactProbeTool` | 2 + 1 golden | 2 | Tests.Server | test lane | test-writer |
| 12 D35 returned path and shared record helper | 3 | about 6 | Rendering, Common | depth | implementer |
| 13 D35 thrown path | 3 | about 7 | Server.Advanced, Rendering, Tests.Server | depth | implementer |
| 14 D35 tests and goldens | 3 test files + goldens | about 12 | Tests.Server | test lane | test-writer |
| 15 Docs | 4 docs | - | - | - | dispatcher |

Order: Steps 1 and 2 pair (disjoint files; the dispatcher builds once). Step 3, then Step 4 (after Step 1: shared
`ToolResultMarshaller.cs`); Steps 5 and 6 pair after Step 3; Step 7 after 4-6. Step 8 after Steps 1, 3 and 4
(`ToolResultMarshaller.cs`); Step 9 after 8; Step 10 after 9. Step 11 has no dependency and may run any time before
Step 14. Step 12 after Step 1 (`SentinelCallToolResult.cs`); Step 13 after Steps 9 and 12
(`CallToolFailureHandler.cs`, `FactRenderDispatcher.cs`); Step 14 after 11-13. Text-neutral Steps 1-11 come before
the behaviour-changing Steps 12-14.

## Steps

### Step 1 - Collapse `SentinelCallToolResult<TSuccess, TError>` into one generic (S8-D5)
- Done: a353425c, fix 97a1c06c (envelope `ErrorData` added to the ResultError member sweep allowlist).
- Files: `RoslynSentinel.Common/SentinelCallToolResult.cs`, `RoslynSentinel.Common/ToolResultMarshaller.cs`,
  `RoslynSentinel.Common/PagingHints.cs`, `RoslynSentinel.Tests.Server/EnvelopeKeyRegistryTests.cs`,
  `RoslynSentinel.Tests.Server/ToolReturnShapeRatchetTests.cs`,
  `RoslynSentinel.Tests.Tools.Basic/McpServerStatusToolListingTests.cs`
- Depends on: none. Pairs with: Step 2.
- Effect: text-neutral (no wire change; the type name never reaches the wire).
- Change: one `ReplaceSnippet(action: apply, batchEdits: <Appendix A>)` call with exactly the 16 edits validated by the
  2026-12-13 probe, then one more `ReplaceSnippet` batch for the doc comments: `ToolResultMarshaller.cs:224` and `:586`
  comments name `SentinelCallToolResult<T>.Paging` / `.SuccessData`; `PagingHints.cs:16` cref becomes
  `SentinelCallToolResult{TSuccess}.Paging`. In words, Appendix A: the base record becomes
  `SentinelCallToolResult<TSuccess>` with `ErrorData` typed `ResultError?` (two casts removed), the derived
  `SentinelCallToolResult<T> : SentinelCallToolResult<T, ResultError>` is deleted and its `Ok`/`Fail` move into the base,
  the reflection checks use `typeof(SentinelCallToolResult<>)`, and the ratchet test drops its two two-argument
  synthetic tools (scanned 10 -> 8, offenders 8 -> 6).
- Done when: `Build` 0 errors; `RunTest` Tests.Server `FullyQualifiedName~ToolReturnShapeRatchetTests|FullyQualifiedName~EnvelopeKeyRegistryTests|FullyQualifiedName~WireGoldenTests`
  and Tests.Tools.Basic `FullyQualifiedName~McpServerStatusToolListingTests` pass with no golden changed;
  `Search(mode: text, query: "SentinelCallToolResult<[^>]*,|TSuccess, TError", includeTests: true)` returns only
  `Common/Migration/MigrationEnvelope.cs:18` (removed in Step 2).
- Defaults: the type parameter keeps the name `TSuccess` (no rename); any edit beyond this list is a RESCOPE.
- Effort: S

### Step 2 - Delete `MigrationEnvelope<T>` (S8-D5)
- Done: e5ff95af.
- Files: `RoslynSentinel.Common/Migration/MigrationEnvelope.cs`, `RoslynSentinel.Tests.Asyncify/MigrationScanResultTests.cs`
- Depends on: none. Pairs with: Step 1.
- Effect: text-neutral (record has no production use).
- Change: first the test: `Wrap<T>` (`private static MigrationEnvelope<T> Wrap<T>(SentinelCallToolResult<object> raw)
  where T : class`, `:141`) returns and constructs `SentinelCallToolResult<T>`; its doc comment (`:133-140`) and the
  assertion message at `:207` name `SentinelCallToolResult<T>`. Then `Member(operation: remove, filePath:
  "RoslynSentinel.Common/Migration/MigrationEnvelope.cs", memberName: "MigrationEnvelope", preferredTarget: class)` (probe: refuses while usages remain). The file keeps
  `MigrationErrorCode` and the summary records.
- Done when: `Build` 0 errors; `RunTest` Tests.Asyncify `FullyQualifiedName~MigrationScanResultTests` passes;
  `Search(mode: text, query: "MigrationEnvelope", includeTests: true)` returns 0 matches.
- Defaults: lower-risk option on a tie; unspecified behaviour is a RESCOPE.
- Effort: S

### Step 3 - `WireKeys` contract (S8-D14)
- Done: f905ce0c.
- Files: `RoslynSentinel.Common/Envelope/WireKeys.cs` (new), `RoslynSentinel.Common/LargeResultHelper.cs`
- Depends on: none.
- Effect: text-neutral.
- Change: `CreateFile` a `public static class WireKeys` (new) in namespace `RoslynSentinel.Common.Envelope` with
  `public const string` members `IsError = "isError"`, `SuccessData = "successData"`, `ErrorData = "errorData"`,
  `OtherData = "otherData"`, `ErrorCode = "errorCode"`, `Message = "message"`, `Hints = "hints"`,
  `LargeResult = "largeResult"`. Summary: the internal envelope key names, the one definition every C# reader and writer
  uses; plan 3's shape transforms start from these names; stamp keys stay on their stamps (`HaltStamp`,
  `WorkspaceStaleStamp`, `TransportStamp`, `ToolCallEcho`, `WirePathRewriter` `solutionRoot`) until plan 2. In
  `LargeResultHelper.cs:32-41` the four constants `IsErrorKey`, `SuccessDataKey`, `ErrorDataKey`, `OtherDataKey` become
  `= WireKeys.<Name>` with `[Obsolete("Use WireKeys.<Name>")]` (CLAUDE.md migration; CS0618 warnings expected until
  Step 7), plus the `using`.
- Done when: `Build` 0 errors.
- Defaults: no other members; unspecified behaviour is a RESCOPE.
- Effort: S

### Step 4 - Route envelope-key literals through `WireKeys`: Common and Server.Advanced (S8-D5)
- Done: 44bed448 (also deleted `ResultPager.ErrorKey`).
- Files: inventory first, then about 16 files. Known sites (2026-12-13): `Common/LargeResultHelper.cs` (alias uses
  `:99, 104, 122`, crefs `:89, 112`), `Common/ToolResultMarshaller.cs` (`:157, 159, 445, 566, 574`),
  `Common/SequenceMessages.cs` (`:43, 91, 123`), `Common/CallGuards/PayloadFailureText.cs` (`:23, 34`),
  `Common/Telemetry/ResponseErrorCode.cs` (`:22, 24, 31`), `Common/CallGuards/ToolLoopLatch.cs` (`:205, 207`),
  `Common/ResultPager.cs` (private `SuccessKey` `:49`, `:292`, alias ref), `Common/SequencePager.cs` (private
  `SuccessKey` `:37`, alias refs), `Common/WirePathRewriter.cs:48` (`largeResult` only),
  `Server.Advanced/LargeResultOffloadFilter.cs` (alias refs, `:190-203`), `Server.Advanced/LoopLatchFilter.cs:97`,
  `Server.Advanced/ErrorPolicyFilter.cs:171`, `Server.Advanced/ServiceRegistrationExtensionsBasic.cs` (`:644, 770`),
  `Server.Advanced/ConsoleMode.cs:440`. Judged by the rule, not pre-listed: `Common/CallContext/ToolCallTranscript.cs:164`.
- Depends on: Steps 1 and 3.
- Effect: text-neutral.
- Change: lane `implementer-sweep`, one operation: per file one `ReplaceSnippet(action: apply, batchEdits: [...])`
  (including the `using RoslynSentinel.Common.Envelope;` edit) replacing a string literal equal to a `WireKeys` value
  with `WireKeys.<Name>` where it names an envelope key of a tool response (read or write), and each
  `LargeResultHelper.*Key` use or cref with `WireKeys.<Name>`. Private duplicate constants (`ResultPager.SuccessKey`,
  `SequencePager.SuccessKey`, the `SequenceMessages` local `successKey`) are deleted and their uses point at
  `WireKeys.SuccessData`. Forms: a plain literal becomes the constant; inside an interpolated or raw string the
  constant is interpolated (`{WireKeys.X}`, `{{WireKeys.X}}` in `$$"""`); an escaped literal inside a JSON text (for
  example `"{\"successData\":"`) is interpolated the same way. `"message"` is replaced only at
  `LargeResultOffloadFilter.cs:190-203` and `LoopLatchFilter.ReadFailure`. Inventory call: `Search(mode: text, query:
  "\\\\?\"(isError|successData|errorData|otherData|errorCode|hints|largeResult)\\\\?\"|(IsErrorKey|SuccessDataKey|ErrorDataKey|OtherDataKey)\\b",
  fileGlob: "RoslynSentinel.{Common,Server.Advanced}/**/*.cs")`.
- Done when: `Build` 0 errors; the inventory call returns only doc comments, the `WireKeys` and alias definitions,
  `[JsonPropertyName]` on non-envelope payload DTOs, and JSON that is not a tool response (each listed in the report
  with a one-word reason); `RunTest` Tests.Server `FullyQualifiedName~WireGoldenTests|FullyQualifiedName~LoopLatchTests|FullyQualifiedName~ErrorPolicyFilterTests|FullyQualifiedName~ToolResultMarshallerOnModeTests`
  pass, goldens unchanged.
- Defaults: a literal whose JSON is not a tool response (a transcript, a stored detail file, a log) stays; a doubtful
  site stays and is listed. Over 25 files or 3 projects: split by project.
- Effort: M

### Step 5 - Route envelope-key literals: Services and Tools.Basic (S8-D5)
- Done: e82ef5d3 (`ResidualMentionSummarizer` keeps its literals: stored detail file, not a tool response).
- Files: `RoslynSentinel.Services.Basic/Refactoring/NamedArgumentsResult.cs:62` and `RenameSymbolView.cs:26`
  (`[JsonPropertyName("otherData")]` becomes `[JsonPropertyName(WireKeys.OtherData)]`),
  `RoslynSentinel.Services.Advanced/SubAgent/SubAgentChildServerLauncher.cs:490`, `RoslynSentinel.Tools.Basic/AdminTools.cs`
  (`:537, 541`); judged by the rule: `RoslynSentinel.Services.Basic/Refactoring/ResidualMentionSummarizer.cs` (`:43, 164`).
- Depends on: Step 3. Pairs with: Step 6.
- Effect: text-neutral.
- Change: as Step 4 (same operation, forms and rules); inventory `fileGlob: "RoslynSentinel.{Services,Tools}*/**/*.cs"`.
- Done when: `Build` 0 errors; inventory as in Step 4; `RunTest` Tests.Server `FullyQualifiedName~WireGoldenTests` passes unchanged.
- Defaults: as Step 4.
- Effort: S

### Step 6 - Route envelope-key literals: AgentLoop (S8-D5)
- Done: c326aaca.
- Files: `RoslynSentinel.AgentLoop/ModelAgentRunner.cs` (`:987, 1069, 1080, 1121`; `:1069` and `:1080` are `$$"""`
  raw strings), `RoslynSentinel.AgentLoop/SubAgentEvalResult.cs` (`:182, 222, 224` escaped, `:258`),
  `RoslynSentinel.AgentLoop/LoopAssist.cs:292`
- Depends on: Step 3. Pairs with: Step 5.
- Effect: text-neutral. Harness-built bodies with the same key names (`ModelAgentRunner.cs:1069, 1080`) also use
  `WireKeys`.
- Change: as Step 4; inventory `fileGlob: "RoslynSentinel.AgentLoop/**/*.cs"`.
- Done when: `Build` 0 errors; inventory as in Step 4.
- Defaults: as Step 4.
- Effort: S

### Step 7 - Remove the `LargeResultHelper` key aliases; key registry test (S8-D5)
- Done: e0220d7a.
- Files: `RoslynSentinel.Common/LargeResultHelper.cs`, `RoslynSentinel.Tests.Server/EnvelopeKeyRegistryTests.cs`,
  `RoslynSentinel.Tests.Server/ToolResultMarshallerOnModeTests.cs`
- Depends on: Steps 4, 5, 6.
- Effect: text-neutral.
- Change: the two test references move to `WireKeys`; `Search(mode: references)` shows 0 uses of each alias, then the
  four obsolete aliases are deleted. New test `EnvelopeKeyRegistryTests.WireKeys_EveryValueIsAnEnvelopeOrErrorKey`:
  every `WireKeys` constant value except `LargeResult` is in `ExpectedKeys` or among the keys present when
  `new ResultError(ToolErrorCode.NotFound, "m") { OtherData = [new OtherDataItem("s", "m")] }` is serialized with
  `SentinelToolFactory.WireSerializerOptions` (nulls are omitted, so `detail`/`structuredDetail` are absent; enough for
  `errorCode`, `message`, `otherData`). `LargeResult` is excluded with a comment:
  the pointer key is written only by the marshaller, through `WireKeys` after Step 4, and is not an envelope property.
- Done when: `Build` 0 errors and no CS0618 for the aliases; `RunTest` Tests.Server `FullyQualifiedName~EnvelopeKeyRegistryTests|FullyQualifiedName~ToolResultMarshallerOnModeTests` pass.
- Defaults: `ExpectedKeys` is not changed (checklist 13); unspecified behaviour is a RESCOPE.
- Effort: S

### Step 8 - Response slot and `EnvelopeWire` (S8-D15)
- Done: 19435227.
- Files: `RoslynSentinel.Common/CallContext/ToolCallContext.cs`, `RoslynSentinel.Common/Envelope/EnvelopeWire.cs` (new),
  `RoslynSentinel.Common/ToolResultMarshaller.cs`
- Depends on: Steps 1, 3, 4 (`ToolResultMarshaller.cs` is edited by Steps 1 and 4).
- Effect: text-neutral (bytes unchanged; the envelope is also kept on the call context).
- Change:
  - `ToolCallContext`: `public IErrorItemsEnvelope? Response { get; set; }` (new) with a summary: the last envelope
    serialized for this call, set by `EnvelopeWire`; read by the response stages of plan 2.
  - `EnvelopeWire` (new), `public static class` in `RoslynSentinel.Common.Envelope` with
    `public static string Serialize(object result, JsonSerializerOptions options)`: when `result` is an
    `IErrorItemsEnvelope` and `ToolCallContext.Current` is not null, sets `Current.Response`; returns
    `JsonSerializer.Serialize(result, options.GetTypeInfo(typeof(object)))` (today's `Passthrough` serialization).
  - `ToolResultMarshaller.Passthrough` (`:606-610`): the `_ =>` arm calls `EnvelopeWire.Serialize(result, serializerOptions)`.
- Done when: `Build` 0 errors; `RunTest` Tests.Server `FullyQualifiedName~WireGoldenTests|FullyQualifiedName~ToolResultMarshallerOnModeTests|FullyQualifiedName~ToolResultMarshallerDetachedTests|FullyQualifiedName~ToolResultMarshallerPassthroughTests` pass, goldens unchanged.
- Defaults: last write wins when one call serializes more than once (detach, paging); no context means serialize only;
  unspecified behaviour is a RESCOPE.
- Effort: S

### Step 9 - Failure and refusal bodies through `EnvelopeWire` (S8-D15)
- Done: e137225f.
- Files: `RoslynSentinel.Server.Advanced/CallToolFailureHandler.cs`, `RoslynSentinel.Server.Advanced/BreakerFilters.cs`
- Depends on: Step 8.
- Effect: text-neutral (same bytes: the runtime type equals the static `SentinelCallToolResult<object>`).
- Change: `JsonSerializer.Serialize(envelope, SentinelToolFactory.WireSerializerOptions)` in `ToFailureResult` (`:98`)
  and `BuildErrorResult` (`:30`) becomes `EnvelopeWire.Serialize(envelope, SentinelToolFactory.WireSerializerOptions)`,
  plus the `using` in each file.
- Done when: `Build` 0 errors; `RunTest` Tests.Server `FullyQualifiedName~WireGoldenTests|FullyQualifiedName~LoopLatchTests|FullyQualifiedName~RenderSeamTests` pass, goldens unchanged.
- Defaults: unspecified behaviour is a RESCOPE.
- Effort: S

### Step 10 - Response slot tests
- Done: 041a1c39.
- Files: `RoslynSentinel.Tests.Server/ResponseSlotTests.cs` (new)
- Depends on: Step 9. Lane: test-writer.
- Effect: tests only.
- Change: in-process tests; each sets a fresh context with `ToolCallContext.Set(new ToolCallContext(agentId, agentType,
  toolName, reason, startSeq))` and restores the previous one in teardown:
  - `Marshaller_ParksTheReturnedEnvelope`: `ToolResultMarshaller.Passthrough` (internal, visible to Tests.Server) on a
    `SentinelCallToolResult<string>.Ok("x")` leaves that instance (reference equality) in `ToolCallContext.Current.Response`.
  - `FailureHandler_ParksTheErrorEnvelope`: `CallToolFailureHandler.ToFailureResult(new ToolInvalidArgumentException("m"), "X")`
    leaves an envelope with `IsError` true and `Code == ToolErrorCode.InvalidArgument`.
  - `BuildErrorResult_ParksTheRefusalEnvelope`: `BreakerFilters.BuildErrorResult(new ResultError(ToolErrorCode.TargetIneligible, "m"))`
    leaves an envelope with `Code == ToolErrorCode.TargetIneligible`.
  - `NoContext_SerializesWithoutParking`: with `ToolCallContext.Set(null)`, `EnvelopeWire.Serialize` returns the same
    text as `JsonSerializer.Serialize(result, options.GetTypeInfo(typeof(object)))` and does not throw.
  - `NonEnvelopeResult_IsNotParked`: a plain DTO leaves `Response` null.
- Done when: `RunTest` Tests.Server `FullyQualifiedName~ResponseSlotTests` passes.
- Defaults: structured asserts only (`IsError`, `Code`, reference equality); if `ToolInvalidArgumentException` maps to
  another code, assert the code `ToolErrorMapper` gives it and say so in the report.
- Effort: S

### Step 11 - Golden rig registers the fact-carrying probe tool (fixture fix)
- Done: 39470323.
- Files: `RoslynSentinel.Tests.Server/WireGoldens/WireGoldenRig.cs`, `RoslynSentinel.Tests.Server/RenderSeamTests.cs`,
  golden `RoslynSentinel.Tests.Server/Resources/Golden/wire/A.Thrown.RenderFactProbe.txt` (name as on disk)
- Depends on: none. Lane: test-writer.
- Effect: test fixture only: the golden `A.Thrown.RenderFactProbe` stops recording an unknown-tool error and records
  the thrown `ToolInvalidArgumentException` with its rendered fact (today: the sentence appended to `errorData.message`).
- Change: the rig registers only public static `[McpServerTool]` methods (`WireGoldenRig.cs:111-122`,
  `BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly`), and `RenderFactProbeTool.RenderFactProbe()`
  (top-level public class in `RenderSeamTests.cs:272-277`) is an instance method. Make `RenderFactProbe` `static`
  (it uses no instance state) and add `typeof(RenderFactProbeTool)` to the rig's tool-type array next to
  `WireGoldenThrowTool` and `WireGoldenHintTool`. `RenderSeamTests.CallProbeThroughServerAsync` keeps registering it
  with `mcpBuilder.WithTools<RenderFactProbeTool>()` (`:227`). Regenerate the goldens (Execution rules); the diff
  touches only that one golden.
- Done when: `RunTest` Tests.Server `FullyQualifiedName~WireGoldenTests|FullyQualifiedName~RenderSeamTests` pass; the
  regenerated golden's `errorData.message` ends with the rendered sentence and no other golden changed.
- Defaults: if `WithTools<RenderFactProbeTool>()` stops finding the static method (a `RenderSeamTests` failure), revert
  the `static` change and add a static twin class `WireGoldenFactProbeTool` beside `WireGoldenThrowTool` instead (same
  tool name, same throw); any other golden change is a RESCOPE.
- Effort: S

### Step 12 - D35, returned errors: facts into `hints`; one record helper (S8-D4, S8-D13)
- Done: bacbc804 (one commit with Steps 13-14).
- Files: `RoslynSentinel.Rendering/RenderingResultMarshaller.cs`, `RoslynSentinel.Rendering/FactRenderDispatcher.cs`,
  `RoslynSentinel.Common/SentinelCallToolResult.cs`
- Depends on: Step 1 (same file). Commits with Steps 13-14.
- Effect: behaviour-changing: an error with error data and facts gets the rendered next calls in top-level `hints`;
  `errorData.message` keeps only the error text. The collector count stays as today.
- Change: add `public static void RecordGuidance(IReadOnlyList<ResponseHint> hints)` (new) to `FactRenderDispatcher`:
  for each hint, `ToolGuidanceCollector.Record(hint.Tool, hint.Arguments?.GetValueOrDefault("operation") ??
  hint.Arguments?.GetValueOrDefault("action"))` (moved verbatim from `RenderingResultMarshaller.cs:55-58`). In
  `RenderingResultMarshaller.MarshalAsync` delete the `envelope.IsError && envelope.HasErrorData` branch (`:48-51`) so
  every result takes `WithAddedHints(hints)` then `FactRenderDispatcher.RecordGuidance(hints)`; update the comment.
  `WithErrorMessageRewritten` then has no caller: remove it from `IErrorItemsEnvelope` (`:330`) and
  `SentinelCallToolResult` (`:519-520`), interface member first in one batch.
- Done when: `Build` 0 errors; `Search(mode: references)` on `WithErrorMessageRewritten` returns nothing.
- Defaults: the existing "operation"/"action" key pair is kept as is (inconsistency with `ToolCallHint`'s
  "operation"/"mode" logged in INBOX); unspecified behaviour is a RESCOPE.
- Effort: S

### Step 13 - D35, thrown errors: facts into `hints` (S8-D4, S8-D13)
- Done: bacbc804 (also removed the test helpers `CreateCallHints` and `ProjectDocArgs`, unused after the three tests;
  `// TODO:` on the guidance key pair in `FactRenderDispatcher.RecordGuidance`).
- Files: `RoslynSentinel.Server.Advanced/CallToolFailureHandler.cs`, `RoslynSentinel.Rendering/FactRenderDispatcher.cs`,
  `RoslynSentinel.Tests.Server/FactRenderDispatcherTests.cs`
- Depends on: Steps 9 and 12. Commits with Steps 12 and 14.
- Effect: behaviour-changing: as Step 12, for exceptions thrown out of a tool.
- Change: `RenderFacts` (`:126-149`) returns the rendered `IReadOnlyList<ResponseHint>` (empty on Off mode, no
  dispatcher, no facts or a render failure, as today) instead of a rewritten `ResultError`; `ToFailureResult` sets
  `Hints` on the `SentinelCallToolResult<object>` it builds (null when empty) and calls
  `FactRenderDispatcher.RecordGuidance(hints)`. `FactRenderDispatcher.AppendSentences` then has no production caller:
  `Member(operation: remove, filePath: "RoslynSentinel.Tests.Server/FactRenderDispatcherTests.cs", ...)` its three tests (`AppendSentences_NoHints_ReturnsMessage`, `AppendSentences_EmptyMessage_ReturnsJoinedOnly`,
  `AppendSentences_Message_JoinsWithOneSpace`) first, then `Member(operation: remove, filePath:
  "RoslynSentinel.Rendering/FactRenderDispatcher.cs", memberName: "AppendSentences")` (probe: refuses while callers remain).
- Done when: `Build` 0 errors; `Search(mode: references)` on `AppendSentences` returns nothing.
- Defaults: a render failure still never replaces the error; unspecified behaviour is a RESCOPE.
- Effort: S

### Step 14 - D35 tests and goldens
- Done: bacbc804. Four of the six `ThreadSafetyEngineMissTests` methods (near-name and no-similar-name misses) carry
  no thread-safety fact, so they assert no hint and keep their engine-message asserts.
- Files: `RoslynSentinel.Tests.Server/RenderSeamTests.cs`, `RoslynSentinel.Tests.Server/GitHintRenderSeamTests.cs`,
  `RoslynSentinel.Tests.Server/ThreadSafetyEngineMissTests.cs`, golden `A.Thrown.RenderFactProbe`
- Depends on: Steps 11, 12, 13. Lane: test-writer.
- Effect: tests only; the golden records the D35 wire change.
- Change:
  - `RenderSeamTests`: replace `ThrownException_SentenceAppendedOnce` with `ThrownError_FactsInHints_MessageUnchanged`;
    add `ReturnedError_FactsInHints_MessageUnchanged` and `RenderedTool_ReachesGuidanceCollector_ReturnedErrorPath`
    (exactly one record per hint: a regression guard against a double or missing record, true before and after D35);
    keep `OffMode_NoSentence_ThrownPath` (now: Off mode gives no `hints`) and
    `RenderedTool_ReachesGuidanceCollector_ThrownPath`.
  - `GitHintRenderSeamTests.MissingTagDelete_FailureMessageCarriesNextCall` and the six `ThreadSafetyEngineMissTests`
    methods: assert the rendered call on `Hints` (tool and arguments) and the engine message unchanged.
  - Regenerate the goldens (Execution rules).
- Done when: `RunTest` Tests.Server `FullyQualifiedName~RenderSeamTests|FullyQualifiedName~GitHintRenderSeamTests|FullyQualifiedName~ThreadSafetyEngineMissTests|FullyQualifiedName~FactRenderDispatcherTests|FullyQualifiedName~WireGoldenTests`
  with `suite: full` (`GitHintRenderSeamTests` is `[Category("OutOfProcess")]`) passes; the golden diff is only
  `A.Thrown.RenderFactProbe`: the sentence left `errorData.message` and a `hints` array appeared.
- Defaults: assert structured fields (`Hints[i].Tool`, `Hints[i].Arguments`, `ErrorData.Message` equal to the engine
  message), not sentence text; any other golden change is a RESCOPE.
- Effort: M

### Step 15 - Docs and close
- Done: the closing commit of this plan.
- Files: `docs/current/references/reference_tool_response_pipeline.md`, `docs/current/references/reference_removed_code.md`,
  `docs/current/proposals/closed/proposal_typed_response_pipeline_wire_writer.md`,
  `docs/current/proposals/proposal_result_envelope_ownership_and_flat_wire.md`
- Depends on: Steps 1-14. Lane: dispatcher.
- Effect: docs only.
- Change: the pipeline reference gains the response slot (`ToolCallContext.Response`, `EnvelopeWire`) and D35 (error
  facts in `hints`); `reference_removed_code.md` gains one line each for the two-argument envelope form, `MigrationEnvelope<T>`,
  `WithErrorMessageRewritten` and `FactRenderDispatcher.AppendSentences`; the pipeline proposal's Status notes
  S8-D15/S8-D16 (no writer class; shapes are transforms) and points at this plan; the envelope proposal's progress row
  for step 8 lists this plan done and plans 2 and 3 open. The TODO.md step-8 line is updated at plan close
  (`implement-plan`).
- Done when: the four docs updated.
- Effort: S

## Test table

| Test (class.method) | Layer | Behaviour | Fixture | Asserts | Pass |
| --- | --- | --- | --- | --- | --- |
| `WireGoldenTests.Responses_MatchTheGoldens` (existing) | server | Steps 1-10 change no bytes; Step 11 fixes the probe golden; Step 14 records D35 | `WireGoldenRig`, in-process | byte equality | equal; diffs only where Steps 11 and 14 say |
| `EnvelopeKeyRegistryTests.SerializedKeys_MatchRegistry` (existing) | server | collapse keeps the key set | reflection | key set | equal |
| `EnvelopeKeyRegistryTests.WireKeys_EveryValueIsAnEnvelopeOrErrorKey` (new) | server | one key definition | reflection and one serialized `ResultError` | each `WireKeys` value except `LargeResult` in a key set | holds |
| `ToolReturnShapeRatchetTests.Collect_ClassifiesEachUntypedCategoryAndNothingElse` (updated) | server | ratchet after collapse | synthetic tools | 8 scanned, 6 offenders | pass |
| `McpServerStatusToolListingTests.ResponseEnvelope_DoesNotCarryPerResponseServerInfo` (updated) | tool | collapse | reflection | no `ServerInfo` | pass |
| `MigrationScanResultTests` (updated) | service | `MigrationEnvelope<T>` gone | as today | as today | pass |
| `ResponseSlotTests` (5 new) | server | S8-D15 | in-process, `ToolCallContext.Set` | `Response` reference, `IsError`, `Code` | all hold |
| `RenderSeamTests.ReturnedError_FactsInHints_MessageUnchanged` (new) | server | D35 returned | pass-through marshaller | `Hints[0].Tool`, `ErrorData.Message` equals the engine message | both hold |
| `RenderSeamTests.ThrownError_FactsInHints_MessageUnchanged` (new, replaces `ThrownException_SentenceAppendedOnce`) | server | D35 thrown | `ToFailureResult` | as above, from the serialized body | both hold |
| `RenderSeamTests.RenderedTool_ReachesGuidanceCollector_ReturnedErrorPath` (new) | server | collector count unchanged by D35 | open collector | exactly one record per hint | holds |
| `GitHintRenderSeamTests.MissingTagDelete_FailureMessageCarriesNextCall` (OutOfProcess), six `ThreadSafetyEngineMissTests` (updated) | server | D35 per renderer | as today | rendered call on `Hints` | pass |

No eval: wire changes are accepted without eval parity (roadmap priority), and D35 was approved without one.

## Out of scope

- Plan 2 (own plan-design, D59): filters become typed stages; host filter and stage list; the writer moves outermost;
  `Enter` fills the context; `Transport`; refusal bodies as envelopes in the holder; Off-mode and tasks-extension slot
  coverage.
- Plan 3 (own plan-design): JSON-tree phase (relativize, offload), shape transforms, `--wire-shape` and its per-call
  resolver (S8-D7, S8-D8, S8-D10), the client wire reader (S8-D19), the single `data` slot as a trial shape.
- Envelope family namespace move (S8-D17, TODO.md). AgentLoop placement (S8-D18, roadmap Phase 6).
- Scripts and the journal hook keep their key literals (no C# constant reaches them).

## Risks and open decisions

- D35 shortens `errorData.message` for errors with facts. Readers of that text: `LoopLatchFilter.ReadFailure` (`:97`,
  failure text for the latch), `LoopAssist.ExtractErrorText` (`:292-294`) and `ModelAgentRunner.BuildFailureSignature`
  (`:987-995`) (harness). The latch is unaffected: it keys on tool, error code and, for `ValidationFailed`, the first
  diagnostic id (`ToolLoopLatch.cs:111`), and `NextStepText.Extract` looks for "Next step:", not the rendered "Next:"
  (readiness round 2). Accepted: the harness loses the appended next call from its extracted text while `hints` still
  carries it on the wire (`LoopAssist` and `BuildFailureSignature` not traced).
- D35 makes error bodies carry structured `hints` objects instead of sentences, so they may grow slightly; error bodies
  are far below the offload threshold (unmeasured, low risk); Step 14's golden diff shows the size.
- The slot is filled only when `ToolResultMarshaller.Passthrough`, `ToFailureResult` or `BuildErrorResult` serializes
  and a context exists; marshaller Off mode and the tasks-extension path are unprobed. Nothing reads the slot in this
  plan; plan 2 owns both checks.

## Appendix A - Step 1 batch (probe-validated 2026-12-13)

`ReplaceSnippet(action: "apply", batchEdits: [...])`, the 16 items below in this order (`old` -> `new`; `\n` is a line
break; `matchLine` where given):

1. `SentinelCallToolResult.cs`: old `/// <remarks>\n/// Two generic parameters: <typeparamref name="TSuccess"/> for <see cref="SuccessData"/>,\n/// <typeparamref name="TError"/> for <see cref="ErrorData"/> - most tools only need to vary the\n/// success shape, so <see cref="SentinelCallToolResult{T}"/> (below) fixes TError to the shared\n/// <see cref="ResultError"/> and is what nearly every tool method actually returns. A tool opts into\n/// a structured, non-ResultError error shape by returning this base type directly instead.\n/// </remarks>\npublic record SentinelCallToolResult<TSuccess, TError> : IOperationResult, IErrorItemsEnvelope, IDetachedPayloadSource`
   -> new `/// <remarks>\n/// <typeparamref name="TSuccess"/> is the type of <see cref="SuccessData"/>; <see cref="ErrorData"/> is always the shared <see cref="ResultError"/>.\n/// </remarks>\npublic record SentinelCallToolResult<TSuccess> : IOperationResult, IErrorItemsEnvelope, IDetachedPayloadSource`
2. `SentinelCallToolResult.cs`: `public TError? ErrorData` -> `public ResultError? ErrorData`
3. `SentinelCallToolResult.cs`: `return this with { ErrorData = (TError)(object)(error with { OtherData = OtherDataItem.Merge(error.OtherData?.ToList(), items) }) };`
   -> `return this with { ErrorData = error with { OtherData = OtherDataItem.Merge(error.OtherData?.ToList(), items) } };`
4. `SentinelCallToolResult.cs`: `ErrorData is ResultError re ? this with { ErrorData = (TError)(object)(re with { Message = rewrite(re.Message) }) } : this;`
   -> `ErrorData is ResultError re ? this with { ErrorData = re with { Message = rewrite(re.Message) } } : this;`
5. `SentinelCallToolResult.cs`, `matchLine: 298`: `<see cref="SentinelCallToolResult{TSuccess, TError}"/>` -> `<see cref="SentinelCallToolResult{TSuccess}"/>`
6. `SentinelCallToolResult.cs`: old = the end of the base record and the derived record:
   `    public int? NextOffset\n    {\n        get; init;\n    }\n}\n\n/// <summary>\n/// The envelope shape nearly every tool method returns: <see cref="SentinelCallToolResult{TSuccess, TError}.ErrorData"/>\n/// fixed to the shared <see cref="ResultError"/> shape, only the success payload varies by <typeparamref name="T"/>.\n/// See <see cref="SentinelCallToolResult{TSuccess, TError}"/> for the two-parameter base a tool can\n/// return directly instead, when its error shape needs to be more than a flat code/message/detail.\n/// </summary>\npublic record SentinelCallToolResult<T> : SentinelCallToolResult<T, ResultError>\n{\n    /// <summary>Builds a successful result carrying <paramref name="data"/>.</summary>\n    public static SentinelCallToolResult<T> Ok(T data) => new() { IsError = false, SuccessData = data };\n\n    /// <summary>Builds a failed result carrying <paramref name="error"/>.</summary>\n    public static SentinelCallToolResult<T> Fail(ResultError error) => new() { IsError = true, ErrorData = error };\n}`
   -> new `    public int? NextOffset\n    {\n        get; init;\n    }\n\n    /// <summary>Builds a successful result carrying <paramref name="data"/>.</summary>\n    public static SentinelCallToolResult<TSuccess> Ok(TSuccess data) => new() { IsError = false, SuccessData = data };\n\n    /// <summary>Builds a failed result carrying <paramref name="error"/>.</summary>\n    public static SentinelCallToolResult<TSuccess> Fail(ResultError error) => new() { IsError = true, ErrorData = error };\n}`
7. `ToolResultMarshaller.cs`, `matchLine: 230`: `type.GetGenericTypeDefinition() == typeof(SentinelCallToolResult<,>)` -> `type.GetGenericTypeDefinition() == typeof(SentinelCallToolResult<>)`
8. `ToolResultMarshaller.cs`, `matchLine: 592`: same as item 7.
9. `ToolResultMarshaller.cs`: `nameof(SentinelCallToolResult<object, object>.Paging)` -> `nameof(SentinelCallToolResult<object>.Paging)`
10. `ToolResultMarshaller.cs`: `nameof(SentinelCallToolResult<object, object>.SuccessData)` -> `nameof(SentinelCallToolResult<object>.SuccessData)`
11. `EnvelopeKeyRegistryTests.cs`: `typeof(SentinelCallToolResult<,>)` -> `typeof(SentinelCallToolResult<>)`
12. `McpServerStatusToolListingTests.cs`: `var envelope = typeof(SentinelCallToolResult<,>);` -> `var envelope = typeof(SentinelCallToolResult<>);`
13. `ToolReturnShapeRatchetTests.cs`: `        // Ten attributed methods; the unattributed one is not a tool and must not be scanned.\n        Assert.That(scanned, Is.EqualTo(10));`
    -> `        // Eight attributed methods; the unattributed one is not a tool and must not be scanned.\n        Assert.That(scanned, Is.EqualTo(8));`
14. `ToolReturnShapeRatchetTests.cs`: `            "SyntheticTools.StringResult | SentinelCallToolResult<string>",\n            "SyntheticTools.ObjectErrorResult | SentinelCallToolResult<object, ResultError>",\n            "SyntheticTools.StringErrorResult | SentinelCallToolResult<string, ResultError>",`
    -> `            "SyntheticTools.StringResult | SentinelCallToolResult<string>",`
15. `ToolReturnShapeRatchetTests.cs`: `        if (generic == typeof(SentinelCallToolResult<,>))\n        {\n            return $"SentinelCallToolResult<{payload}, {arguments[1].Name}>";\n        }\n\n` -> empty
16. `ToolReturnShapeRatchetTests.cs`: `[McpServerTool] public SentinelCallToolResult<object, ResultError> ObjectErrorResult() => null!;\n        [McpServerTool] public SentinelCallToolResult<string, ResultError> StringErrorResult() => null!;` -> empty
    (`ReplaceSnippet` tolerates indentation differences; the probe matched. Delete the whitespace-only line it leaves.)
