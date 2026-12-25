using System.Text.Json;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorPolicy;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Llm;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.NamedArguments;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Engines.Basic.SignatureEdit;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
public class ToolResultErrorMappingTests
{
    [Test]
    public void ToResultError_OperationCanceled_MapsToCancelled()
    {
        ResultError error = ToolErrorMapper.ToResultError(new OperationCanceledException("c"), null!, "Op");

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.Cancelled));
        Assert.That(ResultStatusExtensions.FromErrorCode(error.ErrorCode), Is.EqualTo(ResultStatus.Cancelled));

        ResultError taskCanceled = ToolErrorMapper.ToResultError(new System.Threading.Tasks.TaskCanceledException("t"), null!, "Op");

        Assert.That(taskCanceled.ErrorCode, Is.EqualTo(FailureCode.Cancelled));
        Assert.That(ResultStatusExtensions.FromErrorCode(taskCanceled.ErrorCode), Is.EqualTo(ResultStatus.Cancelled));
    }

    [Test]
    public void ToResultError_TimeoutException_MapsToTimedOut()
    {
        ResultError error = ToolErrorMapper.ToResultError(new TimeoutException("t"), null!, "Op");

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.TimedOut));
        Assert.That(ResultStatusExtensions.FromErrorCode(error.ErrorCode), Is.EqualTo(ResultStatus.TimedOut));
    }

    [Test]
    public void ToResultError_ToolPrecondition_MapsToPreconditionNotMetWithoutMissingTargetKind()
    {
        ResultError error = ToolErrorMapper.ToResultError(new PreconditionNotMetException("no solution path"), null!, "Op");

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.PreconditionNotMet));
        Assert.That(ResultStatusExtensions.FromErrorCode(error.ErrorCode), Is.EqualTo(ResultStatus.NotApplicable));
        Assert.That(ErrorPolicyClassifier.MapKind(error.ErrorCode, null), Is.Null);
    }

    [Test]
    public void ToResultError_ToolNotFoundAndPlainException_KeepTheirExistingCodes()
    {
        ResultError notFound = ToolErrorMapper.ToResultError(new NotFoundException("missing"), null!, "Op");
        ResultError plain = ToolErrorMapper.ToResultError(new InvalidOperationException("boom"), null!, "Op");

        Assert.That(notFound.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(plain.ErrorCode, Is.EqualTo(FailureCode.Exception));
    }

    [Test]
    [Category("MessageTextSubject")] // the unprefixed family message and the plain exception's label are the behaviour under test
    public void ToResultError_FamilyError_KeepsTheMessageUnprefixed()
    {
        var family = new NotFoundException("Project 'X' was not found");
        ResultError familyError = ToolErrorMapper.ToResultError(family, null!, "GetPublicApiSurface");

        Assert.That(familyError.ErrorCode, Is.EqualTo(family.ErrorCode));
        Assert.That(familyError.Message, Is.EqualTo(family.Message));

        ResultError plain = ToolErrorMapper.ToResultError(new InvalidOperationException("boom"), null!, "GetPublicApiSurface");

        Assert.That(plain.ErrorCode, Is.EqualTo(FailureCode.Exception));
        Assert.That(plain.Message, Does.StartWith("GetPublicApiSurface failed unexpectedly ("));
    }

    [Test]
    public void ToResultError_AmbiguousWithCandidates_CarriesCandidatesAsStructuredDetail()
    {
        var candidates = new[]
        {
            new AmbiguousCandidate("A.cs", 3, "Method", "void Run()", "A", "public void Run()", null, true),
            new AmbiguousCandidate("B.cs", 7, "Method", "void Run()", "B", "public void Run()", "// b", true),
        };

        var ambiguous = new AmbiguousTargetException("two matches", candidates);
        ResultError error = ToolErrorMapper.ToResultError(ambiguous, null!, "Op");

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(error.Message, Is.EqualTo(ambiguous.Message));
        Assert.That(error.Detail, Is.Null, "Detail must not repeat the text Message already carries.");
        Assert.That(error.StructuredDetail, Is.Not.Null);
        Assert.That(error.StructuredDetail!, Has.Count.EqualTo(2));
        Assert.That(error.StructuredDetail![0], Is.InstanceOf<AmbiguousCandidate>());
        Assert.That(error.StructuredDetail![1], Is.InstanceOf<AmbiguousCandidate>());
        Assert.That(((AmbiguousCandidate)error.StructuredDetail![0]).FilePath, Is.EqualTo("A.cs"));
        Assert.That(((AmbiguousCandidate)error.StructuredDetail![0]).ContextSnippet, Is.EqualTo("public void Run()"));
        Assert.That(((AmbiguousCandidate)error.StructuredDetail![1]).FilePath, Is.EqualTo("B.cs"));
        Assert.That(((AmbiguousCandidate)error.StructuredDetail![1]).ContextSnippet, Is.EqualTo("public void Run()"));
    }

    [Test]
    public void ToResultError_AmbiguousWithoutCandidates_LeavesStructuredDetailNull()
    {
        ResultError noList = ToolErrorMapper.ToResultError(new AmbiguousTargetException("no list"), null!, "Op");
        ResultError emptyList = ToolErrorMapper.ToResultError(new AmbiguousTargetException("empty", Array.Empty<AmbiguousCandidate>()), null!, "Op");

        Assert.That(noList.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(noList.StructuredDetail, Is.Null);
        Assert.That(emptyList.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(emptyList.StructuredDetail, Is.Null);
    }
}
