namespace RoslynSentinel.Engines.Basic;

/// <summary>The declaration ChangeSignature would edit: whether it is a constructor and its parameters in order.</summary>
public sealed record ChangeSignatureTargetShape(bool IsConstructor, IReadOnlyList<MethodParameterInfo> Parameters)
{
    public int ParameterCount => Parameters.Count;

    /// <summary>
    /// A declaration snippet per parameter, in parameter order (null where none resolves back to it). Filled only when
    /// the shape is read with includeParameterSnippets; empty otherwise.
    /// </summary>
    public IReadOnlyList<SymbolDeclarationSnippet?> ParameterSnippets { get; init; } = [];
}
