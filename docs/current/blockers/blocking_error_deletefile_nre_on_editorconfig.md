# `DeleteFile` fails with NullReferenceException on tracked `.editorconfig` files

**Status:** OPEN 2026-11-30. Root cause NOT traced to a source line: the failure surfaces only through the tool-boundary catch, which drops the stack trace; candidate sites are listed below as hypotheses.

## What was being attempted

Consolidating 15 identical per-project test `.editorconfig` files (11595 bytes each, tracked in git, on disk) into one
path-scoped section `[RoslynSentinel.Tests*/**.cs]` in the root `.editorconfig`. The owner approved the merge and the
root edit is done (CRLF verified). The 15 per-project files must now be deleted; CLAUDE.md forbids shell deletion of
tracked files, so `DeleteFile` is the only permitted route.

Tool: MCP `DeleteFile` (RoslynSentinel server, session d8b89ffa), one call per file with the absolute path of each
`<project>\.editorconfig`. Attempted and failed, all with the same error, for 8 of 15 files:
`RoslynSentinel.Tests`, `RoslynSentinel.Tests.Advanced`, `RoslynSentinel.Tests.Asyncify`, `RoslynSentinel.Tests.Basic`,
`RoslynSentinel.Tests.Battery.Advanced`, `RoslynSentinel.Tests.Battery.Basic`, `RoslynSentinel.Tests.ErrorVariants`,
`RoslynSentinel.Tests.Git`. The other 7 were not attempted (no point repeating a deterministic-looking failure).
`RoslynSentinel.Tests.Integration/.editorconfig` is intentionally excluded from the consolidation.

## The exact symptom

Result `errorCode: "Exception"`, `isServerBinaryStale: true`, message:

```
DeleteFile for 'RoslynSentinel.Tests\.editorconfig' failed unexpectedly (NullReferenceException). Data: Object reference not set to an instance of an object.
```

The same shape for each of the other 7 paths with the project name substituted. No file was deleted; all 15 still exist
with identical content.

## Source trace

Not traced to a line. What the source shows:

- The message is built by `RoslynSentinel.Common/ToolErrorMapper.cs:71`
  (`$"{context} failed unexpectedly ({ex.GetType().Name}). Data: {ex.Message}"`), called from the outer `catch (Exception ex)`
  of `DeleteFileTool` in `RoslynSentinel.Tools.Basic/WholeFileWriteImpl.cs` (method starts at line 127; outer catch at about
  line 194-198, context string `$"DeleteFile for '{filePathResolved}'"`). The mapper keeps only the exception type and
  message, so the throwing frame is not in the tool result. The same catch calls `_logger.LogError(ex, "DeleteFile failed for '{FilePathWrapper}'", ...)`
  (line 194), so the stack trace should be in the server log for session d8b89ffa; it was not retrieved here (no log
  located; the copies under the scratch dir that matched that text are stale repo copies, not logs).
- Because the exception reached the OUTER catch, it was thrown outside the inner guards. Read and ruled out as the throw
  site (by reading, not by running):
  - `RecordDeleteEffectsAsync` (`WholeFileWriteImpl.cs` ~line 203-231): wrapped in its own try/catch, fail-open.
  - `DeleteFileEditEffectFacts.DescribeDeclaredTypesAsync` (`RoslynSentinel.Engines.Basic/DeleteFileEditEffectFacts.cs`): null-checks the document, returns `[]` for a file not in the solution.
  - `NonProjectFile.Classify` (`RoslynSentinel.Common/NonProjectFile.cs`): null-safe for solution and solution root; an existing `.editorconfig` under the root classifies as `EligibleText` and proceeds.
  - The delete pass in `PersistentWorkspaceManager.ApplyProposedChangesCoreAsync` (`RoslynSentinel.Common/PersistentWorkspaceManager.cs` ~line 2652-2675): has its own per-file catch that records into `failed`, so a throw there would surface as `IsError` with a summary, not as this message.
  - `ValidationEngine.ValidateChangesAgainstBaselineAsync` (`RoslynSentinel.Common/ValidationEngine.cs` ~line 160-170): `GetDocumentIdsWithFilePath(...).FirstOrDefault()` then `continue` on null; no dereference.
