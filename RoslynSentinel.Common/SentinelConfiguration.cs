using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace RoslynSentinel.Common;

public class SentinelConfiguration
{
    private readonly ConcurrentDictionary<string, bool> _features = new(StringComparer.Ordinal);

    public SentinelConfiguration()
    {
        InitializeDefaults();
    }

    private void InitializeDefaults()
    {
        foreach (var rule in AnalyzerRuleCatalog.All)
        {
            _features[rule.Name] = true;
        }
    }

    /// <summary>Throws ArgumentException naming every rule name that is not in AnalyzerRuleCatalog.All.</summary>
    private static void ThrowIfUnknown(IEnumerable<string> names)
    {
        var unknown = names.Where(name => !AnalyzerRuleCatalog.IsKnown(name)).Select(name => $"'{name}'").ToList();
        if (unknown.Count > 0)
        {
            throw new ArgumentException($"Unknown analyzer rule name(s): {string.Join(", ", unknown)}. Valid names come from AnalyzerRuleCatalog.All.");
        }
    }

    /// <summary>Returns whether the named analyzer rule is enabled.</summary>
    /// <exception cref="ArgumentException">The name is not a rule in AnalyzerRuleCatalog.All.</exception>
    public bool IsRuleEnabled(string name)
    {
        ThrowIfUnknown(new[] { name });
        return _features[name];
    }

    /// <summary>Sets the named analyzer rule enabled or disabled.</summary>
    /// <exception cref="ArgumentException">The name is not a rule in AnalyzerRuleCatalog.All.</exception>
    public void SetRuleStatus(string name, bool enabled)
    {
        ThrowIfUnknown(new[] { name });
        _features[name] = enabled;
    }

    /// <summary>Applies all updates, or none when any name is unknown.</summary>
    /// <exception cref="ArgumentException">A name is not a rule in AnalyzerRuleCatalog.All.</exception>
    public void BatchUpdateRuleStatus(List<KeyValuePair<string, bool>> updates)
    {
        ThrowIfUnknown(updates.Select(update => update.Key));
        foreach (var update in updates)
        {
            _features[update.Key] = update.Value;
        }
    }

    /// <summary>Returns the rules in catalog order, optionally limited to the named rules.</summary>
    /// <exception cref="ArgumentException">A filter name is not a rule in AnalyzerRuleCatalog.All.</exception>
    public List<AnalyzerRuleStatus> GetRuleStatuses(List<string>? filter = null)
    {
        var names = filter == null || filter.Count == 0 ? null : filter;
        if (names != null)
        {
            ThrowIfUnknown(names);
        }

        return AnalyzerRuleCatalog.All
            .Where(rule => names == null || names.Contains(rule.Name, StringComparer.Ordinal))
            .Select(rule => new AnalyzerRuleStatus(rule.Name, rule.Category, rule.Description, _features[rule.Name]))
            .ToList();
    }
}
