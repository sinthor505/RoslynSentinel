using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the QuerySymbolRelationships tool.</summary>
public sealed class QuerySymbolRelationshipsCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "QuerySymbolRelationships";

    /// <summary>The <c>name</c> argument.</summary>
    public static CallArg<QuerySymbolRelationshipsCallArgs> Name(string value) => new("name", value);

    /// <summary>The <c>searchKind</c> argument, spelled as the enum member name.</summary>
    public static CallArg<QuerySymbolRelationshipsCallArgs> SearchKind(FindUsagesSearchKind value) => new("searchKind", value.ToString());
}
