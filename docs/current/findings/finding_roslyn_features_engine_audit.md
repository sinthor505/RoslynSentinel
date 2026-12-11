# Finding: Engine operations versus Roslyn Features code: call, copy or keep audit

<!-- Intentional heading deviation (plan D16): this doc keeps the finding template's headings but fills them with audit content. "What is broken" holds the audit rows (one sub-heading per plan step), "Root cause" holds the Roslyn catalogue at the pin and the 2026-08 name map, "Why it matters" holds the ranking and the VS Code prior art. -->

**Status:** OPEN 2026-12-11. Audit in progress (plan_roslyn_features_engine_audit).

## Context

Sources:
- Plan: `docs/current/plans/plan_roslyn_features_engine_audit.md` (decisions D1-D16 there).
- Prior attempt: `docs/current/findings/closed/finding_roslyn_duplication_audit.md` (2026-08, 17 tools, most classed "Duplicate (unavoidable)"; its premise that Features services are reachable only through an editor MEF host was never probed for the provider route).
- INBOX line dated 2026-12-10 23:00: "audit per engine whether to call, copy (MIT) or keep".
- D8 probe summary (plan D8): the public-API call route works headless. Features refactoring providers (81) and code fix providers (169) composed through `MefHostServices.DefaultAssemblies`; plain actions (InlineTemporary, IntroduceVariable, ExtractMethod, MoveTypeToFile, InlineMethod, EncapsulateField, UseExpressionBody, ConvertToRecord) and code fixes (CS0246 add using, CS0535 implement interface) gave 0 compile errors; dialog actions (`CodeActionWithOptions`: ChangeSignature, ExtractInterface) need a reflected options object, which worked (this overturns the 2026-09 ChangeSignature "internal API" verdict); 121 IDE analyzers ran through `CompilationWithAnalyzers`. Probe output: `<scratch root>\plan_design_roslyn_features_engine_audit\probe_output_2026-12-11.txt`.

Roslyn pin (plan D7): commit `1324e1d34a0490454837a22370e75bbaeecffb87` (`release/insiders`, 2026-10-02), the commit of NuGet `Microsoft.CodeAnalysis.*` 5.12.0. Audit rows cite paths relative to the pin snapshot `src` folder: `C:\Users\Administrator\source\repos\RoslynSentinel-ScratchDir\roslyn_pin_1324e1d3\src` (extracted from `git archive 1324e1d3 src/Features src/Analyzers src/Workspaces src/LanguageServer src/CodeStyle`, 6256 `.cs` files), never the clone's HEAD.

RoslynSentinel commit: `67afdf11f879acd3ccad4d433b5cd5c05a7132d6` (short `67afdf11`, "List InterfaceCoverageResult as success-only"), the HEAD at the start of Step 1a. Rows cite `Class.Method` and file path, no line numbers (D14). Caveat: the operation inventory below was read from the working tree, and a peer session has `RoslynSentinel.Engines.Basic/SignatureEditEngine.cs` (and `ChangeSignatureHierarchy.cs`, `ChangeSignatureMessages.cs`) modified and uncommitted; the SignatureEditEngine operation list may differ from `67afdf11`, re-check it in Step 2.

### Legend (D11 verbatim)

Row schema and vocabulary: one Markdown table per audit slice with columns `# | Engine.Operation | Roslyn counterpart (type; path at pin) | Route | Gain | Loss | Effort | Confidence | Notes`. Route is one of `call-public` (a plain `CodeAction` / `CodeFixProvider` action through public API, or a public Workspaces API such as `Simplifier`, `Formatter`, `ImportAdder`, `SyntaxGenerator`, `Renamer`, `SymbolFinder`, or an IDE analyzer run through `CompilationWithAnalyzers`; discovering and instantiating an internal exported or `[DiagnosticAnalyzer]` type through its parameterless constructor is host discovery, as MEF does, and stays `call-public`; the follow-up adapter still covers that discovery with the version-pinned test of D3, see Step 11), `call-reflection` (a `CodeActionWithOptions` with reflected options, or an internal service, member or operation reached by reflection, D3), `copy` (MIT source copy, D4), `keep` (a counterpart exists but ours stays: it covers more, or the switch loses something that matters), `none` (no Roslyn counterpart). Gain is `H` (fixes a known defect, finding or refused case), `M` (better output: trivia, simplification, more input shapes) or `L` (parity only), followed by a few words. Effort is S/M/L (`plan-writer` 3a) for the switch, assuming the shared host adapter (Step 11) exists. Confidence is `source-read` or `probed`.

### Operation inventory

Operation = a `public` method (instance, static or extension) declared on the class or its partial parts; overloads share one row; properties, nested types and non-public methods are excluded (D16); operation names below drop the `Async` suffix. Counts were made by a text scan of public declarations checked against `GetFileOutline`; a public method with an unusual wrapped declaration could be missed, so slices re-verify with `GetFileOutline` when they read a class. `Services.Basic` and `Services.Core` contain no `*Engine` class; `Engines.Core` holds only `CompilationWarmupEngine`; no `*Engine` class exists outside the listed projects. Note: the plan's size estimate (about 226 Basic and 243 Advanced public methods, regex counts) counted overloads and helper methods separately; D16 counts give the lower totals here.

Totals: 64 classes, 450 operations (Engines.Basic 27 classes / 205 ops, Engines.Advanced 32 / 206, Engines.Core 1 / 1, Common 3 / 15, Git 1 / 23). Paths are relative to the project folder (`RoslynSentinel.<Project>/`). "Lines" is the file's line count at the time of reading.

#### RoslynSentinel.Engines.Basic (27 classes, 205 operations)

| Class | File (lines) | Ops | Operation names |
|---|---|---|---|
| BasicRefactoringEngine | BasicRefactoringEngine.cs (2069) | 23 | FormatDocument, MoveTypeToFile, MoveAllTypesToFiles, MoveAllTypesToFilesInProject, MoveAllTypesToFilesInSolution, ExtractInterface, RenameSymbol, ConvertIndexerToMethod, ExtractConstant, ExtractLocalVariable, AnalyzeControlFlow, AnalyzeDataFlow, AddUsingDirective, RemoveUsingDirective, GetUsingDirectives, AddSummaryComment, AddSummaryCommentCore, RemoveSummaryComment, GetSummaryComment, WrapInTryCatch(x2), WrapInRegion(x2), UpdateXmlDocsFromSignature, FormatDocumentPreview |
| BuildEngine | BuildEngine.cs (413) | 3 | RunQuickBuild, ParseDiagnostics, RunFullBuild |
| ChangeNamespaceEngine (static) | ChangeNamespaceEngine.cs (381) | 2 | Plan(x2), DeclaredNamespaces |
| DeclarationModifierEngine | DeclarationModifierEngine.cs (1128) | 14 | ModifyEnum, AddEnumMember, RemoveEnumMember, ReplaceEnumMember, ApplyModifierBatch, ApplyAttributeBatch, AddModifier, RemoveModifier, AddAttribute, ReplaceAttribute, RemoveAttribute, AddBaseType, RemoveBaseType, ApplyBaseTypeBatch |
| DiagnosticEngine | DiagnosticEngine.cs (207) | 3 | GetFileDiagnostics, GetProjectDiagnostics, GetSolutionDiagnostics |
| DiscoveryEngine | DiscoveryEngine.cs (981) | 9 | FindAllThrowSites, FindObjectCreationSites, GetPublicApiSurface, FindBestInsertionPoint, FindTodoFixmeComments, PreviewRenameImpact, FindAttributeUsages, FindMethodsByReturnType, FindTypesByAttribute |
| DocTrailerEngine (static) | DocTrailerEngine.cs (1060) | 4 | ScanTrailers, ValidateId, TryFindDocPaths, CloseDoc |
| ForwarderRetargetEngine | ForwarderRetargetEngine.cs (271) | 1 | Retarget |
| InventoryEngine | InventoryEngine.cs (92) | 2 | GetCodeInventory, GetCodeInventoryAsync2 |
| MemberEditEngine | MemberEditEngine.cs (1442) | 16 | InsertMemberAfter, InsertMemberBefore, AddField, SortMembers, AddProperty, ReplaceMember, RequireContainerMatch, ReplaceMemberWithAdditions, AddMembers, AddTopLevelType, RemoveMember, RequireRemovalTarget, IsTypeRemovalTarget, IsLocalFunctionRemovalTarget, IsDeclarationStillPresent, ConvertMethodToProperty |
| MemberExtractionEngine | MemberExtractionEngine.cs (605) | 1 | Extract |
| MemberMoveEngine | MemberMoveEngine.cs (2309) | 3 | MoveMember (virtual), PreviewInstanceMoveCallSites, AddInstanceMoveStructuralEdits (static) |
| MsToolAugmentEngine | MsToolAugmentEngine.cs (1937) | 11 | EncapsulateFieldSafe, AnalyzeSwitchForPatternConversion, ConvertSwitchToPatternSafe, ConvertStringFormatToInterpolatedSmart, SortAndDeduplicateUsings, FormatDocumentSafe, AnalyzeForeachForLinqConversion, PreviewAddMissingUsings, ExtractConstantSafe, GenerateToStringSafe, ExtractMethodSafe |
| NamedArgumentsEngine | NamedArgumentsEngine.cs (502) | 2 | Convert, Rewrite |
| SolutionStructureEngine | ProjectStructureEngine.cs (1891) | 17 | FixMismatchedNamespaces, PreviewMoveFileToNamespaceFolder, FindStructuralSmells, GetPublicApiSurface, DetectBreakingChanges, ConvertToBackgroundService, FindCircularDependencies, DetectLayerViolations, FindCircularTypeReferences, FindNamespacePathMismatches, GetProjectDependencies, FindUnusedReferences, CheckPackageInconsistency, CheckConsistency, GetProjectFrameworkSummary, CreateProject, SplitProjectByFolder |
| SemanticRefactoringEngine | SemanticRefactoringEngine.cs (385) | 3 | InlineVariable, ConvertPropertyToMethods, WrapInUsing(x2) |
| SemanticReplaceEngine | SemanticReplaceEngine.cs (1547) | 9 | DescribeDeclaration (static), ValidateNewName (static), InvertBooleanAndRename, ReplaceConstruction, ReplaceInvocation, RemoveNullForgiving, ResolveBoolMember(x2), CollectSites, PlanInvertBoolean |
| SignatureEditEngine | SignatureEditEngine.cs (2435; dirty in working tree) | 12 | AddConstructorParameter, AddConstructorParameterWithCallSites, RemoveConstructorParameter, GetConstructorParameters, GetMethodParameters, AddMethodParameter, RemoveMethodParameter, ChangeAccessibility, AddRemoveParams, GetChangeSignatureTargetShape, ResolveChangeSignatureTarget, ChangeSignature |
| StaticConversionEngine | StaticConversionEngine.cs (186) | 2 | ConvertMembersToStatic, MakeMethodStatic |
| StructuralRefinementEngine | StructuralRefinementEngine.cs (470) | 2 | SyncTypeAndFilename, SafeDeleteSymbol(x3) |
| SymbolNavigationEngine | SymbolNavigationEngine.cs (3009) | 29 | LocateSymbol, GetSymbolInfo, FindAllImplementations, GetTypeMembersDetail, VerifyInterfaceCompleteness, FindExtensionMethods, FindReadonlyFieldCandidates, GetFileUsingContext, GetEnclosingTypeName, GetNamesInScope, ResolveCallGraphMethod, GetCallGraph, GetReverseCallGraph, FindCallers, FindCallersWithTarget, FindImplementationsForMember, TraceVariableLifetime, DescribeNameOnlyCandidates, BuildFindReferencesNextCall, TryGetEnumMemberContainerName, IsEnumContainer, GetContainerMembers, GetMemberSource, PreferImplementableMember, PreferClassMember, GetTypeHierarchy, FindStructuralInterfaceMatches, BuildAmbiguousCandidates, DescribeCandidateLocations |
| SyntaxUpgradeEngine | SyntaxUpgradeEngine.cs (926) | 11 | UpgradeToModernGuards, AddBraces, UpgradePatternMatching, UseNameofExpression, ConvertSwitchToExpression, ConvertSwitchExpressionToStatement, CleanupImplicitSpans, UseFieldBackedProperties, UpgradeToPrimaryConstructor, UpgradeToFileScopedNamespace, UseExceptionExpressions |
| TestCategoryApplyEngine | TestCategoryApplyEngine.cs (174) | 1 | Apply |
| TestCategoryTaggingEngine | TestCategoryTaggingEngine.cs (1007) | 3 | Plan, PlanForSolution (static), FormatAttribute (static) |
| TestRunEngine | TestRunEngine.cs (801) | 12 | Run, ClassifyOutcome, AggregateOutcome, DetectFileLock, BlameHangArguments, ParseHungTestName, ParseFixtureTearDownFailures, PrependTearDownFailures, InvalidFilterDetail, IsInvalidFilterDetail, NoTrxDetail, ParseTrx |
| ThreadSafetyEngine | ThreadSafetyEngine.cs (730) | 6 | MakeMethodThreadSafe, ConvertLockToSemaphoreSlim, FindUnsafeLazyInit, FindCasLoopWithoutBackoff, FindDoubleCheckedLocking, FindCheckThenActOnDictionary |
| TypeConsumersEngine | TypeConsumersEngine.cs (317) | 4 | Analyze, AnalyzeSolution (static), SuggestPlacement, SuggestPlacementForSolution (static) |

#### RoslynSentinel.Engines.Advanced (32 classes, 206 operations)

