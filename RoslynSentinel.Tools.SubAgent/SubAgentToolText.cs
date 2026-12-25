namespace RoslynSentinel.Tools.SubAgent;

/// <summary>
/// Tool text both SubAgent tools use.
/// DTO-EXEMPT: constant holder, not a data type
/// </summary>
internal static class SubAgentToolText
{
    /// <summary>Description of the shared <c>hostAlias</c> tool parameter.</summary>
    public const string HostAliasDescription = "Optional alias of a model host from eval-hosts.json (for example 112u or 85lms). Omit for the server's own host (--llm-base-url). " +
        "The host must answer GET <baseUrl>/models within 5 s and list the model, or the call is refused before anything is launched.";
}
