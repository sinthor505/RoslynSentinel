# Result envelope: one payload, centrally owned transport fields, a single data slot on the wire

**Status:** DRAFT 2026-12-06. plan-design phase 4 done: 0 of 67 questions open (D47-D55); Q53, Q56, Q58, Q60, Q62 moved to the new pipeline proposal (D47). Next: write the pipeline proposal, cut this one back to the ownership rules per D47/D50, apply round-4 fixes, readiness round 5. Roadmap Phase 4.1e.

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

Goal: decide which layer owns every envelope field, a single rule for `isError`, a single-slot wire shape (D44; the file
name keeps the earlier "flat wire" working title), and a migration that keeps every slice before the flip text-neutral. Non-goals: success-versus-error union types; numeric
error codes; the Build/RunTest DTO rework itself (Phase 4.2b, which follows the rule set here); moving the envelope family
out of `Common` (hub sweep, Phase 6); hint rendering (Phase 4.1r, done); Git error-code renames (agreed with the 4.1c
session). Output of this session: this proposal, APPROVED; the plan(s) are written in a later `plan-design` session.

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

- Built: see "Proposal" (all decided, D1-D45).
- Left out: loop-latch and breaker changes (D8); `ErrorClass` (D36, moves to the latch redesign); success-versus-error
  unions (D2); pre-existing versus new test failures (D9); the workspace-changed flag (D24); the single slot inside the pipeline (later, D13, D44).
- Exceptions: checklist item 4, new code in `Common` (D26, extended by D31).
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
  loop-latch refusal, `OffloadPointerResult`, halt and stale stamps). No `outputSchema` is emitted.
- **Readers of nested names.** Pagers (`ResultPager.cs:49-50`, `SequencePager.cs:37`, `SequenceMessages.cs:38-76`),
  `LargeResultHelper.IsErrorOnlyBody` (:86-101), `ToolResultMarshaller` (10 lines), `GetLargeResult` paths
  (`WorkspaceReadNavigationService.cs:1772-2018`), `OutlineGrouper.cs:14` (an engine owning a wire path),
  `ResidualMentionSummarizer` (hand-writes `{isError, successData}`), `LargeResultOffloadFilter.cs:165-250`.
  `errorData.*` readers on the hot path: `LoopLatchFilter.cs:93-115`, `ToolLoopLatch.cs:195-220`,
  `ToolTelemetryRecorder.cs:75-120`, `AdminTools.cs:528`. Top-level `isError` only (unchanged by the flip, kept on the
  reader list for the D22 check): `SubAgentChildServerLauncher.cs:490`, `ConsoleMode.cs:441`.
  AgentLoop: `ModelAgentRunner.cs:969-1110`, `AgentTranscript.cs:590-605`, `LoopAssist.cs:285-310`,
  `SubAgentEvalResult.cs:228-262` (requires inline `successData`). Shared key constants exist (`LargeResultHelper` :32-38,
  10 users) but the literals repeat in 20+ files.
- **Non-C# readers.** 27 functional files (15 `.ps1` with 86 occurrences of the envelope key names; a broad pattern finds 18
  `.ps1` files with 155 occurrences; hooks test, 5 `Tests.Server/Resources/Golden/*.json` from
  `scripts/New-WireResultGoldens.ps1`, 4 ErrorVariants transcripts, 2 tool-surface `_catalog.json`, 2 eval-review fixtures).
  `Parse-AgentLog.ps1` counts the "Tool succeeded" / "Tool FAILED" log lines, which `ModelAgentRunner` writes from `isError`.
- **Tests.** 757 wire-form string lines; about 2,900 typed `.SuccessData`/`.ErrorData` reads (Tools.Basic about 1,700).
  D9 flips `RunTestTests.cs:89, 116, 190, 261, 280, 296, 313, 331, 348, 366, 387` (`!result.IsError` asserts; text asserts
  at :120 and :143) and `SubAgentEvalResultTests.cs:13-25` (Tests.Harness, namespace `Tests.SubAgent`); D4 flips `ResultStatusTests.cs:636` `PartialFailure_IsAnErrorStatus` and seven related
  tests, plus `AdvancedResultStatusTests.cs:252, 308`; `BuildToolResultShapeTests.cs:70-157` cast `SuccessData`.
  `ToolTelemetryFilterOrderTests.cs:46` pins `names[0] == "AgentIdentity"` (from `CallToolFilterNames`) and changes when the
  `WireShape` filter becomes outermost. `MigrationEnvelope<T>` has test use (`Tests.Asyncify/MigrationScanResultTests.cs:137,
  139`) that its deletion updates. `ToolReturnShapeRatchetTests` (baseline `docs/known-untyped-tool-returns.txt`, 84 entries) already sweeps tool return types. No sweep of payload names against envelope names exists; the model is
  `OperationResultFactsTests.NoFactsMemberReachableFromWireSchema` (:38-74).
- **isError consumers under D1 (3-5 red RunTest calls).** Loop latch (opt-in, `TripThreshold = 2`, cleared by any success
  in between): latches two back-to-back identical reds, as it already does for red Build. Harness breaker: 3 consecutive
  identical failures, reset by any non-error call. `ErrorPolicyFilter`: only not-found codes classify, no effect.
  Telemetry: counts only. `AssertWithinBudget` per-tool budgets (4-5) are consumed by reds. Journal hook: red RunTest
  becomes PostToolUseFailure, as Build already is. No wire field separates "goal not met" from "call failed": the codes
  exist (`BuildFailed`, `TestRunFailed`) but `BuildResult.Code`/`TestRunResult.Code` are `[JsonIgnore]`.
- **Payload names that collide with envelope names.** `ComprehensiveHealthReport` (`hasMoreData`, `statusMessage`),
  `AppliedChangeSummary.workspaceVersion`, `McpServerStatus` payload `workspaceVersion`, `EnvelopePageResult`
  (`hasMoreData`, `nextOffset`), `StackOverflowReport.findings` (other type), `ReadEnvelope` (member named `envelope`),
  `ToolOptionsResult.error`; serialized payload `isError` on `MsAugmentResult`, `DiagnosticReport`,
  `OutParamRefactoringEngine` result, `ApplyChangesResult` (wire reach of the last three unverified).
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
- **Option entry point.** A server option is a `[StartupSettingGroup]` class with `StartupSetting.Enum<T>(..., SettingScope.Server,
  SettingKind.Live)`, as `ResultMarshallerOptions` (`ResultMarshallerOptions.cs:24-32`). Stored `Envelope` files are kept
  7 days, so stored results stay nested across a flip.

