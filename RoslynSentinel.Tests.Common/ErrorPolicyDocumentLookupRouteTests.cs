using System;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Common;

public class ErrorPolicyDocumentLookupRouteTests
{
    [TearDown]
    public void TearDown() => OperationContext.Set(null);

    [Test]
    public void ToResultError_NotFound_RecordsFileKind()
    {
        var ctx = new OperationContext(null, null, "ReadFile", null, 0);
        OperationContext.Set(ctx);
        var result = new DocumentLookupResult(DocumentLookupStatus.NotFound, "Missing.cs", null, Array.Empty<string>(), 0);

        var error = result.ToResultError();

        Assert.That(ctx.MissingTargetKind, Is.EqualTo("file"));
        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public void ToResultError_Ambiguous_RecordsNothing()
    {
        var ctx = new OperationContext(null, null, "ReadFile", null, 0);
        OperationContext.Set(ctx);
        var result = new DocumentLookupResult(DocumentLookupStatus.Ambiguous, "Program.cs", null, new[] { "A/Program.cs", "B/Program.cs" }, 0);

        var error = result.ToResultError();

        Assert.That(ctx.MissingTargetKind, Is.Null);
        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
    }

    [Test]
    public void ToResultError_NoAmbientContext_DoesNotThrow()
    {
        OperationContext.Set(null);
        var result = new DocumentLookupResult(DocumentLookupStatus.NotFound, "Missing.cs", null, Array.Empty<string>(), 0);

        Assert.DoesNotThrow(() => result.ToResultError());
    }

    [Test]
    public void ToResultError_NotFound_CarriesTheNoSimilarNameFact()
    {
        var ctx = new OperationContext(null, null, "ReadFile", null, 0);
        OperationContext.Set(ctx);
        var result = new DocumentLookupResult(DocumentLookupStatus.NotFound, "Missing.cs", null, Array.Empty<string>(), 0);

        var error = result.ToResultError();

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(error.Facts, Is.EqualTo(new[] { new FileNotFoundHint(FileNotFoundHintKey.NoSimilarName) }));
    }
}
