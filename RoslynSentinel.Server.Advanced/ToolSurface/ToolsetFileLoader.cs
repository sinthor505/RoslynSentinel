using System.Text.Json;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Common.Utilities;

namespace RoslynSentinel.Server.Advanced.ToolSurface;

/// <summary>Loads toolset definitions from embedded shipped JSON, from files, and from inline lists.</summary>
public static class ToolsetFileLoader
{
    /// <summary>Manifest resource name prefix for shipped toolset JSON files.</summary>
    public const string ResourcePrefix = "RoslynSentinel.Server.Advanced.ToolSurface.Shipped.";

    /// <summary>Options shared by every toolset JSON read: camel-case names, comments skipped, trailing commas allowed.</summary>
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Names of every shipped toolset, sorted.</summary>
    public static IReadOnlyList<string> ShippedNames => typeof(ToolsetFileLoader).Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal))
        .Select(n => n[ResourcePrefix.Length..^".json".Length])
        .OrderBy(n => n, StringComparer.Ordinal)
        .ToList();

    /// <summary>Loads a shipped toolset by name; throws when unknown.</summary>
    /// <param name="name">The shipped toolset name.</param>
    public static ToolsetDefinition LoadShipped(string name)
    {
        var definition = TryLoadShipped(name);
        if (definition is not null)
        {
            return definition;
        }

        var candidates = NameCandidates.Rank(name, ShippedNames, n => n).Select(c => c.Item).ToList();
        throw new ToolsetValidationException([new ToolsetProblem(ToolsetProblemKind.UnknownToolset, name, "shipped", null, candidates)]);
    }

    /// <summary>Loads a shipped toolset by name; returns null when unknown.</summary>
    /// <param name="name">The shipped toolset name.</param>
    public static ToolsetDefinition? TryLoadShipped(string name)
    {
        var match = ShippedNames.FirstInOrderOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            return null;
        }

        using var stream = typeof(ToolsetFileLoader).Assembly.GetManifestResourceStream(ResourcePrefix + match + ".json");
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), match);
    }

    /// <summary>Loads a toolset definition from a JSON file.</summary>
    /// <param name="path">The file path.</param>
    public static ToolsetDefinition LoadFile(string path)
    {
        if (!File.Exists(path))
        {
            throw new ToolsetValidationException([new ToolsetProblem(ToolsetProblemKind.MissingFile, path, path, null, Array.Empty<string>())]);
        }

        return Parse(File.ReadAllText(path), path);
    }

    /// <summary>Parses a toolset definition from JSON text.</summary>
    /// <param name="json">The JSON text.</param>
    /// <param name="sourceLabel">The label used in problems that point at this text.</param>
    public static ToolsetDefinition Parse(string json, string sourceLabel)
    {
        ToolsetDefinition? raw;
        try
        {
            raw = JsonSerializer.Deserialize<ToolsetDefinition>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            var line = (int)(ex.LineNumber ?? 0) + 1;
            throw new ToolsetValidationException([new ToolsetProblem(ToolsetProblemKind.InvalidJson, sourceLabel, sourceLabel, line, Array.Empty<string>())]);
        }

        var name = string.IsNullOrWhiteSpace(raw?.Name) ? Path.GetFileNameWithoutExtension(sourceLabel) : raw!.Name;
        return new ToolsetDefinition(
            name,
            raw?.Description,
            raw?.Extends ?? Array.Empty<string>(),
            raw?.Tools ?? Array.Empty<string>(),
            raw?.Exclude ?? Array.Empty<string>());
    }

    /// <summary>Builds an anonymous toolset definition from a comma-separated list of tool names.</summary>
    /// <param name="commaSeparatedNames">The comma-separated tool names.</param>
    public static ToolsetDefinition FromInlineList(string commaSeparatedNames)
    {
        var tools = commaSeparatedNames.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        if (tools.Count == 0)
        {
            throw new ToolsetValidationException([new ToolsetProblem(ToolsetProblemKind.EmptyList, ToolSurfaceNames.Inline, ToolSurfaceNames.Inline, null, Array.Empty<string>())]);
        }

        return new ToolsetDefinition(ToolSurfaceNames.Inline, null, Array.Empty<string>(), tools, Array.Empty<string>());
    }
}
