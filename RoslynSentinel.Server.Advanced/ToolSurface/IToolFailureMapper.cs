using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Server.Advanced.ToolSurface;

/// <summary>
/// Maps an exception thrown by a tool method to the <see cref="ResultError"/> the server sends. Implemented in the
/// server, resolved by <see cref="SentinelToolFactory"/> at call time.
/// </summary>
// TODO: delete this interim interface; SentinelToolFactory is in the server now and can call the mapper directly.
public interface IToolFailureMapper
{
    /// <summary>Returns the error for <paramref name="exception"/>, thrown by the tool <paramref name="toolName"/>.</summary>
    ResultError Map(Exception exception, string toolName);
}
