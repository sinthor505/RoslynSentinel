using System.Xml.Linq;

using NUnit.Framework;

using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Ratchets;

// The Advanced and Experimental projects, and Engines.BuildTest and the two Core projects, reference no Basic-flavor project and global-using no Basic namespace
// (plan_remove_engines_basic_references.md, step 27). Sibling of AreaEngineReferenceRatchetTests, which covers the area engine projects.
[TestFixture]
[Category("Ratchet")]
public class FlavorReferenceRatchetTests
{
    private const string Fix = "Remove the reference; a Basic member that Advanced needs sits behind an interface in RoslynSentinel.Engines.Core.";

    private static readonly string[] Projects =
    {
        "RoslynSentinel.Engines.Advanced",
        "RoslynSentinel.Services.Advanced",
        "RoslynSentinel.Services.SubAgent",
        "RoslynSentinel.SubAgent.Harness",
        "RoslynSentinel.Tools.Advanced",
        "RoslynSentinel.Tools.SubAgent",
        "RoslynSentinel.Tools.Experimental",
        "RoslynSentinel.Engines.BuildTest",
        "RoslynSentinel.Services.Core",
        "RoslynSentinel.Tools.Core",
    };

    [Test]
    public void FlavorProjects_DoNotProjectReferenceBasicProjects()
    {
        var root = RepoRootLocator.Find(AppContext.BaseDirectory);
        var offenders = new List<string>();
        using (Assert.EnterMultipleScope())
        {
            foreach (var project in Projects)
            {
                var document = LoadProject(root, project);
                if (document is null)
                {
                    continue;
                }

                var references = Attributes(document, "ProjectReference")
                    .Select(include => Path.GetFileNameWithoutExtension(include) ?? string.Empty)
                    .ToList();
                Assert.That(references, Is.Not.Empty, project + " has no ProjectReference");
                offenders.AddRange(references
                    .Where(name => name.EndsWith(".Basic", StringComparison.OrdinalIgnoreCase))
                    .Select(name => project + " -> ProjectReference " + name));
            }

            Assert.That(offenders, Is.Empty, "Basic ProjectReference found (project -> reference). " + Fix);
        }
    }

    [Test]
    public void FlavorProjects_DoNotGlobalUsingBasicNamespaces()
    {
        var root = RepoRootLocator.Find(AppContext.BaseDirectory);
        var offenders = new List<string>();
        using (Assert.EnterMultipleScope())
        {
            foreach (var project in Projects)
            {
                var document = LoadProject(root, project);
                if (document is null)
                {
                    continue;
                }

                offenders.AddRange(Attributes(document, "Using")
                    .Where(ns => ns.StartsWith("RoslynSentinel.", StringComparison.Ordinal) && ns.Split('.').Contains("Basic"))
                    .Select(ns => project + " -> Using " + ns));
            }

            Assert.That(offenders, Is.Empty, "Basic global using found (project -> using). " + Fix);
        }
    }

    // Records a failure and returns null when the csproj is missing, so a renamed project cannot make the ratchet pass vacuously.
    private static XDocument? LoadProject(string root, string project)
    {
        var path = Path.Combine(root, project, project + ".csproj");
        Assert.That(File.Exists(path), Is.True, path + " is missing");
        return File.Exists(path) ? XDocument.Load(path) : null;
    }

    private static IEnumerable<string> Attributes(XDocument document, string elementName) =>
        document.Descendants()
            .Where(element => element.Name.LocalName == elementName)
            .Select(element => ((string?)element.Attribute("Include") ?? string.Empty).Replace('\\', '/'));
}
