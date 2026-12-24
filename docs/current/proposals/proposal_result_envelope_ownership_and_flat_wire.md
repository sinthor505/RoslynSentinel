# Result envelope: one payload, centrally owned fields, one isError rule, a single data slot at the end

**Status:** APPROVED 2026-12-06; Q72 settled the same day (D60, D61). Field ownership and one `isError` rule, built as small steps that each fix one issue (section 5, D60). The single `data` slot (D44) and [proposal_typed_response_pipeline_wire_writer.md](closed/proposal_typed_response_pipeline_wire_writer.md) (D47) are parked until step 8. Steps 0 and 1 implemented 2026-12-06: [plan_result_envelope_goldens_and_failures_as_success.md](../plans/closed/plan_result_envelope_goldens_and_failures_as_success.md). Steps 2-4 implemented 2026-12-07: [plan_result_envelope_stamp_wrapper_refusals.md](../plans/closed/plan_result_envelope_stamp_wrapper_refusals.md) (row 2 of section 5 was built as one outer call filter; item 75 is settled; the wrapper is in the new `Tools.Core` project). Step 5 implemented 2026-12-07 (RunTest's status included, ahead of Phase 4.2b): [plan_result_envelope_status_rules.md](../plans/closed/plan_result_envelope_status_rules.md). Roadmap Phase 4.1e. Step 6 is split in two; plan 1 (paging and count fields) implemented 2026-12-08: [plan_result_envelope_paging_and_counts.md](../plans/closed/plan_result_envelope_paging_and_counts.md). Plan 2 (`statusMessage`, `warningDetails`, `findings`) implemented 2026-12-08: [plan_result_envelope_status_message_warnings_findings.md](../plans/closed/plan_result_envelope_status_message_warnings_findings.md); it replaced D15, D17 and D20 for these fields (item 76). Phase 4.2b (Build and RunTest return one slot) implemented 2026-12-12: [plan_build_runtest_result_dtos.md](../plans/closed/plan_build_runtest_result_dtos.md). Step 7 implemented 2026-12-13: [plan_services_return_dtos.md](../plans/closed/plan_services_return_dtos.md). Step 8 plan 1 (cleanups, `WireKeys`, response slot, D35) implemented 2026-12-13: [plan_result_envelope_step8.md](../plans/closed/plan_result_envelope_step8.md). Step 8 plan 2 (typed stages: one call-tool filter, serialization stays inside the tool invocation, one emit stage writes the recorded stamps) implemented 2026-12-13: `plan_result_envelope_step8_typed_stages.md`. Step 8 plan 3 (opt-in single-`data` wire shape and its client reader) implemented 2026-12-14: [plan_result_envelope_step8_wire_shapes.md](../plans/closed/plan_result_envelope_step8_wire_shapes.md).

**Part of:** [plan_roadmap_layering_and_project_splits.md](../plans/plan_roadmap_layering_and_project_splits.md), Phase 4.1e.

## Progress

Phase 4.1e of the layering roadmap; the steps are those of section 5.

| Item | State | Effort |
| --- | --- | --- |
| Phase 4.1e steps 0-4: goldens, failures reported as success, `workspaceVersion` owner, layering pilot, refusals | done 2026-12-07 | S each |
| Phase 4.1e step 5: one `isError` rule (its Build/RunTest DTO part is Phase 4.2b) | done 2026-12-07 | M |
| Phase 4.1e step 6 plan 1: paging and count fields | done 2026-12-08 | L |
| Phase 4.1e step 6 plan 2: `statusMessage`, `warningDetails`, `findings` | done 2026-12-08 | L |
| Phase 4.1e step 7: services return DTOs ([plan](../plans/closed/plan_services_return_dtos.md)) | done 2026-12-13 | L |
| Phase 4.1e step 8: decide the single `data` slot and typed pipeline | decided 2026-12-13 (response module of pluggable filters; `data` slot becomes a later trial shape); plan 1 done 2026-12-13 ([plan](../plans/closed/plan_result_envelope_step8.md)); plan 2 (typed stages; serialization not moved) done 2026-12-13; plan 3 (opt-in single-`data` wire shape, `--wire-shape`, client reader) done 2026-12-14 ([plan](../plans/closed/plan_result_envelope_step8_wire_shapes.md)) | L |

## Motivation

Source: roadmap [plan_roadmap_layering_and_project_splits.md](../plans/plan_roadmap_layering_and_project_splits.md), Phase 4.1e,
the 2026-12-04 Decision entry and Appendix D rows owned by 4.1e (investigation by the session that wrote them, commit fa6e43fa).

`SentinelCallToolResult` predates most of the server's current design. It has two high-level slots (`successData`,
`errorData`) and a set of envelope fields that mix domain facts (outcome, counts, findings) with transport facts (paging,
`workspaceVersion`, hints, warnings). Effects (grounding 2026-12-05, see "Grounding"):

- Build and RunTest set both slots (`WorkspaceBuildTestService.cs:481`, `:557`); the doc comments say exactly one is set
  (`SentinelCallToolResult.cs:275`; `:391` also has the polarity inverted).
- The same situation gets a different status: a failed build is `isError:true`, a failed test run `isError:false` (`:577`),
  although the payload's own `TestRunResult.IsError` is already true for `TestsFailed` (`TestRunEngine.cs:76`).
- Payload and envelope disagree in seven places (Appendix D, all re-verified).
- Transport fields are set by hand in each tool: 24 `workspaceVersion` stamps (all in Services.Basic), 13 `hasMoreData`,
  31 `totalRecords` lines (one is the `LargeResultInfo` constructor) with three meanings (row count, total before a cap, a domain count such as RunTest's failed count).
- One fact repeated in several fields (Search: `totalRecords`, `listSummary.totalCount`, `statusMessage`, `warningDetails`).

Root cause (owner, 2026-12-05): the envelope allows mixed high-level slots; success and failure detail belong in the
domain DTO, and the envelope should be agnostic of it.

Goal: decide which layer owns every envelope field, a single rule for `isError`, and the end wire shape (D44: one `data`
slot; the file name keeps the earlier "flat wire" working title). How the wire is produced (typed stages and one swappable
writer) is the typed response pipeline proposal (D47). The end shape and that proposal were parked until step 8 (D60); see Progress for what step 8 decided. Non-goals:
success-versus-error union types; numeric error codes; the Build/RunTest DTO rework itself (Phase 4.2b, which follows the
rule set here); moving the envelope family out of `Common` (hub sweep, Phase 6); hint rendering (Phase 4.1r, done); Git
error-code renames (agreed with the 4.1c session). Output of this session: this proposal, APPROVED; the plan(s) are written
in later `plan-design` sessions.

## Decision

Dated entries; later entries do not override earlier ones unless they say so.

- **2026-12-05, D1: `isError` = the operation's goal was not met (owner).** `isError:true` when the operation did not reach
  what it exists to do (a build with compile errors; a test run with failures). `isError:false` when the goal was met,
  including a partial outcome the operation's contract allows (a batch edit with 3 of 5 items applied, with hints for the
  rest) and an expected cut (paging, truncation: nothing to retry or correct). The DTO carries the sub-categories; the
  envelope does not interpret them.
- **2026-12-05, D2: one payload, no success/error slots (owner).** The envelope carries one domain payload plus
  transport fields; success and failure detail live in the payload DTO. Consequence: a tool's result type does not depend
  on success (Build always returns its build DTO), so no union and no second slot is needed. Reaffirms the roadmap's
  2026-12-04 entry: no success-versus-error union.
- **2026-12-05, D3: output is this proposal only (owner).** The implementation plan(s) are written from it in a later session.
- **2026-12-05, D4 (Q1): `PartialFailure` becomes `PartialSuccess`, a non-error status (owner).** Some items written and
  some failed: `PartialSuccess`, `isError:false`, per-item failures as a typed list on the payload with hints. Nothing
  written: `Failed`, `isError:true`. Evidence: Q21 (only the Asyncify family and `tagTestCategories` are best-effort;
  Asyncify reports `isError:false` even when every item failed). Corrects D1's example: batch edits are atomic, so a failed
  batch edit is `isError:true`; the partial example is an Asyncify batch where some methods converted.
- **2026-12-05, D5 (part of Q14): the envelope `findings` slot goes (owner).** Findings belong to the payload. Still open
  (Q14): where the server's own not-found evidence notes go.
- **2026-12-05, owner direction on collisions (feeds Q7, Q13, Q16; not yet a decision):** `ComprehensiveHealthReport.hasMoreData`
  likely removed; `AppliedChangeSummary.workspaceVersion` possibly `[JsonIgnore]`; `EnvelopePageResult.hasMoreData` and
  `.nextOffset` possibly `[JsonIgnore]`. RunTest under D1 can be argued both ways (pre-existing failures unrelated to the
  call versus a red state the model must not overlook): Q25.
- **2026-12-05, D6 (Q2 A): `isError` is derived at emission from the payload (owner).** `isError = payload is
  IOperationResult r ? r.IsError : the tool's flag`; tools with an `IOperationResult` payload stop setting the flag; on
  disagreement the payload wins and a debug line is written; a sweep test catches disagreements during the migration.
  The 665 `<object>` payloads keep the tool's flag as a fallback. Why `IOperationResult` has `IsError` (owner): engine
  results pass through the layers without anyone re-deriving or inferring the outcome, which was an earlier source of mistakes.
- **2026-12-05, D7 (Q3 A): top-level `errorCode` plus one central code classification (owner).** Every `isError:true`
  carries `errorCode` at the top level; one server-side classification `ToolErrorCode -> ErrorClass` (goal not met, caller
  input, environment, internal), declared once, is what consumers use; the harness's `ToolErrorClass` mirror can then go.
  The status-on-the-wire proposal is closed in favour of `errorCode` (settles that part of Q20). Owner lean recorded for
  Q27: a query with no hits is a valid answer and `isError:false`; thrashing detection belongs to the breaker/latch overhaul.
- **2026-12-05, D8 (Q4 A): no loop-latch or breaker changes in 4.1e (owner).** A repeated red RunTest with no change in
  between is a real loop, as red Build is today. The latch and orientation breaker get their own review and redesign
  (owner idea: a clean self-contained module plugged into the call filter, not integrated into deeper layers); INBOX line
  2026-12-05.
- **2026-12-05, D9 (Q25 A): any Build or RunTest failure is `isError:true` (owner).** An unambiguous signal that something
  is wrong, and it parses clearly from transcripts. Acknowledged trade-off: a red build cannot continue while red tests can,
  and there is no evidence yet on how either choice affects model behaviour. Pre-existing versus new failures would need a
  baseline; out of scope.
- **2026-12-05, D10 (Q5 A): payload or error, exactly one, by construction (owner).** The envelope holds `Payload` (T) or
  `Error` (`ResultError`), enforced by a private constructor, `Ok(T)`/`Fail(ResultError)` factories and implicit
  conversions. `ResultError` is only for failures with no domain object; domain failures live in the payload. The wire
  cannot tell the two apart. Typed exceptions only (Q5 option B) stays possible later and gets easier: `Fail(...)` is one
  searchable migration list, and a returned error and a thrown one produce the same wire, so each conversion is wire-neutral.
