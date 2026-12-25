using System.Linq;
using System.Text.Json;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Tools.Core.CallArgs;
using RoslynSentinel.Tools.Core.Hints;

namespace RoslynSentinel.Rendering;

/// <summary>Builds call hints and formats them for display.</summary>
public static class CallBuilder
{
    /// <summary>Builds a hint suggesting a call to <typeparamref name="TTool"/> with the given arguments.</summary>
    /// <typeparam name="TTool">The tool whose call arguments are supplied.</typeparam>
    /// <param name="context">Per-call render inputs.</param>
    /// <param name="purpose">Why the call is suggested.</param>
    /// <param name="arguments">Typed call arguments.</param>
    public static ResponseHint? Call<TTool>(RenderContext context, string purpose, params CallArg<TTool>[] arguments)
        where TTool : IToolCallArgs
    {
        if (!context.IsCallable(TTool.ToolName))
        {
            return null;
        }

        var values = new Dictionary<string, string>(arguments.Length, StringComparer.Ordinal);
        foreach (var argument in arguments)
        {
            values[argument.Name] = argument.Value;
        }

        return new ResponseHint(ResponseHintKind.NextCall, purpose) { Tool = TTool.ToolName, Arguments = values };
    }

    /// <summary>
    /// Builds a hint repeating the caller's own call with named values replaced or removed. Returns null when the tool or the original
    /// arguments are unknown, the tool is not callable, or the tool lacks a parameter in <paramref name="set"/>.
    /// </summary>
    /// <param name="context">Per-call render inputs; supplies the tool name and the caller's original arguments.</param>
    /// <param name="purpose">Why the call is suggested.</param>
    /// <param name="set">Argument values to set, replacing the original ones; new names are appended.</param>
    /// <param name="remove">Argument names to drop.</param>
    public static ResponseHint? SameCall(
        RenderContext context,
        string purpose,
        IReadOnlyDictionary<string, string> set,
        IReadOnlyCollection<string> remove)
    {
        var toolName = context.ToolName;
        if (string.IsNullOrEmpty(toolName) || context.CallArguments is null || !context.IsCallable(toolName))
        {
            return null;
        }

        if (set.Keys.Any(name => !CandidateCallRenderer.HasParameter(toolName, name)))
        {
            return null;
        }

        // The argument validator refuses validateOnApply:false where the profile hides the parameter, so that call would not run.
        if (set.TryGetValue("validateOnApply", out var validate) && validate == "false" && ToolCallHint.Current.IsHidden(toolName, "validateOnApply"))
        {
            return null;
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in context.CallArguments)
        {
            if (name == "reason" || remove.Contains(name) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                continue;
            }

            values[name] = value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
        }

        foreach (var (name, value) in set)
        {
            values[name] = value;
        }

        return new ResponseHint(ResponseHintKind.NextCall, purpose) { Tool = toolName, Arguments = values };
    }

    /// <summary>Formats a hint as display text.</summary>
    /// <param name="hint">The hint to format.</param>
    public static string Format(ResponseHint hint) => ToolCallHint.Next(
        hint.Tool!,
        hint.Text,
        hint.Arguments is null
            ? Array.Empty<(string Name, string Value)>()
            : hint.Arguments.Select(pair => (Name: pair.Key, Value: pair.Value)).ToArray());
}