## Proposal

All of this section is decided (D1-D45); each line names its decision.

### 1. The envelope model (C#)

- One generic, `SentinelCallToolResult<T>`; `<TSuccess,TError>` collapses into it (Q19) and `MigrationEnvelope<T>` is deleted.
- It holds `Data` (T) or `Error` (`ResultError`), exactly one, through `Ok(T)`/`Fail(ResultError)` and implicit
  conversions from `T` and `ResultError` (D10). The properties are today's `SuccessData`/`ErrorData`, renamed with
  `RenameSymbol` (D23 as amended by D44), their JSON keys pinned to `successData`/`errorData` through the `LargeResultHelper`
  constants (Q29); in `single` mode the edge filter renames whichever is set to `data` (section 3).
- D10 migration route: the factories are added beside today's public constructor and object initializers, which become
  `[Obsolete("Use Ok/Fail")]` until their callers have moved (CS0618 expected meanwhile); the invariant test starts as a
  ratchet over today's both-set sites; Build and RunTest are excepted until Phase 4.2b. The constructor turns private last.
- `ResultError` is used only when no domain object exists (not loaded, bad argument, a named target that does not exist).
  A domain failure (red build, red test run, an Asyncify batch with nothing written) is a payload whose
  `IOperationResult.Status` says so (D2, D9, D4).
- `isError` and `errorCode` are getters on the envelope (D28). End state: `IsError => Data is IOperationResult r ?
  r.IsError : Error is not null`, and `true` with `errorCode` `UnknownError` plus a counter when neither is set
  (fail-closed, D39, D45); an `IsError` payload with a null `Code` also yields `UnknownError` (D45); the envelope's existing `[JsonIgnore] Code` (`SentinelCallToolResult.cs:335`) becomes the error-code getter,
  `Code => Data is IOperationResult r ? r.Code : Error?.ErrorCode` (no second member; wire key `errorCode`). `Ok(T)` of a plain payload is `false`.
  Staging (D38): the settable flag becomes `[Obsolete]` and stays authoritative in P1, the getter only counting
  disagreements; P2 switches to payload-wins after fixing the known disagreements; Build and RunTest stay on the flag until
  Phase 4.2b. While the flag exists it decides plain payloads, and P1's runtime collector counts flag-error-over-plain-
  payload sites for P2 (D39).
- `IOperationResult` gains `string? Code => null`, a default interface member (D29, D43); the 67 implementers compile
  unchanged and existing `[JsonIgnore] Code` members satisfy it. Batch DTOs return a specific code instead of `Exception`;
  plain-text refusals (argument validation, `ServiceRegistrationExtensionsBasic.cs` around :1300) become
  `Fail(new ResultError(ToolErrorCode.InvalidArgument, ...))`.
- `ResultStatus.PartialFailure` is renamed `PartialSuccess` and is not an error status; `FromFailureCount` returns
  `Success` (also for an empty batch, D30), `PartialSuccess` (some written, some failed) or `Failed` (nothing written) (D4).
  The 8 types that call it derive `IsError` from `Status` (`Status.IsErrorStatus()`), not from their counts.
  `OperationSummary` (`OperationSummary.cs:60-70`, partial case `PartialProgress`, callers `AsyncifyTools.cs:1824, 2028`)
  follows the same rule, so its partial case becomes non-error.
- `ToolErrorCode` gains constants for the literal codes `MethodNotFound`, `FileNotFound`, `NoOperationBlobFound`,
  `NoReversibleItems` (D36, checklist item 2), plus `UnknownError` (D45), which `ToolTelemetry.UnknownErrorCode` references. No `ErrorClass` in 4.1e (D36).
- `IFindingsEnvelope` is deleted in P3 once its three feeds have moved: write-safety findings to the `AppliedChangeSummary`
  payload (D34), refusal findings serialized in the error body from `ResultError.Findings` (D40), and not-found evidence to
  hints (D15). The top-level `findings` key then leaves the nested wire (D5); `findings` inside a payload or an error body
  is domain data.
- In `Common` (D26 as amended by D31 and D36): `IPagedResult`, the factories and invariant, the shared count DTO, the
  wire-key constants (Q29 extended with `data`, D44), the stamp-key constants and one dual-shape wire reader.

### 2. Field ownership

