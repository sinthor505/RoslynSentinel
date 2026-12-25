using System.Xml.Linq;

using NUnit.Framework;

using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Ratchets;

// Project direction ratchet (plan_sdk_free_below_tools.md, Step 7; R2). Every non-test csproj has a layer in LayerByProject, and a
// ProjectReference never points to a higher layer. CLAUDE.md: Common <- Git <- Engines.* <- Services.* <- Tools.* <- Rendering <- Server.*.
// An unlisted project (or a reference to one) fails the test: add it to the table. Test projects (RoslynSentinel.Tests*) are skipped.
// Baseline docs/known-project-direction-violations.txt: one "<project> -> <reference> | <reason>" line per upward reference; the set
// must equal the baseline and a stale line fails. Each violation also gets a `<!-- TODO: <violation> -->` comment in its csproj.
[TestFixture]
[Category("Ratchet")]
public class ProjectDirectionRatchetTests
{
    private const string Prefix = "RoslynSentinel.";
    private const string BaselineRelativePath = "docs/known-project-direction-violations.txt";

    // The one layer table (short name = project name without the RoslynSentinel. prefix). A reference may go to the same or a lower number.
    // Odd projects are placed by what they reference:
    //   AgentLoop references only Common, so it sits at the Git level (1); T4 (AgentLoopReferenceRatchetTests) separately bans references to it from below Tools.
    //   Utilities.AgentIdentityHook references no project: level 0.
    //   Utilities.PlanStepRunner is a console app over AgentLoop, Common and Git: level 7, above Server.
    private static readonly Dictionary<string, int> LayerByProject = new(StringComparer.Ordinal)
    {
        ["Common"] = 0,
        ["Utilities.AgentIdentityHook"] = 0,
        ["Git"] = 1,
        ["AgentLoop"] = 1,
        ["Engines.Core"] = 2,
        ["Engines.Core.Workspace"] = 2,
        ["Engines.Basic"] = 2,
        ["Engines.Advanced"] = 2,
        ["Engines.Analysis"] = 2,
        ["Engines.BuildTest"] = 2,
        ["Engines.Modernization"] = 2,
        ["Engines.RoslynFeatures"] = 2,
        ["Services.Core"] = 3,
        ["Services.Basic"] = 3,
        ["Services.Advanced"] = 3,
        ["Services.SubAgent"] = 3,
        ["SubAgent.Harness"] = 4,
        ["Tools.Core"] = 4,
        ["Tools.Basic"] = 4,
        ["Tools.Advanced"] = 4,
        ["Tools.Experimental"] = 4,
        ["Tools.SubAgent"] = 4,
        ["Rendering"] = 5,
        ["Server.Advanced"] = 6,
        ["Utilities.PlanStepRunner"] = 7,
    };

    private static readonly string[] BaselineHeader =
    {
        "# ProjectReferences that point to a higher layer of the table in ProjectDirectionRatchetTests (Common <- Git <- Engines.* <- Services.* <- Tools.* <- Rendering <- Server.*).",
        "# Checked by ProjectDirectionRatchetTests.ReferencesPointDownTheLayerTable: the set must equal this list; a stale line fails too.",
        "# Growth fails: reference downward. Each violation also has a TODO comment beside its ProjectReference in the csproj.",
        "# Refresh after a deliberate change: set ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1 and run the test; it keeps existing reasons.",
        "# Line format: <project> -> <reference> | <reason>",
    };

    [Test]
    public void ReferencesPointDownTheLayerTable()
    {
        var root = RepoRootLocator.Find(AppContext.BaseDirectory);
        var problems = new List<string>();
        var violations = new List<string>();
        var projects = 0;

        foreach (var directory in Directory.GetDirectories(root).Order(StringComparer.Ordinal))
        {
            var directoryName = Path.GetFileName(directory);
            var csproj = Path.Combine(directory, directoryName + ".csproj");
            if (!directoryName.StartsWith(Prefix, StringComparison.Ordinal)
                || directoryName.StartsWith("RoslynSentinel.Tests", StringComparison.Ordinal)
                || !File.Exists(csproj))
            {
                continue;
            }

            projects++;
            var name = directoryName[Prefix.Length..];
            if (!LayerByProject.TryGetValue(name, out var layer))
            {
                problems.Add("unlisted project (add it to LayerByProject): " + name);
                continue;
            }

            var references = XDocument.Load(csproj).Descendants()
                .Where(element => element.Name.LocalName == "ProjectReference")
                .Select(element => Path.GetFileNameWithoutExtension(((string?)element.Attribute("Include") ?? string.Empty).Replace('\\', '/')))
                .Where(reference => reference.StartsWith(Prefix, StringComparison.Ordinal))
                .Select(reference => reference[Prefix.Length..]);
            foreach (var reference in references)
            {
                if (!LayerByProject.TryGetValue(reference, out var referenceLayer))
                {
                    problems.Add("unlisted referenced project (add it to LayerByProject): " + name + " -> " + reference);
                }
                else if (referenceLayer > layer)
                {
                    violations.Add(name + " -> " + reference);
                }
            }
        }

        Assert.That(projects, Is.GreaterThan(10), "The scan found too few projects; the repo root lookup is broken.");
        Assert.That(problems, Is.Empty, "Every non-test project needs a layer in LayerByProject:\n  " + string.Join("\n  ", problems));
        SetBaseline.Verify(
            root,
            BaselineRelativePath,
            violations,
            BaselineHeader,
            "Fix: reference only the same or a lower layer (Common <- Git <- Engines.* <- Services.* <- Tools.* <- Rendering <- Server.*).");
    }
}
