using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace RoslynSentinel.Common.AnalyzerRules;

/// <summary>
/// Persists only the disabled analyzer rule names per solution root, in
/// <c>.roslynsentinel/analyzer-rules.json</c>. Enabled rules are never written.
/// </summary>
public sealed class AnalyzerRuleStore
{
    public const string FileName = "analyzer-rules.json";

    private readonly ILogger? _logger;

    public AnalyzerRuleStore(string solutionRoot, ILogger? logger = null)
    {
        FilePath = Path.Combine(solutionRoot, ".roslynsentinel", FileName);
        _logger = logger;
    }

    public string FilePath { get; }

    /// <summary>
    /// Returns the disabled rule names in file order, dropping unknown names with a warning each.
    /// Returns null when the file does not exist or cannot be read or parsed (a warning is logged for the latter).
    /// </summary>
    public IReadOnlyList<string>? LoadDisabled()
    {
        if (!File.Exists(FilePath))
        {
            return null;
        }

        string?[]? names;
        try
        {
            names = JsonSerializer.Deserialize<string?[]>(File.ReadAllText(FilePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger?.LogWarning(ex, "Could not read analyzer rule store {Path}; keeping default rule states", FilePath);
            return null;
        }

        if (names is null)
        {
            _logger?.LogWarning("Could not parse analyzer rule store {Path}; keeping default rule states", FilePath);
            return null;
        }

        var disabled = new List<string>();
        foreach (var name in names)
        {
            if (name is not null && AnalyzerRuleCatalog.IsKnown(name))
            {
                disabled.Add(name);
            }
            else
            {
                _logger?.LogWarning("Ignoring unknown analyzer rule '{Name}' in {Path}", name, FilePath);
            }
        }

        return disabled;
    }

    /// <summary>Writes the disabled rule names as an indented JSON array, creating the folder when needed.</summary>
    public void Save(IEnumerable<string> disabledNames)
    {
        var json = JsonSerializer.Serialize(disabledNames.ToList(), new JsonSerializerOptions { WriteIndented = true });
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger?.LogWarning(ex, "Could not write analyzer rule store {Path}", FilePath);
        }
    }
}