| Wire field | Owner | Set by | Decision |
| --- | --- | --- | --- |
| `isError` | derived | envelope getter, from the payload (`IOperationResult`) or the error | D1, D6, D9, D28 |
| `errorCode` (top level) | domain | envelope getter: `IOperationResult.Code` or `ResultError.ErrorCode` | D7, D29, D43 |
| `message`, `detail`, `structuredDetail`, `findings` (error body) | domain, error-only | `ResultError` (service or `CallToolFailureHandler`); `findings` typed (source, message, severity) | D10, D16, D40 |
| payload properties | domain | the tool's DTO (always a JSON object; no `ResultError` member) | D2, D11, D37 |
| `hints` | transport | Rendering from facts (success and, from P4, error side); also not-found and zero-hit evidence, caveats, cut and offload warnings | D15, D16, D17, D20, D35 |
| `hasMoreData`, `nextOffset` | transport | emission point from `IPagedResult`, or the marshaller's cut (cut wins); omitted when there is no more | D19 |
| `largeResult` | transport | marshaller (also carries the cut's own counts) | D16, D18 |
| `workspaceVersion` | transport | emission point, `IWorkspaceManager.WorkspaceVersion` after the call, on every response | D21 |
| `isServerBinaryStale`, `launchWarning` | transport | emission point, taken at send time | D16 |
| halt and stale stamps | transport | the existing filters | D16 |
| `findings` (top level) | removed | payload-owned findings stay in their DTOs; write-safety findings serialized as typed `Finding` records on `AppliedChangeSummary`; refusal findings in the error body | D5, D34, D40 |
| `statusMessage` | removed | caveats become Caveat hints; repeated counts dropped | D17 |
| `totalRecords`, `listSummary` | removed | counts live in the payload through one shared DTO (reuse-first, Q30) | D18 |
| `warningDetails` | removed | free-text caveats become Caveat hints; domain warning lists stay on their DTOs | D20 |

### 3. The single-slot wire (D44)

- Shape: transport fields at the top level, all tool data under one key `data`. On success `data` holds the payload; on a
  failure with no domain object it holds the `ResultError` (`message`, `detail`, `structuredDetail`, `findings`); a domain
  failure (red build) is a payload in `data` with `isError:true`. Payload members can never collide with transport keys, so
  no payload name is reserved and non-object payloads (lists, strings) need no special case.
- One outermost call filter, registered in Server.Advanced, calls a slot-rename function in `RoslynSentinel.Rendering`
  (D13, D44). Inside the pipeline everything stays in today's nested form: marshaller, pagers, `Detach`, stored files,
  `CallToolFailureHandler`, filter-built bodies, and the latch, telemetry and error-policy filters. The filter is always
  registered; with the D22 option at `nested` it returns the result unchanged. Its name `WireShape` goes first in
  `CallToolFilterNames` (outermost), so `AgentIdentity` moves to index 1 and the pin at `ToolTelemetryFilterOrderTests.cs:46`
  changes with it; the step needs no ambient identity.
- Rename specification:
  - Input: the first text content block whose text parses as a JSON object (the envelope body). Other content blocks are
    untouched; a result whose first text block is not a JSON object passes through unchanged.
  - `successData` or `errorData`, whichever is set, is renamed to `data` in place; every other top-level key (transport
    fields, `toolCall`, `ReplaceSnippetLimits`, halt and stale stamps, `largeResult`) keeps its value and order.
  - `errorCode` is written at the top level (D7; Q50, settled by D44); for a `ResultError` body it is not repeated inside
    `data`. In `nested` mode the top-level getter is not serialized and the code stays inside `errorData`.
  - Paths (D42 as amended by D44): the `successData.` and `errorData.` prefixes in every string under `largeResult`
    (`omitted[].path`, and `message`, which the marshaller fills with stored-result calls at `ToolResultMarshaller.cs:480`)
    and in `hints[].text` become `data.`, as `WirePathRewriter` does for file paths. Engines (`OutlineGrouper.cs:14`) and
    pagers are unchanged.
  - `OffloadPointerResult` gets the same rename.
- Wire key names (`isError`, `errorCode`, `data`, `successData`, `errorData`, `hints`, paging, `largeResult`, stamps) have one
  definition: the `LargeResultHelper` key constants (Q29) extended with `data`, plus the stamp-key constants (D31). They only
  need to be unique among themselves.
- The D12 sweep keeps two checks: no hand-set flag on `IOperationResult` payloads (D6) and no `ResultError`-typed payload
  member (D37). The reserved-name check against payload members and the nest-on-collision guard are dropped (D44).
- `GetLargeResult` accepts both path forms (`successData.x` and `data.x`) (D13, D42), so stored nested files stay readable.
- `ReadEnvelope`'s payload member `envelope` becomes `readScope` (D14).
- Examples (single slot):

```
not found:   {"isError":true,"errorCode":"MethodNotFound","data":{"message":"..."},"hints":[...],"workspaceVersion":5}
red build:   {"isError":true,"errorCode":"BuildFailed","data":{"outcome":"Failed","errorCount":3,"errors":[...]},"workspaceVersion":5}
query, 0:    {"isError":false,"data":{"results":[]},"hints":[{"kind":"Caveat","text":"..."}],"workspaceVersion":5}
paged read:  {"isError":false,"data":{"filePath":"...","source":"...","readScope":{...}},"hasMoreData":true,"nextOffset":801,"workspaceVersion":5}
list body:   {"isError":false,"data":[{"symbolName":"Foo"}],"workspaceVersion":5}
```

- Rollout (D22): server option `ROSLYNSENTINEL_WIRE_SHAPE` (`nested`/`single`, `StartupSetting`, Live, default `nested`; the
  `McpServerStatus` settings listing grows by one line). Out-of-process and cross-process readers accept both shapes first,
  through the shared dual-shape reader (D31) where they are C#: AgentLoop (`ModelAgentRunner`, `AgentTranscript`,
  `LoopAssist`, `SubAgentEvalResult`), `AdminTools.cs:528`, `SubAgentChildServerLauncher.cs:490`, `ConsoleMode.cs:441`, the
  Harness/ModelEval readers and the ResumeTranscripts JSON; plus the 15 scripts, the journal hook, goldens and eval-review
  fixtures. Then eval; flip the default; remove `nested` later. Stored results stay nested for their 7-day retention.

### 4. Behaviour changes, by tool

| Tool(s) | Today | After | Decision |
| --- | --- | --- | --- |
| RunTest, completed with failures | `isError:false` | `isError:true`, `errorCode: TestRunFailed` | D9 (Phase 4.2b) |
| Build and RunTest | both slots set | payload only | D2, D10 (Phase 4.2b) |
| Asyncify family, every item failed | `isError:false` | `isError:true` | D4 |
| Asyncify family, some items failed | `isError:false` | `isError:false`, status `PartialSuccess`, typed per-item list | D4 |
| Asyncify family, nothing to do (empty target list, `AsyncifyTools.cs:613, 695, 781, 849, 914`) | `isError:false` | `isError:false`, status `Success`, zero counts plus a hint | D30 |
| Asyncify phases using `OperationSummary` (`AsyncifyTools.cs:1824, 2028`), some items failed | payload `IsError` true on any failed or blocked item (`OperationSummary.cs:64`) | payload `IsError` false, `PartialSuccess`; `NoProgress` and all-failed stay errors | D4 |
| Refused writes with write-safety findings | findings lifted to the top-level `findings` | typed `findings` inside the error body | D40 |
| `Search` symbol mode and `LocateSymbol`, zero hits | `isError:true NotFound` | `isError:false`, zero-hit hints | D15, D27 |
| Plain-text refusals (argument validation) | text body, no code | `isError:true`, `errorCode: InvalidArgument` | D29 |
| Unmapped write refusals (`WholeFileWriteService.cs:1385, 1528`, `WorkspaceFileEditService.cs:1623`), MsAugment failure (`CodeTransformTools.cs:1372`), ScanTools failure text in `successData` (`ScanTools.cs:694, 798, 905`) | inconsistent | follow D1 through D6 (payload outcome) or `Fail` | D1, D6, D10 |
| `DescribeAdvancedToolOptions`, uncovered tool | `isError:false` with a `ResultError` in the payload | `isError:false`, `hasOptionsTable:false`, `coveredTools`, hint | D37 |
| Attribute batch, no-effect items | per-item list only in message text | typed per-item list on the payload | D4, item 6 |
| Any error with facts (from P4) | facts appended to `message` | facts rendered into `hints` | D35 |
| Every response | `workspaceVersion` on 24 code paths | on every response | D21 |
| Every response | `hasMoreData:false` always written | omitted unless true | D19 |

