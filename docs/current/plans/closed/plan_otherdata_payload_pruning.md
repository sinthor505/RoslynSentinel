# Plan: give every otherData source and payload side-channel member a verdict, then apply it

**Status:** IMPLEMENTED 2026-12-25. Commits: 10cea71b9 (1), 769c3d30e (2), 6150d4f32 (3), 3e5d6a411 (4), 66cb488e5 (5), 69c40db1d (corrections), 3bd4bf9cc (6), 3e33b65b1 (7), 687f3c970 (8, red alone, fixed by the next), 271576613 (9), c4731f707 (row S22), 95b94df94 (10), fb5995d8f (11), cb933fff6 (12), 44baccf90 (13). Deviation, row S22: a symbol search that found matches gets no include-tests hint, because nearly every symbol search would carry it; the zero-hit hint stays.

**Part of:** [design_result_taxonomy](../../design/design_result_taxonomy.md), stage 7.

## Problem

The envelope cleanup ([plan_result_envelope_status_message_warnings_findings](plan_result_envelope_status_message_warnings_findings.md))
moved `statusMessage`, `warningDetails` and `findings` text into payload `otherData` items for a later review, and left
payload note and warning members alone (its S4, S5, S6, S14). This is that review. TODO.md entry:
"`otherData` and payload pruning review (2026-12-08)".

Inputs: that plan's "Slot census"; the SIGNAL-GAP lines in
[finding_inbox_triage_2026-12-12](../../findings/finding_inbox_triage_2026-12-12.md) and
[finding_inbox_triage_2026-12-23](../../findings/finding_inbox_triage_2026-12-23.md); the typed-facts group (item 1) of
[finding_todo_markers_overnight_review_2026-12-23](../../findings/finding_todo_markers_overnight_review_2026-12-23.md).

## Original intent

- Goal: every `otherData` source, and every payload member that works as a side channel (notes, warnings and the
  like), gets one verdict (stays, goes, or its next-call advice moves to `hints`), and the verdicts are implemented.
- Hard requirement (owner 2026-12-19): a typed field is added only when a production consumer reads the fact;
  test-only message pins stay text and their `TODO SIGNAL-GAP` markers become plain comments.
- Non-goals: no new envelope key; no merge of payload note members into `otherData`; no typed homes for unique facts
  nothing reads; no convergence of the error and fact carriers beyond the advice moved here
  ([finding_per_area_data_carrier_variants](../../findings/finding_per_area_data_carrier_variants.md)); no paging
  redesign; no model eval.
- It worked when: every source and side-channel member has a recorded verdict, from a list a script produces; repeated
  text is gone from the wire; next-call advice is in `hints`; no `TODO SIGNAL-GAP` marker is left; `Build` is clean and
  no test fails.

## Decision

- 2026-12-23, Q3 (owner): this plan absorbs the whole typed-facts group (item 1) of the TODO-marker review finding,
  because the same rule settles it. The finding's other decisions stay with the session designing them. T35 (the
  `projectName`/`scopeName` refusal wording in `SolutionStructureEngine.cs`) was mis-grouped there and is not in this
  plan; that session took it back.
- 2026-12-24, Q1 (owner, as recommended): remove text that repeats a field or hint, delete payload members that add
  nothing, and move next-call advice into `hints`. Payload note members are not merged into `otherData`, because that
  only moves free text between two fields no code reads.
- 2026-12-24, Q4 (owner): a `Rendering` hint renderer counts as a production consumer, so advice may become a fact.
  Accepted loss: with marshaller mode `off` no hint is rendered.
- 2026-12-24, Q2 (owner): of the TODO entry's four additions only `FileResolved` on view results is kept. The numeric
  removed-percent, the primary-constructor field and the tool label on errors are dropped: nothing reads them.
- 2026-12-24, Q5 (owner): `BatchResultSummary.Directive` loses only its repeated counts and write-status note. Its
  next-call sentences stay as text with a `// TODO:`: Advanced tool, 3513-line file, and code reads the composed string.
- 2026-12-24, design and readiness review (decided, toward the target):
  - a result DTO that must carry a moved fact gets `[JsonIgnore] Facts`; no new hint record (`RetryInputsHint` covers
    paging and staging); `Get-NotFoundRecoveryReport.ps1` also reads `hints`;
  - `AppliedChangeSummary.Note`, on every mutating result, is in scope under Q1: its call advice moves to facts and
    `UndoChangeHint` moves to `Common`;
  - text stays where no verified one-call retry exists or the sentence is the only statement of a fact: G1, G9, S5,
    S13, the "narrow" advice of S23, the `TagTestCategories` dry-run `next` value (anonymous result; `// TODO:`),
    `AppliedChangeSummary`'s `NotEchoedHint` sentence (no fact replaces how to fetch the content), and any case a
    step's Defaults names;
  - `Error`, `ErrorDetail` and `Reason` members on success results (what the throw proposal left) are failure data,
    not advice, and stay.
- 2026-12-24, Readiness (plan-design): independent review clean at 552e5e259.

## Design

- Facts are the existing `IEngineHint` records; `RoslynSentinel.Rendering` turns them into `hints`. A repeated
  identical call is already deduplicated by `FactRenderDispatcher`.
- `Engines.*` and `Services.*` facts never name a tool. `RetryInputsHint(set, remove)` repeats the caller's own call.
- A hint is emitted only when the repeated call would work and differs from the call made.
- Simplest alternative: remove only markers, repeats and dead members and leave advice as text. Rejected: it does not
  meet the goal, and the full design adds only `Facts` members on top.
- Review against the design checklist (2026-12-24): no new record or envelope key; one shared `includeTests` retry
  helper; files over 1500 lines (`AsyncifyService`, `SymbolNavigationEngine`, `WorkspaceFileEditService`,
  `SolutionStructureEngine`, `RefactoringStructuralService`, `WorkspaceReadNavigationService`, `CodeTransformTools`)
  only lose or replace text.

## Verdicts

Abbreviations: CRS `CoreRefactoringService`, QCS `QualifyCrefsService`, TCTS `TestCategoryTaggingService`, RSS
`RefactoringSignatureService`, LRR `LargeResultReader`, WFES `WorkspaceFileEditService`, WFWS `WholeFileWriteService`,
SRS `SymbolRelationshipService`, SNS `SymbolNavigationService`, WRNS `WorkspaceReadNavigationService`, Retry =
`RetryInputsHint(set; remove)`. "+Facts" = append the fact to the result DTO's `Facts`, keeping any it has (declare
`[JsonIgnore] Facts { get; init; } = []` and `IHasFacts` where the DTO lacks it).

### otherData items that change

