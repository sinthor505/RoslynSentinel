using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>
/// How MoveMember treats call sites it cannot retarget to the new holder. refuse (the default) reports them and writes nothing.
/// forwardUnresolved moves the member with a kept [Obsolete] forwarder, retargets the call sites that already hold a receiver of the new type
/// and leaves the rest on the forwarder. introduceThenForward also adds a receiver field of the new type to callers whose holder field has a creation initializer.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UnresolvedSitesMode
{
    /// <summary>Report the unresolved call sites and write nothing (default).</summary>
    refuse,

    /// <summary>Move with a kept [Obsolete] forwarder, retarget the call sites that already hold a receiver of the new type, leave the rest on the forwarder.</summary>
    forwardUnresolved,

    /// <summary>As forwardUnresolved, and also add a receiver field of the new type to callers whose holder field has a creation initializer.</summary>
    introduceThenForward
}

/// <summary>Shared text for the MoveMember unresolvedSites modes.</summary>
internal static class UnresolvedSitesText
{
    internal const string ForwardModeRefuseRetry = "Retry with unresolvedSites: refuse (oldMember stays remove there).";
}
