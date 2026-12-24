# Plan: Result envelope step 1 - envelope contract, pipeline core and ownership prep (roadmap Phase 4.1e)

**Status:** SUPERSEDED 2026-12-06. Never finished, nothing built: the step order it belongs to (D50) was replaced by D60 of the result envelope proposal. Still used: the golden capture design (Q8, Q9) for step 0 there, and the Q2, Q7, Q10, Q14 and Q19 results if step 8 takes up the typed pipeline.

## Problem

Step 1 of the seven-step order D50 shared by [proposal_result_envelope_ownership_and_flat_wire.md](../../proposals/proposal_result_envelope_ownership_and_flat_wire.md)
(ownership, D1-D59) and [proposal_typed_response_pipeline_wire_writer.md](../../proposals/closed/proposal_typed_response_pipeline_wire_writer.md)
(typed pipeline and writer). The envelope has two slots and set-by-hand transport fields; filters and body producers
serialize and re-parse JSON; the three plain-text refusals have no code. Step 1 builds the envelope contract and the
pipeline core with `NestedWriter` reproducing today's bytes, plus the ownership prep (factories, constants, collapse,
rename). Intake (owner, 2026-12-06): step 1, one plan.

Goal: Build green, test baseline 0 failures, `NestedWriter` output byte-equal to goldens recorded from the pre-change
code except the three D52 refusal bodies, per-call overhead measured, holder-flow on the Tasks extension path probed.

Non-goals (later steps): central `workspaceVersion` and typed filter stages (2), payload-wins and status rules (3),
node phase, marshaller and paging (4), Build/RunTest DTOs (5), `data` swap (6), 955-site migration to `Ok`/`Fail` (7),
latch and breaker behaviour (D8).

## Decision

Log (dated entries; one per settled question):

- 2026-12-06, Q-scope (owner): step 1 only, as one plan (pipeline share L + ownership share M together).
- 2026-12-06, Q7 (investigation, explore-tier2): `StageContext` carries tool name, the live `Params.Arguments`
  dictionary (same instance, mutated in place by AgentIdentity and ArgumentValidation), `IServiceProvider`
  (`context.Server.Services`), the handler `CancellationToken`, a mutable result and the static `ToolCallContext`.
  No filter reads `MatchedPrimitive`, `User`, `Items`, `JsonRpcRequest` or a session id. Only `ArgumentValidation`
  needs more (`ToolArgumentValidator` takes `McpServer`: `ServerOptions.ToolCollection` at `:39, :361`, `Services`
  at `:1030`); a narrow tool-collection lookup replaces it, otherwise `StageContext` carries `McpServer`
  (implementer default: narrow lookup). Text-dependent today (insert or rewrite body keys): Echo, HaltStamp,
  WorkspaceStaleStamp, WirePathRelativize, LargeResultOffload; Transcript records final text; Telemetry, LoopLatch,
  ErrorPolicy, ToolError, OrientationBreaker (`ListAll` branch) read code, message or `isError` from text. Scopes that
  must be opened around the right sub-range: `OversizeUnitSignal`/`InlineBudgetSignal` (offload), `NearMissRecorder.Begin`,
  telemetry's `ServerActivityTracker`/`ToolGuidanceCollector`. Exception contract: Telemetry and Transcript record and
  rethrow; WorkspaceNotLoaded catches all except client-abort `OperationCanceledException`. Final key order today: echo
  (`toolCall`, `ReplaceSnippetLimits`), halt (4), stale (3), `solutionRoot`, then body keys.
