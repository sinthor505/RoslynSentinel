using NUnit.Framework;

using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Ratchets;

// Phase 6c Step 6 (plan_common_phase6c_hub_families_move.md). The hub families of RoslynSentinel.Common that stay in Common, each with
// the type that holds it. Baseline docs/known-common-hub-stayers.txt: one "<path> | <holder>" line per file; the set must equal the
// baseline and a stale line fails, so the list only shrinks. Refresh with SetBaseline's update variable after a deliberate change.
[TestFixture]
[Category("Ratchet")]
public class CommonHubStayerRatchetTests
{
    private const string BaselineRelativePath = "docs/known-common-hub-stayers.txt";

    private static readonly string[] HubFolders =
    {
        "EditApplication", "NotFound", "OperationLedger", "WorkspaceManagement", "Snippets", "Lookup", "LineEndings",
    };

    private static readonly string[] BaselineHeader =
    {
        "# Hub-family files that stay in RoslynSentinel.Common (plan_common_phase6c_hub_families_move.md, Step 6), each with the type that holds it.",
        "# Folders: EditApplication, NotFound, OperationLedger, WorkspaceManagement, Snippets, Lookup, LineEndings.",
        "# Checked by CommonHubStayerRatchetTests.HubFolderFiles_AreExactlyTheBaseline: the set must equal this list; a stale line fails too.",
        "# May only shrink: a file moves out and its line goes; a new hub file in Common fails the test.",
        "# Line format: <path> | <holder>   (holder = the type that keeps the file in Common, or the reason \"workspace interface (Target state)\").",
    };

    [Test]
    public void HubFolderFiles_AreExactlyTheBaseline()
    {
        var root = RepoRootLocator.Find(AppContext.BaseDirectory);
        var measured = HubFolders
            .SelectMany(folder => Directory.EnumerateFiles(
                Path.Combine(root, "RoslynSentinel.Common", folder), "*.cs", SearchOption.AllDirectories))
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .ToList();

        Assert.That(measured, Is.Not.Empty, "The hub folders are empty or missing; the repo root lookup is broken.");
        SetBaseline.Verify(
            root,
            BaselineRelativePath,
            measured,
            BaselineHeader,
            "Fix: a moved file leaves its line (remove it); a new hub file in Common needs a line with its holder. The set only shrinks.");
    }
}
