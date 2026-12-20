using RoslynSentinel.Common;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Advanced;

/// <summary>Builds typed arguments for a call to the AddCancellationToken tool.</summary>
public sealed class AddCancellationTokenCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "AddCancellationToken";

    /// <summary>The <c>targets</c> argument, passed as its wire string (a JSON array of filePath/methodNames entries).</summary>
    public static CallArg<AddCancellationTokenCallArgs> Targets(string value) => new("targets", value);
}
