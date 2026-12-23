using System.Reflection;
using ModelContextProtocol.Server;

namespace RoslynSentinel.Server.Advanced.ToolSurface;

/// <summary>
/// A host-registered patch that rewrites phrases in every tool's description and schema descriptions. It is not one of
/// <see cref="DefaultToolSchemaPatches"/>, so a surface without it (every default and every other eval arm) is unchanged.
/// The ReplaceRange edit arm registers it to take the hidden ReplaceSnippet tool's name out of the other tools' text.
/// </summary>
public sealed class TextRewriteToolSchemaPatch : IToolSchemaPatch
{
    private readonly IReadOnlyList<(string Phrase, string Replacement)> _rewrites;

    /// <summary>Creates the patch; <paramref name="rewrites"/> are applied in order, ordinal.</summary>
    /// <param name="name">Patch name recorded in the tool surface snapshot.</param>
    /// <param name="rewrites">Phrase and replacement pairs.</param>
    public TextRewriteToolSchemaPatch(string name, IReadOnlyList<(string Phrase, string Replacement)> rewrites)
    {
        Name = name;
        _rewrites = rewrites;
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public int Order => 500;

    /// <inheritdoc />
    public void Apply(McpServerTool tool, MethodInfo toolMethod) =>
        McpToolSchemaPatcher.ApplyTextRewrites(tool, _rewrites);
}
