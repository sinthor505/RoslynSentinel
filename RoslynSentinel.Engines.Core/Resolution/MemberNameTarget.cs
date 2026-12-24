using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.Resolution;

/// <summary>A member name and the type that holds it, as one lookup target; <paramref name="ContainerName"/> may be blank.</summary>
public sealed record MemberNameTarget(string MemberName, string? ContainerName) : IOperationSuccess;
