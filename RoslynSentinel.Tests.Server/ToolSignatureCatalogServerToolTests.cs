using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The ToolSignatureCatalogReflectionTests case that needs GetLargeResult, which the server assembly declares.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")]
public class ToolSignatureCatalogServerToolTests
{
    // The catalog force-loads only Tools.*; GetLargeResult is declared by the server assembly.
    [OneTimeSetUp]
    public void LoadServerToolAssembly() => _ = typeof(LargeResultTools).Assembly;

    [Test]
    public void FromLoadedAssemblies_ContainsKnownTools_WithServerRequiredRules()
    {
        var catalog = ToolSignatureCatalogReflection.FromLoadedAssemblies();

        Assert.That(catalog.Contains("GetLargeResult"), Is.True);
        Assert.That(catalog.Contains("ReadFile"), Is.True);
        Assert.That(catalog.Contains("Search"), Is.True);
        Assert.That(catalog.Contains("LoadSolution"), Is.True);

        foreach (var tool in new[] { "GetLargeResult", "ReadFile", "Search", "LoadSolution" })
        {
            Assert.That(RequireParameter(catalog, tool, "reason").Required, Is.True, $"{tool}.reason should be required");
        }

        Assert.That(RequireParameter(catalog, "GetLargeResult", "resultId").Required, Is.True);
        Assert.That(RequireParameter(catalog, "Search", "mode").Required, Is.True);
    }

    private static ToolParameterSpec RequireParameter(ToolSignatureCatalog catalog, string toolName, string parameterName)
    {
        Assert.That(catalog.TryGetParameters(toolName, out var parameters), Is.True, $"{toolName} is not in the catalog");
        return parameters.Single(p => p.Name == parameterName);
    }
}
