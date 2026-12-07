namespace RoslynSentinel.Engines.Basic;

/// <summary>The declaration ChangeSignature would edit: whether it is a constructor and its parameters in order.</summary>
public sealed record ChangeSignatureTargetShape(bool IsConstructor, IReadOnlyList<MethodParameterInfo> Parameters)
{
    public int ParameterCount => Parameters.Count;
}
