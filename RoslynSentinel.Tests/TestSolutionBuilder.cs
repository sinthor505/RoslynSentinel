using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.CodeAnalysis.CSharp;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace RoslynSentinel.Tests;

public static class TestSolutionBuilder
{
    // One shared set of framework references for every solution this class builds. MetadataReference
    // instances are immutable and thread-safe, and Roslyn caches the parsed metadata per instance, so
    // reusing them makes a first compilation ~7x cheaper than CreateFromFile per call (probe:
    // RoslynSentinel.Tests/Probes/TestSetupTimingProbe.cs, C1 vs C2).
    private static readonly IReadOnlyList<MetadataReference> FrameworkReferences = BuildFrameworkReferences();

    private static IReadOnlyList<MetadataReference> BuildFrameworkReferences()
    {
        var references = new List<MetadataReference>();

        // Use a more robust way to get all required base assemblies for .NET 10 tests
        var coreDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;

        string[] candidateNames = {
            "System.Runtime.dll",
            "mscorlib.dll",
            "System.Collections.dll",
            "System.Linq.dll",
            "System.Console.dll",
            "System.Private.CoreLib.dll",
            "netstandard.dll",
            // Required for semantic model type resolution in accuracy tests
            "System.Threading.dll",
            "System.Threading.Tasks.dll",
            "System.Net.Http.dll",
            "System.Collections.Concurrent.dll",
            "System.Text.RegularExpressions.dll",
        };

        foreach (var name in candidateNames)
        {
            var path = Path.Combine(coreDir, name);
            if (File.Exists(path))
            {
                references.Add(MetadataReference.CreateFromFile(path));
            }
        }

        // Force-add the assembly containing System.Object if it was missed
        var objectAssembly = typeof(object).Assembly.Location;
        if (!references.Any(r => r.Display != null && r.Display.Equals(objectAssembly, StringComparison.OrdinalIgnoreCase)))
        {
            references.Add(MetadataReference.CreateFromFile(objectAssembly));
        }

        return references.AsReadOnly();
    }

    public static Solution CreateSolutionWithProject(string projectName, (string name, string content)[] documents)
    {
        var workspace = new AdhocWorkspace();
        var projectId = ProjectId.CreateNewId();
        var references = FrameworkReferences;

        // Create a mock project FilePathWrapper for test purposes
        var projectPath = Path.Combine(Path.GetTempPath(), "TestProj", $"{projectName}.csproj");

        var projectInfo = ProjectInfo.Create(projectId, VersionStamp.Default, projectName, projectName, LanguageNames.CSharp)
            .WithMetadataReferences(references)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .WithFilePath(projectPath)
            .WithDefaultNamespace(projectName);

        var solution = workspace.CurrentSolution.AddProject(projectInfo);

        foreach (var doc in documents)
        {
            var documentId = DocumentId.CreateNewId(projectId, doc.name);
            solution = solution.AddDocument(documentId, doc.name, SourceText.From(doc.content), filePath: doc.name);
        }

        return solution;
    }

    // Overload for tests that need real on-disk file paths.
    // projectCsprojPath sets the project's FilePathWrapper (controls FindContainingProject lookups).
    // Each document's filePath must be the absolute path that will be written to disk.
    public static Solution CreateSolutionWithProject(
        string projectName,
        string projectCsprojPath,
        (string name, string content, string filePath)[] documents)
    {
        var workspace = new AdhocWorkspace();
        var projectId = ProjectId.CreateNewId();
        var references = FrameworkReferences;

        var projectInfo = ProjectInfo.Create(projectId, VersionStamp.Default, projectName, projectName, LanguageNames.CSharp)
            .WithMetadataReferences(references)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .WithFilePath(projectCsprojPath)
            .WithDefaultNamespace(projectName);

        var solution = workspace.CurrentSolution.AddProject(projectInfo);

        foreach (var doc in documents)
        {
            var documentId = DocumentId.CreateNewId(projectId, doc.name);
            solution = solution.AddDocument(documentId, doc.name, SourceText.From(doc.content), filePath: doc.filePath);
        }

        return solution;
    }
    public static Solution CreateEmptySolution()
    {
        return new AdhocWorkspace().CurrentSolution;
    }