- NOT read, so still candidates (all run on the delete path between the Classify check and the result): the middle of
  `ApplyProposedChangesCoreAsync` (stale-read/opener-conflict checks ~2386-2420, `CheckConcurrentEditConflict` ~2488,
  `RevalidateAfterForeignWriteAsync` ~2495, pre-image capture ~2535-2566, `CheckFoldPendingAsync` ~2618, the
  post-write workspace sync `ApplyInMemoryDocumentUpdatesAsync`, `RecordEditAttributions` ~3167-3180),
  `WriteRefusal.TryMap` / `WriteRefusal.LedgerOf`, and `OperationBlobHelper.WriteBlobForApplyAsync`.
- Hypothesis (unverified, from the task brief): code that maps a deleted path to a Roslyn `Document` (or its project) and
  dereferences the null for a file Roslyn tracks as an `AnalyzerConfigDocument` rather than a `Document`, or that assumes a
  `.cs`-shaped file name. The reading above does not confirm this; `.editorconfig` has no extension, so
  `Path.GetFileNameWithoutExtension` / `Path.GetExtension` based code also deserves a look.
- The running binary is flagged stale (`isServerBinaryStale: true`), so the source on disk may not match the code that threw.

## What is and is not confirmed

Confirmed: 8 of 8 attempted `.editorconfig` deletes returned the NullReferenceException error; the files exist, are
tracked and are non-C#; the error text comes from `ToolErrorMapper.cs:71` via the `DeleteFileTool` outer catch; the
throw is therefore outside the inner try/catch regions listed above.

Not confirmed: the throwing frame; whether the trigger is the `.editorconfig` file kind (an `AnalyzerConfigDocument` in the
loaded solution), the leading-dot/no-extension name, the file size, or something unrelated to file kind (state of the
session's ledger or workspace); whether `DeleteFile` works on other non-`.cs` tracked files such as a `.md` (not tested,
because that would delete a real file); whether the stale binary matters; whether the remaining 7 files fail identically.

## Why this matters

An environment defect: a documented, mandated route for deleting tracked files fails with a bare .NET exception name and
no actionable fact (no path stage, no cause, no next call), and the only alternative CLAUDE.md allows is none, so the
session is blocked on the consolidation. `.editorconfig` is a normal repo file the tool should either delete or refuse with
a structured, specific error. The raw `NullReferenceException` also falls short of the tool-error doctrine (structured,
actionable error at the tool boundary) and, because the mapper drops the frame, the failure cannot be diagnosed from the
tool result alone.

## Suggested direction (not implemented)

1. Retrieve the server log entry `DeleteFile failed for '...editorconfig'` for session d8b89ffa to get the stack trace and
   name the throwing line; if it is not logged, reproduce under a debugger or a unit test that calls `DeleteFileTool` on a
   tracked `.editorconfig` in a loaded fixture solution (and on a `.md`) to separate file-kind from state.
2. Fix the null dereference at that line; consider having the tool boundary include the throwing method name (not the
   stack) in the `Exception` result so the next report is traceable.
3. Add a regression test: delete a tracked non-source file with no extension (`.editorconfig`) and a `.md` through
   `DeleteFile`; assert success and that the file is gone.
4. After the fix and a server restart (`McpServerControl`, see `reference_live_server_freshness.md`; this also clears the
   stale-binary flag), resume: delete the 15 per-project `.editorconfig` files (not the Integration one), run `Build`, and
   confirm the root `[RoslynSentinel.Tests*/**.cs]` section yields the same effective settings.

State left behind: root `.editorconfig` edited (new test section appended); the 15 per-project files untouched, so build
behaviour is unchanged.
