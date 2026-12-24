# Finding: the result pipeline accreted wire concerns in services, the marshaller and filters

**Status:** CLOSED (closed in the 2026-12-24 doc cleanup). The layering fix it decided was built: roadmap Phase 4.1e is done (2026-12-14).

Earlier status: DECISION 2026-12-06. Layering fix in small steps (result envelope proposal D60-D62, steps in its section 5): services return domain results and the tool method builds the envelope. The typed pipeline and the single slot are parked until step 8. Steps 0-5 implemented 2026-12-07 ([step 5 plan](../../plans/closed/plan_result_envelope_status_rules.md)).

## Context

Step-back review of roadmap Phase 4.1e after both proposals were approved (commit 24a11a2c):
[proposal_result_envelope_ownership_and_flat_wire.md](../../proposals/proposal_result_envelope_ownership_and_flat_wire.md)
(D1-D59) and [proposal_typed_response_pipeline_wire_writer.md](../../proposals/closed/proposal_typed_response_pipeline_wire_writer.md)
(D47). The owner asked whether the design had become overcomplicated, whether the move from two slots to one drives the
size, and what the current engine-to-wire pipeline actually does. Sources: the proposals' grounding (2026-12-05), the
filter investigation recorded under Q63, readiness rounds 4-7, and the step-1 plan draft
[plan_result_envelope_step1_contract_and_pipeline_core.md](../../plans/closed/plan_result_envelope_step1_contract_and_pipeline_core.md)
(superseded draft, commit 64891173; its probes are listed under "Recommendation").

## What is broken

### The engine-to-wire pipeline today

| # | Stage | What happens |
| --- | --- | --- |
| 1 | Engine | Returns a domain result (`IOperationResult` DTO with `Status` and a derived `IsError`) or throws |
| 2 | Service (`Services.Basic`) or tool (`Tools.Advanced`) | Builds `SentinelCallToolResult` (955 sites: Services.Basic 487, Tools.Advanced 327, Tools.Experimental 116, others 25); sets `SuccessData` and/or `ErrorData`, the `IsError` flag (fail-closed default `true`, `SentinelCallToolResult.cs:300-302`) and transport fields by hand: `workspaceVersion` (24 sites, all Services.Basic), `hasMoreData` (13), `totalRecords` (31), `statusMessage` (56), `warningDetails` (18), `findings` (about 30) |
| 3 | `RenderingResultMarshaller` | Facts to `hints`; error facts appended to `message`; not-found evidence notes |
| 4 | `ToolResultMarshaller` | Serializes to text (`ToolResultMarshaller.cs:102`), inline budget, paging and cuts (`ResultPager`, `SequencePager` write `successData.` paths into sentences), detach, `largeResult` |
| 5 | SDK | Wraps the string in one `TextContentBlock` |
| 6 | 16 filters plus 2 optional, inside out (`ServiceRegistrationExtensionsBasic.cs:309-349`) | Relativize (parse; file paths; `solutionRoot`), Offload (parse; pointer body and stored file), Drift, exception mapper (own body, own serializer options), ErrorPolicy (trailing block), ToolError (parse `isError`; protocol flag), stale and halt stamps (parse; insert keys at the front), ArgumentValidation (alias block or plain-text refusal), LoopLatch (parse error), NearMiss (`Meta`), Telemetry (parse `errorCode`), Transcript (record), Echo (parse; insert `toolCall`; re-serialize), AgentIdentity |
| 7 | Out-of-process readers | AgentLoop (about 5 files), scripts (`successData|errorData`: 12 files, 49 occurrences), hooks, 5 goldens parse the keys again |

Thrown failures and refusals skip stages 3-4: no offload, no relativizing; three refusals are plain text with no code
(`BreakerFilters.cs:102`, `ServiceRegistrationExtensionsBasic.cs:831`, `:1312`). One response can be parsed and
re-serialized up to about 8-10 times (count unmeasured; the step-1 draft measured about 690 us fixed cost per call on its
rig, Q10).

### Current challenges