| Class | File (lines) | Ops | Operation names |
|---|---|---|---|
| AdvancedRefactoringEngine | AdvancedRefactoringEngine.cs (373) | 2 | OptimizeTaskWait, SyncInterfaceToImplementation |
| StructuralRefactoringEngine | AdvancedStructuralEngine.cs (2542) | 21 | ConvertAbstractClassToInterface, ReplaceConstructorWithFactory, ExtractSuperclass, InlineClass, RunMicroRefactoring, InlineField, InlineParameter, ConvertMethodToIndexer, IntroduceField, IntroduceParameter, IntroduceVariable, MoveTypeToOuterScope, ExtractMembersToPartial, ExtractMembersToPartialWithSource, RequireSyntaxRoot (static), IntroduceParameterObject, ConvertExpressionBody, InlineMethod, ConvertTupleToClass, ChangePropertyType, ConvertAnonymousToNamed |
| AntiPatternEngine | AntiPatternEngine.cs (3733) | 33 | DetectAntiPatterns, FindMutablePublicProperties, FindNamingViolations, FindStringMagicValues, FindMissingCancellationTokens, AnalyzeExceptionHandling, FindLongParameterList, FindPrimitiveObsession, FindInconsistentAsyncSuffix, FindMultipleOutParameterMethods, FindValueTypeMutationIntent, FindObsoleteCallers, GetAsyncMigrationProgress, FindLargeTypes, FindLargeMethods, FindDuplicateMethods, FindInterfaceExtractionCandidates, DetectUnreachableCode, GenerateCallTree, GenerateEqualityOverrides, AnalyzeSemaphoreUsage, FindPossibleInfiniteLoops, DetectMismatchedAwait, CheckForEmptyCatchBlocks, CountAsyncVoidMethods, FindLargeSwitchStatements, CheckForRedundantCast, DetectReflectionUsage, FindPossibleDeadlocks, FindUnboundedStaticCollections, FindUnboundedRecursion, FindMisboundOverloadChains, FindMissingGenericConstraints |
| ApiGenerationEngine | ApiGenerationEngine.cs (180) | 2 | GenerateHttpClientForController, AddValidationToPoco |
| AsyncBatchEngine | AsyncBatchEngine.cs (2301; engine class about 1860, rest is DTOs) | 5 | RunBridgeBatch, FindAllBridgeWrapperMethods, RunUpliftBatch, PropagateCancellationTokenBatch, RunUpliftBatchMulti |
| AsyncOptimizationEngine | AsyncOptimizationEngine.cs (3929) | 15 | OptimizeToValueTask, OptimizeIndependentAwaits, GenerateAsyncOverload, ConvertToAsyncBridge, ConvertEventHandlerCallerToAsyncVoid, RewriteObsoleteCallsInAsyncMethod, AddConfigureAwaitFalse, RemoveConfigureAwaitFalse, ConvertToAsyncEnumerable, AddCancellationTokenToMethod, FlagMigrationCandidate, FindMigrationCandidates, FlagCandidatesInProject, PropagateCancellationTokenInMethod, RemoveMigrationCandidates |
| AsyncAnalysisEngine | AsyncSafetyEngine.cs (1744) | 19 | DetectAsyncVoidMethods, FindTaskYieldUsage, FindTaskDelayUsage, FindTaskDelayZeroUsage, FindTaskWhenAllUsage, FindConfigureAwaitMissing, FindBlockingCallsInAsync, FindAsyncInConstructor, FindTaskRunInAsync, FindConcurrentCollectionOpportunities, FindUnsafeLazyInit, DetectValueTaskMisuse, FindAsyncOverSync, FindCancellationTokenNotForwarded, FindUnawaitedFireAndForget, FindSequentialIndependentAwaits, FindAsyncVoidWithoutTryCatch, FindUnawaitedDisposeAsync, FindUnobservedTaskInField |
| CloneDetectionEngine | CloneDetectionEngine.cs (372) | 2 | FindDuplicateBlocksInClass, FindDuplicateBlocksInHierarchy |
| CodeGenerationEngine | CodeGenerationEngine.cs (1359) | 10 | GenerateClassesFromJson, GenerateConstructor, GenerateToString, GenerateDefaultConfigJson, GenerateRepositoryInterface, GenerateFluentBuilder, GenerateDecoratorClass, ImplementInterface, ConvertPropertySafe, InterpolateString |
| CodeHealingEngine | CodeHealingEngine.cs (198) | 3 | FixThreadSleep, AddRetryPolicy, ModernizeExceptions |
| CodeStyleEngine | CodeStyleEngine.cs (576, shares the file with CodeStyleAnalysisEngine) | 8 | FixDangerousLock, ConvertPropertyToMethods, SimplifyVerbosity, UseCollectionExpressions, UseTimeProvider, SimplifyAllNames, UseIndexFromEnd, FindUseFrozenCollections |
| CodeStyleAnalysisEngine | CodeStyleEngine.cs (same file) | 1 | FindMutablePublicCollectionProperties |
| CommentingEngine | CommentingEngine.cs (852) | 3 | SeedContentHashes, FindStaleMembers, CommentFile |
| ControlFlowEngine | ControlFlowEngine.cs (543) | 5 | AnalyzePathCoverage, AnalyzeMethodControlFlow, AnalyzeMethodDataFlow, FindNonExhaustiveEnumSwitches, GetTestCoverageMap |
| DeadCodeEngine | DeadCodeEngine.cs (414) | 8 | FindUnusedPrivateMembers, DetectUnusedPrivateFields, DetectUnusedLocalVariables, FindUnusedConstructors, CheckForUnusedEventSubscriptions, FindUninstantiatedTypes, FindInternalClassesThatCouldBePrivate, FindUnusedInterfaces |
| DependencyInjectionEngine | DependencyInjectionEngine.cs (668) | 5 | AnalyzeDependencies, FindDiRegistrations, AddDependency, FindServicesNotRegistered, FindCaptiveDependencies |
| DocumentationEngine | DocumentationEngine.cs (181) | 2 | GenerateXmlDocumentationStubs, DocumentPocoFields |
| HealthOrchestrationEngine | HealthOrchestrationEngine.cs (197) | 1 | GenerateComprehensiveHealthReport |
| IDEStyleEngine | IDEStyleEngine.cs (276) | 3 | SimplifyMemberAccess, UseObjectInitializers, UseNullPropagation |
| InstrumentationEngine | InstrumentationEngine.cs (159) | 3 | AddTryCatchToMethod, AddTryCatchToClass, AddStopwatchDiagnostics |
| LogicSimplificationEngine | LogicOptimizationEngine.cs (1197) | 12 | SimplifyBooleanExpressions, AddGuardClauses, ConvertToNullCoalescing, ConvertToSwitch, ConvertIfToSwitchExpression, ConvertIfToSwitchStatement, ExtensionToStatic, ConvertStaticToExtension, ConvertForEachToFor, ConvertForToForEach, ConvertWhileToFor, ReduceBlockDepth |
| MappingEngine | MappingEngine.cs (304) | 3 | GenerateMapping, GenerateMappingFile, InvertAssignments(x2) |
| MetricsEngine | MetricsEngine.cs (353) | 2 | GetSolutionMetrics, AnalyzeTypeCohesion |
| SyntaxModernizationEngine | ModernizationEngine.cs (904) | 9 | ClassToRecord, RecordToClass, ConvertMethodToExpressionBody, ConvertToPattern, UseSpanForParsing, UseThrowExpressions, ConvertToSourceGeneratedLogging, MakeClassImmutable, ReplaceStringConcatWithInterpolation |
| OutParamRefactoringEngine | OutParamRefactoringEngine.cs (444) | 1 | ConvertOutParamsToValueTuple |
| PathDrivenTestEngine | PathDrivenTestEngine.cs (766) | 1 | GeneratePathDrivenTests |
| PerformanceEngine | PerformanceEngine.cs (1566) | 9 | AnalyzePerformance, OptimizeResourceDisposal, DetectInefficientStringComparisons, FindBoxingAllocations, FindLinqN1Patterns, FindStringFormatInLoops, FindMultipleEnumeration, FindLinqRedundantWhere, FindImplicitNullableBoxing |
| ResourceSafetyEngine | ResourceSafetyEngine.cs (238) | 2 | DetectMemoryLeaks, FindFinalizerOnDisposable |
| SecurityAndSafetyEngine | SecurityAndSafetyEngine.cs (478) | 4 | FindUnsafeTypeCasts, DetectMissingNullChecks, FindNullDereferenceChain, FindArithmeticOverflowRisks |
| SecurityEngine | SecurityEngine.cs (859) | 7 | AnalyzeSecurity, FindHardcodedPaths, CheckForSqlInjection, FindReDoSPatterns, FindUnvalidatedRegexSource, FindRegexNewInLoop, DetectJsonAntiPatterns |
| StackOverflowEngine | StackOverflowEngine.cs (1194) | 1 | AnalyzeStackOverflowRisks |
| TestingEngine | TestingEngine.cs (380) | 4 | CalculateComplexity, GenerateTestSkeleton, GenerateTestScaffold, AddBenchmarkStub |

#### Engines.Core, Common and Git (5 classes, 39 operations)

| Project | Class | File (lines) | Ops | Operation names |
|---|---|---|---|---|
| RoslynSentinel.Engines.Core | CompilationWarmupEngine | CompilationWarmup/CompilationWarmupEngine.cs (95) | 1 | Run |
| RoslynSentinel.Common | DiffEngine | Snippets/DiffEngine.cs (505) | 2 | ApplyDiff(x2), CreateDiff (static) |
| RoslynSentinel.Common | ValidationEngine | ValidationEngine.cs (346) | 6 | ValidateDiff, ValidateChanges(x3, one static), ValidateChangesWithCandidate(x2, one static), ValidateChangesAgainstBaseline (static), FindUncheckedPaths (static), BuildUncheckedFindings (static) |
| RoslynSentinel.Common | ScopedOperationLedgerEngine | ScopedOperationLedgerEngine.cs (184) | 7 | TryOpen, IsBlocked, RecordFix, RecordUndo, TryRelease, GetOpenEntries, ForceRelease |
| RoslynSentinel.Git | GitEngine | GitEngine.cs (4150) | 23 | Tag, Config, Stash, Worktree, TryGetGitRoot, StageHunks, Status, FindIdenticalContentRenames, Log, Diff, Show, Hunks, Stage, Unstage, Commit, Abort, Revert, Reset, Branch, Checkout, Push, Fetch, Pull |

Classes that are not Roslyn domain and get `none` rows under D12: `GitEngine`, `ScopedOperationLedgerEngine`, `DiffEngine`, `ValidationEngine`, `CompilationWarmupEngine`, `BuildEngine`, `TestRunEngine`, `DocTrailerEngine`, `TestCategoryApplyEngine`, `TestCategoryTaggingEngine`, `HealthOrchestrationEngine`.

### Slice partition

