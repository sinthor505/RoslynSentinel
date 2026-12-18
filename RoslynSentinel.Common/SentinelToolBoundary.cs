using System.Reflection;
using System.Text.Json;

using Microsoft.Extensions.AI;

namespace RoslynSentinel.Common.Server;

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

    protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO: implement (Step 2)
    }
}

/// <summary>Wraps a plain tool return value in a success envelope.</summary>
internal static class PlainReturn
{
    internal static object? Wrap(object? value)
    {
        throw new NotImplementedException(); // TODO: implement (Step 2)
    }
}