| Challenge | Evidence | Effect |
| --- | --- | --- |
| `isError` differs between similar situations | red RunTest `false` (`WorkspaceBuildTestService.cs:577`); Asyncify all-failed `false`; `Search` symbol mode NotFound versus 0 rows in other modes | Mixed signal to models, latch, telemetry. Each was a deliberate decision at the time (owner); they no longer line up |
| Both slots set | Build/RunTest (`:481`, `:557`); doc comments say exactly one | Ambiguity, misleading docs |
| Payload and envelope disagree | 7 sites (roadmap Appendix D) | Which one is true |
| Transport fields set by hand | about 140 sets; `TakeEnvelopeWarning` runs in a property initializer; `hasMoreData:false` always written | Drift, defects, tokens |
| One fact in several keys | `totalRecords` with 3 meanings; caveats in `statusMessage`, `warningDetails`, `hints`; findings in 2 places | Ambiguity, tokens |
| Keys parsed by name | 10 shape-aware filters; 27 core-key literals in 20 files (step-1 draft Q14); `successData.` inside prose | Any key or shape change touches many places |
| Bodies built outside the marshaller | exception mapper, `BuildErrorResult`, plain-text refusals; two serializer profiles (escaping differs, step-1 draft Q8, Q19) | No offload, relativizing or code; byte differences per path |
| Order pins | 4 test sites pin filter positions | Every filter change edits tests |

### Keys on the wire

The envelope plus stamps can carry about 25 top-level keys: services set `workspaceVersion`, `hasMoreData`, `nextOffset`,
`totalRecords`, `listSummary`, `statusMessage`, `warningDetails`, `findings`; filters splice in `toolCall`,
`ReplaceSnippetLimits`, 4 halt keys, 3 stale keys, `solutionRoot`; payloads repeat envelope facts (`hasMoreData`,
`workspaceVersion`, `isError` on 4 types, `ToolOptionsResult.error`). This, not the slot count, is the main source of
ambiguity on the wire.

## Root cause

Owner diagnosis (2026-12-06), consistent with the evidence:

- **Two slots as a workaround.** `successData`/`errorData` let one return type carry different success and error shapes
  without throwing. Over about five months every new filter, marshaller change, layer move, DTO change, wire or text
  change, and the move to engines throwing exceptions built on that workaround.
- **Services write the wire.** When tool bodies moved into the Service layer and tool methods became thin forwarders,
  services started setting what used to be wire fields; the tool layer had nothing left to post-process. Evidence: 487 of
  955 envelope constructions and all 24 `workspaceVersion` stamps are in `Services.Basic`. This is the result-side twin of
  the roadmap's "engines report facts, the tool layer writes text".
- **Filters filled the gap.** With no typed point after the tool, each cross-cutting concern (stamps, relativizing,
  protocol `isError`, echo, offload) was added as a filter after serialization, parsing JSON by key.
- **Duplicated fields are a symptom** (owner): fields that were correct when added were repeated as layers, wrappers and
  filters accumulated.

## Why it matters

Every change to what reaches the model (a key, the slot count, a hint, a stamp) has to be threaded through services,
the marshaller, filters and readers. The approved design inherits that cost: most of its size and of readiness rounds
5-7 came from the typed pipeline (D47) that works around the accretion, not from the slot change.

## Recommendation

### Two slots to one (D44)

