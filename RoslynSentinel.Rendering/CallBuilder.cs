using System.Linq;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tools.Core.CallArgs;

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

    /// <summary>Formats a hint as display text.</summary>
    /// <param name="hint">The hint to format.</param>
    public static string Format(ResponseHint hint) => ToolCallHint.Next(
        hint.Tool!,
        hint.Text,
        hint.Arguments is null
            ? Array.Empty<(string Name, string Value)>()
            : hint.Arguments.Select(pair => (Name: pair.Key, Value: pair.Value)).ToArray());
}
