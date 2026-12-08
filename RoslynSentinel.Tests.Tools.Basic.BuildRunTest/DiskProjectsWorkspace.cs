using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Tools.Basic.BuildRunTest;

// A FakeWorkspaceManager that only describes projects already on disk (name, csproj path, source documents), for tests whose
// subject is a real `dotnet build` / `dotnet test` child process: the engines read project paths from the workspace and the
// child process reads the files, so no MSBuild load is needed. Projects follow the <solutionDir>/<Name>/<Name>.csproj layout.
// Documents are snapshotted at creation; files written afterwards are seen by dotnet but not by the in-memory solution.
internal static class DiskProjectsWorkspace
{
    public static FakeWorkspaceManager ContosoOrders(string solutionPath) =>
        Create(solutionPath, "ContosoOrders.Core", "ContosoOrders.Tests");

    public static FakeWorkspaceManager Create(string solutionPath, params string[] projectNames)
    {
        var solutionDirectory = Path.GetDirectoryName(solutionPath)!;
        var solution = new AdhocWorkspace().CurrentSolution;
        foreach (var name in projectNames)
        {
            var projectDirectory = Path.Combine(solutionDirectory, name);
            var projectPath = Path.Combine(projectDirectory, name + ".csproj");
            Assert.That(File.Exists(projectPath), Is.True, "expected project file " + projectPath);

            var projectId = ProjectId.CreateNewId(name);
            solution = solution.AddProject(ProjectInfo.Create(projectId, VersionStamp.Create(), name, name, LanguageNames.CSharp, filePath: projectPath));

            foreach (var file in Directory.EnumerateFiles(projectDirectory, "*.cs", SearchOption.AllDirectories))
            {
                var segments = Path.GetRelativePath(projectDirectory, file).Split(Path.DirectorySeparatorChar);
                if (segments.Contains("bin") || segments.Contains("obj"))
                {
                    continue;
                }

                solution = solution.AddDocument(DocumentId.CreateNewId(projectId), Path.GetFileName(file), SourceText.From(File.ReadAllText(file)), filePath: file);
            }
        }

        var manager = FakeWorkspaceManager.ReadWrite();
        manager.SetTestSolution(solution);
        manager.SolutionPath = solutionPath;
        return manager;
    }
}
