# Finding: 156 baselined symbol picks (209 picks) are reachable from a writing tool

**Status:** CLOSED (closed in the 2026-12-24 doc cleanup). The Basic part is done (resolver plan 5, 2026-12-11); the Advanced and Experimental part is an approved exception (resolver plan 4, Q9) with no fix steps.

Earlier status: Basic part DONE 2026-12-11: resolver plan 5 (`plan_resolver_write_residue`, Steps 1-23 committed) fixed the real wrong-target writes and migrated 35 picks, and the 89 Basic members are classified in "Classification of the 89 Basic members" below (36 approved exceptions recorded). The Advanced and Experimental part stays OPEN as the approved D6 exception (resolver plan 4, Q9); no fix steps here.

## Context

Step 20 of [plan_resolver_reads_and_ratchet](../../plans/closed/plan_resolver_reads_and_ratchet.md) added `SymbolPicks_AreOnlyInTheBaseline`; its baseline `docs/known-symbol-picks.txt` holds 262 picks in 201 members. This lists which of them a writing tool can reach.

Method: a temporary probe (not committed) loaded the solution and walked `SymbolFinder.FindReferencesAsync` from each member holding a pick up to methods marked `[McpServerTool]`, skipping test projects, `nameof` and doc comments. A writing tool is one without `ReadOnly = true`. Limits:

- It is a call graph, not a data flow: a listed pick may sit on a read or refusal path of the tool (error text, candidate rows, result paging), or be guarded by a count check. Listed does not mean the pick chooses what is written.
- A tool with several operations is listed if any operation reaches the member.
- Reflection and string-keyed dispatch are not followed.

## What is broken

| Group | Members | Picks |
| --- | --- | --- |
| Reached by a Basic writing tool (some also by Advanced or Experimental) | 89 | 123 |
| Reached only by Advanced or Experimental writing tools | 67 | 86 |
| Server request filters (below) | 2 | 2 |
| Reached only by read-only tools (not listed) | 22 | 24 |
| Not traced to any tool (below) | 21 | 27 |

### Basic writing tools (plan 5 territory)

