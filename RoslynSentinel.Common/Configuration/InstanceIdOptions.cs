namespace RoslynSentinel.Common.Configuration;

/// <summary>
/// The setting that names this server instance. Read by the telemetry instance id (Server.Advanced) and the build
/// output folder (Engines.BuildTest).
/// </summary>
[StartupSettingGroup("Instance identity")]
public static class InstanceIdOptions
{
    /// <summary>Environment variable that names this instance explicitly.</summary>
    public const string InstanceIdEnvVar = "ROSLYNSENTINEL_INSTANCE_ID";

    /// <summary>Explicit name of this server instance, set by the launcher.</summary>
    public static readonly StartupSetting<string?> InstanceIdSetting = StartupSetting.String(null, InstanceIdEnvVar, null, "Explicit name of this server instance, set by the launcher.", SettingScope.Server, SettingKind.Live);
}
