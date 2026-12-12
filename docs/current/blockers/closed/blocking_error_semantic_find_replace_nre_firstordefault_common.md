# `SemanticFindReplace` replaceInvocation throws NullReferenceException for parameterless `Enumerable.FirstOrDefault` in RoslynSentinel.Common

**Status:** CLOSED 2026-12-12. Fixed in `InvocationReplacer`; the live server needs a restart to pick it up.

## Resolution

Root cause (reproduced in `InvocationReplacerExtensionTests.Extension_CallIsReceiverInsideConditionalChain_IsRewritten`; stack: `SyntaxFactory.FindConditionalAccessNodeForBinding` <- `Binder.GetReceiverForConditionalBinding`): suspect 1 was right, but the shape is a call that is the receiver (`Expression`) of a later `?.` link, such as `a?.B?.FirstOrDefault()?.C` (`Llm/LmStudioClient.cs:69`). `GetExtensionSkipReason` only climbed to the enclosing `ConditionalAccessExpressionSyntax` when the call was its `WhenNotNull`, so it speculatively bound a bare `.FirstOrDefault()` member binding with no `?.` link around it, and Roslyn threw a NullReferenceException. Fix: the climb also continues when the call is the receiver of a link and the receiver chain starts with a member or element binding (`StartsWithConditionalBinding`). Second fix: `PlanAsync` now catches an unexpected exception per site and records it as an Unsupported site whose reason names the exception type and file:line, so one bad site cannot fail a project-wide scan. No test covers that catch (it needs an injected failure); the root-cause test covers the shape.

Original report follows.


## What was being attempted

Plan `docs/current/plans/plan_explicit_intent_selection_migration.md`, Step 6 (project `RoslynSentinel.Common`): rewrite every parameterless `Enumerable.FirstOrDefault<T>(IEnumerable<T>)` call to `IntentSelection.FirstInOrderOrDefault<T>(IEnumerable<T>)`.

Exact call (preview mode), run twice, reproducible also when run alone:

```
SemanticFindReplace(
  operation: replaceInvocation,
  mode: preview,
  symbol: "M:System.Linq.Enumerable.FirstOrDefault``1(System.Collections.Generic.IEnumerable{``0})",
  factory: "M:RoslynSentinel.Common.Utilities.IntentSelection.FirstInOrderOrDefault``1(System.Collections.Generic.IEnumerable{``0})",
  projectFilter: "RoslynSentinel.Common")
```

Contrast (same project, same session):
- The other 11 mapping operations of the plan preview fine in `RoslynSentinel.Common`.
- The predicate form of FirstOrDefault previews fine there (14 sites found).
- The parameterless form worked in earlier projects of the same plan (Services.Basic, Server.Advanced, AgentLoop and others).

## The exact symptom

errorCode `Exception`:

```
SemanticFindReplace failed unexpectedly (NullReferenceException). Data: Object reference not set to an instance of an object.
```

No stack trace, no file, no site is reported, so the caller cannot tell which of the Common call sites triggers it.

## Source trace

Not traced. No stack trace was available and the tool was deliberately not re-run for this write-up.

Call path (read from source): `SemanticFindReplaceTools.SemanticFindReplaceTool` -> `SemanticFindReplaceService` (`RoslynSentinel.Services.Basic/Refactoring/SemanticFindReplaceService.cs:102`, `_engine.ReplaceInvocationAsync`) -> `SemanticReplaceEngine.ReplaceInvocationAsync` (`RoslynSentinel.Engines.Basic/SemanticReplaceEngine.cs:1523`) -> `InvocationReplacer.PlanAsync` (`RoslynSentinel.Engines.Basic/InvocationReplacer.cs:31`).

Suspects, all hypotheses (a project-wide scan visits every call site, so one odd site in Common can fail the whole preview):

