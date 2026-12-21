namespace RoslynSentinel.Services.Advanced.Asyncify;

/// <summary>A single bridged-method target for <c>run_uplift</c>.</summary>
public class UpliftTarget
{
    /// <summary>Name of the Asyncify-bridge sync method whose callers should be uplifted.</summary>
    public string BridgedMethodName { get; set; } = "";
    /// <summary>Restrict caller scan to one project. null = entire solution.</summary>
    public string? ProjectName
    {
        get; set;
    }
    /// <summary>
    /// Optional Roslyn documentation-comment ID (e.g. <c>M:Avaal.Service.CommonSearch.search(System.String)</c>)
    /// that uniquely identifies the bridge symbol. When set, only callers of this exact overload are uplifted ->
    /// unrelated methods with the same name on other types are ignored. Copy from <c>ObsoleteCallerFinding.DocCommentId</c>.
    /// </summary>
    public string? SymbolId
    {
        get; set;
    }
}
