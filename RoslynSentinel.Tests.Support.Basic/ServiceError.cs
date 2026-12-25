using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Support.Basic;

/// <summary>Reads a service call's failure as a tool would report it.</summary>
public static class ServiceError
{
    /// <summary>Runs a call that must fail and returns its mapped error.</summary>
    public static async Task<ResultError> ExpectAsync<T>(Func<Task<T>> call) =>
        await CaptureAsync(call) ?? throw Succeeded();

    /// <summary>Synchronous form of <see cref="ExpectAsync{T}"/>.</summary>
    public static ResultError Expect<T>(Func<T> call) =>
        ToolCall.Run("test", NullLogger.Instance, call).ErrorData ?? throw Succeeded();

    /// <summary>Runs a call that may succeed or fail: the mapped error, or null on success.</summary>
    public static async Task<ResultError?> CaptureAsync<T>(Func<Task<T>> call) =>
        (await ToolCall.RunAsync("test", NullLogger.Instance, call)).ErrorData;

    /// <summary>True when a returned payload is a failure: nothing returned, or a payload reporting its own error.</summary>
    public static bool IsError(object? payload) => payload is null or IOperationResult { IsError: true };

    private static InvalidOperationException Succeeded() => new("Expected the call to fail, but it succeeded.");
}
