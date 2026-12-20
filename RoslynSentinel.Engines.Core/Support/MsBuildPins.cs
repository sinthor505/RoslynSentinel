using System.Diagnostics;

namespace RoslynSentinel.Engines.Core.Support;

public static class MsBuildPins
{
    /// <summary>Environment variables MSBuildLocator.RegisterDefaults() pins in this server process to one SDK's MSBuild.</summary>
    public static readonly IReadOnlyList<string> MsBuildPinnedVariables =
    [
        "MSBUILD_EXE_PATH", "MSBuildExtensionsPath", "MSBuildSDKsPath", "MSBuildLoadMicrosoftTargetsReadOnly",
        "DOTNET_HOST_PATH", "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR", "DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR",
    ];

    /// <summary>MSBuild's switch to stop worker nodes outliving the build. With reuse on, every `dotnet build` / `dotnet test` the
    /// server spawns leaves its nodes idle for minutes; several sessions on one box piled up 85 of them (~10 GB) and starved
    /// concurrent test runs. A caller's environment parameter can still set it back to 0.</summary>
    public const string DisableNodeReuseVariable = "MSBUILDDISABLENODEREUSE";

    /// <summary>Removes <see cref="MsBuildPinnedVariables"/> from a `dotnet build` / `dotnet test` child so that dotnet and its MSBuild
    /// worker nodes resolve one SDK together, by global.json. Left in, the pin sends the nodes to the server's SDK while dotnet
    /// itself runs the SDK global.json (or the newest installed SDK, in a worktree without global.json) selects; the node handshake
    /// then fails on an MSBuild version mismatch and the run ends with no output and no TRX. Call before applying caller-supplied
    /// environment so a caller can still set any of these on purpose. Also sets <see cref="DisableNodeReuseVariable"/>=1
    /// (see there).</summary>
    public static void RemoveInheritedMsBuildPins(ProcessStartInfo startInfo)
    {
        foreach (var name in MsBuildPinnedVariables)
        {
            startInfo.Environment.Remove(name);
        }

        startInfo.Environment[DisableNodeReuseVariable] = "1";
    }

    /// <summary>Sets every <see cref="MsBuildPinnedVariables"/> name to null in <paramref name="environmentOverrides"/>, for
    /// <c>ChildProcessRequest.Environment</c> where a null value removes the variable from the child. Same list and purpose as the
    /// <see cref="ProcessStartInfo"/> overload; call before adding other entries. Also sets <see cref="DisableNodeReuseVariable"/>=1.</summary>
    public static void RemoveInheritedMsBuildPins(IDictionary<string, string?> environmentOverrides)
    {
        foreach (var name in MsBuildPinnedVariables)
        {
            environmentOverrides[name] = null;
        }

        environmentOverrides[DisableNodeReuseVariable] = "1";
    }
}
