# Idea: compile-gate report mode - apply semantic edits that leave errors, return the residue

**Status:** PARKED 2026-12-23, revisit later (see Decisions). Raised 2026-12-01. Owner 90/10 rule: tools or a playbook do most of a task, hand fixes cover the edge cases; all-or-nothing validation should not block that.

## What happened

Engine write tools go through `ValidateAndApplyService.ValidateAndApplyAsync`
(`RoslynSentinel.Common/ValidateAndApplyService.cs:23-251`). It compiles the whole change set
(`validationEngine.ValidateChangesAsync`) and, when `validation.IsError` and no eval auto-correction
lands, returns a rejection and writes nothing (`if (correction is null && validation.IsError)` ->
`BuildValidationRejectionAsync`). No parameter lets a caller apply anyway.

Example: a family namespace move whose only leftover is a stale type name in a string literal (INBOX
2026-12-01 20:25) is all or nothing, although the semantic part (moves, usings, references) is correct
and the residue is a one-line hand fix.

## The actual gap

The compile gate is a weak-model guardrail applied to every caller. A strong caller or a playbook
cannot choose "apply the semantic edit, tell me exactly what is left".

## Possible fixes (not decided)

- `compileGate: strict | report` on the helper and on the write tools that call it. `strict` (default)
  keeps today's behaviour, the training wheels. `report` applies, and returns the remaining
  diagnostics grouped by file (with the edit-impact detail `describeEditImpact` already builds) as the
  hand-fix list.
- Expose it per call, and as the default inside playbook runs (`proposals/proposal_playbook_runner.md`).
- Open: does `ValidateChangesAsync` reject only errors the change introduces, or every error in the
  candidate solution? If the latter, later edits to a tree already holding errors would be refused, so
  the gate must compare against the pre-edit baseline. Not read yet.
- Open: interplay with `MarkGatePassed` / re-validation after a foreign write, `preValidatedAgainst`,
  and the chokepoint's own `validateChanges` flag (`ApplyProposedChangesAsync`).
- Trade-off: a tree left non-compiling between calls loses semantic-model quality for later queries in
  the broken files; the residue list should be small and fixed promptly.

## Related

- `proposals/proposal_playbook_runner.md` (depends on this for continue-on-error runs)
- `ideas/idea_weak_model_tax_audit.md`
- CLAUDE.md Mission (2026-12-01): "Automate the bulk, hand-fix the edge cases"
- Memory: project_roslyn_sentinel_purpose (90/10 rule)

## Decisions

- 2026-12-23 (todo review): Q: report mode, separate behaviour, or one setting everywhere? Chose separate behaviour with a stated rule (text tools may leave errors on explicit validateOnApply:false and report them; semantic tools always strict; a batch is one atomic set; item loops skip and report), because only the parked in-server playbook asks for report mode and it would need the call-binding checks reworked. Check: a validateOnApply:false write returns the newly introduced errors.
- 2026-12-23 (todo review): Owner revisited: report mode is parked, not rejected, as it may be useful sometimes. The separate-behaviour rule holds until then. Revisit when a real task is blocked by a semantic tool refusing errors the caller would hand-fix, or when the in-server playbook runner is unparked.
