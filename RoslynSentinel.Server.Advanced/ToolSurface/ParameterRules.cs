using System.Collections.Generic;
using System.Linq;

namespace RoslynSentinel.Server.Advanced.ToolSurface;

/// <summary>Where a parameter visibility rule came from. Later layers win over earlier ones.</summary>
public enum ParameterRuleSource { Profile, ToolsetFile, EnvOrFlag, Harness }

/// <summary>Whether a rule hides a parameter from a tool's schema or explicitly keeps it visible.</summary>
public enum ParameterVisibility { Hide, Show }

/// <summary>
/// One parameter visibility rule. A null <paramref name="Tool"/> applies to every tool.
/// The parameter "*" is only valid with <see cref="ParameterVisibility.Show"/>.
/// </summary>
/// <param name="Tool">Tool the rule applies to, or null for every tool.</param>
/// <param name="Parameter">Parameter name the rule applies to, or "*" for all parameters (Show only).</param>
/// <param name="Action">Whether the parameter is hidden or shown.</param>
/// <param name="Source">The layer that supplied the rule.</param>
/// <param name="Origin">Human-readable pointer to the rule's origin, for diagnostics.</param>
public sealed record ParameterVisibilityRule(string? Tool, string Parameter, ParameterVisibility Action,
    ParameterRuleSource Source, string Origin);

/// <summary>
/// One group per winning Hide rule: the parameter, the rule's source and origin, and the tools it was stripped from (ordinal order).
/// </summary>
/// <param name="Parameter">The hidden parameter name.</param>
/// <param name="Source">The layer of the winning Hide rule.</param>
/// <param name="Origin">Origin of the winning Hide rule, for diagnostics.</param>
/// <param name="Tools">The tools the parameter was stripped from.</param>
public sealed record HiddenParameterGroup(string Parameter, ParameterRuleSource Source, string Origin, IReadOnlyList<string> Tools);

/// <summary>Immutable set of parameter visibility rules that drives the tool surface.</summary>
/// <param name="Visibility">The rules, in the order they were supplied.</param>
public sealed record ToolParameterSurfaceOptions(IReadOnlyList<ParameterVisibilityRule> Visibility)
{
    /// <summary>Options with no rules.</summary>
    public static ToolParameterSurfaceOptions Empty { get; } = new([]);

    /// <summary>Origin recorded on rules that come from the lean schema profile.</summary>
    public const string LeanProfileOrigin = "--schema-profile=lean";

    /// <summary>Origin recorded on the always-on rules for deprecated parameters.</summary>
    public const string DeprecatedOrigin = "deprecated parameter, still bound";

    /// <summary>
    /// Parameters stripped from the emitted schema in every profile but still bound at call time, as (tool, parameter).
    /// A Show rule from a later layer wins over them. Remove an entry together with the C# parameter.
    /// </summary>
    public static IReadOnlyList<(string Tool, string Parameter)> DeprecatedHidden { get; } = [("McpServerStatus", "settings")];

    /// <summary>Origin recorded on rules that come from the hide list (flag or environment variable).</summary>
    public const string HideListOrigin = "--hide-params / ROSLYNSENTINEL_HIDE_PARAMS";

    /// <summary>
    /// Builds options from an explicit profile and hidden-name list: the lean list as Profile rules when profile is Lean,
    /// then each hidden name through ParseHideList as EnvOrFlag rules (ordinal order): a "Tool.param" entry is
    /// tool-scoped, any other entry is an unscoped literal. Reads no startup statics for profile or hidden names.
    /// </summary>
    /// <param name="profile">The schema profile to apply.</param>
    /// <param name="hiddenParameters">The hidden parameter entries, as supplied by the caller.</param>
    /// <returns>The parameter surface options for the given inputs.</returns>
    public static ToolParameterSurfaceOptions From(SchemaProfile profile, IReadOnlyCollection<string> hiddenParameters)
    {
        var rules = new List<ParameterVisibilityRule>();
        foreach (var (tool, parameter) in DeprecatedHidden)
        {
            rules.Add(new ParameterVisibilityRule(tool, parameter, ParameterVisibility.Hide, ParameterRuleSource.Profile, DeprecatedOrigin));
        }

        if (profile == SchemaProfile.Lean)
        {
            foreach (var name in SchemaOptions.LeanHiddenParameters)
            {
                rules.Add(new ParameterVisibilityRule(null, name, ParameterVisibility.Hide, ParameterRuleSource.Profile, LeanProfileOrigin));
            }
        }

        // A dotted "Tool.param" entry scopes to that tool; any other entry is an unscoped literal (ParseHideList).
        rules.AddRange(ParseHideList(string.Join(",", hiddenParameters.OrderBy(n => n, StringComparer.Ordinal)), ParameterRuleSource.EnvOrFlag, HideListOrigin));

        return new ToolParameterSurfaceOptions(rules);
    }

    /// <summary>
    /// Builds options from startup state: the lean list as Profile rules when SchemaOptions.Profile is Lean, then each
    /// SchemaOptions.HiddenParameters entries through ParseHideList as EnvOrFlag rules (ordinal order): a "Tool.param"
    /// entry is tool-scoped, any other entry is an unscoped literal. Reads the statics when called.
    /// </summary>
    /// <returns>The startup parameter surface options.</returns>
    public static ToolParameterSurfaceOptions FromStartup() => From(SchemaOptions.Profile, SchemaOptions.HiddenParameters);

    /// <summary>
    /// Parses a hide list. Splits on ',' and ';', trims, and drops empties. "Tool.param" (exactly one '.', both sides
    /// non-empty) scopes the rule to a tool; anything else is an unscoped Hide rule for the literal text. Never throws.
    /// </summary>
    /// <param name="raw">The raw hide list text, or null.</param>
    /// <param name="source">The layer the parsed rules belong to.</param>
    /// <param name="origin">Human-readable origin recorded on each rule.</param>
    /// <returns>The parsed Hide rules.</returns>
    public static IReadOnlyList<ParameterVisibilityRule> ParseHideList(string? raw, ParameterRuleSource source, string origin)
        {
        var rules = new List<ParameterVisibilityRule>();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return rules;
        }

        foreach (var part in raw.Split(',', ';'))
        {
            var entry = part.Trim();
            if (entry.Length == 0)
            {
                continue;
            }

            var sides = entry.Split('.');
            if (sides.Length == 2 && sides[0].Trim().Length > 0 && sides[1].Trim().Length > 0)
            {
                rules.Add(new ParameterVisibilityRule(sides[0].Trim(), sides[1].Trim(), ParameterVisibility.Hide, source, origin));
            }
            else
            {
                rules.Add(new ParameterVisibilityRule(null, entry, ParameterVisibility.Hide, source, origin));
            }
        }

        return rules;
    }
}
