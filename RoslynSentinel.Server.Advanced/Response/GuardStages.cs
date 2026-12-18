using System.Diagnostics;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Server.Advanced.Response;

/// <summary>Call-tool filters that can refuse a call: loop latch, argument validation and orientation breaker.</summary>
public static class GuardStages
{
    // Public, not internal: RoslynSentinel.Server.Advanced has no InternalsVisibleTo for its tests, so the Tests.Server fixtures call this directly.
    public static string OrientationBreakerFallbackText(Func<string, bool>? isCallable)
    {
        bool Callable(string toolName) => isCallable is null || isCallable(toolName);

        var searchCall = ToolCallHint.Call("Search", ("mode", "text"));
        var listingCalls = new List<string>();
        if (Callable("ListAll"))
        {
            listingCalls.Add(ToolCallHint.Call("ListAll", ("kind", "all")));
        }

        if (Callable("ListSolutionItems"))
        {
            listingCalls.Add(ToolCallHint.Call("ListSolutionItems", ("kind", "all")));
        }

        return listingCalls.Count == 0
            ? $"{searchCall} is DISABLED. No listing tool is callable on this surface."
            : $"{searchCall} is DISABLED. {string.Join(" or ", listingCalls)} lists what exists.";
    }

    internal static bool IsEmptyListAllResult(string? toolName, ModelContextProtocol.Protocol.CallToolResult result)
    {
        if (toolName != "ListAll")
        {
            return false;
        }

        // Typed read: the envelope recorded for this call carries the ListAll payload itself.
        if (ToolCallContext.Current?.Response?.UntypedSuccessData is RoslynSentinel.Services.Basic.Data.SymbolListResult list)
        {
            return list.Symbols.Count == 0;
        }

        foreach (var block in result.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>())
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(block.Text);
                var root = doc.RootElement;
                if (root.ValueKind == System.Text.Json.JsonValueKind.Object &&
                    root.TryGetProperty(WireKeys.SuccessData, out var data) &&
                    data.ValueKind == System.Text.Json.JsonValueKind.Object &&
                    data.TryGetProperty(System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(nameof(RoslynSentinel.Services.Basic.Data.SymbolListResult.Symbols)), out var symbols) &&
                    symbols.ValueKind == System.Text.Json.JsonValueKind.Array &&
                    symbols.GetArrayLength() == 0)
                {
                    return true;
                }
            }
            catch (System.Text.Json.JsonException)
            {
                // Continue if parse fails
            }
        }

        return false;
    }

    internal static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateOrientationBreakerFilter()
    {

        // Orientation breaker: after OrientationBreakerTripThreshold consecutive zero-match
        // Search(mode: text) calls (see PersistentWorkspaceManager.RecordSearchOutcome), restrict
        // tool calls to a small orienting allowlist until one of them succeeds. Exists because
        // agents repeatedly retry text search with reworded guesses instead of switching to
        // ListAllTool/GetFileOutlineTool, even though both the system prompt and Search(mode: text)'s own
        // zero-match response already say to do so -> see docs/current/plan-orientation-breaker.md.
        return next => new ModelContextProtocol.Server.McpRequestHandler<
            ModelContextProtocol.Protocol.CallToolRequestParams,
            ModelContextProtocol.Protocol.CallToolResult>(
            async (context, cancellationToken) =>
            {
                IAutomaticCircuitBreaker? automaticBreaker = null;
                var toolName = context.Params?.Name;

                try
                {
                    automaticBreaker = context.Server.Services?.GetService<IAutomaticCircuitBreaker>();

                    if (automaticBreaker is not null && automaticBreaker.IsTripped() &&
                        toolName is not ("ListAll" or "ListSolutionItems" or "GetFileOutline" or "ReadFile"))
                    {
                        // Name only tools this server can serve (the claude-lean allow-list hides ListAll/ListSolutionItems);
                        // no surface registered = every tool is callable.
                        var surface = context.Server.Services?.GetService<ActiveToolSurface>();
                        Func<string, bool>? isCallable = surface is null ? null : surface.IsCallable;
                        return BreakerFilters.BuildErrorResult(new ResultError(FailureCode.OrientationRequired, automaticBreaker.StateMessage(isCallable) ?? OrientationBreakerFallbackText(isCallable)));
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Orientation breaker pre-check failed: {ex}");
                }

                var result = await next(context, cancellationToken);

                try
                {
                    if (automaticBreaker is not null)
                    {
                        // Search(mode: text)'s own outcome is now recorded inline, from inside
                        // WorkspaceReadNavigationService.SearchSolutionTextTool itself, immediately after
                        // the match count is known -> not here. Recording it a second time here
                        // would double-count every call against the trip threshold. Every other
                        // Search mode (symbol/references/declaration-kind listings) never reaches
                        // that inline recording path, so only mode: text is excluded here - a
                        // successful Search(mode: symbol) etc. must still reset the breaker like
                        // any other tool.
                        var isTextSearch = toolName == "Search" &&
                            context.Params?.Arguments is { } args &&
                            args.TryGetValue("mode", out var modeArg) &&
                            modeArg.ValueKind == System.Text.Json.JsonValueKind.String &&
                            modeArg.GetString() == "text";

                        // A returned failure is read through ResponseRead (envelope, else body) even before ToolError (outside this
                        // filter) sets IsError: a failed call must not lift the breaker.
                        // An empty ListAllTool (nothing listed) is not orientation: it must not lift the breaker.
                        if (!isTextSearch && automaticBreaker.IsTripped() && result.IsError != true && !ResponseRead.IsError(result) && !IsEmptyListAllResult(toolName, result))
                        {
                            automaticBreaker.Reset();
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Orientation breaker post-check failed: {ex}");
                }

                return result;
            });
    }

    /// <summary>
    /// Creates the loop-latch stage: with <c>--loop-latch</c> on, a tool that failed the same way twice with no other tool
    /// succeeding in between is refused (not executed) until another tool succeeds, per caller agent id. Logic and semantics:
    /// <see cref="LoopLatchFilter"/>, <see cref="ToolLoopLatch"/>. The refusal names only callable tools, resolved from
    /// <see cref="ActiveToolSurface"/> as the orientation breaker does. Off: a pure pass-through.
    /// </summary>
    internal static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateLoopLatchFilter()
    {
        return next => new ModelContextProtocol.Server.McpRequestHandler<
            ModelContextProtocol.Protocol.CallToolRequestParams,
            ModelContextProtocol.Protocol.CallToolResult>(
            async (context, cancellationToken) =>
            {
                if (!LoopLatchOptions.Enabled)
                {
                    return await next(context, cancellationToken);
                }

                ToolLoopLatch? latch = null;
                Func<string, bool>? isCallable = null;
                try
                {
                    latch = context.Server.Services?.GetService<ToolLoopLatch>();
                    var surface = context.Server.Services?.GetService<ActiveToolSurface>();
                    isCallable = surface is null ? null : surface.IsCallable;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Loop latch lookup failed: {ex}");
                }

                return await LoopLatchFilter.InvokeAsync(
                    latch, ToolCallContext.Current?.AgentId, context.Params?.Name, isCallable, () => next(context, cancellationToken));
            });
    }

    /// <summary>
    /// Appends each parameter-alias note (see <see cref="ToolArgumentValidator.ApplyParameterAliases"/>)
    /// as its own trailing text block, so the model learns the declared parameter name without the
    /// response's first block - which other filters stamp and parse - being altered.
    /// </summary>
    internal static void AppendAliasNotes(
        ModelContextProtocol.Protocol.CallToolResult result,
        System.Collections.Generic.IReadOnlyList<string>? notes)
    {
        if (notes is null || notes.Count == 0)
            return;

        result.Content ??= [];
        foreach (var note in notes)
            result.Content.Add(new ModelContextProtocol.Protocol.TextContentBlock { Text = note });
    }

    /// <summary>
    /// Creates the argument pre-flight stage: first silently repairs a case-only parameter
    /// name mismatch (e.g. "filepath" -> "filePath"), then rejects a call whose arguments still
    /// cannot succeed as written, before the SDK's binder ever sees either.
    /// <para>
    /// Covers three dispatch-layer defects that no per-tool fix can reach -> an unknown parameter is
    /// silently discarded (the tool then runs on its defaults and reports <c>success:true</c> with
    /// the wrong result), a missing required parameter surfaces as a raw framework
    /// <c>ArgumentException</c> naming an internal "arguments dictionary", and a parameter name
    /// that is otherwise correct but differs from the declared one only by case is - absent the
    /// normalization pass - indistinguishable from the first defect, forcing an avoidable
    /// round-trip to fix a mistake the server could see and correct outright. See
    /// <see cref="ToolArgumentValidator"/> for the full analysis.
    /// </para>
    /// <para>
    /// Inner to the identity, echo, transcript, emit, telemetry, stamp and loop-latch stages (see
    /// <c>BuildCallToolFilterRegistrations</c>), so no stage that does work on the call runs for one that cannot succeed.
    /// </para>
    /// </summary>
    internal static McpRequestFilter<CallToolRequestParams, CallToolResult> CreateArgumentValidationFilter()
    {
        return next => new ModelContextProtocol.Server.McpRequestHandler<
            ModelContextProtocol.Protocol.CallToolRequestParams,
            ModelContextProtocol.Protocol.CallToolResult>(
            async (context, cancellationToken) =>
            {
                System.Collections.Generic.IReadOnlyList<string>? aliasNotes = null;
                try
                {
                    // proposal decision 3: a call is validated against the surface it started under; the schema itself is still read live from the tool collection; a throwing read is caught by the outer catch below and skips validation (the call runs unvalidated, as for any other validator exception).
                    var surface = context.Server.Services?.GetService<ToolSurfaceController>()?.Current;

                    ToolArgumentValidator.NormalizeParameterCase(
                        context.Server, context.Params?.Name, context.Params?.Arguments, surface: surface);

                    var enumNotes = ToolArgumentValidator.NormalizeEnumCase(
                        context.Server, context.Params?.Name, context.Params?.Arguments, surface: surface);
                    if (enumNotes is not null)
                        aliasNotes = enumNotes;

                    var aliasRenameNotes = ToolArgumentValidator.ApplyParameterAliases(
                        context.Server, context.Params?.Name, context.Params?.Arguments, surface: surface);
                    if (aliasRenameNotes is not null)
                        aliasNotes = enumNotes is null ? aliasRenameNotes : [.. (enumNotes ?? System.Array.Empty<string>()), .. aliasRenameNotes];

                    var legacySearchNotes = ToolArgumentValidator.ApplyLegacySearchReferencesKind(
                        context.Server, context.Params?.Name, context.Params?.Arguments);
                    if (legacySearchNotes is not null)
                        aliasNotes = aliasNotes is null ? legacySearchNotes : [.. aliasNotes, .. legacySearchNotes];

                    // Value-translating rewrites (grep/Read-shaped arguments) run after the renaming passes above
                    // and before the wrap/coerce passes. The solution root lets a text-mode Search path become a fileGlob.
                    var solutionRoot = context.Server.Services?.GetService<ISolutionProvider>()?.GetSolutionRoot();
                    var rewriteNotes = ToolArgumentValidator.ApplyArgumentRewrites(
                        context.Server, context.Params?.Name, context.Params?.Arguments, solutionRoot, surface: surface);
                    if (rewriteNotes is not null)
                        aliasNotes = aliasNotes is null ? rewriteNotes : [.. aliasNotes, .. rewriteNotes];

                    var wrapNotes = ToolArgumentValidator.WrapFlatBatchParameters(
                        context.Server, context.Params?.Name, context.Params?.Arguments, surface: surface);
                    if (wrapNotes is not null)
                        aliasNotes = aliasNotes is null ? wrapNotes : [.. aliasNotes, .. wrapNotes];

                    var coerceNotes = ToolArgumentValidator.CoerceStringToStructured(
                        context.Server, context.Params?.Name, context.Params?.Arguments, surface: surface);
                    if (coerceNotes is not null)
                        aliasNotes = aliasNotes is null ? coerceNotes : [.. aliasNotes, .. coerceNotes];

                    var validationSurface = context.Server.Services?.GetService<ActiveToolSurface>();
                    Func<string, bool>? validationIsCallable = validationSurface is null ? null : validationSurface.IsCallable;
                    var validationError = ToolArgumentValidator.Validate(
                        context.Server, context.Params?.Name, context.Params?.Arguments, validationIsCallable, surface: surface);

                    if (validationError is not null)
                    {
                        var rejection = BreakerFilters.BuildErrorResult(new ResultError(FailureCode.InvalidArgument, validationError));
                        // The notes describe corrections made to the arguments, but nothing ran: say so before them.
                        AppendAliasNotes(rejection, aliasNotes is { Count: > 0 }
                            ? ["The notes below describe corrections already made to your call. The call did not run because of the unknown parameter(s) above; resend it with the corrected names.", .. aliasNotes]
                            : aliasNotes);
                        return rejection;
                    }
                }
                catch (Exception ex)
                {
                    // A guardrail must never become the thing that blocks a valid call: if
                    // validation itself throws, fall through and let the call run as it would have.
                    Debug.WriteLine($"Tool argument validation filter failed: {ex}");
                }

                var result = await next(context, cancellationToken);

                // A separate trailing block, so the first block (which the echo filter stamps and
                // the domain-failure filter parses as JSON) is left untouched.
                AppendAliasNotes(result, aliasNotes);
                return result;
            });
    }
}