- Solves: the D2 misnomer (a red build's failure DTO sits under `successData`); one location for tool data; about 7
  characters per response.
- Creates: a wire change every reader follows (AgentLoop, scripts, goldens, about 757 test lines, eval baselines);
  success versus failure only from `isError`; eval risk with no evidence that two slots confuse models today.
- Net: small, mostly conceptual; worth doing only when cheap (one serialization step) and together with the cleanup.

### What fixes what

| Part | Fixes | Future effect |
| --- | --- | --- |
| One `isError` rule (ownership goal 1) | the `isError` rows, both slots, disagreements | one rule for new tools |
| Field ownership (goal 2) | hand-set fields, duplicates | one owner per field |
| Payload or error (D10) | both slots | no mixed slots |
| Single slot (D44) | the misnomer | small |
| Typed pipeline (D47) | keys parsed by name, bodies outside the marshaller, pins | filters stop parsing JSON; shape change in one class |
| Edge transform (alternative) | the shape-change part of keys-by-name | shape change in one class; filters keep parsing internal JSON |
| **Layering fix (owner lean)** | hand-set fields and duplicates by construction; bodies outside the marshaller; most stamping filters | one builder applies D2, D6, D10, D19, D21; shape is the marshaller's serialization step |

### The layering fix (decided, with amendments)

Amended by D60-D62 of the result envelope proposal; the list below is the original proposal:

- Item 1: the envelope is built in the tool method by a shared wrapper, not above it. It does not avoid the 955 sites; they
  are edited one service at a time.
- Item 2: not done in steps 0-7. Thrown errors and refusals never reach the marshaller, so stamps moved there would be missing
  from them. The exception is `workspaceVersion`, which the marshaller and `CallToolFailureHandler` both set (step 2).
- Item 3: decided again at step 8.
- Added (owner): tools, services and engines know nothing about paging. Today `GetFileOutline` sets paging hints, and
  `OutlineGrouper` in the engine layer builds `successData.types[{0}].members` paths.
- Added: `QualifyCrefsReport.cs:92` and `TestCategoryApplyReport.cs:94` can also disagree with the envelope on `isError`.

1. **Services return domain results, not envelopes.** A service returns its DTO (an `IOperationResult` with `Status`
   and `Code`); a failure with no domain object throws a typed exception mapped centrally by `CallToolFailureHandler` (the
   direction of [proposal_throw_typed_exceptions_not_failure_results.md](../../proposals/proposal_throw_typed_exceptions_not_failure_results.md)).
   The envelope is built in one place above the services, so transport fields have one owner by construction. This
   replaces the 955-site `Ok`/`Fail` sweep (D50 step 7).
2. **Output-only post-processing moves into the marshaller**, which holds the typed envelope before it serializes
   (`ToolResultMarshaller.cs:102`): halt and stale stamps, `workspaceVersion`, launch warning, protocol `isError`, echo,
   relativizing. Filters remain only for concerns that wrap the call: identity, breakers, latch, exception mapper,
   transcript. (The idea of [proposal_marshaller_owns_echo_and_stamps.md](../../proposals/closed/proposal_marshaller_owns_echo_and_stamps.md),
   closed 2026-12-06 as superseded by D47.)
3. **The wire shape is the marshaller's serialization step**, one place; remaining filters read the code from typed facts
   on `ToolCallContext`, not from JSON keys.

End goal (owner): a fully typed pipeline that serializes only at the wire. The layering fix is the cleanup that comes
first; the typed pipeline proposal (D47) is the later step on a smaller, cleaner surface, possibly together with the
loop-latch and breaker redesign (INBOX 2026-12-05), which rewrites several of those filters anyway.

Kept from the approved proposals whatever the direction: D1-D9, D15 (the `isError` rules), D2 (failure detail in the
payload), D16-D20 (field ownership), D44 (single `data` slot as the end shape), D52 (refusals become envelopes).

Kept from the step-1 plan draft as verified facts for any direction: Q2 probe (a holder set by an outermost async filter
before `next` flows both ways on the plain and the Tasks path; one created inside an inner filter does not), Q7 (what a
stage context needs), Q8 (a golden capture harness through the real pipeline is viable, about 120 lines; what must be
pinned or normalized), Q10 noise probe (thresholds 1.30 single block, 1.15 over 3 blocks, 250 us floor), Q14 (literal key
and code inventory), Q19 (the two escaping serializer profiles).

Settled under Q72: the direction and the step order (D60). `Tools.Advanced` tools without a service can use the same wrapper
later. Still open: items 73 (top-level `errorCode`) and 74 (who writes `hasMoreData`) of the result envelope proposal, and
whether the throw-typed proposal's remaining steps fold into step 7.

## Out of scope

The latch and breaker behaviour (D8; their own redesign), numeric error codes, success-versus-error union types.
