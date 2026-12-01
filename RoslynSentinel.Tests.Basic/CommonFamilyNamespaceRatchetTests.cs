using System.Text.RegularExpressions;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Basic;

// Family namespace ratchet for RoslynSentinel.Common (plan_common_family_namespace_sweep.md, Step 1).
// The root namespace RoslynSentinel.Common is shrink-only: a file listed in docs/known-common-root-namespace-files.txt moves to its
// family folder (RoslynSentinel.Common/<Family>/, namespace RoslynSentinel.Common.<Family>) and its line is removed in the same commit.
// The scan is syntactic: the first namespace declaration of each .cs file under RoslynSentinel.Common (bin, obj and Worktree excluded).
// Growth rule: a new root-namespace file fails RootNamespaceFiles_AreExactlyTheBaseline until it moves to its family folder.
// Shrink rule: a listed file that no longer declares the root namespace fails the same test; remove its line.
// Excluded from the family check: the folders in ExemptFamilyFolders.
[TestFixture]
[Category("Ratchet")]
public class CommonFamilyNamespaceRatchetTests
{
    private const string CommonFolder = "RoslynSentinel.Common";
    private const string RootNamespace = "RoslynSentinel.Common";
    private const string BaselineRelativePath = "docs/known-common-root-namespace-files.txt";

    // ToolSurface, Workspace and AgentLoop hold mixed or hub content. Configuration is exempt only until Step 12 of
    // plan_common_family_namespace_sweep.md removes it from this list.
    private static readonly string[] ExemptFamilyFolders = { "ToolSurface", "Workspace", "AgentLoop", "Configuration" };

    private static readonly Regex NamespaceDeclaration = new(@"^\s*namespace\s+([A-Za-z_][\w.]*)\s*[;{]", RegexOptions.Multiline);

    [Test]
    public void RootNamespaceFiles_AreExactlyTheBaseline()
    {
        var rootFiles = NamespaceByFile()
            .Where(entry => entry.Value == RootNamespace)
            .Select(entry => entry.Key)
            .ToHashSet(StringComparer.Ordinal);
        var baseline = LoadBaseline();

        var extra = rootFiles.Except(baseline, StringComparer.Ordinal)
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => "extra (declares the root namespace, not in the baseline): " + path);
        var missing = baseline.Except(rootFiles, StringComparer.Ordinal)
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => "missing (in the baseline, no longer declares the root namespace): " + path);
        var differences = extra.Concat(missing).ToList();

        Assert.That(differences, Is.Empty,
            "Root-namespace files differ from " + BaselineRelativePath + ". Move a new file to its family folder and namespace; "
            + "remove the line of a file that moved.\n" + string.Join("\n", differences));
    }

    [Test]
    public void FamilyFolders_FilesMatchTheirFolderNamespace()
    {
        var offenders = new List<string>();
        foreach (var (path, declared) in NamespaceByFile())
        {
            var segments = path.Split('/');
            if (segments.Length < 3)
            {
                continue; // a file directly in RoslynSentinel.Common is covered by RootNamespaceFiles_AreExactlyTheBaseline
            }

            var folder = segments[1];
            if (ExemptFamilyFolders.Contains(folder, StringComparer.Ordinal))
            {
                continue;
            }

            var expected = RootNamespace + "." + folder;
            if (declared != expected)
            {
                offenders.Add(path + " declares " + declared + ", expected " + expected);
            }
        }

        offenders.Sort(StringComparer.Ordinal);
        Assert.That(offenders, Is.Empty,
            "Files in a family folder must declare the folder's namespace:\n" + string.Join("\n", offenders));
    }

    // Repo-relative forward-slash path of every RoslynSentinel.Common .cs file that declares a namespace, mapped to its first declaration.
    private static Dictionary<string, string> NamespaceByFile()
    {
        var root = RepoRoot();
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, CommonFolder), "*.cs", SearchOption.AllDirectories))
        {
            var relativePath = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (IsExcludedPath(relativePath))
            {
                continue;
            }

            var match = NamespaceDeclaration.Match(File.ReadAllText(file));
            if (match.Success)
            {
                result[relativePath] = match.Groups[1].Value;
            }
        }

        return result;
    }

    // Non-comment lines of the baseline file: one repo-relative path each. A missing file throws (no default baseline).
    private static HashSet<string> LoadBaseline()
    {
        var path = Path.Combine(RepoRoot(), BaselineRelativePath);
        return File.ReadAllLines(path)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToHashSet(StringComparer.Ordinal);
    }

    private static string RepoRoot() => RepoRootLocator.Find(AppContext.BaseDirectory);

    private static bool IsExcludedPath(string relativePath) =>
        relativePath.Replace('\\', '/').Split('/').Any(segment => segment is "bin" or "obj" or "Worktree");
}
