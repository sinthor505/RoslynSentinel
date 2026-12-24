using NUnit.Framework;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Support;

/// <summary>
/// Asserts the stable code, and optionally a distinguishing fragment of the message, of an <see cref="IOperationError"/>
/// (a ToolException or a wire ResultError). The code is the check: new tests call it without a fragment, for example
/// <c>ErrorAssert.Is(error, ToolErrorCode.X)</c>. A fragment is a message-text check that MessageTextRatchetTests counts;
/// keep it for existing callers and for tests whose subject is the wording itself.
/// </summary>
public static class ErrorAssert
{
    /// <summary>
    /// Asserts that <paramref name="error"/> is not null, that its ErrorCode equals <paramref name="expectedCode"/>
    /// (use the <see cref="FailureCode"/> constants), and, when <paramref name="distinguishingFragment"/> is given,
    /// that its Message contains it (ordinal comparison). Omit the fragment in new tests: it is a message-text check
    /// (counted by MessageTextRatchetTests) and stays only for existing callers and for tests whose subject is the wording.
    /// </summary>
    public static void Is(IOperationError? error, string expectedCode, string? distinguishingFragment = null)
    {
        Assert.That(error, Does.Not.Null, "Expected an IOperationError with code '" + expectedCode + "', but none was given.");
        var actualCode = error!.ErrorCode;
        var message = error.Message;
        Assert.That(
            actualCode,
            NUnit.Framework.Is.EqualTo(expectedCode),
            "Error code mismatch. expected: '" + expectedCode + "', actual: '" + actualCode + "'. Error message: " + message);
        if (distinguishingFragment is null)
        {
            return;
        }

        Assert.That(
            message.Contains(distinguishingFragment, StringComparison.Ordinal),
            NUnit.Framework.Is.True,
            "Error message does not contain fragment '" + distinguishingFragment + "'. Actual message: " + message);
    }
}
