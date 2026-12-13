using RoslynSentinel.Common;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Tools.Experimental;

/// <summary>
/// The envelope form of <see cref="RefactoringToolHelpers.CheckEngineResult"/>, for the tool methods
/// that still build their own envelope.
/// </summary>
internal static class EngineResultGuards
{
    /// <summary>
    /// Null to proceed with the engine's text; otherwise the envelope the tool returns as-is: the no-op
    /// success message, or the error. Parameters are those of <see cref="RefactoringToolHelpers.CheckEngineResult"/>.
    /// </summary>
    public static SentinelCallToolResult<object>? GuardEngineResult(DocumentEditResult result, string operationName, string subject, string hint, NoOpHandling noOp)
    {
        try
        {
            var message = RefactoringToolHelpers.CheckEngineResult(result, operationName, subject, hint, noOp);
            return message is null ? null : new SentinelCallToolResult<object> { IsError = false, SuccessData = message };
        }
        catch (ResultErrorException ex)
        {
            return new SentinelCallToolResult<object> { IsError = true, ErrorData = ex.Error };
        }
    }
}
