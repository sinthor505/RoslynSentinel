using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Tools.Basic;

/// <summary>
/// ContosoOrdersInMemory plus a temp-directory copy of every seeded file, for tests whose tool reads the disk (MoveFile's
/// planner, non-project files) but which refuse, dry-run or only read: the manager is a FakeWorkspaceManager, so nothing
/// the tool applies ever reaches those disk copies. Assert writes through the manager (committed text, WorkspaceVersion).
/// </summary>
internal sealed class SeededContosoOrders : IDisposable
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
        seeded.WriteDiskOnly(ContosoOrdersInMemory.CoreProject + "/" + ContosoOrdersInMemory.CoreProject + ".csproj", CoreCsproj);
        foreach (var (path, content) in files)
        {
            seeded.WriteDiskOnly(path, content);
        }

        return seeded;
    }

    /// <summary>The absolute path of a solution-root-relative path.</summary>
    public string PathOf(string relativePath) => _workspace.PathOf(relativePath.Replace('\\', '/'));

    public void WriteDiskOnly(string relativePath, string content)
    {
        var path = PathOf(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    public void Dispose() => _workspace.Dispose();
}
