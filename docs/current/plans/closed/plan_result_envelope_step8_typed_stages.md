# Plan: response filters become typed stages (Phase 4.1e step 8, plan 2 of 3)

**Status:** IMPLEMENTED 2026-12-14. All steps done (d290f428, a2b6c511, f09f465d, 00cb80f9, fa35b508, f1d14d7f,
3ac84e31, 43dfd07d, 18335ac2, beaeaba7); Tests.Server fast 1392 passed, 0 failed, 33 skipped. Step 6 landed in full.

**Part of:** [proposal_result_envelope_ownership_and_flat_wire.md](../../proposals/proposal_result_envelope_ownership_and_flat_wire.md),
Phase 4.1e step 8.

## Problem

The call-tool filters are separate SDK registrations in `ServiceRegistrationExtensionsBasic.cs`, and several parse the
serialized response to learn what the typed envelope already says. Plan 1
([plan_result_envelope_step8.md](plan_result_envelope_step8.md), landed) put the typed envelope on
`ToolCallContext.Response`. This plan turns the filters into one ordered stage list behind one host filter, gives the
parsing stages typed reads, and moves stamping into one emit stage (plan 1 S8-D9;
[proposal_typed_response_pipeline_wire_writer.md](../../proposals/closed/proposal_typed_response_pipeline_wire_writer.md) step 2).

## Decision

### Decision log

- 2026-12-13, Q1 (A, owner; reopens S8-D15): serialization stays where it is. Stages read the response slot and record
  stamps in a per-call transport object; one emit stage writes them into the text.
- 2026-12-13, Q2 (A, owner): one stage list and host filter, typed reads for the parsing filters, and the transport,
  sliced so the transport can slip to plan 3.
- 2026-12-13, Q3 (B, owner): latch and argument-validation refusals gain the halt and workspace-stale stamps.
- 2026-12-13, byte changes (owner): wire bytes may change where necessary. Every change goes into "Wire changes for
  owner review".
