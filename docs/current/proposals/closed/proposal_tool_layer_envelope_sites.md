# Build the Basic and Advanced tool results through ToolCall instead of by hand

**Status:** IMPLEMENTED 2026-12-14. Converted by hand; two page envelopes in `LargeResultReader` stay hand-built
(see "Sites that keep the envelope").

## Sites that keep the envelope

Both in `RoslynSentinel.Tools.Basic/LargeResultReader.cs`, the success returns of `GetLargeResult`:

| Method | Why |
| --- | --- |
| `PageSequence` (local `Wrap`) | The page sets `HasMoreData` and `Paging`, which `ToolCall` cannot, and the whole envelope is measured to fit the budget. |
| `PageEnvelope` (local `Build`) | The page sets `HasMoreData`, `NextOffset` and `Paging`, and is measured the same way. |

The errors of `GetLargeResult` are thrown; `ToolCall.RunPagedAsync` (added for this) returns the page envelope
unchanged and folds a thrown error as `RunAsync` does.

## Motivation

The service layer no longer returns `SentinelCallToolResult<T>` (`plan_services_return_dtos`, implemented
2026-12-13). Tool methods in `Tools.Basic` and `Tools.Advanced` still construct it by hand at 29 sites
(text search for `return new SentinelCallToolResult<`, 2026-12-14):

| File | Sites |
| --- | --- |
| `RoslynSentinel.Tools.Basic/AdminTools.cs` | 10 |
| `RoslynSentinel.Tools.Basic/LargeResultReader.cs` | 9 |
| `RoslynSentinel.Tools.Basic/ToolsetControlTools.cs` | 3 |
| `RoslynSentinel.Tools.Basic/WorkspaceReadNavigationTools.cs` | 2 |
| `RoslynSentinel.Tools.Basic/ServerStatusTools.cs` | 1 |
| `RoslynSentinel.Tools.Advanced/GenerationTools.cs` | 3 |
| `RoslynSentinel.Tools.Advanced/QualityTools.cs` | 1 |

## Proposal

Convert the 29 sites by hand so the tool returns a value or throws and `ToolCall.RunAsync` builds the
envelope, as the converted tools do. `UnwrapResultEnvelope` does not apply: these are tool bodies, not
service forwarders.

## Decisions

- 2026-12-14: convert the 29 Basic and Advanced sites (owner, over closing the gap as "not a gap").
  The 124 sites in `Tools.Experimental` are out of scope (low-use; see the parked `CodeTransformTools` entry).
- Acceptance: a text search for `return new SentinelCallToolResult<` under `RoslynSentinel.Tools.Basic`
  and `RoslynSentinel.Tools.Advanced` finds only sites listed here with the reason they keep the envelope;
  wire goldens and error codes and wording are unchanged; `Build` reports 0 errors.

## Alternatives considered, not pursued

- Build a rewrite tool: 29 sites in 7 files do not justify it.
- Close as not a gap (the tool layer is allowed to build envelopes): rejected by the owner.

## Open questions (answered at implementation)

- `LargeResultReader` cannot go through `ToolCall.RunAsync` unchanged: see "Sites that keep the envelope".
- A thrown `ResultErrorException` goes out as the carried `ResultError`, unlogged. Any other exception is mapped with
  the tool name as label, the same label the server's catch-all used.

## Cost / risk

Error codes or wording on live tools could change; compare goldens before and after.

## Related

- `plans/closed/plan_services_return_dtos.md`, `plans/closed/plan_envelope_unwrap_tool.md`
- `proposals/proposal_result_envelope_ownership_and_flat_wire.md` (D60)
