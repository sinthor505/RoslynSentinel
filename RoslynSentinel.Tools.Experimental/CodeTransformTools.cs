using System.ComponentModel;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Engines.Basic.SmallRefactors;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Engines.RoslynFeatures;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Tools.Experimental;

[McpServerToolType]
public class CodeTransformTools
{
    // ── shared engines ────────────────────────────────────────────────────────
    private readonly AntiPatternEngine _antiPatternEngine;
    private readonly ApiGenerationEngine _apiGenerationEngine;
    private readonly BasicRefactoringEngine _refactoringEngine;
    private readonly StaticConversionEngine _staticConversionEngine;
    private readonly MemberEditEngine _memberEditEngine;
    private readonly LogicSimplificationEngine _logicOptimizationEngine;
    private readonly AsyncOptimizationEngine _asyncOptimizationEngine;
    private readonly SyntaxUpgradeEngine _syntaxUpgradeEngine;
    private readonly CodeStyleEngine _codeStyleEngine;
    private readonly LogicSimplificationEngine _advancedLogicEngine;
    private readonly SyntaxModernizationEngine _modernizationEngine;
    private readonly CodeGenerationEngine _codeGenerationEngine;
    // ── apply_file_codetransform engines ────────────────────────────────────────────
    private readonly IDEStyleEngine _ideStyleEngine;
    private readonly CodeHealingEngine _codeHealingEngine;
    private readonly AdvancedRefactoringEngine _advancedRefactoringEngine;
    private readonly MsToolAugmentEngine _msToolAugmentEngine;
    private readonly DocumentationEngine _documentationEngine;
    private readonly SolutionStructureEngine _solutionStructureEngine;
    // ── apply_method_codetransform engines ──────────────────────────────────────────
    private readonly ThreadSafetyEngine _threadSafetyEngine;
    private readonly OutParamRefactoringEngine _outParamRefactoringEngine;
    private readonly LogicSimplificationEngine _codeFlowEngine;
    // ── apply_class_codetransform engines ───────────────────────────────────────────
    private readonly StructuralRefactoringEngine _advancedStructuralEngine;
    // ── generate engines ──────────────────────────────────────────────────────
    private readonly TestingEngine _testingEngine;
    private readonly PathDrivenTestEngine _pathDrivenTestEngine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ILogger<CodeTransformTools> _logger;
    // ── write path (only the transforms that write to disk) ──────────────────
    private readonly ValidationEngine _validationEngine;
    private readonly ValidateAndApplyService _validateAndApply;
    private readonly ActiveToolSurface? _activeToolSurface;
    private readonly RoslynFeatureRunner? _roslynFeatureRunner;
    private readonly ResultUnwrapEngine _resultUnwrapEngine;
    private const string UnwrapResultEnvelopeToolName = "UnwrapResultEnvelope";

    public CodeTransformTools(BasicRefactoringEngine refactoringEngine, StaticConversionEngine staticConversionEngine, MemberEditEngine memberEditEngine, LogicSimplificationEngine logicOptimizationEngine, AsyncOptimizationEngine asyncOptimizationEngine, SyntaxUpgradeEngine syntaxUpgradeEngine, CodeStyleEngine codeStyleEngine, LogicSimplificationEngine advancedLogicEngine, SyntaxModernizationEngine modernizationEngine, CodeGenerationEngine codeGenerationEngine, IDEStyleEngine ideStyleEngine, CodeHealingEngine codeHealingEngine, AdvancedRefactoringEngine advancedRefactoringEngine, MsToolAugmentEngine augmentEngine, DocumentationEngine documentationEngine, SolutionStructureEngine solutionStructureEngine, ThreadSafetyEngine threadSafetyEngine, OutParamRefactoringEngine outParamRefactoringEngine, LogicSimplificationEngine codeFlowEngine, StructuralRefactoringEngine advancedStructuralEngine, TestingEngine testingEngine, PathDrivenTestEngine pathDrivenTestEngine, IWorkspaceManager workspaceManager, ILogger<CodeTransformTools> logger, ApiGenerationEngine apiGenerationEngine, AntiPatternEngine antiPatternEngine, ValidationEngine validationEngine, ValidateAndApplyService validateAndApply, ResultUnwrapEngine resultUnwrapEngine, ActiveToolSurface? activeToolSurface = null, RoslynFeatureRunner? roslynFeatureRunner = null)
    {
        _roslynFeatureRunner = roslynFeatureRunner;
        _refactoringEngine = refactoringEngine;
        _staticConversionEngine = staticConversionEngine;
        _memberEditEngine = memberEditEngine;
        _logicOptimizationEngine = logicOptimizationEngine;
        _asyncOptimizationEngine = asyncOptimizationEngine;
        _syntaxUpgradeEngine = syntaxUpgradeEngine;
        _codeStyleEngine = codeStyleEngine;
        _advancedLogicEngine = advancedLogicEngine;
        _modernizationEngine = modernizationEngine;
        _codeGenerationEngine = codeGenerationEngine;
        _ideStyleEngine = ideStyleEngine;
        _codeHealingEngine = codeHealingEngine;
        _advancedRefactoringEngine = advancedRefactoringEngine;
        _msToolAugmentEngine = augmentEngine;
        _documentationEngine = documentationEngine;
        _solutionStructureEngine = solutionStructureEngine;
        _threadSafetyEngine = threadSafetyEngine;
        _outParamRefactoringEngine = outParamRefactoringEngine;
        _codeFlowEngine = codeFlowEngine;
        _advancedStructuralEngine = advancedStructuralEngine;
        _testingEngine = testingEngine;
        _pathDrivenTestEngine = pathDrivenTestEngine;
        _workspaceManager = workspaceManager;
        _logger = logger;
        _apiGenerationEngine = apiGenerationEngine;
        _antiPatternEngine = antiPatternEngine;
        _validationEngine = validationEngine;
        _validateAndApply = validateAndApply;
        _resultUnwrapEngine = resultUnwrapEngine;
        _activeToolSurface = activeToolSurface;
    }

    // ── 1. apply_file_codetransform ─────────────────────────────────────────────────
    [McpServerTool(Name = "ApplyFileCodeTransform")]
    [Produces(DataTag.ResultOnly)]
    [Description("Applies a file-wide code transformation. Call DescribeAdvancedToolOptions(\"apply_file_codetransform\") for the list of transform values.")]
    public async Task<SentinelCallToolResult<object>> ApplyFileCodeTransform([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Description("The transformation to apply. See DescribeAdvancedToolOptions(\"apply_file_codetransform\") for valid values.")][ExternalInputRequired(DataTag.DataType)] string transform, [Description("Only used by add_configure_await_false: true (default) appends .ConfigureAwait(false) to all awaits.")][ExternalInputRequired(DataTag.LibraryMode)] bool libraryMode = true, [Description("Only used by format_document_safe / sort_and_deduplicate_usings: true returns updated content without writing to disk.")][ToolOption(ToolOptionTag.Preview)] bool preview = false, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default)
    {
        try
        {
            FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
            switch (transform)
            {
                case "add_braces":
                    {
                        var r = await _syntaxUpgradeEngine.AddBracesAsync(resolvedFilePath, cancellationToken);
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = r.ToJsonSummary()
                        };
                    }

                case "cleanup_implicit_spans":
                    {
                        var r = await _syntaxUpgradeEngine.CleanupImplicitSpansAsync(resolvedFilePath, cancellationToken);
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = r.ToJsonSummary()
                        };
                    }

                case "convert_to_null_coalescing":
                    {
                        var r = await _logicOptimizationEngine.ConvertToNullCoalescingAsync(resolvedFilePath, cancellationToken);
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = r.ToJsonSummary()
                        };
                    }

