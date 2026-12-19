# Idea: audit the server for weak-model guardrails that tax strong callers

**Status:** NOT DESIGNED 2026-12-01. Prompted by the owner's Mission revision (CLAUDE.md "Guardrails are training wheels").

## What happened

The Mission now puts strong callers (Claude) first and makes weak-model guardrails opt-in. Several
existing behaviours were added to stop weak-model failures and apply to every caller:

- Mandatory `reason` param on many tools (Search, GetFileOutline, ...: "min 10 chars, has a space";
  `ToolCallReason` converter throws `JsonException` on a short reason, `ToolCallReason.cs:29-46`).
- Model-guard call-tool filters active in Claude sessions: LoopLatch, OrientationBreaker (zero-hit text
  Search), ErrorPolicy hint text, HaltStamp (`Server.Advanced/ServiceRegistrationExtensionsBasic.cs:299-339`).
- ArgumentValidation repairs (case, aliases, flat-batch wrapping) and hint verbosity sized for weak models.
- Former CLAUDE.md rule "a tool param added to stop a known model failure is mandatory", now reversed.

## The actual gap

No inventory says which behaviours are weak-model guardrails, what each costs a strong caller (tokens,
round-trips, refusals) and whether it is gated by a mode, toolset or assistance level.

## Possible fixes (not decided)

- Inventory pass (explore agent): every mandatory guard param, guard filter and verbose hint; per item,
  the failure it prevents, the cost to a strong caller, and the current gate.
- Per item: keep (costs nothing), move behind a weak-model mode/assistance level
  (`reference_test_assistance_levels`, `AgentOperatingModeOptions`), or make optional.
- Trade-off: model-eval baselines may shift when guards move behind a mode; evals must set the mode
  explicitly.

## Related

- CLAUDE.md Mission and Agent conduct (2026-12-01 revision)
- proposals/proposal_playbook_runner.md (open question 2: guards inside playbook runs)
- Memory: project_roslyn_sentinel_purpose

## Decisions

- 2026-12-18 (todo review): Q: make the mandatory `reason` parameter optional? Chose: keep it mandatory, because it lets the owner review Claude tool actions and the errors seen come from calling a tool whose schema is not loaded (after compaction, first turn), not from `reason` itself. Check: the audit lists no `reason` removal.
