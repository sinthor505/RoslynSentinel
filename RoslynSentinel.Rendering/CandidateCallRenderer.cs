using System.Text.Json;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Tools.Core.Hints;

namespace RoslynSentinel.Rendering;

/// <summary>The parameter of each tool that names its target.</summary>
public static class TargetNameParameters
{
    /// <summary>Tool name to name parameter. A tool not listed has none (its target is picked by a snippet or not at all).</summary>
    public static IReadOnlyDictionary<string, string> All { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Search"] = "query",
        ["FindReferences"] = "symbolName",
        ["ReadFile"] = "memberName",
        ["Member"] = "memberName",
        ["GetMethodSource"] = "methodName",
        ["ChangeSignature"] = "methodName",
        ["GetCallGraph"] = "methodName",
        ["GetTypeInfo"] = "typeName",
        ["QuerySymbolRelationships"] = "name",
        ["TraceVariableLifetime"] = "variableName",
        ["SyncInterface"] = "interfaceName",
        ["Generate"] = "className",
        ["LocateSymbol"] = "symbolName",
        ["DeleteUnusedSymbol"] = "symbolName",
    };

    /// <summary>The name parameter of <paramref name="toolName"/>, or null when it has none.</summary>
    public static string? For(string toolName) => toolName is not null && All.TryGetValue(toolName, out var parameter) ? parameter : null;
}

/// <summary>Renders candidate rows and automatic picks as exact retry calls built from the original arguments.</summary>
public static class CandidateCallRenderer
{
    private const int OrientingLineCount = 20;

    // The tools whose name parameter reads a signature such as Run(int); the others compare the bare identifier.
    private static readonly string[] SignatureNameTools = ["GetMethodSource", "ChangeSignature", "Search", "FindReferences"];

    /// <summary>The parameter of <paramref name="toolName"/> that names a container, or null when it has none.</summary>
    public static string? ContainerParameterFor(string toolName)
        => HasParameter(toolName, SelectorParameters.ContainerName) ? SelectorParameters.ContainerName : null;

    /// <summary>Returns <paramref name="row"/> with its wire fields filled for <paramref name="toolName"/>.</summary>
    public static AmbiguousCandidate RenderRow(AmbiguousCandidate row, string toolName, IReadOnlyDictionary<string, JsonElement>? originalArguments)
    {
        var call = SelectingCall(row, toolName, originalArguments);
        return row with
        {
            Symbol = row.Symbol ?? DescribeSymbol(row),
            Call = call ?? OrientingCall(row, originalArguments),
            Selects = call is null ? false : null,
        };
    }

    /// <summary>The note for an automatic pick; null when there was no alternative. The alternatives are <see cref="RenderSelectionHints"/>.</summary>
    public static OtherDataItem? RenderSelectionNote(SelectionFact fact)
        => fact.Others.Count == 0
            ? null
            : new OtherDataItem(
                OtherDataItem.Sources.Resolution,
                $"Several declarations matched; this result is for {fact.Chosen}.",
                FindingSeverity.Info);

    /// <summary>
    /// One call hint per alternative of an automatic pick: the call that selects it, else a read of its lines (also when the
    /// selecting call would equal the call made). An alternative whose call is not callable gets none.
    /// </summary>
    public static IReadOnlyList<ResponseHint> RenderSelectionHints(SelectionFact fact, string toolName, IReadOnlyDictionary<string, JsonElement>? originalArguments, Func<string, bool> isCallable)
    {
        var hints = new List<ResponseHint>(fact.Others.Count);
        foreach (var other in fact.Others)
        {
            var symbol = other.Symbol ?? DescribeSymbol(other);
            var selecting = other.Selections is { Count: > 0 } selections ? SelectingArguments(selections, toolName, originalArguments) : null;
            var arguments = selecting?.Where(a => a.Key != "reason").ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal);
            var tool = toolName;
            var purpose = $"to get {symbol} instead.";
            if (arguments is null || RepeatsCall(arguments, originalArguments))
            {
                tool = "ReadFile";
                purpose = $"to read {symbol}; no {toolName} argument selects it.";
                arguments = OrientingArguments(other).ToDictionary(a => a.Name, a => a.Value, StringComparer.Ordinal);
            }

            if (isCallable(tool))
            {
                hints.Add(new ResponseHint(ResponseHintKind.NextCall, purpose) { Tool = tool, Arguments = arguments });
            }
        }

