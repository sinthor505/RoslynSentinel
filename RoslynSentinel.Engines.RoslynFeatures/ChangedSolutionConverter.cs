using Microsoft.CodeAnalysis;

namespace RoslynSentinel.Engines.RoslynFeatures;

public static class ChangedSolutionConverter
{
    public static Task<FeatureResult> ConvertAsync(Solution original, Solution changed, ProviderKey provider, string? solutionRoot, CancellationToken ct)
        => throw new NotImplementedException(); // TODO: implement (Step 4)
}
