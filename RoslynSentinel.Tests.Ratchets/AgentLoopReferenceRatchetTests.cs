using System.Xml.Linq;

using NUnit.Framework;

using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Ratchets;

// AgentLoop reference ratchet (plan_sdk_free_below_tools.md, Step 7; R3). AgentLoop is the MCP client loop and uses the SDK, so
// nothing below the Tools layer (Common, Git, Engines.*, Services.*) may have a ProjectReference to it, except the projects in
// docs/known-agentloop-references.txt (the SubAgent feature code in Services.Advanced, until plan 6f moves it up).
// Baseline: one "<project> | <reason>" line per referencing project; the set must equal the baseline and a stale line fails.
// Growth rule: a new referencing project fails until the reference is removed. Refresh: SetBaseline.
[TestFixture]
[Category("Ratchet")]
public class AgentLoopReferenceRatchetTests
{
    private const string AgentLoopProject = "RoslynSentinel.AgentLoop";
    private const string BaselineRelativePath = "docs/known-agentloop-references.txt";

    private static readonly string[] BaselineHeader =
    {
        "# Projects at or below the Services layer (Common, Git, Engines.*, Services.*) with a ProjectReference to RoslynSentinel.AgentLoop.",
        "# Checked by AgentLoopReferenceRatchetTests.NothingAtOrBelowServicesReferencesAgentLoop: the set must equal this list; a stale line fails too.",
        "# Growth fails: AgentLoop uses the MCP SDK, so only Tools.* and above may reference it.",
        "# Refresh after a deliberate change: set ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1 and run the test; it keeps existing reasons.",
        "# Line format: <project> | <reason>",
    };

    [Test]
    public void NothingAtOrBelowServicesReferencesAgentLoop()
    {
        var root = RepoRootLocator.Find(AppContext.BaseDirectory);
        var offenders = new List<string>();
        var checkedProjects = 0;
        foreach (var directory in Directory.GetDirectories(root))
        {
            var name = Path.GetFileName(directory);
            var csproj = Path.Combine(directory, name + ".csproj");
            if (!IsBelowTools(name) || !File.Exists(csproj))
            {
                continue;
            }

            checkedProjects++;
            var references = XDocument.Load(csproj).Descendants()
                .Where(element => element.Name.LocalName == "ProjectReference")
                .Select(element => Path.GetFileNameWithoutExtension(((string?)element.Attribute("Include") ?? string.Empty).Replace('\\', '/')));
            if (references.Contains(AgentLoopProject, StringComparer.Ordinal))
            {
                offenders.Add(name);
            }
        }

        Assert.That(checkedProjects, Is.GreaterThan(5), "The scan found too few projects; the repo root lookup is broken.");
        SetBaseline.Verify(
            root,
            BaselineRelativePath,
            offenders,
            BaselineHeader,
            "Fix: remove the ProjectReference to RoslynSentinel.AgentLoop; client-loop code belongs in Tools.* or above.");
    }

    private static bool IsBelowTools(string directoryName) =>
        directoryName is "RoslynSentinel.Common" or "RoslynSentinel.Git"
        || directoryName.StartsWith("RoslynSentinel.Engines.", StringComparison.Ordinal)
        || directoryName.StartsWith("RoslynSentinel.Services.", StringComparison.Ordinal);
}