| Member | Picks | Tool set |
| --- | --- | --- |
| `Common/DocumentLookup.cs::TryResolveUniqueBareName` | 1 | S22 |
| `Common/ProjectLookup.cs::FindProject` | 1 | S23 |
| `Common/ResultPager.cs::Fit` | 1 | S24 |
| `Common/ResultPager.cs::LargestOf` | 1 | S24 |
| `Common/SymbolNotFoundDetail.cs::FindContainerFileAsync` | 1 | S25 |
| `Engines.Basic/AddMemberCallBindingCheck.cs::LocateNewMembersAsync` | 2 | S26 |
| `Engines.Basic/AttributeTextEditBuilder.cs::ParseAttributeList` | 1 | S27 |
| `Engines.Basic/BasicRefactoringEngine.cs::ResolveSummaryTargetAsync` | 1 | S28 |
| `Engines.Basic/CallBindingCheck.cs::CaptureDocumentAsync` | 1 | S29 |
| `Engines.Basic/CallBindingCheck.cs::Describe` | 1 | S29 |
| `Engines.Basic/ChangeNamespaceEngine.cs::ShadowingFactsAsync` | 1 | S30 |
| `Engines.Basic/ChangeSignaturePrimaryConstructor.cs::FindTypeWithPrimaryConstructor` | 1 | S31 |
| `Engines.Basic/CompilerErrorLookupHelper.cs::DescribeCallArityAsync` | 2 | S32 |
| `Engines.Basic/CompilerErrorLookupHelper.cs::DescribeCs0122Async` | 1 | S32 |
| `Engines.Basic/CompilerErrorLookupHelper.cs::DescribeDuplicateDefinitionAsync` | 2 | S32 |
| `Engines.Basic/CompilerErrorLookupHelper.cs::DescribeMissingMemberAsync` | 1 | S32 |
| `Engines.Basic/CopyAndObsoleteCallerRewrite.cs::CollectUsedTypes` | 1 | S30 |
| `Engines.Basic/CopyAndObsoleteCallerRewrite.cs::FindNameConflicts` | 1 | S30 |
| `Engines.Basic/CopyAndObsoleteCallerRewrite.cs::LeftIsOldNamespace` | 1 | S30 |
| `Engines.Basic/CopyAndObsoleteCallerRewrite.cs::NamespaceExists` | 1 | S30 |
| `Engines.Basic/CopyAndObsoleteCallerRewrite.cs::PlanFileEditsAsync` | 2 | S30 |
| `Engines.Basic/CopyAndObsoleteEdits.cs::CollectUsings` | 1 | S30 |
| `Engines.Basic/CopyAndObsoleteMigration.cs::FirstReferenceLineAsync` | 1 | S33 |
| `Engines.Basic/CopyAndObsoleteMigration.cs::ReferencedRewrittenAsync` | 1 | S33 |
| `Engines.Basic/CrefQualifier.cs::QualifyDocumentAsync` | 2 | S34 |
| `Engines.Basic/DeclarationModifierEngine.cs::AddAttributeAsync` | 1 | S27 |
| `Engines.Basic/DeclarationModifierEngine.cs::ReplaceAttributeAsync` | 1 | S27 |
| `Engines.Basic/DocTrailerEngine.cs::CloseDocCore` | 1 | S35 |
| `Engines.Basic/EditImpactSymbolDiff.cs::FindTakenMember` | 1 | S36 |
| `Engines.Basic/EditImpactSymbolDiff.cs::PairRenames` | 2 | S36 |
| `Engines.Basic/ExtractionSolutionOps.cs::AddImplDocumentAsync` | 1 | S37 |
| `Engines.Basic/ExtractionSolutionOps.cs::ForwardMethodsAsync` | 1 | S37 |
| `Engines.Basic/FixtureFieldIntroducer.cs::FindInitializationSourceAsync` | 1 | S38 |
| `Engines.Basic/FixtureFieldIntroducer.cs::TryAddPlanAsync` | 1 | S38 |
| `Engines.Basic/ForwarderSiteRetargeter.cs::ResolveInstanceReceiver` | 1 | S38 |
| `Engines.Basic/MemberEditEngine.cs::BuildRemovalCandidates` | 1 | S39 |
| `Engines.Basic/MemberEditEngine.cs::IsDeclarationStillPresentAsync` | 1 | S39 |
| `Engines.Basic/MemberEditEngine.cs::ReplaceMemberWithAdditionsAsync` | 1 | S39 |
| `Engines.Basic/MemberEditEngine.cs::ResolveInsertAnchorIndex` | 1 | S39 |
| `Engines.Basic/MemberEditEngine.cs::ResolveReplaceTargetAsync` | 1 | S39 |
| `Engines.Basic/MemberExtractionEngine.cs::LoadClassAsync` | 1 | S37 |
| `Engines.Basic/MemberExtractionEngine.cs::RefuseSharedMutableState` | 1 | S37 |
| `Engines.Basic/MemberExtractionEngine.cs::RenameSentinelBackAsync` | 1 | S37 |
| `Engines.Basic/MemberExtractionEngine.cs::ResolveRoots` | 2 | S37 |
| `Engines.Basic/MemberMoveEngine.cs::CompanionDisplayName` | 1 | S40 |
| `Engines.Basic/MemberMoveEngine.cs::MoveInstanceMembersAsync` | 2 | S40 |
| `Engines.Basic/MemberMoveEngine.cs::MoveMembersToBaseTypeAsync` | 1 | S40 |
| `Engines.Basic/MemberMoveEngine.cs::PreviewInstanceMoveCallSitesAsync` | 1 | S40 |
| `Engines.Basic/MemberMoveEngine.cs::RequireNoUnmovedDependencies` | 2 | S40 |
| `Engines.Basic/MemberMoveEngine.cs::SymbolsReferencedBy` | 1 | S40 |
| `Engines.Basic/MemberMoveEngine.cs::ValidateFieldMap` | 2 | S40 |
| `Engines.Basic/MoveMemberCallBindingCheck.cs::BuildPlanAsync` | 2 | S40 |
| `Engines.Basic/MoveMemberUsings.cs::BuildMissingUsingsEdit` | 1 | S40 |
| `Engines.Basic/MoveSetEdgeAnalyzer.cs::AnalyzeCoreAsync` | 1 | S33 |
| `Engines.Basic/MoveSetPlanner.cs::KeptNamespace` | 1 | S33 |
| `Engines.Basic/MsToolAugmentEngine.cs::ExtractMethodSafeAsync` | 2 | S41 |
| `Engines.Basic/SemanticReplaceEngine.cs::CollectSitesAsync` | 2 | S42 |
| `Engines.Basic/SemanticReplaceEngine.cs::DescribeDeclaration` | 2 | S42 |
| `Engines.Basic/SemanticReplaceEngine.cs::GetInverseAliasTargets` | 1 | S42 |
| `Engines.Basic/SemanticReplaceEngine.cs::GetRecordPrimaryParameter` | 1 | S42 |
| `Engines.Basic/SemanticReplaceEngine.cs::IsPassThrough` | 1 | S42 |
| `Engines.Basic/SemanticReplaceEngine.cs::ResolveBoolMemberAsync` | 3 | S42 |
| `Engines.Basic/SignatureEditEngine.cs::BuildCrefParameterList` | 2 | S31 |
| `Engines.Basic/SignatureEditEngine.cs::FindInterfaceDeclarationOfPairAsync` | 1 | S31 |
| `Engines.Basic/SignatureEditEngine.cs::RemoveConstructorParameterAsync` | 3 | S43 |
| `Engines.Basic/SnippetSymbolLocator.cs::FindNamedSymbolInSnippetAsync` | 1 | S44 |
| `Engines.Basic/SnippetSymbolLocator.cs::MapRecordParameterToProperty` | 1 | S44 |
| `Engines.Basic/StaticConversionEdits.cs::FindInstanceStateUses` | 1 | S45 |
| `Engines.Basic/StructuralRefinementEngine.cs::SafeDeleteSymbolAsync` | 4 | S46 |
| `Engines.Basic/SymbolNavigationEngine.cs::DescribeReadSelection` | 1 | S39 |
| `Engines.Basic/SymbolNavigationEngine.cs::GetFileUsingContextAsync` | 1 | S32 |
| `Engines.Basic/SymbolNavigationEngine.cs::GetMemberSourceAsync` | 1 | S39 |
| `Engines.Basic/TestCategoryTaggingEngine.cs::Resolve` | 1 | S47 |
| `Engines.Basic/TestCategoryTaggingEngine.cs::TryGetCategoryName` | 1 | S47 |
| `Engines.Core/Resolution/DocCommentIdResolver.cs::RequireSingle` | 1 | S42 |
| `Engines.Core/Resolution/NameTargetLookup.cs::RequireSingleCore` | 4 | S48 |
| `Engines.Core/Resolution/SyntaxTargetResolver.cs::BuildHintForCandidates` | 1 | S49 |
| `Engines.Core/Resolution/SyntaxTargetResolver.cs::PreferKind` | 1 | S50 |
| `Engines.Core/Resolution/SyntaxTargetResolver.cs::ResolveBySnippetWithWarning` | 3 | S51 |
| `Engines.Core/Resolution/SyntaxTargetResolver.cs::SelectForRead` | 1 | S39 |
| `Engines.Core/Resolution/TypeNameLookup.cs::BuildRowsAsync` | 1 | S52 |
| `Engines.Core/Resolution/TypeNameLookup.cs::MatchAsync` | 2 | S52 |
| `Engines.Core/SnippetMatching/SnippetErrorFormatter.cs::BuildAmbiguous` | 1 | S53 |
| `Engines.Core/SnippetMatching/SnippetErrorFormatter.cs::BuildLooser` | 1 | S53 |
| `Git/GitProcess.cs::ResolveGitExecutablePath` | 1 | S54 |
| `Services.Basic/Docs/DocumentationService.cs::ReadFile` | 6 | S35 |
| `Services.Basic/FileEdits/WholeFileWriteService.cs::ComposeNamespaceUpdateAsync` | 2 | S33 |
| `Services.Basic/GitOps/GitStatusRenameHints.cs::ReadMovePairsFromBlob` | 1 | S55 |
| `Services.Basic/ProjectAdmin/WorkspaceProjectManagementService.cs::ResolveSolutionPathForRestore` | 1 | S56 |

### Advanced and Experimental writing tools only (Q9 exception)

