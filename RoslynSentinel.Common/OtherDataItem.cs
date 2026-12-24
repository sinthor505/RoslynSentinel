using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Common;

public sealed record OtherDataItem(string Source, string Message, FindingSeverity Severity = FindingSeverity.Info)
{
    /// <summary>The typed next-step fact of this finding, rendered as a response hint; null when it has none. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IEngineHint? Fact { get; init; }

    /// <summary><paramref name="existing"/> followed by <paramref name="added"/> in a new list; <paramref name="existing"/> itself (null stays null) when there is nothing to add.</summary>
    public static List<OtherDataItem>? Merge(List<OtherDataItem>? existing, IReadOnlyList<OtherDataItem>? added)
    {
        if (added is null || added.Count == 0)
        {
            return existing;
        }

        var merged = existing is null ? [] : new List<OtherDataItem>(existing);
        merged.AddRange(added);
        return merged;
    }

    /// <summary>The finding that a bare file name resolved to the only loaded file with that name (<see cref="Sources.FileResolved"/>, severity Info).</summary>
    public static OtherDataItem FileResolved(string requestedPath, string resolvedPath)
        => new(Sources.FileResolved, $"'{requestedPath}' resolved to {resolvedPath} (the only loaded file with that name)", FindingSeverity.Info);

    /// <summary>Values of <see cref="Source"/>; each equals its constant's name.</summary>
    public static class Sources
    {
        public const string Member = nameof(Member);
        public const string DeleteUnusedSymbol = nameof(DeleteUnusedSymbol);
        public const string CreateFile = nameof(CreateFile);
        public const string Search = nameof(Search);
        public const string QuerySymbolRelationships = nameof(QuerySymbolRelationships);
        public const string GetTypeInfo = nameof(GetTypeInfo);
        public const string GetLargeResult = nameof(GetLargeResult);
        public const string RunTest = nameof(RunTest);
        public const string Build = nameof(Build);
        public const string Git = nameof(Git);
        public const string RunScanDetector = nameof(RunScanDetector);
        public const string ExtractMembers = nameof(ExtractMembers);
        public const string ApplyMethodCodeTransform = nameof(ApplyMethodCodeTransform);
        public const string McpToolsetControl = nameof(McpToolsetControl);
        public const string SubAgent = nameof(SubAgent);
        public const string ComprehensiveHealth = nameof(ComprehensiveHealth);
        public const string Resolution = nameof(Resolution);
        public const string FileResolved = nameof(FileResolved);
        public const string ParameterListResolved = nameof(ParameterListResolved);
        public const string ModifyAttribute = nameof(ModifyAttribute);
        public const string LargeRemoval = nameof(LargeRemoval);
        public const string MoveMemberRetarget = nameof(MoveMemberRetarget);
        public const string MoveMemberRetargetChangeId = nameof(MoveMemberRetargetChangeId);
        public const string NearMissAutoCorrect = nameof(NearMissAutoCorrect);
    }
}

/// <summary>A result payload that can carry <see cref="OtherDataItem"/> entries.</summary>
public interface IOtherDataResult
{
    /// <summary>The entries the result carries, or null when it has none.</summary>
    List<OtherDataItem>? OtherData { get; }

    /// <summary>A copy of this result with <paramref name="items"/> appended to its list.</summary>
    object WithOtherData(IReadOnlyList<OtherDataItem> items);
}

public enum FindingSeverity
{
    Info, Caution, Warning
}
