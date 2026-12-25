using System.Linq;
using System.Reflection;

using ModelContextProtocol.Server;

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
    public void EveryToolClassInToolsDlls_IsInTheCatalog()
    {
        // Scans the output folder for Tools assemblies: a Tools assembly copied there must appear
        // in the catalog even when no code names one of its types.
        var toolsAssemblies = Directory.GetFiles(AppContext.BaseDirectory, "RoslynSentinel.Tools.*.dll")
            .Select(path => Assembly.Load(AssemblyName.GetAssemblyName(path)))
            .Where(assembly => assembly.GetName().Name!.StartsWith("RoslynSentinel.Tools.", StringComparison.Ordinal))
            .ToList();

        Assert.That(
            toolsAssemblies.Select(a => a.GetName().Name),
            Is.SupersetOf(new[] { "RoslynSentinel.Tools.Basic", "RoslynSentinel.Tools.Advanced", "RoslynSentinel.Tools.Experimental", "RoslynSentinel.Tools.SubAgent" }),
            "The output folder must hold every Tools assembly Server.Advanced references.");

        // The server assembly declares the server-control tool classes, so it is checked too.
        var dllToolClasses = toolsAssemblies
            .Append(typeof(DeclaredToolCatalog).Assembly)
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .Select(type => type.FullName!)
            .ToHashSet(StringComparer.Ordinal);
        var catalogFullNames = DeclaredToolCatalog.Instance.ToolClassTypes
            .Select(type => type.FullName!)
            .ToHashSet(StringComparer.Ordinal);

        Assert.That(dllToolClasses, Is.Not.Empty, "No [McpServerToolType] classes were found in the tools assemblies.");

        var missing = dllToolClasses.Where(name => !catalogFullNames.Contains(name)).OrderBy(name => name, StringComparer.Ordinal).ToList();
        Assert.That(missing, Is.Empty, "Tool classes in the tools assemblies that the catalog lacks: " + string.Join(", ", missing));
    }

    [Test]
    public void EveryCatalogClass_DeclaresATool()
    {
        const BindingFlags AllMethods = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var offenders = DeclaredToolCatalog.Instance.ToolClassTypes
            .Where(type => !type.GetMethods(AllMethods).Any(method => method.GetCustomAttribute<McpServerToolAttribute>() is not null))
            .Select(type => type.FullName!)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        Assert.That(offenders, Is.Empty, "Catalog classes with no [McpServerTool] method: " + string.Join(", ", offenders));
    }

    [Test]
    public void ServerControlClasses_AreBasicNotAdvanced()
    {
        var catalog = DeclaredToolCatalog.Instance;
        var basic = catalog.BasicTypes.Select(type => type.Name).ToList();
        var advanced = catalog.AdvancedTypes.Select(type => type.Name).ToList();
        var expected = new Dictionary<string, string>
        {
            ["McpServerStatus"] = "ServerStatusTools",
            ["McpToolSearch"] = "McpToolSearchTools",
            ["McpToolsetControl"] = "ToolsetControlTools",
            ["McpServerControl"] = "ServerControlTools",
            ["GetLargeResult"] = "LargeResultTools",
        };

        using (Assert.EnterMultipleScope())
        {
            Assert.That(basic, Is.SupersetOf(expected.Values));
            Assert.That(advanced.Intersect(expected.Values), Is.Empty);
            foreach (var (tool, className) in expected)
            {
                Assert.That(catalog.ClassByTool[tool], Is.EqualTo(className), tool);
            }
        }
    }

    [Test]
    public void ToolsCoreToolClasses_AreBasicTypes()
    {
        var catalog = DeclaredToolCatalog.Instance;
        var coreTypes = new[]
        {
            typeof(RoslynSentinel.Tools.Core.SymbolNavigationTools),
            typeof(RoslynSentinel.Tools.Core.WorkspaceReadNavigationTools),
        };

        using (Assert.EnterMultipleScope())
        {
            Assert.That(catalog.BasicTypes, Is.SupersetOf(coreTypes));
            Assert.That(catalog.AdvancedTypes.Intersect(coreTypes), Is.Empty);
        }
    }

    [Test]
    public void Wildcard_IsDeclaredMinusOptIn()
    {
        var declared = DeclaredToolCatalog.Instance.ToolClassTypes
            .Select(type => type.Name)
            .ToHashSet(StringComparer.Ordinal);
        var expected = declared.Except(ToolClassRegistry.OptInClasses).Except(ToolClassRegistry.AlwaysOnToolClasses);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(DeclaredToolCatalog.Instance.WildcardClasses, Is.EquivalentTo(expected));

            // A stale hand-kept name would silently stop skipping its class.
            Assert.That(ToolClassRegistry.OptInClasses, Is.SubsetOf(declared));
            Assert.That(ToolClassRegistry.AlwaysOnToolClasses, Is.SubsetOf(declared));
        }
    }
}