| Member | Picks | Tool set |
| --- | --- | --- |
| `Engines.Advanced/AdvancedStructuralEngine.cs::ConvertAnonymousToNamedAsync` | 1 | S1 |
| `Engines.Advanced/AdvancedStructuralEngine.cs::ConvertExpressionBodyAsync` | 1 | S2 |
| `Engines.Advanced/AdvancedStructuralEngine.cs::ConvertMethodToIndexerAsync` | 1 | S2 |
| `Engines.Advanced/AdvancedStructuralEngine.cs::ExtractMembersToPartialAsync` | 2 | S3 |
| `Engines.Advanced/AdvancedStructuralEngine.cs::ExtractMembersToPartialWithSourceAsync` | 1 | S3 |
| `Engines.Advanced/AdvancedStructuralEngine.cs::InlineParameterAsync` | 1 | S4 |
| `Engines.Advanced/AdvancedStructuralEngine.cs::IntroduceParameterObjectAsync` | 2 | S5 |
| `Engines.Advanced/AdvancedStructuralEngine.cs::ReplaceConstructorWithFactoryAsync` | 1 | S6 |
| `Engines.Advanced/AntiPatternEngine.cs::AnalyzeSemaphoreUsageAsync` | 1 | S7 |
| `Engines.Advanced/AntiPatternEngine.cs::FindMissingCancellationTokensAsync` | 1 | S7 |
| `Engines.Advanced/AntiPatternEngine.cs::FindUnboundedRecursionAsync` | 1 | S7 |
| `Engines.Advanced/AsyncBatchEngine.cs::RewriteCallerAsyncBodyAsync` | 1 | S8 |
| `Engines.Advanced/AsyncBatchEngine.cs::SemanticBridgeCallRewriteAsync` | 1 | S8 |
| `Engines.Advanced/AsyncBatchEngine.cs::TryTransformCallerAsync` | 2 | S8 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::AddCancellationTokenToMethodAsync` | 1 | S9 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::ConvertToAsyncBridgeAsync` | 1 | S10 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::ConvertToAsyncEnumerableAsync` | 1 | S2 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::DetectNamespace` | 2 | S11 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::FlagCandidatesInProjectAsync` | 1 | S12 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::FlagMigrationCandidateAsync` | 1 | S13 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::FlagMultipleMigrationCandidatesAsync` | 1 | S12 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::NarrowByContainingType` | 1 | S14 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::OptimizeIndependentAwaitsAsync` | 1 | S2 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::OptimizeToValueTaskAsync` | 1 | S2 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::PropagateCancellationTokenInFileAsync` | 2 | S15 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::PropagateCancellationTokenInSourceAsync` | 1 | S10 |
| `Engines.Advanced/AsyncOptimizationEngine.cs::ResolveMethodByNameAsync` | 1 | S16 |
| `Engines.Advanced/AsyncSafetyEngine.cs::DetectValueTaskMisuseAsync` | 1 | S7 |
| `Engines.Advanced/CodeGenerationEngine.cs::BuildAutoProperty` | 1 | S6 |
| `Engines.Advanced/CodeGenerationEngine.cs::ConvertPropertySafeAsync` | 2 | S6 |
| `Engines.Advanced/CodeGenerationEngine.cs::GenerateFluentBuilderAsync` | 1 | S17 |
| `Engines.Advanced/CodeGenerationEngine.cs::GenerateRepositoryInterfaceAsync` | 1 | S17 |
| `Engines.Advanced/CodeGenerationEngine.cs::ImplementInterfaceAsync` | 1 | S18 |
| `Engines.Advanced/CodeStyleEngine.cs::ConvertPropertyToMethodsAsync` | 1 | S6 |
| `Engines.Advanced/CodeStyleEngine.cs::UseTimeProviderAsync` | 3 | S19 |
| `Engines.Advanced/CommentingEngine.cs::FindEquivalentMemberByName` | 1 | S20 |
| `Engines.Advanced/ControlFlowEngine.cs::FindNonExhaustiveEnumSwitchesAsync` | 1 | S7 |
| `Engines.Advanced/LogicOptimizationEngine.cs::AddGuardClausesAsync` | 1 | S2 |
| `Engines.Advanced/LogicOptimizationEngine.cs::ConvertStaticToExtensionAsync` | 1 | S2 |
| `Engines.Advanced/LogicOptimizationEngine.cs::ExtensionToStaticAsync` | 1 | S2 |
| `Engines.Advanced/LogicOptimizationEngine.cs::ReduceBlockDepthAsync` | 1 | S2 |
| `Engines.Advanced/MetricsEngine.cs::AnalyzeTypeCohesionAsync` | 2 | S7 |
| `Engines.Advanced/ModernizationEngine.cs::RecordToClassAsync` | 1 | S6 |
| `Engines.Advanced/OutParamRefactoringEngine.cs::ConvertOutParamsToValueTupleAsync` | 1 | S2 |
| `Engines.Advanced/PathDrivenTestEngine.cs::GeneratePathDrivenTestsAsync` | 1 | S17 |
| `Engines.Advanced/ResourceSafetyEngine.cs::DetectMemoryLeaksAsync` | 2 | S7 |
| `Engines.Advanced/ResourceSafetyEngine.cs::FindFinalizerOnDisposableAsync` | 1 | S7 |
| `Engines.Advanced/StackOverflowEngine.cs::DetectArgumentNotDecreasing` | 1 | S7 |
| `Engines.Advanced/StackOverflowEngine.cs::DetectDirectRecursion` | 1 | S7 |
| `Engines.Advanced/StackOverflowEngine.cs::DetectInFileInheritanceCycles` | 1 | S7 |
| `Engines.Advanced/StackOverflowEngine.cs::DetectMisboundOverloadChains` | 2 | S7 |
| `Engines.Advanced/TestingEngine.cs::GenerateTestScaffoldAsync` | 1 | S17 |
| `Engines.Basic/BasicRefactoringEngine.cs::UpdateXmlDocsFromSignatureAsync` | 3 | S2 |
| `Engines.Basic/MemberEditEngine.cs::RequireNoDependentDeclarationsAsync` | 1 | S2 |
| `Engines.Basic/MsToolAugmentEngine.cs::ExtractConstantSafeAsync` | 2 | S21 |
| `Engines.Basic/ProjectStructureEngine.cs::DetectLayerViolationsAsync` | 1 | S7 |
| `Engines.Basic/ProjectStructureEngine.cs::FindNamespacePathMismatchesAsync` | 2 | S7 |
| `Engines.Basic/ProjectStructureEngine.cs::FixMismatchedNamespacesAsync` | 1 | S19 |
| `Engines.Basic/StaticConversionEngine.cs::MakeMethodStaticAsync` | 1 | S2 |
| `Engines.Basic/SyntaxUpgradeEngine.cs::ConvertSwitchToExpressionAsync` | 3 | S2 |
| `Engines.Basic/SyntaxUpgradeEngine.cs::UpgradeToFileScopedNamespaceAsync` | 1 | S19 |
| `Engines.Basic/SyntaxUpgradeEngine.cs::UpgradeToPrimaryConstructorAsync` | 1 | S6 |
| `Engines.Basic/SyntaxUpgradeEngine.cs::UseExceptionExpressionsAsync` | 1 | S2 |
| `Engines.Basic/ThreadSafetyEngine.cs::ConvertLockToSemaphoreSlimAsync` | 1 | S2 |
| `Engines.Basic/ThreadSafetyEngine.cs::FindDoubleCheckedLockingAsync` | 2 | S7 |
| `Engines.Basic/ThreadSafetyEngine.cs::MakeMethodThreadSafeAsync` | 2 | S2 |
| `Engines.Core/Resolution/SyntaxTargetResolver.cs::ResolveBySnippetTrustingSingleCandidate` | 1 | S2 |

