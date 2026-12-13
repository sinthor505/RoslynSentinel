using Microsoft.Extensions.Logging;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>
/// Semantic find-replace with four operations. invertBoolean renames a bool property or field and
/// inverts its polarity at every site. replaceConstruction rewrites object-creation expressions of a
/// type into calls to a static factory method. removeNullForgiving deletes the redundant postfix ! on a
/// non-nullable property or field. replaceInvocation rewrites calls of one static method into another. All resolve symbols by docCommentId and rewrite with
/// fixed rules (not free-form templates). Edits go through the compile gate before applying.
/// Supports preview mode (list sites without writing) or apply mode (write the changes).
/// </summary>
public class SemanticFindReplaceService
{
    private readonly SemanticReplaceEngine _engine;
    private readonly ValidationEngine _validationEngine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ILogger _logger;
    private readonly ValidateAndApplyService _validateAndApply;

    public SemanticFindReplaceService(
        SemanticReplaceEngine engine,
        ValidationEngine validationEngine,
        IWorkspaceManager workspaceManager,
        ILogger logger,
        ValidateAndApplyService validateAndApply)
    {
        _engine = engine;
        _validationEngine = validationEngine;
        _workspaceManager = workspaceManager;
        _logger = logger;
        _validateAndApply = validateAndApply;
    }

    public async Task<SentinelCallToolResult<object>> SemanticFindReplaceTool(
        ToolCallReason reason,
        SemanticReplaceOperation operation,
        string symbol,
        SemanticReplaceMode mode,
        string? newName = null,
        string? factory = null,
        string? projectFilter = null,
        string? fileFilter = null,
        CancellationToken cancellationToken = default)
    {
        // Validate required parameters
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return InvalidArgument("symbol cannot be empty.");
        }

        switch (operation)
        {
            case SemanticReplaceOperation.replaceConstruction:
                if (string.IsNullOrWhiteSpace(factory))
                {
                    return InvalidArgument("factory cannot be empty for operation replaceConstruction. Pass the docCommentId of a static factory method, for example 'M:Ns.Factories.CreateType(System.Int32)'.");
                }

                break;
            case SemanticReplaceOperation.replaceInvocation:
                if (string.IsNullOrWhiteSpace(factory))
                {
                    return InvalidArgument("factory cannot be empty for operation replaceInvocation. Pass the docCommentId of the static method to call instead, for example 'M:Ns.Type.Method(System.Int32)'.");
                }

                break;
            case SemanticReplaceOperation.removeNullForgiving:
                if (!string.IsNullOrWhiteSpace(newName))
                {
                    return InvalidArgument("newName is not accepted for operation removeNullForgiving; it is used only by invertBoolean. Omit it.");
                }

                if (!string.IsNullOrWhiteSpace(factory))
                {
                    return InvalidArgument("factory is not accepted for operation removeNullForgiving; it is used only by replaceConstruction and replaceInvocation. Omit it.");
                }

                break;
            case SemanticReplaceOperation.invertBoolean:
                if (string.IsNullOrWhiteSpace(newName))
                {
                    return InvalidArgument("newName cannot be empty (required for operation invertBoolean).");
                }

                break;
            default:
                return InvalidArgument($"operation '{operation}' is not supported. Use invertBoolean, replaceConstruction, replaceInvocation or removeNullForgiving.");
        }

