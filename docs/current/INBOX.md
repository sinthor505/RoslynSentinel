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
- 2026-12-15 19:40 FileNotFoundMessage.Build overloads are superseded by Compose and stay [Obsolete] (~111 CS0618 warnings) until plan Step 41 removes them - RoslynSentinel.Common/NotFound/FileNotFoundMessage.cs Compose - TODO at Compose (covered by plan_shared_text_builders_typed_facts Step 41)
- 2026-12-15 20:15 MigrationScanSummary.FlagPhase drops the inner BatchResultSummary Facts (record is not an IHasFacts) - RoslynSentinel.Common/Migration/MigrationEnvelope.cs FlagPhase parameter - TODO at FlagPhase (plan_shared_text_builders_typed_facts Step 15)
- 2026-12-15 20:40 ExtractLocalVariableAsync lead names GetFileOutline outside the shared builders - RoslynSentinel.Engines.Basic/BasicRefactoringEngine.cs ExtractLocalVariableAsync - TODO at the ToolCallHint.Call line (plan_shared_text_builders_typed_facts Step 13)
- 2026-12-15 14:21 Migration flags written into source keep the diagnosis and lose the next step (Q21) - RoslynSentinel.Engines.Advanced/AsyncBatchEngine.cs RunBridgeBatchAsync pre-condition flag write (~:794) - TODO at that flag write (plan_shared_text_builders_typed_facts Step 18)
- 2026-12-15 14:21 Migration flags written into source keep the diagnosis and lose the next step (Q21) - RoslynSentinel.Services.Advanced/Asyncify/AsyncifyService.cs RunHandlerConvertPhaseAsync FlagMigrationCandidateAsync calls (~:2996 and ~:3038) - TODO at both flag writes (plan_shared_text_builders_typed_facts Step 19)
- 2026-12-15 22:10 DeleteFileMissTextAsync names DeleteFile and Search itself (ToolCallHint) outside the shared builders - RoslynSentinel.Services.Basic/FileEdits/WholeFileWriteService.cs DeleteFileMissTextAsync - TODO above the method (plan_shared_text_builders_typed_facts Step 21)
- 2026-12-15 22:10 No-solution file-miss text names LoadSolution itself, no facts - RoslynSentinel.Services.Advanced/Generation/GenerationService.cs (GenerateHttpClientTool, InterpolateStringSafeTool) and Refactoring/AdvancedRefactoringService.cs GetFileNotInSolutionError - TODO at each no-solution branch (plan_shared_text_builders_typed_facts Step 24)
- 2026-12-15 22:10 ImpactAnalyzer file-miss drops the facts because ImpactReport has no Facts member - RoslynSentinel.Engines.Basic/ImpactAnalyzer.cs AnalyzeImpactAsync - TODO above the return (plan_shared_text_builders_typed_facts Step 25)
- 2026-12-15 22:10 isCallable parameters of the file-miss builders are ignored until removal - WorkspaceFileEditService/WorkspaceReadNavigationService BuildFileNotFoundError and DocumentLookupResult Describe/GetDocumentOrThrow/ToResultError - TODO at each (plan_shared_text_builders_typed_facts Step 41)
- 2026-12-15 22:40 SIGNAL-GAP: the NoSimilarName/Candidate facts do not say the "may have been renamed/does not exist" hedge was replaced by a recorded-delete sentence, so two tests keep a Does.Not.Contain on message prose - RoslynSentinel.Tests/SpeculativeAdviceTests.cs:273 and :290 - TODO at both (plan_shared_text_builders_typed_facts Step 26; suggested signal: an edit-effect field on the fact)
- 2026-12-15 22:40 FileNotFoundMessage.OutsideSolutionComposed lists same-name candidate paths in the message but emits no Candidate facts, so no ReadFile hint can follow on that branch - RoslynSentinel.Common/NotFound/FileNotFoundMessage.cs OutsideSolutionComposed (~:216) - no code TODO yet (found by the Step 26 test-writer)
- 2026-12-15 23:10 AnalyzeControlFlowAsync lead names GetFileOutline and Search itself (ToolCallHint) outside the shared builders - RoslynSentinel.Engines.Basic/BasicRefactoringEngine.cs AnalyzeControlFlowAsync not-found throw - TODO above the throw (plan_shared_text_builders_typed_facts Step 34)
- 2026-12-15 23:10 AnalyzeDataFlowAsync lead names GetFileOutline and Search itself (ToolCallHint) outside the shared builders - RoslynSentinel.Engines.Basic/BasicRefactoringEngine.cs AnalyzeDataFlowAsync not-found throw - TODO above the throw (plan_shared_text_builders_typed_facts Step 34)
- 2026-12-15 23:10 GetSummaryCommentAsync lead names Search and GetFileOutline itself (ToolCallHint) outside the shared builders - RoslynSentinel.Engines.Basic/BasicRefactoringEngine.cs GetSummaryCommentAsync not-found throw - TODO above the throw (plan_shared_text_builders_typed_facts Step 34)
