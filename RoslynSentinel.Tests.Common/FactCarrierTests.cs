using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.NotFound;

namespace RoslynSentinel.Tests.Common;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public class FactCarrierTests
{
    [Test]
    public void ToResultError_CopiesFacts()
    {
        var ex = new NotFoundException("x", MissingTargetKinds.File) { Facts = [new ReadTargetHint("Sample.cs")] };

        var error = ToolErrorDetail.ToResultError(ex, "ctx");

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(error.Facts, Is.EqualTo(new IEngineHint[] { new ReadTargetHint("Sample.cs") }));
    }

    [Test]
    public void ToResultError_PlainException_LeavesFactsEmpty()
    {
        var error = ToolErrorDetail.ToResultError(new InvalidOperationException("x"), "ctx");

        Assert.That(error.Facts, Is.Empty);
    }
}
