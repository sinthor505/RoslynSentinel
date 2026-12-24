using System;
using System.Collections.Generic;
using System.Linq;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Server.Advanced;

/// <summary>Startup settings that select the tool surface.</summary>
[StartupSettingGroup("Tool surface", PostConfigure = nameof(ResolveSurface))]
public static class ToolSurfaceSettings
{
    private static ToolsetResolveResult? _resolved;

    public static readonly StartupSetting<string?> ToolsetSetting = StartupSetting.Custom<string?>(
        "--toolset", null, null, "(none)", ParseNonEmpty, "shipped toolset name",
        "Name of a shipped toolset that defines the served tools.", SettingScope.Server);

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
                    ? ToolsetResolver.Resolve(ToolsetFileLoader.LoadShipped(value), ToolSurfaceSource.Shipped, ToolsetFileLoader.TryLoadShipped, catalog)
                    : setting == ToolsetFileSetting
                        ? ToolsetResolver.Resolve(ToolsetFileLoader.LoadFile(value), ToolSurfaceSource.File, ToolsetFileLoader.TryLoadShipped, catalog)
                        : ToolsetResolver.Resolve(ToolsetFileLoader.FromInlineList(value), ToolSurfaceSource.Inline, ToolsetFileLoader.TryLoadShipped, catalog);
            }
            else
            {
                result = BuildLegacy(catalog);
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

    // Reads the legacy flags the way ServerStartupHelpers.ParseArgs does (alias, "all" expansion, class-name normalisation)
    // by handing it the settings' effective values as tokens, so the mode rules live in one place.
    private static ToolsetResolveResult BuildLegacy(DeclaredToolCatalog catalog)
    {
        var tokens = new List<string>();
        void Add(StartupSetting<string?> setting)
        {
            if (!string.IsNullOrEmpty(setting.Value))
            {
                tokens.Add(setting.Flag!);
                tokens.Add(setting.Value);
            }
        }

        Add(ServerHostSettings.ModeSetting);
        Add(ServerHostSettings.ModesSetting);
        Add(ServerHostSettings.IncludeToolsSetting);
        Add(ServerHostSettings.ExcludeToolsSetting);
        Add(ServerHostSettings.HideToolsSetting);
        var args = tokens.ToArray();
        var allModes = new HashSet<string>(ToolClassRegistry.ModeToToolClasses.Keys, StringComparer.OrdinalIgnoreCase);
        ServerStartupHelpers.ParseArgs(args, allModes, out _, out var activeModes, out _, out _, out var includeTools, out var excludeTools, out _);
        return LegacyModeToolset.Build(activeModes, includeTools, excludeTools, ServerStartupHelpers.ParseHideTools(args), catalog);
    }
}

/// <summary>Builds the tool surface from the legacy mode-based flags.</summary>
public static class LegacyModeToolset
{
    /// <summary>
    /// Computes the names today's registration serves for these inputs. Modes other than claude-lean are one group (as
    /// today); claude-lean is its own group, because its allow list narrows only its own classes (Q12: a list of modes is
    /// the union of each mode's names). Unknown modes contribute nothing.
    /// </summary>
    public static ToolsetResolveResult Build(HashSet<string> activeModes, HashSet<string> includeTools,
        HashSet<string> excludeTools, IReadOnlySet<string> hideTools, IDeclaredToolCatalog catalog)
    {
        var declared = catalog as DeclaredToolCatalog ?? DeclaredToolCatalog.Instance;
        var leanName = ToolClassRegistry.ClaudeLeanMode;
        var hasLean = activeModes.Any(m => string.Equals(m, leanName, StringComparison.OrdinalIgnoreCase));
        var others = activeModes.Where(m => !string.Equals(m, leanName, StringComparison.OrdinalIgnoreCase))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var groups = new List<(HashSet<string> Modes, bool Lean)>();
        if (others.Count > 0 || !hasLean)
        {
            groups.Add((others, false));
        }

        if (hasLean)
        {
            groups.Add((new HashSet<string>([leanName], StringComparer.OrdinalIgnoreCase), true));
        }

        var builder = new ToolSurfaceFilterBuilder();
        foreach (var (modes, lean) in groups)
        {
            // Mirrors the legacy registration: the allow list is claude-lean's names, or every declared tool but the hidden ones.
            builder.AllowedNames = lean
                ? new HashSet<string>(ToolClassRegistry.ClaudeLeanToolNames.Where(n => !hideTools.Contains(n)), StringComparer.Ordinal)
                : hideTools.Count > 0
                    ? new HashSet<string>(declared.ClassByTool.Keys.Where(n => !hideTools.Contains(n)), StringComparer.Ordinal)
                    : null;

            var basicClasses = ServerStartupHelpers.ResolveActiveToolClasses(modes, ToolClassRegistry.ModeToToolClasses, includeTools, excludeTools);
            var advancedClasses = new HashSet<string>(basicClasses, StringComparer.OrdinalIgnoreCase);
            if (lean)
            {
                // claude-lean registers the on-demand classes' dependencies too (the allow list keeps their tools out unless core).
                foreach (var onDemand in ToolClassRegistry.ClaudeLeanOnDemandToolClasses.Where(c => !excludeTools.Contains(c)))
                {
                    basicClasses.Add(onDemand);
                }

                if (ToolClassRegistry.ClaudeLeanOnDemandToolClasses.Contains("AdvancedRefactoringTools") && !excludeTools.Contains("AdvancedRefactoringTools"))
                {
                    advancedClasses.Add("AdvancedRefactoringTools");
                }
            }

            var selectedBasic = ToolClassRegistry.SelectStartupToolTypes(declared.BasicTypes, basicClasses, lean);
            builder.AddSurface(declared.BasicTypes, selectedBasic, excludeTools, hideTools);

            var selectedAdvanced = ToolClassRegistry.SelectStartupToolTypes(declared.AdvancedTypes, advancedClasses, lean);
            builder.AddSurface(declared.AdvancedTypes, selectedAdvanced, excludeTools, hideTools);
        }

        var filter = builder.Build();
        var name = string.Join(",", activeModes.OrderBy(m => m, StringComparer.OrdinalIgnoreCase));
        return new ToolsetResolveResult(name, ToolSurfaceSource.ModeAlias,
            new HashSet<string>(filter.StartupToolNames, StringComparer.Ordinal),
            new HashSet<string>(filter.LockedToolNames, StringComparer.Ordinal));
    }

    /// <summary>
    /// Builds the surface the obsolete registration overloads built from mode sets (same expression they use). New code names a toolset instead.
    /// </summary>
    public static ToolsetResolveResult ForModes(HashSet<string> activeModes, HashSet<string>? includeTools = null, HashSet<string>? excludeTools = null, IReadOnlySet<string>? hideTools = null)
    {
        return Build(
            activeModes,
            includeTools ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            excludeTools ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            hideTools ?? new HashSet<string>(StringComparer.Ordinal),
            DeclaredToolCatalog.Instance);
    }
}
