namespace RoslynSentinel.Common.Envelope;

/// <summary>
/// The internal envelope key names of a tool response: the one definition every C# reader and writer uses.
/// Stamp keys stay on their stamps (HaltStamp, WorkspaceStaleStamp, TransportStamp, ToolCallEcho,
/// WirePathRewriter solutionRoot), not here.
/// </summary>
// TODO: stays in Common because Services.Basic (RenameSymbolView, NamedArgumentsResult), Services.Advanced SubAgentChildServerLauncher, AgentLoop and Common readers use it; re-check in 6e
public static class WireKeys
{
    public const string IsError = "isError";
    public const string SuccessData = "successData";
    public const string ErrorData = "errorData";
    public const string OtherData = "otherData";
    public const string ErrorCode = "errorCode";
    public const string Message = "message";
    public const string Hints = "hints";
    public const string LargeResult = "largeResult";
}