### Server request filters

Reached from the call-tool filter registrations, not from a tool method (read from the probe roots).

- `Server.Advanced/AgentIdentityCapture.cs::MoveMemberTerm` - runs for `MoveMember` calls.
- `Server.Advanced/ToolArgumentValidator.cs::NormalizeEnumCase` - runs for enum arguments of any tool, writing ones included.

### Not traced to any tool

The walk ended at a member with no production reference: dead engine methods, tool-class methods without `[McpServerTool]`, or test-only helpers. The column names where it ended.

| Member | Picks | Walk ended at |
| --- | --- | --- |
| `Common/SymbolValidator.cs::IsValidSymbolId` | 1 | `SymbolValidator.IsValidSymbolId` |
| `Engines.Advanced/AdvancedStructuralEngine.cs::ApplyExtractConstant` | 1 | `StructuralRefactoringEngine.RunMicroRefactoringAsync` |
| `Engines.Advanced/AdvancedStructuralEngine.cs::ConvertTupleToClassAsync` | 1 | `StructuralRefactoringEngine.ConvertTupleToClassAsync` |
| `Engines.Advanced/AsyncOptimizationEngine.cs::PropagateCancellationTokenInMethodAsync` | 3 | `AsyncOptimizationEngine.PropagateCancellationTokenInMethodAsync` |
| `Engines.Advanced/CodeHealingEngine.cs::ModernizeExceptionsAsync` | 2 | `CodeHealingEngine.ModernizeExceptionsAsync` |
| `Engines.Advanced/DependencyInjectionEngine.cs::AddDependencyAsync` | 1 | `DependencyInjectionEngine.AddDependencyAsync` |
| `Engines.Advanced/DependencyInjectionEngine.cs::AnalyzeDependenciesAsync` | 1 | `DependencyInjectionEngine.AnalyzeDependenciesAsync` |
| `Engines.Advanced/DependencyInjectionEngine.cs::FindCaptiveDependenciesAsync` | 1 | `DependencyInjectionEngine.FindCaptiveDependenciesAsync` |
| `Engines.Advanced/InstrumentationEngine.cs::AddStopwatchDiagnosticsAsync` | 2 | `InstrumentationEngine.AddStopwatchDiagnosticsAsync` |
| `Engines.Advanced/InstrumentationEngine.cs::AddTryCatchToMethodAsync` | 1 | `InstrumentationEngine.AddTryCatchToMethodAsync` |
| `Engines.Advanced/LogicOptimizationEngine.cs::ConvertIfToSwitchExpressionAsync` | 2 | `LogicSimplificationEngine.ConvertIfToSwitchExpressionAsync` |
| `Engines.Advanced/LogicOptimizationEngine.cs::ConvertIfToSwitchStatementAsync` | 2 | `LogicSimplificationEngine.ConvertIfToSwitchStatementAsync` |
| `Engines.Advanced/MappingEngine.cs::GenerateMappingFileAsync` | 1 | `GenerationTools.GenerateMapping` |
| `Engines.Advanced/MappingEngine.cs::ResolveType` | 1 | `GenerationTools.GenerateMapping` |
| `Engines.Advanced/ModernizationEngine.cs::ConvertMethodToExpressionBodyAsync` | 1 | `SyntaxModernizationEngine.ConvertMethodToExpressionBodyAsync` |
| `Engines.Advanced/ModernizationEngine.cs::UseSpanForParsingAsync` | 1 | `SyntaxModernizationEngine.UseSpanForParsingAsync` |
| `Engines.Basic/BasicRefactoringEngine.cs::ConvertIndexerToMethodAsync` | 1 | `BasicRefactoringEngine.ConvertIndexerToMethodAsync` |
| `Engines.Basic/BasicRefactoringEngine.cs::ExtractConstantAsync` | 1 | `BasicRefactoringEngine.ExtractConstantAsync` |
| `Engines.Basic/SyntaxUpgradeEngine.cs::UseNameofExpressionAsync` | 1 | `SyntaxUpgradeEngine.UseNameofExpressionAsync` |
| `Engines.Core/SnippetMatching/SnippetMatchResult.cs::Single` | 1 | `SnippetMatchResult.Single` |
| `Engines.Core/SnippetMatching/SnippetMatchResult.cs::TryGetSingle` | 1 | `SnippetMatchResult.TryGetSingle` |

### Tool sets

