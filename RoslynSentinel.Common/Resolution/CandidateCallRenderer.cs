using System.Text.Json;

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Common.Resolution;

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

    /// <summary>The note for an automatic pick, with a call per alternative; null when there is nothing to say.</summary>
    public static OtherDataItem? RenderSelectionNote(SelectionFact fact, string toolName, IReadOnlyDictionary<string, JsonElement>? originalArguments)
    {
        if (fact.Others.Count == 0)
        {
            return null;
        }

        var alternatives = fact.Others.Select(other =>
        {
            var row = RenderRow(other, toolName, originalArguments);
            return row.Selects == false
                ? $"{row.Symbol} (no argument selects it; this reads it: {row.Call})"
                : $"{row.Symbol}: {row.Call}";
        });

        return new OtherDataItem(
            OtherDataItem.Sources.Resolution,
            $"Several declarations matched; this result is for {fact.Chosen}. Also matched - {string.Join("; ", alternatives)}",
            FindingSeverity.Info);
    }

    /// <summary>
    /// The note for call sites an explicit selection left out because they bind to other members of the family.
    /// <paramref name="narrowedBy"/> names the parameter that selected the target when it was not the container.
    /// </summary>
    public static string RenderHiddenFamilyNote(int count, IReadOnlyList<string> members, string toolName, string? narrowedBy = null)
    {
        var parameter = narrowedBy ?? ContainerParameterFor(toolName) ?? SelectorParameters.ContainerName;
        return $"{count} more call sites bind to other members of this family ({string.Join(", ", members)}); omit {parameter} to include them.";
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
        var arguments = new List<(string Name, string Value)> { ("filePath", row.FilePath) };
        if (originalArguments is not null && originalArguments.TryGetValue("reason", out var reason) && reason.ValueKind == JsonValueKind.String)
        {
            arguments.Add(("reason", ArgumentText(reason)));
        }

        if (row.Line > 0)
        {
            arguments.Add(("startLine", row.Line.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            arguments.Add(("endLine", (row.Line + OrientingLineCount - 1).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        return ToolCallHint.Call("ReadFile", arguments.ToArray());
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
