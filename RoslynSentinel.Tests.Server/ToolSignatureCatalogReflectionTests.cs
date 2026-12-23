using System;
using System.Linq;

using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("WorkspaceTools")]
public class ToolSignatureCatalogReflectionTests
{

    [Test]
    public void FromLoadedAssemblies_IsNonEmpty()
    {
        Assert.That(ToolSignatureCatalogReflection.FromLoadedAssemblies().ToolNames.Count, Is.GreaterThan(20));
    }

    [Test]
    public void FromLoadedAssemblies_CalledTwice_GivesEqualToolNameSets()
    {
        var first = ToolSignatureCatalogReflection.FromLoadedAssemblies().ToolNames.OrderBy(n => n, StringComparer.Ordinal).ToArray();
        var second = ToolSignatureCatalogReflection.FromLoadedAssemblies().ToolNames.OrderBy(n => n, StringComparer.Ordinal).ToArray();

        Assert.That(second, Is.EqualTo(first));
    }
}