                case "convert_to_pattern":
                    {
                        var r = await _modernizationEngine.ConvertToPatternAsync(resolvedFilePath, cancellationToken);
                        if (r.Outcome != EditOutcome.Modified)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                IsError = false,
                                SuccessData = $"No if/switch chains eligible for pattern-matching conversion found in '{resolvedFilePath}'."
                            };
                        }

                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = r.ToJsonSummary()
                        };
                    }

                case "convert_to_switch":
                    {
                        var r = await _logicOptimizationEngine.ConvertToSwitchAsync(resolvedFilePath, cancellationToken);
                        if (r.Outcome != EditOutcome.Modified)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                IsError = false,
                                SuccessData = $"No if-else chains eligible for switch expression conversion found in '{resolvedFilePath}'."
                            };
                        }

                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = r.ToJsonSummary()
                        };
                    }

                case "fix_mismatched_namespaces":
                    {
                        var r = await _solutionStructureEngine.FixMismatchedNamespacesAsync(resolvedFilePath, cancellationToken);
                        if (r.Outcome != EditOutcome.Modified)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                IsError = false,
                                SuccessData = $"No namespace/folder mismatches found in '{resolvedFilePath}'."
                            };
                        }

                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = r.ToJsonSummary()
                        };
                    }

                case "fix_thread_sleep":
                    {
                        try
                        {
                            var r = await _codeHealingEngine.FixThreadSleepAsync(resolvedFilePath, cancellationToken);
                            return new SentinelCallToolResult<object>()
                            {
                                IsError = false,
                                SuccessData = r.ToJsonSummary()
                            };
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "fix_thread_sleep unexpected exception for '{FilePathWrapper}'", resolvedFilePath);
                            return new SentinelCallToolResult<object>()
                            {
                                IsError = true,
                                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, $"fix_thread_sleep for '{resolvedFilePath}'")
                            };
                        }
                    }

                case "format_document_preview":
                    var result = await _refactoringEngine.FormatDocumentPreviewAsync(resolvedFilePath, cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result
                    };
                case "format_document_safe":
                    var result2 = await _msToolAugmentEngine.FormatDocumentSafeAsync(resolvedFilePath, preview, cancellationToken);
                    if (result2.IsError)
                    {
                        return new SentinelCallToolResult<object>() { IsError = true, ErrorData = new ResultError(result2.ErrorCode ?? FailureCode.Exception, result2.Error ?? "format_document_safe failed") };
                    }
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result2
                    };
                case "generate_xml_documentation_stubs":
                    {
                        var r = await _documentationEngine.GenerateXmlDocumentationStubsAsync(resolvedFilePath, cancellationToken);
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = r.ToJsonSummary()
                        };
                    }

                case "optimize_task_wait":
                    {
                        var result3 = await _advancedRefactoringEngine.OptimizeTaskWaitAsync(resolvedFilePath, cancellationToken);
                        if (result3.Outcome != EditOutcome.Modified)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                IsError = false,
                                SuccessData = $"No synchronous Task.Wait/.Result/.GetAwaiter().GetResult() patterns found in '{resolvedFilePath}'."
                            };
                        }

                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(result3.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "preview_add_missing_usings":
                    var result4 = await _msToolAugmentEngine.PreviewAddMissingUsingsAsync(resolvedFilePath, cancellationToken);
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = false,
                        SuccessData = result4
                    };
                case "add_configure_await_false":
                    {
                        var result5 = await _asyncOptimizationEngine.AddConfigureAwaitFalseAsync(resolvedFilePath, libraryMode, cancellationToken: cancellationToken);
                        if (result5.Outcome != EditOutcome.Modified)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                IsError = false,
                                SuccessData = $"No awaits missing .ConfigureAwait(false) found in '{resolvedFilePath}'."
                            };
                        }

                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(result5.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "remove_configure_await_false":
                    {
                        var result6 = await _asyncOptimizationEngine.RemoveConfigureAwaitFalseAsync(resolvedFilePath, cancellationToken: cancellationToken);
                        if (result6.Outcome != EditOutcome.Modified)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                IsError = false,
                                SuccessData = $"No .ConfigureAwait(false) calls found to remove in '{resolvedFilePath}'."
                            };
                        }

                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(result6.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "simplify_boolean_expressions":
                    {
                        var result7 = await _logicOptimizationEngine.SimplifyBooleanExpressionsAsync(resolvedFilePath, cancellationToken);
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result7
                        };
                    }

                case "simplify_member_access":
                    {
                        var result8 = await _ideStyleEngine.SimplifyMemberAccessAsync(resolvedFilePath, cancellationToken);
                        if (result8.Outcome != EditOutcome.Modified)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                IsError = false,
                                SuccessData = $"No qualified member access patterns found to simplify in '{resolvedFilePath}'."
                            };
                        }

                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result8
                        };
                    }

                case "simplify_verbosity":
                    {
                        var result9 = await _codeStyleEngine.SimplifyVerbosityAsync(resolvedFilePath, cancellationToken);
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result9
                        };
                    }

                case "sort_and_deduplicate_usings":
                    {
                        // Resolved from the wire value: resolvedFilePath roots a bare name, which the engine cannot tell from a real path.
                        var usingsTarget = await RoslynSentinel.Engines.Core.Resolution.WriteTargetResolver.ResolveAsync(_workspaceManager, filePath, cancellationToken);
                        var result17 = await _msToolAugmentEngine.SortAndDeduplicateUsingsAsync(usingsTarget.Path, !preview, cancellationToken);
                        if (result17 == null)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                IsError = false,
                                SuccessData = $"No unsorted or duplicate using directives found in '{resolvedFilePath}'."
                            };
                        }

                        if (result17.ErrorCode != null)
                        {
                            return new SentinelCallToolResult<object>() { IsError = true, ErrorData = new ResultError(result17.ErrorCode, result17.Error ?? "sort_and_deduplicate_usings failed to write") };
                        }

                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = usingsTarget.WithFinding(result17)
                        };
                    }

                case "upgrade_pattern_matching":
                    {
                        var result10 = await _syntaxUpgradeEngine.UpgradePatternMatchingAsync(resolvedFilePath, cancellationToken);
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result10
                        };
                    }

                case "upgrade_thread_safety":
                    {
                        var result11 = await _codeStyleEngine.FixDangerousLockAsync(resolvedFilePath, cancellationToken);
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result11
                        };
                    }

                case "upgrade_to_file_scoped_namespace":
                    {
                        var result12 = await _syntaxUpgradeEngine.UpgradeToFileScopedNamespaceAsync(resolvedFilePath, cancellationToken);
                        if (result12.Outcome != EditOutcome.Modified)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                IsError = false,
                                SuccessData = $"No block-scoped namespace declarations found in '{resolvedFilePath}'. File already uses file-scoped namespaces."
                            };
                        }

                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result12
                        };
                    }

                case "upgrade_to_modern_guards":
                    {
                        var result13 = await _syntaxUpgradeEngine.UpgradeToModernGuardsAsync(resolvedFilePath, cancellationToken);
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result13
                        };
                    }

                case "use_field_backed_properties":
                    {
                        var result14 = await _syntaxUpgradeEngine.UseFieldBackedPropertiesAsync(resolvedFilePath, cancellationToken);
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result14
                        };
                    }

                case "use_index_from_end":
                    {
                        var result15 = await _codeStyleEngine.UseIndexFromEndAsync(resolvedFilePath, cancellationToken);
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result15
                        };
                    }

                case CodeTransformCatalogues.UseIndexFromEndRoslyn:
                    return await UseIndexFromEndRoslynAsync(resolvedFilePath, cancellationToken);

                case "use_time_provider":
                    {
                        var result16 = await _codeStyleEngine.UseTimeProviderAsync(resolvedFilePath, cancellationToken);
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result16
                        };
                    }

                default:
                    return new SentinelCallToolResult<object>()
                    {
                        IsError = true,
                        ErrorData = new ResultError(FailureCode.InvalidArgument, $"Unknown transform '{transform}'. Valid values: add_braces, cleanup_implicit_spans, " + "convert_to_null_coalescing, convert_to_pattern, convert_to_switch, fix_mismatched_namespaces, " + "fix_thread_sleep, format_document_preview, format_document_safe, generate_xml_documentation_stubs, " + "optimize_task_wait, preview_add_missing_usings, add_configure_await_false, remove_configure_await_false, " + "simplify_boolean_expressions, simplify_member_access, simplify_verbosity, sort_and_deduplicate_usings, " + "upgrade_pattern_matching, upgrade_thread_safety, upgrade_to_file_scoped_namespace, " + "upgrade_to_modern_guards, use_field_backed_properties, use_index_from_end, " + $"{CodeTransformCatalogues.UseIndexFromEndRoslyn}, use_time_provider.")
                    };
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ApplyFileCodeTransform ({Transform}) failed", transform);
            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, $"ApplyFileCodeTransform ({transform})")
            };
        }
    }

    // Experimental smoke path (plan_roslyn_features_host_adapter Step 8): IDE0056 plus its fix through the Roslyn Features adapter; text only, nothing written.
    private async Task<SentinelCallToolResult<object>> UseIndexFromEndRoslynAsync(FilePathWrapper filePath, CancellationToken cancellationToken)
    {
        if (_roslynFeatureRunner is null)
        {
            return new SentinelCallToolResult<object>()
            {
                IsError = true,
                ErrorData = new ResultError(FailureCode.PreconditionNotMet, $"Transform '{CodeTransformCatalogues.UseIndexFromEndRoslyn}' needs the Roslyn Features adapter, which is not registered in this server.")
            };
        }

        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var result = await _roslynFeatureRunner.FixAllInDocumentAsync(document, ProviderKeys.UseIndexOperatorAnalyzer, ProviderKeys.UseIndexOperatorFixer, ActionSelectors.UseIndexOperatorFix, RoslynFeatureRunner.DefaultMaxFixes, cancellationToken);
        switch (result.Outcome)
        {
            case FeatureOutcome.Changed:
                return new SentinelCallToolResult<object>()
                {
                    IsError = false,
                    SuccessData = new DocumentEditResult
                    {
                        Outcome = EditOutcome.Modified,
                        FilePath = filePath,
                        UpdatedText = result.Changes.TryGetValue(filePath, out var text) ? text : string.Empty
                    }
                };
            case FeatureOutcome.NoActionOffered:
                return new SentinelCallToolResult<object>()
                {
                    IsError = false,
                    SuccessData = new DocumentEditResult { Outcome = EditOutcome.NoCandidatesFound, FilePath = filePath }
                };
            default:
                return new SentinelCallToolResult<object>()
                {
                    IsError = true,
                    ErrorData = FeatureResultErrors.ToResultError(result)
                };
        }
    }

    // ── 2. apply_method_codetransform ───────────────────────────────────────────────
    [McpServerTool(Name = "ApplyMethodCodeTransform")]
    [Produces(DataTag.ResultOnly)]
    [Description("Applies a method-scoped code transformation. convert_method_to_property writes the changed files; the other transforms return their result without writing. Call DescribeAdvancedToolOptions(\"apply_method_codetransform\") for the list of transform values.")]
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: direction is required for transform=convert_expression_body ("ToExpression" or "ToBlock"); unused by other transforms. Enforced at runtime, not by the schema.
    public async Task<SentinelCallToolResult<object>> ApplyMethodCodeTransform([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [ExternalInputRequired(DataTag.MethodName, required: true)] string methodName, [Description("The transformation to apply. See DescribeAdvancedToolOptions(\"apply_method_codetransform\") for valid values.")][ExternalInputRequired(DataTag.Transform)] string transform, [Description("Required for transform=convert_expression_body: \"ToExpression\" or \"ToBlock\". Unused by other transforms.")][ToolOption(ToolOptionTag.Direction)] string? direction = null, [Description(ToolParams.ContextSnippet)][Consumes(DataTag.ContextSnippet)] string? contextSnippet = null, [Consumes(DataTag.LineBefore)] string? lineBefore = null, [Consumes(DataTag.LineAfter)] string? lineAfter = null, [Description("Only used by transform=make_method_thread_safe: the lock field's name.")][ExternalInputRequired(DataTag.SymbolName)] string lockFieldName = "_lock", [Description("Only used by transform=convert_method_to_property: true validates the rewrite without writing any file.")][ToolOption(ToolOptionTag.Preview)] bool dryRun = false, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default)
    {
        try
        {
            FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
            switch (transform)
            {
                case "add_guard_clauses":
                    {
                        var r = await _logicOptimizationEngine.AddGuardClausesAsync(resolvedFilePath, methodName, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "add_guard_clauses", $"method '{methodName}' in '{resolvedFilePath}'", MethodLookupHint, NoOpHandling.Success($"No parameters eligible for guard clause insertion found in '{methodName}' in '{resolvedFilePath}'.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }

                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "convert_expression_body":
                    {
                        if (string.IsNullOrEmpty(direction))
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                IsError = true,
                                ErrorData = new ResultError(FailureCode.InvalidArgument, "direction is required for convert_expression_body. Valid values: ToExpression, ToBlock.")
                            };
                        }

                        var r = await _advancedStructuralEngine.ConvertExpressionBodyAsync(resolvedFilePath, methodName, direction, contextSnippet, lineBefore, lineAfter, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "convert_expression_body", $"method '{methodName}' in '{resolvedFilePath}'", $"Possible causes: member not found (verify name and file are correct), member already has the target body style, or contextSnippet did not uniquely match. Use {ToolCallHint.Call("GetFileOutline", ("filePath", resolvedFilePath))} to confirm the member exists.", NoOpHandling.Error($"convert_expression_body ({direction}) found nothing to convert for '{methodName}' in '{resolvedFilePath}'.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }

                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath,
                                r.Warnings is { Count: > 0 } ? [new OtherDataItem(OtherDataItem.Sources.ApplyMethodCodeTransform, string.Join(" ", r.Warnings), FindingSeverity.Caution)] : null)
                        };
                    }

                case "convert_lock_to_semaphore_slim":
                    {
                        var r = await _threadSafetyEngine.ConvertLockToSemaphoreSlimAsync(resolvedFilePath, methodName, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "convert_lock_to_semaphore_slim", $"method '{methodName}' in '{resolvedFilePath}'", MethodLookupHint, NoOpHandling.Success($"No lock statements found in '{methodName}' in '{resolvedFilePath}' to convert to SemaphoreSlim.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }

                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "convert_method_to_indexer":
                    {
                        var r = await _advancedStructuralEngine.ConvertMethodToIndexerAsync(resolvedFilePath, methodName, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "convert_method_to_indexer", $"method '{methodName}' in '{resolvedFilePath}'", $"The method must have exactly one parameter and return a value. Use {ToolCallHint.Call("GetFileOutline", ("filePath", resolvedFilePath))} to verify the method exists.", NoOpHandling.Error($"convert_method_to_indexer: method '{methodName}' not found or not eligible in '{resolvedFilePath}'.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }

                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                // Unlike the other transforms this one writes: it rewrites call sites across files, so returning one file's text is not enough.
                case "convert_method_to_property":
                    {
                        var r = await _memberEditEngine.ConvertMethodToPropertyAsync(resolvedFilePath, methodName, contextSnippet, lineBefore, lineAfter, cancellationToken);
                        if (r.Changes is not { Count: > 0 } changes)
                        {
                            return new SentinelCallToolResult<object>
                            {
                                IsError = true,
                                ErrorData = new ResultError(FailureCode.TargetIneligible, $"convert_method_to_property produced no changes for '{methodName}' in '{resolvedFilePath}'.")
                            };
                        }

                        var affectedFiles = changes.Keys.ToList();
                        var apply = await _validateAndApply.ValidateAndApplyAsync(
                            _validationEngine, _workspaceManager, _logger, changes, "ApplyMethodCodeTransform",
                            dryRun: dryRun, cancellationToken: cancellationToken,
                            describeEditImpact: EditImpactGate.Describer(_workspaceManager, changes, _activeToolSurface));
                        if (apply.Error is not null)
                        {
                            return new SentinelCallToolResult<object> { IsError = true, ErrorData = apply.Error };
                        }

                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = AppliedChangeSummary.From(apply, affectedFiles, $"Converted method '{methodName}' to a get-only property and rewrote its call sites ({affectedFiles.Count} file(s)).", changedContent: changes, returnDiffDeclared: false)
                        };
                    }

                case "convert_out_params_to_value_tuple":
                    {
                        try
                        {
                            var result = await _outParamRefactoringEngine.ConvertOutParamsToValueTupleAsync(resolvedFilePath, methodName, cancellationToken);
                            if (result is null || result.IsError || result.Changes is not { Count: > 0 })
                            {
                                return new SentinelCallToolResult<object>
                                {
                                    IsError = true,
                                    ErrorData = new ResultError(result?.Code ?? FailureCode.Exception, $"convert_out_params_to_value_tuple failed for '{methodName}' in '{resolvedFilePath}'; nothing was written: {result?.Message}")
                                };
                            }

                            return new SentinelCallToolResult<object>
                            {
                                IsError = false,
                                SuccessData = result
                            };
                        }
                        catch (AmbiguousTargetException ex)
                        {
                            // TODO: no selector picks an overload for this transform
                            var candidates = ex.Candidates?.Select(candidate => candidate with { Selections = null }).ToList();
                            throw new AmbiguousTargetException(
                                ex.Message.Replace(" " + RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.CandidateCallSentence, string.Empty)
                                    + " Nothing was written; this transform reads only filePath and methodName, so no argument selects one of them.",
                                candidates)
                            {
                                Trace = ex.Trace
                            };
                        }
                    }
                case "convert_static_to_extension":
                    {
                        try
                        {
                            var r = await _logicOptimizationEngine.ConvertStaticToExtensionAsync(resolvedFilePath, methodName, cancellationToken);
                            if (EngineResultGuards.GuardEngineResult(r, "convert_static_to_extension", $"method '{methodName}' in '{resolvedFilePath}'", $"The method must be static and have at least one parameter to become the 'this' parameter. Use {ToolCallHint.Call("GetFileOutline", ("filePath", resolvedFilePath))} to verify.", NoOpHandling.Error($"convert_static_to_extension: method '{methodName}' not found or not eligible in '{resolvedFilePath}'.")) is { } outcomeGuard)
                            {
                                return outcomeGuard;
                            }

                            return new SentinelCallToolResult<object>()
                            {
                                IsError = false,
                                SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                            };
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "convert_static_to_extension unexpected exception for '{MethodName}' in '{FilePathWrapper}'", methodName, resolvedFilePath);
                            return new SentinelCallToolResult<object>
                            {
                                IsError = true,
                                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, $"convert_static_to_extension for '{methodName}' in '{resolvedFilePath}'")
                            };
                        }
                    }

                case "convert_switch_to_expression":
                    {
                        var r = await _syntaxUpgradeEngine.ConvertSwitchToExpressionAsync(resolvedFilePath, methodName, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "convert_switch_to_expression", $"method '{methodName}' in '{resolvedFilePath}'", MethodLookupHint, NoOpHandling.Success($"No switch statements eligible for switch expression conversion found in '{methodName}' in '{resolvedFilePath}'.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }

                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "convert_to_async_enumerable":
                    {
                        var r = await _asyncOptimizationEngine.ConvertToAsyncEnumerableAsync(resolvedFilePath, methodName, cancellationToken: cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "convert_to_async_enumerable", $"method '{methodName}' in '{resolvedFilePath}'", $"The method must return Task<List<T>> or Task<IEnumerable<T>>. Use {ToolCallHint.Call("GetFileOutline", ("filePath", resolvedFilePath))} to verify the method signature.", NoOpHandling.Error($"convert_to_async_enumerable: method '{methodName}' not found or not eligible in '{resolvedFilePath}'.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }

                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "extension_to_static":
                    {
                        var r = await _logicOptimizationEngine.ExtensionToStaticAsync(resolvedFilePath, methodName, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "extension_to_static", $"method '{methodName}' in '{resolvedFilePath}'", $"The method must be in a static class and have a 'this' parameter. Use {ToolCallHint.Call("GetFileOutline", ("filePath", resolvedFilePath))} to verify.", NoOpHandling.Error($"extension_to_static: method '{methodName}' not found or not an extension method in '{resolvedFilePath}'.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }

                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "generate_async_overload":
                    {
                        try
                        {
                            var r = await _asyncOptimizationEngine.GenerateAsyncOverloadAsync(resolvedFilePath, methodName, cancellationToken);
                            if (EngineResultGuards.GuardEngineResult(r, "generate_async_overload", $"method '{methodName}' in '{resolvedFilePath}'", $"The method must be synchronous and non-void. Use {ToolCallHint.Call("GetFileOutline", ("filePath", resolvedFilePath))} to verify the method exists and its signature.", NoOpHandling.Error($"generate_async_overload: method '{methodName}' not found or not eligible in '{resolvedFilePath}'.")) is { } outcomeGuard)
                            {
                                return outcomeGuard;
                            }

                            return new SentinelCallToolResult<object>
                            {
                                IsError = false,
                                SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                            };
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "generate_async_overload unexpected exception for '{MethodName}' in '{FilePathWrapper}'", methodName, resolvedFilePath);
                            return new SentinelCallToolResult<object>
                            {
                                IsError = true,
                                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, $"generate_async_overload for '{methodName}' in '{resolvedFilePath}'")
                            };
                        }
                    }

                case "make_method_static":
                    {
                        var r = await _staticConversionEngine.MakeMethodStaticAsync(resolvedFilePath, methodName, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "make_method_static", $"method '{methodName}' in '{resolvedFilePath}'", $"The method must not access instance members. Use {ToolCallHint.Call("GetFileOutline", ("filePath", resolvedFilePath))} to verify the method exists.", NoOpHandling.Error($"make_method_static: method '{methodName}' not found or not eligible in '{resolvedFilePath}'.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }

                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "make_method_thread_safe":
                    {
                        var r = await _threadSafetyEngine.MakeMethodThreadSafeAsync(resolvedFilePath, methodName, lockFieldName, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "make_method_thread_safe", $"method '{methodName}' in '{resolvedFilePath}'", $"Use {ToolCallHint.Call("GetFileOutline", ("filePath", resolvedFilePath))} to verify the method name (case-sensitive).", NoOpHandling.Error($"make_method_thread_safe: method '{methodName}' not found in '{resolvedFilePath}'.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }

                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "optimize_independent_awaits":
                    {
                        var r = await _asyncOptimizationEngine.OptimizeIndependentAwaitsAsync(resolvedFilePath, methodName, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "optimize_independent_awaits", $"method '{methodName}' in '{resolvedFilePath}'", MethodLookupHint, NoOpHandling.Success($"No sequential independent awaits found to parallelize in '{methodName}' in '{resolvedFilePath}'.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }

                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "optimize_to_value_task":
                    {
                        var r = await _asyncOptimizationEngine.OptimizeToValueTaskAsync(resolvedFilePath, methodName, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "optimize_to_value_task", $"method '{methodName}' in '{resolvedFilePath}'", $"The method must return Task or Task<T> and be async. Use {ToolCallHint.Call("GetFileOutline", ("filePath", resolvedFilePath))} to verify.", NoOpHandling.Error($"optimize_to_value_task: method '{methodName}' not found or not eligible in '{resolvedFilePath}'.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }

                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "reduce_block_depth":
                    {
                        var r = await _logicOptimizationEngine.ReduceBlockDepthAsync(resolvedFilePath, methodName, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "reduce_block_depth", $"method '{methodName}' in '{resolvedFilePath}'", MethodLookupHint, NoOpHandling.Success($"No deeply nested blocks found to flatten in '{methodName}' in '{resolvedFilePath}'.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }

                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "update_xml_docs_from_signature":
                    {
                        var r = await _refactoringEngine.UpdateXmlDocsFromSignatureAsync(resolvedFilePath, methodName, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "update_xml_docs_from_signature", $"method '{methodName}' in '{resolvedFilePath}'", MethodLookupHint, NoOpHandling.Success($"No XML doc parameters out of sync with the signature of '{methodName}' in '{resolvedFilePath}'.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }

                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "use_exception_expressions":
                    {
                        var r = await _syntaxUpgradeEngine.UseExceptionExpressionsAsync(resolvedFilePath, methodName, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "use_exception_expressions", $"method '{methodName}' in '{resolvedFilePath}'", MethodLookupHint, NoOpHandling.Success($"No if-throw guard patterns eligible for exception expression conversion found in '{methodName}' in '{resolvedFilePath}'.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }

                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                default:
                    return new SentinelCallToolResult<object>
                    {
                        IsError = true,
                        ErrorData = new ResultError(FailureCode.InvalidArgument, $"Unknown transform '{transform}'. Valid values: add_guard_clauses, convert_expression_body, " + "convert_lock_to_semaphore_slim, convert_method_to_indexer, convert_method_to_property, convert_out_params_to_value_tuple, " + "convert_static_to_extension, convert_switch_to_expression, convert_to_async_enumerable, " + "extension_to_static, generate_async_overload, make_method_static, make_method_thread_safe, " + "optimize_independent_awaits, optimize_to_value_task, reduce_block_depth, " + "update_xml_docs_from_signature, use_exception_expressions.")
                    };
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ApplyMethodCodeTransform ({Transform}) failed for '{MethodName}'", transform, methodName);
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, $"ApplyMethodCodeTransform ({transform})")
            };
        }
    }

    // Appended to a method-scope transform's failure when the engine itself failed (as opposed to finding nothing to
    // do). The guidance belongs to the tool layer; engines only report the outcome and a short reason.
    private static string MethodLookupHint => $"Use {ToolCallHint.Call("GetFileOutline", ("filePath", "<file path>"))} to verify the method exists in the file and that the solution is loaded.";
    private static string ClassLookupHint => $"Use {ToolCallHint.Call("GetFileOutline", ("filePath", "<file path>"))} to verify the class exists in the file and that the solution is loaded.";

    /// <summary>
    /// Builds the "filePath is required for {kind}" error for a codetransform switch case, distinguishing
    /// "no solution is loaded" (a precondition failure independent of what filepath was passed) from
    /// "the filepath argument itself was invalid" -> see FilePathWrapper.FailureReason.
    /// </summary>
    private ResultError BuildFilePathRequiredError(FilePathWrapper filePath, string kind)
    {
        return filePath.FailureReason == FilePathFailureReason.NoSolutionLoaded ? new ResultError(FailureCode.SolutionNotLoaded, SolutionNotLoadedMessage.ForFilePath(kind, _workspaceManager.LoadState)) : new ResultError(FailureCode.InvalidArgument, $"filePath is required for {kind}.");
    }

    private static SentinelCallToolResult<object> GeneratorFailure(string code, string error)
    {
        // NotFound is not produced here: the engines throw NotFoundException and the tool boundary maps it (ToolErrorMapper), which also
        // records the missing kind. This method only carries coded results such as TargetIneligible.
        var hint = code == FailureCode.TargetIneligible
                ? " Options: add a settable property or a primary constructor parameter, or pick another class."
                : "";
        return new SentinelCallToolResult<object>()
        {
            IsError = true,
            ErrorData = new ResultError(code, error + hint)
        };
    }

    // ── 3. apply_class_codetransform ────────────────────────────────────────────────
    [McpServerTool(Name = "ApplyClassCodeTransform")]
    [Produces(DataTag.ResultOnly)]
    [Description("Applies a class-scoped code transformation. Call DescribeAdvancedToolOptions(\"apply_class_codetransform\") for the list of transform values.")]
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: propertyName is required by transforms that target a specific property (e.g. convert_property_safe); unused by class-wide transforms. direction is required for transform=convert_property_safe ("ToFullProperty" or "ToAutoProperty"). Enforced at runtime, not by the schema.
    public async Task<SentinelCallToolResult<object>> ApplyClassCodeTransform([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [ExternalInputRequired(DataTag.ClassName)] string className, [Description("The transformation to apply. See DescribeAdvancedToolOptions(\"apply_class_codetransform\") for valid values.")][ExternalInputRequired(DataTag.Transform)] string transform, [Description("Required by transforms that target a single property (e.g. convert_property_safe). Unused by class-wide transforms.")][ExternalInputRequired(DataTag.PropertyName)] string? propertyName = null, [Description("Required for transform=convert_property_safe: \"ToFullProperty\" or \"ToAutoProperty\". Unused by other transforms.")][ToolOption(ToolOptionTag.Direction)] string? direction = null, [Description(ToolParams.ContextSnippet)][Consumes(DataTag.ContextSnippet)] string? contextSnippet = null, [Consumes(DataTag.LineBefore)] string? lineBefore = null, [Consumes(DataTag.LineAfter)] string? lineAfter = null, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default)
    {
        try
        {
            FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
            switch (transform)
            {
                case "add_validation_to_poco":
                    {
                        try
                        {
                            var r = await _apiGenerationEngine.AddValidationToPocoAsync(resolvedFilePath, className, cancellationToken);
                            if (EngineResultGuards.GuardEngineResult(r, "add_validation_to_poco", $"class '{className}' in '{resolvedFilePath}'", ClassLookupHint, NoOpHandling.Success($"All properties of '{className}' in '{resolvedFilePath}' already have validation attributes; nothing to add.")) is { } outcomeGuard)
                            {
                                return outcomeGuard;
                            }
                            return new SentinelCallToolResult<object>
                            {
                                IsError = false,
                                SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                            };
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "add_validation_to_poco unexpected exception for '{ClassName}' in '{FilePathWrapper}'", className, resolvedFilePath);
                            return new SentinelCallToolResult<object>
                            {
                                IsError = true,
                                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, $"add_validation_to_poco for '{className}' in '{resolvedFilePath}'")
                            };
                        }
                    }

                case "class_to_record":
                    {
                        var r = await _modernizationEngine.ClassToRecordAsync(resolvedFilePath, className, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "class_to_record", $"class '{className}' in '{resolvedFilePath}'", ClassLookupHint, NoOpHandling.Success($"Class '{className}' in '{resolvedFilePath}' is already in the target state; nothing to change.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }
                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "convert_abstract_to_interface":
                    {
                        try
                        {
                            var r = await _advancedStructuralEngine.ConvertAbstractClassToInterfaceAsync(resolvedFilePath, className, cancellationToken);
                            if (EngineResultGuards.GuardEngineResult(r, "convert_abstract_to_interface", $"class '{className}' in '{resolvedFilePath}'", ClassLookupHint, NoOpHandling.Success($"Class '{className}' in '{resolvedFilePath}' is already in the target state; nothing to change.")) is { } outcomeGuard)
                            {
                                return outcomeGuard;
                            }
                            return new SentinelCallToolResult<object>
                            {
                                IsError = false,
                                SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                            };
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "convert_abstract_to_interface unexpected exception for '{ClassName}' in '{FilePathWrapper}'", className, resolvedFilePath);
                            return new SentinelCallToolResult<object>
                            {
                                IsError = true,
                                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, $"convert_abstract_to_interface for '{className}' in '{resolvedFilePath}'")
                            };
                        }
                    }

                case "convert_property_safe":
                    {
                        var propName = propertyName ?? className;
                        if (string.IsNullOrEmpty(direction))
                        {
                            return new SentinelCallToolResult<object>
                            {
                                IsError = true,
                                ErrorData = new ResultError(FailureCode.InvalidArgument, "direction is required for convert_property_safe. Valid values: ToFullProperty, ToAutoProperty.")
                            };
                        }

                        var r = await _codeGenerationEngine.ConvertPropertySafeAsync(resolvedFilePath, propName, direction, contextSnippet, lineBefore, lineAfter, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "convert_property_safe", $"property '{propName}' in '{resolvedFilePath}'", ClassLookupHint, NoOpHandling.Success($"Property '{propName}' in '{resolvedFilePath}' is already in the target state; nothing to change.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }
                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "convert_property_to_methods":
                    {
                        var propName = propertyName ?? className;
                        var r = await _codeStyleEngine.ConvertPropertyToMethodsAsync(resolvedFilePath, propName, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "convert_property_to_methods", $"property '{propName}' in '{resolvedFilePath}'", ClassLookupHint, NoOpHandling.Success($"Property '{propName}' in '{resolvedFilePath}' is already in the target state; nothing to change.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }
                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "convert_to_background_service":
                    {
                        var r = await _solutionStructureEngine.ConvertToBackgroundServiceAsync(resolvedFilePath, className, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "convert_to_background_service", $"class '{className}' in '{resolvedFilePath}'", ClassLookupHint, NoOpHandling.Success($"Class '{className}' in '{resolvedFilePath}' is already in the target state; nothing to change.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }
                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "convert_to_source_generated_logging":
                    {
                        var r = await _modernizationEngine.ConvertToSourceGeneratedLoggingAsync(resolvedFilePath, className, cancellationToken);
                        if (r.Outcome == EditOutcome.NoCandidatesFound)
                        {
                            return new SentinelCallToolResult<object>
                            {
                                IsError = false,
                                SuccessData = $"No ILogger.Log calls found to convert to source-generated logging in '{className}' in '{resolvedFilePath}'."
                            };
                        }

                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "document_poco_fields":
                    {
                        var r = await _documentationEngine.DocumentPocoFieldsAsync(resolvedFilePath, className, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "document_poco_fields", $"class '{className}' in '{resolvedFilePath}'", ClassLookupHint, NoOpHandling.Success($"All properties of '{className}' in '{resolvedFilePath}' already have a [Description]; nothing to add.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }
                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "make_class_immutable":
                    {
                        var r = await _modernizationEngine.MakeClassImmutableAsync(resolvedFilePath, className, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "make_class_immutable", $"class '{className}' in '{resolvedFilePath}'", ClassLookupHint, NoOpHandling.Success($"Class '{className}' in '{resolvedFilePath}' is already immutable; nothing to change.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }
                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "record_to_class":
                    {
                        var r = await _modernizationEngine.RecordToClassAsync(resolvedFilePath, className, contextSnippet: contextSnippet, lineBefore: lineBefore, lineAfter: lineAfter, cancellationToken: cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "record_to_class", $"class '{className}' in '{resolvedFilePath}'", ClassLookupHint, NoOpHandling.Success($"Class '{className}' in '{resolvedFilePath}' is already in the target state; nothing to change.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }
                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "replace_constructor_with_factory":
                    {
                        var r = await _advancedStructuralEngine.ReplaceConstructorWithFactoryAsync(resolvedFilePath, className, contextSnippet, lineBefore, lineAfter, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "replace_constructor_with_factory", $"class '{className}' in '{resolvedFilePath}'", ClassLookupHint, NoOpHandling.Success($"Class '{className}' in '{resolvedFilePath}' is already in the target state; nothing to change.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }
                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "sort_members":
                    {
                        var r = await _memberEditEngine.SortMembersAsync(resolvedFilePath, className, cancellationToken: cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "sort_members", $"class '{className}' in '{resolvedFilePath}'", ClassLookupHint, NoOpHandling.Success($"Members of '{className}' in '{resolvedFilePath}' are already sorted; nothing to change.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }
                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case "upgrade_to_primary_constructor":
                    {
                        var r = await _syntaxUpgradeEngine.UpgradeToPrimaryConstructorAsync(resolvedFilePath, className, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "upgrade_to_primary_constructor", $"class '{className}' in '{resolvedFilePath}'", ClassLookupHint, NoOpHandling.Success($"Class '{className}' in '{resolvedFilePath}' is already in the target state; nothing to change.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }
                        return new SentinelCallToolResult<object>
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                default:
                    return new SentinelCallToolResult<object>
                    {
                        IsError = true,
                        ErrorData = new ResultError(FailureCode.InvalidArgument, $"Unknown transform '{transform}'. Valid values: add_validation_to_poco, class_to_record, " + "convert_abstract_to_interface, convert_property_safe, convert_property_to_methods, " + "convert_to_background_service, convert_to_source_generated_logging, document_poco_fields, " + "make_class_immutable, record_to_class, replace_constructor_with_factory, sort_members, " + "upgrade_to_primary_constructor.")
                    };
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ApplyClassCodeTransform ({Transform}) failed for '{ClassName}'", transform, className);
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, $"ApplyClassCodeTransform ({transform})")
            };
        }
    }

    // ── 4. generate ───────────────────────────────────────────────────────────
    [McpServerTool(Name = "Generate")]
    [Produces(DataTag.ResultOnly)]
    [Description("Generates new code for a type or method. Call DescribeAdvancedToolOptions(\"generate\") for the list of kind values, their required parameters, and return types.")]
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: filepath is required for every kind except generate_decorator_class. className/methodName/members/disambiguateLine requirements vary per kind -> see DescribeAdvancedToolOptions("generate"). Enforced at runtime, not by the schema.
    public async Task<SentinelCallToolResult<object>> Generate([Description("The kind of code to generate. See DescribeAdvancedToolOptions(\"generate\") for valid values.")] CodeTransformKind kind, [Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: false)] string? filepath = null, [Consumes(DataTag.ClassName)] string? className = null, [Consumes(DataTag.MethodName)] string? methodName = null, [Consumes(DataTag.MemberName)] string? members = null, [Description("Only used by kind=generate_decorator_class: the prefix for the generated decorator class name.")][ExternalInputRequired(DataTag.DecoratorPrefix)] string decoratorPrefix = "Logging", [Description("Only used by kind=generate_decorator_class: scopes the interface lookup to one project.")][ExternalInputRequired(DataTag.ProjectName)] string? projectName = null, [Description("For generate_path_driven_tests and generate_test_*: \"NUnit\" (default), \"xunit\", or \"mstest\".")][ExternalInputRequired(DataTag.Framework)] string framework = "NUnit", [Description("Only used by kind=generate_path_driven_tests: resolves an overloaded method target.")][ExternalInputRequired(DataTag.StartLine)] int? disambiguateLine = null, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default)
    {
        try
        {
            FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filepath);
            switch (kind)
            {
                case CodeTransformKind.add_benchmark_stub:
                    {
                        if (!resolvedFilePath.Validated)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = BuildFilePathRequiredError(resolvedFilePath, "add_benchmark_stub")
                            };
                        }

                        if (string.IsNullOrEmpty(className))
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = new ResultError(FailureCode.InvalidArgument, "className is required for add_benchmark_stub.")
                            };
                        }

                        if (string.IsNullOrEmpty(methodName))
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = new ResultError(FailureCode.InvalidArgument, "methodName is required for add_benchmark_stub.")
                            };
                        }

                        var r = await _testingEngine.AddBenchmarkStubAsync(resolvedFilePath, className, methodName, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(r, "add_benchmark_stub", $"'{className}.{methodName}' in '{resolvedFilePath}'", "Ensure the solution is loaded.", NoOpHandling.ErrorUnlessText($"add_benchmark_stub failed for '{className}.{methodName}' in '{resolvedFilePath}': file not found, class not found, or method not found.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }

                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = new SourceTransformResult(r.UpdatedText, false, false, resolvedFilePath)
                        };
                    }

                case CodeTransformKind.generate_constructor:
                    {
                        if (!resolvedFilePath.Validated)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = BuildFilePathRequiredError(resolvedFilePath, "generate_constructor")
                            };
                        }

                        if (string.IsNullOrEmpty(className))
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = new ResultError(FailureCode.InvalidArgument, "className is required for generate_constructor.")
                            };
                        }

                        var result = await _codeGenerationEngine.GenerateConstructorAsync(resolvedFilePath, className, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(result, "generate_constructor", $"class '{className}' in '{resolvedFilePath}'", "Ensure the solution is loaded.", NoOpHandling.ErrorUnlessText($"generate_constructor failed for '{className}' in '{resolvedFilePath}': file not found or class not found.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }

                        // DEFERRED (accepted 2026-10-22, finding #22): the generate_constructor success summary does not include the generated constructor text.
                        // Left as-is on purpose until scheduled (throw-migration); do not re-raise in reviews.
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result.ToJsonSummary()
                        };
                    }

                case CodeTransformKind.generate_decorator_class:
                    {
                        if (string.IsNullOrEmpty(className))
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = new ResultError(FailureCode.InvalidArgument, "className (the interface name) is required for generate_decorator_class.")
                            };
                        }

                        var result = await _codeGenerationEngine.GenerateDecoratorClassAsync(className, decoratorPrefix, projectName, cancellationToken);
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result
                        };
                    }

                case CodeTransformKind.generate_equality_overrides:
                    {
                        if (!resolvedFilePath.Validated)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = BuildFilePathRequiredError(resolvedFilePath, "generate_equality_overrides")
                            };
                        }

                        if (string.IsNullOrEmpty(className))
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = new ResultError(FailureCode.InvalidArgument, "className is required for generate_equality_overrides.")
                            };
                        }

                        var result = await _antiPatternEngine.GenerateEqualityOverridesAsync(resolvedFilePath, className, cancellationToken);
                        if (EngineResultGuards.GuardEngineResult(result, "generate_equality_overrides", $"class '{className}' in '{resolvedFilePath}'", "Ensure the solution is loaded.", NoOpHandling.ErrorUnlessText($"generate_equality_overrides failed for '{className}' in '{resolvedFilePath}': file not found or class not found.")) is { } outcomeGuard)
                        {
                            return outcomeGuard;
                        }

                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result.ToJsonSummary()
                        };
                    }

                case CodeTransformKind.generate_fluent_builder:
                    {
                        if (!resolvedFilePath.Validated)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = BuildFilePathRequiredError(resolvedFilePath, "generate_fluent_builder")
                            };
                        }

                        if (string.IsNullOrEmpty(className))
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = new ResultError(FailureCode.InvalidArgument, "className is required for generate_fluent_builder.")
                            };
                        }

                        try
                        {
                            var result = await _codeGenerationEngine.GenerateFluentBuilderAsync(resolvedFilePath, className, cancellationToken);
                            if (result.IsError)
                            {
                                return GeneratorFailure(result.Code!, result.Error!);
                            }
                            return new SentinelCallToolResult<object>()
                            {
                                IsError = false,
                                SuccessData = result
                            };
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "generate_fluent_builder failed for '{ClassName}' in '{FilePathWrapper}'", className, resolvedFilePath);
                            return new SentinelCallToolResult<object>()
                            {
                                IsError = true,
                                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, $"generate_fluent_builder for '{className}' in '{resolvedFilePath}'")
                            };
                        }
                    }

                case CodeTransformKind.generate_path_driven_tests:
                    {
                        if (!resolvedFilePath.Validated)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = BuildFilePathRequiredError(resolvedFilePath, "generate_path_driven_tests")
                            };
                        }

                        if (string.IsNullOrEmpty(methodName))
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = new ResultError(FailureCode.InvalidArgument, "methodName is required for generate_path_driven_tests.")
                            };
                        }

                        var result = await _pathDrivenTestEngine.GeneratePathDrivenTestsAsync(resolvedFilePath, methodName, framework, disambiguateLine, cancellationToken);
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result
                        };
                    }

                case CodeTransformKind.generate_repository_interface:
                    {
                        if (!resolvedFilePath.Validated)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = BuildFilePathRequiredError(resolvedFilePath, "generate_repository_interface")
                            };
                        }

                        if (string.IsNullOrEmpty(className))
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = new ResultError(FailureCode.InvalidArgument, "className is required for generate_repository_interface.")
                            };
                        }

                        var result = await _codeGenerationEngine.GenerateRepositoryInterfaceAsync(resolvedFilePath, className, cancellationToken);
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result
                        };
                    }

                case CodeTransformKind.generate_test_scaffold:
                    {
                        if (!resolvedFilePath.Validated)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = BuildFilePathRequiredError(resolvedFilePath, "generate_test_scaffold")
                            };
                        }

                        if (string.IsNullOrEmpty(className))
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = new ResultError(FailureCode.InvalidArgument, "className is required for generate_test_scaffold.")
                            };
                        }

                        var result = await _testingEngine.GenerateTestScaffoldAsync(resolvedFilePath, className, framework, cancellationToken);
                        if (result.IsError)
                        {
                            return GeneratorFailure(result.ErrorCode ?? FailureCode.Exception, result.Error!);
                        }
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result
                        };
                    }

                case CodeTransformKind.generate_test_skeleton:
                    {
                        if (!resolvedFilePath.Validated)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = BuildFilePathRequiredError(resolvedFilePath, "generate_test_skeleton")
                            };
                        }

                        if (string.IsNullOrEmpty(className))
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = new ResultError(FailureCode.InvalidArgument, "className is required for generate_test_skeleton.")
                            };
                        }

                        var result = await _testingEngine.GenerateTestSkeletonAsync(resolvedFilePath, className, framework, cancellationToken);
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result
                        };
                    }

                case CodeTransformKind.generate_to_string_safe:
                    {
                        if (!resolvedFilePath.Validated)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = BuildFilePathRequiredError(resolvedFilePath, "generate_to_string_safe")
                            };
                        }

                        if (string.IsNullOrEmpty(className))
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                ErrorData = new ResultError(FailureCode.InvalidArgument, "className (typeName) is required for generate_to_string_safe.")
                            };
                        }

                        IList<string>? memberList = members?.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(m => m.Trim()).Where(m => m.Length > 0).ToList();
                        var result = await _msToolAugmentEngine.GenerateToStringSafeAsync(resolvedFilePath, className, memberList, cancellationToken);
                        if (result.IsError)
                        {
                            return new SentinelCallToolResult<object>()
                            {
                                IsError = true,
                                ErrorData = new ResultError(result.ErrorCode ?? FailureCode.Exception, result.Error ?? "generate_to_string_safe failed.") { Facts = result.Facts }
                            };
                        }
                        return new SentinelCallToolResult<object>()
                        {
                            IsError = false,
                            SuccessData = result
                        };
                    }

                default:
                    return new SentinelCallToolResult<object>()
                    {
                        ErrorData = new ResultError(FailureCode.InvalidArgument, $"Unknown kind '{kind}'. Valid values: add_benchmark_stub, generate_constructor, " + "generate_decorator_class, generate_equality_overrides, generate_fluent_builder, " + "generate_path_driven_tests, generate_repository_interface, generate_test_scaffold, " + "generate_test_skeleton, generate_to_string_safe.")
                    };
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Generate ({Kind}) failed", kind);
            return new SentinelCallToolResult<object>()
            {
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, $"Generate ({kind})")
            };
        }
    }

    [McpServerTool(Name = UnwrapResultEnvelopeToolName)]
    [Produces(DataTag.ResultOnly)]
    [Description("Rewrites methods of a class that return the result envelope into methods that return the payload and throw on error, and wraps their tool forwarders in ToolCall.RunAsync. Each method is converted whole or listed in refused with the reason. Deleting a catch-all makes cancellation rethrow instead of returning a Cancelled envelope and drops that site's log arguments.")]
    public Task<SentinelCallToolResult<ResultUnwrapResult>> UnwrapResultEnvelope([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.ClassName, required: true)] string className, [Description("Methods to convert; omit for every method of the class that returns the result envelope.")][Consumes(DataTag.SymbolName)] string[]? methodNames = null, [Description("rejectAll (default): write nothing if any method is refused. keepValid: convert the methods that can be and report the rest.")] ExtractionErrorPolicy errorPolicy = ExtractionErrorPolicy.rejectAll, [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false, [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false, CancellationToken cancellationToken = default)
    => ToolCall.RunAsync(UnwrapResultEnvelopeToolName, _logger, async () =>
    {
        var plan = await _resultUnwrapEngine.PlanAsync(_workspaceManager.ResolveFromWire(filePath), className, methodNames, cancellationToken);
        if (plan.Converted.Count == 0 || (errorPolicy == ExtractionErrorPolicy.rejectAll && plan.Refused.Count > 0))
        {
            return new ResultUnwrapResult { Applied = null, Converted = [], Refused = plan.Refused };
        }

        var changes = new DocumentChangeSet(new Dictionary<FilePathWrapper, string>(plan.Changes));
        var apply = await _validateAndApply.ValidateAndApplyAsync(
            _validationEngine, _workspaceManager, _logger, changes, UnwrapResultEnvelopeToolName,
            dryRun: dryRun, returnDiff: returnDiff, cancellationToken: cancellationToken,
            describeEditImpact: EditImpactGate.Describer(_workspaceManager, changes, _activeToolSurface));
        if (apply.Error is not null)
        {
            throw new ResultErrorException(apply.Error);
        }

        var affectedFiles = changes.Keys.ToList();
        return new ResultUnwrapResult
        {
            Applied = AppliedChangeSummary.From(apply, affectedFiles, $"Unwrapped the result envelope of {plan.Converted.Count} method(s) of '{className}' ({affectedFiles.Count} file(s)).", changedContent: changes),
            Converted = plan.Converted,
            Refused = plan.Refused
        };
    });
}