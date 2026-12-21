using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// The logic of the agent identity call-tool filter (<c>CreateAgentIdentityFilter</c> in
/// <see cref="Response.RecordStages"/>), kept out of the filter lambda so tests can drive it without
/// building an McpRequestContext. Public rather than internal because Server.Advanced has no InternalsVisibleTo for its tests.
/// </summary>
public static class AgentIdentityCapture
{
    /// <summary>Argument key holding the caller's agent id.</summary>
    public const string AgentIdKey = "_agentId";

    /// <summary>Argument key holding the caller's agent type.</summary>
    public const string AgentTypeKey = "_agentType";

    /// <summary>Argument key holding the host session id.</summary>
    public const string SessionIdKey = "_sessionId";

    // Tools whose not-found error can carry an evidence note (NotFoundEvidence): the argument naming what the call looks for in filePath. An unlisted tool gets no note.
    private static readonly Dictionary<string, string> MissingTermArgument = new(StringComparer.Ordinal)
    {
        ["GetMethodSource"] = "methodName",
        ["ReadFile"] = "memberName",
        ["Member"] = "memberName",
        ["MethodSignature"] = "methodName",
        ["ReplaceSnippet"] = "oldContent",
        ["ChangeAccessibility"] = "targetName",
        ["ModifyAttribute"] = "targetName",
        ["ModifyModifier"] = "targetName",
        ["ModifyEnum"] = "enumName",
    };

    // Tools with a filePath whose miss can be explained by a file effect but that name no mapped term.
    private static readonly HashSet<string> FilePathOnlyTools = new(StringComparer.Ordinal) { "GetFileOutline", "InspectSymbol" };

    // Symbol tools with no file to search: the argument naming the symbol, read only for the edit effect note (EditEffectEvidence). They
    // set MissingTerm but not TargetFilePath, so NotFoundEvidence (which needs a file) behaves as before for them.
    // InspectSymbol names no symbol either: its term is picked from the identifiers of contextSnippet by InspectSymbolTerm.
    // MoveMember is not in this map: its term is chosen from className and memberNames by MoveMemberTerm.
    private static readonly Dictionary<string, string> SymbolTermArgument = new(StringComparer.Ordinal)
    {
        ["LocateSymbol"] = "symbolName",
        ["RenameSymbol"] = "docCommentId",
        ["Search"] = "query",
    };

    /// <summary>
    /// Whether a call to <paramref name="toolName"/> can read the solution passed to <see cref="Enter"/>, so the filter
    /// awaits a snapshot only for those tools. Public for the same reason as the class.
    /// </summary>
    public static bool MayReadSolution(string? toolName) =>
        toolName is not null
        && (MissingTermArgument.ContainsKey(toolName)
            || SymbolTermArgument.ContainsKey(toolName)
            || FilePathOnlyTools.Contains(toolName) // includes InspectSymbol
            || toolName == "MoveMember");