- 2026-12-06, Q14 (investigation, explore-tier2): 27 production literals of the core keys in 20 files (3 are the constant
  definitions at `LargeResultHelper.cs:32,35,38`, 3 are private duplicates in `ResultPager`/`SequencePager`/
  `ResidualMentionSummarizer`); 17 bare-literal sites in `Common`, `Server.Advanced`, `Tools.*` and `AgentLoop` (list in the
  investigation report; re-derive in the step with `Search`). `workspaceVersion`, `findings`, `hints` are never literals.
  `MigrationErrorCode` has 3 constants identical to `ToolErrorCode` (`SolutionNotLoaded`, `InvalidArgument`, `Exception`);
  22 production uses (`AsyncifyTools` 18, `CommentingTools` 4) plus 8 test uses. Literal codes outside `ToolErrorCode`:
  `WorkspaceReadNavigationService.cs:127,237,326,405,501`, `WorkspaceFileEditService.cs:373,409,755,768`,
  `WorkspaceProjectManagementService.cs:227,241,259` (assignments); comparisons in `EditEffectEvidence.cs:38,44`,
  `NotFoundEvidence.cs:65`, `ErrorPolicyClassifier.cs:31,36`. `UnknownError` is not in production. Readers of `"Unknown"`:
  `ToolTelemetry.cs:128`, `ToolTelemetryRecorder.cs:112` (feeds `errorsByCode`, the loop-latch "way" key via
  `LoopLatchFilter.cs:84`, and `ErrorPolicyFilter.cs:122`, where `"Unknown"` and `"UnknownError"` behave alike); one test
  asserts it (`ToolTelemetryTests.cs:67`); `scripts/Get-TelemetryRollup.ps1:150,256-257` has no special case, so a value
  change splits one bucket across the version boundary in persisted `server-telemetry_*.json` files.
