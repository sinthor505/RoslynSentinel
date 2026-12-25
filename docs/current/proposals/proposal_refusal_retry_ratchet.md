# A ratchet for refusals that name neither a retry nor a block reason

**Status:** APPROVED 2026-12-23. The typed `BlockReason` fact is built (2cfb709fa); the ratchet itself is left.

## Motivation
CLAUDE.md requires every refusal, error and hint to name a verified one-call retry or a concrete block reason. Nothing
checks it. Measured 2026-12-23: 624 of 996 sentinel-family throw sites in 93 files carry no marker (170 of 214
`TargetIneligibleException` sites).

## Proposal
- A per-file count baseline of unmarked throw sites in `Engines.*` and `Services.*`, so a file can only improve.
- Markers that count: `Facts`, `BlockReason`, `RetryInputsHint`, `Candidates`, `MissingTargetKind`.
- Template: `Tests.Ratchets/ExceptionCodeUseRatchetTests.cs` with `SourceCountBaseline`.
- Add the missing unit test for `Rendering/BlockReasonRenderer.cs` in the same slice.

## Decisions
- 2026-12-16: not covered by [plan_dead_end_checks](../plans/closed/plan_dead_end_checks.md) (facts only, refusal kinds excluded by its Q6), so it is separate work.
- 2026-12-18 (owner): add a typed `BlockReason` fact, give `TargetIneligibleException` an overload that requires it, and let the ratchet check types.
- 2026-12-23 (owner): a per-file count baseline of unmarked sites, with the markers above.

## Alternatives considered, not pursued
- A hook on new throw sites: the ratchet test catches the same thing without slowing edits.

## Open questions
None.

## Cost / risk
One ratchet test, one baseline file and one unit test; effort M. The baseline moves whenever a file with unmarked sites is split.

## Related
- [TODO.md](../TODO.md)

## Moved from TODO.md (2026-12-25)
- [READY] Ratchet: every refusal names a verified retry or a block reason (2026-12-16) - CLAUDE.md edge-case rule made mechanical: a test or hook fails when a new `SentinelException` throw site or refusal row (`SuggestedFix`, hint) carries neither a next-call hint nor a block-reason fact; needs a design pass on what counts as a retry in the type system (a typed `ToolCallHint`, a `BlockReason` fact) and a baseline for existing sites like `MessageTextRatchetTests`; scoped 2026-12-16: NOT covered by [plan_dead_end_checks](../plans/closed/plan_dead_end_checks.md) (facts-only, refusal kinds excluded by its Q6), so a separate plan after Phase 5.3; baseline ratchet over `new XException(` sites in Engines.*/Services.* with no marker (779 sentinel-family sites on 2026-12-18, unmarked share not measured; markers `Facts =`, `MissingTargetKinds`, `Candidates`, legacy `ToolCallHint`), template `ExceptionCodeUseRatchetTests` + `SourceCountBaseline`; decided 2026-12-18 (owner): add a typed `BlockReason` fact, `TargetIneligibleException` gains an overload that requires it, and the ratchet checks types; `BlockReason` (Common/EngineHints) and the `TargetIneligibleException` overload are built (2026-12-23, 2cfb709fa); left: the ratchet itself, measured 624 unmarked of 996 sentinel-family sites in 93 files (170 of 214 TargetIneligibleException) decided 2026-12-23 (owner): per-file count baseline of unmarked sites (markers `Facts`, `BlockReason`, `RetryInputsHint`, `Candidates`, `MissingTargetKind`); also add the missing unit test for `Rendering/BlockReasonRenderer.cs`; template `Tests.Ratchets/ExceptionCodeUseRatchetTests.cs:33`; effort M