    /// <summary>
    /// Removes the identity keys from <paramref name="arguments"/>, latches the operating mode and sets
    /// <see cref="OperationContext.Current"/> for this call. Never throws: this runs outside the echo stamp and the
    /// telemetry count, so a failure here would surface unstamped and uncounted. On failure the call runs with a null context.
    /// </summary>
    public static void Enter(
        string? toolName,
        IDictionary<string, JsonElement>? arguments,
        Func<long> currentSeq,
        Func<string?>? solutionRoot = null,
        Func<EditEffectIndex?>? editEffects = null,
        Func<Microsoft.CodeAnalysis.Solution?>? currentSolution = null,
        Func<bool?>? workspaceCurrent = null,
        Func<WireShapeKind?>? wireShape = null)
    {
        try
        {
            // Keys first, so a later failure here still leaves arguments the validation filter accepts.
            var agentId = TakeString(arguments, AgentIdKey);
            var agentType = TakeString(arguments, AgentTypeKey);
            var sessionId = TakeString(arguments, SessionIdKey);
            AgentOperatingModeOptions.ResolveOnce(agentId is not null);
            var fileTerm = toolName is not null && MissingTermArgument.TryGetValue(toolName, out var termArgument) ? ReadString(arguments, termArgument) : null;
            var inspected = fileTerm is null && toolName == "InspectSymbol"
                ? InspectSymbolTerm(arguments, TryGet(editEffects), sessionId, solutionRoot, currentSolution)
                : default;
            // Search names a symbol only in symbol mode; its text and declaration-listing modes put a pattern or filter in query.
            var symbolTerm = fileTerm is null && toolName == "MoveMember"
                ? MoveMemberTerm(arguments, TryGet(editEffects), sessionId)
                : fileTerm is null && toolName == "InspectSymbol"
                ? inspected.Term
                : fileTerm is null && toolName is not null && SymbolTermArgument.TryGetValue(toolName, out var symbolArgument)
                    && (toolName != "Search" || string.Equals(ReadString(arguments, "mode"), "symbol", StringComparison.OrdinalIgnoreCase))
                    // RenameSymbol's snippet route has no docCommentId; symbolName names the symbol there.
                    ? ReadString(arguments, symbolArgument) ?? (toolName == "RenameSymbol" ? ReadString(arguments, "symbolName") : null)
                    : null;
            var term = fileTerm ?? symbolTerm;
            var filePath = toolName is not null && (MissingTermArgument.ContainsKey(toolName) || FilePathOnlyTools.Contains(toolName)) ? ReadString(arguments, "filePath") : null;
            var lookup = term is not null || filePath is not null;
            OperationContext.Set(new OperationContext(agentId, agentType, toolName ?? string.Empty, ReadString(arguments, "reason"), currentSeq())
            {
                // Snapshot after the identity keys were taken out; the request's dictionary may change later.
                Arguments = arguments is null ? null : new Dictionary<string, JsonElement>(arguments),
                SessionId = sessionId,
                TargetFilePath = filePath,
                MissingTerm = term,
                QueriedType = term is null ? null : inspected.QueriedType ?? ReadString(arguments, SelectorParameters.ContainerName),
                SolutionRoot = lookup ? TryGetSolutionRoot(solutionRoot) : null,
                EditEffects = lookup ? TryGet(editEffects) : null,
                CurrentSolution = lookup ? currentSolution : null,
                WorkspaceCurrent = TryGetWorkspaceCurrent(workspaceCurrent),
                WireShape = wireShape?.Invoke() ?? WireShapeOptions.Selected,
            });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Agent identity capture failed: {ex}");
            OperationContext.Set(null);
        }
    }

    // Guarded on its own: a failed lookup must cost only the not-found note, not the caller's identity.
    private static string? TryGetSolutionRoot(Func<string?>? solutionRoot)
    {
        try
        {
            return solutionRoot?.Invoke();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Solution root lookup failed: {ex}");
            return null;
        }
    }

    // Guarded on its own: a failed lookup leaves WorkspaceCurrent unknown (null), which keeps the file-not-found text as it was.
    private static bool? TryGetWorkspaceCurrent(Func<bool?>? workspaceCurrent)
    {
        try
        {
            return workspaceCurrent?.Invoke();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Workspace state lookup failed: {ex}");
            return null;
        }
    }

    // Guarded on its own, like the solution root: a failed service lookup must cost only the effect note.
    private static T? TryGet<T>(Func<T?>? get) where T : class
    {
        try
        {
            return get?.Invoke();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Service lookup for the call context failed: {ex}");
            return null;
        }
    }

