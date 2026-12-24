using System.Text.Json;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Services.Advanced.Asyncify;
using RoslynSentinel.Services.Advanced.Refactoring;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
public class AdvancedResultStatusTests
{
    [Test]
    public void ControlFlowAnalysisResult_StatusAgreesWithIsError_AndSerializationHasNoStatusFields()
    {
        IOperationResult ok = new ControlFlowAnalysisResult("m", true, [], [], [], [], null);
        IOperationResult bad = new ControlFlowAnalysisResult("m", true, [], [], [], [], "boom");

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status, Is.EqualTo(ResultStatus.Failed));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize((ControlFlowAnalysisResult)bad));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Does.Not.Contain("IsError"));
        Assert.That(rootProperties, Does.Not.Contain("Status"));
        Assert.That(rootProperties, Does.Not.Contain("Code"));
        Assert.That(rootProperties, Does.Not.Contain("Message"));
    }

    [Test]
    public void DataFlowAnalysisResult_StatusAgreesWithIsError_AndSerializationHasNoStatusFields()
    {
        IOperationResult ok = new DataFlowAnalysisResult("m", [], [], [], [], [], [], null);
        IOperationResult bad = new DataFlowAnalysisResult("m", [], [], [], [], [], [], "boom");

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status, Is.EqualTo(ResultStatus.Failed));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize((DataFlowAnalysisResult)bad));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Does.Not.Contain("IsError"));
        Assert.That(rootProperties, Does.Not.Contain("Status"));
        Assert.That(rootProperties, Does.Not.Contain("Code"));
        Assert.That(rootProperties, Does.Not.Contain("Message"));
    }

    [Test]
    public void TestScaffoldResult_StatusAgreesWithIsError_AndSerializationHasNoStatusFields()
    {
        IOperationResult ok = new TestScaffoldResult("c", "tc", "ns", "code", null);
        IOperationResult bad = new TestScaffoldResult("c", "tc", "ns", "code", "boom");

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(bad.Status, Is.EqualTo(ResultStatusExtensions.FromErrorCode(FailureCode.Exception)));

        // A coded instance reports the status its ErrorCode maps to.
        var codedConcrete = new TestScaffoldResult("c", "tc", "ns", "code", "boom") { ErrorCode = FailureCode.NotFound };
        IOperationResult coded = codedConcrete;
        Assert.That(coded.IsError, Is.True);
        Assert.That(coded.Status, Is.EqualTo(ResultStatusExtensions.FromErrorCode(FailureCode.NotFound)));

        // SourceCode is the generated test source and is on the wire; Code is the error code and is not.
        var concrete = (TestScaffoldResult)bad;
        Assert.That(concrete.SourceCode, Is.EqualTo("code"));
        Assert.That(((TestScaffoldResult)ok).Code, Is.Null);
        Assert.That(concrete.Code, Is.EqualTo(FailureCode.Exception));
        Assert.That(codedConcrete.Code, Is.EqualTo(FailureCode.NotFound));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize(concrete));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Does.Not.Contain("IsError"));
        Assert.That(rootProperties, Does.Not.Contain("Status"));
        Assert.That(rootProperties, Does.Not.Contain("Message"));
        Assert.That(rootProperties, Does.Not.Contain("Code"));
        Assert.That(doc.RootElement.GetProperty("SourceCode").GetString(), Is.EqualTo("code"));

        using JsonDocument codedDoc = JsonDocument.Parse(JsonSerializer.Serialize(codedConcrete));
        string[] codedProperties = codedDoc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(codedProperties, Does.Not.Contain("ErrorCode"));
    }

    [Test]
    public void FluentBuilderResult_StatusAgreesWithIsError_AndSerializationKeepsDeclaredPropertiesOnly()
    {
        IOperationResult ok = new FluentBuilderResult("b", "c", "u", null);
        IOperationResult bad = new FluentBuilderResult("b", "c", "u", "boom");

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(bad.Status, Is.EqualTo(ResultStatusExtensions.FromErrorCode(FailureCode.Exception)));

        // A coded instance reports the status its ErrorCode maps to, and Code carries the code.
        var codedConcrete = new FluentBuilderResult("b", "c", "u", "boom") { ErrorCode = FailureCode.NotFound };
        IOperationResult coded = codedConcrete;
        Assert.That(coded.IsError, Is.True);
        Assert.That(coded.Status, Is.EqualTo(ResultStatusExtensions.FromErrorCode(FailureCode.NotFound)));
        Assert.That(codedConcrete.Code, Is.EqualTo(FailureCode.NotFound));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize((FluentBuilderResult)bad));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Is.EquivalentTo(new[] { "BuilderClassName", "BuilderCode", "UsageExample", "Error" }));

        using JsonDocument codedDoc = JsonDocument.Parse(JsonSerializer.Serialize(codedConcrete));
        string[] codedProperties = codedDoc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(codedProperties, Is.EquivalentTo(new[] { "BuilderClassName", "BuilderCode", "UsageExample", "Error" }));
    }

    [Test]
    public void MemberCommentOutcome_StatusAgreesWithSucceeded_AndSerializationKeepsDeclaredPropertiesOnly()
    {
        IOperationResult ok = new CommentingEngine.MemberCommentOutcome(null!, true, null);
        IOperationResult bad = new CommentingEngine.MemberCommentOutcome(null!, false, "boom");

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status, Is.EqualTo(ResultStatus.Failed));

        // Serializing this record throws (STJ cannot build metadata for the pre-existing Site type graph),
        // so verify the surface by reflection: declared properties only, computed members JsonIgnore-marked.
        var type = typeof(CommentingEngine.MemberCommentOutcome);
        string[] nonComputed = type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Select(p => p.Name)
            .Where(n => n is not ("IsError" or "Status" or "Code" or "Message" or "Facts"))
            .ToArray();
        Assert.That(nonComputed, Is.EquivalentTo(new[] { "Site", "Succeeded", "FailureReason" }));
        foreach (string computed in new[] { "IsError", "Status", "Code", "Message", "Facts" })
        {
            Assert.That(type.GetProperty(computed)!.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false), Is.Not.Empty, computed);
        }
    }

    [Test]
    public void PropagateCtResult_StatusAgreesWithMethodFoundAndError_AndSurfaceIsDeclaredOnly()
    {
        IOperationResult ok = new PropagateCtResult { MethodFound = true };
        IOperationResult notFound = new PropagateCtResult { MethodFound = false };
        IOperationResult bad = new PropagateCtResult { MethodFound = true, Error = "boom" };

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(notFound.IsError, Is.True);
        Assert.That(notFound.Status, Is.EqualTo(ResultStatus.NotFound));
        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status, Is.EqualTo(ResultStatus.Failed));

        var type = typeof(PropagateCtResult);
        string[] nonComputed = type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Select(p => p.Name)
            .Where(n => n is not ("IsError" or "Status" or "Code" or "Message"))
            .ToArray();
        Assert.That(nonComputed, Is.EquivalentTo(new[] { "ChangeId", "MethodName", "TokenParameterName", "Forwarded", "Skipped", "ForwardedCount", "SkippedCount", "MethodFound", "Error" }));
        foreach (string computed in new[] { "IsError", "Status", "Code", "Message" })
        {
            Assert.That(type.GetProperty(computed)!.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false), Is.Not.Empty, computed);
        }
    }

    [Test]
    public void UpliftBatchMultiMethodResult_StatusAgreesWithError_AndSurfaceIsDeclaredOnly()
    {
        IOperationResult ok = new UpliftBatchMultiMethodResult { BridgedMethodName = "m" };
        IOperationResult bad = new UpliftBatchMultiMethodResult { Error = "boom" };

        Assert.That(ok.IsError, Is.False);
        Assert.That(ok.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(bad.IsError, Is.True);
        Assert.That(bad.Status, Is.EqualTo(ResultStatus.Failed));

        var type = typeof(UpliftBatchMultiMethodResult);
        string[] nonComputed = type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Select(p => p.Name)
            .Where(n => n is not ("IsError" or "Status" or "Code" or "Message" or "Facts"))
            .ToArray();
        Assert.That(nonComputed, Is.EquivalentTo(new[] { "BridgedMethodName", "ProjectName", "Result", "Error" }));
        foreach (string computed in new[] { "IsError", "Status", "Code", "Message", "Facts" })
        {
            Assert.That(type.GetProperty(computed)!.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false), Is.Not.Empty, computed);
        }
    }

    private static List<UpliftSkippedInfo> SkipList() =>
        new() { new UpliftSkippedInfo(null!, "Caller", "reason", new List<DiagnosticInfo>()) };

    [Test]
    public void UpliftBatchResult_NoSkips_IsSuccess()
    {
        var result = new UpliftBatchResult(new List<UpliftCallerInfo>(), new List<UpliftSkippedInfo>(), 0, "batch_complete");

        Assert.That(result, Is.InstanceOf<IOperationResult>());
        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.Null);
    }

    [Test]
    public void UpliftBatchResult_AllSkippedAndStoppedShort_IsFailed()
    {
        var result = new UpliftBatchResult(new List<UpliftCallerInfo>(), SkipList(), 1, "batch_complete");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(result.Code, Is.EqualTo(FailureCode.Exception));
        Assert.That(result.Message, Is.EqualTo("1 of 1 failed"));
    }

    [Test]
    public void UpliftBatchResult_DryRunWithSkips_IsNotError()
    {
        var result = new UpliftBatchResult(new List<UpliftCallerInfo>(), SkipList(), 1, "dry_run");

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.Null);
    }

    [Test]
    public void UpliftBatchMultiResult_AllMethodsOk_IsSuccess()
    {
        var result = new UpliftBatchMultiResult
        {
            PerMethod = new List<UpliftBatchMultiMethodResult> { new() { BridgedMethodName = "a" } },
        };

        Assert.That(result, Is.InstanceOf<IOperationResult>());
        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.Null);
    }

    [Test]
    public void UpliftBatchMultiResult_AllFailed_IsAllItemsFailed()
    {
        var result = new UpliftBatchMultiResult
        {
            PerMethod = new List<UpliftBatchMultiMethodResult> { new() { BridgedMethodName = "a", Error = "boom" } },
        };

        Assert.That(result.IsError, Is.True);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(result.Code, Is.EqualTo(FailureCode.AllItemsFailed));
    }

    [Test]
    public void PropagateCtBatchResult_AllFailed_IsAllItemsFailed()
    {
        var result = new PropagateCtBatchResult { Failed = new List<PropagateCtFileFailure> { new() } };

        Assert.That(result.IsError, Is.True);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(result.Code, Is.EqualTo(FailureCode.AllItemsFailed));
    }

    [Test]
    public void PropagateCtBatchResult_Empty_IsSuccess()
    {
        var result = new PropagateCtBatchResult();

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
    }

    [Test]
    public void UpliftBatchMultiResult_PartialFailure_IsPartialSuccessAndNotAnError()
    {
        var result = new UpliftBatchMultiResult
        {
            PerMethod = new List<UpliftBatchMultiMethodResult>
            {
                new() { BridgedMethodName = "a" },
                new() { BridgedMethodName = "b", Error = "boom" },
            },
        };

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.PartialSuccess));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.EqualTo("1 of 2 failed"));
    }

    [Test]
    public void PropagateCtFileResult_NoMethods_IsSuccess()
    {
        var result = new PropagateCtFileResult();

        Assert.That(result, Is.InstanceOf<IOperationResult>());
        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.Null);
    }

    [Test]
    public void PropagateCtFileResult_MethodFailed_IsFailedWithCountMessage()
    {
        var result = new PropagateCtFileResult
        {
            PerMethod = new List<PropagateCtResult> { new() { MethodName = "m", Error = "boom" } },
        };

        Assert.That(result.IsError, Is.True);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Failed));
        Assert.That(result.Code, Is.EqualTo(FailureCode.AllItemsFailed));
        Assert.That(result.Message, Is.EqualTo("1 of 1 failed"));
    }

    [Test]
    public void PropagateCtBatchResult_AllApplied_IsSuccess()
    {
        var result = new PropagateCtBatchResult
        {
            Applied = new List<PropagateCtFileResult> { new() },
        };

        Assert.That(result, Is.InstanceOf<IOperationResult>());
        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.Success));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.Null);
    }

    [Test]
    public void PropagateCtBatchResult_PartialFailure_IsPartialSuccessAndNotAnError()
    {
        var result = new PropagateCtBatchResult
        {
            Applied = new List<PropagateCtFileResult> { new() },
            Failed = new List<PropagateCtFileFailure> { new() },
        };

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(ResultStatus.PartialSuccess));
        Assert.That(result.Code, Is.Null);
        Assert.That(result.Message, Is.EqualTo("1 of 2 failed"));
    }

    [Test]
    public void BatchResults_ComputedStatusMembers_AreJsonIgnored()
    {
        foreach (Type type in new[] { typeof(UpliftBatchResult), typeof(UpliftBatchMultiResult), typeof(PropagateCtFileResult), typeof(PropagateCtBatchResult) })
        {
            foreach (string name in new[] { "IsError", "Status", "Code", "Message" })
            {
                Assert.That(type.GetProperty(name)!.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false), Is.Not.Empty, $"{type.Name}.{name}");
            }
        }
    }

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
