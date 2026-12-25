using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.RepoQuery;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests;

[TestFixture]
public class ServerBinaryStalenessTests
{
    private const string AssemblyName = "RoslynSentinel.Fake";
    private string _root = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "rs-staleness-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_root, recursive: true);

    // Deterministic emit so identical source yields an identical MVID, as in the real build.
    private string Emit(string relativeDir, string source, DateTime writeTimeUtc)
    {
        var dir = Path.Combine(_root, relativeDir);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, AssemblyName + ".dll");
        var result = CSharpCompilation.Create(
                AssemblyName,
                [CSharpSyntaxTree.ParseText(source)],
                [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true))
            .Emit(path);
        Assert.That(result.Success, Is.True, string.Join("; ", result.Diagnostics));
        File.SetLastWriteTimeUtc(path, writeTimeUtc);
        return path;
    }

    private static LoadedBinary Loaded(string path, string? configuration)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        return new LoadedBinary(AssemblyName, path, reader.GetGuid(reader.GetModuleDefinition().Mvid), configuration);
    }

    private static readonly DateTime Earlier = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Later = Earlier.AddHours(1);

    [Test]
    public void NewerBuildWithDifferentContent_IsStale()
    {
        var loaded = Emit("loaded", "public class A { }", Earlier);
        var newer = Emit("repo/bin/Debug/net10.0", "public class A { public int X; }", Later);

        var report = ServerBinaryStaleness.Evaluate([Loaded(loaded, "Debug")], [newer], _root);

        Assert.That(report.IsStale, Is.True);
        Assert.That(report.StaleAssemblies.Single().NewerPath, Is.EqualTo(newer));
    }

    [Test]
    public void NewerBuildWithIdenticalContent_IsNotStale()
    {
        var loaded = Emit("loaded", "public class A { }", Earlier);
        var rebuilt = Emit("repo/bin/Debug/net10.0", "public class A { }", Later);

        var report = ServerBinaryStaleness.Evaluate([Loaded(loaded, "Debug")], [rebuilt], _root);

        Assert.That(report.IsStale, Is.False, "A rebuild with unchanged content has the same MVID and must not flag.");
    }

    [Test]
    public void OlderBuildWithDifferentContent_IsNotStale()
    {
        var loaded = Emit("loaded", "public class A { }", Later);
        var older = Emit("repo/bin/Debug/net10.0", "public class A { public int X; }", Earlier);

        Assert.That(ServerBinaryStaleness.Evaluate([Loaded(loaded, "Debug")], [older], _root).IsStale, Is.False);
    }

    [Test]
    public void NewerBuildInADifferentConfiguration_IsNotStale()
    {
        var loaded = Emit("loaded", "public class A { }", Earlier);
        var release = Emit("repo/bin/Release/net10.0", "public class A { public int X; }", Later);

        Assert.That(ServerBinaryStaleness.Evaluate([Loaded(loaded, "Debug")], [release], _root).IsStale, Is.False,
            "A Release build must not flag a Debug-running server.");
    }

    private const string Sha40 = "0123456789abcdef0123456789abcdef01234567";

    [TestCase(null, null)]
    [TestCase("", null)]
    [TestCase("1.0.0", null)]
    [TestCase("1.0.0+abc1234", "abc1234")]
    [TestCase("1.0.0+" + Sha40, Sha40)]
    [TestCase("1.0.0+" + Sha40 + ".dirty", Sha40)]
    [TestCase("1.0.0+abc12", null)]
    [TestCase("1.0.0+" + Sha40 + "a", null)]
    [TestCase("1.0.0+build.5", null)]
    public void ParseBuildSha_ReadsTheLeadingHexRunAfterPlus(string? informationalVersion, string? expected)
    {
        Assert.That(ServerBuildInfo.ParseBuildSha(informationalVersion), Is.EqualTo(expected));
    }

    private static ChangedCommit Commit(string hash, params string[] paths) => new(hash, "Subject of " + hash, paths);

    private static string[] Hashes(params ChangedCommit[] commits) =>
        [.. ServerBinaryStaleness.FilterServerSourceCommits(commits, ServerBinaryStaleness.SourcePathPrefixes).Select(c => c.Hash)];

    [Test]
    public void FilterServerSourceCommits_DocsTestScriptAndPathlessCommits_AreExcluded()
    {
        Assert.That(Hashes(
            Commit("abc1234", "docs/a.md", "README.md"),
            Commit("bcd2345", "RoslynSentinel.Tests.Tools.Basic/T.cs", "scripts/x.ps1"),
            Commit("cde3456")), Is.Empty);
        Assert.That(Hashes(), Is.Empty);
    }

    [TestCase("RoslynSentinel.Common/x.cs")]
    [TestCase("RoslynSentinel.Git/x.cs")]
    [TestCase("RoslynSentinel.Services.Basic/x.cs")]
    [TestCase("RoslynSentinel.SubAgent.Harness/x.cs")]
    public void FilterServerSourceCommits_ServerSourcePath_IsIncludedWithHashAndSubject(string path)
    {
        var commits = ServerBinaryStaleness.FilterServerSourceCommits([Commit("def5678", path)], ServerBinaryStaleness.SourcePathPrefixes);

        Assert.That(commits, Is.EqualTo(new[] { new StaleCommit("def5678", "Subject of def5678") }));
    }

    [Test]
    public void FilterServerSourceCommits_MultiFileCommits_MatchOnAnyPathAndKeepTheGivenOrder()
    {
        Assert.That(Hashes(
            Commit("aaa1111", "docs/a.md", "RoslynSentinel.Tools.Basic/Y.cs", "RoslynSentinel.Engines.Basic/Z.cs"),
            Commit("bbb2222", "docs/b.md"),
            Commit("ccc3333", "RoslynSentinel.Server.Basic/Q.cs")), Is.EqualTo(new[] { "aaa1111", "ccc3333" }));
    }

    [Test]
    public void CheckNow_WithoutBuildSha_UsesTheLegacyBinScanNotGit()
    {
        var report = ServerBinaryStaleness.CheckNow(null, _root);

        Assert.That(report.StaleCommits, Is.Null, "Only the git path fills StaleCommits; the legacy scan leaves it null.");
    }

    [Test]
    public void EnumerateRepoBinaries_SkipsBinVscodeRefAndWorktreeFolders()
    {
        var kept = Emit("ProjA/bin/Debug/net10.0", "public class A { }", Earlier);
        Emit("bin-vscode/abc/Advanced", "public class A { }", Earlier);
        Emit("ProjA/bin/Debug/net10.0/ref", "public class A { }", Earlier);
        Emit("Worktree/bin/Debug/net10.0", "public class A { }", Earlier);

        Assert.That(ServerBinaryStaleness.EnumerateRepoBinaries(_root), Is.EquivalentTo([Path.GetFullPath(kept)]));
    }

    private static string? Uncommitted(params WorkingTreeChange[] changes) =>
        ServerBinaryStaleness.DescribeUncommittedChanges(changes, ServerBinaryStaleness.SourcePathPrefixes);

    [Test]
    public void DescribeUncommittedChanges_ServerSourceEntries_CountsThemAndNamesTheFirst()
    {
        var message = Uncommitted(
            new WorkingTreeChange("RoslynSentinel.Common/A.cs", null, ' ', 'M'),
            new WorkingTreeChange("RoslynSentinel.Tools.Basic/B.cs", null, '?', '?'),
            new WorkingTreeChange("docs/x.md", null, ' ', 'M'));

        Assert.That(message, Does.Contain("2 uncommitted").And.Contain("RoslynSentinel.Common/A.cs"));
    }

    [Test]
    public void DescribeUncommittedChanges_NoServerSourceEntriesOrNoChanges_ReturnsNull()
    {
        Assert.That(Uncommitted(new WorkingTreeChange("docs/x.md", null, ' ', 'M'), new WorkingTreeChange("scripts/y.ps1", null, '?', '?')), Is.Null);
        Assert.That(Uncommitted(), Is.Null);
    }

    [Test]
    public void DescribeUncommittedChanges_RenameIntoServerSource_DescribesTheNewPath()
    {
        var message = Uncommitted(new WorkingTreeChange("RoslynSentinel.Engines.Basic/New.cs", "docs/Old.cs", 'R', ' '));

        Assert.That(message, Does.Contain("New.cs"));
    }

    [Test]
    public void SourcePathPrefixes_MatchScriptsServerSourcePathsFile()
    {
        string? repoRoot = RepoRootLocator.TryFind(AppContext.BaseDirectory);
        if (repoRoot == null)
        {
            Assert.Fail("Could not find RoslynSentinel.slnx walking up from " + TestContext.CurrentContext.TestDirectory);
            return;
        }

        var listed = File.ReadAllLines(Path.Combine(repoRoot, "scripts", "server-source-paths.txt"))
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToArray();

        Assert.That(listed, Is.EqualTo(ServerBinaryStaleness.SourcePathPrefixes));
    }
}