    // MoveMember names several members and the class they leave, but the context carries one term. Candidates, most specific first: each
    // member qualified by className (a recorded effect's display is container-qualified, so className acts as the container qualifier of
    // EditEffectEvidence's matching), then className alone (a renamed class). The first candidate with a recorded effect for this caller's
    // session or server instance wins; with none (or no index) the first candidate is used, so the term is stable.
    private static string? MoveMemberTerm(IDictionary<string, JsonElement>? arguments, EditEffectIndex? index, string? sessionId)
    {
        var className = ReadString(arguments, "className");
        var candidates = ReadStringArray(arguments, "memberNames").Select(m => className is null ? m : $"{className}.{m}").ToList();
        if (className is not null)
        {
            candidates.Add(className);
        }

        if (index is not null)
        {
            foreach (var candidate in candidates)
            {
                if (EditEffectEvidence.HasEffectFor(index, candidate, sessionId, ServerInstanceIdentity.Id))
                {
                    return candidate;
                }
            }
        }

        return candidates is [var first, ..] ? first : null;
    }

    // InspectSymbol names no symbol: contextSnippet is a source line such as "public int Bar(int x)". Its identifier tokens are candidates in
    // order; the first with a recorded effect for this caller's session or server instance wins. When the snippet matches filePath, the type
    // around the identifier is the queried type, and an effect on another type's member does not count. With none (or no index or snippet)
    // there is no term, so the call gets no effect note.
    private static readonly Regex IdentifierToken = new(@"[A-Za-z_]\w*", RegexOptions.CultureInvariant);

    private static (string? Term, string? QueriedType) InspectSymbolTerm(
        IDictionary<string, JsonElement>? arguments,
        EditEffectIndex? index,
        string? sessionId,
        Func<string?>? solutionRoot,
        Func<Microsoft.CodeAnalysis.Solution?>? currentSolution)
    {
        var snippet = ReadString(arguments, SelectorParameters.ContextSnippet);
        if (index is null || snippet is null)
        {
            return default;
        }

        foreach (Match match in IdentifierToken.Matches(snippet))
        {
            if (!EditEffectEvidence.HasEffectFor(index, match.Value, sessionId, ServerInstanceIdentity.Id))
            {
                continue;
            }

            var queriedType = TryGetEnclosingType(arguments, snippet, match.Value, solutionRoot, currentSolution);
            if (EditEffectEvidence.HasEffectFor(index, match.Value, sessionId, ServerInstanceIdentity.Id, queriedType))
            {
                return (match.Value, queriedType);
            }
        }

        return default;
    }

    // Null when the call's filePath and snippet determine no single type; a failure costs only the scoping of the note.
    private static string? TryGetEnclosingType(
        IDictionary<string, JsonElement>? arguments,
        string snippet,
        string name,
        Func<string?>? solutionRoot,
        Func<Microsoft.CodeAnalysis.Solution?>? currentSolution)
    {
        try
        {
            var filePath = ReadString(arguments, "filePath");
            var solution = TryGet(currentSolution);
            if (filePath is null || solution is null)
            {
                return null;
            }

            var root = TryGetSolutionRoot(solutionRoot);
            var fullPath = root is null || Path.IsPathRooted(filePath) ? filePath : Path.GetFullPath(Path.Combine(root, filePath));
            var document = DocumentLookup.FindDocumentOrNull(solution, fullPath);
            // The call context is set synchronously; a loaded document's tree and text are parsed on the calling thread.
            return document is null
                ? null
                : SnippetSymbolLocator.FindEnclosingTypeNameAsync(document, snippet, name, ReadString(arguments, SelectorParameters.LineBefore), ReadString(arguments, SelectorParameters.LineAfter))
                    .GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Enclosing type lookup for the call context failed: {ex}");
            return null;
        }
    }

    private static List<string> ReadStringArray(IDictionary<string, JsonElement>? arguments, string key)
    {
        var names = new List<string>();
        if (arguments is not null && arguments.TryGetValue(key, out var element) && element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } name)
                {
                    names.Add(name);
                }
            }
        }

        return names;
    }

    private static string? TakeString(IDictionary<string, JsonElement>? arguments, string key)
    {
        var value = ReadString(arguments, key);
        arguments?.Remove(key);
        return value;
    }

    private static string? ReadString(IDictionary<string, JsonElement>? arguments, string key)
    {
        if (arguments is null || !arguments.TryGetValue(key, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return element.GetString() is { Length: > 0 } text ? text : null;
    }
}
