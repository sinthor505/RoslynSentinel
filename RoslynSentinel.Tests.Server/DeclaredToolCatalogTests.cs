using System.Linq;

using RoslynSentinel.Server.Advanced;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class DeclaredToolCatalogTests
{
    [Test]
    public void CoversEveryToolsAssemblyTool_ExcludesTestAssemblies()
    {
        var catalog = DeclaredToolCatalog.Instance;
        var classNames = catalog.ToolClassTypes.Select(type => type.Name).ToHashSet(StringComparer.Ordinal);

        Assert.That(catalog.ClassByTool, Is.Not.Empty);
        Assert.That(catalog.ToolClassTypes.Select(type => type.Assembly.GetName().Name), Has.None.StartsWith("RoslynSentinel.Tests."));
        Assert.That(catalog.ClassByTool.Values.Except(classNames), Is.Empty);
    }

    [Test]
    public void ClassesSortedOrdinal()
    {
        var names = DeclaredToolCatalog.Instance.ToolClassTypes.Select(type => type.Name).ToList();

        Assert.That(names, Is.EqualTo(names.OrderBy(name => name, StringComparer.Ordinal)));
    }

    [Test]
    public void WildcardEqualsModeAllExpansion()
    {
        var allModes = new HashSet<string>(ToolClassRegistry.ModeToToolClasses.Keys, StringComparer.OrdinalIgnoreCase);
        ServerStartupHelpers.ParseArgs(new[] { "--mode=all" }, allModes, out _, out var activeModes, out _, out _, out _, out _, out _);
        var expected = ServerStartupHelpers.ResolveActiveToolClasses(
            activeModes,
            ToolClassRegistry.ModeToToolClasses,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Assert.That(expected, Is.Not.Empty);
        Assert.That(DeclaredToolCatalog.Instance.WildcardClasses, Is.EquivalentTo(expected));
    }
}
