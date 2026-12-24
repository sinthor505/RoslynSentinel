using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.WorkspaceManagement;

/// <summary>
/// Resolved settings for the compilation warm-up pass. Populated once at startup via <see cref="Configure"/>: each
/// setting prefers its <c>--flag</c> command-line argument, falling back to the matching <c>ROSLYNSENTINEL_*</c>
/// environment variable, then a built-in default. Read-only after startup.
/// </summary>
[StartupSettingGroup("Compilation warm-up")]
public static class CompilationWarmupOptions
{
    /// <summary>Default quiet time, in milliseconds, after a reload swap before the reload pass starts.</summary>
    public const int DefaultReloadDebounceMs = 30000;

    public static readonly StartupSetting<CompilationWarmupDepth> DepthSetting = StartupSetting.Enum("--warmup-depth", "ROSLYNSENTINEL_WARMUP_DEPTH", CompilationWarmupDepth.Models, "Warm-up depth: off, compilations (build every project's compilation) or models (also bind every tree's semantic model).", SettingScope.Server);

    public static readonly StartupSetting<bool> OnReloadSetting = StartupSetting.Bool("--warmup-on-reload", "ROSLYNSENTINEL_WARMUP_ON_RELOAD", true, "Also run a warm-up pass after a workspace swap from a reload.", SettingScope.Server);

    public static readonly StartupSetting<int> ReloadDebounceMsSetting = StartupSetting.Int("--warmup-reload-debounce-ms", "ROSLYNSENTINEL_WARMUP_RELOAD_DEBOUNCE_MS", DefaultReloadDebounceMs, "Quiet time in milliseconds after a reload swap before the reload warm-up pass starts.", SettingScope.Server, minValue: 0);

    /// <summary>Warm-up depth: off, compilations or models.</summary>
    public static CompilationWarmupDepth Depth => DepthSetting.Value;

    /// <summary>True when a warm-up pass also runs after a workspace swap from a reload.</summary>
    public static bool OnReload => OnReloadSetting.Value;

    /// <summary>Quiet time in milliseconds after a reload swap before the reload pass starts.</summary>
    public static int ReloadDebounceMs => ReloadDebounceMsSetting.Value;

    /// <summary>Parses --warmup-depth, --warmup-on-reload and --warmup-reload-debounce-ms into the properties above. Call once at process startup.</summary>
    public static void Configure(string[] args)
    {
        StartupSettings.ConfigureGroup(typeof(CompilationWarmupOptions), args);
    }
}
