using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Advanced;

/// <summary>Builds typed arguments for a call to the ScanAsyncMigrationCandidates tool.</summary>
public sealed class ScanAsyncMigrationCandidatesCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "ScanAsyncMigrationCandidates";

    /// <summary>The <c>forceRescan</c> argument, passed as its wire string (<c>true</c> or <c>false</c>).</summary>
    public static CallArg<ScanAsyncMigrationCandidatesCallArgs> ForceRescan(string value) => new("forceRescan", value);

    /// <summary>The <c>minScore</c> argument.</summary>
    public static CallArg<ScanAsyncMigrationCandidatesCallArgs> MinScore(string value) => new("minScore", value);

    /// <summary>The <c>summarize</c> argument, passed as its wire string (<c>true</c> or <c>false</c>).</summary>
    public static CallArg<ScanAsyncMigrationCandidatesCallArgs> Summarize(string value) => new("summarize", value);

    /// <summary>The <c>pattern</c> argument, an <c>AsyncMigrationPattern</c> name.</summary>
    public static CallArg<ScanAsyncMigrationCandidatesCallArgs> Pattern(string value) => new("pattern", value);

    /// <summary>The <c>scope</c> argument.</summary>
    public static CallArg<ScanAsyncMigrationCandidatesCallArgs> Scope(string value) => new("scope", value);

    /// <summary>The <c>projectName</c> argument.</summary>
    public static CallArg<ScanAsyncMigrationCandidatesCallArgs> ProjectName(string value) => new("projectName", value);
}