- **2026-12-05, D11 (Q6 B): every payload is a JSON object (owner).** Known list and string payloads (about 24 typed sites,
  8 anonymous objects) get named DTOs. The `<object>` sites cannot be checked statically, so the runtime guard of D12 is the
  fallback for a non-object payload that still reaches the writer. Unions (when C# 15 is available) would let multi-shape
  `<object>` sites be typed, which turns this guard into a compile-time or reflection check; they are not needed for the
  wrapping itself.
- **2026-12-05, D12 (Q7 A): reserved names, sweep test, nest-on-collision guard (owner).** One definition of the reserved
  set (derived from the envelope's serialized transport names plus the stamp keys); a reflection sweep over payload types
  reachable from tool returns fails on a collision; at run time a colliding or non-object payload is not merged but nested
  under one fixed key, with a debug line and a telemetry counter. Existing collisions are fixed in an early slice.
- **2026-12-05, D13 (Q8 row 1, settles Q9): one outermost flatten filter, nested inside (owner).** The flattening function
  lives in `RoslynSentinel.Rendering`, registered as the outermost call filter in Server.Advanced. Everything inside the
  pipeline stays nested (marshaller, pagers, `Detach`, stored files, `CallToolFailureHandler`, filter-built bodies, latch,
  telemetry and error-policy filters). `GetLargeResult` accepts flat path aliases. Owner preference for later: row 3 (flat
  everywhere, eliminating the two-slot shape internally too), as a follow-up after this lands.
- **2026-12-05, D14 (Q26 A): `ReadEnvelope` stays domain, member renamed (owner).** The payload member `envelope` becomes
  `readScope` at the flip; a marshaller cut is reported only by transport fields plus the cut warning.
- **2026-12-05, D15 (Q27 A, settles the rest of Q14): queries versus named-target lookups (owner).** A query ("what matches
  X?": Search in every mode, QuerySymbolRelationships, ListAll) with zero hits is `isError:false`; `Search` symbol mode
  changes to match. A lookup of one named target that must exist (GetMethodSource, ReadFile, GetFileOutline, InspectSymbol,
  LocateSymbol, Member view) that does not exist is `isError:true`. Not-found and zero-hit evidence notes become `hints`.
  `MethodNotFound` and `FileNotFound` join the D7 classification as caller input.
- **2026-12-05, D16 (Q10 A): ownership of the uncontested fields (owner).** `isError` derived at emission (D6);
  `errorCode` domain, surfaced at the top level (D7); `message`/`detail`/`structuredDetail` domain, error-only
  (`ResultError`, D10); `hints` transport, Rendering from facts; `largeResult` transport, marshaller;
  `isServerBinaryStale` and `launchWarning` transport, taken at send time at the emission point (fixes the one-shot
  `TakeEnvelopeWarning` defect); halt and stale stamps unchanged; `findings` removed (D5).
- **2026-12-05, D17 (Q11 A): `statusMessage` leaves the envelope (owner).** Caveats become facts rendered as Caveat hints;
  text that repeats structured fields is dropped; migrated in slices.
- **2026-12-05, D18 (Q12 A): `totalRecords` and `listSummary` leave the envelope (owner).** Counts are domain data in the
  payload, through one shared "returned N of M" DTO; a marshaller cut reports its own numbers inside `largeResult`. The
  offload filter and orientation breaker read the shared DTO instead.
- **2026-12-05, D19 (Q13 A): `hasMoreData`/`nextOffset` stay as the one paging channel, centrally set (owner).** Paging
  payloads implement one `IPagedResult` (`HasMore`, `NextOffset`, `[JsonIgnore]`); the emission point copies them up; a
  marshaller cut also sets them and wins; written only when there is more (resolves TODO.md:47). The 13 hand-set sites
  move into the payloads.
- **2026-12-05, D20 (Q15 A): `warningDetails` leaves the envelope; one warning channel, `hints` (owner).** Free-text
  caveats become facts rendered as Caveat hints; the marshaller's cut and offload warnings become Caveat hints it adds.
  Owner caveat: domain warning lists on DTOs (for example compiler warnings on the build result, warnings on test results)
  are domain data and stay in the payload; they do not become Caveat hints.
- **2026-12-05, D21 (Q16 A): `workspaceVersion` stamped centrally on every response (owner).** The outermost emission
  point reads `IWorkspaceManager.WorkspaceVersion` after the call, including thrown failures; the 24 hand stamps go;
  `AppliedChangeSummary.workspaceVersion` becomes `[JsonIgnore]`. About 25 characters per response; the response-size
  tests are re-checked in the step that adds it.
- **2026-12-05, D22 (Q17 A): rollout through a server option and dual-shape readers (owner).** `ROSLYNSENTINEL_WIRE_SHAPE`
  (`nested`/`flat`, `StartupSetting`, Live, default `nested`, modelled on `ResultMarshallerOptions`); out-of-process readers
  accept both shapes first; eval comparison; flip the default; remove `nested` in a later slice.
- **2026-12-05, D23 (Q18 A): rename `SuccessData`/`ErrorData` to `Payload`/`Error`, JSON keys pinned (owner).** One
  `RenameSymbol` each; `[JsonPropertyName("successData")]`/`[JsonPropertyName("errorData")]` keep the nested form and
  today's wire unchanged until the row-3 follow-up removes the pins.
- **2026-12-05, D24 (Q20 A): fold-in docs (owner).** Throw-typed proposal: status note that section 6 is superseded by
  D2/D10 and its `PartialFailure` decision by D4. Field-promotion proposal: closed, superseded by this proposal. Union
  proposal: status note, scope narrowed to multi-shape success payloads (D2), later benefit for D11. Workspace-changed flag:
  stays separate, status note to re-derive its partial row against D1/D4 and that D21 gives it a central stamping point.
  Status-on-the-wire proposal: closed in favour of `errorCode` (D7).
- **2026-12-05, D25 (Q23 A, Q24 A): four plans and a decision rule for the eval (owner).** P1 enabling (no wire effect),
  P2 status rules, Phase 4.2b (Build/RunTest, after P1), P3 field ownership (additive on the nested wire), P4 flat wire
  (after 4.1c's pins settle); later the row-3 follow-up. Each plan gets its own `plan-design` session. The eval decision
  rule is fixed in this proposal; exact rounds and thresholds are set in the P2 and P4 plan sessions from the baseline of
  that time.
- **2026-12-05, D26 (Q28 A): checklist item 4 exception, new code in `Common` (owner).** `IPagedResult` (D19), `ErrorClass`
  and its attribute on `ToolErrorCode` members (D7), the `Ok`/`Fail` factories and invariant on the envelope (D10) and the
  shared count DTO (D18) go into `Common`. Reason: each attaches to a type already in `Common` (the envelope,
  `ToolErrorCode`, payload DTOs in `Common/Data`) and they move with the envelope family in Phase 6; a lookup table in
  Rendering would be invisible to `ToolLoopLatch` (`Common/CallGuards`).
- **2026-12-05, 4.1c coordination (peer session c0, recorded in its draft):** 4.1c lands first; only the 4.1e flip waits
  for its pins. Git `Note`/`Warning`/`Facts` stay on the DTO; 4.1c adds no envelope field and sets none by hand; Facts are
  copied onto `ResultError` through one helper; Git code renames stay out of 4.1e.
- **2026-12-05, D27 (Q31 A): `LocateSymbol` and `Search` symbol mode are both queries (owner).** Zero hits is
  `isError:false` with zero-hit hints in both (shared `SymbolNavigationService.LocateSymbol`, miss at :120); a list of
  candidates is a set, not one named target. `InspectSymbol` stays a lookup (D15). Owning plan: P2.
- **2026-12-05, D28 (Q32 A): three computation points (owner).** (1) Envelope getter: `IsError => Payload is
  IOperationResult r ? r.IsError : Error is not null` and `ErrorCode` likewise, so typed tests see the derived value; `Ok(T)`
  of a plain payload is `false`. The settable flag stays `[Obsolete]` until its sites have moved. (2) Marshaller:
  `IPagedResult` copy-up (D19), facts to hints, cut fields. (3) Outermost filter: `workspaceVersion` (D21),
  `launchWarning`/`isServerBinaryStale`, flattening (D13); this also covers thrown failures and filter-built bodies.
- **2026-12-05, D29 (Q33 A): `IOperationResult.ErrorCode` (owner).** `IOperationResult` gains `string? ErrorCode`
  (`[JsonIgnore]`, surfaced by the D28 getter), consistent with D6 (results pass through layers without re-deriving). Batch
  DTOs give a specific code instead of `Exception`; plain-text refusals (argument validation) become structured
  `Fail(InvalidArgument)` envelopes. Partly reverses the throw-typed proposal's removal of `Code` from `IOperationResult`
  (noted under D24).
- **2026-12-05, D30 (Q34 A): an empty batch is `Success` (owner).** Zero counts plus a hint; nothing needed doing. Named
  targets that do not exist are a lookup miss and an error (D15).
- **2026-12-05, D31 (Q35 A): D26 extended (owner; checklist item 4 exception).** Also into `Common`: the reserved-name set
  (D12), the stamp-key constants (internal to Server.Advanced today, invisible to Rendering) and one dual-shape wire reader
  (AgentLoop references only `Common`). Same reason as D26.
- **2026-12-05, D32 (Q36 A): per-type collision table (owner; rename row voided and `isError` row reworded by the round 2
  corrections entry).** `ComprehensiveHealthReport`: `hasMoreData` becomes
  `IPagedResult` (D19), `statusMessage` removed (D17); P3. `AppliedChangeSummary.workspaceVersion` and the `McpServerStatus`
  payload `workspaceVersion`: `[JsonIgnore]`/removed, D21 stamps centrally; P3. `EnvelopePageResult.hasMoreData`/`.nextOffset`:
  `[JsonIgnore]`, copied up via `IPagedResult`; P3. Payload `isError` on `MsAugmentResult`, `ApplyChangesResult`,
  `DiagnosticReport` and the `OutParamRefactoringEngine` result: implement `IOperationResult` with `[JsonIgnore] IsError`
  (precedent 8b0fd436); P2. ~~Payload `message`/`errorCode` renames~~ (void: those members are already `[JsonIgnore]`, see
  the round 2 corrections entry).
  `StackOverflowReport.findings`: unchanged (no collision once D5 removes the slot). `ToolOptionsResult.error`: see Q41.
- **2026-12-05, D33 (Q37): fixed key `payload`; flat paths (owner).** The key for non-object and colliding bodies is
  `payload`, one constant. Why: it matches the C# `Payload` property (D23), so one name everywhere (checklist item 2); no
  production DTO has a `Payload` property, while `result` collides with `UpliftBatchMultiMethodResult.Result`
  (`AsyncBatchEngine.cs:187`) and doubles up with JSON-RPC's own `result` member in raw transcripts (Search, 2026-12-05). In
  flat mode every server-emitted path (`largeResult.omitted[].path`, pager text, `OutlineGrouper`) drops the `successData.`
  prefix through one path helper; `GetLargeResult` accepts both forms. `OffloadPointerResult` is flattened like any body;
  its own `message` wins and the error message moves into its `detail`.
- **2026-12-05, D34 (Q38 A): write-safety findings as typed payload data (owner).** `AppliedChangeSummary.Findings` (EOL,
  stale-read, concurrent-edit) is serialized on the payload as typed `Finding` records (source, message, severity), D5
  literally; checklist item 6 holds. `WirePathRewriter` gains `hints[].text`.
- **2026-12-05, D35 (Q39 A; reopens Phase 4.1r D39/D40): error-side facts render into `hints` at the P4 flip (owner).**
  One hint channel for success and error; `message` stays the plain diagnosis. Until P4, facts on errors keep being
  appended to `message` (4.1c follows today's rule). Downstream: the 4.1r closed plan gets a status note; the P4 plan owns
  the switch and the tests that pin appended sentences.
- **2026-12-05, D36 (Q40 A; reopens part of D7, amends D15 and D26): `ErrorClass` deferred (owner).** `ToolErrorCode` is a
  static class of string constants (no enum, so no member attribute), three classifications already exist
  (`FromErrorCode`, `GitErrorCodes.ToResultStatus`, `ErrorPolicyClassifier.MapKind`) and nothing in 4.1e consumes a class
  (D8). 4.1e guarantees a top-level `errorCode` on every `isError:true` (D7 kept) plus `ToolErrorCode` constants for the
  literal codes (`MethodNotFound`, `FileNotFound`, `NoOperationBlobFound`, `NoReversibleItems`). `ErrorClass` and the
  harness `ToolErrorClass` mirror move to the latch/breaker redesign, which unifies the three classifications. D15's
  "join the D7 classification" and D26's `ErrorClass` item are dropped. Simpler (checklist item 7).
- **2026-12-05, D37 (Q41 A): no `ResultError` inside a payload (owner).** `ToolOptionsResult.Error` is replaced by typed
  fields (`HasOptionsTable`, `CoveredTools`) plus a hint; the uncovered-tool answer stays `isError:false` (the tool exists
  and its schema describes it; not a D15 lookup miss). The D12 sweep also fails on any `ResultError`-typed member of a
  payload type, so the mixed-slot pattern cannot return inside a DTO. `ToolOptionsResult` is the only such type today
  (Search 2026-12-05; `OffloadPointerResult.ErrorData` is the offload body, D33). Owning plan: P3.
- **2026-12-05, D38 (Q42 A; amends D6 and D28): payload-wins is switched on in P2, not P1 (owner).** In P1 the settable
  flag stays authoritative; the D28 getter only compares and increments a disagreement counter. P2 fixes the known
  disagreements and switches the getter to payload-wins. Build and RunTest stay on the flag until Phase 4.2b (D9). Keeps P1
  wire-neutral; the counter measures disagreements nobody has found yet.
- **2026-12-05, D39 (Q43 A; amends D28): fail-closed kept (owner).** An envelope with neither payload nor error is
  `isError:true`, `errorCode` `Internal` (named `UnknownError` by D45), plus a counter. While the `[Obsolete]` flag exists it decides plain (non-
  `IOperationResult`) payloads; P1's runtime collector counts sites that flag an error over a plain payload (for example
  `ScanTools.cs:694, 798, 905`); P2 turns each into `Fail` or an `IOperationResult` payload.
- **2026-12-05, D40 (Q44 A; amends D16, completes D34): refusal findings typed in the error body (owner).**
  `ResultError.Findings` (`SentinelCallToolResult.cs:513`, fed by `ValidateAndApplyService.cs:188, 278` and
  `CoreRefactoringService.cs:677`) is serialized inside the error body as typed `Finding` records (source, message,
  severity). The error-only fields are `message`, `detail`, `structuredDetail`, `findings`. Error-side twin of D34.
- **2026-12-05, D41 (Q45 A; amends D12, settles checklist item 2): the reserved set is the transport set, derived (owner).**
  Payload members are checked only against the transport names: the envelope's serialized transport properties
  (`isError`, `errorCode`, `hints`, `hasMoreData`, `nextOffset`, `largeResult`, `workspaceVersion`, `isServerBinaryStale`,
  `launchWarning`), the key names `payload`, `successData`, `errorData`, and the stamp-key constants (`toolCall`,
  `ReplaceSnippetLimits`, halt and stale stamps). Derived once in code from those properties and constants; the list in
  section 3 describes the result, it is not a second source. Error-body names and removed names are not reserved for
  payloads: by D10 a payload and an error body never coexist, and a flat body is told from a nested one by the absence of
  `successData`. So `BuildResult.Detail`, Git `Message`/`Detail`, `StackOverflowReport.findings` and D34's `findings` stay
  as they are. `errorCode` stays reserved (a payload failure carries it at the top level): the serialized
  `MsAugmentResult.ErrorCode` gets `[JsonIgnore]` (P2); `ApplyChangesResult.WorkspaceVersion` gets `[JsonIgnore]` (P3, D32).
- **2026-12-05, D42 (Q46 A; amends D33): paths are rewritten at the flatten filter (owner).** Inside the pipeline paths stay
  in nested form (D13); the flatten function rewrites the `successData.` prefix (to nothing, or `payload` for a non-object
  body) in every string under `largeResult` and in `hints[].text` at the edge, as `WirePathRewriter` does for file paths. Engines
  (`OutlineGrouper.cs:14`) and pagers do not change; no new layer placement. `GetLargeResult` accepts both forms.
- **2026-12-05, D43 (Q47 A; amends D29): the member is `Code`, a default interface member (owner).** `IOperationResult`
  gains `string? Code => null`. The 67 implementers compile unchanged; types that already have a `[JsonIgnore] Code`
  (the envelope, `DiagnosticReport`, `BuildResult`, `OperationSummary`, ...) satisfy it as they are. The wire key stays
  `errorCode`.
- **2026-12-05, D44 (Q52 A; reopens D13, D23, D33, D41, D42): a single `data` slot replaces the flat wire (owner).** The
  wire keeps transport fields at the top level and puts all tool data under one key `data` (payload, or `ResultError` when
  no domain object exists). Why: it removes payload/transport collisions altogether (no reserved set against payloads, no
  nest-on-collision guard, no fixed-key special case, no `message` ambiguity between error text and payload members),
  non-object payloads fit, the edge step is a key rename instead of a merge, and the shape stays close to today's wire
  (lower eval risk). Cost: one nesting level (about 9 characters per response). Name `data` over `payload` (owner): the key
  appears in every response, so model familiarity outweighs log-search uniqueness; no tool payload has a top-level `data`
  member. Consequences: D13's filter renames instead of flattening; D23 renames the C# properties to `Data`/`Error`
  (nested pins unchanged); D33's fixed key is void (`data` is always used); D41's reserved set shrinks to "wire keys unique
  among themselves" (one constant set, Q29/D31); D42 rewrites path prefixes to `data.`; D11's named DTOs stay as decided,
  its runtime non-object guard is dropped. Q49 and Q51 are void; Q50 settled: top-level `errorCode` is a single-slot field
  (from P4), not serialized in `nested` mode. D13's row-3 follow-up becomes "the single slot inside the pipeline too".
- **2026-12-05, D45 (Q48; amends D39 and D43): `ToolErrorCode.UnknownError` for "no code known" (owner).** A new constant
  `UnknownError` is the `errorCode` for an envelope with neither data nor error (D39) and for an `IsError` payload whose
  `Code` is null (D43 default), each with its own counter; the D6/D37 sweep ratchets `IOperationResult` types that can fail
  without overriding `Code`. Why (owner): the name tells models and anyone reading logs that a concrete error code is
  missing and must be added for that case. `ToolTelemetry.UnknownErrorCode` (`ToolTelemetry.cs:30`, value `"Unknown"`, used for errors
  without a code) references the new constant, so there is one definition (checklist item 2); its value changes to
  `"UnknownError"`, and the P1 plan session checks telemetry readers for the old literal. `Exception` stays for real
  exceptions.
- **2026-12-05, D46 (owner principle; consequences pending Q58-Q61): only the end wire shape matters.** The wire shape
  after all plans land is the target; intermediate shapes between plans are not a design constraint (no compatibility
  option, dual-shape readers or "same information throughout" rule needed for them). Questions it raises: Q58 (D22
  option), Q59 (eval), Q60 (how `data` is produced), Q61 (does it cover intermediate values too).
- **2026-12-06, D47 (Q64 A): typed response pipeline in a new proposal (owner).** A new proposal "typed response
  pipeline with a last-step wire writer" carries `SentinelCallToolResult<T>` (non-generic view: today's `IFindingsEnvelope`,
  renamed) through one outermost SDK filter hosting an internal stage chain over a per-call holder; one swappable writer
  serializes last (Q63 evidence). This proposal is cut back to the ownership rules and builds on it. Moved there as
  writer details: D13, D22, D42, the D44 mechanism, Q53, Q56, Q58, Q60, Q62.
- **2026-12-06, D48 (Q65 A): budget on a neutral serialization with headroom (owner).** The budget measures a neutral
  canonical serialization of `Data`, with a fixed headroom for the shape delta; writers implement no size estimation.
- **2026-12-06, D49 (Q66 A): paired wire reader (owner).** One shared reader in C# (`Common`) and one PowerShell helper;
  a shape swap touches writer, reader and goldens; old logs stay readable through the reader.
- **2026-12-06, D50 (Q67 A): one merged six-step order across both proposals (owner).** Premise (owner): no usage between
  steps except the implementing agent, so efficiency means touching each area once. (1) Envelope contract and pipeline core
  (non-generic view, `Transport` record, per-call holder, one SDK filter hosting the stage chain, `NestedWriter`; body
  producers hand over envelopes) merged with ownership P1 (D10 factories, D43, D45, D36, writer key constants). (2) Filters
  become typed stages (halt, stale, echo, `solutionRoot`, `isError`; telemetry, latch, error policy read typed facts) plus
  D21 central `workspaceVersion`. (3) Status rules (ownership P2), parallel with (2) on disjoint files. (4) Marshaller,
  pagers, offload and `GetLargeResult` on neutral paths, budget per D48, plus the rest of P3. (5) Phase 4.2b. (6) Swap:
  `SingleSlotWriter`, paired readers (D49), tests and goldens rewritten once, D35, eval (D55). `NestedWriter` stays until
  (6) so existing key-level tests and goldens check each refactor step.
- **2026-12-06, D51 (Q61 B; collapses D38): only green tests per commit matter between steps (owner).** Payload-wins
  lands directly in step 3, fixing the disagreements in the same step; no interim flag phase or telemetry rule.
- **2026-12-06, D52 (Q54 B; amends D8 for body shape only): plain-text filter refusals become `Fail` bodies (owner).**
  `BreakerFilters.cs:102`, OrientationBreaker (`ServiceRegistrationExtensionsBasic.cs:831`) and ArgumentValidation
  (`:1312`) return `Fail(code, message)` envelopes in step 1; breaker and latch behaviour unchanged. Every `isError:true`
  carries a code.
- **2026-12-06, D53 (Q55 A; narrows D11): name only the 8 anonymous-object payloads (owner).** List and string payloads
  stay as they are under the data slot; a later field on one costs about S then.
- **2026-12-06, D54 (Q57 A): rules here, site lists in each plan's grounding (owner).** The proposals state one rule per
  site kind; each plan's grounding phase builds the inventory; readiness reviews check design completeness, and inventory
  findings (round-4 findings 4, 13, 15) are accepted as delegated.
- **2026-12-06, D55 (Q59 A): eval A/B by pinned commits at the swap (owner).** The same eval runs at the commit before
  step 6 and at the swap commit; no runtime option. Thresholds are set in the step-6 plan's design.
- **2026-12-06, D56 (Q68 A; checklist item 4 exception): data-path prefix from a `Common` provider (owner).**
  `WirePathPrefix.Data(inner)` in `Common`, set once at startup from the selected writer; the sentence builders in `Common`
  (`ToolResultMarshaller`, `SequenceMessages`, `LargeResultHints.FetchCall`, `AppliedChangeSummary`) call it. Reason as
  D26: the builders already live in `Common`; moving them up is M-L for no behaviour gain.
- **2026-12-06, D57 (Q69 A): every envelope enters the node phase (owner).** Exception and refusal bodies also get path
  relativizing and the offload decision; one uniform path (the parked shared-pipeline plan's catch-all-innermost intent).
  A listed wire diff in step 4.
- **2026-12-06, D58 (Q70 A; corrects D48's wording): the budget measures the body without stamps and trailing blocks
  (owner).** The neutral serialization of the envelope body (data, hints, paging, error) as today's budget counts it;
  stamps and trailing blocks stay outside it. Headroom for the writer's wrapper keys: a constant of a few characters,
  inside the existing `ToleranceFactor` 1.25 (`LargeResultHelper.cs:20`), so no new number.
- **2026-12-06, D59 (Q71 A): proposals carry principles plus stated defaults (owner).** Each step's plan-design session
  refines the defaults without returning to the owner unless a default fails, and runs its own readiness gate. Proposal
  readiness checks contradictions, wrong facts and gaps that need an owner decision only.
- **2026-12-06, D60 (Q72 A, amended; replaces the order of D50, parks D44 and D47): layering fix in small steps (owner).**
  Services return domain results or throw typed exceptions; they do not build envelopes. The envelope is built in the tool
  method by one shared wrapper that calls the service, wraps its DTO and maps an exception through `ToolErrorMapper`.
  The steps are in section 5: each fixes one issue, has one wire change or none, and can be the last one built. The
  finding's version built the envelope in the marshaller and moved the stamps, the echo and relativizing there; amended
  because:
  - With the wrapper the tool signatures stay, so one service converts at a time and tests that call the tool method
    mostly stay as they are.
  - An exception that leaves the tool method skips the marshaller (`CallToolFailureHandler` maps it in an outer filter), so
    its body gets no relativizing and no offload. The wrapper catches it inside the tool method.
  - Thrown errors and breaker refusals never reach the marshaller, so stamps written there would be missing from them.
    The stamp, echo and relativize filters stay as they are until step 8.
  `Tools.Advanced` and `Tools.Experimental` tools without a service can use the same wrapper later; they block no step.
- **2026-12-06, D61 (owner): converting a service keeps today's error text exactly.** `ToolErrorDetail.ToCodeAndMessage`
  prefixes a `ToolException` message with "{context} failed: ", which a returned `ResultError` does not have. The wrapper
  therefore needs a way to map an exception without the prefix; the mechanism is an implementer default of the step-3 plan.
  Sites that use the prefix today keep it.
- **2026-12-06, D62 (owner; reopens D19): a tool, its service and its engine know nothing about paging or other transport
  concerns.** They return the whole domain result; what is cut, and where, is decided from the shape of that result by the
  marshaller and its pager. `GetFileOutline` is the example: the service sets `Paging`
  (`WorkspaceReadNavigationService.cs:512-513, 534`), and the engine builds the paths from a wire key
  (`OutlineGrouper.TypesMembersPathTemplate`, `"successData.types[{0}].members"`, and `PagingPaths`). It is the only
  ordinary tool that sets paging hints; the other two sites are `GetLargeResult`, whose job is paging. The hint exists because
  the default rule of `SequencePager.ResolveSequence` sees only lists directly under `successData`, so one type with many
  members is a single unit. Giving the hint another carrier, such as an interface on the DTO, only moves the knowledge and is
  rejected. Default for the step-6 plan: the pager pages a nested list itself when one row is larger than a page; then
  `Paging`, `PagingPaths` and the template are deleted.
- **2026-12-06, D63 (owner; amends D61): existing wording does not have to be reproduced exactly when that complicates the
  design.** A clean design comes first. D61's mapping without the "{context} failed: " prefix is needed only if it is the simpler
  form. Goldens show a reworded message as a reviewed diff (step 0 and 1 plan, Q12).
- **2026-12-06, D64 (owner): codes first, and tests move from text to codes as they are touched.** (1) Before a step
  restructures a path, each distinct failure on that path has its own code or typed field. (2) When a step breaks a check on message
  text, the check is replaced by one on the code or field, not by one on the new wording. A ratchet test lets the number of
  text checks only fall. It was built separately, ahead of step 3 (owner, 2026-12-06; commit b1d71f0f, baseline 3689 checks in 439 files): the existing `MessageTextRatchetTests`
  (`Tests.Basic`), which counted only `Does.Contain` of a literal of 35 or more characters, now counts all message text checks. Why: tests that check message text make wording part of the contract, and a failure
  without a code makes callers infer its cause (the defect of step 1). Regex line counts of 2026-12-06, so sizes and not exact
  totals: about 3,400 test lines in 403 files check part of a message, summary or error text; about 1,400 in 310 files check a
  code; 101 production lines in 47 files use `ToolErrorCode.Exception`. Step 7 is probably larger than its envelope sites
  suggest; its plan counts the text checks per service.
- **2026-12-07, D65 (owner): step 3 builds an envelope-reference ratchet.** It counts references to
  `SentinelCallToolResult` per production file in `Services.*` and `Engines.*`; the counts only fall, and the baseline file
  is the migration status of steps 3 and 7. References, not only constructions: a method that returns the envelope also
  counts. If the shared wrapper (D60) is placed in one of these projects, its file is exempt by name. Why: the project
  references cannot enforce this while the envelope is in `Common`. Rejected: separate `IEngineResult`/`IServiceResult`
  interfaces in place of `IOperationResult`; both would be in `Common`, so they enforce nothing, and a type can change
  interface while its service still builds envelopes.
- **2026-12-06, readiness round 5 corrections (no owner decision; recorded in "Proposal" and the pipeline proposal).**
  Per-step wire diffs listed (steps 1-4 are not byte-neutral: D52 refusal bodies, D21, the step-3 status changes and the
  step-4 removals; the byte-equality gate covers only the pipeline refactor share). The D28 getters and payload-wins both
  land in step 3 (D51), so step 1 has no flag-decides phase. The D39/D45 counters become one per-call telemetry field
  `CodeSource` (`Payload`, `Error`, `NothingSet`, `NullPayloadCode`, `FlagOverPlain`) recorded once at emission. Stages
  read the envelope's `Code` member from step 2; payload codes (`BuildFailed`, `TestRunFailed`, ...) appear there only
  with the step-3 getters (before that `Code` is `(ErrorData as ResultError)?.ErrorCode`, `SentinelCallToolResult.cs:335`),
  so telemetry and latch keys become more specific at step 3 (round 6 correction). Step 3
  runs after step 2 (shared files: `SymbolNavigationService`, `WorkspaceReadNavigationService`, `WorkspaceFileEditService`,
  `SentinelCallToolResult.cs`). D15 evidence notes move to hints in step 3, beside D27. Step 6 requires the both-set
  ratchet at 0; the migration of the 955 construction sites to `Ok`/`Fail` and the private constructor is step 7, a
  mechanical sweep with no wire effect. The `TakeEnvelopeWarning` fix moves to step 2 with D16. Pipeline-side fixes
  (trailing blocks, `Meta`, `ReplaceSnippetLimits`, `StageContext`, all 18 filters placed, stored-file content, holder =
  `ToolCallContext`, `WireReader` legacy shapes, placement) are in the pipeline proposal.
- **2026-12-06, Readiness (plan-design): independent review clean at 808b90a3** (working tree on top of that commit,
  both proposals; round 7 verdict "ready", one NIT fixed: `WirePathPrefix` takes the body kind, `Data` or `Error`).
- **2026-12-06, readiness round 6 corrections (no owner decision).** Round 6 confirmed round-5 findings 1-14 fixed and
  raised one contradiction, now fixed in the pipeline proposal: the node and stored files keep the internal form
  (`successData`/`errorData` roots through the key constants) independent of the wire shape, so step 4 changes no
  stored-file layout and needs no reader before step 6; `GetLargeResult` maps wire-prefixed paths to the internal root.
  D58's "as today" excludes `workspaceVersion`, `launchWarning` and `isServerBinaryStale`, which become stamps. The latch
  outcome key gains specific payload codes at step 3; both sides of a repeat comparison get the same code, and the step-3
  plan confirms against `ToolLoopLatch` that trip behaviour is unchanged (D8). `AgentIdentityCapture.Enter` fills the
  host-created `ToolCallContext` instead of replacing it. `WirePathPrefix` tests are `[NonParallelizable]` with teardown
  restore.
- **2026-12-06, restructure and readiness round 4 corrections (no owner decision; recorded in "Proposal").** After D47
  and D50 the plans P1-P4 (D25) are replaced by the six steps (section 5); in older entries P1 maps to step 1, P2 to
  step 3, P3 to steps 2 (central `workspaceVersion`) and 4, P4 to step 6. Superseded by D47 and moved to the pipeline proposal: D12's runtime guard and reserved-name
  sweep, D13, D22, D23's key pins (the writer maps the renamed `Data`/`Error`), D31's dual-shape reader (now the D49 paired
  reader), D33, D41's reserved set (only "wire keys unique among themselves" remains), D42. D38 is collapsed by D51. D27
  amends D15 (`LocateSymbol` moves from the lookup list to the query list). D14's rename lands in step 4. D30's empty
  returns keep their `ReviewRequired` directive (no new hint), and a sixth empty-target return exists
  (`AsyncifyTools.cs:389-392`). D32's and D41's remaining `[JsonIgnore]` items are kept to remove duplicate facts on the
  wire, not collisions. `IFindingsEnvelope` is kept and renamed as the stage contract, losing only `Findings` (it is used by
  `RenderingResultMarshaller.cs:36-50`). `OperationSummary` is nested in `UpliftCallersResult` (`AsyncifyTools.cs:722`);
  its `Status` is computed from its counts and `IsError` derived from `Status`. `BatchResultSummary` (`BatchTypes.cs:69`)
  implements `IOperationResult`. More literal codes for D36: `SyntaxRootNotFound` and literal `"InvalidArgument"`. The
  `OutParamRefactoringEngine` result (`OutParamConversionResult`) already implements `IOperationResult`. Anchors:
  `AdminTools.cs:532`, `AsyncifyTools.cs:1263`.
- **2026-12-05, readiness round 2 corrections (no owner decision).** D32's rename row is void: `Message`/`ErrorCode` on
  `DiagnosticReport` (`BuildModel/DiagnosticReport.cs:11-18`), `ImpactReport`, `TypeHierarchyReport`, `FluentBuilderResult`
  and `VariableLifetimeReport` are already `[JsonIgnore]`. D32's `isError` row is reworded: `MsAugmentResult`,
  `ApplyChangesResult` and `DiagnosticReport` already implement `IOperationResult`; the fix is `[property: JsonIgnore]` on
  their positional `IsError` (the `OutParamRefactoringEngine` result implements it if it does not yet). D33's
  `UpliftBatchMultiMethodResult.Result` reason is dropped (a nested list-element member, not top level); `payload` stands on
  the other reasons. Also: filter name and position, five Asyncify empty-target returns, P2 before P3, `OperationSummary`
  behaviour row, test anchors and missing tests (sections 4-6).
- **2026-12-05, readiness round 1 corrections (no owner decision; recorded in "Proposal").** D10 migration route
  (factories beside an `[Obsolete]` public constructor and initializers until callers move; the invariant test is a ratchet
  baseline; Build/RunTest excepted until Phase 4.2b). D4: the 8 types that call `FromFailureCount` derive `IsError` from
  `Status` instead of their own counts. P3 restated as "same information on the nested wire" (omitting `hasMoreData:false`
  and `[JsonIgnore]` on duplicate payload members are removals that keep the information). Flatten specification, reserved
  set, test placement and the reader inventory corrected in sections 3, 5 and 6; anchors and counts in "Grounding".

## Current design

- Built: see "Proposal" (D1-D65). Of the typed pipeline (D47), step 8 built the response slot (plan 1) and the typed
  stages with an emit stage (plan 2), with no writer class; serialization stays inside the tool invocation. Plan 3
  (implemented 2026-12-14) added the single `data` layout (D44) behind `--wire-shape single-data`; the nested layout is still the default.
- Next (owner, 2026-12-15): single `data` is the intended default, and where the response is built is reopened, which may replace D60.
  See "Target state" and Phase 5.4 in [plan_roadmap_layering_and_project_splits.md](../plans/plan_roadmap_layering_and_project_splits.md).
- Left out: loop-latch and breaker behaviour changes (D8; D52 changes only the refusal body); `ErrorClass` (D36, moves to
  the latch redesign); success-versus-error unions (D2); pre-existing versus new test failures (D9); the workspace-changed
  flag (D24); named DTOs for list and string payloads (D53).
- Exceptions: checklist item 4, new code in `Common` (D26, extended by D31 and D56).
- Still open: none.

## Grounding (2026-12-05, two explore-tier2 passes)

Counts are `Search(mode: text)` line counts, non-test unless noted.

- **Envelope family.** `Common/SentinelCallToolResult.cs`, 647 lines, 8 types. `SentinelCallToolResult<TSuccess,TError>`
  (:285) implements `IOperationResult`, `IFindingsEnvelope`, `IDetachedPayloadSource`; `SentinelCallToolResult<T>` (:494)
  fixes `TError = ResultError`. `TError` is `ResultError` at every use (52 lines in 11 files). `MigrationEnvelope<T>` has no
  production use. No converter, no `JsonPropertyName`; camelCase from `McpJsonUtilities.DefaultOptions`.
- **Fields.** Transport: `isError` (:308, always written), `isServerBinaryStale` (:292), `launchWarning` (:298), `hints`
  (:413), `nextOffset` (:450), `workspaceVersion` (:472), `listSummary` (:482), plus `largeResult` (marshaller) and the
  `isSessionHalted`/`sessionHalt*`/`workspaceStale*` keys spliced in by filters. Payload slots: `successData` (:347),
  `errorData` (:392). Unclear: `findings` (:402; lifts payload findings and adds not-found evidence), `totalRecords` (:434),
  `hasMoreData` (:441, always written), `warningDetails` (:460), `statusMessage` (:477).
- **Construction.** 955 `new SentinelCallToolResult` sites (Services.Basic 487, Tools.Advanced 327, Tools.Experimental 116,
  Tools.Basic 14, Engines.Basic 9, Server.Advanced 2); 689 of them construct `<object>`. (The 665 figure used elsewhere is a
  different measure: lines matching `SentinelCallToolResult<object>[ (>]`, declarations included.) No central builder (`ToolResultBuilder` was
  deleted in 3760249e; the roadmap's 4.1r text still names it). 37 ad hoc helpers in 18 files; `RefactoringToolHelpers`
  (Engines.Basic) builds envelopes for 50 callers. `ErrorData =` 554 sites; `new ResultError(` 394.
- **Outcome already on payloads.** 70 types implement `IOperationResult` (67 payload types plus the 3 envelope types;
  `Status`, derived `IsError`, `Facts`; no Code or Message on the interface today, D43 adds `Code`; 49 implementers
  already declare `string? Code`); 42 compute `IsError`, all `[JsonIgnore]`. Nothing consumes
  `IOperationResult` polymorphically. `ResultStatus.PartialFailure` is an error status (`IResultStatus.cs:38`) and batch DTOs
  use it via `FromFailureCount` (`BatchTypes.cs:185/414/446`, `AsyncBatchEngine.cs:205/319/395`, `TestCategoryApplyEngine.cs:61`,
  `OperationSummary.cs:70`); those 8 types compute `IsError` from their own counts, not from `Status`.
- **Three wire emitters.** (1) `SentinelToolFactory.MarshalResultAsync` (:191) -> `RenderingResultMarshaller` -> `ToolResultMarshaller`
  (`Common`, 594 lines); (2) `CallToolFailureHandler.ToFailureResult` (`Server.Advanced`, :60-94) serializes its own
  envelope and skips the marshaller, offload and path relativization; (3) filter-built bodies (`BreakerFilters.cs:27`,
  loop-latch refusal, `OffloadPointerResult`, halt and stale stamps). No `outputSchema` is emitted. The full filter
  inventory (16 plus 2 optional, 10 shape-aware) is in the pipeline proposal's Motivation.
- **Readers of nested names.** Pagers (`ResultPager.cs:49-50`, `SequencePager.cs:37`, `SequenceMessages.cs:38-76`),
  `LargeResultHelper.IsErrorOnlyBody` (:86-101), `ToolResultMarshaller` (10 lines), `GetLargeResult` paths
  (`WorkspaceReadNavigationService.cs:1772-2018`), `OutlineGrouper.cs:14` (an engine owning a wire path),
  `ResidualMentionSummarizer` (hand-writes `{isError, successData}`), `LargeResultOffloadFilter.cs:165-250`.
  `errorData.*` readers on the hot path: `LoopLatchFilter.cs:93-115`, `ToolLoopLatch.cs:195-220`,
  `ToolTelemetryRecorder.cs:75-120`, `AdminTools.cs:532`. Top-level `isError` only: `SubAgentChildServerLauncher.cs:490`,
  `ConsoleMode.cs:441` (protocol-level `isError`, unaffected by a body shape change).
  AgentLoop: `ModelAgentRunner.cs:969-1110`, `AgentTranscript.cs:590-605`, `LoopAssist.cs:285-310`,
  `SubAgentEvalResult.cs:228-262` (requires inline `successData`). Shared key constants exist (`LargeResultHelper` :32-38,
  10 users) but the literals repeat in 20+ files.
- **Non-C# readers.** 27 functional files (15 `.ps1` with 86 occurrences of the envelope key names; a broad pattern finds 18
  `.ps1` files with 155 occurrences; `successData|errorData` alone: 12 files, 49 occurrences, round 5; hooks test, 5 `Tests.Server/Resources/Golden/*.json` from
  `scripts/New-WireResultGoldens.ps1`, 4 ErrorVariants transcripts, 2 tool-surface `_catalog.json`, 2 eval-review fixtures).
  `Parse-AgentLog.ps1` counts the "Tool succeeded" / "Tool FAILED" log lines, which `ModelAgentRunner` writes from `isError`.
- **Tests.** 757 wire-form string lines; about 2,900 typed `.SuccessData`/`.ErrorData` reads (Tools.Basic about 1,700).
  D9 flips `RunTestTests.cs:89, 116, 190, 261, 280, 296, 313, 331, 348, 366, 387, 445, 561` (`!result.IsError` asserts;
  `:139` and `:212` stay; text asserts at :120 and :143) and `SubAgentEvalResultTests.cs:13-25` (Tests.Harness, namespace
  `Tests.SubAgent`); D4 flips `ResultStatusTests.cs:636` `PartialFailure_IsAnErrorStatus` and related tests (`:625, 665,
  731, 754, 777, 960`), plus `AdvancedResultStatusTests.cs:252, 308`; `BuildToolResultShapeTests.cs:70-157` cast
  `SuccessData`. Filter-order pins are listed in the pipeline proposal. `MigrationEnvelope<T>` has test use
  (`Tests.Asyncify/MigrationScanResultTests.cs:137, 139`) that its deletion updates. `ToolReturnShapeRatchetTests`
  (baseline `docs/known-untyped-tool-returns.txt`, 84 entries) already sweeps tool return types. The model for a
  reflection sweep is `OperationResultFactsTests.NoFactsMemberReachableFromWireSchema` (:38-74).
- **isError consumers under D1 (3-5 red RunTest calls).** Loop latch (opt-in, `TripThreshold = 2`, cleared by any success
  in between): latches two back-to-back identical reds, as it already does for red Build. Harness breaker: 3 consecutive
  identical failures, reset by any non-error call. `ErrorPolicyFilter`: only not-found codes classify, no effect.
  Telemetry: counts only. `AssertWithinBudget` per-tool budgets (4-5) are consumed by reds. Journal hook: red RunTest
  becomes PostToolUseFailure, as Build already is. No wire field separates "goal not met" from "call failed": the codes
  exist (`BuildFailed`, `TestRunFailed`) but `BuildResult.Code`/`TestRunResult.Code` are `[JsonIgnore]`.
- **Payload names that repeat envelope facts.** `ComprehensiveHealthReport` (`hasMoreData`, `statusMessage`),
  `AppliedChangeSummary.workspaceVersion`, `McpServerStatus` payload `workspaceVersion`, `EnvelopePageResult`
  (`hasMoreData`, `nextOffset`), `StackOverflowReport.findings` (other type), `ReadEnvelope` (member named `envelope`),
  `ToolOptionsResult.error`; serialized payload `isError` on `MsAugmentResult`, `DiagnosticReport`,
  `OutParamConversionResult`, `ApplyChangesResult` (wire reach of the last three unverified).
- **Defects verified.** `TakeEnvelopeWarning()` runs in a property initializer, so a discarded envelope consumes the launch
  warning; concrete drop path `RefactoringToolHelpers.ToSummaryResult` (:112). `RenderingResultMarshaller.cs:47-50`
  drops hints for an `isError:true` result without `ErrorData`. ReadFile `hasMoreData:false` is overwritten to true by
  the marshaller on a cut, so that disagreement shows only in passthrough/off mode.
- **Fold-in docs.** `proposal_result_status_and_code_on_the_wire.md` PROPOSED, nothing built. `proposal_envelope_field_promotion.md`
  phases 1-2 built, names stale. Union proposal: needs .NET 11, compatible with D2. `proposal_throw_typed_exceptions_not_failure_results.md`
  IN-PROGRESS: its section 6 ("the envelope keeps the error side") conflicts with D2, its `PartialFailure` decision
  conflicts with D1; its central translator is built as `CallToolFailureHandler`. `proposal_envelope_workspace_changed_flag.md`
  PROPOSED, unbuilt, a central transport stamp; its "isError + something written = partial" row conflicts with D1.
  `plan_shared_tool_execution_pipeline.md` parked; its catch-all-innermost D3 is unbuilt.
- **Stale numbers corrected.** Hand-rolled `catch (Exception ex)`: 151 (not 133). Non-C# readers: 27 (not 42). Test
  assertions: 757 wire-form plus about 2,900 typed (not 1,250). `totalRecords`: 31 lines (not 26).
- Stored `Envelope` files are kept 7 days (`LargeResultHelper.cs:163`); they keep the internal form across the swap.

## Proposal

All of this section is decided (D1-D65) except where an open item under "Risks and open decisions" is named; each line names its decision. Items marked "implementer default" are design
defaults that the owning step's plan-design session may refine (D59). Site lists are built in each step's plan from the
rules below (D54).

Step numbers in sections 1-4, 6 and 7 and in Decision entries before D60 are the old D50 numbers. Section 5 has the current
steps and the mapping. Text there about stages, the writer, the `data` slot and the `Data`/`Error` rename applies only if
step 8 picks it up.

### 1. The envelope model (C#)

- One generic, `SentinelCallToolResult<T>`; `<TSuccess,TError>` collapses into it (Q19) and `MigrationEnvelope<T>` is
  deleted with its test use.
- It holds `Data` (T) or `Error` (`ResultError`), exactly one, through `Ok(T)`/`Fail(ResultError)` and implicit
  conversions from `T` and `ResultError` (D10). The properties are today's `SuccessData`/`ErrorData`, renamed with
  `RenameSymbol` (D23 as amended by D44). The envelope does not own the top-level JSON layout: the writer maps `Data` and
  `Error` (pipeline proposal; `NestedWriter` writes `successData`/`errorData` until step 6), so no key pins are needed.
- D10 migration route: the factories are added beside today's public constructor and object initializers, which become
  `[Obsolete("Use Ok/Fail")]` until their callers have moved (CS0618 expected meanwhile); the invariant test starts as a
  ratchet over today's both-set sites; Build and RunTest are excepted until Phase 4.2b (step 5). The constructor turns
  private last.
- `ResultError` is used only when no domain object exists (not loaded, bad argument, a named target that does not exist).
  A domain failure (red build, red test run, an Asyncify batch with nothing written) is a payload whose
  `IOperationResult.Status` says so (D2, D9, D4).
- `isError` and `errorCode` are getters on the envelope (D28). End state: `IsError => Data is IOperationResult r ?
  r.IsError : Error is not null`, and `true` with `errorCode` `UnknownError` when neither is set (fail-closed, D39, D45);
  an `IsError` payload with a null `Code` also yields `UnknownError` (D45). The envelope's existing `[JsonIgnore] Code`
  (`SentinelCallToolResult.cs:335`) becomes the error-code getter, `Code => Data is IOperationResult r ? r.Code :
  Error?.ErrorCode` (no second member). `Ok(T)` of a plain payload is `false`. Staging (D51): the getters and payload-wins
  land together in step 3 with the disagreement fixes, the settable flag becoming `[Obsolete]` there; Build and RunTest
  follow at Phase 4.2b. While the flag exists it decides plain payloads (D39).
- Where the code came from is one per-call telemetry field `CodeSource` (`Payload`, `Error`, `NothingSet`,
  `NullPayloadCode`, `FlagOverPlain`), recorded once at emission by the telemetry stage (D39, D45; round 5 corrections).
  Its user: log readers finding cases that still need a concrete code (D45's reason). Exact enum and field names are an
  implementer default.
- `IOperationResult` gains `string? Code => null`, a default interface member (D29, D43); the 67 implementers compile
  unchanged and existing `[JsonIgnore] Code` members satisfy it. Batch DTOs return a specific code instead of `Exception`
  (`EditOutcomeExtensions.cs:28` maps `PartialFailure` to `Exception` today).
- Refusals with no body today become `Fail` envelopes: argument validation (`ServiceRegistrationExtensionsBasic.cs:1312`,
  `InvalidArgument`, D29), the unrecoverable breaker (`BreakerFilters.cs:102`) and the orientation breaker
  (`ServiceRegistrationExtensionsBasic.cs:831`) (D52). The code per breaker refusal is chosen in the step-1 plan from
  existing `ToolErrorCode` constants; a new constant only if none fits.
- `ResultStatus.PartialFailure` is renamed `PartialSuccess` and is not an error status; `FromFailureCount` returns
  `Success` (also for an empty batch, D30), `PartialSuccess` (some written, some failed) or `Failed` (nothing written) (D4).
  The 8 types that call it derive `IsError` from `Status` (`Status.IsErrorStatus()`), not from their counts.
  `BatchResultSummary` (`BatchTypes.cs:69`, not an `IOperationResult` today) implements `IOperationResult` with `Status`
  from `FromFailureCount`; the hard-coded `IsError = false` at `AsyncifyTools.cs:417, 791, 859, 921, 981, 1074` goes.
  `OperationSummary` (`OperationSummary.cs:60-70`, nested in `UpliftCallersResult`, `AsyncifyTools.cs:722`; used by the
  phase tools at `AsyncifyTools.cs:1824, 2028`) computes `Status` from its counts (`NoProgress` and all-failed are errors,
  some failed is `PartialSuccess`) and derives `IsError` from `Status`, so its counts are read once.
- `ToolErrorCode` gains constants for the literal codes `MethodNotFound`, `FileNotFound`, `NoOperationBlobFound`,
  `NoReversibleItems`, `SyntaxRootNotFound` (`WorkspaceReadNavigationService.cs:326, 501`) (D36, checklist item 2), plus
  `UnknownError` (D45), which `ToolTelemetry.UnknownErrorCode` references. The literal `"InvalidArgument"` at
  `WorkspaceProjectManagementService.cs:227, 241, 259` uses the existing constant. No `ErrorClass` in 4.1e (D36).
- `IFindingsEnvelope` is kept, renamed and widened into the stage contract (pipeline proposal). It loses `Findings` in
  step 4, once the three feeds have moved: write-safety findings to the `AppliedChangeSummary` payload (D34), refusal
  findings serialized in the error body from `ResultError.Findings` (D40), and not-found evidence to hints (D15). The
  top-level `findings` key then leaves the wire (D5); `findings` inside a payload or an error body is domain data.
- In `Common` (D26 as amended by D31 and D36): `IPagedResult`, the factories and invariant, the shared count DTO, the
  wire-key constants (Q29 extended with `data`, D44), the stamp-key constants, the D49 paired reader, the D56
  `WirePathPrefix` and the `CodeSource` enum.

Rules for sites (D54):

- A success with findings: the findings are typed members of the payload (D34). An error with findings: `ResultError.Findings`,
  serialized in the error body (D40). The about 30 hand-set `Findings =` sites move by these two rules.
- A field that leaves the envelope (`statusMessage`, `totalRecords`, `listSummary`, `warningDetails`, `findings`): every
  reader switches to its replacement (Caveat hints, the shared count DTO, `IPagedResult`, payload findings) in the step that
  removes it.
- A hand-set transport field (`workspaceVersion`, `hasMoreData`, `nextOffset`): the hand assignment is deleted once the
  central setter exists (D19, D21).
- A tool that returns a failure: an `IOperationResult` payload with `Status` and `Code`, or `Fail(ResultError)` when no
  domain object exists (D2, D10).

### 2. Field ownership

| Wire field | Owner | Set by | Decision |
| --- | --- | --- | --- |
| `isError` | derived | envelope getter, from the payload (`IOperationResult`) or the error | D1, D6, D9, D28 |
| `errorCode` (top level) | domain | envelope getter: `IOperationResult.Code` or `ResultError.ErrorCode`; the writer places it (top level in the end shape) | D7, D29, D43, D44 |
| `message`, `detail`, `structuredDetail`, `otherData` (error body) | domain, error-only | `ResultError` (service or `CallToolFailureHandler`); `otherData` typed (source, message, severity), also holds not-found evidence | D10, D16, D40; item 76 |
| payload properties | domain | the tool's DTO (any JSON value; the 8 anonymous objects become named DTOs; no `ResultError` member) | D2, D37, D53 |
| `hints` | transport | Rendering from facts (success side; error side from step 8); zero-hit and other `Caveat` hints set by tools. Evidence notes and free text are in `otherData`, not here | D15, D16, D35; item 76 |
| `hasMoreData`, `nextOffset` | transport | the marshaller's cut and `GetLargeResult` only (item 74, settled 2026-12-08); omitted when there is no more | D19, D62 |
| `largeResult` | transport | marshaller and offload (node phase; also carries the cut's own counts) | D16, D18, D48 |
| `workspaceVersion` | transport | a stage, `IWorkspaceManager.WorkspaceVersion` after the call, on every response | D21 |
| `isServerBinaryStale`, `launchWarning` | transport | a stage, taken at send time | D16 |
| halt and stale stamps, `toolCall`, `solutionRoot` | transport | typed `Transport` fields set by stages (pipeline proposal) | D16, D47 |
| `findings` (top level) | removed | analysis findings stay in their DTOs; write-safety items are `OtherDataItem`s in the payload's `otherData`; refusal items in `errorData.otherData` | D5, D34, D40; item 76 |
| `statusMessage` | removed | text that did not repeat a field is an `otherData` item; repeated counts dropped | D17; item 76 |
| `totalRecords`, `listSummary` | removed | counts live in the payload through one shared DTO (reuse-first, Q30) | D18 |
| `warningDetails` | removed | free-text warnings are `Caution` items in `otherData`; domain warning lists stay on their DTOs | D20; item 76 |

### 3. The end wire shape (D44; produced by the writer, D47)

- Transport fields at the top level, all tool data under one key `data`. On success `data` holds the payload; on a failure
  with no domain object it holds the `ResultError` body (`message`, `detail`, `structuredDetail`, `findings`); a domain
  failure (red build) is a payload in `data` with `isError:true`. Payload members never collide with transport keys, and
  non-object payloads (lists, strings) need no special case.
- `errorCode` is at the top level on every `isError:true` and is not repeated inside `data`.
- Paths inside responses (`largeResult.omitted[].path`, stored-result calls, hint text) use the `data.` prefix; the writer
  supplies it (D56). Stored files keep the internal form whatever the wire shape; `GetLargeResult` maps a wire-prefixed
  path to it (pipeline proposal, node phase).
- Wire key names have one definition: the `LargeResultHelper` key constants (Q29) extended with `data`, plus the
  stamp-key constants (D31). They only need to be unique among themselves.
- The D6/D37 sweep keeps two checks: no hand-set flag on `IOperationResult` payloads (D6) and no `ResultError`-typed
  payload member (D37).
- `ReadEnvelope`'s payload member `envelope` becomes `readScope` (D14), in step 4.
- Examples:

```
not found:   {"isError":true,"errorCode":"MethodNotFound","data":{"message":"..."},"hints":[...],"workspaceVersion":5}
red build:   {"isError":true,"errorCode":"BuildFailed","data":{"outcome":"Failed","errorCount":3,"errors":[...]},"workspaceVersion":5}
query, 0:    {"isError":false,"data":{"results":[]},"hints":[{"kind":"Caveat","text":"..."}],"workspaceVersion":5}
paged read:  {"isError":false,"data":{"filePath":"...","source":"...","readScope":{...}},"hasMoreData":true,"nextOffset":801,"workspaceVersion":5}
list body:   {"isError":false,"data":[{"symbolName":"Foo"}],"workspaceVersion":5}
```

### 4. Behaviour changes, by tool

| Tool(s) | Today | After | Decision |
| --- | --- | --- | --- |
| RunTest, completed with failures | `isError:false` | `isError:true`, `errorCode: TestRunFailed` | D9 (Phase 4.2b) |
| Build and RunTest | both slots set | payload only | D2, D10 (Phase 4.2b) |
| Asyncify family, every item failed | `isError:false` | `isError:true` | D4 |
| Asyncify family, some items failed | `isError:false` | `isError:false`, status `PartialSuccess`, typed per-item list | D4 |
| Asyncify family, nothing to do (empty target list, `AsyncifyTools.cs:389-392, 613, 695, 781, 849, 914`) | `isError:false` | `isError:false`, status `Success`, zero counts; the existing `ReviewRequired` directive stays | D30 |
| Asyncify phases using `OperationSummary` (`AsyncifyTools.cs:1824, 2028`), some items failed | payload `IsError` true on any failed or blocked item (`OperationSummary.cs:64`) | payload `IsError` false, `PartialSuccess`; `NoProgress` and all-failed stay errors | D4 |
| Refused writes with write-safety findings | findings lifted to the top-level `findings` | typed `findings` inside the error body | D40 |
| `Search` symbol mode and `LocateSymbol`, zero hits | `isError:true NotFound` | `isError:false`, zero-hit hints | D15, D27 |
| Plain-text refusals (argument validation, unrecoverable breaker, orientation breaker) | text body, no code | `isError:true` envelope with `errorCode` (`InvalidArgument` for argument validation) | D29, D52 |
| Unmapped write refusals (`WholeFileWriteService.cs:1385, 1528`, `WorkspaceFileEditService.cs:1623`), MsAugment failure (`CodeTransformTools.cs:1372`), ScanTools failure text in `successData` (`ScanTools.cs:694, 798, 905`) | inconsistent | follow D1 through D6 (payload outcome) or `Fail` | D1, D6, D10 |
| `DescribeAdvancedToolOptions`, uncovered tool | `isError:false` with a `ResultError` in the payload | `isError:false`, `hasOptionsTable:false`, `coveredTools`, hint | D37 |
| Attribute batch, no-effect items | per-item list only in message text | typed per-item list on the payload | D4, item 6 |
| Any error with facts (from step 6) | facts appended to `message` | facts rendered into `hints` | D35 |
| Every response | `workspaceVersion` on 24 code paths | on every response | D21 |
| Every response | `hasMoreData:false` always written | omitted unless true | D19 |

### 5. Steps (D60; replaces the D50 order)

Rules for every step:

- One wire change or none; a mechanical edit and a behaviour change are never in the same change.
- The central owner is added first, then the hand-set sites are deleted file by file.
- A ratchet test lets the count of the old pattern only fall.
- The build is green and no test fails after each change (D51), and the work can stop after any step.
- Codes first: each distinct failure on a path has its own code or typed field before the path is restructured (D64).
- A broken check on message text becomes a check on the code or field, not on the new wording (D64).

Counts are text searches of 2026-12-06; each plan re-measures its own.

| Step | One issue | Sites | Wire change | Decisions |
| --- | --- | --- | --- | --- |
| 0 | DONE 2026-12-06. Golden tests of today's responses through the real filters and marshaller | tests only, about 120 lines of harness plus goldens | none | design in the superseded step-1 plan draft (its Q8, Q9) |
| 1 | DONE 2026-12-06. Failures reported as success: three unmapped write refusals and `GenerateToStringSafe` | `WholeFileWriteService.cs:1385, 1528`, `WorkspaceFileEditService.cs:1623`, `CodeTransformTools.cs:1375` | `isError` on those paths | D1, D6 |
| 2 | DONE 2026-12-07. `workspaceVersion` has one owner, with `launchWarning` and `isServerBinaryStale` read at send time | as built: one outer call filter (`TransportStamp`) appends all three to every JSON object body; the envelope properties and the 24 hand stamps are deleted | on every JSON response | D16, D21 |
| 3 | DONE 2026-12-07 (wrapper `ToolCall.RunAsync` in `Tools.Core`). Layering pilot (the text-check ratchet is built separately, ahead of this step; its plan settles the other counts of item 75): the wrapper, `TypePlacementService` returns DTOs, and an envelope-reference ratchet over `Services.*` and `Engines.*` (D65) | 6 envelope sites, the service and `TypePlacementTools`, 13 test reads, one new ratchet test and its baseline file | none, except wording (D63) | D10, D60, D61, D63, D64, D65 |
| 4 | DONE 2026-12-07. Three plain-text refusals become envelopes with a code | `BreakerFilters.cs:102`, the orientation breaker and argument validation in `ServiceRegistrationExtensionsBasic.cs` | those three bodies | D29, D52 |
| 5 | One `isError` rule, one tool family per change: `ScanTools`; Asyncify and the batch tools; `Search` symbol mode and `LocateSymbol` with zero hits; Build and RunTest with Phase 4.2b | per family | `isError` of that family | D1, D2, D4, D6, D9, D15, D27, D30 |
| 6 | Plan 1 (`Paging` hints, `hasMoreData`, `totalRecords`/`listSummary`, `readScope`, payload `workspaceVersion` copies) implemented 2026-12-08, full-suite run pending; plan 2 (`statusMessage`, `warningDetails`, `findings`) not designed. Transport fields out of services, one per change: `Paging` hints (`GetFileOutline`, `OutlineGrouper`, `SequencePager`; no key, page cuts may move), `hasMoreData` (13 setters), `warningDetails` (18), top-level `findings` (about 30), `totalRecords` with `listSummary` (31 or more), `statusMessage` (56; about 183 test lines) | per field | that key | D5, D17-D20, D34, D40, D62 |
| 7 | The other services return DTOs, smallest first, one per change | 2 to 98 sites per service, 487 in `Services.Basic` in all | none | D10, D53, D60, D61 |
| 8 | Decide again: stamp filters, the typed pipeline (D47), the single `data` slot (D44) | not planned | - | D44, D47 |

- Step 6 comes before step 7 because a service that sets no transport field converts almost mechanically.
- Step 5, batch tools: `QualifyCrefsSummary.IsError` (`QualifyCrefsReport.cs:92`) and the same pattern at
  `TestCategoryApplyReport.cs:94` can be true while the envelope says success. They belong to the disagreements of
  Appendix D, which does not list them.
- Step 7 order by envelope sites: `DocumentationService` 2 (has a second, bare-DTO path, so not first despite its size),
  `QualifyCrefsService` 4, `TestCategoryTaggingService` 5, `NamedArgumentsService` 6, up to `WholeFileWriteService` 50,
  `WorkspaceFileEditService` 67 and `RefactoringStructuralService` 98.

Where the content of the old D50 steps goes (defaults; a step plan may refine them, D59):

| Old step | Now |
| --- | --- |
| 1 | `Ok`/`Fail` factories: 3. Refusals: 4. `Code` on `IOperationResult`, code constants, D6/D37 sweep ratchet: 5. Generic collapse (Q19), `Data`/`Error` rename (D23), stage contract, writer: 8 |
| 2 | Central `workspaceVersion`, launch warning: 2. Payload copies of `workspaceVersion`: 6. Typed stages, `CodeSource`: 8 |
| 3 | `GenerateToStringSafe` and the write refusals: 1. The other status rules: 5. Not-found evidence notes to hints: 6, with `findings` |
| 4 | Field moves and `readScope` (D14): 6. `ToolOptionsResult` (D37): 5. Named DTOs (D53): 7. Node phase, D56-D58: 8 |
| 5 | 5, together with Phase 4.2b |
| 6 | 8 |
| 7 | 7, replaced by the conversion to DTOs; `Ok`/`Fail` is used inside the wrapper |

### 6. Key tests per decision

Indicative; each step's `plan-design` session finalizes names, fixtures and pass criteria. All in-process (envelope and
stage code needs no workspace), except where noted. No `Tests.Rendering` project exists; Rendering code is tested from
Tests.Server. Debug lines are never asserted; the counters are. Pipeline tests (stage order, holder flow, writer
equivalence, neutral paths and budget, reader, single-slot writer) are in the pipeline proposal.

| Decision | Step | Test (class) | Asserts |
| --- | --- | --- | --- |
| D10 | 1 | new `EnvelopeInvariantTests` (Tests.Server) | `Ok`/`Fail` set exactly one of `Data`/`Error`; ratchet count of `[Obsolete]` constructor uses only falls |
| D6, D28, D39, D45, D51 | 3 | new `IsErrorDerivationTests` (Tests.Server) | getter `IsError` equals `IOperationResult.IsError`; `Ok(plain)` false; `Fail` true; neither set gives `isError:true`, `Code` `UnknownError`, `CodeSource` `NothingSet`; `IsError` payload with null `Code` gives `UnknownError`, `CodeSource` `NullPayloadCode`; a flag error over a plain payload gives `CodeSource` `FlagOverPlain` |
| D39, D45 emission | 2 | telemetry stage test (Tests.Server) | `CodeSource` is recorded exactly once per call, from the typed envelope |
| D31, D41 residue | 1 | new wire-key test (Tests.Server) | every top-level key the writer emits comes from the wire-key or stamp-key constants; no two constants share a value |
| D1 | 3, 5 | covered by the D4, D9 and D30 rows | goal not met is `isError:true`, a contract-allowed partial or an empty batch is `isError:false` |
| D6, D37 sweep | 1, 4 | extend `ToolReturnShapeRatchetTests` (baseline `docs/known-untyped-tool-returns.txt`) | no hand-set flag on `IOperationResult` payloads; no `ResultError` member on a payload type (ratchet in step 1, empty by step 4) |
| D53 | 4 | the same ratchet | anonymous-object payload count is 0 |
| D4 | 3 | `ResultStatusTests` (Tests.Basic) | `FromFailureCount` gives `Success`/`PartialSuccess`/`Failed`; `PartialSuccess.IsErrorStatus()` false; flips `:636 PartialFailure_IsAnErrorStatus` and `:625, 665, 731, 754, 777, 960`, `AdvancedResultStatusTests.cs:252, 308` |
| D4 Asyncify, D30 | 3 | Asyncify tool tests (Tests.Asyncify) | all-failed batch `isError:true`; partial `isError:false` with typed failures; `BatchResultSummary` `Status` from `FromFailureCount`; `OperationSummary` partial is `PartialSuccess`; empty target list (all six returns) `isError:false`, `Status` `Success`, zero counts, `ReviewRequired` directive present |
| D5, D34, D40 | 4 | `AppliedChangeSummary` and `ResultError` serialization tests (Tests.Server) | write-safety findings appear as typed records (source, severity) on the payload, refusal findings inside the error body; no top-level `findings` key after step 4 |
| D7, D29, D43, D52 | 1, 3 | new `TopLevelErrorCodeTests` (Tests.Server) | step 1: every `isError:true` envelope has a non-null `Code` for `ResultError` bodies and the three refusals (`InvalidArgument` for argument validation); step 3: `IOperationResult` payload failures and Asyncify batch failures carry their specific code, not `Exception`; wire placement at the top level is asserted by the pipeline proposal's `SingleSlotWriterTests` |
| D9 | 5 | `RunTestTests` (project Tests.Tools.Basic.BuildRunTest, folder `...BuildRunTestTests`; existing OutOfProcess fixture, it runs `dotnet test`) | failed run `isError:true`, `errorCode` `TestRunFailed`; flips `:89, 116, 190, 261, 280, 296, 313, 331, 348, 366, 387, 445, 561`; `:139`, `:212` unchanged; text asserts at `:120, :143` move to the shared constant |
| D2 (Build/RunTest) | 5 | `BuildToolResultShapeTests` (`:70-157`) and `RunTestTests` | payload only, `Error` null on a red build or test run |
| D8 | - | none: no latch or breaker behaviour change | - |
| D18 readers | 4 | `LargeResultOffloadFilter` and orientation-breaker tests (Tests.Server) | they read counts from the shared DTO, not `totalRecords`/`listSummary` |
| D14, D17, D18, D20 | 4 | typed tool-level asserts (Tests.Tools.Basic) plus goldens via `scripts/New-WireResultGoldens.ps1` | `readScope` member; caveat facts present as hints; counts on the shared DTO; domain warning lists still on Build/Test/Git DTOs |
| D15, D27 | 3 | Search and LocateSymbol tool tests (Tests.Tools.Basic) | symbol mode and LocateSymbol zero hits `isError:false` with zero-hit hint; not-found evidence notes appear in `hints`, not `findings`; misses in GetMethodSource, ReadFile, GetFileOutline and InspectSymbol stay `isError:true` with their codes |
| D16 | 2 | `LaunchBuildMarker` test (Tests.Tools.Basic) | a discarded envelope does not consume the launch warning; `isServerBinaryStale` and `launchWarning` are read at send time (a value changed after the envelope was built is the one emitted); needs a seam because `IsServerProcess()` is false in the test host |
| D19 | 4 | `ToolResultMarshaller*Tests` (Tests.Server) | `IPagedResult` copied up; cut wins; `hasMoreData` omitted when false |
| D21 | 2 | new emission test plus `McpServerStatusWireSizeTests` | every response, including a thrown failure and a refusal, carries `workspaceVersion`; size budget re-checked |
| D32, D41 | 2, 3 | serialization tests (Tests.Server) | no payload `isError` key from `MsAugmentResult`, `ApplyChangesResult`, `DiagnosticReport`, `OutParamConversionResult`; no `errorCode` from `MsAugmentResult`; no payload `workspaceVersion` from `AppliedChangeSummary`, `ApplyChangesResult` or the `McpServerStatus` payload |
| D35 | 6 | error rendering test (Tests.Server) | error facts appear in `hints`, `message` without appended sentences |
| D36, D45 | 1 | constant test (Tests.Basic) | the five literal codes resolve to `ToolErrorCode` constants (no literal left: Search in the plan's Done-when); `ToolTelemetry.UnknownErrorCode == ToolErrorCode.UnknownError` |
| D37 | 4 | `DescribeAdvancedToolOptionsToolTests` (Tests.Tools.Advanced) | uncovered tool: `isError:false`, `hasOptionsTable:false`, `coveredTools` non-empty |

### 7. Eval decision rule (D25, D55)

- Step 3 (status rules) and step 6 (swap, D55) each get a comparison: arms before versus after by pinned commits, on the
  scenarios that reach the changed behaviour: Build and RunTest (`PlanImplementVerifyAgentTests`,
  `StopAdherenceControlRunTestTests`, `RunTestOnFixtureTests`), paging (`LargeResultPagingAgentTests`), queries and lookups
  with misses (scenario chosen in the plan session).
- Outcome to action: no regression on any scenario keeps the change; a regression on a named scenario parks it with a
  failure trace (`failure-analysis` skill); a floor or ceiling cell, or a scenario that cannot reach the changed branch,
  is uninformative and the scenario is redesigned before deciding. Error totals (`Parse-AgentLog.ps1`, which counts the
  "Tool FAILED" lines `ModelAgentRunner` writes from `isError`) are compared with D9, D15, D27 and D29 accounted for,
  because they change by definition. A parked step 6 leaves `NestedWriter` in place.
- Exact rounds, hosts, pinned commits and thresholds are set in the step 3 and step 6 plan sessions from the baseline of
  that time.

## Alternatives considered, not pursued

- **Simplest version: keep the nested wire, do only steps 1-4 (old numbers).** In effect chosen by D60, with the conversion of
  the services added. One `isError` rule and central transport fields fix every
  inconsistency in "Motivation". It is the order of work anyway: if step 6 parks on its eval (section 7), this is what
  remains, with `NestedWriter` as the writer.
- **Flat wire (payload members spread to the top level; D13 and D33 before D44).** Saves one nesting level, but payload
  members then share a namespace with transport keys: it needs a reserved set, a sweep, a nest-on-collision guard with a
  fixed key, path rewriting to the root, a rule for non-object payloads, and it makes payload `message`/`detail` (Git,
  Build) indistinguishable from error text. Readiness rounds 2 and 3 found most of their blocking findings there. Replaced
  by the single `data` slot (D44). With the pipeline proposal it is one writer away if ever wanted.
- **An outermost JSON rename filter with a rollout option (D13, D22):** replaced by the typed pipeline (D47); see the
  pipeline proposal's alternatives.
- **C# 15 union `Success(T) | Error(ResultError)`.** Preview-only (.NET 11, `LangVersion preview`, polyfills; repo is
  net10/C# 14 with `allowPrerelease: false`); boxes; no documented System.Text.Json support. It forces each return site to
  pick success or error, which is how Build and RunTest diverged; the shared transport fields would sit on a wrapper anyway;
  the exhaustiveness check helps one consumer (the marshaller). Unions stay a candidate for multi-shape success payloads
  only ([proposal_csharp15_union_types_for_tool_payloads.md](proposal_csharp15_union_types_for_tool_payloads.md)).

## Risks and open decisions

72. SETTLED 2026-12-06 (D60, D61): option A, amended. Considered: (B) edge transform, a fixed internal form plus one swappable
    outermost shape filter; (C) the typed pipeline as approved. Both only pay off when the wire shape changes, which is step 8.
73. SETTLED 2026-12-07 (step 5 plan, Q2): an `isError:true` response with no `errorData` carries a top-level `errorCode`,
    and the readers move with it. Amends D44 and D7. The same plan's Decision section also amends: D51/D25 (the RunTest
    status change is in step 5, not Phase 4.2b), D28/D51/D6 (`IsError` is derived; the flag is not `[Obsolete]` and has no
    ratchet), and section 7 with the eval parts of D25/D55 (no eval for step 5).
74. PARTLY SETTLED 2026-12-08 (step 6 plan 1, S6; amends D19): tools report domain facts in the payload, only the
    marshaller and `GetLargeResult` write `hasMoreData` and `nextOffset`, and `IPagedResult` is not built. Still OPEN:
    whether the `[ResultRecords]` markers on DTOs are still needed (not analysed).
75. SETTLED (D64; the other counts 2026-12-07: the two recommended ratchets are built, no printed totals). The text-check ratchet is built separately, ahead of step 3 (owner, 2026-12-06): all message text checks,
    per test file, only falling. The rules for tests are in
    [reference_nunit5_test_conventions.md](../references/reference_nunit5_test_conventions.md), "What to assert".
    The recommendation that was open for the step-3 plan: two more that only fall (code checks against a string literal instead
    of the constant, production uses of `ToolErrorCode.Exception`), and the number of code checks and the totals per test project
    printed but not enforced. A count of code checks cannot be a ratchet that only rises: merging or deleting tests lowers it for
    good reasons.
76. SETTLED 2026-12-08 (step 6 plan 2, S5-S8; replaces D15 for evidence notes, D17 and D20, and the `statusMessage`,
    `warningDetails` and `findings` rows of section 2): text that does not repeat a field moves into an `otherData` list on
    the payload or the error body, not into Caveat hints; content with no clear home stays on the payload for later pruning.

Before Q72 these were settled: Q1-Q67 are settled in the Decision log (Q53, Q56, Q58, Q60 and Q62 moved to the pipeline proposal by
D47; Q49 and Q51 void by D44). Implementer defaults and investigation records:

- Q19 DEF (step 1): collapse `<TSuccess,TError>` to `<T>` and delete `MigrationEnvelope<T>`.
- Q29 DEF (step 1): the `"successData"`, `"errorData"`, `"isError"` literals in 20+ production files go through the
  `LargeResultHelper` key constants (:32-38) (checklist item 2).
- Q30 DEF (step 4): the shared "returned N of M" DTO follows `dto-conventions` reuse-first; candidates `ListSummary`
  (`SummarizeListResult.cs`) and `PagingHints` are checked before a new type.
- Q21 INV (for Q1), done 2026-12-05. ATOMIC (reject before any write, `isError:true`): modifier, attribute and baseType
  batches (`DeclarationModifierEngine.cs:326, 465, 1029`), ReplaceSnippet batch (`WorkspaceFileEditService.cs:2524-2536`),
  ApplyDiff/ApplyUnifiedDiff (`DiffEngine.cs`, `DiffApplyException.FailedHunks`), and the 14 multi-file writers through
  `ValidateAndApplyService.cs:169` (`rollbackOnPartialFailure: true`; rollback `PersistentWorkspaceManager.cs:2452-2480`).
  Attribute batch no-effect items: success with the per-item list only in message text (`RefactoringStructuralService.cs:491`).
  BEST-EFFORT (successful items persist): the Asyncify family (bridge, uplift, propagate-CT, asyncifyLoop, add-CT, phases),
  which returns `isError:false` on the success path even when every item failed (`AsyncifyTools.cs:1263`; :389-392, :613,
  :695, :781, :849 and :914 are the early returns for an empty target list, D30); `tagTestCategories` across projects
  (`TestCategoryApplyEngine.cs:40-61`, wire `isError` not traced). `PartialFailure` maps to code `Exception`
  (`EditOutcomeExtensions.cs:28`). `FromFailureCount`: 8 production calls, 3 test; `PartialFailure`: 2 production, 9 test.
- Q22 INV (for Q6), done 2026-12-05: typed non-object payloads are rare (11 `List<T>` sites, e.g. `WorkspaceTools.cs:130, 397`;
  13 `string` sites, e.g. `IntelligenceTools.cs:214`, `AdminTools.cs:59, 120`); no dictionary, scalar or array payloads;
  8 anonymous objects (`SymbolNavigationService.cs:320`, `NamedArgumentsService.cs:99`, `SemanticFindReplaceService.cs:166`,
  `CoreRefactoringService.cs:432`, `RefactoringSignatureService.cs:314`). The 665 `<object>` sites are not classifiable
  statically; under the `data` slot any JSON value is valid (D44, D53), so no runtime guard is needed.
- Q27 INV, done 2026-12-05: query modes (Search text/references/callers/implementations, QuerySymbolRelationships) already
  return `isError:false` with zero rows (`WorkspaceReadNavigationService.cs:1309`, `SymbolRelationshipService.cs:115`);
  `Search` symbol mode returns `isError:true` NotFound (`SymbolNavigationService.cs:120`) despite the tool text "Zero matches
  is not an error"; targeted lookups return `NotFound`, `MethodNotFound` or `FileNotFound`. Not-found notes attach in
  `ToolResultMarshaller.WithNotFoundNotes` (:167-183) and `CallToolFailureHandler` (:86), gated on those three codes
  (`NotFoundEvidence.cs:36-71`); zero-hit notes for queries come from `AddZeroHitEvidence`
  (`WorkspaceReadNavigationService.cs:1376-1400`).
- Out of scope, logged: `"Next step: "` versus `"Next: "` extraction split (`NextStepText.cs:7`, `ToolLoopLatch.cs:124`,
  `LoopAssist.cs:257`); `ModelAgentRunner` signature fallback hashing a per-call id (:969-985).

## Cost / risk

- **Size.** 955 envelope construction sites (689 construct `<object>`; 665 lines match `SentinelCallToolResult<object>`
  including declarations), 554 `ErrorData =` sites, 24 `workspaceVersion` stamps, 13 `hasMoreData` sites, 56
  `statusMessage`, 31 `totalRecords`, 18 `warningDetails`; about 2,900 typed test reads (renamed by two `RenameSymbol`
  calls) and 757 wire-form test lines (rewritten once, at step 6). This proposal's effort: step 1 M (beside the pipeline's
  L), step 2 S, step 3 S-M, step 4 L, step 6 S, step 7 L but mechanical (a playbook).
- **Model behaviour.** D9 and D15 change `isError` for RunTest and `Search` symbol mode; there is no evidence yet on how
  either affects models (D9 trade-off). The eval rule (section 7) decides keep or park.
- **Loop latch.** Red RunTest now counts toward the opt-in latch (`TripThreshold = 2`) when repeated with no change in
  between; accepted (D8); the latch redesign is its own item.
- **Concurrency.** Phase 4.2b owns the Build/RunTest DTOs. The large Services.Basic classes (`WorkspaceFileEditService`
  2,771 lines, `WorkspaceReadNavigationService` 2,213, `AsyncifyTools` 4,055, `WholeFileWriteService` 1,603) get mostly
  deletions; each plan checks for an in-progress split of them first.
- **Makes harder.** Adding a new envelope-level field now requires a wire-key constant, a `Transport` member or getter and
  a row in the ownership table; intended. Payload members never need checking against transport keys (D44).

## Related

- Builds on: [proposal_typed_response_pipeline_wire_writer.md](closed/proposal_typed_response_pipeline_wire_writer.md) (D47, D50).
- Folds in: [proposal_result_status_and_code_on_the_wire.md](closed/proposal_result_status_and_code_on_the_wire.md),
  [proposal_envelope_field_promotion.md](closed/proposal_envelope_field_promotion.md),
  [proposal_csharp15_union_types_for_tool_payloads.md](proposal_csharp15_union_types_for_tool_payloads.md) (multi-shape
  payloads only), the result side of
  [proposal_throw_typed_exceptions_not_failure_results.md](proposal_throw_typed_exceptions_not_failure_results.md).
- Stays separate (D24): [proposal_envelope_workspace_changed_flag.md](proposal_envelope_workspace_changed_flag.md).
- Error codes: [plan_error_codes_follow_cause.md](../plans/closed/plan_error_codes_follow_cause.md) (codes follow the cause; D29
  batch codes and D36 literal-code constants extend it).
- Reopens: Phase 4.1r D39/D40 (error facts appended to `message`), by D35, effective at step 6.
- Background: [closed/proposal_structuredcontent_rollout.md](closed/proposal_structuredcontent_rollout.md) (no
  `outputSchema`; the declared result type does not reach the wire);
  [plan_shared_tool_execution_pipeline.md](../plans/closed/plan_shared_tool_execution_pipeline.md) (parked).
- Follows: Phase 4.1r ([plan_render_hints_at_top_layer.md](../plans/closed/plan_render_hints_at_top_layer.md)).
  Follows: Phase 4.1c ([plan_git_hints_onto_fact_channel.md](../plans/closed/plan_git_hints_onto_fact_channel.md), implemented).
- Followed by: Phase 4.2b (Build/RunTest DTOs), step 5 of D50.
