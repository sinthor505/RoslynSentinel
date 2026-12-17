using NUnit.Framework;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Engines.Basic;

// Folder-equals-namespace ratchet for RoslynSentinel.Engines.Basic (plan_engines_basic_namespace_grouping.md, Step 1).
// A .cs file under a subfolder of RoslynSentinel.Engines.Basic/ declares RoslynSentinel.Engines.<folder> when <folder> is in LiftFolders,
// otherwise RoslynSentinel.Engines.Basic.<folder>. <folder> is the file's containing folder relative to the project, dot-joined.
// Root-level files are not checked. bin and obj are excluded.
[TestFixture]
[Category("Ratchet")]
public class EnginesBasicNamespaceRatchetTests
{
    private const string ProjectFolder = "RoslynSentinel.Engines.Basic";
    private const string LiftedNamespacePrefix = "RoslynSentinel.Engines";

    // Folders whose namespace lifts out of Basic to RoslynSentinel.Engines.<folder>.
    private static readonly string[] LiftFolders = { "Core.Navigation", "Core.Support", "Analysis", "Modernization" };

    [Test]
    public void CapabilityFolders_FilesMatchTheirFolderNamespace()
    {
        var root = RepoRoot();
        var declared = NamespaceDeclarationScan.ByFile(root, ProjectFolder);
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, ProjectFolder), "*.cs", SearchOption.AllDirectories))
        {
            var relativePath = Path.GetRelativePath(root, file).Replace('\\', '/');
            var segments = relativePath.Split('/');
            if (segments.Any(segment => segment is "bin" or "obj") || segments.Length < 3)
            {
                continue; // bin and obj are excluded; a root-level file (ProjectFolder/File.cs) is not checked
            }

            var folder = string.Join('.', segments[1..^1]);
            var expected = (LiftFolders.Contains(folder, StringComparer.Ordinal) ? LiftedNamespacePrefix : ProjectFolder) + "." + folder;
            if (!declared.TryGetValue(relativePath, out var actual))
            {
                offenders.Add(relativePath + " declares no file-scoped namespace");
            }
            else if (actual != expected)
            {
                offenders.Add(relativePath + " declares " + actual + ", expected " + expected);
            }
        }

        offenders.Sort(StringComparer.Ordinal);
        Assert.That(offenders, Is.Empty,
            "Files in a capability folder must declare the folder's namespace:\n" + string.Join("\n", offenders));
    }

    private static string RepoRoot() => RepoRootLocator.Find(AppContext.BaseDirectory);
}
