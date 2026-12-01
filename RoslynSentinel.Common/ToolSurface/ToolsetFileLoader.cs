namespace RoslynSentinel.Common.ToolSurface;

/// <summary>Loads toolset definitions from embedded shipped JSON, from files, and from inline lists.</summary>
public static class ToolsetFileLoader
{
    /// <summary>Manifest resource name prefix for shipped toolset JSON files.</summary>
    public const string ResourcePrefix = "RoslynSentinel.Common.ToolSurface.Shipped.";

    /// <summary>Names of every shipped toolset, sorted.</summary>
    public static IReadOnlyList<string> ShippedNames => throw new NotImplementedException(); // TODO implement (Step 2)

    /// <summary>Loads a shipped toolset by name; throws when unknown.</summary>
    /// <param name="name">The shipped toolset name.</param>
    public static ToolsetDefinition LoadShipped(string name)
    {
        throw new NotImplementedException(); // TODO implement (Step 2)
    }

    /// <summary>Loads a shipped toolset by name; returns null when unknown.</summary>
    /// <param name="name">The shipped toolset name.</param>
    public static ToolsetDefinition? TryLoadShipped(string name)
    {
        throw new NotImplementedException(); // TODO implement (Step 2)
    }

    /// <summary>Loads a toolset definition from a JSON file.</summary>
    /// <param name="path">The file path.</param>
    public static ToolsetDefinition LoadFile(string path)
    {
        throw new NotImplementedException(); // TODO implement (Step 2)
    }

    /// <summary>Parses a toolset definition from JSON text.</summary>
    /// <param name="json">The JSON text.</param>
    /// <param name="sourceLabel">The label used in problems that point at this text.</param>
    public static ToolsetDefinition Parse(string json, string sourceLabel)
    {
        throw new NotImplementedException(); // TODO implement (Step 2)
    }

    /// <summary>Builds an anonymous toolset definition from a comma-separated list of tool names.</summary>
    /// <param name="commaSeparatedNames">The comma-separated tool names.</param>
    public static ToolsetDefinition FromInlineList(string commaSeparatedNames)
    {
        throw new NotImplementedException(); // TODO implement (Step 2)
    }
}
