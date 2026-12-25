using System;
using System.Collections.Generic;
using System.Linq;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Server.Advanced;

/// <summary>Startup settings that select the tool surface.</summary>
[StartupSettingGroup("Tool surface", PostConfigure = nameof(ResolveSurface))]
[RemovedFlag("--toolsets", ToolSurfaceNames.AdditionalToolsFlag)]
[RemovedFlag("--mode", "--toolset,--tools")]
[RemovedFlag("--modes", "--toolset,--tools")]
[RemovedFlag("--include-tools", "--toolset,--tools")]
[RemovedFlag("--exclude-tools", "--toolset-file")]
[RemovedFlag("--hide-tools", "--toolset-file")]
public static class ToolSurfaceSettings
{
    private static ToolsetResolveResult? _resolved;

    public static readonly StartupSetting<string?> ToolsetSetting = StartupSetting.Custom<string?>(
        "--toolset", null, null, "(none)", ParseNonEmpty, "comma-separated shipped toolset names",
        "Shipped toolset names, comma separated; the served tools are their union.", SettingScope.Server);

    public static readonly StartupSetting<string?> ToolsetFileSetting = StartupSetting.Custom<string?>(
        "--toolset-file", null, null, "(none)", ParseNonEmpty, "path to a toolset JSON file",
        "Path of a toolset JSON file that defines the served tools.", SettingScope.Server);

    public static readonly StartupSetting<string?> ToolsSetting = StartupSetting.Custom<string?>(
        "--tools", null, null, "(none)", ParseNonEmpty, "comma-separated tool or class names",
        "Tool or class names served, comma separated, plus McpServerStatus.", SettingScope.Server);

    private static bool ParseNonEmpty(string raw, out string? value)
    {
        value = raw;
        return !string.IsNullOrWhiteSpace(raw);
    }

    /// <summary>Resolved tool surface; null until resolved or when resolution failed.</summary>
    public static ToolsetResolveResult? Resolved => _resolved;

    private static IReadOnlyList<ConfigurationProblem> ResolveSurface()
    {
        _resolved = null;
        var given = new List<(StartupSetting<string?> Setting, string Value)>();
        foreach (var setting in new[] { ToolsetSetting, ToolsetFileSetting, ToolsSetting })
        {
            if (setting.Value is { } value)
            {
                given.Add((setting, value));
            }
        }

        try
        {
            var catalog = DeclaredToolCatalog.Instance;
            ToolsetResolveResult result;
            if (given.Count > 1)
            {
                var flags = given.Select(g => g.Setting.Flag ?? g.Setting.Name).ToList();
                throw new ToolsetValidationException([new ToolsetProblem(ToolsetProblemKind.MoreThanOneSource, string.Join(",", flags), "startup", null, flags)]);
            }

            if (given.Count == 1)
            {
                var (setting, value) = given[0];
                result = setting == ToolsetSetting
                    ? ResolveShippedList(value)
                    : setting == ToolsetFileSetting
                        ? ToolsetResolver.Resolve(ToolsetFileLoader.LoadFile(value), ToolSurfaceSource.File, ToolsetFileLoader.TryLoadShipped, catalog)
                        : ToolsetResolver.Resolve(ToolsetFileLoader.FromInlineList(value), ToolSurfaceSource.Inline, ToolsetFileLoader.TryLoadShipped, catalog);
            }
            else
            {
                return
                [
                    new ConfigurationProblem(ConfigurationProblemKind.PostConfigure, ToolsetSetting.Name, ToolsetSetting.Flag, null, null,
                        "one tool surface flag, for example --toolset=all.", ["--toolset", "--toolset-file", "--tools"]),
                ];
            }

            _resolved = result;
            return [];
        }
        catch (ToolsetValidationException ex)
        {
            var owner = given.Count > 0 ? given[0].Setting : ToolsetSetting;
            return ex.Problems
                .Select(p => new ConfigurationProblem(ConfigurationProblemKind.PostConfigure, owner.Name, owner.Flag, null, p.Name, null, p.Candidates))
                .ToList();
        }
    }

    private static ToolsetResolveResult ResolveShippedList(string value)
    {
        var names = ShippedToolsets.SplitNames(value);
        if (names.Count == 0)
        {
            // A list with no names is the unknown-toolset problem on the raw value; nothing to rank, so every name is listed.
            throw new ToolsetValidationException([new ToolsetProblem(ToolsetProblemKind.UnknownToolset, value, "shipped", null, ToolsetFileLoader.ShippedNames)]);
        }

        return ShippedToolsets.Resolve(names);
    }
}