        // Call the engine
        SemanticReplaceOutcome outcome;
        try
        {
            outcome = operation switch
            {
                SemanticReplaceOperation.invertBoolean => await _engine.InvertBooleanAndRenameAsync(symbol, newName!, InvertBooleanProjectFilter(projectFilter), cancellationToken),
                SemanticReplaceOperation.replaceConstruction => await _engine.ReplaceConstructionAsync(symbol, factory!, projectFilter, cancellationToken),
                SemanticReplaceOperation.replaceInvocation => await _engine.ReplaceInvocationAsync(
                    symbol, factory!, projectFilter, InvocationMethodHint(), (symbolId, factoryId) => InvocationRetryCall(symbolId, factoryId, projectFilter), cancellationToken),
                _ => await _engine.RemoveNullForgivingAsync(symbol, projectFilter, fileFilter, cancellationToken),
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SemanticFindReplace {Operation} failed", operation);
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "SemanticFindReplace")
            };
        }

        // If there's an error, return it immediately
        if (outcome.Error is not null)
        {
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = outcome.Error
            };
        }

        var rewritten = outcome.Sites.Count(s => s.UnsupportedReason is null);
        var skipped = outcome.Sites.Count - rewritten;
        var (listedSites, skippedSitesNotListed) = CapSkippedSites(outcome.Sites);

        // Both factory-style rewrites report skipped sites the same way and write nothing when no site qualifies.
        var skipsSites = operation is SemanticReplaceOperation.replaceConstruction or SemanticReplaceOperation.replaceInvocation;

        // Preview mode: return sites without writing
        if (mode == SemanticReplaceMode.preview)
        {
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = operation switch
                {
                    SemanticReplaceOperation.replaceConstruction or SemanticReplaceOperation.replaceInvocation => new
                    {
                        mode = "preview",
                        rewritten,
                        skipped,
                        skippedSitesNotListed,
                        sites = listedSites
                    },
                    SemanticReplaceOperation.removeNullForgiving => new
                    {
                        mode = "preview",
                        sites = outcome.Sites,
                        filesChanged = outcome.Changes.Count
                    },
                    _ => new
                    {
                        mode = "preview",
                        sites = outcome.Sites
                    }
                }
            };
        }

        // A replaceConstruction or replaceInvocation apply with nothing to rewrite writes nothing and issues no changeId.
        if (skipsSites && outcome.Changes.Count == 0)
        {
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = new
                {
                    mode = "apply",
                    rewritten,
                    skipped,
                    skippedSitesNotListed,
                    filesChanged = 0,
                    message = operation == SemanticReplaceOperation.replaceConstruction
                        ? "No creation site could be rewritten, so nothing was written. See sites for the construction sites that were found and why each was skipped."
                        : "No call site could be rewritten, so nothing was written. See sites for the uses of the method that were found and why each was skipped.",
                    sites = listedSites
                }
            };
        }

        // A removeNullForgiving apply with no matching expression writes nothing and issues no changeId.
        if (operation == SemanticReplaceOperation.removeNullForgiving && outcome.Changes.Count == 0)
        {
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = new
                {
                    mode = "apply",
                    filesChanged = 0,
                    message = "No redundant null-forgiving '!' on this member was found in the selected projects and files, so nothing was written.",
                    sites = outcome.Sites
                }
            };
        }

        // Apply mode: validate and apply the changes
        var applyOutcome = await _validateAndApply.ValidateAndApplyAsync(
            _validationEngine,
            _workspaceManager,
            _logger,
            outcome.Changes,
            "SemanticFindReplace",
            dryRun: false,
            returnDiff: false,
            cancellationToken: cancellationToken);

        if (applyOutcome.Error is not null)
        {
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = applyOutcome.Error
            };
        }

        return new SentinelCallToolResult<object>
        {
            IsError = false,
            SuccessData = skipsSites
                ? new
                {
                    mode = "apply",
                    changeId = applyOutcome.ChangeId,
                    rewritten,
                    skipped,
                    skippedSitesNotListed,
                    sites = listedSites,
                    filesChanged = outcome.Changes.Count
                }
                : new
                {
                    mode = "apply",
                    changeId = applyOutcome.ChangeId,
                    sites = outcome.Sites,
                    filesChanged = outcome.Changes.Count
                }
        };
    }

    // The comma or semicolon separated project names as a list; null when none were given.
    private static IReadOnlyCollection<string>? InvertBooleanProjectFilter(string? projectFilter)
    {
        if (string.IsNullOrWhiteSpace(projectFilter))
        {
            return null;
        }

        var names = projectFilter.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return names.Length == 0 ? null : names;
    }

    /// <summary>Returns every rewritten site plus at most three skipped sites per distinct reason (first in order), and the count of skipped sites left out.</summary>
    private static (List<SemanticReplaceSite> Sites, int NotListed) CapSkippedSites(IEnumerable<SemanticReplaceSite> sites)
    {
        const int MaxSkippedPerReason = 3;
        var listed = new List<SemanticReplaceSite>();
        var perReason = new Dictionary<string, int>(StringComparer.Ordinal);
        var notListed = 0;
        foreach (var site in sites)
        {
            if (site.UnsupportedReason is null)
            {
                listed.Add(site);
                continue;
            }

            perReason.TryGetValue(site.UnsupportedReason, out var count);
            if (count < MaxSkippedPerReason)
            {
                perReason[site.UnsupportedReason] = count + 1;
                listed.Add(site);
            }
            else
            {
                notListed++;
            }
        }

        return (listed, notListed);
    }

    private static string InvocationMethodHint() =>
        $"Pass the id of a static method such as 'M:Ns.Type.Method(System.Int32)' (from {ToolCallHint.Call("Search", ("mode", "symbol"))}).";

    // This tool's own call with only the one id corrected; preview so the retry writes nothing.
    private static string InvocationRetryCall(string symbolId, string factoryId, string? projectFilter)
    {
        var pairs = new List<(string Name, string Value)> { ("operation", "replaceInvocation"), ("symbol", symbolId), ("factory", factoryId), ("mode", "preview") };
        if (!string.IsNullOrWhiteSpace(projectFilter))
        {
            pairs.Add(("projectFilter", projectFilter));
        }

        return ToolCallHint.Call("SemanticFindReplace", pairs.ToArray());
    }

    private static SentinelCallToolResult<object> InvalidArgument(string message) =>
        new SentinelCallToolResult<object>
        {
            IsError = true,
            ErrorData = new ResultError(ToolErrorCode.InvalidArgument, $"SemanticFindReplace: {message}")
        };
}
