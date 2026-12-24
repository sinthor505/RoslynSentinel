using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

// Step 7b (T10, plan_dead_end_checks): ToResultError appends a TargetNotFoundHint after the exception's own facts, only for a
// NotFoundException that names its missing target kind. A carried ResultErrorException is returned unchanged.
[TestFixture]
public class ToolErrorMapperTargetNotFoundTests
{
    private const string MissingName = "Qzxvbnm";

    [Test]
    public void NotFoundWithKind_AppendsFactAfterOwnFacts()
    {
        var own = new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, "Order.cs");
        var exception = new NotFoundException("missing", MissingTargetKinds.Method, MissingName) { Facts = [own] };

        var result = ToolErrorMapper.ToResultError(exception, null!, "TargetNotFound test");

        Assert.That(result.Facts, Has.Count.EqualTo(2));
        Assert.That(result.Facts[0], Is.EqualTo(own), "the exception's own fact stays first");
        Assert.That(result.Facts[1], Is.InstanceOf<TargetNotFoundHint>(), "the fallback fact comes last");
        var fallback = (TargetNotFoundHint)result.Facts[1];
        Assert.That(fallback.Key, Is.EqualTo(TargetNotFoundHintKey.Symbol));
        Assert.That(fallback.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Method));
        Assert.That(fallback.MissingTargetName, Is.EqualTo(MissingName));
    }

    [Test]
    public void NotFoundWithoutKind_AppendsNothing()
    {
        var own = new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, "Order.cs");
        var exception = new NotFoundException("missing") { Facts = [own] };

        var result = ToolErrorMapper.ToResultError(exception, null!, "TargetNotFound test");

        Assert.That(result.Facts, Is.EqualTo(new IEngineHint[] { own }));
    }

    [Test]
    public void ResultErrorException_Unchanged()
    {
        var own = new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, "Order.cs");
        var error = new ResultError(FailureCode.NotFound, "carried error") { Facts = [own] };

        var result = ToolErrorMapper.ToResultError(new ResultErrorException(error), "TargetNotFound test");

        Assert.That(result, Is.SameAs(error));
        Assert.That(result.Facts, Is.EqualTo(new IEngineHint[] { own }), "no fallback is appended to a carried error");
    }
}