- 2026-12-13, Q10 (A; the owner's reply named Q10 with no letter, read as the recommendation): plan 1 is implemented,
  then plan 2 is designed against the new source, then run.
- 2026-12-13, Q11 (A, owner): plan 2 may be set APPROVED and run without the owner once an independent readiness review
  is clean. One commit per step, no push. Stop on a golden change that cannot be explained or a test that cannot be
  fixed.
- 2026-12-13, Q12 (A, owner, widened by the byte-change answer): on a new question take the recommended option if it is
  easy to reverse, and log it; a necessary byte change is allowed and listed. Otherwise park the dependent slice and
  continue the rest.
- 2026-12-13, Q13 (A, owner): the failing nightly RenameSymbol test is fixed before plan 1 starts (done by the run that
  landed plan 1; not part of this plan).
- 2026-12-13, Q4-Q7 and Q9 (defaults shown, owner changed none): `CallToolResult` stays the stage carrier and the
  static `InvokeAsync` seams stay (Q4); the emit stage sits just inside the transcript, echo stays outside, a
  server-values-only stamp stays a splice (Q5); an empty slot falls back to the text parse and the transport lives on
  the host context (Q6); LoopLatch keeps reading text (Q7, confirmed again by the owner 2026-12-13); missing goldens are
  recorded before any change, marshaller Off and HTTP stay untested (Q9).
- 2026-12-13, Q14 (default per Q12): Q7 narrows Q2, so four filters get typed reads: ToolError, Telemetry, ErrorPolicy,
  Orientation breaker.
- 2026-12-13, tool probe (move route): `MoveMember(dryRun: true)` of `AddHaltStampFilter`,
  `AddWorkspaceStaleStampFilter`, `AddTransportStampFilter` to a new class rewrote the call sites and was refused only
  with three CS0122 (the members are private). Route: make them `internal` first. `MoveMember` creates a new class file
  only in the source folder, so the target files are created empty first (Step 3). Not probed: the move into an existing
  class.
- 2026-12-13, Readiness (plan-design): independent review clean at 586358dd (second round; one non-blocking nit,
  fixed).

### Design

- A stage is a name plus the SDK filter delegate:
  `ResponseStage(string Name, McpRequestFilter<CallToolRequestParams, CallToolResult> Filter)`. Each `Add...Filter`
  becomes `Create...Filter` returning its lambda; the lambda body stays.
- `ResponsePipeline.Compose(stages)` folds the list into the one registered SDK filter, outermost first. The optional
  stages (NearMissRecord, ErrorPolicy) are inserted by today's rules.
- `ResponseRead` gives a stage the failure flag and error code from `ToolCallContext.Current?.Response`, and parses the
  text when the slot is empty.
- `ResponseTransport` (per call, kept in `RequestContext.Items`) holds the halt, workspace-stale and server values.
  TransportStamp, HaltStamp and WorkspaceStaleStamp record into it; the emit stage writes them with the existing static
  functions.
- HaltStamp and WorkspaceStaleStamp move outside LoopLatch (Q3).
- New code is in `RoslynSentinel.Server.Advanced/Response/`, namespace `RoslynSentinel.Server.Advanced.Response`.
  `Server.Advanced` has no `InternalsVisibleTo`, so types that tests call are `public`.

Stage order after this plan (outermost first): AgentIdentity, ToolCallEcho, ToolCallTranscript, ResponseEmit (new),
ToolTelemetry, [NearMissRecord], TransportStamp, HaltStamp (moved), WorkspaceStaleStamp (moved), LoopLatch,
ArgumentValidation, ToolError, [ErrorPolicy], WorkspaceNotLoaded, Drift, LargeResultOffload, WirePathRelativize,
OrientationBreaker, UnrecoverableBreaker, ConfigurationHalt.

Left out: serialization, budget and paging stay (Q1); LoopLatch typed read (Q7); offload and relativize unchanged
(plan 3); the existing filter logic classes (`LoopLatchFilter`, `BreakerFilters`, `ErrorPolicyFilter`,
`LargeResultOffloadFilter` and the stamp classes) stay in their current files.

## Execution rules

Run mode: Batched - eight steps, all but the last two share `ServiceRegistrationExtensionsBasic.cs` or `Response/`.

- Sequential. `Build` 0 errors before every commit; one commit per step; no push. Test baseline 0 failures.
- Tests run per project with a filter or for one project; never solution-wide. One `Build`/`RunTest` at a time.
- No tool description, parameter or schema changes (schema budget delta 0).
- Goldens: record with `RunTest(scope: project, scopeName: "RoslynSentinel.Tests.Server", environment:
  {"ROSLYNSENTINEL_UPDATE_WIRE_GOLDENS": "1"}, filter: "FullyQualifiedName~WireGoldenTests")`, review the diff, rerun
  without the variable. The update run fails with "goldens rewritten" by design (and `EveryGoldenFile_HasACase` fails on
  the first run for new files); green is required only on the rerun without the variable. Only Steps 1 and 2 change
  golden files.
- Every wire change gets a line under "Wire changes for owner review".
- Overlap: a warnings session held the writer slot at 2026-12-13 (`Engines.*`, `Services.Basic`, `Services.Advanced`,
  some tests). This plan edits none of those. Start only when the dispatcher holds the writer slot.
- Baseline pin: 586358dd for every anchor and golden. Line numbers below are from that commit.
- Read `docs/current/references/reference_tool_response_pipeline.md` before Step 2.

| Step | Files | Edits | Projects | Lane | Effort |
|---|---|---|---|---|---|
| 1 Goldens | 3 + golden files | about 12 | Tests.Server, Tests | test-writer | M |
| 2 Stamp stages outward | 3 + goldens | about 6 | Server.Advanced, Tests.Server | implementer | S |
| 3 Move filter bodies | 6 | about 690 lines moved | Server.Advanced, Tests.Server | implementer-senior | M |
| 4 Stage list and host filter | about 10 | about 40 | Server.Advanced, Tests.Server | implementer-senior | M |
| 5a Read helper, ToolError, Orientation | 3 | about 5 | Server.Advanced | implementer | S |
| 5b Telemetry, ErrorPolicy reads | 2 | about 3 | Server.Advanced | implementer | S |
| 5c Read tests | 1 new | 3 tests | Tests.Server | test-writer | S |
| 6 Transport and emit | 5 | about 20 | Server.Advanced, Tests.Server | implementer-senior | M |
| 6t Transport tests | 1 new | 4 tests | Tests.Server | test-writer | S |
| 7 Tasks-path test | 1 new | 1 test | Tests.Server | test-writer | S |
| 8 Docs and close | 4 docs | - | - | dispatcher | S |

## Steps

`SRE` = `RoslynSentinel.Server.Advanced/ServiceRegistrationExtensionsBasic.cs` (class
`RoslynSentinelServiceExtensionsBasic`). `TS` = `RoslynSentinel.Tests.Server/`.

### Step 1 - Record the missing goldens

- Done: d290f4287c49ea06864fcac791664cb4cf9dd535 (17 goldens, settable `SessionHalted` on the fake; none dropped).
- Files: `TS/WireGoldens/WireGoldenTests.cs`, `TS/WireGoldens/WireGoldenRig.cs`,
  `RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs`, new files under the wire golden folder.
- Depends on: none.
- Effect: text-neutral (tests only).
- Change: add one golden per row; `GoldenNames` is order-sensitive, so add names in capture order. Triggers are from
  source and have not been run.

  | Golden | Trigger |
  |---|---|
  | Latch refusal | `LoopLatchOptions.Configure(["--loop-latch"])`, reset in `finally`; two `ReadFile` misses, third call |
  | ErrorPolicy block | `ErrorPolicyOptions.Configure(["--error-policy-mode=pointer"])` before the rig starts; `ReadFile` miss; restore Off (the test asserts Off) |
  | Alias note | `ReadFile` with `file_path` |
  | Halt and stale together | `ReloadFailure` plus unrecoverable `Trip` in `configure` |
  | `mutation` halt | `fake.RecordBatchOutcome(0, 21, 0, 0)` |
  | `externalDrift` halt | add a settable property to the fake: `IsSessionHalted()` is hard-coded false (`:397`) |
  | `ReplaceSnippetLimits` | echo-on rig with `Program.isFreshStartup = true` (`SetUp` resets it) |
  | Validation refusal while halted; while stale | `ReadFile` with no arguments |
  | Latch refusal while halted | latch on in the halt rig; `Search` three times |
  | Latch refusal while stale | latch on in the stale rig; three failing calls |

  Not coverable by the rig: `launchWarning` and `isServerBinaryStale` (`TransportStampTests` covers `Append`), NearMiss
  `_meta` (`NearMissRecordTests`).

  Capture rules: `WireGoldenRig.CallAsync` captures every call, so a multi-call trigger yields one golden per call;
  number the names as `Orient.zeroSearch1..3` does. Enable the latch only after the halt and stale rigs' existing
  captures, so existing goldens do not change. In the stale rig the failing call is `GetMethodSource` with
  `methodName: "Nope"`. Rows that name no call (halt and stale together, `mutation`, `externalDrift`,
  `ReplaceSnippetLimits`) use `ReadFile` of lines 1-3 of `Calculator.cs`.
- Done when: the rerun without the update variable is green; existing golden files unchanged; each new golden shows the
  behaviour its row names (read the files).
- Defaults: a trigger that does not produce its behaviour within two attempts is dropped with a `// TODO:` and reported;
  the four "refusal while halted/stale" goldens are required (Step 2 is judged by them).
- Effort: M

### Step 2 - Move HaltStamp and WorkspaceStaleStamp outside LoopLatch

- Done: a2b6c5111485abe4ad75596fe4e51cc616f36336 (Tests.Server fast: 1383 passed, 0 failed, 33 skipped).
- Files: `SRE` (list `:317-359`), `TS/ToolTelemetryFilterOrderTests.cs`, `TS/LoopLatchTests.cs`, golden files.
- Depends on: 1.
- Effect: behaviour-changing: latch and argument-validation refusals carry the halt keys while the session is halted and
  the stale keys while a reload has failed.
- Change: in the list, move the `HaltStamp` and `WorkspaceStaleStamp` entries (in that order) to between
  `TransportStamp` and `LoopLatch`. Update the pins (`LoopLatchTests.cs:357`, `names[5]` becomes `names[7]`;
  `ToolTelemetryFilterOrderTests.cs:46-50`), the comment in `AddHaltStampFilter` that says it is registered after
  argument validation, and the comments at `SRE:312` and `:325` that say TransportStamp sits directly outside LoopLatch.
- Done when: `Build` 0 errors; filter
  `FullyQualifiedName~WireGoldenTests|FullyQualifiedName~ToolTelemetryFilterOrderTests|FullyQualifiedName~LoopLatchTests|FullyQualifiedName~NearMissRecordTests|FullyQualifiedName~ErrorPolicyFilterTests|FullyQualifiedName~ConfigurationHaltFilterTests|FullyQualifiedName~HaltStampFilterTests|FullyQualifiedName~WorkspaceStaleStampFilterTests|FullyQualifiedName~TransportStampFilterTests`
  green after re-recording; the golden diff is the added keys in the four "refusal while halted/stale" files only.
- Defaults: the latch now reads the body before halt and stale keys are added; accept it (the latch is off by default).
  Any other golden diff is a stop.
- Effort: S

### Step 3 - Move the filter bodies to `Response/`

- Done: f09f465da1118bb076453963172a09f19a700f2e (one member moved with `Member`; MoveMember gap in INBOX). Anchors
  below are stale.
- Files: `SRE`; new `Response/RecordStages.cs`, `Response/StampStages.cs`, `Response/GuardStages.cs`,
  `Response/OutcomeStages.cs`; `TS/SurfaceAwareHintsOrientationNavigationTests.cs` (rewritten by the move).
- Depends on: 2.
- Effect: text-neutral.
- Change: (a) `CreateFile` the four files, each an empty `public static class` in
  `RoslynSentinel.Server.Advanced.Response`. (b) `ReplaceSnippet` one batch: the `private static` members listed below
  become `internal static` (`OrientationBreakerFallbackText` stays `public`). (c) one `MoveMember` per class, with
  `targetFilePath`.

  | Class | Members moved from `SRE` |
  |---|---|
  | `RecordStages` | `AddAgentIdentityFilter`, `AddToolCallTranscriptFilter`, `AddToolTelemetryFilter`, `AddNearMissRecordFilter`, `AddErrorPolicyFilter` |
  | `StampStages` | `AddToolCallEchoFilter`, `AddTransportStampFilter`, `AddHaltStampFilter`, `AddWorkspaceStaleStampFilter` |
  | `GuardStages` | `AddLoopLatchFilter`, `AddArgumentValidationFilter`, `AddOrientationBreakerFilter`, `OrientationBreakerFallbackText`, `IsEmptyListAllResult`, `AppendAliasNotes` |
  | `OutcomeStages` | `AddToolErrorFilter`, `AddWorkspaceNotLoadedFilter`, `AddDriftFilter`, `AddWirePathRelativizeFilter`, `BodyReportsError` |

  `BodyReportsError` is also called by the post-check in `AddOrientationBreakerFilter`. The message filters
  (`SRE:184-260`) stay.
- Done when: `Build` 0 errors; project `RoslynSentinel.Tests.Server` green with no golden change.
- Defaults: if `MoveMember` refuses a member after step (b), move it by creating the source in the target file and
  `Member(remove)` in `SRE`, and journal the refusal.
- Effort: M

### Step 4 - Stage list and one host filter

- Done: 00cb80f946987bfc8defa1dd2b1c123c888d5d3e (Tests.Server fast: 1384 passed, 0 failed, 33 skipped; no golden
  change).
- Files: new `Response/ResponseStage.cs`, `Response/ResponsePipeline.cs`; the four stage classes; `SRE` (registration
  `:129-135`, list builder, `CallToolFilterNames` `:411`); `BreakerFilters.cs` (`:37`, `:66`);
  `LargeResultOffloadFilter.cs` (`:24`); `TS/ToolTelemetryFilterOrderTests.cs`; new `TS/ResponsePipelineTests.cs`.
- Depends on: 3.
- Effect: text-neutral on the wire; one SDK call-tool filter is registered instead of one per stage.
- Change: `public sealed record ResponseStage(string Name, McpRequestFilter<CallToolRequestParams, CallToolResult>
  Filter)` (NEW-DTO: pairs the stage name the order tests pin with its delegate; today the pair is a tuple).
  `public static class ResponsePipeline` with `public static McpRequestFilter<CallToolRequestParams, CallToolResult>
  Compose(IReadOnlyList<ResponseStage> stages)`: the returned filter applies `stages` from last to first around `next`.
  Each `Add...Filter(IMcpRequestFilterBuilder)` becomes `Create...Filter(...)` returning the delegate, keeping its other
  parameters. `BreakerFilters.AddConfigurationHaltFilter` also stays as a one-line wrapper
  (`ConfigurationHaltFilterTests.cs:100` calls it). The list builder returns `IReadOnlyList<ResponseStage>`;
  `CallToolFilterNames` still returns the names. Registration adds `ResponsePipeline.Compose(stages)`.
- Done when: `Build` 0 errors; `ResponsePipelineTests.Compose_RunsStagesInListOrder` passes; the count assertions at
  `ToolTelemetryFilterOrderTests.cs:45, 88, 111` assert one pipeline registration and the stage names; project
  `RoslynSentinel.Tests.Server` green with no golden change.
- Defaults: a test fixture that adds its own filter lands inside the pipeline; leave it. Unspecified behaviour is a
  stop.
- Effort: M

### Step 5a - `ResponseRead`; typed reads in ToolError and Orientation

- Done: fa35b50807343e145d746be2da5517d7462cb56e.
- Files: new `Response/ResponseRead.cs`, `Response/OutcomeStages.cs`, `Response/GuardStages.cs`.
- Depends on: 4.
- Effect: text-neutral.
- Change: `public static class ResponseRead` with `public static bool IsError(CallToolResult result)` (returns
  `ToolCallContext.Current.Response.IsError` when the slot is set, else `OutcomeStages.BodyReportsError(result)`) and
  `public static string ErrorCode(CallToolResult result)` (returns the slot's `Code` when non-null, else
  `ToolTelemetryRecorder.ExtractErrorCode(result)`). ToolError and Orientation use `IsError`. `IsEmptyListAllResult`
  reads `UntypedSuccessData is SymbolListResult` (`Services.Basic.Data`) and its `Symbols.Count`; any other payload type
  or an empty slot uses today's text read.
- Done when: `Build` 0 errors; project `RoslynSentinel.Tests.Server` green with no golden change.
- Defaults: if a typed read and the text read can differ for a case, keep the text read for it and say which.
- Effort: S

### Step 5b - Typed reads in Telemetry and ErrorPolicy

- Done: f1d14d7f3a1c45449a59ef4dd0dbcdce965208fd.
- Files: `ToolTelemetryRecorder.cs`, `ErrorPolicyFilter.cs` (both `RoslynSentinel.Server.Advanced`).
- Depends on: 5a.
- Effect: text-neutral.
- Change: their error-code reads call `ResponseRead.ErrorCode`. The static `InvokeAsync`/`RecordAsync` signatures do not
  change, and `ExtractErrorCode` stays.
- Done when: `Build` 0 errors; filter
  `FullyQualifiedName~ToolTelemetry|FullyQualifiedName~ToolGuidanceTracking|FullyQualifiedName~ErrorPolicy|FullyQualifiedName~ResponseErrorCode`
  green.
- Defaults: as 5a.
- Effort: S

### Step 5c - Read tests

- Done: 3ac84e31b97bc6eece3eb6c76a698f5788fb6043 (no typed/text mismatch; the large case is a marshaller-stored
  `largeResult`, not the filter's offload pointer).
- Files: new `TS/ResponseReadTests.cs`.
- Depends on: 5b.
- Effect: text-neutral.
- Change: the three `ResponseReadTests` rows of the test table. A probe filter registered after
  `AddRoslynSentinelToolsAdvanced` lands innermost (inside `LargeResultOffload`, and `ToolCallContext.Current` is null
  outside `AgentIdentity`), so it captures the `ToolCallContext` object itself; the test then compares its `Response`
  with the text the client receives, including one offloaded result. Refusals are compared by calling
  `BreakerFilters.BuildErrorResult` with a context set. Clear the context in teardown, so no later test reads an old
  envelope.
- Done when: `ResponseReadTests` green.
- Defaults: a mismatch is a finding: report it, do not weaken the assert.
- Effort: S

### Step 6 - Transport and emit stage (may slip to plan 3, Q2)

- Done: 43dfd07d382b70803c85e38bc4f27653bdc69be5 (in full).
- Files: new `Response/ResponseTransport.cs`; `Response/StampStages.cs`; `SRE` (list);
  `TS/ToolTelemetryFilterOrderTests.cs`; `TS/LoopLatchTests.cs`.
- Depends on: 4.
- Effect: text-neutral.
- Change: `public sealed class ResponseTransport` with `HaltInfo? Halt`, `string? StaleReason`,
  `string? StaleRecovery`, `bool StampServerValues`, `int? WorkspaceVersion`, `bool? IsServerBinaryStale`,
  `Func<string?>? TakeLaunchWarning`; `public static ResponseTransport From(IDictionary<string, object?> items)` (one per
  call, created on first use); `public void Apply(CallToolResult result)`. `Apply` writes stale first, then halt (each
  inserts at the front, so halt ends up first) with `WorkspaceStaleStamp.Stamp` and `HaltStamp.Stamp`; then, when
  `StampServerValues` and `TransportStamp.CanStamp(text)`, `TransportStamp.Append`, taking the launch warning only here.
  Each of the three writes keeps its own try/catch with today's debug message. The three stamp stages keep their state
  reads after `next` (and the `ExternalFileDrift` exception) but record into `From(context.Items)` instead of writing.
  A new `ResponseEmit` stage in `StampStages`, placed just after `ToolCallTranscript`, calls `next` and then `Apply`.
  Pins (`ToolTelemetryFilterOrderTests.cs:49, 89, 110`; `LoopLatchTests.cs:357`): the counts become 18 and 19,
  `names[3]` is `ResponseEmit`, `names[4]` is `ToolTelemetry`, `LoopLatch` is at index 8.
- Done when: `Build` 0 errors; project `RoslynSentinel.Tests.Server` green with no golden change.
- Defaults: a golden difference that cannot be removed without changing the design parks this step (Q2 allows the slip);
  revert it and continue with Step 7.
- Effort: M

### Step 6t - Transport tests

- Done: 18335ac2ea57db1fb765854cc838638dc23fd2cc.
- Files: new `TS/ResponseTransportTests.cs`.
- Depends on: 6.
- Effect: text-neutral.
- Change: the four `ResponseTransportTests` rows of the test table.
- Done when: `ResponseTransportTests` green.
- Defaults: assert on parsed keys and their order, not on whole strings.
- Effort: S

### Step 7 - Slot on the tasks-extension path

- Done: beaeaba79912907fa45056bc2859efaf380199e7 (outcome: slot set; uses `CallToolAsTaskAsync` plus polling).
- Files: new `TS/TasksResponseSlotTests.cs`.
- Depends on: 4.
- Effect: text-neutral.
- Change: reuse the setup of `TS/McpTasksHarnessTests.cs` (support in
  `RoslynSentinel.Tests/Support/McpTasksHarnessTestSupport.cs`); call `AnalyzerRules` with `CallToolWithPollingAsync`
  and capture `ToolCallContext.Current?.Response` in a probe filter added after `AddRoslynSentinelToolsAdvanced`.
- Done when: the test passes, or records that the slot is empty on this path.
- Outcome classes: slot set (expected); slot empty (the text fallback covers it: assert that, leave a `// TODO:`, add an
  INBOX line).
- Defaults: no production change in this step.
- Effort: S

### Step 8 - Docs and close

- Files: `docs/current/references/reference_tool_response_pipeline.md`, `reference_architecture_map.md`,
  `docs/current/proposals/closed/proposal_typed_response_pipeline_wire_writer.md`,
  `docs/current/proposals/proposal_result_envelope_ownership_and_flat_wire.md`,
  `docs/current/references/reference_file_watcher_and_drift_detection.md` (line 79, old `AddDriftFilter` location), the
  `TODO.md` lines that say the writer
  moves outermost (commit only this plan's lines if another session has it dirty), this plan.
- Depends on: 1-7.
- Effect: docs.
- Change: describe the stage list, the transport and the typed reads; move this plan to `closed/`.
- Done when: no doc says the filters are registered one by one; `Status: IMPLEMENTED` with hashes.
- Defaults: docs only.
- Effort: S

## Test table

| Test (class.method) | Behaviour | Fixture | Asserts |
|---|---|---|---|
| `WireGoldenTests.Responses_MatchTheGoldens` (existing, more goldens) | Steps 3-6 change no bytes; Step 2 adds refusal stamps | `WireGoldenRig` | byte equality |
| `ResponsePipelineTests.Compose_RunsStagesInListOrder` (new) | composition | synthetic stages | call order |
| `ToolTelemetryFilterOrderTests`, `LoopLatchTests` order pins (updated) | one SDK filter; stage order; optional stages | as today | stage names |
| `ResponseReadTests.TypedRead_EqualsTextRead_ForReachedToolCalls` (new) | typed reads match the body | real host, probe filter | failure flag, code |
| `ResponseReadTests.TypedRead_EqualsTextRead_ForRefusals` (new) | refusals | direct call | failure flag, code |
| `ResponseReadTests.EmptySlot_ReadsText` (new) | Q6 fallback | direct call | failure flag, code |
| `ResponseTransportTests.Apply_HaltAndStale_WritesHaltFirst` (new) | emit order | direct call | key order |
| `ResponseTransportTests.Apply_KeyAlreadyInBody_IsNotStampedAgain` (new) | skip keys | direct call | single key |
| `ResponseTransportTests.Apply_NonJsonBody_IsWrappedThenServerStamped` (new) | wrapping | direct call | `message`, stamps, server keys |
| `ResponseTransportTests.Apply_ServerValuesOnly_KeepsOriginalText` (new) | splice, no reparse | direct call | prefix unchanged |
| `TasksResponseSlotTests.TaskRun_StagesSeeTheEnvelope` (new) | tasks path | in-process tasks call | slot set |

No eval: wire changes are accepted without eval parity.

## Design review (items 1-7)

1 named types: pass. 2 one definition: pass (one stage list, one read helper, one writer of stamps). 3 reuse: pass (SDK
delegate, static stamp functions, `WireGoldenRig`, tasks harness). 4 layering and size: pass (`Server.Advanced` only;
`SRE` shrinks by about 700 lines). 5 blast radius: one registration site; static seams keep their signatures. Performance: one extra pass-through stage per call; the same
number of parses as today.
6 structured information: pass. 7 simplicity: simpler would be typed reads only, which the owner declined (Q2).

## Wire changes for owner review

One line per change: commit, what differs on the wire, which calls, why it was needed, golden files touched.

- bacbc804 (plan 1, D35): error responses, returned or thrown, whose engine facts render to hints (marshaller not Off):
  `errorData.message` loses the appended "Next: ..." sentences and a top-level `hints` array `{kind,text,tool,arguments}`
  appears. Success and payload-only failures are unchanged. Why: next calls are structured. Golden:
  `Resources/Golden/wire/A.Thrown.RenderFactProbe.txt`.
- a2b6c511 (Step 2): latch and argument-validation refusals gain `isSessionHalted`, `sessionHaltKind`,
  `sessionHaltReason`, `sessionHaltRecovery` while the session is halted, and `workspaceStale`, `workspaceStaleReason`,
  `workspaceStaleRecovery` while a reload has failed. Added keys only. Why: owner Q3. Goldens in
  `Resources/Golden/wire/`: `Halt.ArgValidation`, `Halt.latchSearch3`, `Stale.ArgValidation`, `Stale.latch3`.

## Out of scope

- Plan 3: JSON-tree phase, shape transforms, `--wire-shape`, client wire reader.
- Latch typed reads (Q7).

## Risks and open decisions

- Unverified, unlikely: a tool that serializes an inner envelope and then returns a non-envelope result would leave a
  wrong slot for Step 5. If one shows up, read text for that tool and leave a `// TODO:`.
- Marshaller Off and HTTP are untested (Q9).
