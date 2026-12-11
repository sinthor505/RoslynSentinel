namespace RoslynSentinel.Common.Resolution;

/// <summary>Names of the rules that exclude or pick a candidate.</summary>
public static class SelectionRules
{
    public const string Family = "Family";
    public const string IncludeTests = "IncludeTests";
    public const string TypeOverOwnConstructor = "TypeOverOwnConstructor";
    public const string Arity = "Arity";

    /// <summary>A type chosen over same-named members of other types, by the <c>class</c> setting or an explicit <c>preferredTarget: class</c>.</summary>
    public const string TypeOverMembers = "TypeOverMembers";
}

/// <summary>Outcome of one lookup, as recorded in a <see cref="ResolutionTrace"/>.</summary>
public static class ResolutionOutcomes
{
    public const string Resolved = "Resolved";
    public const string Ambiguous = "Ambiguous";
    public const string NotFound = "NotFound";
}

/// <summary>Names of the tool parameters that narrow a lookup.</summary>
public static class SelectorParameters
{
    public const string ContainerName = "containerName";
    public const string ContainingType = "containingType";
    public const string ContextSnippet = "contextSnippet";
    public const string LineBefore = "lineBefore";
    public const string LineAfter = "lineAfter";
    public const string PreferredTarget = "preferredTarget";
    public const string SymbolKind = "symbolKind";

    /// <summary>Every selector parameter name.</summary>
    public static IReadOnlyList<string> All { get; } = [ContainerName, ContainingType, ContextSnippet, LineBefore, LineAfter, PreferredTarget, SymbolKind];
}