- 2026-12-06, Q2 (probe, scratch worktree, tests `EnvelopeProbeQ2HolderFlowTests.Plain`/`.Tasks`, files under
  `<scratch>\plan_design_envelope_step1\`): a holder and `ToolCallContext` set by an outermost async filter before `next`
  are visible to the tool body and to the marshal hook, and the tool's and hook's writes are visible to that filter after
  `next`, on the plain path AND the Tasks path (`CallToolPolling`, `IsTask=True`). The pitfall reproduces on both paths: a
  holder created inside an inner filter (async or not) is null in the outer filter after `next`. So the host filter
  must create the holder before `next` and `AgentIdentityCapture.Enter` must fill it (proposal premise verified).
- 2026-12-06, Q8 (probe, `EnvelopeProbeQ8GoldenCaptureTests.Capture`, two processes, 5 fixture tools through the real 16-filter
  pipeline and real marshaller on the paired-pipe rig): a golden capture is viable, about 120 lines of harness
  (`CaptureAsync` 65 lines, five fixture tools about 52). Deterministic across runs and processes for success, error,
  thrown, foreign string, stale and halt cases. Must be pinned or normalized: `Program.isFreshStartup` (first echoed
  response gets an extra `ReplaceSnippetLimits` block, then flips), `toolCallId` (`Guid`, no seam: echo off via
  `new ToolCallEchoSettings(false)` or regex), offload file name and `resultId`
  (`largeresult_<yyyyMMddTHHmmssZ>_<guid32>.json`: regex `\d{8}T\d{6}Z` and guid32), the fake `SolutionPath` (absolute path
  appears in `largeResult.filePath`). Marshaller, error-policy and wire-path options are environment-driven: the harness
  sets or asserts them. Serializer options show in the bytes: `NullOmittingSdkOptions` (exception mapping, plain
  `BuildErrorResult`) escapes `'` as `'`; `WireSerializerOptions` (marshaller) does not; the echo, halt and stale
  stamps re-parse and re-write with `SharedJsonOptions.Compact` (relaxed), so a thrown-exception body shows `'` only
  when no stamp ran. A byte-equal `NestedWriter` must reproduce this per path, so goldens cover echo-off and echo-on forms.
  Precedent: `ToolResultMarshallerPassthroughTests.CallFixturesAsync`. Not covered: error policy, loop latch, near-miss,
  real tools. Side effect: the probe agent enabled the `GitRemote` toolset on this session's server and ran
  `dotnet build/test` on the scratch worktree through `DeliberateHookBypass` (the MCP Build/RunTest are bound to the main
  solution); worktree and branch removed.
- 2026-12-06, Q3+Q4 (owner, row 1 "writer at today's position"): step 1 builds one host SDK filter with an ordered
  stage list (`StageContext`, `StageNext`); every existing filter becomes a stage that runs its current lambda unchanged
  on the text result (the 16 fixed plus 2 optional, same order and optional-insertion rules); the marshal hook calls
  `IWireShapeWriter`/`NestedWriter` after the existing marshaller; producers that serialize bodies today
  (`BuildErrorResult`, `CallToolFailureHandler.ToFailureResult`, breaker bodies) create envelopes and call the same
  writer. Left out: writer-last, typed stamps and typed stages (steps 2 and 4). Consequence: the pipeline proposal's
  "writer serializes last" and "all producers store envelopes" hold from step 2 on; a plan step amends the pipeline
  proposal (dated Decision entry and a note on its "Order" rows 2 and 4: the order of stamps, offload and writer is
  settled in the step-2 plan). Why: stamps, offload and relativize edit the serialized text, so a byte-neutral
  writer-last needs them typed first (Q7 table, Q8 probe).
- 2026-12-06, Q5 (owner, A): only results that pass through the registered marshaller go through `NestedWriter`;
  strings, foreign `CallToolResult`, untyped tools and marshaller mode `off` keep today's SDK path and bytes;
  `passthrough` is the same serialization call as `NestedWriter`.
- 2026-12-06, Q6 (owner, C "simplest version"): step 1 has no holder, no `Transport` record, no envelope parking and no
  `AgentIdentityCapture.Enter` change; they move to the step-2 plan (checklist item 7: nothing reads them before step 2).
  Q2's probe result stays on record as the verified premise for that plan.
- 2026-12-06, Q9 (owner, A): committed goldens plus an equivalence test. First slice: a capture harness (the Q8 rig:
  paired pipes, real 16-filter pipeline, real marshaller, `FakeWorkspaceManager`) records about 14 cases from the
  pre-change code into `RoslynSentinel.Tests.Server/Resources/Golden/wire/` with normalization (tool-call id, guid32,
  `\d{8}T\d{6}Z`, solution path) and pinned statics (`Program.isFreshStartup` false, echo on and off, marshaller `On`,
  error policy `Off`, `WirePathOptions` asserted); new `WriterEquivalenceTests` compares. Cases: success, error with
  apostrophe, thrown exception, large result (paged and offloaded), foreign string, stale, halt (echo on/off where it
  matters), the three D52 refusals and the configuration-halt body. D52 refusal goldens and the Q19 cases are marked
  "expected diff" and rewritten in their own slices. Error policy, latch, near-miss are not covered (stages run
  unchanged).
- 2026-12-06, Q10 (owner, A): step 1 records a baseline timing with the Q8 rig before any code change (median per
  fixture case, scratch file cited in the plan) and checks "after" in a plan step; the threshold comes from a noise probe
  (run 2026-12-06, result below). Step 2 repeats the comparison after typed stages.
- 2026-12-06, Q10 noise probe (probe, scratch worktree, `EnvelopeProbeQ10TimingTests`, Debug build, Q8 rig, 200
  warm-up + 1000 timed calls per tool, 5 blocks x 3 processes, files `q10_proc{1,2,3}.csv` under
  `<scratch>\plan_design_envelope_step1\`): fixed cost per call about 690 us (pipe + JSON-RPC + client). Medians
  (us): `GoldenOk` about 720-800, `GoldenError` 690-820, `GoldenThrow` 980-1090, `GoldenString` 670-750,
  `GoldenMedium` (20 KB inline, needs `[InlineBudget(Whole)]`) 1510-1670. Block 1 of every process is a cold outlier
  (1.3-1.7 ms for Ok/Error/Throw; warm-up calls did not remove it): ratio max/min 2.46 over all 15 blocks, 1.11-1.19 over
  blocks 2-5; process-to-process spread of block 2-5 medians 2.4-8.6%; medians drift down 5-10% within a process;
  p99 is 1.3-2.5x the median. Rule for the plan: discard block 1 of every process (or one priming block);
  single-block comparison `median_after <= median_before * 1.30`; median of >= 3 blocks per side
  `<= * 1.15`; plus an absolute floor: the increase must also exceed 250 us per call. Limit: a change under about 5%
  (tens of us) is invisible in this rig; a finer check needs an in-process stage microbenchmark (not built; the plan
  does not claim to detect it).
- 2026-12-06, Q19 (owner, B): one relaxed profile. `BuildErrorResult` (`BreakerFilters.cs:34`) and
  `CallToolFailureHandler.ToFailureResult` (`:91`) move from `NullOmittingSdkOptions` to the relaxed
  `WireSerializerOptions`; listed wire diff: unstamped exception, failure and refusal bodies carry `'`, `<`, `>`, `&` and
  non-ASCII literally instead of `\uXXXX`. Evidence: only these two producers use the escaping options for bodies; no
  test pins the escaped form for them (Search 2026-12-06: `ResultOverrideTests.cs:154,183`, `ToolCallEchoFilterTests.cs:561-562` are
  fixtures or test the relaxed encoder, `GitCommitSeamParityTests.cs:1001` asserts on its own Json -
  the plan's slice re-checks it, `SentinelToolFactoryParityTests.cs:159` pins the SDK default separately).
- 2026-12-06, Q1 (investigation): peer d4 (tab "Plan-design roadmap phase 4.1e", author of the proposals) holds no uncommitted files or state on step 1; the proposals are committed (24a11a2c). No overlap with it.

## Execution rules

Run mode: <to be decided>.

## Steps

<!-- written in phase 7 -->

## Out of scope

Everything in the non-goals above.

## Risks and open decisions

Inventory (phase 3, 2026-12-06; numbers fixed for the session; Q1 settled above). Class: OD owner decision, INV
investigation, PRB probe, DEF implementer default.

Group A (pipeline carrier; upstream of the rest):
- Q2 SETTLED (see Decision log).
- Q3, Q4, Q5 SETTLED (Decision log, Group A, 2026-12-06). Q6 SETTLED: no holder in step 1 (moves to the step-2 plan).
- Q9, Q10, Q19 SETTLED (Decision log; Q10 threshold from the noise probe).
- Q21 OD (new): code for the orientation-breaker refusal (candidates `PreconditionNotMet`, `TargetIneligible`, new). Q11 now covers only the unrecoverable-breaker refusal (`SessionHalted`, new constant); argument validation is `InvalidArgument` (D29).
- Q20 DEF (new): `ISentinelResult` in step 1 = renamed `IFindingsEnvelope` plus `object? Data` and `ResultError? Error` for the writer; no `Transport`, no holder, no `WithTransport`; `Findings` stays until step 4.
- Q7 SETTLED (see Decision log).
Group B (byte-equality and measurement):
- Q8 SETTLED (see Decision log): capture is viable.
- Q9 OD: golden scope and form once Q8 is known: which producers, committed where; plus the order of echo/halt/stale/solutionRoot keys `NestedWriter` must copy (`ToolCallEcho.cs:110,123,139`).
- Q10 OD: per-call overhead measurement: workload, how, threshold (pipeline proposal "Tests" last paragraph).
Group C (ownership prep):
- Q11 OD: code and behaviour for the three D52 refusals (candidates `SessionHalted`, `TargetIneligible`, `PreconditionNotMet`, `ConfigurationInvalid`, `InvalidArgument`); telemetry/latch key moves from "Unknown" (touches D8).
- Q12 OD: `ToolTelemetry.UnknownErrorCode` value `"Unknown"` -> `"UnknownError"` changes a persisted bucket key; confirm or keep the value.
- Q13 OD: scope of the literal-code replacement: the five named codes only, or every occurrence (also `EditEffectEvidence`, `ErrorPolicyClassifier`, `NotFoundEvidence`, `WorkspaceFileEditService`, `WorkspaceReadNavigationService`); and `MigrationErrorCode` duplicates.
- Q14 SETTLED (see Decision log).
- Q15 DEF: names and placement: `ISentinelResult`, `Transport` (`HostTransport` exists in `Common.Configuration`), `Ok`/`Fail`, `IWireShapeWriter`/`NestedWriter` in Rendering; new `Common` files in a family folder (`CommonFamilyNamespaceRatchetTests`); reuse `HaltInfo`.
- Q16 DEF: D6/D37 sweep ratchet format (new baseline file or key format; model `OperationResultFactsTests.cs:38-74`).
- Q17 DEF: filter-order pins (`ToolTelemetryFilterOrderTests`, `LoopLatchTests:354`, `NearMissRecordTests:136`, `ErrorPolicyFilterTests:384`) move to one stage list; `registered.Count == names.Count` replaced.
- Q18 DEF: `nameof(...SuccessData)`/`Paging` anchors at `ToolResultMarshaller.cs:193,576` handled by hand at the collapse.
