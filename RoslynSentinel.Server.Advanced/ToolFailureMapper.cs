using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Server;

namespace RoslynSentinel.Server.Advanced;

/// <summary><see cref="IToolFailureMapper"/> over <see cref="ToolFailureMapping"/>.</summary>
public sealed class ToolFailureMapper : IToolFailureMapper
{
    private readonly ILogger<ToolFailureMapper> _logger;

    public ToolFailureMapper(ILogger<ToolFailureMapper> logger)
    {
        _logger = logger;
    }

    public ResultError Map(Exception exception, string toolName)
    {
        throw new NotImplementedException(); // TODO: implement (Step 2)
    }
}
