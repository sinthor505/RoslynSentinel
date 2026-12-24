# `RetargetForwarderCallers` reports already-retargeted `.Drift.X` calls as unresolved forwarder callers

**Status:** OPEN 2026-12-24. Not blocking: step 7 is committed (fa81e2289) and the apply path wrote correct code; the cause below is read from source but not reproduced or probed (inference).

## What was being attempted

Step 7 of [plan_pwm_extract_drift_status_candidates.md](../plans/plan_pwm_extract_drift_status_candidates.md):
move test call sites from `PersistentWorkspaceManager` (PWM) forwarders to `manager.Drift` / `manager.Status`.

After applying, a verification dry run:

```
RetargetForwarderCallers
  filePath:    RoslynSentinel.Engines.Core.Workspace/PersistentWorkspaceManager.cs
  className:   PersistentWorkspaceManager
  memberNames: GetExternalFileChanges, ClearExternalFileChanges, RegisterOwnWrites,
               GetContentExternalFileChangesAsync, GetWorkspaceStatus, GetHealthComponents,
               GetWorkspaceLoadErrors
  dryRun:      true
```

The plan's "Done when" (a final dry run lists no unresolved site in a test project except fakes and stubs)
cannot be read off this output.

## The exact symptom

As reported by the implementer (the full response was not kept in this doc):

```
Retargeted 0 call site(s) of forwarders in 'PersistentWorkspaceManager'; 75 unresolved.
```

74 of the 75 are calls that had already been retargeted, for example:

```
{"callExpression":"manager.Drift.GetExternalFileChanges","reason":"NoCandidateIntroducible"}
```

`remainingReferences` did not drop (for example still 37 for `GetExternalFileChanges`).

Two further problems from the same session:

- With `callSiteFixups` `"RoslynSentinel.Tests.Services.Basic/UndoChangeConcurrentEditTests.cs:*": "_workspaceManager.Drift"`,
  the two cast-receiver sites (lines 434, 456) stayed `NonSimpleReceiver`. They were hand-edited with `ReplaceSnippet`.
- The `[Obsolete]` messages the apply added name internal classes, for example
  `Use WorkspaceDriftTracker.GetExternalFileChanges`, not the usable accessor path (`manager.Drift`).

## Source trace

All in `RoslynSentinel.Engines.Basic`. Read from the working tree on 2026-12-24; the server reported its binary as stale
at the time of reading.

**1. False unresolved rows (inferred mechanism).**

- `ForwarderSiteRetargeter.cs:53` takes every location from `SymbolFinder.FindReferencesAsync(forwarder.Symbol, ...)`,
  which cascades across interface implementations.
- PWM implements `IWorkspaceHealthReporter` but not `IWorkspaceDrift` (`PersistentWorkspaceManager.cs:49`).
  `FakeWorkspaceManager` implements both (`RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs:33`), and both declare
  `GetExternalFileChanges`. The fake's one method therefore links PWM's forwarder to `IWorkspaceDrift.GetExternalFileChanges`,
  so `manager.Drift.X()` sites come back as references to the PWM forwarder.
- The method path (`RetargetSiteAsync`) never checks the receiver's static type. The property path does
  (`ForwarderSiteRetargeter.cs:251`, `IsOldClassOrSubclass`, refusal `ReceiverNotOldClass`).
- `manager.Drift` passes `IsSimpleReceiver` (line 156), then `ResolveInstanceReceiver` (line 162) looks for an in-scope
  `WorkspaceDriftTracker`. That class is internal and tests hold none, so the result is `NoCandidateIntroducible`.
- `CopyAndObsolete/ForwarderCleanup.cs:367` (`CollectRemainingReferencesAsync`) counts the same cascaded references with
  no receiver filter. That explains the unchanged `remainingReferences`.

**2. Fixup ignored for cast receivers (confirmed by reading).** `ForwarderSiteRetargeter.cs:156` refuses a non-simple
receiver and returns before `fixups.Match` (line 325, inside `ResolveInstanceReceiver`). No fixup key can reach such a
site, and the response does not say the fixup was ignored. This is already noted in the `MoveMember`/retarget TOOL-GAP
entry in [TODO.md](../TODO.md) (2026-12-18).

**3. `[Obsolete]` text (confirmed by reading).** `ForwarderCleanup.cs:261` takes the target type's display name and
`ForwarderCleanup.cs:335` (`BuildUseMessage`) emits `"Use " + targetType + "." + methodName`. Neither accessibility nor
the public accessor that exposes the target (`Drift`) is considered.

## What is and is not confirmed

Confirmed:

- The output above was observed by the implementer; fa81e2289 is committed and the applied edits were correct.
- The code paths in items 2 and 3, and the missing receiver-type check for methods in item 1.
- The interface lists of PWM and `FakeWorkspaceManager`.

Not confirmed:

- That the fake's dual implementation is what links the references. No probe without the fake was run.
- Which of the 75 rows is the one that is not an already-retargeted call.
- A consequence of the inference: `removeForwarders: true` would never remove these forwarders while the linked
  `.Drift` calls count as references. Not tried (step 7 used `removeForwarders: false`).
- The implementer also expected a `"*"` fixup to produce `.Drift.Drift`. The source does not support that for a literal
  value: line 170 replaces the whole receiver expression with the fixup value. It would instead overwrite every one of
  these receivers with the same text (`other.Drift` becomes `_workspaceManager.Drift`), which can be wrong or not
  compile. Not tried.
- Possible silent wrong write, from reading only and not observed: a cascaded site on an unrelated receiver (fake or
  stub) with exactly one in-scope candidate of the target type would be rewritten to that candidate
  (`ForwarderSiteRetargeter.cs:309`, lone candidate, existing TODO there).

## Why this matters

A run after a successful apply looks like a failure: 75 unresolved, reference counts unchanged, and a reason that
suggests a missing holder. A caller cannot tell which rows still need work, and supplying fixups as the response invites
could rewrite correct code. The cast case accepts a fixup and drops it without saying so. The `[Obsolete]` text sends the
next reader to a type that caller code cannot name.

## Suggested direction (not implemented)

- In `RetargetSiteAsync`, classify a site by the receiver's static type before resolving a candidate. A receiver that is
  not the old class or a subclass is not a call of this forwarder: drop it from the unresolved list, or report it as
  `ReceiverNotOldClass` without offering a fixup. Apply the same filter to the remaining-reference count. Decide how
  calls through an interface PWM implements should be treated (they do reach the forwarder).
- Reproduce first with a small fixture: an old class, two interfaces declaring the same method, and a second type
  implementing both.
- When a fixup key matches a site that is refused before fixups are consulted, say so in the row. Separately, decide
  whether a fixup may replace a cast receiver.
- Build the `[Obsolete]` message from the public accessor on the old class that returns the target type or its interface
  (`Use Drift.GetExternalFileChanges`); fall back to the type name only when the type is accessible.
