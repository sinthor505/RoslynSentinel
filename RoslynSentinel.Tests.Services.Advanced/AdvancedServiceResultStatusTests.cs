using System.Text.Json;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Services.Advanced.Asyncify;
using RoslynSentinel.Services.Advanced.Refactoring;

namespace RoslynSentinel.Tests.Services.Advanced;

[TestFixture]
public class AdvancedServiceResultStatusTests
{
    [Test]
    public void AsyncifyLoopResult_Success_IsSuccessWithNoMessage()
    {
        var result = new AsyncifyLoopResult { TotalSucceeded = 4, TotalFailed = 0 };

        Assert.That(result, Is.InstanceOf<IOperationResult>());
        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.Null);
    }

    [Test]
    public void AsyncifyLoopResult_PartialFailure_IsPartialSuccessAndNotAnError()
    {
        var result = new AsyncifyLoopResult { TotalSucceeded = 3, TotalFailed = 2 };

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.PartialSuccess));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.EqualTo(ResultStatusExtensions.FailureCountMessage(3, 2)));
    }

    [Test]
    public void AsyncifyLoopResult_AllFailed_IsAllItemsFailed()
    {
        var result = new AsyncifyLoopResult { TotalSucceeded = 0, TotalFailed = 2 };

        Assert.That(result.IsError, Is.True);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(result.Code, Is.EqualTo(FailureCode.AllItemsFailed));
    }

    [TestCase(null, ResultStatus.Success, false)]
    [TestCase(FailureCode.AllItemsFailed, ResultStatus.Failed, true)]
    [TestCase(FailureCode.ValidationFailed, ResultStatus.Failed, true)]
    public void CommentingResult_FailureCode_DrivesStatusAndCode(string? failureCode, ResultStatus status, bool isError)
    {
        var result = new CommentingResult { FailureCode = failureCode };

        Assert.That(result, Is.InstanceOf<IOperationResult>());
        Assert.That(result.Status, Is.EqualTo(status));
        Assert.That(result.IsError, Is.EqualTo(isError));
        Assert.That(result.Code, Is.EqualTo(failureCode));
    }

    [Test]
    public void BatchSummaryAndCommentingResult_ComputedStatusMembers_AreJsonIgnored()
    {
        foreach (var (type, names) in new[]
        {
            (typeof(BatchResultSummary), new[] { "IsError", "Status", "Code", "Message" }),
            (typeof(CommentingResult), new[] { "IsError", "Status", "Code", "FailureCode" }),
        })
        {
            foreach (string name in names)
            {
                Assert.That(type.GetProperty(name)!.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false), Is.Not.Empty, $"{type.Name}.{name}");
            }
        }
    }

    [Test]
    public void BridgeAsyncMethodsResult_Success_IsSuccessWithNoMessage()
    {
        var result = new BridgeAsyncMethodsResult { Summary = new BatchResultSummary { Succeeded = 4, Failed = 0 } };

        Assert.That(result, Is.InstanceOf<IOperationResult>());
        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.Null);
    }

    [Test]
    public void BridgeAsyncMethodsResult_PartialFailure_IsPartialSuccessAndNotAnError()
    {
        var result = new BridgeAsyncMethodsResult { Summary = new BatchResultSummary { Succeeded = 3, Failed = 2 } };

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.PartialSuccess));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.EqualTo(ResultStatusExtensions.FailureCountMessage(3, 2)));
    }

    [Test]
    public void BridgeAsyncMethodsResult_AllFailed_IsAllItemsFailed()
    {
        var result = new BridgeAsyncMethodsResult { Summary = new BatchResultSummary { Succeeded = 0, Failed = 2 } };

        Assert.That(result.IsError, Is.True);
        Assert.That(result.Code, Is.EqualTo(FailureCode.AllItemsFailed));
    }

    [Test]
    public void UpliftCallersResult_Success_IsSuccessWithNoMessage()
    {
        var result = new UpliftCallersResult { Summary = new BatchResultSummary { Succeeded = 4, Failed = 0 } };

        Assert.That(result, Is.InstanceOf<IOperationResult>());
        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.Null);
    }

    [Test]
    public void UpliftCallersResult_PartialFailure_IsPartialSuccessAndNotAnError()
    {
        var result = new UpliftCallersResult { Summary = new BatchResultSummary { Succeeded = 3, Failed = 2 } };

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.PartialSuccess));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.EqualTo(ResultStatusExtensions.FailureCountMessage(3, 2)));
    }

    [Test]
    public void UpliftCallersResult_AllFailed_IsAllItemsFailed()
    {
        var result = new UpliftCallersResult { Summary = new BatchResultSummary { Succeeded = 0, Failed = 2 } };

        Assert.That(result.IsError, Is.True);
        Assert.That(result.Code, Is.EqualTo(FailureCode.AllItemsFailed));
    }

    [Test]
    public void BatchAggregates_ComputedStatusMembers_AreJsonIgnored()
    {
        foreach (Type type in new[] { typeof(AsyncifyLoopResult), typeof(BridgeAsyncMethodsResult), typeof(UpliftCallersResult) })
        {
            foreach (string name in new[] { "IsError", "Status", "Code", "Message" })
            {
                Assert.That(type.GetProperty(name)!.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false), Is.Not.Empty, $"{type.Name}.{name}");
            }
        }
    }
}
