namespace RoslynSentinel.Tools.Core.CallArgs;

/// <summary>One argument of a call to the tool that <typeparamref name="TTool"/> names.</summary>
/// <remarks>Declared in its target-home namespace while the file sits in Common (plan_render_hints_at_top_layer, D36).</remarks>
public readonly record struct CallArg<TTool>(string Name, string Value)
    where TTool : IToolCallArgs;
