using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Refreshes <see cref="ToolSurfaceController"/> once when the host starts. Hosted services start in
/// host.RunAsync(), which production (ServerStdio.Run, ServerHttp) and the test hosts
/// (McpToolsetControlTests.LiveServer) share, after ApplyStartupToolsets in both, so this is the first
/// point where startup tools and startup toolsets are both in place.
/// It also computes the predicted hint gaps for the active surface after startup and after each runtime
/// toolset change. StopAsync unsubscribes from runtime toolset changes.
/// </summary>
internal sealed class ToolSurfaceStartup(
    ToolSurfaceController surface,
    IHintGapRecorder recorder,
    IEnumerable<IFactRenderer> renderers,
    ActiveToolSurface activeSurface,
    ToolsetService toolsets,
    ILogger<ToolSurfaceStartup> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        surface.Refresh("startup");
        toolsets.RuntimeNamesChanged += OnRuntimeNamesChanged;
        RunSharedFactCheck();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        toolsets.RuntimeNamesChanged -= OnRuntimeNamesChanged;
        return Task.CompletedTask;
    }

    private void OnRuntimeNamesChanged(IReadOnlyList<string> added, IReadOnlyList<string> removed) => RunSharedFactCheck();

    private void RunSharedFactCheck()
    {
        try
        {
            recorder.SetPredicted(SharedFactSurfaceCheck.Check(renderers, activeSurface.IsCallable));
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Shared-facts surface check failed");
        }
    }
}
