namespace RoslynSentinel.Common.Configuration;

/// <summary>
/// Startup limits for the saved test run folders: a run folder is deleted once it is more than
/// <see cref="RetentionDays"/> days old, and the oldest ones once all of them exceed <see cref="MaxTotalMb"/>.
/// Parsed from <c>--testrun-retention-days</c> / <c>--testrun-max-mb</c>, falling back to the environment
/// variables <c>ROSLYNSENTINEL_TESTRUN_RETENTION_DAYS</c> / <c>ROSLYNSENTINEL_TESTRUN_MAX_MB</c>; an
/// unparsable or non-positive value keeps the default and is reported as an invalid setting. Populated once at startup via <see cref="Configure"/>;
/// static, so tests must reset it with <c>Configure(Array.Empty&lt;string&gt;())</c>.
/// </summary>
[StartupSettingGroup("Test run retention")]
public static class TestRunRetentionOptions
{
    public const int DefaultRetentionDays = 7;
    public const int DefaultMaxTotalMb = 500;

    public static readonly StartupSetting<int> RetentionDaysSetting = StartupSetting.Int("--testrun-retention-days", "ROSLYNSENTINEL_TESTRUN_RETENTION_DAYS", DefaultRetentionDays, "Test run retention: maximum age of a saved run folder, in days.", SettingScope.Server, minValue: 1);

    public static readonly StartupSetting<int> MaxTotalMbSetting = StartupSetting.Int("--testrun-max-mb", "ROSLYNSENTINEL_TESTRUN_MAX_MB", DefaultMaxTotalMb, "Test run retention: maximum total size of the saved run folders, in MB.", SettingScope.Server, minValue: 1);

    public static int RetentionDays => RetentionDaysSetting.Value;

    public static int MaxTotalMb => MaxTotalMbSetting.Value;

    /// <summary>Parses the two options (arg first, then environment variable). Call once at process startup, before DI is built.</summary>
    public static void Configure(string[] args)
    {
        StartupSettings.ConfigureGroup(typeof(TestRunRetentionOptions), args);
    }
}
