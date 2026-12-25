using RoslynSentinel.Common.Configuration;

namespace RoslynSentinel.Services.Basic.Navigation;

/// <summary>
/// Startup switch for ReadFile's own paging of whole-file and line-range reads: <c>--disable-readfile-paging</c> first,
/// then the <c>ROSLYNSENTINEL_DISABLE_READFILE_PAGING</c> environment variable. Off by default. When on, those reads
/// return the whole content and an over-budget result is stored and paged by the result marshaller. Member reads and
/// GetMethodSource are not affected. Read-only after startup.
/// </summary>
[StartupSettingGroup("ReadFile paging")]
public static class ReadFilePagingOptions
{
    /// <summary>The startup setting backing <see cref="Disabled"/>.</summary>
    public static readonly StartupSetting<bool> DisabledSetting = StartupSetting.Bool("--disable-readfile-paging", "ROSLYNSENTINEL_DISABLE_READFILE_PAGING", false, "ReadFile returns whole-file and range reads uncut, so an over-budget one is stored and paged with GetLargeResult.", SettingScope.Server); // hint-ok: setting help text, not a model hint

    /// <summary>True when ReadFile must not cut a read at the inline budget.</summary>
    public static bool Disabled => DisabledSetting.Value;

    /// <summary>Populates the settings from args and environment. Call once at process startup, before DI is built.</summary>
    public static void Configure(string[] args)
    {
        StartupSettings.ConfigureGroup(typeof(ReadFilePagingOptions), args);
    }
}