### 5. Plans and order (D25)

| Plan | Content | Wire effect | Depends on |
| --- | --- | --- | --- |
| P1 enabling | Q19 collapse (and `MigrationScanResultTests` use of `MigrationEnvelope<T>`); D10 factories beside the `[Obsolete]` constructor, invariant as a ratchet (Build/RunTest excepted); D23 rename and pins; Q29 key constants; D36 constants for the literal codes; D31 wire-key constants (with `data`, D44), stamp-key constants and dual-shape reader in `Common`; D6/D37 sweep (extending `ToolReturnShapeRatchetTests`), today's offenders as a ratchet baseline; D28 getters, flag `[Obsolete]` but authoritative, disagreement counter and flag-over-plain-payload collector (D38, D39); D43 `IOperationResult.Code` default member; `TakeEnvelopeWarning` and doc-comment fixes | none | none |
| P2 status rules | D38 switch to payload-wins (Build/RunTest excepted); D4 `PartialSuccess`, `IsError` from `Status` in the 8 `FromFailureCount` types and `OperationSummary`, the Asyncify fix; D30 empty batch; D15/D27 `Search` symbol mode and `LocateSymbol` zero hits; D29 batch codes and plain-text refusals to `Fail(InvalidArgument)`; the seven payload/envelope disagreements (write refusals, MsAugment `CodeTransformTools.cs:1372`, ScanTools) and the D39 collector's sites; D32: `[property: JsonIgnore]` on the positional `IsError` of `MsAugmentResult`, `ApplyChangesResult`, `DiagnosticReport` (the `OutParamRefactoringEngine` result implements `IOperationResult` if it does not yet); D41 `[JsonIgnore]` on `MsAugmentResult.ErrorCode` | `isError` on those tools | P1 |
| Phase 4.2b | Build/RunTest DTOs carry their own failure data; D9 | Build and RunTest | P1, Phase 4.2 |
| P3 field ownership | Starts after P2 (both touch `WorkspaceReadNavigationService` and `SymbolNavigationService`; sequential, not paired). Ordered slices, each moving information before removing its old carrier: (a) D21 central `workspaceVersion`, hand stamps and payload copies removed (D32, including `ApplyChangesResult.WorkspaceVersion`, D41); (b) D19 `IPagedResult`, hand-set paging moved, `hasMoreData:false` omitted, `EnvelopePageResult` and health-report duplicates `[JsonIgnore]` (D32); (c) D18 counts into the shared DTO; (d) D17/D20 caveats to hints; (e) D15 evidence notes to hints, D34 write findings onto `AppliedChangeSummary`, D40 refusal findings serialized in the error body, then `IFindingsEnvelope` deleted (D5); (f) D11 named DTOs for list, string and anonymous payloads; (g) D37 `ToolOptionsResult`, attribute batch per-item list typed; (h) D14 rename prepared. The nested wire carries the same information throughout; removals (omitted `hasMoreData:false`, `[JsonIgnore]` duplicates, `findings`) only drop repeats | same information, nested | P1 |
| P4 single-slot wire | D13/D44 `WireShape` slot-rename filter behind the D22 option; top-level `errorCode` (Q50 via D44); D42 path-prefix rewrite to `data.`; D35 error facts to hints; dual-shape readers (section 3 list); rename-overhead measurement; eval; flip the default; remove `nested` | the flip | P1-P3, Phase 4.1c pins settled, Phase 4.2b |
| Later | row 3: the single `data` slot inside the pipeline too (marshaller, pagers, stored files), pins and option removed (owner preference, D13, D44) | none | P4 |

### 6. Key tests per decision

Indicative; each plan's `plan-design` session finalizes names, fixtures and pass criteria. All in-process (envelope and
filter code needs no workspace), except where noted.

No `Tests.Rendering` project exists; Rendering code is tested from Tests.Server. Debug lines are never asserted; the
telemetry counters are.

