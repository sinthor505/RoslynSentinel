using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// A small declared-tool catalog for tests that resolve tool, class or toolset names without a server host:
/// class FileTools declares ReadFile and GetFileOutline (a wildcard class), class TestTools declares RunTest.
/// </summary>
internal sealed class TestDeclaredToolCatalog : IDeclaredToolCatalog
{
    public IReadOnlyDictionary<string, string> ClassByTool { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ReadFile"] = "FileTools",
        ["GetFileOutline"] = "FileTools",
        ["RunTest"] = "TestTools",
        ["TagTestCategories"] = "TestCategoryTaggingTools",
    };

    public IReadOnlySet<string> WildcardClasses { get; } = new HashSet<string>(StringComparer.Ordinal) { "FileTools" };
}
