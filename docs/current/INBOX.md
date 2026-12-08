# INBOX - untriaged issues

Rules: (1) append one line the moment an issue is noticed, before continuing:
`- YYYY-MM-DD HH:mm <symptom> - <evidence: file:line, quoted error, run/turn id> - <code TODO location, or "no code spot">`;
(2) append only - never edit or reorder another line, so concurrent sessions do not collide; (3) an issue with
a code location also gets its inline `// TODO:` (CLAUDE.md, Deferred issues) - the code stays the source of truth,
this line is the pointer; (4) do not judge size or cause when adding - triage does that; (5) `todo-review` and
`todo-punchlist` triage every line: move it to [TODO.md](./TODO.md) (with a doc if it needs design), fix it, or
close it with a reason in [CLOSED.md](./CLOSED.md), then delete the line here. Code TODO markers are listed in
[todo_markers.md](../generated/todo_markers.md) (regenerate with `pwsh -NoProfile -File scripts/Get-TodoMarkers.ps1`).

## Untriaged
- 2026-12-07 16:22 EvalRunReader drops the error code of an offload pointer (LargeResult shape returns before reading errorData/errorCode) - seen while adding Get-ResponseErrorCode (plan_result_envelope_status_rules Step 2c) - scripts/eval-review/EvalRunReader.ps1 ConvertTo-EvalShapeResult
- 2026-12-07 16:35 The dog-fooding hook block message suggests `McpToolsetControl(toolSet: git, enabled: true)`, but the tool takes `names` and `git` is not a toolset name ("Not a tool, class or toolset name: 'git' (closest: Git)") - .claude/hooks/enforce-dogfood.ps1 - no code spot
- 2026-12-07 16:44 McpServerStatus reports ExposedBy "toolset:" (no name) for a tool enabled by name through McpToolsetControl (ToolSurfaceRow.ToolSet is null outside the legacy runtime layer); blocks migrating McpServerStatusToolListingTests off obsolete SetEnabled(ToolSetName, bool) - code reading of ToolSurfaceController.Refresh and ServerStatusTools ExposedBy - RoslynSentinel.Tools.Basic/ServerStatusTools.cs
- 2026-12-07 16:50 Tool-comparison tasks M2 and N1 are stale: M2 targets the removed GitImpl.cs (setup measures 0, manifest 15), N1 baseline 188 now measures 335 - Invoke-ToolComparison.ps1 -SetupOnly at d08e1565 - scripts/tool-comparison/tasks.psd1
- 2026-12-07 17:15 Search symbol mode does not find a record's positional property: NotFound "Symbol 'Code' (any) in type 'TestScaffoldResult' was not found" while listing it as declared in that type and suggesting the same call back - plan_result_envelope_status_rules Step 5a, TestingEngine.cs TestScaffoldResult - no code spot
- 2026-12-07 17:30 After the envelope rule, a failed (unmapped, non-compile) ApplyDiff/ApplyUnifiedDiff write is isError:true when the payload is the ApplyChangesResult itself but isError:false when BuildDiffApplyResponseData wraps it (returnDiff or hunk findings) - code reading, plan_result_envelope_status_rules Step 5 - RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs BuildDiffApplyResponseData (no TODO placed: peer has uncommitted edits in the file)
- 2026-12-07 17:40 LoadSolution: a restore that ran but left already-advised projects unrestored reports no count - punchlist #5 - code TODO above BuildStillUnrestoredFindings in RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs
- 2026-12-07 17:40 ApplyDiff/ApplyUnifiedDiff log the expected no-type-left refusal at Error level - punchlist #7 - code TODO in RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs CheckDiffTypeDeclarations
- 2026-12-07 17:40 ApplyDiff/ApplyUnifiedDiff have no shrink guard (only the no-type-left refusal and namespace warning) - punchlist #7 - code TODOs in RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs apply paths
- 2026-12-07 17:40 SIGNAL-GAP the unrestored project count exists only in Finding message text - Finding has no typed field - RoslynSentinel.Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs:813 (suggest a typed fact on the finding or result)
- 2026-12-07 17:40 SIGNAL-GAP the type names moved to the global namespace exist only in Finding message text - RoslynSentinel.Services.Basic/FileEdits/TypeDeclarationEditGuard.cs:75 (suggest a typed fact)
- 2026-12-07 17:55 invertBoolean early-static-read refusal follows only same-type members, so a read reached through another type during static init is missed - punchlist engine edge cases - code TODO in RoslynSentinel.Engines.Basic/SemanticReplaceEngine.cs FindReadBeforeStaticInitializationAsync
- 2026-12-07 18:40 SIGNAL-GAP the keep-mode staying-user refusal shares TargetIneligible and lists the users only in message text - punchlist #45 - RoslynSentinel.Engines.Basic/MemberMoveEngine.cs keep-mode eligibility (suggest a typed user list)
- 2026-12-07 19:00 A symbol zero hit after a rename states the edit-effect fact twice (hint text via SpeculativeAdvice.Resolve and the EditEffect finding) - code reading, plan_result_envelope_status_rules Step 11 - RoslynSentinel.Services.Basic/Navigation/ZeroHitEvidence.cs For
- 2026-12-07 19:00 Eval scenario SearchContainingTypeMiss seeds a symbol miss as its first failed call; that call is now a success with a hint - plan_result_envelope_status_rules Step 11 - RoslynSentinel.Tests.Harness/FaultScenarios.cs SearchContainingTypeMiss
- 2026-12-07 19:05 SIGNAL-GAP a symbol zero hit reports the hidden test-project hits only in the Caveat hint text - RoslynSentinel.Services.Basic/Navigation/SymbolNavigationService.cs LocateSymbol hiddenNote (suggest a typed hidden-hit count) - no code TODO
- 2026-12-07 18:05 TagTestCategories nothing-written note says the plan had no edits or attributes already exist even when a project failed (partially_applied with no file) - code reading, plan_result_envelope_status_rules D30 fix - RoslynSentinel.Services.Basic/Refactoring/TestCategoryApplyReport.cs Note