- **S1** Advanced: ConvertAnonymousToNamed
- **S2** Experimental: ApplyMethodCodeTransform
- **S3** Advanced: ExtractMembers
- **S4** Advanced: Inline
- **S5** Advanced: IntroduceParameterObject
- **S6** Experimental: ApplyClassCodeTransform
- **S7** Advanced: RunScanDetector
- **S8** Advanced: Asyncify, AsyncifyLoop, UpliftCallers
- **S9** Advanced: Asyncify, AsyncifyLoop, BridgeAsyncMethods
- **S10** Advanced: Asyncify, AsyncifyLoop, BridgeAsyncMethods, EventHandlersToAsync, UpliftCallers
- **S11** Advanced: Asyncify, AsyncifyLoop, PropagateCancellationToken, ScanAsyncMigrationCandidates, UpliftCallers
- **S12** Advanced: Asyncify, AsyncifyLoop, ScanAsyncMigrationCandidates
- **S13** Advanced: Asyncify, AsyncifyLoop, PropagateCancellationToken, UpliftCallers
- **S14** Advanced: Asyncify, AsyncifyLoop, BridgeAsyncMethods, ClearAsyncMigrationCandidateFlags, EventHandlersToAsync, PropagateCancellationToken, UpliftCallers; Experimental: ApplyMethodCodeTransform
- **S15** Advanced: Asyncify, AsyncifyLoop, PropagateCancellationToken
- **S16** Advanced: Asyncify, AsyncifyLoop, BridgeAsyncMethods, EventHandlersToAsync, UpliftCallers; Experimental: ApplyMethodCodeTransform
- **S17** Experimental: Generate
- **S18** Advanced: SyncInterface
- **S19** Experimental: ApplyFileCodeTransform
- **S20** Advanced: BulkComment
- **S21** Advanced: Introduce
- **S22** Advanced: ConvertAnonymousToNamed, ExtractMembers, Inline, InlineClass, Introduce, IntroduceParameterObject, InvertAssignments, MoveType, SyncInterface, WrapRange; Basic: ChangeAccessibility, ChangeSignature, ConstructorParameter, Declaration, DeleteUnusedSymbol, ExtractLocalVariable, ExtractMethod, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, MoveMember, ParameterEdit, RenameSymbol, SummaryComment, SyncTypeAndFilename, TypedMember, UsingDirective, WriteFile
- **S23** Advanced: Asyncify, AsyncifyLoop, ClearAsyncMigrationCandidateFlags, ConvertAnonymousToNamed, ExtractMembers, GenerateDefaultConfigJson, GetPublicApiSurface, Inline, InlineClass, Introduce, IntroduceParameterObject, InvertAssignments, MoveType, RunScanDetector, SyncInterface, WrapRange; Basic: ApplyDiff, ApplyUnifiedDiff, Build, ChangeAccessibility, ChangeNamespace, ChangeSignature, ConstructorParameter, CreateFile, Declaration, DeleteUnusedSymbol, EditSnippets, ExtractClassWithForwarders, ExtractLocalVariable, ExtractMethod, McpServerControl, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, MoveAllTypesToFiles, MoveFile, MoveMember, ParameterEdit, RenameSymbol, ReplaceRange, ReplaceSnippet, RetargetForwarderCallers, RunTest, SplitProjectByFolder, SummaryComment, SyncTypeAndFilename, TypedMember, UndoChange, UsingDirective, WriteFile; Experimental: ApplyMethodCodeTransform
- **S24** Advanced: AddCancellationToken, Asyncify, AsyncifyLoop, BridgeAsyncMethods, BulkComment, ClearAsyncMigrationCandidateFlags, ConvertAnonymousToNamed, EventHandlersToAsync, ExtractEventHandlers, ExtractMembers, GenerateClassesFromJson, GenerateDefaultConfigJson, GenerateHttpClient, GetPublicApiSurface, Inline, InlineClass, InterpolateString, Introduce, IntroduceParameterObject, InvertAssignments, MoveType, PropagateCancellationToken, RunScanDetector, ScanAsyncMigrationCandidates, SubAgent, SubAgentEval, SyncInterface, UpliftCallers, WrapRange; Basic: AnalyzerRules, ApplyDiff, ApplyUnifiedDiff, Build, ChangeAccessibility, ChangeNamespace, ChangeSignature, ConstructorParameter, CreateFile, CreateProject, Declaration, DeleteFile, DeleteUnusedSymbol, EditSnippets, ExternalFileDrift, ExtractClassWithForwarders, ExtractLocalVariable, ExtractMethod, LoadSolution, McpServerControl, McpToolsetControl, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, MoveAllTypesToFiles, MoveFile, MoveMember, NamedArguments, ParameterEdit, ProjectDoc, QualifyCrefs, RenameSymbol, ReplaceRange, ReplaceSnippet, RetargetForwarderCallers, RetryFailedChanges, RunTest, SemanticFindReplace, SplitProjectByFolder, SummaryComment, SyncTypeAndFilename, TagTestCategories, TypedMember, UndoChange, UsingDirective, WriteFile; Experimental: ApplyClassCodeTransform, ApplyFileCodeTransform, ApplyMethodCodeTransform, Generate
- **S25** Advanced: ConvertAnonymousToNamed, ExtractMembers, Inline, InlineClass, Introduce, IntroduceParameterObject, InvertAssignments, MoveType, SyncInterface, WrapRange; Basic: ApplyDiff, ApplyUnifiedDiff, ChangeAccessibility, ChangeNamespace, ChangeSignature, ConstructorParameter, CreateFile, Declaration, DeleteUnusedSymbol, EditSnippets, ExtractClassWithForwarders, ExtractLocalVariable, ExtractMethod, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, MoveAllTypesToFiles, MoveFile, MoveMember, NamedArguments, ParameterEdit, RenameSymbol, ReplaceRange, ReplaceSnippet, RetargetForwarderCallers, SemanticFindReplace, SummaryComment, SyncTypeAndFilename, TypedMember, UndoChange, UsingDirective, WriteFile
- **S26** Basic: Member, TypedMember
- **S27** Basic: Declaration, ModifyAttribute
- **S28** Advanced: BulkComment; Basic: SummaryComment
- **S29** Basic: ChangeSignature, Member, MoveMember, TypedMember
- **S30** Basic: ChangeNamespace, MoveFile
- **S31** Basic: ChangeSignature
- **S32** Advanced: ConvertAnonymousToNamed, ExtractMembers, Inline, InlineClass, Introduce, IntroduceParameterObject, InvertAssignments, MoveType, SyncInterface, WrapRange; Basic: ApplyDiff, ApplyUnifiedDiff, ChangeAccessibility, ChangeNamespace, ChangeSignature, ConstructorParameter, CreateFile, Declaration, EditSnippets, ExtractClassWithForwarders, ExtractLocalVariable, ExtractMethod, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, MoveAllTypesToFiles, MoveFile, MoveMember, ParameterEdit, RenameSymbol, ReplaceRange, ReplaceSnippet, RetargetForwarderCallers, SummaryComment, SyncTypeAndFilename, TypedMember, UndoChange, UsingDirective, WriteFile
- **S33** Basic: MoveFile
- **S34** Basic: MoveMember, QualifyCrefs
- **S35** Basic: ProjectDoc
- **S36** Advanced: ConvertAnonymousToNamed, ExtractMembers, Inline, InlineClass, Introduce, IntroduceParameterObject, InvertAssignments, MoveType, SyncInterface, WrapRange; Basic: ApplyDiff, ApplyUnifiedDiff, ChangeAccessibility, ChangeNamespace, ChangeSignature, ConstructorParameter, CreateFile, Declaration, EditSnippets, ExtractClassWithForwarders, ExtractLocalVariable, ExtractMethod, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, MoveAllTypesToFiles, MoveFile, MoveMember, ParameterEdit, RenameSymbol, ReplaceRange, ReplaceSnippet, RetargetForwarderCallers, SummaryComment, SyncTypeAndFilename, TypedMember, UndoChange, UsingDirective, WriteFile; Experimental: ApplyMethodCodeTransform
- **S37** Basic: ExtractClassWithForwarders
- **S38** Basic: RetargetForwarderCallers
- **S39** Basic: Member
- **S40** Basic: MoveMember
- **S41** Advanced: Asyncify, AsyncifyLoop, ExtractEventHandlers; Basic: ExtractMethod
- **S42** Basic: SemanticFindReplace
- **S43** Basic: ConstructorParameter, ParameterEdit
- **S44** Basic: RenameSymbol
- **S45** Basic: Declaration, ModifyModifier, MoveMember
- **S46** Basic: DeleteUnusedSymbol, Member
- **S47** Basic: TagTestCategories
- **S48** Advanced: Asyncify, AsyncifyLoop, BridgeAsyncMethods, EventHandlersToAsync, ExtractMembers, GenerateHttpClient, Inline, InlineClass, IntroduceParameterObject, MoveType, PropagateCancellationToken, ScanAsyncMigrationCandidates, SyncInterface, UpliftCallers; Basic: ChangeSignature, ConstructorParameter, DeleteUnusedSymbol, ExtractClassWithForwarders, Member, MoveMember, ParameterEdit, RetargetForwarderCallers, SyncTypeAndFilename; Experimental: ApplyClassCodeTransform, ApplyMethodCodeTransform, Generate
- **S49** Advanced: BulkComment, Inline; Basic: ChangeAccessibility, ChangeSignature, ConstructorParameter, Declaration, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, ParameterEdit, SummaryComment, TypedMember; Experimental: ApplyMethodCodeTransform
- **S50** Advanced: BulkComment; Basic: Member, SummaryComment
- **S51** Advanced: BulkComment, Inline; Basic: ChangeAccessibility, ChangeSignature, ConstructorParameter, Declaration, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, MoveMember, ParameterEdit, SummaryComment, TypedMember; Experimental: ApplyMethodCodeTransform
- **S52** Advanced: ConvertAnonymousToNamed, ExtractMembers, Inline, InlineClass, Introduce, IntroduceParameterObject, InvertAssignments, MoveType, RunScanDetector, SyncInterface, WrapRange; Basic: ApplyDiff, ApplyUnifiedDiff, ChangeAccessibility, ChangeNamespace, ChangeSignature, ConstructorParameter, CreateFile, Declaration, EditSnippets, ExtractClassWithForwarders, ExtractLocalVariable, ExtractMethod, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, MoveAllTypesToFiles, MoveFile, MoveMember, ParameterEdit, RenameSymbol, ReplaceRange, ReplaceSnippet, RetargetForwarderCallers, SummaryComment, SyncTypeAndFilename, TypedMember, UndoChange, UsingDirective, WriteFile; Experimental: Generate
- **S53** Advanced: Asyncify, AsyncifyLoop, BridgeAsyncMethods, BulkComment, ConvertAnonymousToNamed, EventHandlersToAsync, ExtractEventHandlers, ExtractMembers, GenerateHttpClient, Inline, InlineClass, InterpolateString, Introduce, IntroduceParameterObject, InvertAssignments, MoveType, PropagateCancellationToken, RunScanDetector, ScanAsyncMigrationCandidates, SyncInterface, UpliftCallers, WrapRange; Basic: ApplyDiff, ApplyUnifiedDiff, ChangeAccessibility, ChangeNamespace, ChangeSignature, ConstructorParameter, CreateFile, Declaration, DeleteUnusedSymbol, EditSnippets, ExtractClassWithForwarders, ExtractLocalVariable, ExtractMethod, Member, MethodSignature, ModifyAttribute, ModifyBaseType, ModifyEnum, ModifyModifier, MoveAllTypesToFiles, MoveFile, MoveMember, ParameterEdit, RenameSymbol, ReplaceRange, ReplaceSnippet, RetargetForwarderCallers, SummaryComment, SyncTypeAndFilename, TypedMember, UndoChange, UsingDirective, WriteFile; Experimental: ApplyClassCodeTransform, ApplyMethodCodeTransform, Generate
- **S54** Basic: Git, GitRemote
- **S55** Basic: Git
- **S56** Basic: LoadSolution

