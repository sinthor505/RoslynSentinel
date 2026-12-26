using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Fakes;

/// <summary>
/// ContosoOrdersInMemory plus a temp-directory copy of every seeded file, for tests whose tool reads the disk (MoveFile's
/// planner, non-project files) but which refuse, dry-run or only read. Every seeded file is in the manager's in-memory file
/// system too, and nothing the tool applies reaches the disk copies: assert through the manager (committed text,
/// Files, WorkspaceVersion).
/// </summary>
public sealed class SeededContosoOrders : IDisposable
{
    private const string CoreCsproj = "<Project Sdk=\"Microsoft.NET.Sdk\">\n</Project>\n";

    private readonly ContosoOrdersInMemory _workspace;

    private SeededContosoOrders(ContosoOrdersInMemory workspace) => _workspace = workspace;

    public FakeWorkspaceManager Manager => _workspace.Manager;

    /// <summary>Paths are relative to the solution root. A .cs file under a project folder also becomes a document of that project.</summary>
    public static SeededContosoOrders Create(params (string Path, string Content)[] files)
    {
        var documents = files
            .Select(f => (Path: f.Path.Replace('\\', '/'), f.Content))
            .Where(f => f.Path.EndsWith(".cs", StringComparison.Ordinal)
                && (f.Path.StartsWith(ContosoOrdersInMemory.CoreProject + "/", StringComparison.Ordinal)
                    || f.Path.StartsWith(ContosoOrdersInMemory.TestsProject + "/", StringComparison.Ordinal)))
            .ToArray();
        var seeded = new SeededContosoOrders(ContosoOrdersInMemory.CreateFromSolutionPaths(nullable: true, documents));
        seeded.Write(ContosoOrdersInMemory.CoreProject + "/" + ContosoOrdersInMemory.CoreProject + ".csproj", CoreCsproj);
        foreach (var (path, content) in files)
        {
            seeded.Write(path, content);
        }

        // A test may add a file on disk only, e.g. binary bytes the in-memory system cannot hold.
        // Set after seeding: with read-through on, Write would see the disk copy and skip the in-memory one,
        // and folder members answer from memory only.
        seeded.Manager.Files.ReadThroughToDisk = true;

        foreach (var project in new[] { ContosoOrdersInMemory.CoreProject, ContosoOrdersInMemory.TestsProject })
        {
            RecordedRestore.ForAsync(seeded.PathOf(project + "/" + project + ".csproj")).GetAwaiter().GetResult();
        }
        return seeded;
    }

    /// <summary>The absolute path of a solution-root-relative path.</summary>
    public string PathOf(string relativePath) => _workspace.PathOf(relativePath.Replace('\\', '/'));

    // Both: the project restore needs the files on disk, the tools read the workspace's file system.
    private void Write(string relativePath, string content)
    {
        var path = PathOf(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        if (!Manager.Files.FileExists(path))
        {
            Manager.Files.WriteAllTextAsync(path, content, null, CancellationToken.None).GetAwaiter().GetResult();
        }
    }

    public void Dispose() => _workspace.Dispose();
}
