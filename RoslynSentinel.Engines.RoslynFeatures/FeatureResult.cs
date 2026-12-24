using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.EditApplication;

namespace RoslynSentinel.Engines.RoslynFeatures;

public enum FeatureOutcome
{
    Changed,
    NoActionOffered,
    OptionsRequired,
    SelectorNoMatch,
    SelectorAmbiguous,
    ProviderNotFound,
    ProviderFailed,
    UnsupportedChange,
    PathAlreadyExists,
    CaseOnlyRename,
    DivergentLinkedTexts,
    MemberNotFound,
}

public sealed record ActionOffer(string Title, string? EquivalenceKey, bool RequiresOptions);

public sealed record FeatureResult
{
    public required FeatureOutcome Outcome { get; init; }
    public ProviderKey? Provider { get; init; }
    public DocumentChangeSet Changes { get; init; } = new();
    public IReadOnlyList<FilePathWrapper> DeletePaths { get; init; } = [];
    public bool CreatesFiles { get; init; }
    public IReadOnlyList<ActionOffer> Offers { get; init; } = [];
    public string? ProjectName { get; init; }
    public IReadOnlyList<string> OtherProjects { get; init; } = [];
    public IReadOnlyList<string> ConflictingProjects { get; init; } = [];
    public IReadOnlyList<string> UnknownNames { get; init; } = [];

    /// <summary>Exception type name only.</summary>
    public string? FailureType { get; init; }

    public int FixesApplied { get; init; }
}
