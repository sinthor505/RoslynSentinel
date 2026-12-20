using System.Xml.Linq;

using NUnit.Framework;

using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Ratchets;

// The area engine projects reference no Basic or Advanced project (plan_engines_analysis_modernization_projects.md).
// FlavorReferenceRatchetTests covers the Basic-flavor references of the Advanced and Experimental projects (and Engines.BuildTest).
[TestFixture]
[Category("Ratchet")]
public class AreaEngineReferenceRatchetTests
{
    private static readonly string[] Projects = { "RoslynSentinel.Engines.Analysis", "RoslynSentinel.Engines.Modernization" };

    [Test]
    public void AnalysisAndModernization_DoNotReferenceBasicOrAdvanced()
    {
        var root = RepoRootLocator.Find(AppContext.BaseDirectory);
        using (Assert.EnterMultipleScope())
        {
            foreach (var project in Projects)
            {
                var path = Path.Combine(root, project, project + ".csproj");
                Assert.That(File.Exists(path), Is.True, path + " is missing");
                if (!File.Exists(path))
                {
                    continue;
                }

                var references = XDocument.Load(path)
                    .Descendants()
                    .Where(element => element.Name.LocalName == "ProjectReference")
                    .Select(element => Path.GetFileNameWithoutExtension(((string?)element.Attribute("Include") ?? string.Empty).Replace('\\', '/')))
                    .ToList();

                Assert.That(references, Is.Not.Empty, project + " has no ProjectReference");
                Assert.That(
                    references.Where(name => name.EndsWith(".Basic", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".Advanced", StringComparison.OrdinalIgnoreCase)),
                    Is.Empty,
                    project + " must not reference a Basic or Advanced project");
            }
        }
    }
}
