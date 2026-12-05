using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Tools.Basic;

/// <summary>
/// In-memory workspace shaped like Samples/ContosoOrders: ContosoOrders.Core, and ContosoOrders.Tests referencing it.
/// It holds only the caller's files, none of the sample's types. The Tests project file is written to a temp
/// directory because TestProjectDetector reads it from disk (Microsoft.NET.Test.Sdk); Dispose deletes that directory.
/// </summary>
internal sealed class ContosoOrdersInMemory : IDisposable
{
    public const string CoreProject = "ContosoOrders.Core";

    public const string TestsProject = "ContosoOrders.Tests";

    private const string TestsCsproj =
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"17.11.1\" />\n  </ItemGroup>\n</Project>\n";

    private readonly InMemoryWorkspace _workspace;

    private ContosoOrdersInMemory(InMemoryWorkspace workspace) => _workspace = workspace;

    public FakeWorkspaceManager Manager => _workspace.Manager;

    /// <summary>File paths are relative to their project folder.</summary>
    public static ContosoOrdersInMemory Create(
        (string RelativePath, string Content)[] coreFiles,
        (string RelativePath, string Content)[] testFiles)
    {
        var workspace = InMemoryWorkspace.CreateTwoProject(CoreProject, coreFiles, TestsProject, testFiles);

        // No .sln is written; the path only gives the tools a solution root for relative paths and fileGlob.
        workspace.Manager.SolutionPath = workspace.PathOf("ContosoOrders.sln");

        var testsCsprojPath = workspace.PathOf(TestsProject + "/" + TestsProject + ".csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(testsCsprojPath)!);
        File.WriteAllText(testsCsprojPath, TestsCsproj);

        return new ContosoOrdersInMemory(workspace);
    }

    /// <summary>The absolute path of "ProjectName/relative/file.cs".</summary>
    public string PathOf(string relativePath) => _workspace.PathOf(relativePath);

    public string ReadText(string relativePath) => _workspace.ReadText(relativePath);

    public void Dispose()
    {
        var root = Path.GetDirectoryName(_workspace.PathOf("ContosoOrders.sln"))!;
        _workspace.Dispose();
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
