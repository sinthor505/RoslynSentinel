using System.Reflection;
using System.Text.Json;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Server.Advanced.ToolSurface;

/// <summary>
/// Innermost catch of a tool call: an exception from the tool method goes through the same marshaller as a returned
/// result.
/// </summary>
internal sealed class ErrorRouteAIFunction : DelegatingAIFunction
{
    private readonly string _toolName;
    private readonly MethodInfo _method;
    private readonly IServiceProvider? _services;
    private readonly JsonSerializerOptions _serializerOptions;

    public ErrorRouteAIFunction(
        AIFunction inner,
        string toolName,
        MethodInfo method,
        IServiceProvider? services,
        JsonSerializerOptions serializerOptions)
        : base(inner)
    {
        _toolName = toolName;
        _method = method;
        _services = services;
        _serializerOptions = serializerOptions;
    }

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        try
        {
            return await base.InvokeCoreAsync(arguments, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            if (_services?.GetService<IToolResultMarshaller>() is not { } marshaller ||
                _services.GetService<IToolFailureMapper>() is not { } mapper)
            {
                throw;
            }

            var envelope = SentinelCallToolResult<object>.Fail(mapper.Map(exception, _toolName), exception);
            return await marshaller.MarshalAsync(
                _toolName,
                _method,
                envelope,
                typeof(SentinelCallToolResult<object>),
                _serializerOptions,
                cancellationToken);
        }
    }
}

/// <summary>Wraps a plain tool return value in a success envelope.</summary>
internal static class PlainReturn
{
    /// <summary>
    /// Returns <paramref name="value"/> unchanged when it is null or already a response (an envelope, a
    /// <see cref="CallToolResult"/>, a <see cref="ContentBlock"/> or <see cref="AIContent"/>); anything else becomes the
    /// success data of an envelope, with the payload's <see cref="IHasResponseHints"/> advice lifted onto its hints.
    /// </summary>
    internal static object? Wrap(object? value)
    {
        if (value is null or IErrorItemsEnvelope or CallToolResult or ContentBlock or AIContent)
        {
            return value;
        }

        var result = SentinelCallToolResult<object>.Ok(value);
        return value is IHasResponseHints { ResponseHints: { Count: > 0 } hints }
            ? result with
            {
                Hints = hints
            }
            : result;
    }
}