        return hints;
    }

    private static bool RepeatsCall(IReadOnlyDictionary<string, string> arguments, IReadOnlyDictionary<string, JsonElement>? originalArguments)
    {
        var original = (originalArguments ?? new Dictionary<string, JsonElement>())
            .Where(a => a.Key != "reason" && a.Value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            .ToList();
        return original.Count == arguments.Count
            && original.All(a => arguments.TryGetValue(a.Key, out var value) && value == ArgumentText(a.Value));
    }

    /// <summary>Whether <paramref name="toolName"/> takes <paramref name="parameterName"/>, or the catalog hides it.</summary>
    public static bool HasParameter(string toolName, string parameterName)
    {
        var catalog = ToolCallHint.Current;
        return catalog.TryGetParameters(toolName, out var parameters)
            && (parameters.Any(p => p.Name == parameterName) || catalog.IsHidden(toolName, parameterName));
    }

    // The retry built from the first selection this tool can express; null when it can express none.
    private static string? SelectingCall(AmbiguousCandidate row, string toolName, IReadOnlyDictionary<string, JsonElement>? originalArguments)
    {
        if (row.Selections is not { Count: > 0 } selections)
        {
            return null;
        }

        var arguments = SelectingArguments(selections, toolName, originalArguments);
        return arguments is null ? null : ToolCallHint.Call(toolName, arguments.Select(a => (a.Key, a.Value)).ToArray());
    }

    /// <summary>The arguments that pick the first selection this tool can express, echoing the original arguments; null when none can be expressed.</summary>
    public static IReadOnlyDictionary<string, string>? SelectingArguments(IReadOnlyList<CandidateSelection> selections, string toolName, IReadOnlyDictionary<string, JsonElement>? originalArguments)
    {
        if (selections.Count == 0)
        {
            return null;
        }

        var nameParameter = TargetNameParameters.For(toolName);
        var containerParameter = ContainerParameterFor(toolName);
        var fileParameter = HasParameter(toolName, "filePath") ? "filePath" : HasParameter(toolName, "filepath") ? "filepath" : null;

        // A tool with a name parameter that this call left out (Member addMember) names its target through the
        // container argument itself, so that argument is kept and no name or container value may replace it.
        var containerIsTarget = nameParameter is not null && originalArguments is not null && !originalArguments.ContainsKey(nameParameter);

        bool CanExpress(CandidateSelection s) =>
            (s.Name is null || (nameParameter is not null && !containerIsTarget && (!s.Name.Contains('(') || SignatureNameTools.Contains(toolName))))
            && (s.ContainerName is null || (containerParameter is not null && !containerIsTarget))
            && (s.ContextSnippet is null || HasParameter(toolName, SelectorParameters.ContextSnippet))
            && (s.LineBefore is null || HasParameter(toolName, SelectorParameters.LineBefore))
            && (s.PreferredTarget is null || HasParameter(toolName, SelectorParameters.PreferredTarget))
            && (s.SymbolKind is null || HasParameter(toolName, SelectorParameters.SymbolKind))
            && (s.LineNumber is null || HasParameter(toolName, "lineNumber"))
            && (s.FilePath is null || fileParameter is not null);

        if (selections.FirstInOrderOrDefault(CanExpress) is not { } selection)
        {
            return null;
        }

        // The retry call echoes every original argument by owner decision: the measured echoed values are small.
        var arguments = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in originalArguments ?? new Dictionary<string, JsonElement>())
        {
            var isTargetContainer = containerIsTarget && name == SelectorParameters.ContainerName;
            if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined || (SelectorParameters.All.Contains(name) && !isTargetContainer))
            {
                continue;
            }

            arguments[name] = ArgumentText(value);
        }

        void Set(string? parameter, string? value)
        {
            if (parameter is not null && value is not null)
            {
                arguments[parameter] = value;
            }
        }

        Set(nameParameter, selection.Name);
        Set(containerParameter, selection.ContainerName);
        Set(SelectorParameters.ContextSnippet, selection.ContextSnippet);
        Set(SelectorParameters.LineBefore, selection.LineBefore);
        Set(SelectorParameters.PreferredTarget, selection.PreferredTarget);
        Set(SelectorParameters.SymbolKind, selection.SymbolKind);
        Set("lineNumber", selection.LineNumber?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Set(fileParameter, selection.FilePath);

        return arguments;
    }

    // No selector can pick the row: a read of its lines, so the caller can see which declaration it is.
    private static string OrientingCall(AmbiguousCandidate row, IReadOnlyDictionary<string, JsonElement>? originalArguments)
    {
        var arguments = OrientingArguments(row);
        if (originalArguments is not null && originalArguments.TryGetValue("reason", out var reason) && reason.ValueKind == JsonValueKind.String)
        {
            arguments.Insert(1, ("reason", ArgumentText(reason)));
        }

        return ToolCallHint.Call("ReadFile", arguments.ToArray());
    }

    private static List<(string Name, string Value)> OrientingArguments(AmbiguousCandidate row)
    {
        var arguments = new List<(string Name, string Value)> { ("filePath", row.FilePath) };
        if (row.Line > 0)
        {
            arguments.Add(("startLine", row.Line.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            arguments.Add(("endLine", (row.Line + OrientingLineCount - 1).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        return arguments;
    }

    private static string ArgumentText(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();

    // For rows whose builder set no symbol: the signature, qualified by its container when it does not already name it.
    private static string DescribeSymbol(AmbiguousCandidate row)
    {
        var container = string.IsNullOrEmpty(row.ContainingType) ? row.ContainingNamespace : row.ContainingType;
        return string.IsNullOrEmpty(container) || row.Signature.Contains(container + ".", StringComparison.Ordinal)
            ? row.Signature
            : $"{container}.{row.Signature}";
    }
}