## Classification of the 89 Basic members (plan_resolver_write_residue, closed 2026-12-11)

Source: the plan's Grounding (read from source at `00c09160`, nothing run) and its Done lines for Steps 1-23. Every member of the "Basic writing tools" table above is in exactly one class below: 35 migrated + 10 A fixed + 6 B + 2 E + 36 approved exceptions = 89. Reconciled by walking the table row by row; no member is missing or counted twice, and every migrated member name in Steps 16-23 matches a table row (file and member name).

This section does not re-verify behaviour. The evidence for each fix is the new test class named in its step of [plan_resolver_write_residue](../../plans/closed/plan_resolver_write_residue.md) (each written to fail first, Q17) and the step's commit; the baseline numbers below are the ratchet's, which counts picks and says nothing about whether a remaining pick is correct. A baseline line that is still present for a fixed member (listed per row) means the guarded or deliberately kept form of the pick remains, not that the defect remains.

### Migrated onto shared helpers or list patterns (35)

| Step (commit) | Members |
| --- | --- |
| 16 (`63aa7ab3`), 5 | `ExtractionSolutionOps.AddImplDocumentAsync`, `ExtractionSolutionOps.ForwardMethodsAsync`, `MemberExtractionEngine.LoadClassAsync`, `MemberExtractionEngine.RenameSentinelBackAsync` (all `NameTargetLookup.RequireSingle`); `MemberExtractionEngine.RefuseSharedMutableState` (H2) |
| 17 (`85ce6635`), 6 | `CopyAndObsoleteCallerRewrite.CollectUsedTypes`, `.LeftIsOldNamespace`, `.PlanFileEditsAsync` (count 2 to 1); `CopyAndObsoleteEdits.CollectUsings`; `CopyAndObsoleteMigration.ReferencedRewrittenAsync`, `.FirstReferenceLineAsync` (all H1) |
| 18 (`9b9b8825`), 4 | `CallBindingCheck.CaptureDocumentAsync` (H1), `CallBindingCheck.Describe` (list pattern), `MoveMemberUsings.BuildMissingUsingsEdit` (H1), `MoveSetEdgeAnalyzer.AnalyzeCoreAsync` (H1) |
| 19 (`f72f6869`), 4 | `StaticConversionEdits.FindInstanceStateUses`, `TestCategoryTaggingEngine.TryGetCategoryName`, `TestCategoryTaggingEngine.Resolve`, `CrefQualifier.QualifyDocumentAsync` (count 2 to 1) (all H1) |
| 20 (`1a17d256`), 3 | `MemberMoveEngine.ValidateFieldMap` (H2; now Ambiguous for several same-named fields), `MemberMoveEngine.MoveInstanceMembersAsync`, `MemberMoveEngine.PreviewInstanceMoveCallSitesAsync` (list patterns) |
| 21 (`123f7893`), 7 | `SemanticReplaceEngine.DescribeDeclaration`, `.GetInverseAliasTargets`, `.IsPassThrough`, `.GetRecordPrimaryParameter`; `SnippetSymbolLocator.FindNamedSymbolInSnippetAsync`; `FixtureFieldIntroducer.FindInitializationSourceAsync` (list patterns); `FixtureFieldIntroducer.TryAddPlanAsync` (H2) |
| 22 (`8798a734`), 4 | `MemberEditEngine.ResolveInsertAnchorIndex`, `MemberEditEngine.ReplaceMemberWithAdditionsAsync`, `SignatureEditEngine.FindInterfaceDeclarationOfPairAsync`, `AddMemberCallBindingCheck.LocateNewMembersAsync` (list patterns) |
| 23 (`23abe969`), 2 | `ForwarderSiteRetargeter.ResolveInstanceReceiver`, `SymbolNotFoundDetail.FindContainerFileAsync` (list patterns) |

