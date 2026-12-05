using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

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

    /// <summary>File paths are relative to their project folder. nullable enables the nullable context in both projects, as the sample does.</summary>
    public static ContosoOrdersInMemory Create(
        (string RelativePath, string Content)[] coreFiles,
        (string RelativePath, string Content)[] testFiles,
        bool nullable = false)
    {
        var workspace = InMemoryWorkspace.CreateTwoProject(CoreProject, coreFiles, TestsProject, testFiles);

        // No .sln is written; the path only gives the tools a solution root for relative paths and fileGlob.
        var solutionPath = workspace.PathOf("ContosoOrders.sln");
        workspace.Manager.SolutionPath = solutionPath;
        workspace.Manager.SetTestSolution(WithSolutionFilePath(workspace.Manager.CurrentSolution!, solutionPath, nullable));

        var testsCsprojPath = workspace.PathOf(TestsProject + "/" + TestsProject + ".csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(testsCsprojPath)!);
        File.WriteAllText(testsCsprojPath, TestsCsproj);

        return new ContosoOrdersInMemory(workspace);
    }

    /// <summary>Like Create, for paths of the form "ProjectName/relative/file.cs".</summary>
    public static ContosoOrdersInMemory CreateFromSolutionPaths(bool nullable, params (string Path, string Content)[] files)
    {
        (string RelativePath, string Content)[] InProject(string project) => files
            .Where(f => f.Path.StartsWith(project + "/", StringComparison.Ordinal))
            .Select(f => (f.Path.Substring(project.Length + 1), f.Content))
            .ToArray();

        var coreFiles = InProject(CoreProject);
        var testFiles = InProject(TestsProject);
        if (coreFiles.Length + testFiles.Length != files.Length)
        {
            throw new ArgumentException($"Every path must start with '{CoreProject}/' or '{TestsProject}/'.", nameof(files));
        }

        return Create(coreFiles, testFiles, nullable);
    }

    // Solution.FilePath can only be set through SolutionInfo, so the projects are re-added to a solution that has one.
    // Engines that match solution-relative globs read Solution.FilePath, not the manager's SolutionPath.
    private static Solution WithSolutionFilePath(Solution source, string solutionPath, bool nullable)
    {
        var projects = source.Projects.Select(project =>
        {
            var options = (CSharpCompilationOptions)project.CompilationOptions!;
            if (nullable)
            {
                options = options.WithNullableContextOptions(NullableContextOptions.Enable);
            }

            var documents = project.Documents.Select(document => DocumentInfo.Create(
                document.Id,
                document.Name,
                loader: TextLoader.From(TextAndVersion.Create(document.GetTextAsync().GetAwaiter().GetResult(), VersionStamp.Default)),
                filePath: document.FilePath));

            return ProjectInfo.Create(
                    project.Id,
                    VersionStamp.Default,
                    project.Name,
                    project.AssemblyName,
                    project.Language,
                    filePath: project.FilePath,
                    compilationOptions: options,
                    parseOptions: project.ParseOptions,
                    documents: documents,
                    projectReferences: project.ProjectReferences,
                    metadataReferences: project.MetadataReferences)
                .WithDefaultNamespace(project.DefaultNamespace);
        }).ToList();

        return new AdhocWorkspace().AddSolution(SolutionInfo.Create(SolutionId.CreateNewId(), VersionStamp.Default, solutionPath, projects));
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