The 64 classes are assigned to exactly one slice each (a class split by operation-name range appears in two sub-slices). Seeds (plan Step 1a item 4) rebalanced: the Step 2 seeds measured 65 operations and the Step 4 seeds 67 (the plan estimated 66 and 71), both over the cap, so `DeclarationModifierEngine` moved from Step 2 to Step 3, `TestRunEngine` from Step 4 to Step 5, `TypeConsumersEngine` joined Step 4, and `MemberMoveEngine`, `MemberExtractionEngine`, `StructuralRefinementEngine`, `ForwarderRetargetEngine` and `ChangeNamespaceEngine` joined Step 2. Classes over about 2500 lines are split by operation-name range (SymbolNavigationEngine, StructuralRefactoringEngine, AntiPatternEngine, AsyncOptimizationEngine, GitEngine); Steps 5 and 7 are over 60 operations as whole steps and run as two sub-slices each (dispatcher judgement, see the plan's Decision log). Sub-slices are dispatched as separate agents; each writes its rows under its own "Step <n>x rows" heading.

| Step | Class (project) | Operations |
|---|---|---|
| 2 | BasicRefactoringEngine (Engines.Basic) | 23 |
| 2 | MemberEditEngine (Engines.Basic) | 16 |
| 2 | SignatureEditEngine (Engines.Basic; 2435 lines) | 12 |
| 2 | MemberMoveEngine (Engines.Basic) | 3 |
| 2 | StructuralRefinementEngine (Engines.Basic) | 2 |
| 2 | ChangeNamespaceEngine (Engines.Basic) | 2 |
| 2 | MemberExtractionEngine (Engines.Basic) | 1 |
| 2 | ForwarderRetargetEngine (Engines.Basic) | 1 |
| **2 total** | 8 classes | **60** |
| 3 | DeclarationModifierEngine (Engines.Basic) | 14 |
| 3 | MsToolAugmentEngine (Engines.Basic) | 11 |
| 3 | SyntaxUpgradeEngine (Engines.Basic) | 11 |
| 3 | SemanticReplaceEngine (Engines.Basic) | 9 |
| 3 | ThreadSafetyEngine (Engines.Basic) | 6 |
| 3 | SemanticRefactoringEngine (Engines.Basic) | 3 |
| 3 | StaticConversionEngine (Engines.Basic) | 2 |
| 3 | NamedArgumentsEngine (Engines.Basic) | 2 |
| **3 total** | 8 classes | **58** |
| 4a | SymbolNavigationEngine part a: LocateSymbol .. GetReverseCallGraph (Engines.Basic) | 13 |
| 4a | SolutionStructureEngine (Engines.Basic) | 17 |
| 4b | SymbolNavigationEngine part b: FindCallers .. DescribeCandidateLocations (Engines.Basic) | 16 |
| 4b | DiscoveryEngine (Engines.Basic) | 9 |
| 4b | TypeConsumersEngine (Engines.Basic) | 4 |
| **4 total** | 4 classes | **59** (4a 30, 4b 29) |
| 5a | TestRunEngine (Engines.Basic) | 12 |
| 5a | DocTrailerEngine (Engines.Basic) | 4 |
| 5a | BuildEngine (Engines.Basic) | 3 |
| 5a | DiagnosticEngine (Engines.Basic) | 3 |
| 5a | TestCategoryTaggingEngine (Engines.Basic) | 3 |
| 5a | InventoryEngine (Engines.Basic) | 2 |
| 5a | TestCategoryApplyEngine (Engines.Basic) | 1 |
| 5a | CompilationWarmupEngine (Engines.Core) | 1 |
| 5a | GitEngine part a: Tag .. StageHunks (Git) | 6 |
| 5b | ValidationEngine (Common) | 6 |
| 5b | ScopedOperationLedgerEngine (Common) | 7 |
| 5b | DiffEngine (Common) | 2 |
| 5b | GitEngine part b: Status .. Pull (Git) | 17 |
| **5 total** | 12 classes | **67** (5a 35, 5b 32) |
| 6a | StructuralRefactoringEngine part a: ConvertAbstractClassToInterface .. ExtractMembersToPartialWithSource (Engines.Advanced) | 14 |
| 6a | CodeGenerationEngine (Engines.Advanced) | 10 |
| 6a | AdvancedRefactoringEngine (Engines.Advanced) | 2 |
| 6a | ApiGenerationEngine (Engines.Advanced) | 2 |
| 6b | StructuralRefactoringEngine part b: RequireSyntaxRoot .. ConvertAnonymousToNamed (Engines.Advanced) | 7 |
| 6b | TestingEngine (Engines.Advanced) | 4 |
| 6b | MappingEngine (Engines.Advanced) | 3 |
| 6b | CodeHealingEngine (Engines.Advanced) | 3 |
| 6b | InstrumentationEngine (Engines.Advanced) | 3 |
| 6b | CommentingEngine (Engines.Advanced) | 3 |
| 6b | DocumentationEngine (Engines.Advanced) | 2 |
| 6b | OutParamRefactoringEngine (Engines.Advanced) | 1 |
| 6b | PathDrivenTestEngine (Engines.Advanced) | 1 |
| **6 total** | 12 classes | **55** (6a 28, 6b 27) |
| 7a | AntiPatternEngine part a: DetectAntiPatterns .. FindValueTypeMutationIntent (Engines.Advanced) | 11 |
| 7a | PerformanceEngine (Engines.Advanced) | 9 |
| 7a | SecurityEngine (Engines.Advanced) | 7 |
| 7a | SecurityAndSafetyEngine (Engines.Advanced) | 4 |
| 7a | ResourceSafetyEngine (Engines.Advanced) | 2 |
| 7a | CloneDetectionEngine (Engines.Advanced) | 2 |
| 7a | StackOverflowEngine (Engines.Advanced) | 1 |
| 7b | AntiPatternEngine part b: FindObsoleteCallers .. FindMissingGenericConstraints (Engines.Advanced) | 22 |
| 7b | DeadCodeEngine (Engines.Advanced) | 8 |
| 7b | ControlFlowEngine (Engines.Advanced) | 5 |
| 7b | DependencyInjectionEngine (Engines.Advanced) | 5 |
| 7b | MetricsEngine (Engines.Advanced) | 2 |
| 7b | HealthOrchestrationEngine (Engines.Advanced) | 1 |
| **7 total** | 12 classes | **79** (7a 36, 7b 43) |
| 8a | AsyncOptimizationEngine part a: OptimizeToValueTask .. AddCancellationTokenToMethod (Engines.Advanced) | 10 |
| 8a | AsyncBatchEngine (Engines.Advanced) | 5 |
| 8b | AsyncAnalysisEngine (Engines.Advanced) | 19 |
| 8b | AsyncOptimizationEngine part b: FlagMigrationCandidate, FindMigrationCandidates, FlagCandidatesInProject, PropagateCancellationTokenInMethod, RemoveMigrationCandidates (Engines.Advanced) | 5 |
| **8 total** | 3 classes | **39** (8a 15, 8b 24) |
| 9 | LogicSimplificationEngine (Engines.Advanced) | 12 |
| 9 | SyntaxModernizationEngine (Engines.Advanced) | 9 |
| 9 | CodeStyleEngine (Engines.Advanced) | 8 |
| 9 | IDEStyleEngine (Engines.Advanced) | 3 |
| 9 | CodeStyleAnalysisEngine (Engines.Advanced) | 1 |
| **9 total** | 5 classes | **33** |
| **Grand total** | **64 classes** | **450** |

Class-count check: partition class rows (a split class counted once) = 8 + 8 + 4 + 12 + 12 + 12 + 3 + 5 = 64 = inventory total (27 Basic + 32 Advanced + 1 Core + 3 Common + 1 Git).

## What is broken

<!-- Audit rows, one sub-heading per plan step. The dispatcher appends each slice's rows here. Row schema: see the legend in Context. -->

### Step 2 rows

### Step 3 rows

### Step 4a rows

### Step 4b rows

### Step 5a rows

### Step 5b rows

### Step 6a rows

### Step 6b rows

### Step 7a rows

### Step 7b rows

### Step 8a rows

### Step 8b rows

### Step 9 rows

## Root cause

### Roslyn catalogue at the pin (Step 1b)

**Path legend** (everything is relative to the snapshot `src`; `*` marks a C# and VB shared export):
- `FCS` = `Features/CSharp/Portable/`
- `FCO` = `Features/Core/Portable/`
- `ACS` = `Analyzers/CSharp/CodeFixes/`
- `ACO` = `Analyzers/Core/CodeFixes/`
- `ANC` = `Analyzers/CSharp/Analyzers/`
- `ANO` = `Analyzers/Core/Analyzers/`
- `WCP` = `Workspaces/Core/Portable/`
- `WSU` = `Workspaces/SharedUtilitiesAndExtensions/`

In the path column the file is `<class>.cs` unless a file name is shown. A "what it does" cell of `=` means the constant or class name says it.

#### A. C# refactoring providers (81)

Every row is `[ExportCodeRefactoringProvider(LanguageNames.CSharp[, LanguageNames.VisualBasic], Name = PredefinedCodeRefactoringProviderNames.X), Shared]`. The names constant file is `FCO/CodeRefactorings/PredefinedCodeRefactoringProviderNames.cs`. It has 83 constants: `RenameTracking` (its provider lives in EditorFeatures, not in the snapshot) and `InvertMultiLineIf` (VB) have no export here.

Dialog column: `Y` means the provider's only action is a `CodeActionWithOptions`, so the `call-reflection` case applies. `Y(p)` means the provider offers a dialog action plus direct non-dialog actions. The dialog classes are listed after the table.

| # | const | class | dir | L | what | dlg |
|---|---|---|---|---|---|---|
| 1 | AddDebuggerDisplay | CSharpAddDebuggerDisplayCodeRefactoringProvider | FCS/AddDebuggerDisplay/ | | = | |
| 2 | AddFileBanner | CSharpAddFileBannerCodeRefactoringProvider | FCS/AddFileBanner/ | | = | |
| 3 | AddImport | CSharpAddImportCodeRefactoringProvider | FCS/AddImport/ | | add using for unresolved name | |
| 4 | AddAwait | CSharpAddAwaitCodeRefactoringProvider | FCS/CodeRefactorings/AddAwait/ | | = | |
| 5 | AddMissingImports | CSharpAddMissingImportsRefactoringProvider | FCS/CodeRefactorings/AddMissingImports/ | | add missing imports (paste) | |
| 6 | ConvertLocalFunctionToMethod | CSharpConvertLocalFunctionToMethodCodeRefactoringProvider | FCS/CodeRefactorings/ConvertLocalFunctionToMethod/ | | = | |
| 7 | EnableNullable | EnableNullableCodeRefactoringProvider | FCS/CodeRefactorings/EnableNullable/ | | enable nullable reference types (project-level change) | |
| 8 | ExtractClass | CSharpExtractClassCodeRefactoringProvider | FCS/CodeRefactorings/ExtractClass/ | | = | Y |
| 9 | InlineMethod | CSharpInlineMethodRefactoringProvider | FCS/CodeRefactorings/InlineMethod/ | | = | |
| 10 | InlineTemporary | CSharpInlineTemporaryCodeRefactoringProvider | FCS/CodeRefactorings/InlineTemporary/InlineTemporaryCodeRefactoringProvider.cs | | inline local variable | |
| 11 | MoveStaticMembers | CSharpMoveStaticMembersRefactoringProvider | FCS/CodeRefactorings/MoveStaticMembers/ | | move static members to another type | Y |
| 12 | PullMemberUp | CSharpPullMemberUpCodeRefactoringProvider | FCS/CodeRefactorings/PullMemberUp/ | | pull member to base type/interface | Y(p) |
| 13 | SyncNamespace | CSharpSyncNamespaceCodeRefactoringProvider | FCS/CodeRefactorings/SyncNamespace/ | | sync namespace with folder | |
| 14 | UseExplicitType | UseExplicitTypeCodeRefactoringProvider | FCS/CodeRefactorings/UseExplicitOrImplicitType/ | | var to explicit type | |
| 15 | UseImplicitType | UseImplicitTypeCodeRefactoringProvider | FCS/CodeRefactorings/UseExplicitOrImplicitType/ | | explicit type to var | |
| 16 | UseRecursivePatterns | UseRecursivePatternsCodeRefactoringProvider | FCS/CodeRefactorings/UseRecursivePatterns/ | | = | |
| 17 | ConvertAnonymousTypeToClass | CSharpConvertAnonymousTypeToClassCodeRefactoringProvider | FCS/ConvertAnonymousType/ | | = | |
| 18 | ConvertAnonymousTypeToTuple | CSharpConvertAnonymousTypeToTupleCodeRefactoringProvider | FCS/ConvertAnonymousType/ | | = | |
| 19 | ConvertAutoPropertyToFullProperty | CSharpConvertAutoPropertyToFullPropertyCodeRefactoringProvider | FCS/ConvertAutoPropertyToFullProperty/ | | = | |
| 20 | ConvertBetweenRegularAndVerbatimInterpolatedString | ConvertBetweenRegularAndVerbatimInterpolatedStringCodeRefactoringProvider | FCS/ConvertBetweenRegularAndVerbatimString/ | | = | |
| 21 | ConvertBetweenRegularAndVerbatimString | ConvertBetweenRegularAndVerbatimStringCodeRefactoringProvider | FCS/ConvertBetweenRegularAndVerbatimString/ | | = | |
| 22 | ConvertDirectCastToTryCast | CSharpConvertDirectCastToTryCastCodeRefactoringProvider | FCS/ConvertCast/ | | (T)x to x as T | |
| 23 | ConvertTryCastToDirectCast | CSharpConvertTryCastToDirectCastCodeRefactoringProvider | FCS/ConvertCast/ | | x as T to (T)x | |
| 24 | ConvertForEachToFor | CSharpConvertForEachToForCodeRefactoringProvider | FCS/ConvertForEachToFor/ | | = | |
| 25 | ConvertForToForEach | CSharpConvertForToForEachCodeRefactoringProvider | FCS/ConvertForToForEach/ | | = | |
| 26 | ConvertIfToSwitch | CSharpConvertIfToSwitchCodeRefactoringProvider | FCS/ConvertIfToSwitch/ | | = | |
| 27 | ConvertLinqQueryToForEach | CSharpConvertLinqQueryToForEachProvider | FCS/ConvertLinq/ | | = | |
| 28 | ConvertForEachToLinqQuery | CSharpConvertForEachToLinqQueryProvider | FCS/ConvertLinq/ConvertForEachToLinqQuery/ | | = | |
| 29 | ConvertNamespace | ConvertNamespaceCodeRefactoringProvider | FCS/ConvertNamespace/ | | block/file-scoped namespace | |
| 30 | ConvertNumericLiteral | CSharpConvertNumericLiteralCodeRefactoringProvider | FCS/ConvertNumericLiteral/ | | dec/hex/bin literal | |
| 31 | ConvertPrimaryToRegularConstructor | ConvertPrimaryToRegularConstructorCodeRefactoringProvider | FCS/ConvertPrimaryToRegularConstructor/ | | = | |
| 32 | ConvertToProgramMain | ConvertToProgramMainCodeRefactoringProvider | FCS/ConvertProgram/ | | top-level statements to Program.Main | |
| 33 | ConvertToTopLevelStatements | ConvertToTopLevelStatementsCodeRefactoringProvider | FCS/ConvertProgram/ | | = | |
| 34 | ConvertToExtension | ConvertToExtensionCodeRefactoringProvider | FCS/ConvertToExtension/ | | extension-method to extension block | |
| 35 | ConvertConcatenationToInterpolatedString | CSharpConvertConcatenationToInterpolatedStringRefactoringProvider | FCS/ConvertToInterpolatedString/ | | = | |
| 36 | ConvertPlaceholderToInterpolatedString | CSharpConvertPlaceholderToInterpolatedStringRefactoringProvider | FCS/ConvertToInterpolatedString/ | | string.Format to interpolation | |
| 37 | ConvertToRawString | ConvertStringToRawStringCodeRefactoringProvider | FCS/ConvertToRawString/ | | = | |
| 38 | ConvertToRecord | CSharpConvertToRecordRefactoringProvider | FCS/ConvertToRecord/ | | class/struct to record | |
| 39 | ConvertTupleToStruct | CSharpConvertTupleToStructCodeRefactoringProvider | FCS/ConvertTupleToStruct/ | | = (scope choice, not a dialog) | |
| 40 | GenerateConstructorFromMembers | CSharpGenerateConstructorsCodeRefactoringProvider | FCS/GenerateConstructors/ | | = | Y(p) |
| 41 | ImplementInterfaceExplicitly | CSharpImplementExplicitlyCodeRefactoringProvider | FCS/ImplementInterface/ | | = | |
| 42 | ImplementInterfaceImplicitly | CSharpImplementImplicitlyCodeRefactoringProvider | FCS/ImplementInterface/ | | = | |
| 43 | AddParameterCheck | CSharpAddParameterCheckCodeRefactoringProvider | FCS/InitializeParameter/ | | null check for parameter | |
| 44 | InitializeMemberFromParameter | CSharpInitializeMemberFromParameterCodeRefactoringProvider | FCS/InitializeParameter/ | | = | |
| 45 | InitializeMemberFromPrimaryConstructorParameter | CSharpInitializeMemberFromPrimaryConstructorParameterCodeRefactoringProvider | FCS/InitializeParameter/ | | = | |
| 46 | IntroduceParameter | CSharpIntroduceParameterCodeRefactoringProvider | FCS/IntroduceParameter/ | | expression to parameter | |
| 47 | IntroduceUsingStatement | CSharpIntroduceUsingStatementCodeRefactoringProvider | FCS/IntroduceUsingStatement/ | | = | |
| 48 | IntroduceLocalForExpression | CSharpIntroduceLocalForExpressionCodeRefactoringProvider | FCS/IntroduceVariable/ | | = | |
| 49 | InvertConditional | CSharpInvertConditionalCodeRefactoringProvider | FCS/InvertConditional/ | | = | |
| 50 | InvertIf | CSharpInvertIfCodeRefactoringProvider | FCS/InvertIf/ | | = | |
| 51 | InvertLogical | CSharpInvertLogicalCodeRefactoringProvider | FCS/InvertLogical/ | | De Morgan | |
| 52 | MakeLocalFunctionStatic | MakeLocalFunctionStaticCodeRefactoringProvider | FCS/MakeLocalFunctionStatic/ | | = | |
| 53 | MoveDeclarationNearReference | CSharpMoveDeclarationNearReferenceCodeRefactoringProvider | FCS/MoveDeclarationNearReference/ | | = | |
| 54 | NameTupleElement | CSharpNameTupleElementCodeRefactoringProvider | FCS/NameTupleElement/ | | = | |
| 55 | ReplaceConditionalWithStatements | CSharpReplaceConditionalWithStatementsCodeRefactoringProvider | FCS/ReplaceConditionalWithStatements/ | | = | |
| 56 | ReplaceDocCommentTextWithTag | CSharpReplaceDocCommentTextWithTagCodeRefactoringProvider | FCS/ReplaceDocCommentTextWithTag/ | | = | |
| 57 | ReverseForStatement | CSharpReverseForStatementCodeRefactoringProvider | FCS/ReverseForStatement/ | | = | |
| 58 | MergeConsecutiveIfStatements | CSharpMergeConsecutiveIfStatementsCodeRefactoringProvider | FCS/SplitOrMergeIfStatements/ | | = | |
| 59 | MergeNestedIfStatements | CSharpMergeNestedIfStatementsCodeRefactoringProvider | FCS/SplitOrMergeIfStatements/ | | = | |
| 60 | SplitIntoConsecutiveIfStatements | CSharpSplitIntoConsecutiveIfStatementsCodeRefactoringProvider | FCS/SplitOrMergeIfStatements/ | | = | |
| 61 | SplitIntoNestedIfStatements | CSharpSplitIntoNestedIfStatementsCodeRefactoringProvider | FCS/SplitOrMergeIfStatements/ | | = | |
| 62 | UseExpressionBodyForLambda | UseExpressionBodyForLambdaCodeRefactoringProvider | FCS/UseExpressionBodyForLambda/ | | = | |
| 63 | UseExpressionBody | UseExpressionBodyCodeRefactoringProvider | FCS/UseExpressionBody/ | | expression body vs block body | |
| 64 | UseNamedArguments | CSharpUseNamedArgumentsCodeRefactoringProvider | FCS/UseNamedArguments/ | | = | |
| 65 | Wrapping | CSharpWrappingCodeRefactoringProvider | FCS/Wrapping/ | | wrap/unwrap args, params, binary exprs | |
| 66 | AddConstructorParametersFromMembers | AddConstructorParametersFromMembersCodeRefactoringProvider | FCO/AddConstructorParametersFromMembers/ | VB | = | |
| 67 | ChangeSignature | ChangeSignatureCodeRefactoringProvider | FCO/ChangeSignature/AbstractChangeSignatureCodeRefactoringProvider.cs | VB | = | Y |
| 68 | ExtractMethod | ExtractMethodCodeRefactoringProvider | FCO/CodeRefactorings/ExtractMethod/AbstractExtractMethodCodeRefactoringProvider.cs | VB | = | |
| 69 | MoveTypeToFile | MoveTypeCodeRefactoringProvider | FCO/CodeRefactorings/MoveType/ | VB | = | |
| 70 | ConvertToInterpolatedString | ConvertRegularStringToInterpolatedStringRefactoringProvider | FCO/ConvertToInterpolatedString/ | VB | = | |
| 71 | EncapsulateField | EncapsulateFieldRefactoringProvider | FCO/EncapsulateField/ | VB | = | |
| 72 | ExtractInterface | ExtractInterfaceCodeRefactoringProvider | FCO/ExtractInterface/ | VB | = | Y |
| 73 | GenerateComparisonOperators | GenerateComparisonOperatorsCodeRefactoringProvider | FCO/GenerateComparisonOperators/ | VB | = | |
| 74 | GenerateEqualsAndGetHashCodeFromMembers | GenerateEqualsAndGetHashCodeFromMembersCodeRefactoringProvider | FCO/GenerateEqualsAndGetHashCodeFromMembers/ | VB | = | Y(p) |
| 75 | GenerateOverrides | GenerateOverridesCodeRefactoringProvider | FCO/GenerateOverrides/ | VB | = | Y |
| 76 | ImplementInterface | ImplementInterfaceCodeRefactoringProvider | FCO/ImplementInterface/ | VB | = | |
| 77 | IntroduceVariable | IntroduceVariableCodeRefactoringProvider | FCO/IntroduceVariable/ | VB | introduce local/field/constant/query variable | |
| 78 | MoveToNamespace | MoveToNamespaceCodeActionProvider | FCO/MoveToNamespace/ | | = (CS only) | Y |
| 79 | OrganizeImports | OrganizeImportsCodeRefactoringProvider | FCO/OrganizeImports/ | VB | sort + remove usings | |
| 80 | ReplaceMethodWithProperty | ReplaceMethodWithPropertyCodeRefactoringProvider | FCO/ReplaceMethodWithProperty/ | VB | = | |
| 81 | ReplacePropertyWithMethods | ReplacePropertyWithMethodsCodeRefactoringProvider | FCO/ReplacePropertyWithMethods/ | VB | = | |

Dialog-backed classes, all `: CodeActionWithOptions`:
- `ChangeSignatureCodeAction`: `FCO/ChangeSignature/ChangeSignatureCodeAction.cs:14`, via `IChangeSignatureOptionsService`.
- `ExtractClassWithDialogCodeAction`: `FCO/ExtractClass/ExtractClassWithDialogCodeAction.cs:33`, via `IExtractClassOptionsService`.
- `ExtractInterfaceCodeAction`: `FCO/ExtractInterface/ExtractInterfaceCodeAction.cs:17`, via `IExtractInterfaceOptionsService`.
- `GenerateConstructorWithDialogCodeAction`: `FCO/GenerateConstructors/AbstractGenerateConstructorsCodeRefactoringProvider.GenerateConstructorWithDialogCodeAction.cs:29`, via `IPickMembersService`.
- `GenerateEqualsAndHashWithDialogCodeAction`: `FCO/GenerateEqualsAndGetHashCodeFromMembers/GenerateEqualsAndHashWithDialogCodeAction.cs:29`.
- `GenerateOverridesWithDialogCodeAction`: `FCO/GenerateOverrides/GenerateOverridesWithDialogCodeAction.cs:28`, via `IPickMembersService`.
- `MoveStaticMembersWithDialogCodeAction`: `FCO/MoveStaticMembers/MoveStaticMembersWithDialogCodeAction.cs:29`, via `IMoveStaticMembersOptionsService`.
- `MoveToNamespaceCodeAction`: `FCO/MoveToNamespace/MoveToNamespaceCodeAction.cs:20`, via `IMoveToNamespaceOptionsService`.
- `PullMemberUpWithDialogCodeAction`: `FCO/PullMemberUp/Dialog/PullMemberUpWithDialogCodeAction.cs:21`, via `IPullMemberUpOptionsService`.
- One code fix, `GenerateTypeCodeActionWithOption` at `FCO/GenerateType/AbstractGenerateTypeService.CodeAction.cs:82`, is also a `CodeActionWithOptions`. It uses `IGenerateTypeOptionsService` (row 158 in table B).

`CodeActionWithOptions` itself is public (`WCP/CodeActions/CodeActionWithOptions.cs:19`). There are no other subclasses outside test folders.

#### B. C# code fix providers (169)

Rows 1-140 come from `ACS`, 141-154 from `ACO`, and 155-169 from Features. The "what it fixes" column is the `PredefinedCodeFixProviderNames` constant (`Analyzers/Core/CodeFixes/PredefinedCodeFixProviderNames.cs`), plus the ids. The ids column has these notes:
- `(base)` means the concrete class does not declare `FixableDiagnosticIds`. I took the id from its abstract base (an `Analyzers/Core/CodeFixes/.../Abstract*.cs`) or from the analyzer, so treat it as inferred.
- `(ctor arg)` means the id is passed to the base constructor.
- `IDEnnnn` was resolved from `IDEDiagnosticIds.cs`.

| # | class | dir | FixableDiagnosticIds | name constant |
|---|---|---|---|---|
| 1 | CSharpAddOrRemoveAccessibilityModifiersCodeFixProvider | ACS/AddAccessibilityModifiers/CSharpAddAccessibilityModifiersCodeFixProvider.cs | (base) IDE0040 | AddOrRemoveAccessibilityModifiers |
| 2 | CSharpAddAnonymousTypeMemberNameCodeFixProvider | ACS/AddAnonymousTypeMemberName/ | CS0746 | AddAnonymousTypeMemberName |
| 3 | CSharpAddBracesCodeFixProvider | ACS/AddBraces/ | IDE0011 | AddBraces |
| 4 | CSharpAddExplicitCastCodeFixProvider | ACS/AddExplicitCast/ | CS0266, CS1503 | AddExplicitCast |
| 5 | AddInheritdocCodeFixProvider | ACS/AddInheritdoc/ | CS1591 | AddInheritdoc |
| 6 | CSharpAddObsoleteAttributeCodeFixProvider | ACS/AddObsoleteAttribute/ | CS0612, CS0618, CS0672, CS1062, CS1064 | AddObsoleteAttribute |
| 7 | CSharpAddParameterCodeFixProvider | ACS/AddParameter/ | CS1501, CS1503, CS1660, CS1729, CS1739 | AddParameter |
| 8 | CSharpAliasAmbiguousTypeCodeFixProvider | ACS/AliasAmbiguousType/ | CS0104 | AliasAmbiguousType |
| 9 | AssignOutParametersAboveReturnCodeFixProvider | ACS/AssignOutParameters/ | (base) CS0177 | AssignOutParametersAboveReturn |
| 10 | AssignOutParametersAtStartCodeFixProvider | ACS/AssignOutParameters/ | (base) CS0177 | AssignOutParametersAtStart |
| 11 | CSharpAddParenthesesAroundConditionalExpressionInInterpolatedStringCodeFixProvider | ACS/ConditionalExpressionInStringInterpolation/ | CS8361 | AddParenthesesAroundConditionalExpressionInInterpolatedString |
| 12 | CSharpResolveConflictMarkerCodeFixProvider | ACS/ConflictMarkerResolution/ | CS8300 (ctor arg) | ConflictMarkerResolution |
| 13 | ConvertNamespaceCodeFixProvider | ACS/ConvertNamespace/ | IDE0160, IDE0161 | ConvertNamespace |
| 14 | ConvertSwitchStatementToExpressionCodeFixProvider | ACS/ConvertSwitchStatementToExpression/ | IDE0066 | ConvertSwitchStatementToExpression |
| 15 | CSharpConvertToAsyncMethodCodeFixProvider | ACS/ConvertToAsync/ | CS4008 | ConvertToAsync |
| 16 | CSharpConvertToRecordCodeFixProvider | ACS/ConvertToRecord/ | CS8865 | ConvertToRecord |
| 17 | CSharpConvertTypeOfToNameOfCodeFixProvider | ACS/ConvertTypeOfToNameOf/ | (base) IDE0082 | ConvertTypeOfToNameOf |
| 18 | CSharpDisambiguateSameVariableCodeFixProvider | ACS/DisambiguateSameVariable/ | CS1717, CS1718 | DisambiguateSameVariable |
| 19 | CSharpAddDocCommentNodesCodeFixProvider | ACS/DocumentationComments/ | CS1573 | AddDocCommentNodes |
| 20 | CSharpRemoveDocCommentNodeCodeFixProvider | ACS/DocumentationComments/ | CS1571, CS1572, CS1710 | RemoveDocCommentNode |
| 21 | CSharpFileHeaderCodeFixProvider | ACS/FileHeaders/ | (base) IDE0073 | FileHeader |
| 22 | CSharpFixIncorrectConstraintCodeFixProvider | ACS/FixIncorrectConstraint/ | CS9010, CS9011 | FixIncorrectConstraint |
| 23 | CSharpFixReturnTypeCodeFixProvider | ACS/FixReturnType/ | CS0127, CS1997, CS0201 | FixReturnType |
| 24 | CSharpForEachCastCodeFixProvider | ACS/ForEachCast/ | (base) IDE0220 | ForEachCast |
| 25 | CSharpFormattingCodeFixProvider | ACS/Formatting/ | (base) FormattingDiagnosticId (IDE0055, not re-read) | FixFormatting |
| 26 | GenerateConstructorCodeFixProvider | ACS/GenerateConstructor/ | GenerateConstructorDiagnosticIds.AllDiagnosticIds | GenerateConstructor |
| 27 | CSharpGenerateDefaultConstructorsCodeFixProvider | ACS/GenerateDefaultConstructors/ | CS1729, CS7036, CS8983 | GenerateDefaultConstructors |
| 28 | GenerateEnumMemberCodeFixProvider | ACS/GenerateEnumMember/ | CS0117, CS1061 | GenerateEnumMember |
| 29 | GenerateConversionCodeFixProvider | ACS/GenerateMethod/ | CS0029, CS0030 | GenerateConversion |
| 30 | GenerateDeconstructMethodCodeFixProvider | ACS/GenerateMethod/ | CS8129 | GenerateDeconstructMethod |
| 31 | GenerateMethodCodeFixProvider | ACS/GenerateMethod/ | GenerateMethodDiagnosticIds.FixableDiagnosticIds = CS0103, CS0117, CS0118, CS0122, CS0305, CS0308, CS0539, CS1061, CS1501, CS1503, CS1660, CS1739, CS7036, CS1955, CS0123 | GenerateMethod |
| 32 | CSharpGenerateVariableCodeFixProvider | ACS/GenerateVariable/ | CS1061, CS0103, CS0117, CS0539, CS0246, CS0120, CS0118 | GenerateVariable |
| 33 | CSharpHiddenExplicitCastCodeFixProvider | ACS/HiddenExplicitCast/ | IDE0221 | HiddenExplicitCast |
| 34 | HideBaseCodeFixProvider | ACS/HideBase/ | CS0108 | AddNew |
| 35 | CSharpImplementAbstractClassCodeFixProvider | ACS/ImplementAbstractClass/ | CS0534 (ctor arg) | ImplementAbstractClass |
| 36 | CSharpImplementInterfaceCodeFixProvider | ACS/ImplementInterface/ | CS0535, CS0737, CS0738 | ImplementInterface |
| 37 | CSharpInlineDeclarationCodeFixProvider | ACS/InlineDeclaration/ | IDE0018 | InlineDeclaration |
| 38 | InvokeDelegateWithConditionalAccessCodeFixProvider | ACS/InvokeDelegateWithConditionalAccess/ | IDE1005 | InvokeDelegateWithConditionalAccess |
| 39 | CSharpAddYieldCodeFixProvider | ACS/Iterator/ | CS0029, CS0266 | ChangeToYield |
| 40 | CSharpChangeToIEnumerableCodeFixProvider | ACS/Iterator/ | CS1624 | ChangeReturnType |
| 41 | CSharpMakeAnonymousFunctionStaticCodeFixProvider | ACS/MakeAnonymousFunctionStatic/ | IDE0320 | MakeAnonymousFunctionStatic |
| 42 | CSharpMakeFieldReadonlyCodeFixProvider | ACS/MakeFieldReadonly/ | (base) IDE0044 | MakeFieldReadonly |
| 43 | MakeLocalFunctionStaticCodeFixProvider | ACS/MakeLocalFunctionStatic/ | IDE0062 | MakeLocalFunctionStatic |
| 44 | PassInCapturedVariablesAsArgumentsCodeFixProvider | ACS/MakeLocalFunctionStatic/ | CS8421 | PassInCapturedVariables |
| 45 | CSharpMakeMemberRequiredCodeFixProvider | ACS/MakeMemberRequired/ | CS8618 | MakeMemberRequired |
| 46 | CSharpMakeMemberStaticCodeFixProvider | ACS/MakeMemberStatic/ | CS0708 | MakeMemberStatic |
| 47 | CSharpMakeMethodAsynchronousCodeFixProvider | ACS/MakeMethodAsynchronous/ | CS4032, CS4033, CS4034, CS0246 | AddAsync |
| 48 | CSharpMakeMethodSynchronousCodeFixProvider | ACS/MakeMethodSynchronous/ | IDE0390, IDE0391 | MakeMethodSynchronous |
| 49 | MakeRefStructCodeFixProvider | ACS/MakeRefStruct/ | CS8345 | MakeRefStruct |
| 50 | CSharpMakeStatementAsynchronousCodeFixProvider | ACS/MakeStatementAsynchronous/ | CS8414, CS8418 | MakeStatementAsynchronous |
| 51 | CSharpMakeStructFieldsWritableCodeFixProvider | ACS/MakeStructFieldsWritable/ | const MakeStructFieldsWritable (IDE0064 per analyzer) | MakeStructFieldsWritable |
| 52 | CSharpMakeStructMemberReadOnlyCodeFixProvider | ACS/MakeStructMemberReadOnly/ | IDE0251 | MakeStructMemberReadOnly |
| 53 | CSharpMakeStructReadOnlyCodeFixProvider | ACS/MakeStructReadOnly/ | IDE0250 | MakeStructReadOnly |
| 54 | CSharpMakeTypeAbstractCodeFixProvider | ACS/MakeTypeAbstract/ | CS0513 | MakeTypeAbstract |
| 55 | CSharpMakeTypePartialCodeFixProvider | ACS/MakeTypePartial/ | CS0260 | MakeTypePartial |
| 56 | CSharpChangeNamespaceToMatchFolderCodeFixProvider | ACS/MatchFolderAndNamespace/ | (base) IDE0130 | ChangeNamespaceToMatchFolder |
| 57 | MisplacedUsingDirectivesCodeFixProvider | ACS/MisplacedUsingDirectives/ | IDE0065 | MoveMisplacedUsingDirectives |
| 58 | ArrowExpressionClausePlacementCodeFixProvider | ACS/NewLines/ArrowExpressionClausePlacement/ | IDE2006 | ArrowExpressionClausePlacement |
| 59 | ConditionalExpressionPlacementCodeFixProvider | ACS/NewLines/ConditionalExpressionPlacement/ | IDE2005 | ConditionalExpressionPlacement |
| 60 | ConsecutiveBracePlacementCodeFixProvider | ACS/NewLines/ConsecutiveBracePlacement/ | IDE2002 | ConsecutiveBracePlacement |
| 61 | ConstructorInitializerPlacementCodeFixProvider | ACS/NewLines/ConstructorInitializerPlacement/ | IDE2004 | ConstructorInitializerPlacement |
| 62 | EmbeddedStatementPlacementCodeFixProvider | ACS/NewLines/EmbeddedStatementPlacement/ | IDE2001 | EmbeddedStatementPlacement |
| 63 | CSharpDeclareAsNullableCodeFixProvider | ACS/Nullable/ | CS8603, CS8600, CS8625, CS8618 | DeclareAsNullable |
| 64 | CSharpOrderModifiersCodeFixProvider | ACS/OrderModifiers/ | (base) IDE0036 + CS0267 (FixableCompilerErrorIds) | OrderModifiers |
| 65 | CSharpPopulateSwitchExpressionCodeFixProvider | ACS/PopulateSwitch/ | (base ctor arg, not read; IDE0072 per analyzer) | PopulateSwitchExpression |
| 66 | CSharpPopulateSwitchStatementCodeFixProvider | ACS/PopulateSwitch/ | (base ctor arg, not read; IDE0010 per analyzer) | PopulateSwitch |
| 67 | CSharpQualifyMemberAccessCodeFixProvider | ACS/QualifyMemberAccess/ | (base) IDE0009 | QualifyMemberAccess |
| 68 | CSharpRemoveAsyncModifierCodeFixProvider | ACS/RemoveAsyncModifier/ | IDE0390, IDE0391 | RemoveAsyncModifier |
| 69 | CSharpRemoveConfusingSuppressionCodeFixProvider | ACS/RemoveConfusingSuppression/ | IDE0080 | RemoveConfusingSuppression |
| 70 | RemoveInKeywordCodeFixProvider | ACS/RemoveInKeyword/ | CS1615 | RemoveIn |
| 71 | RemoveNewModifierCodeFixProvider | ACS/RemoveNewModifier/ | CS0109 | RemoveNew |
| 72 | CSharpRemoveUnnecessaryUnsafeModifierCodeFixProvider | ACS/RemoveUnneccessaryUnsafeModifier/ (sic, double c) | const RemoveUnnecessaryUnsafeModifier (IDE0380 per analyzer) | RemoveUnnecessaryUnsafeModifier |
| 73 | CSharpRemoveUnnecessaryCastCodeFixProvider | ACS/RemoveUnnecessaryCast/ | IDE0004 | RemoveUnnecessaryCast |
| 74 | CSharpRemoveUnnecessaryDiscardDesignationCodeFixProvider | ACS/RemoveUnnecessaryDiscardDesignation/ | IDE0110 | RemoveUnnecessaryDiscardDesignation |
| 75 | CSharpRemoveUnnecessaryImportsCodeFixProvider | ACS/RemoveUnnecessaryImports/ | (base) RemoveUnnecessaryImportsConstants.DiagnosticFixableId | RemoveUnnecessaryImports |
| 76 | CSharpRemoveUnnecessaryLambdaExpressionCodeFixProvider | ACS/RemoveUnnecessaryLambdaExpression/ | IDE0200 | RemoveUnnecessaryLambdaExpression |
| 77 | CSharpRemoveUnnecessaryNullableDirectiveCodeFixProvider | ACS/RemoveUnnecessaryNullableDirective/ | IDE0240, IDE0241 | RemoveUnnecessaryNullableDirective |
| 78 | CSharpRemoveUnnecessaryParenthesesCodeFixProvider | ACS/RemoveUnnecessaryParentheses/ | (base) IDE0047 | RemoveUnnecessaryParentheses |
| 79 | CSharpRemoveUnnecessaryNullableWarningSuppressionsCodeFixProvider | ACS/RemoveUnnecessarySuppressions/ | const RemoveUnnecessaryNullableWarningSuppression (IDE0370 per analyzer) | RemoveUnnecessaryNullableWarningSuppressions |
| 80 | CSharpRemoveUnreachableCodeCodeFixProvider | ACS/RemoveUnreachableCode/ | IDE0035 | RemoveUnreachableCode |
| 81 | CSharpRemoveUnusedLocalFunctionCodeFixProvider | ACS/RemoveUnusedLocalFunction/ | CS8321 | RemoveUnusedLocalFunction |
| 82 | CSharpRemoveUnusedMembersCodeFixProvider | ACS/RemoveUnusedMembers/ | (base) IDE0051 | RemoveUnusedMembers |
| 83 | CSharpRemoveUnusedValuesCodeFixProvider | ACS/RemoveUnusedParametersAndValues/ | (base) IDE0058, IDE0059 | RemoveUnusedValues |
| 84 | CSharpReplaceDefaultLiteralCodeFixProvider | ACS/ReplaceDefaultLiteral/ | CS8313, CS8505 | ReplaceDefaultLiteral |
| 85 | CSharpSimplifyInterpolationCodeFixProvider | ACS/SimplifyInterpolation/ | (base) IDE0071 | SimplifyInterpolation |
| 86 | CSharpSimplifyLinqTypeCheckAndCastCodeFixProvider | ACS/SimplifyLinqExpression/ | IDE0121 | SimplifyLinqTypeCheckAndCast |
| 87 | CSharpSimplifyPropertyAccessorCodeFixProvider | ACS/SimplifyPropertyAccessor/ | IDE0360 | SimplifyPropertyAccessor |
| 88 | CSharpSimplifyPropertyPatternCodeFixProvider | ACS/SimplifyPropertyPattern/ | IDE0170 | SimplifyPropertyPattern |
| 89 | CSharpTransposeRecordKeywordCodeFixProvider | ACS/TransposeRecordKeyword/ | CS9012 | TransposeRecordKeyword |
| 90 | CSharpUnsealClassCodeFixProvider | ACS/UnsealClass/ | CS0509 | UnsealClass |
| 91 | CSharpUpdateProjectToAllowUnsafeCodeFixProvider | ACS/UpdateProjectToAllowUnsafe/ | CS0227 (project-file change) | UpdateProjectToAllowUnsafe |
| 92 | CSharpUpgradeProjectCodeFixProvider | ACS/UpgradeProject/ | CS8022, CS8023, CS8024, CS8025, CS8026, CS8059, CS8107, CS8302, ... (longer language-version list, tail not read; project-file change) | UpgradeProject |
| 93 | CSharpUseAutoPropertyCodeFixProvider | ACS/UseAutoProperty/ | (base) IDE0032 | UseAutoProperty |
| 94 | CSharpUseCoalesceExpressionForIfNullStatementCheckCodeFixProvider | ACS/UseCoalesceExpression/ | (base) IDE0270 | UseCoalesceExpressionForIfNullStatementCheck |
| 95 | CSharpUseCollectionExpressionForArrayCodeFixProvider | ACS/UseCollectionExpression/ | IDE0300 | UseCollectionExpressionForArray |
| 96 | CSharpUseCollectionExpressionForBuilderCodeFixProvider | ACS/UseCollectionExpression/ | IDE0304 | UseCollectionExpressionForBuilder |
| 97 | CSharpUseCollectionExpressionForCreateCodeFixProvider | ACS/UseCollectionExpression/ | IDE0303 | UseCollectionExpressionForCreate |
| 98 | CSharpUseCollectionExpressionForEmptyCodeFixProvider | ACS/UseCollectionExpression/ | IDE0301 | UseCollectionExpressionForEmpty |
| 99 | CSharpUseCollectionExpressionForFluentCodeFixProvider | ACS/UseCollectionExpression/ | IDE0305 | UseCollectionExpressionForFluent |
| 100 | CSharpUseCollectionExpressionForNewCodeFixProvider | ACS/UseCollectionExpression/ | IDE0306 | UseCollectionExpressionForNew |
| 101 | CSharpUseCollectionExpressionForStackAllocCodeFixProvider | ACS/UseCollectionExpression/ | IDE0302 | UseCollectionExpressionForStackAlloc |
| 102 | CSharpUseCollectionInitializerCodeFixProvider | ACS/UseCollectionInitializer/ | (base) IDE0028 | UseCollectionInitializer |
| 103 | CSharpUseCompoundAssignmentCodeFixProvider | ACS/UseCompoundAssignment/ | (base) IDE0054 | UseCompoundAssignment |
| 104 | CSharpUseCompoundCoalesceAssignmentCodeFixProvider | ACS/UseCompoundAssignment/ | IDE0074 | UseCompoundCoalesceAssignment |
| 105 | CSharpUseConditionalExpressionForAssignmentCodeFixProvider | ACS/UseConditionalExpression/ | (base, not read; IDE0045 per analyzer) | UseConditionalExpressionForAssignment |
| 106 | CSharpUseConditionalExpressionForReturnCodeFixProvider | ACS/UseConditionalExpression/ | (base, not read; IDE0046 per analyzer) | UseConditionalExpressionForReturn |
| 107 | CSharpUseDeconstructionCodeFixProvider | ACS/UseDeconstruction/ | IDE0042 | UseDeconstruction |
| 108 | CSharpUseDefaultLiteralCodeFixProvider | ACS/UseDefaultLiteral/ | IDE0034 | UseDefaultLiteral |
| 109 | CSharpUseExplicitArrayInExpressionTreeCodeFixProvider | ACS/UseExplicitArrayInExpressionTree/ | CS9226 | UseExplicitArrayInExpressionTree |
| 110 | UseExplicitTypeForConstCodeFixProvider | ACS/UseExplicitTypeForConst/ | CS0822 | UseExplicitTypeForConst |
| 111 | UseExpressionBodyForLambdaCodeFixProvider | ACS/UseExpressionBodyForLambda/ | IDE0053 | UseExpressionBodyForLambda |
| 112 | UseExpressionBodyCodeFixProvider | ACS/UseExpressionBody/ | `s_helpers.SelectAsArray(h => h.DiagnosticId)` = IDE0021-IDE0027, IDE0061 | UseExpressionBody |
| 113 | CSharpUseImplicitObjectCreationCodeFixProvider | ACS/UseImplicitObjectCreation/ | IDE0090 | UseImplicitObjectCreation |
| 114 | UseExplicitTypeCodeFixProvider | ACS/UseImplicitOrExplicitType/ | IDE0008 | UseExplicitType |
| 115 | UseImplicitTypeCodeFixProvider | ACS/UseImplicitOrExplicitType/ | IDE0007 | UseImplicitType |
| 116 | CSharpUseImplicitlyTypedLambdaExpressionCodeFixProvider | ACS/UseImplicitlyTypedLambdaExpression/CSharpUseImplicitObjectCreationCodeFixProvider.cs | IDE0350 | UseImplicitlyTypedLambdaExpression |
| 117 | CSharpUseIndexOperatorCodeFixProvider | ACS/UseIndexOrRangeOperator/ | IDE0056 | UseIndexOperator |
| 118 | CSharpUseRangeOperatorCodeFixProvider | ACS/UseIndexOrRangeOperator/ | IDE0057 | UseRangeOperator |
| 119 | CSharpUseInferredMemberNameCodeFixProvider | ACS/UseInferredMemberName/ | (base) IDE0037 | UseInferredMemberName |
| 120 | CSharpUseInterpolatedVerbatimStringCodeFixProvider | ACS/UseInterpolatedVerbatimString/ | CS8401 | UseInterpolatedVerbatimString |
| 121 | CSharpUseIsNullCheckForCastAndEqualityOperatorCodeFixProvider | ACS/UseIsNullCheck/ | IDE0041 | UseIsNullCheckForCastAndEqualityOperator |
| 122 | CSharpUseIsNullCheckForReferenceEqualsCodeFixProvider | ACS/UseIsNullCheck/ | (base) IDE0041 | UseIsNullCheckForReferenceEquals |
| 123 | CSharpUseNullCheckOverTypeCheckCodeFixProvider | ACS/UseIsNullCheck/ | IDE0150 | UseNullCheckOverTypeCheck |
| 124 | CSharpUseLabeledJumpStatementsCodeFixProvider | ACS/UseLabeledJumpStatements/ | IDE0410 | UseLabeledJumpStatements |
| 125 | CSharpUseLocalFunctionCodeFixProvider | ACS/UseLocalFunction/ | IDE0039 | UseLocalFunction |
| 126 | CSharpUseNameofInAttributeCodeFixProvider | ACS/UseNameofInAttribute/ | IDE0280 | UseNameofInAttribute |
| 127 | CSharpUseNullPropagationCodeFixProvider | ACS/UseNullPropagation/ | (base) IDE0031 | UseNullPropagation |
| 128 | CSharpUseObjectInitializerCodeFixProvider | ACS/UseObjectInitializer/ | (base) IDE0017 | UseObjectInitializer |
| 129 | CSharpUsePatternCombinatorsCodeFixProvider | ACS/UsePatternCombinators/ | IDE0078 | UsePatternCombinators |
| 130 | CSharpAsAndMemberAccessCodeFixProvider | ACS/UsePatternMatching/ | IDE0260 | UsePatternMatchingAsAndMemberAccess |
| 131 | CSharpAsAndNullCheckCodeFixProvider | ACS/UsePatternMatching/ | IDE0019 | UsePatternMatchingAsAndNullCheck |
| 132 | CSharpIsAndCastCheckCodeFixProvider | ACS/UsePatternMatching/ | IDE0020 | UsePatternMatchingIsAndCastCheck |
| 133 | CSharpUseNotPatternCodeFixProvider | ACS/UsePatternMatching/ | IDE0083 | UseNotPattern |
| 134 | CSharpUsePrimaryConstructorCodeFixProvider | ACS/UsePrimaryConstructor/ | IDE0290 | UsePrimaryConstructor |
| 135 | UseSimpleUsingStatementCodeFixProvider | ACS/UseSimpleUsingStatement/ | IDE0063 | UseSimpleUsingStatement |
| 136 | CSharpUseSystemThreadingLockCodeFixProvider | ACS/UseSystemThreadingLock/ | IDE0330 | UseSystemThreadingLock |
| 137 | UseThrowExpressionCodeFixProvider | ACS/UseThrowExpression/ | IDE0016 | UseThrowExpression |
| 138 | CSharpUseTupleSwapCodeFixProvider | ACS/UseTupleSwap/ | IDE0180 | UseTupleSwap |
| 139 | CSharpUseUnboundGenericTypeInNameOfCodeFixProvider | ACS/UseUnboundGenericTypeInNameOf/ | IDE0340 | UseUnboundGenericTypeInNameOf |
| 140 | UseUtf8StringLiteralCodeFixProvider | ACS/UseUtf8StringLiteral/ | IDE0230 | UseUtf8StringLiteral |
| 141 | AddRequiredParenthesesCodeFixProvider* | ACO/AddRequiredParentheses/ | IDE0048 | AddRequiredParentheses |
| 142 | NamingStyleCodeFixProvider* | ACO/NamingStyle/ | IDE1006 (const NamingRuleId) | ApplyNamingStyle |
| 143 | ConsecutiveStatementPlacementCodeFixProvider* | ACO/NewLines/ConsecutiveStatementPlacement/ | IDE2003 | ConsecutiveStatementPlacement |
| 144 | MultipleBlankLinesCodeFixProvider* | ACO/NewLines/MultipleBlankLines/AbstractMultipleBlankLinesCodeFixProvider.cs | IDE2000 | RemoveBlankLines |
| 145 | RemoveRedundantEqualityCodeFixProvider* | ACO/RemoveRedundantEquality/ | IDE0100 | RemoveRedundantEquality |
| 146 | RemoveUnnecessaryAttributeSuppressionsCodeFixProvider* | ACO/RemoveUnnecessarySuppressions/ | IDE0076 | RemoveUnnecessaryAttributeSuppressions |
| 147 | RemoveUnnecessaryInlineSuppressionsCodeFixProvider* | ACO/RemoveUnnecessarySuppressions/RemoveUnnecessaryPragmaSuppressionsCodeFixProvider.cs | IDE0079 | RemoveUnnecessaryPragmaSuppressions |
| 148 | SimplifyConditionalCodeFixProvider* | ACO/SimplifyBooleanExpression/ | IDE0075 | SimplifyConditionalExpression |
| 149 | SimplifyLinqExpressionCodeFixProvider* | ACO/SimplifyLinqExpression/ | IDE0120 | SimplifyLinqExpression |
| 150 | UpdateLegacySuppressionsCodeFixProvider* | ACO/UpdateLegacySuppressions/ | IDE0077 | UpdateLegacySuppressions |
| 151 | UseCoalesceExpressionForNullableTernaryConditionalCheckCodeFixProvider* | ACO/UseCoalesceExpression/ | IDE0030 | UseCoalesceExpressionForNullableTernaryConditionalCheck |
| 152 | UseCoalesceExpressionForTernaryConditionalCheckCodeFixProvider* | ACO/UseCoalesceExpression/ | IDE0029 | UseCoalesceExpressionForTernaryConditionalCheck |
| 153 | UseExplicitTupleNameCodeFixProvider* | ACO/UseExplicitTupleName/ | IDE0033 | UseExplicitTupleName |
| 154 | UseSystemHashCodeCodeFixProvider* | ACO/UseSystemHashCode/ | const UseSystemHashCode (IDE0070) | UseSystemHashCode |
| 155 | CSharpAddImportCodeFixProvider | FCS/AddImport/ | `=> AddImportDiagnosticIds.FixableDiagnosticIds` (compiler-error list: CS0103, CS0117, ...); also a public static field with the same list | AddImport |
| 156 | CSharpAddMissingReferenceCodeFixProvider | FCS/AddMissingReference/ | CS0012 (project reference change) | AddMissingReference |
| 157 | CSharpAddSpecificPackageCodeFixProvider | FCS/AddPackage/ | CS8179 (package installer service, not a pure document diff; hypothesis from class name) | AddPackage |
| 158 | GenerateTypeCodeFixProvider | FCS/CodeFixes/GenerateType/ | CS0103, CS0117, CS0234, CS0246, CS0305, CS0308, CS0426, CS0616, CS1574, IDE1007 | GenerateType. **Dialog-backed**: `GenerateTypeCodeActionWithOption : CodeActionWithOptions` |
| 159 | ConvertToProgramMainCodeFixProvider | FCS/ConvertProgram/ | IDE0211 | ConvertToProgramMain |
| 160 | ConvertToTopLevelStatementsCodeFixProvider | FCS/ConvertProgram/ | IDE0210 | ConvertToTopLevelStatements |
| 161 | CSharpImplementNotImplementedExceptionFixProvider | FCS/Copilot/ | IDE3000 (Copilot-backed) | CopilotImplementNotImplementedException |
| 162 | CSharpJsonDetectionCodeFixProvider | FCS/EmbeddedLanguages/ | not shown (base `AbstractJsonDetectionCodeFixProvider`; analyzer id JSON002) | JsonDetection |
| 163 | CSharpFullyQualifyCodeFixProvider | FCS/FullyQualify/ | CS0103, CS0104, CS0246, CS0305, CS0308, CS1574, IDE1007 | FullyQualify |
| 164 | CSharpRemoveUnusedVariableCodeFixProvider | FCS/RemoveUnusedVariable/ | CS0168, CS0219 | RemoveUnusedVariable |
| 165 | CSharpSimplifyThisOrMeCodeFixProvider | FCS/SimplifyThisOrMe/ | not shown (base `AbstractSimplifyThisOrMeCodeFixProvider`) | SimplifyThisOrMe |
| 166 | SimplifyTypeNamesCodeFixProvider | FCS/SimplifyTypeNames/ | not shown (base `AbstractSimplifyTypeNamesCodeFixProvider`) | SimplifyNames |
| 167 | CSharpSpellCheckCodeFixProvider | FCS/SpellCheck/CSharpSpellcheckCodeFixProvider.cs | `GetFixableDiagnosticIds()`: AddImport ids + GenerateMethod ids minus CS0539 + CS0426 + more (tail not read) | SpellCheck |
| 168 | CSharpIsAndCastCheckWithoutNameCodeFixProvider | FCS/UsePatternMatching/ | IDE0038 | UsePatternMatchingIsAndCastCheckWithoutName |
| 169 | PreferFrameworkTypeCodeFixProvider* | FCO/PreferFrameworkType/ | IDE0049 | PreferFrameworkType |

The only dialog-backed code fix is row 158. Rows 91, 92, 156 and 157 change project or package state rather than one document. I read that from the class names and ids, so it is a hypothesis.

#### C. IDE analyzers (`[DiagnosticAnalyzer]`)

There are 121 attributes in 120 files:
- `ANC` (Analyzers/CSharp/Analyzers) has 109 attributes in 108 files. All are `LanguageNames.CSharp` only.
- `ANO` (Analyzers/Core/Analyzers) has 2, both `LanguageNames.CSharp, LanguageNames.VisualBasic`: rows 110 and 111.
- Features has 10, all under `FCS`. There are none in `FCO`.
- `ANC` row 39 and row 40 share one file (`CSharpMakeMethodSynchronousDiagnosticAnalyzer.cs`).

A `~` after an id means it was taken from the same-named `Analyzers/Core/Analyzers/<folder>` base or the id list, not from the class's own file. Where a folder carries several ids, the per-class assignment is partly inferred from the class and `IDEDiagnosticIds.cs` names. The file is `<class>.cs` unless shown.

| # | IDE id | class | dir (ANC unless noted) | flags |
|---|---|---|---|---|
| 1 | IDE0040 ~ | CSharpAddOrRemoveAccessibilityModifiersDiagnosticAnalyzer | AddAccessibilityModifiers/CSharpAddAccessibilityModifiersDiagnosticAnalyzer.cs | missing/redundant accessibility modifiers |
| 2 | IDE0011 | CSharpAddBracesDiagnosticAnalyzer | AddBraces/ | missing braces |
| 3 | IDE0048 ~ | CSharpAddRequiredExpressionParenthesesDiagnosticAnalyzer | AddRequiredParentheses/ | clarifying parentheses (expressions) |
| 4 | IDE0048 ~ | CSharpAddRequiredPatternParenthesesDiagnosticAnalyzer | AddRequiredParentheses/ | clarifying parentheses (patterns) |
| 5 | IDE0160 | ConvertToBlockScopedNamespaceDiagnosticAnalyzer | ConvertNamespace/ | prefer block-scoped namespace |
| 6 | IDE0161 | ConvertToFileScopedNamespaceDiagnosticAnalyzer | ConvertNamespace/ | prefer file-scoped namespace |
| 7 | IDE0211 | ConvertToProgramMainDiagnosticAnalyzer | ConvertProgram/ | prefer Program.Main |
| 8 | IDE0210 | ConvertToTopLevelStatementsDiagnosticAnalyzer | ConvertProgram/ | prefer top-level statements |
| 9 | IDE0066 | ConvertSwitchStatementToExpressionDiagnosticAnalyzer | ConvertSwitchStatementToExpression/ | switch statement to expression |
| 10 | IDE0082 ~ | CSharpConvertTypeOfToNameOfDiagnosticAnalyzer | ConvertTypeofToNameof/ | typeof(T).Name to nameof |
| 11 | IDE0073 ~ | CSharpFileHeaderDiagnosticAnalyzer | FileHeaders/ | file header mismatch |
| 12 | IDE0220 ~ | CSharpForEachCastDiagnosticAnalyzer | ForEachCast/ | foreach explicit cast |
| 13 | IDE0055 ~ (FormattingDiagnosticId) | CSharpFormattingAnalyzer | Formatting/ | formatting violations |
| 14 | IDE0221 | CSharpHiddenExplicitCastDiagnosticAnalyzer | HiddenExplicitCast/ | hidden explicit cast (hidden severity) |
| 15 | IDE0018 | CSharpInlineDeclarationDiagnosticAnalyzer | InlineDeclaration/ | inline out/pattern variable declaration |
| 16 | IDE1005 | InvokeDelegateWithConditionalAccessAnalyzer | InvokeDelegateWithConditionalAccess/ | use `?.Invoke` |
| 17 | IDE0320 | MakeAnonymousFunctionStaticDiagnosticAnalyzer | MakeAnonymousFunctionStatic/ | anonymous function can be static |
| 18 | IDE0044 ~ | CSharpMakeFieldReadonlyDiagnosticAnalyzer | MakeFieldReadonly/ | field can be readonly |
| 19 | IDE0062 | MakeLocalFunctionStaticDiagnosticAnalyzer | MakeLocalFunctionStatic/ | local function can be static |
| 20 | IDE0064 | CSharpMakeStructFieldsWritableDiagnosticAnalyzer | MakeStructFieldsWritable/ | struct fields should be writable |
| 21 | IDE0251 | CSharpMakeStructMemberReadOnlyDiagnosticAnalyzer | MakeStructMemberReadOnly/CSharpMakeStructMemberReadOnlyAnalyzer.cs | struct member can be readonly |
| 22 | IDE0250 | CSharpMakeStructReadOnlyDiagnosticAnalyzer | MakeStructReadOnly/ | struct can be readonly |
| 23 | IDE0130 ~ | CSharpMatchFolderAndNamespaceDiagnosticAnalyzer | MatchFolderAndNamespace/ | namespace does not match folder |
| 24 | IDE0065 | MisplacedUsingDirectivesDiagnosticAnalyzer | MisplacedUsingDirectives/ | using placement |
| 25 | IDE1006 ~ | CSharpNamingStyleDiagnosticAnalyzer | NamingStyle/ | naming rule violations |
| 26 | IDE2006 | ArrowExpressionClausePlacementDiagnosticAnalyzer | NewLines/ArrowExpressionClausePlacement/ | `=>` placement |
| 27 | IDE2005 | ConditionalExpressionPlacementDiagnosticAnalyzer | NewLines/ConditionalExpressionPlacement/ | `?:` placement |
| 28 | IDE2002 | ConsecutiveBracePlacementDiagnosticAnalyzer | NewLines/ConsecutiveBracePlacement/ | blank line between braces |
| 29 | IDE2003 ~ | CSharpConsecutiveStatementPlacementDiagnosticAnalyzer | NewLines/ConsecutiveStatementPlacement/ | blank line after block |
| 30 | IDE2004 | ConstructorInitializerPlacementDiagnosticAnalyzer | NewLines/ConstructorInitializerPlacement/ | `: base()` placement |
| 31 | IDE2001 | EmbeddedStatementPlacementDiagnosticAnalyzer | NewLines/EmbeddedStatementPlacement/ | embedded statement on same line |
| 32 | IDE2000 ~ | CSharpMultipleBlankLinesDiagnosticAnalyzer | NewLines/MultipleBlankLines/ | multiple blank lines |
| 33 | IDE0036 ~ | CSharpOrderModifiersDiagnosticAnalyzer | OrderModifiers/ | modifier order |
| 34 | IDE0072 ~ | CSharpPopulateSwitchExpressionDiagnosticAnalyzer | PopulateSwitch/ | switch expression missing cases |
| 35 | IDE0010 ~ | CSharpPopulateSwitchStatementDiagnosticAnalyzer | PopulateSwitch/ | switch statement missing cases |
| 36 | IDE0009 ~ | CSharpQualifyMemberAccessDiagnosticAnalyzer | QualifyMemberAccess/ | `this.` qualification |
| 37 | IDE0080 | CSharpRemoveConfusingSuppressionDiagnosticAnalyzer | RemoveConfusingSuppression/ | `!` in is-expression |
| 38 | IDE0100 ~ | CSharpRemoveRedundantEqualityDiagnosticAnalyzer | RemoveRedundantEquality/ | `== true` |
| 39 | IDE0390 ~ | CSharpRemoveUnnecessaryAsyncModifierDiagnosticAnalyzer | RemoveUnnecessaryAsyncModifier/CSharpMakeMethodSynchronousDiagnosticAnalyzer.cs | unnecessary async |
| 40 | IDE0391 ~ | CSharpRemoveUnnecessaryAsyncModifierInterfaceImplementationOrOverrideDiagnosticAnalyzer | same file as 39 | same, interface impl/override |
| 41 | IDE0004 ~ | CSharpRemoveUnnecessaryCastDiagnosticAnalyzer | RemoveUnnecessaryCast/ | unnecessary cast |
| 42 | IDE0110 | CSharpRemoveUnnecessaryDiscardDesignationDiagnosticAnalyzer | RemoveUnnecessaryDiscardDesignation/ | unnecessary discard |
| 43 | IDE0005 (+ IDE0005_gen) ~ | CSharpRemoveUnnecessaryImportsDiagnosticAnalyzer | RemoveUnnecessaryImports/ | unused usings |
| 44 | IDE0200 | CSharpRemoveUnnecessaryLambdaExpressionDiagnosticAnalyzer | RemoveUnnecessaryLambdaExpression/ | unnecessary lambda |
| 45 | IDE0240 | CSharpRemoveRedundantNullableDirectiveDiagnosticAnalyzer | RemoveUnnecessaryNullableDirective/ | redundant `#nullable` |
| 46 | IDE0241 | CSharpRemoveUnnecessaryNullableDirectiveDiagnosticAnalyzer | RemoveUnnecessaryNullableDirective/ | unnecessary `#nullable` |
| 47 | IDE0047 ~ | CSharpRemoveUnnecessaryExpressionParenthesesDiagnosticAnalyzer | RemoveUnnecessaryParentheses/ | unnecessary parens (expressions) |
| 48 | IDE0047 ~ | CSharpRemoveUnnecessaryPatternParenthesesDiagnosticAnalyzer | RemoveUnnecessaryParentheses/ | unnecessary parens (patterns) |
| 49 | IDE0076/IDE0077 ~ | CSharpRemoveUnnecessaryAttributeSuppressionsDiagnosticAnalyzer | RemoveUnnecessarySuppressions/ | invalid / legacy `SuppressMessage` |
| 50 | IDE0370 | CSharpRemoveUnnecessaryNullableWarningSuppressionsDiagnosticAnalyzer | RemoveUnnecessarySuppressions/ | unnecessary `!` |
| 51 | IDE0079 ~ | CSharpRemoveUnnecessaryInlineSuppressionsDiagnosticAnalyzer | RemoveUnnecessarySuppressions/CSharpRemoveUnnecessaryPragmaSuppressionsDiagnosticAnalyzer.cs | unnecessary `#pragma` suppression |
| 52 | IDE0380 | CSharpRemoveUnnecessaryUnsafeModifierDiagnosticAnalyzer | RemoveUnnecessaryUnsafeModifier/ | unnecessary `unsafe` |
| 53 | IDE0035 | CSharpRemoveUnreachableCodeDiagnosticAnalyzer | RemoveUnreachableCode/ | unreachable code |
| 54 | IDE0051/IDE0052 ~ | CSharpRemoveUnusedMembersDiagnosticAnalyzer | RemoveUnusedMembers/ | unused / unread private members |
| 55 | IDE0058/IDE0059/IDE0060 ~ | CSharpRemoveUnusedParametersAndValuesDiagnosticAnalyzer | RemoveUnusedParametersAndValues/ | unused expression value / assignment / parameter |
| 56 | IDE0075 ~ | CSharpSimplifyConditionalDiagnosticAnalyzer | SimplifyBooleanExpression/ | simplify conditional |
| 57 | IDE0071 ~ | CSharpSimplifyInterpolationDiagnosticAnalyzer | SimplifyInterpolation/ | simplify interpolation |
| 58 | IDE0120 ~ | CSharpSimplifyLinqExpressionDiagnosticAnalyzer | SimplifyLinqExpression/ | simplify LINQ |
| 59 | IDE0121 | CSharpSimplifyLinqTypeCheckAndCastDiagnosticAnalyzer | SimplifyLinqExpression/ | LINQ OfType simplification |
| 60 | IDE0360 | CSharpSimplifyPropertyAccessorDiagnosticAnalyzer | SimplifyPropertyAccessor/ | simplify accessor |
| 61 | IDE0170 | CSharpSimplifyPropertyPatternDiagnosticAnalyzer | SimplifyPropertyPattern/ | extended property pattern |
| 62 | IDE0032 ~ | CSharpUseAutoPropertyAnalyzer | UseAutoProperty/ | use auto-property |
| 63 | IDE0270 ~ | CSharpUseCoalesceExpressionForIfNullStatementCheckDiagnosticAnalyzer | UseCoalesceExpression/ | `??` for if-null |
| 64 | IDE0030 ~ | CSharpUseCoalesceExpressionForNullableTernaryConditionalCheckDiagnosticAnalyzer | UseCoalesceExpression/ | `??` for nullable ternary |
| 65 | IDE0029 ~ | CSharpUseCoalesceExpressionForTernaryConditionalCheckDiagnosticAnalyzer | UseCoalesceExpression/ | `??` for ternary |
| 66 | IDE0300 | CSharpUseCollectionExpressionForArrayDiagnosticAnalyzer | UseCollectionExpression/ | collection expression, array |
| 67 | IDE0304 | CSharpUseCollectionExpressionForBuilderDiagnosticAnalyzer | UseCollectionExpression/ | builder |
| 68 | IDE0303 | CSharpUseCollectionExpressionForCreateDiagnosticAnalyzer | UseCollectionExpression/ | `Create` |
| 69 | IDE0301 | CSharpUseCollectionExpressionForEmptyDiagnosticAnalyzer | UseCollectionExpression/ | `Empty` |
| 70 | IDE0305 | CSharpUseCollectionExpressionForFluentDiagnosticAnalyzer | UseCollectionExpression/ | fluent `.ToList()` etc. |
| 71 | IDE0306 | CSharpUseCollectionExpressionForNewDiagnosticAnalyzer | UseCollectionExpression/ | `new` |
| 72 | IDE0302 | CSharpUseCollectionExpressionForStackAllocDiagnosticAnalyzer | UseCollectionExpression/ | `stackalloc` |
| 73 | IDE0028 ~ | CSharpUseCollectionInitializerDiagnosticAnalyzer | UseCollectionInitializer/ | collection initializer |
| 74 | IDE0054 ~ | CSharpUseCompoundAssignmentDiagnosticAnalyzer | UseCompoundAssignment/ | `+=` |
| 75 | IDE0074 | CSharpUseCompoundCoalesceAssignmentDiagnosticAnalyzer | UseCompoundAssignment/ | `??=` |
| 76 | IDE0045 ~ | CSharpUseConditionalExpressionForAssignmentDiagnosticAnalyzer | UseConditionalExpression/ | ternary for assignment |
| 77 | IDE0046 ~ | CSharpUseConditionalExpressionForReturnDiagnosticAnalyzer | UseConditionalExpression/ | ternary for return |
| 78 | IDE0042 | CSharpUseDeconstructionDiagnosticAnalyzer | UseDeconstruction/ | deconstruct tuple |
| 79 | IDE0034 | CSharpUseDefaultLiteralDiagnosticAnalyzer | UseDefaultLiteral/ | `default` literal |
| 80 | IDE0053 | UseExpressionBodyForLambdaDiagnosticAnalyzer | UseExpressionBodyForLambda/ | lambda expression body |
| 81 | IDE0021-IDE0027, IDE0061 ~ | UseExpressionBodyDiagnosticAnalyzer | UseExpressionBody/ | expression body per member kind (one analyzer, many ids) |
| 82 | IDE0090 | CSharpUseImplicitObjectCreationDiagnosticAnalyzer | UseImplicitObjectCreation/ | target-typed new |
| 83 | IDE0008 | CSharpUseExplicitTypeDiagnosticAnalyzer | UseImplicitOrExplicitType/ | use explicit type |
| 84 | IDE0007 | CSharpUseImplicitTypeDiagnosticAnalyzer | UseImplicitOrExplicitType/ | use var |
| 85 | IDE0350 | CSharpUseImplicitlyTypedLambdaExpressionDiagnosticAnalyzer | UseImplicitlyTypedLambdaExpression/ | implicit lambda params |
| 86 | IDE0056 | CSharpUseIndexOperatorDiagnosticAnalyzer | UseIndexOrRangeOperator/ | `^` index |
| 87 | IDE0057 | CSharpUseRangeOperatorDiagnosticAnalyzer | UseIndexOrRangeOperator/ | range `..` |
| 88 | IDE0037 ~ | CSharpUseInferredMemberNameDiagnosticAnalyzer | UseInferredMemberName/ | inferred tuple/anon member name |
| 89 | IDE0041 | CSharpUseIsNullCheckForCastAndEqualityOperatorDiagnosticAnalyzer | UseIsNullCheck/ | `is null` |
| 90 | IDE0041 ~ | CSharpUseIsNullCheckForReferenceEqualsDiagnosticAnalyzer | UseIsNullCheck/ | `ReferenceEquals(x, null)` |
| 91 | IDE0150 | CSharpUseNullCheckOverTypeCheckDiagnosticAnalyzer | UseIsNullCheck/ | `is not null` over type check |
| 92 | IDE0410 | CSharpUseLabeledJumpStatementsDiagnosticAnalyzer | UseLabeledJumpStatements/ | labeled break/continue |
| 93 | IDE0039 | CSharpUseLocalFunctionDiagnosticAnalyzer | UseLocalFunction/ | local function over delegate |
| 94 | IDE0280 | CSharpUseNameofInAttributeDiagnosticAnalyzer | UseNameofInNullableAttribute/CSharpUseNameofInNullableAttributeDiagnosticAnalyzer.cs | nameof in attribute |
| 95 | IDE0031 ~ | CSharpUseNullPropagationDiagnosticAnalyzer | UseNullPropagation/ | `?.` |
| 96 | IDE0017 ~ | CSharpUseObjectInitializerDiagnosticAnalyzer | UseObjectInitializer/ | object initializer |
| 97 | IDE0078 | CSharpUsePatternCombinatorsDiagnosticAnalyzer | UsePatternCombinators/ | `and`/`or`/`not` patterns |
| 98 | IDE0260 | CSharpAsAndMemberAccessDiagnosticAnalyzer | UsePatternMatching/ | `as` + member access |
| 99 | IDE0019 | CSharpAsAndNullCheckDiagnosticAnalyzer | UsePatternMatching/ | `as` + null check |
| 100 | IDE0020 | CSharpIsAndCastCheckDiagnosticAnalyzer | UsePatternMatching/ | `is` + cast |
| 101 | IDE0083 | CSharpUseNotPatternDiagnosticAnalyzer | UsePatternMatching/ | `is not` |
| 102 | IDE0290 | CSharpUsePrimaryConstructorDiagnosticAnalyzer | UsePrimaryConstructor/ | primary constructor |
| 103 | IDE0063 | UseSimpleUsingStatementDiagnosticAnalyzer | UseSimpleUsingStatement/ | simple using |
| 104 | IDE0330 | CSharpUseSystemThreadingLockDiagnosticAnalyzer | UseSystemThreadingLock/ | `System.Threading.Lock` |
| 105 | IDE0016 ~ | CSharpUseThrowExpressionDiagnosticAnalyzer | UseThrowExpression/ | throw expression |
| 106 | IDE0180 | CSharpUseTupleSwapDiagnosticAnalyzer | UseTupleSwap/ | tuple swap |
| 107 | IDE0340 | CSharpUseUnboundGenericTypeInNameOfDiagnosticAnalyzer | UseUnboundGenericTypeInNameOf/ | unbound generic in nameof |
| 108 | IDE0230 | UseUtf8StringLiteralDiagnosticAnalyzer | UseUtf8StringLiteral/ | `"..."u8` |
| 109 | IDE0043 ~ | CSharpValidateFormatStringDiagnosticAnalyzer | ValidateFormatString/ | invalid format string |
| 110 | IDE0033 | UseExplicitTupleNameDiagnosticAnalyzer (CS+VB) | ANO/UseExplicitTupleName/ | explicit tuple name |
| 111 | IDE0070 | UseSystemHashCodeDiagnosticAnalyzer (CS+VB) | ANO/UseSystemHashCode/ | `HashCode.Combine` |
| 112 | IDE3000 | CSharpImplementNotImplementedExceptionDiagnosticAnalyzer | FCS/Copilot/ | NotImplementedException (Copilot) |
| 113 | IDE0049 | CSharpPreferFrameworkTypeDiagnosticAnalyzer | FCS/Diagnostics/Analyzers/ | prefer `int` vs `Int32` |
| 114 | IDE0001/IDE0002 ~ | CSharpSimplifyTypeNamesDiagnosticAnalyzer | FCS/Diagnostics/Analyzers/ | simplify names / member access |
| 115 | IDE1007 | CSharpUnboundIdentifiersDiagnosticAnalyzer | FCS/Diagnostics/Analyzers/ | unbound identifier |
| 116 | "FileBasedPrograms" (const `DiagnosticId`, not an IDE id) | FileLevelDirectiveDiagnosticAnalyzer | FCS/Diagnostics/Analyzers/FileBasedPrograms/ | file-level directives |
| 117 | JSON002 | CSharpJsonDetectionAnalyzer | FCS/EmbeddedLanguages/ | JSON string detection |
| 118 | JSON001 | CSharpJsonDiagnosticAnalyzer | FCS/EmbeddedLanguages/ | JSON syntax errors |
| 119 | RE0001 | CSharpRegexDiagnosticAnalyzer | FCS/EmbeddedLanguages/ | regex errors |
| 120 | IDE0003 ~ | CSharpSimplifyThisOrMeDiagnosticAnalyzer | FCS/SimplifyThisOrMe/ | remove `this.` |
| 121 | IDE0038 | CSharpIsAndCastCheckWithoutNameDiagnosticAnalyzer | FCS/UsePatternMatching/ | `is` + cast without name |

IDE ids with no analyzer export in the snapshot are the VB-only and EditorFeatures ones (for example IDE0012-0015, deprecated) and the commented-out ones in `IDEDiagnosticIds.cs`. I did not check for other abstract or internal analyzers without the attribute.

#### D. Public Workspaces API families

All paths are at the pin and public unless marked `internal`.

| Family | type, path |
|---|---|
| Simplifier | `public static partial class Simplifier`, `WCP/Simplification/Simplifier.cs`. `ISimplificationService` is internal: `WSU/Workspace/Core/Simplification/ISimplificationService.cs`. |
| Formatter | `public static class Formatter`, `WCP/Formatting/Formatter.cs`. Options: `public static partial class FormattingOptions`, `WCP/Formatting/FormattingOptions.cs`. `IFormattingService` is internal: `WCP/Formatting/IFormattingService.cs`. |
| ImportAdder | `public static class ImportAdder`, `WCP/Editing/ImportAdder.cs` (add imports for annotated syntax). |
| SyntaxGenerator | `public abstract class SyntaxGenerator : ILanguageService`, `WCP/Editing/SyntaxGenerator.cs`. |
| Renamer | `public static partial class Renamer`, `WCP/Rename/Renamer.cs`. Also `Renamer.RenameDocumentAction*.cs`, `Renamer.SyncNamespaceDocumentAction.cs`, `RenameOptions.cs`, `RenameLocation.cs`. |
| SymbolFinder | `public static partial class SymbolFinder`, `WCP/FindSymbols/SymbolFinder.cs`. Partials: `SymbolFinder_Callers.cs`, `_Declarations_*.cs`, `_FindReferences_Current.cs`, `_FindReferences_Legacy.cs`, `_FindLiteralReferences.cs`, `_FindRenamableReferences.cs`, `_Hierarchy.cs`. `ReferencedSymbol` is public: `WCP/FindSymbols/ReferencedSymbol.cs`. |
| Editing | `public class SyntaxEditor`, `DocumentEditor : SyntaxEditor`, `SolutionEditor`, `public sealed class SymbolEditor`, `public static class SymbolEditorExtensions`; all in `WCP/Editing/`. |
| CodeAction | `public abstract partial class CodeAction`, `WCP/CodeActions/CodeAction.cs` and `CodeAction_Cleanup.cs`. Also `CodeActionWithOptions`, `CodeActionOperation`, `ApplyChangesOperation` and `CodeActionPriority`, all public, in `WCP/CodeActions/`. |
| Provider bases | `public abstract class CodeFixProvider`: `WCP/CodeFixes/CodeFixProvider.cs`. `public abstract class CodeRefactoringProvider`: `WCP/CodeRefactorings/CodeRefactoringProvider.cs`. `FixAllProvider`, `FixAllContext` and `WellKnownFixAllProviders` are public in `WCP/CodeFixes/FixAllOccurrences/`; `BatchFixAllProvider` there is internal. |
| Recommender | `public static class Recommender`, `WCP/Recommendations/Recommender.cs`. |
| Classifier | `public static class Classifier`, `WCP/Classification/Classifier.cs`. |
| Workspace hosts | `public abstract partial class Workspace`: `WCP/Workspace/Workspace.cs`. `public sealed class AdhocWorkspace`: `WCP/Workspace/AdhocWorkspace.cs`. `public sealed class MSBuildWorkspace`: `Workspaces/MSBuild/Core/MSBuild/MSBuildWorkspace.cs`. |

Types an engine might bypass that are internal, so `call-reflection` or `copy` applies:
- `CodeCleaner` is `internal static class`: `WCP/CodeCleanup/CodeCleaner.cs`. Its service `ICodeCleanerService` is internal at `WCP/CodeCleanup/ICodeCleanerService.cs`. The options type is `WSU/Compiler/Core/CodeCleanup/CodeCleanupOptions.cs`.
- `CodeGenerator` is `internal static class`: `WSU/Workspace/Core/CodeGeneration/CodeGenerator.cs`. `CodeGenerationSymbolFactory` and `ICodeGenerationService` are internal in the same folder.
- Organize imports has no public `Organizer` type in `Workspaces`. Only `internal interface IOrganizeImportsService` exists, at `WCP/OrganizeImports/IOrganizeImportsService.cs`.
- Import services, all internal under `WSU/Workspace/Core/LanguageServices/`: `IAddImportsService` (`AddImports/`), `IRemoveUnnecessaryImportsService` (`RemoveUnnecessaryImports/`), `ISyntaxFactsService` (`SyntaxFactsService/`).
- Shared internals: `DocumentExtensions` (`WCP/Shared/Extensions/`), `SyntaxGeneratorExtensions` (in `WSU/Workspace/Core/Extensions/` and `WCP/Shared/Extensions/`), `SemanticModelExtensions`, `SymbolEquivalenceComparer`, `DocumentationComment` (`WCP/Shared/Utilities/`).
- Feature services, all internal `ILanguageService` interfaces:
  - `IMoveTypeService`: `FCO/CodeRefactorings/MoveType/IMoveTypeService.cs`
  - `IEncapsulateFieldService`: `FCO/EncapsulateField/IEncapsulateFieldService.cs`
  - `IExtractMethodService`: `FCO/ExtractMethod/IExtractMethodService.cs`
  - `IGenerateTypeService`: `FCO/GenerateType/IGenerateTypeService.cs`
  - `IMoveToNamespaceService`: `FCO/MoveToNamespace/AbstractMoveToNamespaceService.cs`
  - `IReplaceMethodWithPropertyService`: `FCO/ReplaceMethodWithProperty/IReplaceMethodWithPropertyService.cs`
- Dialog options services, internal: `IChangeSignatureOptionsService`, `IExtractClassOptionsService`, `IExtractInterfaceOptionsService`, `IGenerateTypeOptionsService`, `IMoveStaticMembersOptionsService`, `IMoveToNamespaceOptionsService`, `IPickMembersService`, `IPullMemberUpOptionsService`. Each is in its feature folder under `FCO/`.

#### E. Counts

Method: `Grep` (`output_mode: content`, with `-A 1`, and a multiline `-o` pass for the refactoring attribute) over `src/Features` and `src/Analyzers` (`.cs` only). I counted line-start `[ExportCodeFixProvider(` lines in the saved Grep output with PowerShell on the `.txt` result, not on the `.cs` files. I checked that every attribute's first line contains `LanguageNames.CSharp`, including the multi-line ones, where the first line is `[ExportCodeRefactoringProvider(LanguageNames.CSharp,` and the continuation line is `Name = ...`.

| Item | raw Grep | table rows | diff |
|---|---|---|---|
| `[ExportCodeRefactoringProvider(` with `LanguageNames.CSharp`, Features | 81 (81 files, 1 per file) | 81 | 0 |
| same, Analyzers | 0 | 0 | 0 |
| `[ExportCodeFixProvider(` with `LanguageNames.CSharp`, Analyzers | 154 (`ACS` 140, `ACO` 14) | 154 | 0 |
| same, Features | 15 (14 in `FCS`, 1 in `FCO`) | 15 | 0 |
| code fix total | 169 | 169 | 0 |

The refactoring count (81) and code fix count (169) match the D8 runtime counts. The D9 inventory has 83 entries. Without `NonSourceFileRefactoring` (test-only, `Workspaces/TestAnalyzerReference/NonSourceFileRefactoring.cs`) and `RenameTracking` (EditorFeatures, not in the snapshot) it matches the 81 here. The only `ExportCodeRefactoringProvider` or `ExportCodeFixProvider` hit in `Workspaces`, `LanguageServer` and `CodeStyle` is that test file.

#### Catalogue notes: odd things

- **Hook block.** My first PowerShell call used `Select-String` on the snapshot `.cs` files and the dog-fooding hook blocked it. I switched to `Grep` and post-processed the saved `.txt` Grep outputs with PowerShell.
- **Scratch files.** I wrote three scratch files outside the repo (under the Claude project directory) and one under `tool-results`, and deleted all four. Only harness-generated `tool-results` `.txt` files remain.
- **Names that differ from file names:**
  - ChangeSignature (row 67) and ExtractMethod (row 68): the class is not `Abstract...` but the file is.
  - MultipleBlankLines code fix (row 144): same.
  - Row 116: `CSharpUseImplicitlyTypedLambdaExpressionCodeFixProvider` is in a file named `CSharpUseImplicitObjectCreationCodeFixProvider.cs`.
  - Rows 147, 51: the class names (`...InlineSuppressions...`) differ from the file names (`...PragmaSuppressions...`).
  - Row 167: the class is `CSharpSpellCheckCodeFixProvider` in file `CSharpSpellcheckCodeFixProvider.cs`.
  - Folder `RemoveUnneccessaryUnsafeModifier` is misspelt in the pin.
  - Row 94's analyzer folder is `UseNameofInNullableAttribute`.
  - The `CSharpInlineTemporaryCodeRefactoringProvider` class is in `InlineTemporaryCodeRefactoringProvider.cs`.
- **Fix-all behaviour.** `CSharpIsAndCastCheckWithoutNameCodeFixProvider` passes `supportsFixAll: false`.
- **Code fixes outside a single document.** Rows 91, 92 (project file), 156 (project reference) and 157 (package install) change project or package state rather than one document's text. This is a hypothesis from the class names and ids.
- **Unresolved ids.** Rows 65, 66, 105, 106 give the id from the matching analyzer, not from the code fix. Row 25 and analyzer 13 give IDE0055 by convention; I did not re-read `FormattingDiagnosticIds`.

#### Catalogue notes: not checked

- The `.vb` files, so VB-only exports are excluded by construction.
- The `FixableDiagnosticIds` tails for row 92 (UpgradeProject), row 167 (SpellCheck) and row 155 (the `AddImportDiagnosticIds` list).
- The base-class id lists for rows 162, 165 and 166.
- The IDE-id-to-class pairing inside multi-id folders (rows marked `~`).
- Whether each dialog action's `GetOptions` can be satisfied without UI. That is for the `call-reflection` slices.
- The EditorFeatures and VisualStudio folders, which are not in the snapshot.
agentId: a0ee3954cb5b2a1c5 (use SendMessage with to: 'a0ee3954cb5b2a1c5', summary: '<5-10 word recap>' to continue this agent)
<usage>subagent_tokens: 296744
tool_uses: 56
duration_ms: 749200</usage>

### 2026-08 name map

Current home of each operation named in findings #1-#17 of `docs/current/findings/closed/finding_roslyn_duplication_audit.md` (class and method at `67afdf11`; methods carry an `Async` suffix in source).

| # | Old name (class) | Current class.method (file) | Status |
|---|---|---|---|
| 1 | RenameSymbol (RefactoringEngine) | BasicRefactoringEngine.RenameSymbolAsync (Engines.Basic/BasicRefactoringEngine.cs) | Exists. The `ComputeRenameHunks` helper is removed; a comment in `RenameSymbolAsync` says so. |
| 2 | ExtractMethodSafe (MsToolAugmentEngine) | MsToolAugmentEngine.ExtractMethodSafeAsync (Engines.Basic/MsToolAugmentEngine.cs) | Same class, same name. |
| 3 | ChangeSignature (RefactoringEngine) | SignatureEditEngine.ChangeSignatureAsync (Engines.Basic/SignatureEditEngine.cs) | Moved. |
| 4 | ExtractLocalVariable (RefactoringEngine) | BasicRefactoringEngine.ExtractLocalVariableAsync (Engines.Basic/BasicRefactoringEngine.cs) | Moved. |
| 5 | InlineVariable (SemanticRefactoringLibrary) | SemanticRefactoringEngine.InlineVariableAsync (Engines.Basic/SemanticRefactoringEngine.cs) | Class renamed from Library to Engine. |
| 6 | InlineField (GranularRefactoringEngine) | StructuralRefactoringEngine.InlineFieldAsync (Engines.Advanced/AdvancedStructuralEngine.cs) | Folded in by commit c38af654. |
| 7 | InlineParameter (GranularRefactoringEngine) | StructuralRefactoringEngine.InlineParameterAsync (same file) | Folded in by c38af654. |
| 8 | InlineMethod (RefinementEngine) | StructuralRefactoringEngine.InlineMethodAsync (same file) | Folded in by c38af654. |
| 9 | InlineClass (AdvancedStructuralEngine) | StructuralRefactoringEngine.InlineClassAsync (same file) | The file name is unchanged; the class is `StructuralRefactoringEngine`. |
| 10 | ExtractMembersToPartial (GranularRefactoringEngine) | StructuralRefactoringEngine.ExtractMembersToPartialAsync and ExtractMembersToPartialWithSourceAsync (same file) | Folded in. |
| 11 | IntroduceParameterObject (GranularRefactoringEngine) | StructuralRefactoringEngine.IntroduceParameterObjectAsync (same file) | Folded in. |
| 12 | SafeDeleteUnusedSymbol (StructuralRefinementEngine, Advanced) | StructuralRefinementEngine.SafeDeleteSymbolAsync, 3 overloads (Engines.Basic/StructuralRefinementEngine.cs) | The class moved from Advanced to Basic and the method was renamed. |
| 13 | PullUpMember and PushMembersDown stubs (StructuralRefinementEngine) | Removed | `Search(symbol)` finds no such symbol in any project, tests included. Only a stale doc comment in `MemberMoveEngine.MoveMemberAsync` mentions "PullUpMember". |
| 14 | SyncInterface (RefactoringEngine) | AdvancedRefactoringEngine.SyncInterfaceToImplementationAsync (Engines.Advanced/AdvancedRefactoringEngine.cs) | Moved. |
| 15 | ConvertOutParamsToValueTuple (OutParamRefactoringEngine) | OutParamRefactoringEngine.ConvertOutParamsToValueTupleAsync (Engines.Advanced/OutParamRefactoringEngine.cs) | Same class, new project name. |
| 16 | ParamToPropertyRewriter (GranularRefactoringEngine) | StructuralRefactoringEngine nested private `ParamToPropertyRewriter` (Engines.Advanced/AdvancedStructuralEngine.cs) | Exists. `VisitIdentifierName` still calls `SyntaxFactory.ParseExpression(...)` at two sites. |
| 17 | LogLevel expression (ModernLoggingEngine) | SyntaxModernizationEngine.ConvertToSourceGeneratedLoggingAsync (Engines.Advanced/ModernizationEngine.cs) | `ModernLoggingEngine` was folded in by commit 2fd0e375. The `ParseExpression($"LogLevel.{levelStr}")` call is still present. |

Extra rows from the 2026-08 doc's second table: `ComputeRenameHunks` is removed; `ComputeFormatHunks` still exists as a private static in `BasicRefactoringEngine.cs`, used by `FormatDocumentPreviewAsync`. The rename of `RefactoringEngine` and `SemanticRefactoringLibrary` was not traced to a specific commit (the old `RefactoringEngine.cs` path was last touched before commit 354158ec, the project reorganisation). The MCP tool names in findings #1-#17 were not re-mapped, only the engine methods.

## Why it matters

### Ranking

<!-- Step 10 fills this section (top candidates by gain, then effort, with probe results). -->

### VS Code prior art

<!-- Step 12 fills this section. -->

## Recommendation

<!-- Step 13 fills this section (ranked leverage: host adapter proposal first, then the top candidates). -->

## Out of scope

- Any code change or package reference change (follow-up plans per verdict).
- Compiler internals (plan D2).
- .NET SDK analyzers (CAxxxx) as a route (plan D13); a counterpart that exists only there is named in Notes with route `none`.
- Follow-up proposals per candidate, except the host adapter (plan D15).
- Tool-layer logic in `Tools.*` and `Services.*` that has no engine operation behind it.
- VB-only and test-only Roslyn exports (excluded from the catalogue).
