using NUnit.Framework;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests;

/// <summary>
/// Pins the behaviour of <see cref="ErrorAssert.Is"/>: code first, then the optional message fragment, for both a
/// ToolException and a wire ResultError.
/// </summary>
[Parallelizable(ParallelScope.All)]
public class ErrorAssertTests
{
    [Test]
    public void Is_ToolNotFoundExceptionWithCodeAndFragment_Passes()
    {
        var error = new NotFoundException("Class 'Widget' was not found in the solution.");

        ErrorAssert.Is(error, FailureCode.NotFound, "Widget");
    }

    [Test]
    public void Is_CodeDiffersButFragmentMatches_FailsNamingBothCodes()
    {
        var error = new NotFoundException("Class 'Widget' was not found in the solution.");

        var ex = Assert.Throws<AssertionException>(() => ErrorAssert.Is(error, FailureCode.Ambiguous, "Widget"));

        Assert.That(ex!.Message, Does.Contain("'" + FailureCode.Ambiguous + "'"));
        Assert.That(ex.Message, Does.Contain("'" + FailureCode.NotFound + "'"));
    }

    [Test]
    public void Is_MissingFragment_Fails()
    {
        var error = new NotFoundException("Class 'Widget' was not found in the solution.");

        Assert.Throws<AssertionException>(() => ErrorAssert.Is(error, FailureCode.NotFound, "Gadget"));
    }

    [Test]
    public void Is_NullError_Fails()
    {
        Assert.Throws<AssertionException>(() => ErrorAssert.Is(null, FailureCode.NotFound));
    }

    [Test]
    public void Is_ResultErrorWithCodeAndFragment_Passes()
    {
        var error = new ResultError(FailureCode.NotFound, "Member 'Frobnicate' was not found.");

        ErrorAssert.Is(error, FailureCode.NotFound, "Frobnicate");
    }
}
