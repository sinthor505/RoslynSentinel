using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Server;

// Ratchet for direct disk calls left in Engines.Core.Workspace (plan_pwm_test_double_real_hub.md, Q12). The workspace
// does its disk access through IFileSystem, so that the test double can run the real manager in memory; a new File.*
// call on the write path would bypass that seam unnoticed. One baseline line per call occurrence; comments and string
// text are not scanned.
// Refresh (removes stale lines only): set ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1 and run DirectDiskCalls_MatchBaseline.
[TestFixture]
[Category("Ratchet")]
public class WorkspaceDiskAccessRatchetTests
{
    private const string BaselineRelativePath = "docs/known-workspace-disk-access.txt";
    private const string ScannedProject = "RoslynSentinel.Engines.Core.Workspace";
    private const string UpdateEnvVar = "ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES";

    private static readonly string[] StaticOwners = ["File", "Directory", "FileIoHelper"];

    private static readonly string[] ConstructedTypes =
        ["FileStream", "StreamReader", "StreamWriter", "FileInfo", "DirectoryInfo", "FileSystemWatcher"];

    private static readonly BaselineWording Wording = new(
        "new direct disk call (not in baseline): ",
        "baseline entry no longer present (remove it): ",
        "Route the call through IFileSystem; if it must use the real disk, add the line to " + BaselineRelativePath + ".",
        "The baseline is stale: those calls are gone, so remove their lines from " + BaselineRelativePath + ".",
        "To remove stale lines: set " + UpdateEnvVar + "=1 and run WorkspaceDiskAccessRatchetTests.DirectDiskCalls_MatchBaseline. The rewrite refuses to add a line.");

    private static readonly string[] BaselineHeader =
    [
        "# Known direct disk calls in Engines.Core.Workspace: ratchet baseline for WorkspaceDiskAccessRatchetTests.",
        "# These calls do not go through IFileSystem. This file may only shrink. A repeated call is a repeated line.",
        "# Refresh after removing a call: set ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1 and run",
        "# WorkspaceDiskAccessRatchetTests.DirectDiskCalls_MatchBaseline. Line format: <file> | <call>",
    ];

    [Test]
    public void DirectDiskCalls_MatchBaseline()
    {
        var repoRoot = RepoRootLocator.Find(AppContext.BaseDirectory);
        var baselinePath = Path.Combine(repoRoot, BaselineRelativePath);
        var files = Directory.EnumerateFiles(Path.Combine(repoRoot, ScannedProject), "*.cs", SearchOption.AllDirectories)
            .Select(path => (Path: path, Relative: Path.GetRelativePath(repoRoot, path).Replace('\\', '/')))
            .Where(file => !file.Relative.Contains("/bin/", StringComparison.Ordinal) && !file.Relative.Contains("/obj/", StringComparison.Ordinal))
            .ToList();
        Assert.That(files, Is.Not.Empty, "no source files found under " + ScannedProject);

        var current = files
            .SelectMany(file => Scan(File.ReadAllText(file.Path)).Select(call => file.Relative + " | " + call))
            .OrderBy(line => line, StringComparer.Ordinal)
            .ToList();
        if (Environment.GetEnvironmentVariable(UpdateEnvVar) == "1")
        {
            Assert.That(RatchetBaselineFile.TryRewrite(baselinePath, BaselineHeader.Concat(current).ToList()), Is.Null);
            return;
        }

        var drift = RatchetBaselineFile.Describe(RatchetBaselineFile.Compare(current, RatchetBaselineFile.Load(baselinePath)), Wording);
        Assert.That(drift, Is.Null, drift);
    }

    [Test]
    public void Scan_ReportsEachCallForm()
    {
        const string source = """
            class Sample
            {
                void Run()
                {
                    File.Exists("a");
                    System.IO.File.Exists("a");
                    Directory.CreateDirectory("d");
                    FileIoHelper.WriteAllTextAsync("a", "b");
                    var disk = DiskFileSystem.Instance;
                    var stream = new FileStream("a", FileMode.Open);
                    var reader = new StreamReader("a");
                    var writer = new System.IO.StreamWriter("a");
                    var info = new FileInfo("a");
                    var folder = new DirectoryInfo("d");
                    var watcher = new FileSystemWatcher("d") { EnableRaisingEvents = true };
                    // File.Delete("commented");
                    /* Directory.Delete("commented"); */
                    var text = "File.Move(a, b)";
                }

                /// <summary>Unlike File.ReadAllText(path).</summary>
                void Documented() { }
            }
            """;

        Assert.That(Scan(source), Is.EquivalentTo(new[]
        {
            "File.Exists",
            "File.Exists",
            "Directory.CreateDirectory",
            "FileIoHelper.WriteAllTextAsync",
            "DiskFileSystem.Instance",
            "new FileStream",
            "new StreamReader",
            "new StreamWriter",
            "new FileInfo",
            "new DirectoryInfo",
            "new FileSystemWatcher",
        }));
    }

    // Matches on tokens, so comments (trivia) and string text never match.
    private static List<string> Scan(string sourceText)
    {
        var tokens = CSharpSyntaxTree.ParseText(sourceText).GetRoot().DescendantTokens().ToList();
        var calls = new List<string>();
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].IsKind(SyntaxKind.NewKeyword))
            {
                // The type name is the last identifier of a possibly qualified name.
                var last = i + 1;
                while (last + 2 < tokens.Count && (tokens[last + 1].IsKind(SyntaxKind.DotToken) || tokens[last + 1].IsKind(SyntaxKind.ColonColonToken)))
                {
                    last += 2;
                }

                if (last < tokens.Count && ConstructedTypes.Contains(tokens[last].ValueText, StringComparer.Ordinal))
                {
                    calls.Add("new " + tokens[last].ValueText);
                }

                continue;
            }

            if (i + 2 >= tokens.Count || !tokens[i].IsKind(SyntaxKind.IdentifierToken) || !tokens[i + 1].IsKind(SyntaxKind.DotToken))
            {
                continue;
            }

            var owner = tokens[i].ValueText;
            var member = tokens[i + 2].ValueText;
            if (StaticOwners.Contains(owner, StringComparer.Ordinal) || (owner == "DiskFileSystem" && member == "Instance"))
            {
                calls.Add(owner + "." + member);
            }
        }

        return calls;
    }
}