Total 5 + 6 + 4 + 4 + 3 + 7 + 4 + 2 = 35 (4 `RequireSingle`, 13 H1, 3 H2, 15 list patterns). Note: `MemberMoveEngine.MoveInstanceMembersAsync` also carried the suspected receiver defect (a same-named type in another namespace, T17); it was reproduced and fixed in Step 6 (`a8ce6735`, `f47b6fed`), then its count-guarded picks became list patterns in Step 20.

### A: real wrong-target write defects, fixed (10)

| Member | Defect | Fixed by (commit) | Baseline line now |
| --- | --- | --- | --- |
| `StructuralRefinementEngine.SafeDeleteSymbolAsync` | partial type with two parts in one file: first part deleted, not the selected one | Step 4 (`f4a569d2`) | 2 (was 4) |
| `SignatureEditEngine.RemoveConstructorParameterAsync` | expression-bodied constructor dropped before the count; `int a, b;` removed whole | Step 5 (`2153a047`) | 3 (unchanged) |
| `ChangeSignaturePrimaryConstructor.FindTypeWithPrimaryConstructor` | ignored `containerName` and `contextSnippet` | Step 5 (`2153a047`) | 1 (unchanged) |
| `MemberMoveEngine.MoveMembersToBaseTypeAsync` | ignored `targetFilePath` for a partial base | Step 6 (`a8ce6735`, `f47b6fed`) | none |
| `AttributeTextEditBuilder.ParseAttributeList` | `[A][B]`: only the first list written | Step 7 (`9efd2061`) | none |
| `DeclarationModifierEngine.AddAttributeAsync` | same, success reported | Step 7 (`9efd2061`) | none |
| `DeclarationModifierEngine.ReplaceAttributeAsync` | first duplicate attribute replaced | Step 8 (`21e31201`) | none |
| `MemberEditEngine.ResolveReplaceTargetAsync` | snippet in a local function selected the outer method | Step 10 (`789e68a2`) | 1 (unchanged) |
| `MemberEditEngine.BuildRemovalCandidates` | same | Step 10 (`789e68a2`); Step 14 (`68f7756f`) added optional parameters | 1 (unchanged) |
| `SyntaxTargetResolver.ResolveBySnippetWithWarning` | nested same-named types: outer one won | Step 10 (`789e68a2`) | 3 (unchanged) |

Three A sites sit outside the 89 (not in the Basic table above; `ExtractConstantSafeAsync` is in the Advanced-only table, `ApplyAttributeBatchAsync` and `NamedArgumentsEngine.ResolveTargetAsync` carry no baseline line):

| Site | Fixed by (commit) | Note |
| --- | --- | --- |
| `DeclarationModifierEngine.ApplyAttributeBatchAsync` | Step 7 (`9efd2061`, add side), Step 8 (`21e31201`, replace and remove parity) | extra new attributes were dropped; first duplicate replaced |
| `MsToolAugmentEngine.ExtractConstantSafeAsync` | Step 13 (`a702873d`) | Advanced `Introduce` only; reopens plan 4 Q20 under plan 5 Q2; Ambiguous rows built by hand |
| `NamedArgumentsEngine.ResolveTargetAsync` | Step 11 (`a266442c`) | minimal refusal (Q9): an id declared at several distinct source locations is Ambiguous; converting one declaration is not built (declaring-project parameter, INBOX line and `// TODO:` in place) |

Not reproduced: none. No Done line of Steps 1-23 records a fix dropped under Q17; T17 (suspected `MoveInstanceMembersAsync` receiver, not an A site) was reproduced and fixed in Step 6.

### B: wrong refusal or message (6)

| Member | Disposition |
| --- | --- |
| `NameTargetLookup.RequireSingleCore` | fixed: Step 2 (`e2ac61b9`) keeps the partial parts (`RequireSingleWithParts`), Step 6 (`a8ce6735`, `f47b6fed`) uses them so a member in a second part is found; baseline 4 unchanged |
| `MsToolAugmentEngine.ExtractMethodSafeAsync` | fixed: Step 13 (`a702873d`) re-finds the source type by annotation; baseline 1 (was 2) |
| `CompilerErrorLookupHelper.DescribeCs0122Async` | marked: `// TODO:` at `CompilerErrorLookupHelper.cs:967` (Step 15, `3a30c7ef`); first-match pick in hint text only; INBOX line |
| `CompilerErrorLookupHelper.DescribeDuplicateDefinitionAsync` | marked: `// TODO:` at `CompilerErrorLookupHelper.cs:1117` (Step 15); INBOX line |
| `MoveSetPlanner.KeptNamespace` | marked: `// TODO:` at `MoveSetPlanner.cs:222` (Step 15); INBOX line |
| `SymbolNavigationEngine.GetFileUsingContextAsync` | marked: `// TODO:` at `SymbolNavigationEngine.cs:1041` (Step 15); INBOX line |