    // Builds two distinct AdhocWorkspace projects, each with its own Compilation, where
    // upstreamProjectName is referenced by downstreamProjectName via a real ProjectReference.
    // This is the minimum fixture that can reproduce a cross-compilation ITypeSymbol identity
    // bug: a type declared in the upstream project and a field of that type declared in the
    // downstream project are resolved through two different SemanticModel/Compilation object
    // graphs, so SymbolEqualityComparer.Default never sees them as "the same" type unless the
    // consuming code re-resolves across compilations (see
    // docs/current/blockers/closed/blocking_error_movemember_candidate_lookup_misses_sibling_field.md).
    public static Solution CreateTwoProjectSolution(
        string upstreamProjectName,
        (string name, string content)[] upstreamDocuments,
        string downstreamProjectName,
        (string name, string content)[] downstreamDocuments)
    {
        var workspace = new AdhocWorkspace();
        var upstreamProjectId = ProjectId.CreateNewId();
        var downstreamProjectId = ProjectId.CreateNewId();
        var references = FrameworkReferences;

        var upstreamProjectPath = Path.Combine(Path.GetTempPath(), "TestProj", $"{upstreamProjectName}.csproj");
        var upstreamProjectInfo = ProjectInfo.Create(upstreamProjectId, VersionStamp.Default, upstreamProjectName, upstreamProjectName, LanguageNames.CSharp)
            .WithMetadataReferences(references)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .WithFilePath(upstreamProjectPath)
            .WithDefaultNamespace(upstreamProjectName);

        var downstreamProjectPath = Path.Combine(Path.GetTempPath(), "TestProj", $"{downstreamProjectName}.csproj");
        var downstreamProjectInfo = ProjectInfo.Create(downstreamProjectId, VersionStamp.Default, downstreamProjectName, downstreamProjectName, LanguageNames.CSharp)
            .WithMetadataReferences(references)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .WithFilePath(downstreamProjectPath)
            .WithDefaultNamespace(downstreamProjectName)
            .WithProjectReferences([new ProjectReference(upstreamProjectId)]);

        var solution = workspace.CurrentSolution
            .AddProject(upstreamProjectInfo)
            .AddProject(downstreamProjectInfo);

        foreach (var doc in upstreamDocuments)
        {
            var documentId = DocumentId.CreateNewId(upstreamProjectId, doc.name);
            solution = solution.AddDocument(documentId, doc.name, SourceText.From(doc.content), filePath: doc.name);
        }

        foreach (var doc in downstreamDocuments)
        {
            var documentId = DocumentId.CreateNewId(downstreamProjectId, doc.name);
            solution = solution.AddDocument(documentId, doc.name, SourceText.From(doc.content), filePath: doc.name);
        }

        return solution;
    }

    // Path-taking overload: csproj paths and document file paths are supplied by the caller so tests can address
    // files under per-project folders (see InMemoryWorkspace.CreateTwoProject).
    public static Solution CreateTwoProjectSolution(
        string upstreamProjectName,
        string upstreamCsprojPath,
        (string name, string content, string filePath)[] upstreamDocuments,
        string downstreamProjectName,
        string downstreamCsprojPath,
        (string name, string content, string filePath)[] downstreamDocuments)
    {
        var workspace = new AdhocWorkspace();
        var upstreamProjectId = ProjectId.CreateNewId();
        var downstreamProjectId = ProjectId.CreateNewId();
        var references = FrameworkReferences;

        var upstreamProjectInfo = ProjectInfo.Create(upstreamProjectId, VersionStamp.Default, upstreamProjectName, upstreamProjectName, LanguageNames.CSharp)
            .WithMetadataReferences(references)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .WithFilePath(upstreamCsprojPath)
            .WithDefaultNamespace(upstreamProjectName);

        var downstreamProjectInfo = ProjectInfo.Create(downstreamProjectId, VersionStamp.Default, downstreamProjectName, downstreamProjectName, LanguageNames.CSharp)
            .WithMetadataReferences(references)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .WithFilePath(downstreamCsprojPath)
            .WithDefaultNamespace(downstreamProjectName)
            .WithProjectReferences([new ProjectReference(upstreamProjectId)]);

        var solution = workspace.CurrentSolution
            .AddProject(upstreamProjectInfo)
            .AddProject(downstreamProjectInfo);

        foreach (var doc in upstreamDocuments)
        {
            var documentId = DocumentId.CreateNewId(upstreamProjectId, doc.name);
            solution = solution.AddDocument(documentId, doc.name, SourceText.From(doc.content), filePath: doc.filePath);
        }

        foreach (var doc in downstreamDocuments)
        {
            var documentId = DocumentId.CreateNewId(downstreamProjectId, doc.name);
            solution = solution.AddDocument(documentId, doc.name, SourceText.From(doc.content), filePath: doc.filePath);
        }

        return solution;
    }

    // Shared multi-project builder for the type-consumers tests (plan_type_consumers_tool Step 3a); the older private copies were intentionally not migrated.
    public static Solution CreateSolution(string root, params TestProjectSpec[] projects)
    {
        var solution = new AdhocWorkspace().CurrentSolution;
        var ids = new Dictionary<string, ProjectId>(StringComparer.Ordinal);
        foreach (var project in projects)
        {
            var id = ProjectId.CreateNewId();
            ids[project.Name] = id;
            var info = ProjectInfo.Create(id, VersionStamp.Default, project.Name, project.AssemblyName ?? project.Name, LanguageNames.CSharp)
                .WithMetadataReferences(FrameworkReferences)
                .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
                .WithFilePath(Path.Combine(root, project.Name, project.Name + ".csproj"));
            solution = solution.AddProject(info);
        }

        foreach (var project in projects)
        {
            var id = ids[project.Name];
            solution = solution.AddProjectReferences(id, project.References.Select(r => new ProjectReference(ids[r])));
            foreach (var file in project.Files)
            {
                solution = solution.AddDocument(
                    DocumentId.CreateNewId(id, file.Name),
                    file.Name,
                    SourceText.From(file.Content),
                    filePath: file.PathOverride ?? Path.Combine(root, project.Name, file.Name));
            }
        }

        return solution;
    }
}
// PathOverride: absolute document path used instead of root/project/Name, so one file can be linked into two projects.
public sealed record TestSourceFile(string Name, string Content, string? PathOverride = null);
public sealed record TestProjectSpec(string Name, IReadOnlyList<string> References, IReadOnlyList<TestSourceFile> Files, string? AssemblyName = null);
