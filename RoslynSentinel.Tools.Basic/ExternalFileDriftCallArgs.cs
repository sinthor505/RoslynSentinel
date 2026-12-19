using RoslynSentinel.Common;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tools.Core.CallArgs;

namespace RoslynSentinel.Tools.Basic;

/// <summary>Builds typed arguments for a call to the ExternalFileDrift tool.</summary>
public sealed class ExternalFileDriftCallArgs : IToolCallArgs
{
    /// <summary>The tool's wire name.</summary>
    public static string ToolName => "ExternalFileDrift";

    /// <summary>The <c>operation</c> argument, spelled as the enum member name.</summary>
    public static CallArg<ExternalFileDriftCallArgs> Operation(ExternalFileDriftOperation value) => new("operation", value.ToString());

    /// <summary>The <c>acknowledgeScope</c> argument, spelled as the enum member name.</summary>
    public static CallArg<ExternalFileDriftCallArgs> AcknowledgeScope(ExternalFileDriftAcknowledgeScope value) => new("acknowledgeScope", value.ToString());

    /// <summary>The <c>entryIds</c> argument (CSV or JSON array).</summary>
    public static CallArg<ExternalFileDriftCallArgs> EntryIds(string value) => new("entryIds", value);
}