1. `InvocationReplacer.GetExtensionSkipReason` (InvocationReplacer.cs:~383-460), the extension-syntax retargeting path. It builds a detached copy of the call and binds it speculatively. Likeliest null-dereference locations:
   - line 415, `expression.ReplaceNode(name, ...)`, after the loop that climbs `ConditionalAccessExpressionSyntax` parents. Conditional-access receivers such as `parsed?.Choices?.FirstOrDefault()?.Message?.Content` (`Llm/LmStudioClient.cs:69`) and `instances.FirstOrDefault()?.Version.ToString()` (`Workspace/WorkspaceStatusBuilder.cs:32`) are the only sites that exercise the climb.
   - lines 423, 430, 437, `model.TryGetSpeculativeSemanticModel(position, ...)`. Roslyn can throw inside this for positions it cannot host (for example inside a field initializer, lambda or expression-bodied member) instead of returning false.
   - line 450, `renamedName?.Parent?.Parent` is null-guarded, so it is the least likely.
2. ImmutableArray receivers, for example `solution?.GetDocumentIdsWithFilePath(target).FirstOrDefault()` (`Persistent/WorkspaceManager.cs:2906`). This binds to `ImmutableArrayExtensions.FirstOrDefault`, not `Enumerable`, so `Matches` (line ~540) should reject it, but a candidate-symbol path (`info.CandidateSymbols`) was not ruled out.
3. Multi-line chained receivers (`LineEndings/EolUtilities.cs:37`, after Select/Where) and a receiver that is itself an invocation (`Workspace/SolutionFolderItemReader.cs:47` `line[(eq + 1)..].Split(',').FirstOrDefault()`, `OperationBlobWriter.cs:339` `Directory.EnumerateFiles(...).FirstOrDefault()`).
4. Possible unrelated cause: the unhandled-exception wrapper in the service hides which of the above threw. Only a stack trace distinguishes them.

Other bare `.FirstOrDefault()` sites in Common (about 14 lines found with `Search` text): `Workspace/WorkspaceStatusBuilder.cs:26` and `:32` (`instances.FirstOrDefault()`).

## What is and is not confirmed

Confirmed (reported by the dispatching session):
- The failure is deterministic, reproducible alone, and specific to the parameterless FirstOrDefault mapping in `RoslynSentinel.Common`.
- The error text above is verbatim.
- Other mappings and the predicate form work in the same project; the parameterless form worked in other projects.

Environment: the running server binary reports `isServerBinaryStale: true` relative to HEAD. It is believed to include the extension-syntax retargeting fix from the `f257fe19` era; that was not independently verified, and nothing more is asserted about the binary.

Not confirmed: which site throws, which line throws, whether the cause is in `InvocationReplacer` at all (the wrapper could be hiding a throw elsewhere in the pipeline, for example in the apply/validate preview rendering).

## Why this matters

- Impact: the parameterless FirstOrDefault rewrite cannot be previewed or applied by the tool in Common. The dispatcher will hand-fix the residual sites (at most 10 are allowed per project) and continue the plan.
- Environment defect: the tool fails the whole project-wide operation on one problematic site, with a generic wrapper message and no site, file or line. The tool should skip an unbindable site with an `Unsupported` reason (as it does elsewhere, see the `SemanticReplaceRole.Unsupported` path) or at least name the site it failed on. A caller cannot diagnose or narrow this.

## Suggested direction (not implemented)

1. Reproduce with a stack trace: run the same call against the server with exception detail enabled (or under a debugger), or run `InvocationReplacer.PlanAsync` in a test against a trimmed copy of the Common sites listed above. Bisect by site category (conditional access, ImmutableArray, chained) to find the throwing line.
2. Make the per-site work in `PlanAsync` (lines ~140-215) catch an exception per name and record an `Unsupported` site ("could not analyse call: <exception type>") so one bad site cannot fail the project scan.
3. Make the service's unexpected-exception message include the throwing method and top stack frame so the next such failure is traceable.
4. Add a regression test with a conditional-access receiver and an ImmutableArray receiver once the culprit is known.
