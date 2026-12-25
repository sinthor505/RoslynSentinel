using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tools.Experimental;

/// <summary>
/// The guard for the tool methods that still build their own envelope: a no-op success message,
/// or a refusal that propagates to the server's failure filter.
/// </summary>
internal static class EngineResultGuards
{
    /// <summary>
    /// Null to proceed with the engine's text; otherwise the no-op success envelope the tool returns as-is.
    /// A refusal is not caught here: <see cref="RefactoringToolHelpers.CheckEngineResult"/> throws it, and the
    /// server's failure filter maps it to the error envelope. Parameters are those of <see cref="RefactoringToolHelpers.CheckEngineResult"/>,
    /// plus the targeted file, carried on a refusal as a <see cref="SourceOutlineHint"/>.
    /// </summary>
    public static SentinelCallToolResult<object>? GuardEngineResult(DocumentEditResult result, string operationName, string subject, string hint, NoOpHandling noOp, RoslynSentinel.Common.Paths.FilePathWrapper filePath)
    {
        var fact = new SourceOutlineHint(filePath.ToString(), SourceOutlinePurpose.LocateMember);
        var message = RefactoringToolHelpers.CheckEngineResult(result, operationName, subject, hint, noOp, fact);
        return message is null ? null : new SentinelCallToolResult<object> { IsError = false, SuccessData = message };
    }
}