| Decision | Test (class) | Asserts |
| --- | --- | --- |
| D10 | new `EnvelopeInvariantTests` (Tests.Server) | `Ok`/`Fail` set exactly one of `Data`/`Error`; ratchet count of `[Obsolete]` constructor uses only falls |
| D6, D28, D38, D39 | new `IsErrorDerivationTests` (Tests.Server) | P1 mode: flag decides, disagreement counter increments; P2 mode: getter `IsError` equals `IOperationResult.IsError`; `Ok(plain)` false; `Fail` true; neither set gives `isError:true`, `errorCode` `UnknownError`, counter; `IsError` payload with null `Code` gives `UnknownError` (D45) |
| D1 | covered by the D4, D9 and D30 rows | goal not met is `isError:true`, a contract-allowed partial or an empty batch is `isError:false` |
| D6, D37 sweep | extend `ToolReturnShapeRatchetTests` (baseline `docs/known-untyped-tool-returns.txt`) plus a runtime collector for `<object>` tools in tool-level tests | no hand-set flag on `IOperationResult` payloads; no `ResultError` member on a payload type (ratchet in P1, empty by P3) |
| D4 | `ResultStatusTests` (Tests.Basic) | `FromFailureCount` gives `Success`/`PartialSuccess`/`Failed`; `PartialSuccess.IsErrorStatus()` false; flips `:636 PartialFailure_IsAnErrorStatus` and seven related tests, `AdvancedResultStatusTests.cs:252, 308` |
| D4 Asyncify, D30 | Asyncify tool tests (Tests.Asyncify) | all-failed batch `isError:true`; partial `isError:false` with typed failures; empty target list `isError:false`, `Status` `Success`, zero counts |
| D5, D34, D40 | `AppliedChangeSummary` and `ResultError` serialization tests (Tests.Server) | write-safety findings appear as typed records (source, severity) on the payload, refusal findings inside the error body; no top-level `findings` key after P3 |
| D7, D29, D43 | new `TopLevelErrorCodeTests` (Tests.Server) | every `isError:true` body carries `errorCode`: `ResultError`, `IOperationResult` payload with `Code`, plain-text refusal now `InvalidArgument`; a Asyncify batch DTO failure carries its specific code, not `Exception` |
| D9 | `RunTestTests` (project Tests.Tools.Basic.BuildRunTest, folder `...BuildRunTestTests`; existing OutOfProcess fixture, it runs `dotnet test`) | failed run `isError:true`, `errorCode` `TestRunFailed`; flips `:89, 116, 190, 261, 280, 296, 313, 331, 348, 366, 387`; text asserts at `:120, :143` move to the shared constant |
| D2 (Build/RunTest) | `BuildToolResultShapeTests` (`:70-157`) and `RunTestTests`, in Phase 4.2b | payload only, `Error` null on a red build or test run |
| D8 | none: no latch or breaker change | - |
| D18 readers | `LargeResultOffloadFilter` and orientation-breaker tests (Tests.Server) | they read counts from the shared DTO, not `totalRecords`/`listSummary` |
| D44 | new `SlotRenameTests` (Tests.Server) | `successData` and `errorData` both become `data` (object, array and string bodies); top-level `errorCode` present and not repeated inside a `ResultError` `data`; other top-level keys and their order kept; non-JSON body unchanged; `OffloadPointerResult` renamed |
| D13 | `SlotRenameTests` plus `ToolTelemetryFilterOrderTests` (pin at `:46` becomes `names[0] == "WireShape"`, `names[1] == "AgentIdentity"`) | rename filter outermost; inner filters still see `errorData`; filter passes through when the option is `nested` |
| D13, D42 paths | `SlotRenameTests` (path rewrite) plus `GetLargeResult` tests (Tests.Tools.Basic) | single-slot output uses `data.` in every `largeResult` string and in `hints[].text`; both path forms resolve in `GetLargeResult` |
| D41, D44 | wire-key test (Tests.Server) | every top-level key the envelope or a stamp filter writes comes from the wire-key or stamp-key constants; no two constants share a value |
| D14, D17, D18, D20 | typed tool-level asserts (Tests.Tools.Basic) plus goldens via `scripts/New-WireResultGoldens.ps1` | `readScope` member; caveat facts present as hints; counts on the shared DTO; domain warning lists still on Build/Test/Git DTOs; single-slot goldens regenerated in P4, nested goldens unchanged before |
| D15, D27 | Search and LocateSymbol tool tests (Tests.Tools.Basic) | symbol mode and LocateSymbol zero hits `isError:false` with zero-hit hint; misses in GetMethodSource, ReadFile, GetFileOutline and InspectSymbol stay `isError:true` with their codes |
| D16 | `LaunchBuildMarker` test (Tests.Tools.Basic) | a discarded envelope does not consume the launch warning; needs a seam because `IsServerProcess()` is false in the test host |
| D19 | `ToolResultMarshaller*Tests` (Tests.Server) | `IPagedResult` copied up; cut wins; `hasMoreData` omitted when false |
| D21 | new emission test plus `McpServerStatusWireSizeTests` | every response, including a thrown failure, carries `workspaceVersion`; size budget re-checked |
| D22 | new `WireShapeOptionTests` (Tests.Server, `[NonParallelizable]`: static option) plus `SubAgentEvalResultTests` (Tests.Harness), AgentLoop reader tests, script tests | option parses `nested`/`single`, default `nested`; dual-shape reader accepts both; `SubAgentEvalResultTests.cs:13-25` updated for D9 |
| D23 | pin test (Tests.Server) | nested JSON keys are `successData`/`errorData` after the C# rename |
| D35 | error rendering test (Tests.Server) | from P4, error facts appear in `hints`, `message` without appended sentences |
| D36 | constant test (Tests.Basic) | the four literal codes resolve to `ToolErrorCode` constants; no literal left (Search in the plan's Done-when) |
| D37 | `DescribeAdvancedToolOptionsToolTests` (Tests.Tools.Advanced) | uncovered tool: `isError:false`, `hasOptionsTable:false`, `coveredTools` non-empty |

### 7. Eval decision rule (D25)

- P2 (status rules) and P4 (flip) each get a comparison: arms before versus after, on the scenarios that reach the changed
  behaviour: Build and RunTest (`PlanImplementVerifyAgentTests`, `StopAdherenceControlRunTestTests`, `RunTestOnFixtureTests`),
  paging (`LargeResultPagingAgentTests`), queries and lookups with misses (scenario chosen in the plan session).
- Outcome to action: no regression on any scenario keeps the change; a regression on a named scenario parks it with a
  failure trace (`failure-analysis` skill); a floor or ceiling cell, or a scenario that cannot reach the changed branch,
  is uninformative and the scenario is redesigned before deciding. Error totals (`Parse-AgentLog.ps1`, which counts the
  "Tool FAILED" lines `ModelAgentRunner` writes from `isError`) are compared with D9, D15, D27 and D29 accounted for,
  because they change by definition.
- Exact rounds, hosts, pinned commits and thresholds are set in the P2 and P4 plan sessions from the baseline of that time.

## Alternatives considered, not pursued

- **Simplest version: keep the nested wire, do only P2 and P3.** One `isError` rule and central transport fields fix every
  inconsistency in "Motivation" without the rename filter, the option or the dual-shape readers. Not chosen as the end
  state: the two-slot wire keeps `successData`/`errorData` as the shape callers parse and leaves the owner's row-3 goal
  (D13) out of reach. It is, however, the order of work: P1-P3 deliver it first, and P4 is separately gated by its eval
  (section 7), so if P4 parks, this simplest version is what remains.

- **Flat wire (payload members spread to the top level; D13 and D33 before D44).** Saves one nesting level, but payload
  members then share a namespace with transport keys: it needs a reserved set, a sweep, a nest-on-collision guard with a
  fixed key, path rewriting to the root, a rule for non-object payloads, and it makes payload `message`/`detail` (Git,
  Build) indistinguishable from error text. Readiness rounds 2 and 3 found most of their blocking findings there. Replaced
  by the single `data` slot (D44).

- **C# 15 union `Success(T) | Error(ResultError)`.** Preview-only (.NET 11, `LangVersion preview`, polyfills; repo is
  net10/C# 14 with `allowPrerelease: false`); boxes; no documented System.Text.Json support. It forces each return site to
  pick success or error, which is how Build and RunTest diverged; the shared transport fields would sit on a wrapper anyway;
  the exhaustiveness check helps one consumer (the marshaller). Unions stay a candidate for multi-shape success payloads
  only ([proposal_csharp15_union_types_for_tool_payloads.md](proposal_csharp15_union_types_for_tool_payloads.md)).

## Risks and open decisions

Question inventory (numbers fixed for the session). Class: OD owner decision, INV investigation, DEF implementer default.

**Group A - `isError` semantics:** settled (Q1 D4, Q2 D6, Q3 D7, Q4 D8, Q25 D9).

**Group B - wire shape:** settled (Q5 D10, Q6 D11, Q7 D12, Q8/Q9 D13, Q26 D14, Q27 D15).

**Group C - field ownership:** settled (Q10 D16, Q11 D17, Q12 D18, Q13 D19, Q14 D5/D15, Q15 D20, Q16 D21).

**Group D - migration and fold-ins:** settled (Q17 D22, Q18 D23, Q20 D24, Q23/Q24 D25). Q19 DEF: collapse
`<TSuccess,TError>` to `<T>` and delete `MigrationEnvelope<T>`.

**Added during phase 4, settled:** Q25 D9, Q26 D14, Q27 D15 (entries below kept for their investigation record).

**Added by readiness review round 1 (2026-12-05; 21 findings, all applied)**
Settled: Q31 D27, Q32 D28, Q33 D29, Q34 D30, Q35 D31, Q36 D32, Q37 D33, Q38 D34, Q39 D35, Q40 D36, Q41 D37 (Q41
raised by the Q36 answer). Fact, anchor and test fixes applied (readiness round 1 corrections entry).

**Added by readiness review round 2 (2026-12-05; 20 findings, all applied).** Settled: Q42 D38, Q43 D39, Q44 D40, Q45 D41,
Q46 D42, Q47 D43; the rest in the round 2 corrections entry.

**Added by readiness review round 3 (2026-12-05; 17 of 20 round-2 findings fixed, 9 new; N3, N4, N6, N7 fixed).**
Q49 and Q51 void and Q50 settled by D44 (Q52, the single `data` slot); Q48 settled as D45 (`UnknownError`).
48. OD (N1, N5). Code when none is known: an envelope with neither payload nor error (D39), and an `IsError` payload whose
    `Code` is null (D43 default). `ToolErrorCode` has no `Internal` (`SentinelCallToolResult.cs:78-247`): reuse
    `Exception` or add `Internal`.
49. OD (N2; reopens part of D41). Source of the reserved set: the envelope also serializes the to-be-removed fields until P3
    and does not serialize `payload`/`successData`/`errorData` as properties, so "derived from serialized properties" is
    undefined. One constant list in `Common` that the envelope and stamp filters use, with a drift test, or a marker
    attribute plus constants.
50. OD (N8). Top-level `errorCode` on the nested wire: serialized from P1/P2 (additive, duplicates `errorData.errorCode`) or
    a flat-wire field only (getter `[JsonIgnore]` in nested mode; payload-failure codes reach the wire at P4).
51. OD (N9; depends on Q49). Error text versus payload members named `message`/`detail` on the flat wire (Git
    `Message`/`Detail`, `BuildResult.Detail`): a failed Git commit's `message` would read as error text.
52. OD (raised by the owner after round 3). Always put tool data in one slot instead of flattening. Settled as D44 (`data`).

**Added by readiness review round 4 (2026-12-05; fresh reviewer, "not ready", 5 blocking, 10 should-fix; fixes pending)**
53. OD (finding 1; reopens Q50/D44). The edge filter sees text: a payload failure's code (`Code` is `[JsonIgnore]`) is not in
    the body, and after Phase 4.2b a red build in nested mode has no `errorData`, so telemetry (`ToolTelemetryRecorder.cs:83-98`)
    loses the code. Rule for serializing top-level `errorCode`.
54. OD (finding 3; D7 versus D8). Plain-text filter refusals with no JSON body (`BreakerFilters.cs:102`,
    `ServiceRegistrationExtensionsBasic.cs:831`): exempt from "every `isError:true` has `errorCode`" or convert.
55. OD (finding 6; reopens D11). D11's named DTOs for list and string payloads (P3(f), size L) were for the flat wire's
    non-object guard, which D44 removed: keep, or narrow to anonymous objects (checklist item 1).
56. OD (finding 11). Filter position: outermost `WireShape` means `ToolCallTranscript` records the nested shape while the
    model sees `data`.
57. OD (findings 4, 13, 15). Scope: site inventories (about 30 hand-set `Findings =` sites, removed-field readers, test
    anchors) recorded as rules here and inventoried in each plan's grounding phase, or enumerated in the proposal.

**Added by D46 (only the end wire shape matters)**

58. OD (reopens D22). Drop the `ROSLYNSENTINEL_WIRE_SHAPE` option, dual-shape readers and the flip/remove slices; the
    single slot lands directly, readers switch in the same slice; or keep the option.
59. OD (reopens D22 eval). Measure the end shape A/B by pinned commits (pre-switch vs switch), or no eval.
60. OD (reopens D13/D44 mechanism). Produce `data` in serialization (one serialized `data` getter returning `Data ?? Error`,
    both `[JsonIgnore]`; no tool emits an output schema, `ToolResultMarshaller.cs:54`), or keep an edge rename filter
    without the option. Serialization voids Q56.
61. OD. Does D46 also cover intermediate values (an `isError` flip before its fix lands, a code missing from telemetry
    between P2 and P4)? Decides whether D38's phasing and the Q53 interim rule stay.
62. OD (owner, clarified; reopens D13, D22, D44 mechanism, Q56, Q60). Wire shape as the last step: every field-reading
    filter works on a shape-neutral typed response (transport fields, hints, `data` node or error, neutral paths), and one
    swappable writer (nested, single, flat, ...) serializes it as the last field-aware step; shape-blind filters (echo,
    transcript, size) sit outside it. A shape change is then one writer class. Depends on Q63.
63. Investigation (for Q62). Per output filter: what it reads and writes on `CallToolResult`, whether it short-circuits,
    its order; how a typed response can travel through the SDK filter chain (per-call context, `StructuredContent`, or one
    SDK filter running an internal stage chain); overlap with the parked `plan_shared_tool_execution_pipeline.md`.
    Investigated 2026-12-05 (explore-tier2, sonnet, read-only): 16 fixed filters plus 2 optional
    (`BuildCallToolFilterRegistrations`, `ServiceRegistrationExtensionsBasic.cs:309-349`); 10 shape-aware (ToolCallEcho,
    ToolTelemetry, LoopLatch, HaltStamp, WorkspaceStaleStamp, ToolError, ErrorPolicy, LargeResultOffload,
    WirePathRelativize, OrientationBreaker) plus 5 body producers (`CallToolFailureHandler`, `BreakerFilters.BuildErrorResult`,
    plain-text refusals at `:831`, `:1312`, `BreakerFilters.cs:102`). Text is fixed at `ToolResultMarshaller.cs:103`; no
    typed object survives past it. SDK 2.4.1: `CallToolResult` sealed, `MarshalResult` gets no request context,
    `RequestContext.Items` exists but unused; recommended carrier (c) on (a): one outermost SDK filter hosting an internal
    stage chain over a per-call typed holder (`ToolCallContext` pattern). Biggest risk: marshaller, pagers, budget and
    `GetLargeResult` work on serialized nested JSON with `successData.` paths embedded in strings (about 10 sites, including
    `OutlineGrouper.cs:14` in an engine and `AppliedChangeSummary.cs:202`). Out-of-process readers: about 5 AgentLoop
    files, 18 scripts (113 key occurrences), hooks, 5 goldens. Parked plan overlap about 10-15% (factories, innermost
    catch-all); `proposal_marshaller_owns_echo_and_stamps.md` is a stepping stone. Raises Q64-Q67.
64. OD (from Q63). Home: a new proposal "typed response pipeline with a last-step wire writer" that this proposal builds
    on, or folded into this proposal. Either way the typed response is `SentinelCallToolResult<T>` itself (owner prompt),
    seen by stages through a non-generic view (today's `IFindingsEnvelope`, renamed, round-4 finding 10), not a new type.
65. OD (from Q63). Budget and paging: measured on a neutral canonical serialization with headroom for the shape delta,
    or writer-aware budgeting.
66. OD (from Q63). Out-of-process readers: a paired reader (C# in Common, one PowerShell helper) so a swap touches writer
    plus reader, or readers stay per-shape.
67. OD (from Q63). Sequencing: which parts of P1-P4 wait for the pipeline.
42. OD (finding 1). D28 "payload wins" lands in P1 and would flip `isError` at every existing disagreement (RunTest via
    `TestRunEngine.cs:76` vs `WorkspaceBuildTestService.cs:577`, the seven Appendix D sites): flag authoritative in P1 with a
    counter, payload-wins switched on in P2 (Build/RunTest at 4.2b), or payload-wins at once.
43. OD (finding 2). The fail-closed default (`SentinelCallToolResult.cs:300-302`, `_isError = true`) versus D28's
    `Error is not null`: what an envelope with neither payload nor error, or a flagged error over a plain payload
    (`ScanTools.cs:694, 798, 905`), becomes.
44. OD (finding 3). Error-side findings: `ResultError.Findings` (`SentinelCallToolResult.cs:513`, `[JsonIgnore]`, lifted to
    the envelope) is fed by refusals (`ValidateAndApplyService.cs:188, 278`, `CoreRefactoringService.cs:677`) that have no
    payload; D34 covers only `AppliedChangeSummary`.
45. OD (findings 4, 19; checklist item 2). Scope of the reserved set: error-body names (`message`, `detail`,
    `structuredDetail`) and removed names collide with real payload members (`BuildResult.Detail`, Git `Message`/`Detail`,
    `StackOverflowReport.findings`, D34's `findings`); one derived definition instead of a hand list.
46. OD (finding 7). Server-emitted `successData.` paths (`OutlineGrouper.cs:14` const, `ResultPager`, `SequencePager`,
    `SequenceMessages`, `WorkspaceReadNavigationService.cs:1974`) in flat mode: a mode-aware helper (layer unplaced) or a
    rewrite at the flatten filter.
47. OD (finding 12). Name of D29's interface member: `ErrorCode` versus `Code` (the envelope, `DiagnosticReport`,
    `BuildResult`, `OperationSummary` already expose `[JsonIgnore] Code`), and how the 67 implementers migrate.

**Investigations**
21. INV (for Q1). DONE 2026-12-05. ATOMIC (reject before any write, `isError:true`): modifier, attribute and baseType
    batches (`DeclarationModifierEngine.cs:326, 465, 1029`), ReplaceSnippet batch (`WorkspaceFileEditService.cs:2524-2536`),
    ApplyDiff/ApplyUnifiedDiff (`DiffEngine.cs`, `DiffApplyException.FailedHunks`), and the 14 multi-file writers through
    `ValidateAndApplyService.cs:169` (`rollbackOnPartialFailure: true`; rollback `PersistentWorkspaceManager.cs:2452-2480`).
    Attribute batch no-effect items: success with the per-item list only in message text (`RefactoringStructuralService.cs:491`).
    BEST-EFFORT (successful items persist): the Asyncify family (bridge, uplift, propagate-CT, asyncifyLoop, add-CT, phases),
    which returns `isError:false` on the success path even when every item failed (`AsyncifyTools.cs:1262`; :613, :695,
    :781, :849 and :914 are the early returns for an empty target list, D30);
    `tagTestCategories` across projects (`TestCategoryApplyEngine.cs:40-61`, wire `isError` not traced). No status member
    separates "some written" from "nothing written"; `Status` is `[JsonIgnore]`; `PartialFailure` maps to code `Exception`
    (`EditOutcomeExtensions.cs:28`). `FromFailureCount`: 8 production calls, 3 test; `PartialFailure`: 2 production, 9 test.
22. INV (for Q6). DONE 2026-12-05: typed non-object payloads are rare (11 `List<T>` sites, e.g. `WorkspaceTools.cs:130, 397`;
    13 `string` sites, e.g. `IntelligenceTools.cs:214`, `AdminTools.cs:59, 120`); no dictionary, scalar or array payloads;
    8 anonymous objects (`SymbolNavigationService.cs:320`, `NamedArgumentsService.cs:99`, `SemanticFindReplaceService.cs:166`,
    `CoreRefactoringService.cs:432`, `RefactoringSignatureService.cs:314`). The 665 `<object>` sites (pattern
    `SentinelCallToolResult<object>[ (>]`) are not classifiable statically; a path-ordered sample of 65 `SuccessData =` lines:
    40% named DTO, 11% string, 34% unresolved; the remaining 15% were not classified in the grounding record, so the sample
    gives no upper bound on non-object payloads (hence the D12 runtime guard). Live: `Search` is mode-dependent (text mode object, symbol mode array);
    ReadFile, GetFileOutline, GetMethodSource, Git status are objects. Build, RunTest, Member, ListAll, GetLargeResult unverified.

**Added during phase 4**
25. OD (reopens D1 for RunTest only). RunTest with failing tests: `isError:true` (state is red; same as Build, whose errors
    can also be pre-existing) or `isError:false` with `outcome: TestsFailed` (the run completed).
26. OD. `ReadEnvelope` (`Common/ReadEnvelope.cs`, payload member `envelope` on `FileOutlineResult` and `MethodSourceResult`):
    read-scope metadata (file size, returned range, `isComplete`, `continuationOffset`, `outlineAvailable`). Keep as domain
    and rename the member; and how a marshaller cut is reconciled with its `isComplete` (`ToolResultMarshaller.cs:266`).

27. OD (INV done 2026-12-05: query modes - Search text/references/callers/implementations, QuerySymbolRelationships -
    already return `isError:false` with zero rows (`WorkspaceReadNavigationService.cs:1309`, `SymbolRelationshipService.cs:115`);
    `Search` symbol mode returns `isError:true` NotFound (`SymbolNavigationService.cs:120`) despite the tool text "Zero matches
    is not an error"; targeted lookups (LocateSymbol, InspectSymbol, GetMethodSource, GetFileOutline, ReadFile) return
    `NotFound`, `MethodNotFound` or `FileNotFound`. Not-found notes attach in `ToolResultMarshaller.WithNotFoundNotes`
    (:167-183) and `CallToolFailureHandler` (:86), gated on those three codes (`NotFoundEvidence.cs:36-71`); zero-hit notes
    for queries come from `AddZeroHitEvidence` (`WorkspaceReadNavigationService.cs:1376-1400`). Search declaration-kind
    modes, GetDiagnostics and Git log not read.) "Not found": a query with zero hits (`isError:false`, owner lean in D7) versus a targeted lookup whose
    named target does not exist (GetMethodSource, ReadFile, InspectSymbol); and where not-found evidence notes go once the
    `findings` slot is gone (D5, Q14).

**Added by the design review (phase 5)**
28. Settled as D26.
29. DEF (P1). Enabling, text-neutral: the `"successData"`, `"errorData"`, `"isError"` literals in 20+ production files go
    through the `LargeResultHelper` key constants (:32-38), and the D23 `[JsonPropertyName]` pins use the same constants
    (checklist item 2).
30. DEF (P3). The shared "returned N of M" DTO follows `dto-conventions` reuse-first; candidates `ListSummary`
    (`SummarizeListResult.cs`) and `PagingHints` are checked before a new type.

**Out of scope, logged:** `"Next step: "` versus `"Next: "` extraction split (`NextStepText.cs:7`, `ToolLoopLatch.cs:124`,
`LoopAssist.cs:257`); `ModelAgentRunner` signature fallback hashing a per-call id (:969-985).

## Cost / risk

- **Size.** 955 envelope construction sites (665 `<object>`), 554 `ErrorData =` sites, 24 `workspaceVersion` stamps, 13
  `hasMoreData` sites, 56 `statusMessage`, 31 `totalRecords`, 18 `warningDetails`; about 2,900 typed test reads (renamed
  by two `RenameSymbol` calls) and 757 wire-form test lines (touched only at the P4 flip); 27 non-C# readers. Effort: P1 M,
  P2 S-M, P3 L, P4 S-M (a key rename, D44).
- **Hot path.** The rename filter re-parses every response (precedent: `AddToolErrorFilter` already re-parses for
  `isError`); P4 measures the overhead on the large goldens before the flip.
- **Readers.** The latch, telemetry and error-policy filters keep reading the nested form only if the rename filter is
  outermost (verified in P4 by a filter-order test). Out-of-process readers (AgentLoop, scripts, hooks, goldens) must accept
  both shapes before the flip; a missed reader breaks silently, so P4 inventories them again from source.
- **Model behaviour.** D9 and D15 change `isError` for RunTest and `Search` symbol mode; there is no evidence yet on how
  either affects models (D9 trade-off). The eval rule (Proposal, section 7) decides keep or park.
- **Loop latch.** Red RunTest now counts toward the opt-in latch (`TripThreshold = 2`) when repeated with no change in
  between; accepted (D8); the latch redesign is its own item.
- **Concurrency.** Phase 4.1c (peer session) edits Git results and goldens first; P4 waits for its pins. Phase 4.2b owns the
  Build/RunTest DTOs. The large Services.Basic classes (`WorkspaceFileEditService` 2,771 lines, `WorkspaceReadNavigationService`
  2,213, `AsyncifyTools` 4,055, `WholeFileWriteService` 1,603) get mostly deletions; each plan checks for an in-progress split
  of them first.
- **Stored results.** `GetLargeResult` stored files stay nested for 7 days after the flip; the aliases (D13) keep them readable.
- **Makes harder.** Adding a new envelope-level field now requires a wire-key constant and a row in the ownership table;
  intended. Payload members never need checking against transport keys (D44).

## Related

- Folds in: [proposal_result_status_and_code_on_the_wire.md](proposal_result_status_and_code_on_the_wire.md),
  [proposal_envelope_field_promotion.md](proposal_envelope_field_promotion.md),
  [proposal_csharp15_union_types_for_tool_payloads.md](proposal_csharp15_union_types_for_tool_payloads.md) (multi-shape
  payloads only), the result side of
  [proposal_throw_typed_exceptions_not_failure_results.md](proposal_throw_typed_exceptions_not_failure_results.md).
- Stays separate (D24): [proposal_envelope_workspace_changed_flag.md](proposal_envelope_workspace_changed_flag.md).
- Error codes: [plan_error_codes_follow_cause.md](../plans/plan_error_codes_follow_cause.md) (codes follow the cause; D29
  batch codes and D36 literal-code constants extend it).
- Reopens: Phase 4.1r D39/D40 (error facts appended to `message`), by D35, effective at P4.
- Background: [closed/proposal_structuredcontent_rollout.md](closed/proposal_structuredcontent_rollout.md) (no
  `outputSchema`; the declared result type does not reach the wire);
  [plan_shared_tool_execution_pipeline.md](../plans/plan_shared_tool_execution_pipeline.md) (parked).
- Follows: Phase 4.1r ([plan_render_hints_at_top_layer.md](../plans/closed/plan_render_hints_at_top_layer.md)).
  Follows: Phase 4.1c ([plan_git_hints_onto_fact_channel.md](../plans/closed/plan_git_hints_onto_fact_channel.md), implemented).
- Followed by: Phase 4.2b (Build/RunTest DTOs).