### E: unclear, settled by plan 5 Q11 (2)

Q11: an explicit `preferredTarget` is a filter, never a fallback; omitted stays D37. Step 14 (`68f7756f`) added `SyntaxTargetResolver.RequireTypeForExplicitClass`; `class` with no type declaration among the candidates is NotFound on the write callers (`SummaryComment` including `view`, `Member(remove)`). Read callers keep the fallback (Q30). Both baseline lines remain (1 each).

- `SyntaxTargetResolver.PreferKind`
- `BasicRefactoringEngine.ResolveSummaryTargetAsync`

### Approved exceptions to parent D6 (2) (36)

Fourteen excluded by Q31 after the readiness review, each with its rule:

| Member | Rule |
| --- | --- |
| `CompilerErrorLookupHelper.DescribeCallArityAsync` | error or hint text only |
| `DocumentationService.ReadFile` | document lookup (parent D3) |
| `CopyAndObsoleteCallerRewrite.FindNameConflicts`, `CopyAndObsoleteCallerRewrite.NamespaceExists`, `SymbolNavigationEngine.DescribeReadSelection`, `SignatureEditEngine.BuildCrefParameterList` | one possible element, no gain from a helper |
| `MemberMoveEngine.CompanionDisplayName`, `SnippetSymbolLocator.MapRecordParameterToProperty`, `SemanticReplaceEngine.ResolveBoolMemberAsync` (keeps its `// TODO:`), `SemanticReplaceEngine.CollectSitesAsync` | the picked symbol can be partial or overloaded, so H2 would refuse valid code, or the pick is an existence or collision test |
| `EditImpactSymbolDiff.FindTakenMember` | not a resolved symbol (reads parsed-text records) |
| `MemberMoveEngine.RequireNoUnmovedDependencies`, `MemberMoveEngine.SymbolsReferencedBy` | the `MoveMember` dependency precheck keeps its `// TODO:` (plan 4 Q18); an H1 null would turn an ambiguous reference into "no dependency" |
| `MoveMemberCallBindingCheck.BuildPlanAsync` | a gate that reports through returned messages; an H2 throw would bypass that channel |

Twenty-two with no lookup to migrate. The plan records only category counts for these (Q19, superseded by Q31), so the one-line reasons below were read from source at this step (2026-12-11) and are not a re-audit:

| Member | Reason |
| --- | --- |
| `DocumentLookup.TryResolveUniqueBareName` | document lookup (D3); takes two distinct paths and returns null unless exactly one |
| `ProjectLookup.FindProject` | project lookup (D3); already refuses same-named projects with different file paths, picks only among multi-target instances of one path |
| `ResultPager.Fit` | result paging; the pick is a payload budget decision, not a target |
| `ResultPager.LargestOf` | result paging; picks the largest serialized node |
| `ChangeNamespaceEngine.ShadowingFactsAsync` | fact text only; the first same-named type names a clash in a message |
| `CompilerErrorLookupHelper.DescribeMissingMemberAsync` | hint text only; the first candidate names a file in a hint |
| `MemberExtractionEngine.ResolveRoots` | error text only (Q3) |
| `SyntaxTargetResolver.BuildHintForCandidates` | hint text only; names the first candidate in an ambiguity hint |
| `SnippetErrorFormatter.BuildAmbiguous`, `SnippetErrorFormatter.BuildLooser` | error text only; the first match's tier is quoted in the message |
| `TypeNameLookup.MatchAsync` | ordering; sorts matches by first declaring reference path and span |
| `TypeNameLookup.BuildRowsAsync`, `DocCommentIdResolver.RequireSingle` | candidate rows of the shared resolvers; the first declaring reference of an already resolved symbol gives the row's file and line |
| `GitProcess.ResolveGitExecutablePath` | PATH order for an executable, not a symbol |
| `WorkspaceProjectManagementService.ResolveSolutionPathForRestore` | candidate path order for a solution file (D3 file lookup) |
| `WholeFileWriteService.ComposeNamespaceUpdateAsync` | document lookup by destination path (D3) and a namespace-name pick, not a symbol |
| `DocTrailerEngine.CloseDocCore` | not a lookup: docs path handling (Q23 non-lookup) |
| `EditImpactSymbolDiff.PairRenames` | not a lookup: pairs declaration records that are unique by shape (Q23 non-lookup) |
| `GitStatusRenameHints.ReadMovePairsFromBlob` | not a lookup: reads git blob text (Q23 non-lookup) |
| `MemberEditEngine.IsDeclarationStillPresentAsync` | existence test after an edit; keeps the local-function precedence on purpose (Step 10) |
| `SymbolNavigationEngine.GetMemberSourceAsync` | read path (reads are plan 4's); keeps the local-function precedence on purpose (Step 10) |
| `SyntaxTargetResolver.SelectForRead` | read caller; keeps the `preferredTarget` fallback (Q30) |

Counts: 14 + 22 = 36. Reasons by group for the 22: text only 6, ordering, paging and PATH order 5, D3 document and project lookups 3, not a lookup 3, read path or existence test 3, shared resolver rows 2.

### Baseline after plan 5

`docs/known-symbol-picks.txt` at HEAD (read 2026-12-11): 214 picks in 163 members, down from 262 picks in 201 members at `00c09160` (minus 48 picks and 38 members). The tables at the top of this finding are the snapshot at `00c09160` and are not rewritten. The 67 Advanced-only members stay baselined under plan 4 Q9.

## Root cause

Not traced per entry. The picks predate the rule; the older ratchet only matched name-keyed `First`/`Single` lambdas.

## Why it matters

A positional pick on a write path can edit the first of several matches without telling the caller.

## Recommendation

Decided: plan 5 takes the open Basic write sites its "Plan 5 inputs" name; Advanced and Experimental stay baselined (Q9). Done 2026-12-11: plan 5 read the rest of the Basic table (one classification pass), found 10 more real defects, and the whole table is classified in "Classification of the 89 Basic members". Open: nothing for the Basic table; the Advanced and Experimental members stay under plan 4 Q9.
