using System;
using System.Linq;

using Microsoft.Build.Locator;
using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>
/// Builds the environment health snapshot (Roslyn, MSBuild and .NET SDK versions) for workspace status reporting.
/// </summary>
internal static class WorkspaceStatusBuilder
{
    /// <summary>
    /// Builds the environment health snapshot reported by workspace status tools.
    /// </summary>
    public static HealthComponents BuildHealthComponents()
    {
        var roslynVersion = typeof(Solution).Assembly.GetName().Version?.ToString() ?? "Unknown";
        var msbuildInstance = MSBuildLocator.IsRegistered
            ? MSBuildLocator.QueryVisualStudioInstances().FirstInOrderOrDefault(i => i.MSBuildPath == MSBuildLocator.QueryVisualStudioInstances().FirstInOrder().MSBuildPath)
            : null; // Simplified logic to find registered instance

        // Better way to find if any instance is registered
        var instances = MSBuildLocator.QueryVisualStudioInstances().ToList();
        var registeredInstance = instances.FirstInOrderOrDefault(); // MSBuildLocator doesn't expose which one is registered easily without trying

        return new HealthComponents(
            RoslynAvailable: true,
            RoslynVersion: roslynVersion,
            MsBuildFound: MSBuildLocator.IsRegistered || instances.Count != 0,
            MsBuildVersion: instances.FirstInOrderOrDefault()?.Version.ToString(),
            DotnetSdkAvailable: true, // We know it's available since we are running
            DotnetSdkVersion: Environment.Version.ToString()
        );
    }
}