| Id | Site (method) | Action | Fact |
| --- | --- | --- | --- |
| G2 | CRS `MoveMemberTool`, untracked call sites | delete item | +Facts (`ExtraFacts`) `LedgerHint(LedgerHintKey.List)`, same condition as today |
| G3 | CRS `MoveMemberWithForwardingAsync`, callers not retargeted | delete item | `ExtraFacts` `ForwarderRetargetHint(source path, class)` |
| G4 | same, bare second change id | delete item and the unused `Sources.MoveMemberRetargetChangeId` | `ExtraFacts` `UndoChangeHint(secondChangeId)` |
| G5 | same, "move itself is change X" | delete item | none (the summary's own undo fact) |
| G6 | QCS `WithNextSteps`, "not applied" | delete item | +Facts Retry(dryRun="false") on `QualifyCrefsSummary`, same condition |
| G7 | QCS and TCTS `WithNextSteps`, "Change X can be reverted" | delete items | +Facts `UndoChangeHint` per project, on each summary |
| G8 | RSS `RenameSymbol`, "already named X" | delete item | none (`OldName == NewName`) |
| G10 | WFES `ApplyEditTailAsync`, "can be reverted" | delete item | +Facts `UndoChangeHint(changeId)` on `strippedResult`, same guard |
| G11 | `SearchService.AddProbeNotesAsync`, retry sentence | delete `notes` items | none new (fact already on the list result) |
| G12 | SRS `FindReferences` `ResolvedTargetNote`, three branches | delete when `ResolvedTargetDocCommentId` is non-null, else keep | none |
| M1 | QCS and TCTS "a dry run reports without writing" | delete item | +Facts Retry(dryRun="true"); TCTS also removes `reportProject` |
| M2 | LRR `PageEnvelope` local `Build`, page-shrunk warning | delete the call sentence | +Facts Retry(offset=next) on `EnvelopePageResult`, when the warning fires |
| S1 | LRR `PageSequence` local `Wrap`; `SequenceMessages.ForPage` | add `bool includeCall = true` to `ForPage` that omits only the " Call ... for the next page." suffix; LRR passes false. Counts, line range, split-line caveat and `INCOMPLETE:` prefix stay | +Facts Retry(offset=next) when `NextOffset` is non-null |
| S2 | LRR `PageEnvelope`, skipped element or line | cut the call; keep "skipped" | +Facts Retry(path=element; remove offset), and Retry(offset=next) |
| S3 | `ToolsetControlTools.SwitchTools` | cut the on/off/added/removed lists that `ToolSurfaceChange` fields already hold; keep the reconnect sentence | none |
| S4 | `CandidateCallRenderer.RenderSelectionNote`, attached in `RenderingResultMarshaller.WithRenderedCandidates` | "also matched" calls become hints via `WithAddedHints`; keep "this result is for X" | hints added at that site |
| S6, S7 | `WriteChokepoint.BuildUnobservedTargetFinding`, `RefuseIfFoldPendingAsync` | cut the restated-reason sentence | item fact stays |
| S8 | `HealthOrchestrationEngine.GenerateComprehensiveHealthReportAsync` | emit the item only on timeout | none |
| S9, S27 | `WorkspaceBuildTestService.WithUnrestoredProjectFindings`, `SolutionRestoreAdvisor.BuildStillUnrestoredFindings` | cut the forced-reload sentence | item fact stays |
| S10 | WFWS `ResolveSourceFolderFacts` | cut the UndoChange sentence | none (the summary's undo fact) |
| S11 | `GitService.GitTool`, `GitRemoteService.GitRemoteTool`, `GitTruncationWarnings` | cut counts and the raise advice; keep the hunk-fingerprint caveat | +Facts Retry(maxEntries or count = total) on `GitResult`, only when total is within the cap (`maxEntries` 5000, `count` 100); else the text stays |
| S12 | `GitStatusRenameHints.IdenticalContentFindings` | cut "stage both" | item `Fact` = Retry(operation="stage", paths as a comma list; remove `maxEntries`); only when `repoPath` is null (pass it in from `GitTool`), else text stays |
| S14 | SRS `QuerySymbolRelationships`, hidden test hits | cut "rerun with includeTests" | +Facts shared include-tests retry, only when hidden hits exist |
| S15 | same, zero hit with `hasAttribute` | cut "drop hasAttribute" | +Facts Retry(remove hasAttribute) |
| S16, S17 | same, scope note and broadened kinds | cut includeTests advice and counts that repeat `BroadenedKinds` | +Facts include-tests retry, only when `!includeTests` |
| S18 | SRS `DroppedTestHitsNote` | cut includeTests advice | +Facts include-tests retry on all three search results, only when hits were dropped, outside the `isDocCommentId` conditional |
| S19 | `MemberSourcePaging.ToViewResult`; the success note in `SymbolNavigationEngine` (not the ambiguity error) | cut "preferredTarget: class returns the type"; add `[JsonIgnore] bool IsConstructorForTypeName` to `MemberSourceInfo` | item `Fact` = Retry(preferredTarget="class") when that flag is set |
| S20 | `MemberSourcePaging.LongLineItem` | cut the read-range sentence | `ReadTargetHint` stays |
| S21 | SNS `LocateSymbol`, zero hit | cut "exactMatch=false would match" advice and "pass includeTests"; keep the match counts | keep the exactMatch fact; add the include-tests retry when test hits exist |
| S22 | SNS `LocateSymbol`, excluded count | cut "pass includeTests" | +Facts include-tests retry when excluded > 0 |
| S23 | WRNS `ListAll`, truncation | cut counts that `Summary` holds; keep the narrow advice | none |
| S24 | WRNS `ListAll`, container miss | cut mode advice when `nameFilter` is non-empty | +Facts `NameSearchHint(SearchMode.symbol, nameFilter)` |
| S25 | WRNS `ListAll`, name miss | cut mode advice when `nameFilter` is non-empty | +Facts `NameSearchHint`; Retry(exactMatch="false") only when a substring match exists: add a counter in the declaration loop, before the `continue` that skips non-matching names, with the same container and hidden-test filters |
| S26 | WRNS `SearchSolutionText`, over cap | cut narrow/raise advice | +Facts Retry(maxResults=total matches) on `TextSearchResult` |

The include-tests retry is `WorkspaceReadNavigationService.HiddenTestRetry()`, made a public static in
`Services.Core` and used at every includeTests retry.

### Payload members that change

| Member | Action |
| --- | --- |
| `AppliedChangeSummary.Note` | cut "Re-call with dryRun=false", the returnDiff re-call, "re-call with autoStage: true" and the UndoChange call; keep every statement of what happened; `NotEchoedHint` stays as text. `Facts` = `ExtraFacts` (`[JsonIgnore]`, listed first), then the derived facts below |

Derived facts of `AppliedChangeSummary` (same conditions as the `Note` branches):

| Fact | Condition |
| --- | --- |
| Retry(dryRun="false") | `DryRun` |
| Retry(returnDiff="true") | `DryRun && ReturnDiffDeclared && ChangedContent == null` and `Diff` is empty |
| Retry(autoStage="true") | `NotWritten` |
| `UndoChangeHint(ChangeId)` | `!DryRun` and `ChangeId` is non-empty |

| Member (continued) | Action |
| --- | --- |
| `RenameSymbolView.residualMentionsNote`, `RenamedParameterMentions.Note` | delete (`ResidualMentionSummarizer.Note` too once unused) |
| `NamespaceChangeView.residualMentionsNote` | keep only its "only code references were rewritten" sentence with the old/new example |
| `QualifyCrefsSummary.Note`, `TestCategoryAppliedSummary.Note`, `NamedArgumentsResult.Message`, the two anonymous `message` values in `SemanticFindReplaceService` | delete |
| `PathDrivenTestCase.Notes` | `[JsonIgnore]` (the renderer reads it) |
| `ToolHint.Rationale`, `StackOverflowReport.Summary`, `NamespacePathMismatchReport.Summary`, `PathDrivenTestReport.Note` | delete |
| `ForeachLinqAnalysis.Recommendation` | delete; a caveat it has that `BlockingReason` lacks is appended to `BlockingReason` |
| `OutParamConversionResult.Message` | becomes `string?`: null on success, the failure reason stays |
| `WorkspaceHealthReport.Summary` | becomes `string?`: null on the loaded, operational path; the not-loaded and not-operational paths keep their text |
| `BatchResultSummary.Directive` | delete the write-status sentence and count sentences that repeat typed fields (Q5); `// TODO:` for the next-call sentences |
| `LoadSolutionResult.Message` | cut a forceReload sentence only where a `WorkspaceReloadHint` is on the same result |
| `BuildResult.Detail` | cut "(use level=fullBuild for that)" in `BuildEngine`; no hint (the `level` description says it) |
| `McpServerStatusConfiguration.UndeclaredEnvHint` | delete member and `StartupSettings.UndeclaredEnvHint`; `McpServerStatusResult` +Facts Retry(view="settings") under the same condition |
| `MemberSourceInfo.Note` | see S19 |

### Stays

`otherData`, every site not in the table above, including: `ValidationEngine`, `NotFoundEvidence`,
`EditAttributionFindings`, `EditEffectEvidence`, `EdgeGateLease`, `TestRunEngine`, `EolPrePass`,
`ConstructionSiteFinder`, `NearMissDetector`, `WriteTargetResolver`, `DiscoveryEngine`,
`AdvancedRefactoringService`, `ScanService`, `SubAgentService`, `CodeTransformTools`,
`TypeDeclarationEditGuard`, `GitTool` commit hash, `MoveRecordFindings`, the other items of CRS, WFWS, WFES, LRR,
`RefactoringStructuralService` and WRNS; G1, G9, S5, S13.

Payload members: `RenameSymbolView.DocCommentIdNote`, `FileRenameNote`; `ExternalFileDriftResult.Caveat`;
`UndoChangeResult.Message`; `TestCategoryAppliedSummary.Warnings`, `SkippedEdit.Reason`, outcome `Error` and
`ErrorDetail`; `AsyncBatchEngine` `Reason`, `StopReason`, `Error`; `BatchResultSummary.Suggestions`,
`FailureDetail.Reason`; `BreakerStatusReport.Directive` (its halt and caution text is the only recovery sentence);
`McpServerStatusBreakerState.Message`; both `BlockingReason`; `StackOverflowFinding.Recommendation`;
`NamespacePathMismatch.Reason`; `OutParamRefactoringEngine.CallSiteWarnings`; `TestRunEngine` `Detail`, `RerunNote`,
project errors; `HowToCall.Note`; `EditImpactResult.NextStep`; `DocCloseResult.Warnings`;
`UnresolvedConstructorCallSite.Note` and `UnfixableReason`; `ExtractionWarning` detail; semantic-replace
`UnsupportedReason`; doc-result `Error`; `SummaryCommentViewResult.Message` (removing it can leave an empty object);
`LaunchBuildResult.Hint` (recovery advice, not a call); the `TagTestCategories` dry-run `next`.

Other plans own `DocumentEditResult` members, the write result and `ApplyChangesResult.Summary`.

**Reviewed after the close** (2026-12-25, by reading, about a dozen from the declaration alone): the 322 rows of
`scripts/Get-SideChannelInventory.ps1` listed below, which no verdict above names. 199 are result data and 83 never
reach a tool response: no action. 40 are side channels (they repeat a field or give next-call advice):

- Fixed (trailer `side_channel_batch_2026_12_25`): the `Note` of `GitHunksResult`, `GitTagResult` and
  `GitWorktreeResult`, `GitRevertResult.Message`, `ModifierMessage`, `BaseTypeMessage`, `AmbiguityAdvice`,
  `MethodLookupHint`, `ClassLookupHint`, `DeclarationNotFoundText.Message` (the batch form keeps its retry sentence),
  `FileNotFoundText.Message`, `DescribeTypeMatchHint`, `BuildShadowedLocalFunctionHint` and `ReplaceWarnings` (replace
  keeps a fact sentence), `RejectedOriginNote`, `DriftMessages.BuildHint`, `DocTrailerIdResult.Message`,
  `GetUnknownParameterHint` (`toolListing` keeps its call), `ControlTestInstancesValueAsync:note`.
- Left: `BuildRemovalHint`, `BuildSummaryTargetHint` and `TypeNameLookup.AmbiguousMessage` (candidate calls do not carry
  `preferredTarget` or `projectName`; INBOX), `ResidualMentionSummarizer.NamespaceNote` (roadmap Phase 6e).
- Kept on purpose: the `GetLargeResult` sentences (`ToolResultMarshaller`, `OffloadPointerResult`, `LargeResultInfo`),
  `ToolLoopLatch` next step, `ToolCallHint.Next`, `MoveFact.Detail`, `MoveSetPlanner.KeptNamespaceDetail`.
- Left until one bites (advanced tools): `BuildUpliftDirective`, `TopCandidateSummaryEntry.Summary`,
  `BatchResultSummary.FailuresByReason`, `AsyncBatchEngine.DiagSummary`, `MigrationCandidateFinding.Summary`,
  `AddUsingsPreview.Warning`, `OperationSummary.Directive`.

`otherData` rows are not listed: the first sentence of this section covers them. Project names omit
`RoslynSentinel.`; the script over-reports (helpers and constants too).

- `AgentLoop/AgentTranscript.cs`: AgentTranscript.IncompleteReason, AgentTranscript.FinalMessage
- `AgentLoop/LmStudioAgentClient.cs`: LmStudioAgentClient.IncompleteDetailsObject.Reason,
  ResponseIncompleteException.Reason
- `AgentLoop/LoopAssist.cs`: LoopAssistTracker.CollapseNote, LoopAssistTracker.ExtractNextStep,
  LoopAssistTracker.StripPlaceholderReason
- `AgentLoop/SubAgentEvalResult.cs`: SubAgentEvalResult.StopReason, SubAgentEvalResult.Notes,
  SubAgentEvalResult.Message
- `Common/BuildModel/DiagnosticReport.cs`: DiagnosticReport.Message, DiagnosticInfo.Message
- `Common/CallContext/OperationContext.cs`: OperationContext.Reason
- `Common/CallGuards/BatchResultSummary.cs`: BatchResultSummary.FailuresByReason, BatchResultSummary.Message
- `Common/CallGuards/FailureSummary.cs`: FailureSummary.ByReason
- `Common/CallGuards/HaltInfo.cs`: HaltInfo.Reason, HaltInfo.OrientationReason, HaltInfo.MutationReason
- `Common/CallGuards/ICircuitBreaker.cs`: ICircuitBreaker.StateMessage, IManualCircuitBreaker.GetBreakerDirective
- `Common/CallGuards/LoopLatchRefusal.cs`: LoopLatchRefusal.RefusalMessage
- `Common/CallGuards/PayloadFailureText.cs`: PayloadFailureText.ReadHint
- `Common/Data/EngineProgress.cs`: EngineProgress.Message
- `Common/EditApplication/WriteFailureExceptions.cs`: WriteFailure.Summary, PartialWriteException.Detail,
  PartialWriteException.ErrorDataDetail
- `Common/EditApplication/WriteRefusal.cs`: WriteFailureFile.Detail
- `Common/EditApplication/WriteRefusalText.cs`: WriteRefusalText.FoldPendingReason
- `Common/EngineHints/BlockReason.cs`: BlockReason.Detail
- `Common/Envelope/WireKeys.cs`: WireKeys.Message
- `Common/Envelope/WireShapeKeys.cs`: WireShapeKeys.Detail, WireShapeKeys.StructuredDetail
- `Common/ErrorVocabulary/GitFailedException.cs`: GitFailedException._errorDataDetail,
  GitFailedException.ErrorDataDetail
- `Common/ErrorVocabulary/SentinelException.cs`: SentinelException.ErrorDataDetail, EditRefusedException.Detail,
  EditRefusedException.ErrorDataDetail
- `Common/IOperationError.cs`: IOperationError.Message
- `Common/IResultStatus.cs`: ResultStatusExtensions.FailureCountMessage
- `Common/ItemFailure.cs`: ItemFailure.Detail
- `Common/Llm/SubAgentResult.cs`: SubAgentResult.StopReason, SubAgentResult.Message
- `Common/Lookup/DocumentLookup.cs`: DocumentLookupResult.Message
- `Common/Lookup/SymbolResolution.cs`: SymbolResolution.Note
- `Common/NotFound/FileNotFoundHint.cs`: FileNotFoundText.Message
- `Common/NotFound/MissingTargetKinds.cs`: MissingTargetKinds.UsingDirective
- `Common/NotFound/NotFoundEvidence.cs`: NotFoundEvidence.BlobNote, NotFoundEvidence.OwnRemovalNote,
  NotFoundEvidence.AfterNote, NotFoundEvidence.GitNote
- `Common/NotFound/NotFoundText.cs`: NotFoundText.Message
- `Common/OperationLedger/EditAttributionLedger.cs`: EditAttribution.Reason, EditAttributionLedger.SanitizeReason
- `Common/OperationLedger/LedgerEntryBase.cs`: CallSiteLedgerEntry.BlockReason
- `Common/OperationLedger/OperationItemRecord.cs`: OperationItemRecord.Reason, OperationItemRecord.AppliedByReason
- `Common/OtherDataItem.cs`: OtherDataItem.Message
- `Common/ResultContract/ResultContract.cs`: ResultError.Message, ResultError.Detail
- `Common/ToolCallHint.cs`: ToolCallHint.Next
- `Common/ToolErrorDetail.cs`: ToolErrorDetail.ToErrorMessage, ToolErrorDetail.ToCodeAndMessage
- `Common/WorkspaceManagement/WorkspaceReloadFailure.cs`: WorkspaceStaleText.Reason
- `DummyConsole/DummyApp/RealWorldTest.cs`: FeatureGateErrorResponse.ErrorMessage
- `Engines.Advanced/AntiPatternEngine.cs`: ObsoleteCallerFinding.ObsoleteMessage
- `Engines.Advanced/AsyncBatchEngine.cs`: UpliftBatchResult.Message, UpliftBatchMultiMethodResult.Message,
  UpliftBatchMultiResult.Message, PropagateCtResult.Message, PropagateCtFileResult.Message,
  PropagateCtBatchResult.Message, AsyncBatchEngine.DiagSummary
- `Engines.Advanced/AsyncOptimizationEngine.cs`: AsyncOptimizationEngine.CandidateScoredItem.Reason
- `Engines.Advanced/CodeAugmentEngine.cs`: AddUsingsPreview.Warning
- `Engines.Advanced/CodeGenerationEngine.cs`: FluentBuilderResult.Message
- `Engines.Advanced/CommentingEngine.cs`: CommentingEngine.MemberCommentOutcome.FailureReason,
  CommentingEngine.MemberCommentOutcome.Message
- `Engines.Advanced/Data/AsyncSafetyReport.cs`: AsyncSafetyReport.Reason
- `Engines.Advanced/Data/GenerateToStringResult.cs`: GenerateToStringResult.Warning
- `Engines.Advanced/Migration/BridgeBatchResult.cs`: BridgeBatchResult.StopReason
- `Engines.Advanced/Migration/BridgeSkippedInfo.cs`: BridgeSkippedInfo.Reason
- `Engines.Advanced/Migration/MigrationCandidateFinding.cs`: MigrationCandidateFinding.Reason,
  MigrationCandidateFinding.Summary
- `Engines.Advanced/Migration/MigrationLedger.cs`: LedgerOperation.Reason
- `Engines.Advanced/ParameterObjectEngine.cs`: ParameterObjectEngine.ParameterObjectImplementers.Warning,
  ParameterObjectEngine.ParameterObjectAppliedEdits.Warning
- `Engines.Advanced/TestingEngine.cs`: TestScaffoldResult.Message
- `Engines.Analysis/ControlFlowEngine.cs`: ControlFlowAnalysisResult.Message, DataFlowAnalysisResult.Message,
  DataFlowSummary.DataFlowWarnings
- `Engines.Analysis/SearchResult.cs`: SearchResult.Detail
- `Engines.Basic/CopyAndObsolete/CopyAndObsoleteCallerRewrite.cs`: CopyAndObsoleteCallerRewrite.RemoveDirective
- `Engines.Basic/CopyAndObsolete/CopyAndObsoleteMigration.cs`: CopyAndObsoleteMigration.ShortMessage,
  CopyAndObsoleteMigration.BaseSetRefusalMessage
- `Engines.Basic/CopyAndObsolete/ForwarderCleanup.cs`: ForwarderCleanup.BuildUseMessage
- `Engines.Basic/CopyAndObsoleteCallerRewriteResult.cs`: CallerRewriteResult.Notes
- `Engines.Basic/CopyAndObsoleteMigrationResult.cs`: RemainingObsoleteCaller.ErrorMessage
- `Engines.Basic/Docs/DocTrailerEngine.cs`: DocTrailerIdResult.Message, DocTrailerEngine.InvalidIdMessage
- `Engines.Basic/EditValidation/CallBindingCheck.cs`: CallBindingDiscrepancy.Detail,
  CallBindingCheckResult.FailureReason
- `Engines.Basic/Extraction/MemberExtractionEngine.cs`: MemberExtractionEngine.DuplicatedCompanionMessage
- `Engines.Basic/MemberEdit/MemberEditEngine.cs`: MemberEditEngine.ReplaceWarnings, MemberEditEngine.BuildRemovalHint
- `Engines.Basic/MemberExtractionTypes.cs`: ExtractionRefusalDetail.Detail, ExtractionRefusedException._detail
- `Engines.Basic/MemberMove/MovePositionMap.cs`: PositionMapLineMismatch.Detail
- `Engines.Basic/MoveBindCheck.cs`: MoveBindCheckResult.Note
- `Engines.Basic/MoveMemberResult.cs`: MoveMemberResult.Notes
- `Engines.Basic/MoveSetPlanResult.cs`: MoveOffender.Detail, MoveFact.Detail, NeededProjectEdge.Reason
- `Engines.Basic/MoveSetPlanner.cs`: MoveSetPlanner.KeptNamespaceDetail
- `Engines.Basic/PreviewCallSite.cs`: PreviewCallSite.BlockReason
- `Engines.Basic/SemanticReplace/ConstructionReplacer.cs`: ConstructionReplacer.SymbolHint,
  ConstructionReplacer.FactoryHint, ConstructionReplacer.SiteDecision.SkipReason,
  ConstructionReplacer.BuildNotAssignableMessage, ConstructionReplacer.BuildNotAssignableGenericMessage,
  ConstructionReplacer.UnknownProjectFilterMessage
- `Engines.Basic/SemanticReplace/InvocationReplacer.cs`: InvocationReplacer.MethodHint,
  InvocationReplacer.RecursionPathReason, InvocationReplacer.SiteClassification.SkipReason,
  InvocationReplacer.GetSkipReason, InvocationReplacer.GetGuardSkipReason, InvocationReplacer.WouldNotBindReason,
  InvocationReplacer.GetExtensionSkipReason
- `Engines.Basic/SemanticReplace/NullForgivingRemover.cs`: NullForgivingRemover.SymbolHint
- `Engines.Basic/SemanticReplace/SemanticReplaceEngine.cs`: SemanticReplaceEngine.AliasRetargetHint,
  SemanticReplaceEngine.UnattributedNamedArgumentReason
- `Engines.Basic/SignatureEdit/ChangeSignatureEngine.cs`: ChangeSignatureEngine.ArgumentPlan.SkipReason,
  ChangeSignatureEngine.CrefOutcome.SkipReason, ChangeSignatureEngine.CallResolution.SkipReason,
  ChangeSignatureEngine.CallArgumentMap.SkipReason
- `Engines.Basic/TestCategoryApplyEngine.cs`: TestCategoryProjectApplyResult.Message, TestCategoryApplyResult.Message
- `Engines.Basic/TestCategoryTaggingModels.cs`: TestCategoryPlan.Warnings
- `Engines.Basic/TestCategoryTextEditor.cs`: TestCategoryEditSkip.Reason
- `Engines.Basic/TypeFiles/BasicRefactoringEngine.cs`: RenameSymbolResult.Message
- `Engines.BuildTest/RerunPass.cs`: RerunPass.FirstRunMessage
- `Engines.BuildTest/TestRerun.cs`: TestRerun.TearDownRerunDetail
- `Engines.BuildTest/TestRunEngine.cs`: TestCaseResult.ErrorMessage, TestRunEngine.InvalidFilterDetail,
  TestRunEngine.NoTrxDetail, TestRunEngine.SilentExitDetail
- `Engines.Core.Workspace/CrossProcessWriteLock.cs`: WriteLockHolder.Reason, WriteLockAcquireResult.BusyMessage
- `Engines.Core.Workspace/MutationCircuitBreaker.cs`: MutationCircuitBreaker.StateMessage,
  MutationCircuitBreaker.GetBreakerDirective
- `Engines.Core.Workspace/OrientationCircuitBreaker.cs`: OrientationCircuitBreaker.StateMessage
- `Engines.Core.Workspace/UnrecoverableCircuitBreaker.cs`: UnrecoverableCircuitBreaker._unrecoverableHaltMessage,
  UnrecoverableCircuitBreaker.StateMessage
- `Engines.Core/EditApplication/ApplyOutcome.cs`: ApplyOutcome.NotReversibleReason
- `Engines.Core/EditApplication/BatchEditFailure.cs`: BatchEditFailure.Message
- `Engines.Core/EditApplication/CollateralChangeGuard.cs`: CollateralChangeGuard.BuildMessage
- `Engines.Core/EditApplication/ContextHelper.cs`: ContextHelper.GenerateMethodSummary
- `Engines.Core/EditApplication/ProjectEditResult.cs`: ProjectEditResult.Message, ProjectEditResult.ToJsonSummary
- `Engines.Core/Navigation/SkippedCallSite.cs`: SkippedCallSite.Reason
- `Engines.Core/Navigation/UsageTargetResolver.cs`: UsageTargetResolver.DescribeTypeMatchHint
- `Engines.Core/Navigation/VariableLifetimeReport.cs`: VariableLifetimeReport.Message
- `Engines.Core/NotFound/DeclarationNotFound.cs`: DeclarationNotFoundText.Message
- `Engines.Core/NotFound/MemberRefactoringNotFound.cs`: MemberRefactoringNotFound.ModifierMessage,
  MemberRefactoringNotFound.BaseTypeMessage
- `Engines.Core/NotFound/SyntaxTargetMessages.cs`: SyntaxTargetMessages.BuildInlineHint
- `Engines.Core/OperationLedger/OperationSummary.cs`: OperationSummary.Directive, OperationSummary.Message
- `Engines.Core/Resolution/MemberSelection.cs`: MemberSelection.BuildNotFoundGuidance
- `Engines.Core/Resolution/SyntaxTargetResolver.cs`: SyntaxTargetResolver.BuildShadowedLocalFunctionHint,
  SyntaxTargetResolver.AmbiguityMessage, SyntaxTargetResolver.ResolveBySnippetWithWarning
- `Engines.Core/Resolution/TypeNameLookup.cs`: TypeNameLookup.NotFoundMessage, TypeNameLookup.AmbiguousMessage
- `Engines.Core/SnippetMatching/SnippetErrorFormatter.cs`: SnippetErrorFormatter.Candidate.Notes,
  SnippetErrorFormatter.AmbiguityAdvice
- `Engines.Core/Snippets/DiffHunkFailure.cs`: DiffHunkFailure.Reason
- `Engines.Core/Support/AttributeTextEditBuilder.cs`: AttributeTextEditBuilder.CommentsNotAllowedMessage
- `Engines.Core/Support/BestInsertionResult.cs`: BestInsertionResult.Reason
- `Engines.Core/Support/CompilerErrorLookupHelper.cs`: CompilerErrorLookupHelper.HideNameInHint
- `Engines.Core/Support/DiscoveryEngine.cs`: ApiSurfaceEntry.XmlDocSummary, DiscoveryEngine.ExtractXmlDocSummary
- `Engines.Core/Support/MsAugmentResult.cs`: MsAugmentResult.Message
- `Engines.Core/Support/RefactoringToolHelpers.cs`: RefactoringToolHelpers.SummarizeEngineMessage,
  RefactoringToolHelpers.EngineReason, RefactoringToolHelpers.AlreadyInStateMessage, NoOpHandling.Message
- `Engines.Core/Support/StaticConversionEdits.cs`: StaticConversionResult.Notes,
  StaticConversionEdits.GetIneligibilityReason, StaticConversionReferenceCollector.Notes
- `Engines.Core/Support/SummaryCommentEditor.cs`: SummaryCommentEditor.BuildSummaryTargetHint
- `Git/CasCommitResult.cs`: CasCommitResult.Detail
- `Git/CliGitReader.cs`: CliGitReader.GetCommitMessage
- `Git/CommitMessageResult.cs`: CommitMessageResult.Message, CommitMessageResult.Detail
- `Git/FallbackGitReader.cs`: FallbackGitReader._firstFallbackReason, FallbackGitReader._lastDeclineReason,
  FallbackGitReader.FirstFallbackReason, FallbackGitReader.LastDeclineReason, FallbackGitReader.GetCommitMessage
- `Git/GitBackendWarmup.cs`: GitBackendSnapshot.FirstFallbackReason, GitBackendSnapshot.LastDeclineReason,
  GitBackendSnapshot.LastInProcessCommitDeclineReason
- `Git/GitCheckoutResult.cs`: GitCheckoutResult.Note
- `Git/GitCommitEntry.cs`: GitCommitEntry.Message
- `Git/GitCommitResult.cs`: GitCommitResult.Message
- `Git/GitConfigResult.cs`: GitConfigResult.Note
- `Git/GitDiffResult.cs`: GitDiffResult.Warning
- `Git/GitEngine.cs`: GitEngine.FileDiffLoad.ErrorDetail, GitEngine.GitHunkRefusal.Detail, GitEngine.PartialHunkNotes
- `Git/GitHookResults.cs`: HookPathResult.Detail, HookLaunchResult.Detail, BlockingHookResult.Detail,
  ShLocateResult.Detail
- `Git/GitHunksResult.cs`: GitHunksResult.Note
- `Git/GitProcess.cs`: GitProcess.TimedOutDetail, GitProcess.NotDrainedDetail
- `Git/GitReader.cs`: CommitMessage.Message, LogCommit.Message, CommitHeader.Message, IGitReader.GetCommitMessage
- `Git/GitRemoteResult.cs`: GitRemoteResult.Detail
- `Git/GitResult.cs`: GitResult.ErrorDetail
- `Git/GitRevertResult.cs`: GitRevertResult.Message
- `Git/GitRunResult.cs`: GitRunResult.FailureDetail
- `Git/GitShowResult.cs`: GitShowResult.Message, GitShowResult.Warning
- `Git/GitStageHunksResult.cs`: GitStageHunksResult.Warning, GitStageHunksResult.Note
- `Git/GitStashEntry.cs`: GitStashEntry.Message
- `Git/GitStashResult.cs`: GitStashResult.Message, GitStashResult.Note
- `Git/GitTagResult.cs`: GitTagResult.Note
- `Git/GitWorktreeResult.cs`: GitWorktreeResult.Note
- `Git/InProcessCommitRoute.cs`: InProcessCommitRoute._lastDeclineReason, InProcessCommitRoute.LastDeclineReason,
  InProcessCommitRoute.AppendOutcome:reason
- `Git/Libgit2GitReader.cs`: Libgit2GitReader.GetCommitMessage
- `Rendering/BatchEditHintRenderer.cs`: BatchEditHintRenderer.Caveat
- `Rendering/EditNextStepRenderer.cs`: EditNextStepRenderer.ChangeSignatureCaveat,
  EditNextStepRenderer.MethodSignatureCaveat, EditNextStepRenderer.BatchCaveat,
  EditNextStepRenderer.TakenMemberPendingReason
- `Rendering/FactRenderDispatcher.cs`: FactRenderDispatcher.GapProbe.Reason
- `Rendering/GitHintRenderer.cs`: GitHintRenderer.StashReloadPendingReason
- `Rendering/HintGaps.cs`: HintGap.Reason
- `Rendering/OversizedEditHintRenderer.cs`: OversizedEditHintRenderer.UsingLinesCaveat,
  OversizedEditHintRenderer.OtherwiseSplitCaveat, OversizedEditHintRenderer.SplitCaveat,
  OversizedEditHintRenderer.NoWholeFileWriteCaveat
- `Rendering/RetryInputsHintRenderer.cs`: RetryInputsHintRenderer.NoCallPendingReason
- `Rendering/TargetNotFoundHintRenderer.cs`: TargetNotFoundHintRenderer.SymbolNoNamePendingReason,
  TargetNotFoundHintRenderer.GitTargetPendingReason, TargetNotFoundHintRenderer.OtherPendingReason
- `Server.Advanced/Delivery/ToolResultMarshaller.cs`: ToolResultMarshaller.PageSequenceAsync:message,
  ToolResultMarshaller.FitAndStoreAsync:message, ToolResultMarshaller.DetachAsync:message
- `Server.Advanced/Lifecycle/LaunchBuildMarker.cs`: LaunchBuildMarker.TakeEnvelopeWarning
- `Server.Advanced/Paging/OffloadPointerResult.cs`: OffloadPointerResult.Message
- `Server.Advanced/Paging/SequencePager.cs`: SequencePage.ViolationDetail
- `Server.Advanced/Response/GuardStages.cs`: GuardStages.OrientationBlockReason
- `Server.Advanced/Response/ResponseTransport.cs`: ResponseTransport.StaleReason, ResponseTransport.TakeLaunchWarning
- `Server.Advanced/ServerControl/LargeResultReader.cs`: LargeResultReader.StoredResultFromOlderServerMessage
- `Server.Advanced/ServerControl/ServerControlTools.cs`: ServerControlTools.ControlTestInstancesValueAsync:note
- `Server.Advanced/ToolArgumentRewrites.cs`: ToolArgumentRewrites.IgnoreRule.Reason
- `Server.Advanced/ToolArgumentValidator.cs`: ToolArgumentValidator.GetUnknownParameterHint
- `Server.Advanced/ToolLoopLatch.cs`: ToolLoopLatch.NextStepDirective, ToolLoopLatch.LatchedTool.NextStep
- `Server.Advanced/ToolTelemetryRecorder.cs`: ToolTelemetryRecorder.BeginGuidance
- `Services.Advanced/Asyncify/AsyncifyLoopResult.cs`: AsyncifyLoopResult.Message
- `Services.Advanced/Asyncify/AsyncifyService.cs`: AsyncifyService.AsyncifyLoopTool:directive,
  AsyncifyService.BuildUpliftDirective, AsyncifyService.AsyncifyRunState.StopReason,
  AsyncifyService.AsyncifyRunState.BridgeStopReason, AsyncifyService.CleanupFailureNote
- `Services.Advanced/Asyncify/BridgeAsyncMethodsResult.cs`: BridgeAsyncMethodsResult.Message
- `Services.Advanced/Asyncify/FlagCandidateTarget.cs`: FlagCandidateTarget.Reason
- `Services.Advanced/Asyncify/FlagMigrationCandidateResult.cs`: FlagMigrationCandidateResult.Summary
- `Services.Advanced/Asyncify/MigrationEnvelope.cs`: TopCandidateSummaryEntry.Summary
- `Services.Advanced/Asyncify/UpliftCallersResult.cs`: UpliftCallersResult.Message
- `Services.Advanced/Refactoring/CommentingResult.cs`: CommentingResult.SkippedByReason
- `Services.Advanced/Scan/ScanDescriptor.cs`: ScanDescriptor.ScopeHint
- `Services.Advanced/Scan/ScanService.cs`: ScanService.DisabledRulesNote
- `Services.Advanced/SubAgent/SubAgentRunNaming.cs`: SubAgentLaunchException.Detail
- `Services.Basic/Docs/DocListResult.cs`: DocListResult.Message
- `Services.Basic/Docs/DocReadResult.cs`: DocReadResult.Message, DocReadResult.Warning
- `Services.Basic/Docs/DocWriteResult.cs`: DocWriteResult.Message
- `Services.Basic/Docs/DocumentationService.cs`: DocumentationService.BuildFallbackWarning
- `Services.Basic/FileEdits/TypeDeclarationEditGuard.cs`: TypeDeclarationEditGuard.ComposeNoTypeLeftMessage
- `Services.Basic/FileEdits/WorkspaceFileEditService.cs`: WorkspaceFileEditService.RepeatedRejectionNote,
  WorkspaceFileEditService.RepeatedRejectionFollowNextStep, WorkspaceFileEditService.RejectedOriginNote,
  WorkspaceFileEditService.ResolveEditMatch.TokenNote, WorkspaceFileEditService.RenameLiftOutcome.Note
- `Services.Basic/Navigation/SymbolRelationshipService.cs`: SymbolRelationshipService.HiddenFamilyNote
- `Services.Basic/Refactoring/QualifyCrefsReport.cs`: QualifyCrefsProjectOutcome.Message, QualifyCrefsSummary.Message
- `Services.Basic/Refactoring/RefactoringStructuralService.cs`: RefactoringStructuralService.RequiredParamsHint
- `Services.Basic/Refactoring/ResidualMentionSummarizer.cs`: ResidualMentionSummarizer.NamespaceNote
- `Services.Basic/Refactoring/TestCategoryApplyReport.cs`: TestCategoryProjectOutcome.Message,
  TestCategoryAppliedSummary.Message
- `Services.Basic/Refactoring/TestCategoryTaggingService.cs`: TestCategoryTaggingService.BuildSummary:warnings,
  TestCategoryTaggingService.BuildDetail:warnings, TestCategoryTaggingService.ShapeEdit:staleReason
- `Services.Basic/Refactoring/UnresolvedCallSiteGroup.cs`: UnresolvedReasonCount.Reason
- `Services.Basic/WorkspaceManagement/DriftMessages.cs`: DriftMessages.BuildHint
- `Services.Core/Navigation/SearchRetryProbe.cs`: SearchRetryProbe.ProbeReason
- `Services.Core/Navigation/WorkspaceReadNavigationService.cs`:
  WorkspaceReadNavigationService.BuildHiddenTestMatchHint
- `Services.Core/ToolErrorMapper.cs`: ToolErrorMapper.ToErrorMessage
- `Services.Core/WorkspaceManagement/SolutionRestoreAdvisor.cs`: RestoreRunOutcome.Note,
  RestoreBeforeLoadOutcome.Note, SolutionRestoreAdvisor.BuildUnrestoredHint
- `Services.Core/WorkspaceManagement/WorkspaceManagementService.cs`: WorkspaceManagementService.BuildPostLoadHint
- `Tools.Core/Envelope/LargeResultInfo.cs`: LargeResultInfo.Message
- `Tools.Core/Envelope/SentinelCallToolResult.cs`: SentinelCallToolResult.Message
- `Tools.Core/ToolParams.cs`: ToolParams.Reason
- `Tools.Experimental/CodeTransformTools.cs`: CodeTransformTools.MethodLookupHint, CodeTransformTools.ClassLookupHint
- `Utilities.PlanStepRunner/Program.cs`: StepOutcome.StopReason

## Tests

Baseline: 0 failures. Nothing is judged against a number; no eval. No tool description or parameter changes, so the
schema budget delta is 0. Assert facts and fields, not text. Fixtures: each class's existing one. Pass criterion: the
listed asserts hold and the class passes. Only the Git tests and the script test run a process, as they do today.

| Test (class; method new unless "update") | Layer | Behaviour | Asserts |
| --- | --- | --- | --- |
| `ViewFileResolvedTests.View_BareFileName_CarriesFileResolved` (5 cases) | service | FileResolved on views | `OtherData` has one `FileResolved` item |
| `AppliedChangeSummaryTests`, `AppliedChangeSummaryFromTests`, `CompactResultDefaultTests` update | unit, service | note advice | `Facts` per state (dry run, no diff, not written, written) |
| `AppliedChangeSummaryWireShapeTests` update | server | note text | the new expected JSON |
| `SequenceLargeResultPagingTests` update | server | S1 | `Facts` holds Retry with `offset` = next offset; line range text still present |
| `SequenceLargeResultPagingTests.NextPage_IsRenderedAsHint` | server | a new carrier reaches the wire | a hint whose arguments hold `offset` |
| `EnvelopeLargeResultPagingTests` update | server | M2, S2 | Retry inputs per case |
| `MoveMemberUnresolvedSitesTests` update | service | G3-G5 | `ForwarderRetargetHint`; second undo fact before the first |
| `MoveMemberToolCollateralRefusalTests` update | service | G2 | `LedgerHint` |
| `QualifyCrefsToolTests`, `TestCategoryTaggingToolTests` update | service, tool | G6, G7, M1 | Retry `dryRun`; `UndoChangeHint` per project |
| `ReplaceRangeTests`, `UndoChangeConcurrentEditTests` update | service | G10 | `UndoChangeHint` |
| `FindReferencesIncludeTestsTests`, `BatteryTwentyTwoTests` update | service | S14-S18 | Retry `includeTests`; `hasAttribute` in Remove |
| `LocateSymbolIncludeTestsTests` update | service | S21 | Retry `includeTests` |
| `ListAllIncludeTestsTests`, `SearchModeTests` update | service | S24-S26 | `NameSearchHint`; Retry `maxResults` |
| `ReadFileTests` update (constructor target) | service | S19 | item `Fact` is Retry `preferredTarget` |
| `GitToolsSmokeTests` update | service | S11, both sides of the cap | Retry present within cap, absent above it |
| `GitStatusRenameHintTests` update | service | S12, with and without `repoPath` | Retry inputs; no fact with `repoPath` |
| `ServerStatusSettingsTests` update | server | undeclared env | Retry `view` present exactly when the hint was |
| `Get-NotFoundRecoveryReport.Tests.ps1` new case | script | hints count as guidance | a hint-only record is classed guided |

Removed or shortened text needs no new test. These change with it: `ResidualMentionSummarizerTests`,
`ChangeNamespaceToolTests`, `ToolsBasicResultStatusTests`, `PayloadWorkspaceVersionTests`,
`SemanticFindReplaceNullForgivingTests`, `UpliftDirectiveTests`, `SentinelAsyncifyToolsTests`,
`NamespacePathMismatchTests`, `BatteryEighteenTests`, `BatterySixteenTests`, `RealProjectPatternTests`,
`RegressionTests`, `BuildIsolationTests`, `LoadSolutionForceReloadRestoreTests`. A removed member read through JSON
does not fail `Build`, so run these classes.

## Anchors

| Kind | Target | Expect |
| --- | --- | --- |
| type | `RoslynSentinel.Common.EngineHints.RetryInputsHint` | exists; public |
| type | `RoslynSentinel.Common.EngineHints.IHasFacts` | exists; public |
| type | `RoslynSentinel.Services.Basic.Navigation.EnvelopePageResult` | exists |
| type | `AppliedChangeSummary` | exists |
| type | `UndoChangeHint` | exists |
| type | `SequenceMessages` | exists |
| path | `RoslynSentinel.Engines.Basic/ViewResults.cs` | exists |
| path | `scripts/Get-SideChannelInventory.ps1` | absent (new); not git-ignored |
| path | `scripts/Get-NotFoundRecoveryReport.Tests.ps1` | exists |
| path | `docs/current/references/reference_nunit5_test_conventions.md` | exists |
| path | `.claude/agents/test-writer.md` | exists |
| tool | `Git.paths` | parameter exists |
| tool | `ReadFile.preferredTarget` | parameter exists |
| tool | `Search.includeTests` | parameter exists |
| tool | `GetLargeResult.offset` | parameter exists |

## Execution rules

Run mode: Batched; 13 steps across about 40 production files.

Order: run after `plan_common_phase6c_hub_families_move`, `plan_service_tests_into_service_projects`,
`plan_operation_success_contract`, `plan_result_root_on_named_dtos` and `plan_apply_changes_result_outcome` (or once
one of them is closed unbuilt). They move files and test classes, rewrite the edit-result code and make named result
DTOs `IOperationSuccess : IHasFacts`, so find types and test classes by name, and where a DTO already implements
`IHasFacts` only declare `Facts`. Do not run beside `plan_todo_marker_owner_decisions`, which also edits
`WorkspaceReadNavigationService`.

- Each step: `Build` 0 errors, then the step's test classes, then one commit.
- A step changes only its rows. Never weaken an assertion; replace a text assert with the fact assert.
- Where a test it updates carries a `SIGNAL-GAP` marker that a new fact closes, remove the marker there.
- A row whose text or member no longer exists is skipped and noted in the step report.

| Step | Depends on | Pairs with |
| --- | --- | --- |
| 1 | - | 2 |
| 2 | - | 1, 4 |
| 3 | 2 | 4 |
| 4 | - | 2, 3 |
| 5 | - | 10 |
| 6 | 3, 5 | 7 |
| 7 | 3, 5 | 6 |
| 8 | 5 | 10, 11 |
| 9 | 2, 8 | 10, 11 |
| 10 | - | 5, 8, 9 |
| 11 | - | 8, 9 |
| 12 | 5 | - |
| 13 | 1-12 | - |

## Steps

### Step 1 - inventory script
- Files: `scripts/Get-SideChannelInventory.ps1` (new)
- Depends on: none
- Effect: text-neutral
- Change: for projects whose name has no `.Tests`, list every `new OtherDataItem(` or `OtherDataItem.` factory call
  (file, enclosing method) and every `string` or string-collection member, and anonymous-object property, named
  `*Note|*Notes|*Warning|*Warnings|*Message|*Detail|*Hint|*Summary|*Directive|*Caveat|*Reason|*Advice|*Guidance|*NextStep|*Recommendation|*Rationale|next|message`.
  CSV `side-channel-inventory.csv`, columns Kind, File, Line, Name, under the scratch root
  (`scripts/roslynsentinel-scratch.ps1`).
- Done when: the script runs and lists a row for each site and member named in the two "that change" tables.
- Defaults: over-report rather than filter; no judgement in the script.
- Effort: S. Lane: implementer-senior.

### Step 2 - FileResolved on the five view results
- Files: `ViewResults.cs`, `RefactoringStructuralService.cs`, `RefactoringExtractionDocsService.cs`, RSS, new
  `ViewFileResolvedTests`
- Depends on: none
- Effect: behaviour-changing: `Member`, `UsingDirective`, `SummaryComment`, `MethodSignature` and
  `ConstructorParameter` view calls report a bare-file-name resolution.
- Change: `MemberViewResult`, `UsingDirectiveViewResult`, `SummaryCommentViewResult`, `MethodSignatureViewResult` and
  `ConstructorParameterViewResult` implement `IOtherDataResult` (an init property, as on other such records); each
  construction site wraps the result in the existing `writeTarget.WithFinding` (for `MemberViewResult` in `Member`,
  where `writeTarget` is resolved).
- Done when: the five cases pass, on the fixture `MemberAddReplaceViewTests` uses.
- Defaults: no other member added to the records.
- Effort: S. Lane: implementer-senior.

### Step 3 - delete repeated payload members in the refactoring results
- Files: `RenameSymbolView`, `ChangeSignatureView`, `NamespaceChangeView`, `ResidualMentionSummarizer`, CRS, RSS,
  `QualifyCrefsReport`, `TestCategoryApplyReport`, `NamedArgumentsService`, `SemanticFindReplaceService`, their tests
- Depends on: 2
- Effect: behaviour-changing: members gone from the wire.
- Change: the payload rows `RenameSymbolView.residualMentionsNote` through the `SemanticFindReplaceService` values.
- Done when: `ResidualMentionSummarizerTests`, `ChangeNamespaceToolTests`, `ToolsBasicResultStatusTests`,
  `PayloadWorkspaceVersionTests`, `SemanticFindReplaceNullForgivingTests` pass.
- Defaults: delete the writer with the member; an empty helper is deleted and logged in `reference_removed_code.md`.
- Effort: M. Lane: implementer-senior.

### Step 4 - delete or trim the other payload members
- Files: `ItemFailure`, `FailureRouter`, `CodeAugmentEngine`, `StackOverflowEngine`,
  `Engines.Advanced/Data/StackOverflowReport`, `SolutionStructureEngine`, `NamespacePathMismatchReport`,
  `PathDrivenTestReport`, `Engines.Advanced/Data/PathDrivenTestCase`, `PathDrivenTestEngine`,
  `OutParamRefactoringEngine`, `CodeTransformTools`, `WorkspaceHealthMiscService`, `AsyncifyService`, their tests
- Depends on: none
- Effect: behaviour-changing: members gone or shorter.
- Change: the payload rows `PathDrivenTestCase.Notes` through `BatchResultSummary.Directive`.
- Done when: `UpliftDirectiveTests`, `SentinelAsyncifyToolsTests`, `NamespacePathMismatchTests`,
  `BatteryEighteenTests`, `RealProjectPatternTests`, `RegressionTests` and the classes `RunTest` reaches from the
  changed files pass.
- Defaults: a member some production code reads gets `[JsonIgnore]` instead of deletion; in `AsyncifyService` change
  no next-call sentence.
- Effort: M. Lane: implementer-senior.

### Step 5 - change summary note advice to facts
- Files: `AppliedChangeSummary`, `UndoChangeHint` (moves from `Services.Basic/FileEdits` to `Common`, namespace
  `RoslynSentinel.Common.EditApplication`), `UndoChangeHintRenderer`, `AppliedChangeSummaryTests`,
  `AppliedChangeSummaryFromTests`, `AppliedChangeSummaryWireShapeTests`, `CompactResultDefaultTests`,
  `ExtractClassWithForwardersResult`, `RetargetForwarderCallersResult`
- Depends on: none
- Effect: behaviour-changing: every mutating result carries its next call in `hints`, not in `Note`.
- Change: the `AppliedChangeSummary.Note` row and its derived facts. Move `UndoChangeHint.cs` with
  `MoveFile(namespaceHandling: "update")` to `RoslynSentinel.Common/EditApplication/`. The two results that hold a
  summary in `Applied` forward `Applied.Facts` in their own `Facts` (as `ReplaceSnippetResult` does): the renderer
  does not look one level down.
- Done when: the four test classes pass, with a fact assert for each of the four conditions.
- Defaults: `Note` keeps every statement of what happened, including the not-reversible and no-change texts;
  `ChangeSignatureView` and `NamespaceChangeView` copy `ExtraFacts` through their base constructor.
- Effort: M. Lane: implementer-senior.

### Step 6 - member-move advice to facts
- Files: CRS, `OtherDataItem`, `MoveMemberUnresolvedSitesTests`, `MoveMemberToolCollateralRefusalTests`
- Depends on: 3, 5
- Effect: behaviour-changing: items gone, hints added.
- Change: rows G2-G5.
- Done when: both test classes and `ChangeSignatureDescriptionAndRefusalTests` pass.
- Defaults: G1 and S13 are not touched.
- Effort: S. Lane: implementer-senior.

### Step 7 - QualifyCrefs, TagTestCategories and Rename advice to facts
- Files: QCS, TCTS, `QualifyCrefsReport`, `TestCategoryApplyReport`, RSS, their tests
- Depends on: 3, 5
- Effect: behaviour-changing
- Change: rows G6, G7, G8, M1.
- Done when: `QualifyCrefsToolTests`, `TestCategoryTaggingToolTests`, `RenameSymbolRenamesFileTests` pass.
- Defaults: conditions stay as coded today; build `Facts` with `summary with { Facts = [...] }` in place of
  `WithOtherData`; G9 and the dry-run `next` value are not touched (add the `// TODO:` at `next`).
- Effort: M. Lane: implementer-senior.

### Step 8 - edit and relationship-search advice to facts
- Files: WFES, `SearchService`, SRS, WRNS (`HiddenTestRetry` becomes a public static in `Services.Core`), their tests
- Depends on: 5
- Effect: behaviour-changing
- Change: rows G10, G11, G12, S14-S18.
- Done when: `ReplaceRangeTests`, `UndoChangeConcurrentEditTests`, `SearchModeTests`, `FindReferencesIncludeTestsTests`
  and both `BatteryTwentyTwoTests` classes pass.
- Defaults: a count or project name stays in the text; only the call advice goes.
- Effort: M. Lane: implementer-senior.

### Step 9 - read and navigation advice to facts
- Files: `MemberSourcePaging`, `SymbolNavigationEngine`, `MemberSourceViewResult`, SNS, WRNS, their tests
- Depends on: 2, 8
- Effect: behaviour-changing
- Change: rows S19-S26.
- Done when: `ReadFileTests`, `MemberSourcePagingTests`, `LocateSymbolIncludeTestsTests`,
  `LocateSymbolNotFoundCandidateTests`, `ListAllIncludeTestsTests`, `SearchModeTests`, `BatteryTwentyTests` pass.
- Defaults: `SymbolNavigationEngine` (3014 lines) gets only the flag, no new logic; local-function and shadow notes
  stay text.
- Effort: M. Lane: implementer-senior.

### Step 10 - next-page advice to facts
- Files: LRR, `SequenceMessages`, `EnvelopePageResult`, `SequenceLargeResultPagingTests`,
  `EnvelopeLargeResultPagingTests`
- Depends on: none
- Effect: behaviour-changing: the next page is in `hints`.
- Change: rows M2, S1, S2.
- Done when: both paging classes and `ToolResultMarshallerOnModeTests` pass, including `NextPage_IsRenderedAsHint`.
- Defaults: if a size-budget test fails because hints are rendered after the page is fitted, reserve the measured hint
  size in the page budget. If a `GetLargeResult` response renders no hint at all, RESCOPE.
- Effort: S. Lane: implementer-senior.

### Step 11 - Git advice to facts
- Files: `GitService`, `GitRemoteService`, `GitTruncationWarnings`, `GitStatusRenameHints`, `GitToolsSmokeTests`,
  `GitStatusRenameHintTests`
- Depends on: none
- Effect: behaviour-changing
- Change: rows S11, S12.
- Done when: both test classes pass.
- Defaults: no fact when the repeated call would not work (over the cap, or `repoPath` set); keep the sentence then;
  facts already on the `GitResult` are kept.
- Effort: S. Lane: implementer-senior.

### Step 12 - remaining sentence trims and hint moves
- Files: `ToolsetControlTools`, `CandidateCallRenderer`, `RenderingResultMarshaller`, `WriteChokepoint`,
  `HealthOrchestrationEngine`, `WorkspaceBuildTestService`, `SolutionRestoreAdvisor`, WFWS,
  `WorkspaceManagementService`, `BuildEngine`, `ServerStatusTools`, `StartupSettings`, their tests
- Depends on: 5 (S10)
- Effect: behaviour-changing
- Change: rows S3, S4, S6-S10, S27; payload rows `LoadSolutionResult.Message`, `BuildResult.Detail`,
  `McpServerStatusConfiguration.UndeclaredEnvHint`.
- Done when: `McpToolsetControlTests`, `StaleReadGuardTests`, `FoldPendingGuardTests`, `OrchestrationTests`,
  `BatterySixteenTests`, `BuildUnrestoredProjectFindingTests`, `LoadSolutionForceReloadRestoreTests`,
  `MoveFileSetTests`, `BuildIsolationTests`, `ServerStatusSettingsTests` and the classes that assert the selection note
  pass.
- Defaults: a sentence with no matching fact stays, with a `// TODO:`.
- Effort: M. Lane: implementer-senior.

### Step 13 - scripts, markers, conventions and close
- Files: `scripts/Get-NotFoundRecoveryReport.ps1` and `.Tests.ps1`, every file with a marker,
  `reference_nunit5_test_conventions.md`, `.claude/agents/test-writer.md`, `reference_tool_response_pipeline.md`,
  `docs/current/TODO.md`
- Depends on: 1-12
- Effect: text-neutral for the server
- Change: the recovery report counts `hints` as guidance. Every `// TODO SIGNAL-GAP` or `// TODO: SIGNAL-GAP` becomes
  `// SIGNAL-GAP:` (61 lines in 40 files on 2026-12-24; take the list from
  `Search(mode: text, query: "TODO:? SIGNAL-GAP", includeTests: true)`). The two convention files say to write
  `// SIGNAL-GAP:`, not a `TODO`, and that a typed field is added only for a production consumer. Run the step 1
  script; append to "Stays" any row "Verdicts" does not name, marked "not reviewed". Close the TODO.md entry.
- Done when: that search returns 0; the script tests pass; `MessageTextRatchetTests` passes.
- Defaults: comment text is unchanged apart from the prefix; no new verdict changes code; a lowered message-pin
  baseline is refreshed as that test's header says.
- Effort: M. Lane: implementer-senior.

## Out of scope

See the non-goals. Also: `DocumentEditResult` members (`plan_per_operation_engine_result_types`) and the write result
with `ApplyChangesResult.Summary` (`plan_apply_changes_result_outcome`).

## Risks and open decisions

- No open owner question.
- Verdicts come from reading the source while other sessions were editing it; nothing was built or run.
- Another session is designing the other TODO-marker decisions (2026-12-23); it leaves every `SIGNAL-GAP` marker
  and the typed-facts group to this plan.
