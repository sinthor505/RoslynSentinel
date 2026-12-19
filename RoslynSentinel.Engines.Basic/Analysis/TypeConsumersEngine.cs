using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using RoslynSentinel.Common;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.TestCategorization;
using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Engines.Analysis;

/// <summary>Finds the consumers of a project's types and suggests where types should be placed.</summary>
public sealed class TypeConsumersEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    /// <summary>The kinds a type-consumers request may name. Single home of the allowed kinds; the tool implementation validates the caller's kinds against it.</summary>
    public static readonly IReadOnlySet<ListAllKind> AllowedKinds = new HashSet<ListAllKind>
    {
        ListAllKind.@class,
        ListAllKind.@interface,
        ListAllKind.@struct,
        ListAllKind.record,
        ListAllKind.@enum,
        ListAllKind.all,
    };

    /// <summary>Creates the engine over a workspace manager.</summary>
    /// <param name="workspaceManager">The workspace manager that supplies the loaded solution.</param>
    public TypeConsumersEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    /// <summary>Analyzes the consumers of the types declared in a project.</summary>
    /// <param name="projectName">The project whose types are analyzed.</param>
    /// <param name="kinds">The type kinds to include, or null for all allowed kinds.</param>
    /// <param name="includeTests">Whether test projects are included as consumers.</param>
    /// <param name="treatAsTestProjects">Project names to treat as test projects, or null.</param>
    /// <param name="progress">Receives progress updates, or null.</param>
    /// <param name="cancellationToken">Cancels the analysis.</param>
    /// <returns>The type consumers result for the project.</returns>
    public async Task<TypeConsumersResult> AnalyzeAsync(string projectName, IReadOnlyCollection<ListAllKind>? kinds, bool includeTests, IReadOnlyCollection<string>? treatAsTestProjects, IProgress<EngineProgress>? progress, CancellationToken cancellationToken)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        return await AnalyzeSolutionAsync(solution, projectName, kinds, includeTests, treatAsTestProjects, progress, cancellationToken);
    }

    /// <summary>Analyzes the consumers of the types declared in a project within a given solution.</summary>
    /// <param name="solution">The solution to analyze.</param>
    /// <param name="projectName">The project whose types are analyzed.</param>
    /// <param name="kinds">The type kinds to include, or null for all allowed kinds.</param>
    /// <param name="includeTests">Whether test projects are included as consumers.</param>
    /// <param name="treatAsTestProjects">Project names to treat as test projects, or null.</param>
    /// <param name="progress">Receives progress updates, or null.</param>
    /// <param name="cancellationToken">Cancels the analysis.</param>
    /// <returns>The type consumers result for the project.</returns>
    public static async Task<TypeConsumersResult> AnalyzeSolutionAsync(Solution solution, string projectName, IReadOnlyCollection<ListAllKind>? kinds, bool includeTests, IReadOnlyCollection<string>? treatAsTestProjects, IProgress<EngineProgress>? progress, CancellationToken cancellationToken)
    {
        var declaring = ProjectLookup.RequireProject(solution, projectName, paramName: "project");

        var namedTestProjects = new HashSet<string>(StringComparer.Ordinal);
        if (treatAsTestProjects is not null)
        {
            foreach (var name in treatAsTestProjects)
            {
                namedTestProjects.Add(ProjectLookup.RequireProject(solution, name, paramName: nameof(treatAsTestProjects)).Name);
            }
        }

        var declaringCompilation = await declaring.GetCompilationAsync(cancellationToken);
        if (declaringCompilation is null)
        {
            throw new PreconditionNotMetException($"Project '{declaring.Name}' has no compilation (it is not a C# project or it failed to load), so its types cannot be analyzed.");
        }

        var declaringAssembly = declaringCompilation.Assembly;
        var declared = CollectDeclaredTypes(declaringAssembly, cancellationToken);

        // A multi-target twin of the declaring project (same name, other id) is skipped: its documents are the declaring
        // project's documents and its compilation has its own assembly symbol, which the walker would not match.
        var scanProjects = solution.Projects
            .Where(p => p.Language == LanguageNames.CSharp && (p.Id == declaring.Id || !string.Equals(p.Name, declaring.Name, StringComparison.Ordinal)))
            .ToList();

        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = Environment.ProcessorCount,
            CancellationToken = cancellationToken,
        };

        // Projects are scanned concurrently; their uses are merged afterwards, serially and in project order.
        var usesByProject = new HashSet<TypeUse>?[scanProjects.Count];
        var scanned = 0;
        var progressGate = new object();
        await Parallel.ForEachAsync(Enumerable.Range(0, scanProjects.Count), parallelOptions, async (index, token) =>
        {
            var project = scanProjects[index];
            var compilation = project.Id == declaring.Id ? declaringCompilation : await project.GetCompilationAsync(token);
            if (compilation is not null)
            {
                usesByProject[index] = await CollectUsesAsync(project, compilation, declaringAssembly, parallelOptions);
            }

            // Counted and reported under one lock so the reported count never goes backwards.
            lock (progressGate)
            {
                scanned++;
                progress?.Report(new EngineProgress(scanned, $"Scanned {project.Name} ({scanned} of {scanProjects.Count})", scanProjects.Count));
            }
        });

        for (var index = 0; index < scanProjects.Count; index++)
        {
            if (usesByProject[index] is not { } uses)
            {
                continue;
            }

            var project = scanProjects[index];
            var isDeclaring = project.Id == declaring.Id;
            var isTest = !isDeclaring && (TestProjectDetector.IsTestProject(project) || namedTestProjects.Contains(project.Name));
            foreach (var use in uses)
            {
                if (!declared.TryGetValue(use.UsedType, out var used))
                {
                    continue;
                }

                if (isDeclaring)
                {
                    if (use.EnclosingType is null)
                    {
                        used.UsedByUnattributedCode = true;
                    }
                    else if (!string.Equals(use.EnclosingType, use.UsedType, StringComparison.Ordinal))
                    {
                        used.UsedByTypes.Add(use.EnclosingType);
                    }
                }
                else if (isTest)
                {
                    used.TestConsumers.Add(project.Name);
                }
                else
                {
                    used.ProductionConsumers.Add(project.Name);
                }
            }
        }

        var usages = declared.Values
            .Select(d => new DeclaredTypeUsage(d.TypeName, d.FilePath, d.Kind, d.ProductionConsumers, d.TestConsumers, d.UsedByTypes, d.UsedByUnattributedCode, d.IsDelegate))
            .ToList();

        // Planning always runs over every declared type (delegates included) so that a kinds filter never removes a pinning user.
        var graph = PlacementGraph.FromSolution(solution);
        var planned = TypePlacementPlanner.Plan(graph, declaring.Name, usages, includeTests);

        var delegateNames = declared.Values.Where(d => d.IsDelegate).Select(d => d.TypeName).ToHashSet(StringComparer.Ordinal);
        var keepAllKinds = kinds is null || kinds.Count == 0 || kinds.Contains(ListAllKind.all);
        var wantedKinds = keepAllKinds ? null : new HashSet<ListAllKind>(kinds!);
        var rows = planned
            .Where(r => !delegateNames.Contains(r.TypeName) && (wantedKinds is null || wantedKinds.Contains(r.Kind)))
            .ToList();

        return new TypeConsumersResult(declaring.Name, includeTests, rows.Count, TypePlacementPlanner.Summarize(rows), rows);
    }

    /// <summary>Suggests the placement of the types declared in the named projects.</summary>
    /// <param name="projectNames">The projects whose types are placed.</param>
    /// <param name="cancellationToken">Cancels the suggestion.</param>
    /// <returns>The placement suggestion result.</returns>
    public async Task<SuggestTypePlacementResult> SuggestPlacementAsync(IReadOnlyCollection<string> projectNames, CancellationToken cancellationToken)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        return SuggestPlacementForSolution(solution, projectNames);
    }

    /// <summary>Suggests the placement of the types declared in the named projects within a given solution.</summary>
    /// <param name="solution">The solution to analyze.</param>
    /// <param name="projectNames">The projects whose types are placed.</param>
    /// <returns>The placement suggestion result.</returns>
    public static SuggestTypePlacementResult SuggestPlacementForSolution(Solution solution, IReadOnlyCollection<string> projectNames)
    {
        // Resolved full names, ordinal-sorted, duplicates collapsed (two spellings of one project count once).
        var resolved = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var name in projectNames)
        {
            resolved.Add(ProjectLookup.RequireProject(solution, name, paramName: "projects").Name);
        }

        var names = resolved.ToList();
        var candidates = PlacementGraph.FromSolution(solution).Narrowest(names, null);
        return new SuggestTypePlacementResult(names, candidates);
    }

    /// <summary>Collects the top-level named types the assembly declares in source, keyed by <see cref="TypeUseWalker.KeyOf"/>; nested types are folded into their container.</summary>
    private static Dictionary<string, DeclaredTypeBuilder> CollectDeclaredTypes(IAssemblySymbol assembly, CancellationToken cancellationToken)
    {
        var declared = new Dictionary<string, DeclaredTypeBuilder>(StringComparer.Ordinal);
        var pending = new Stack<INamespaceSymbol>();
        pending.Push(assembly.GlobalNamespace);
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var ns = pending.Pop();
            foreach (var child in ns.GetNamespaceMembers())
            {
                pending.Push(child);
            }

            foreach (var type in ns.GetTypeMembers())
            {
                if (type.IsImplicitlyDeclared || type.DeclaringSyntaxReferences.IsEmpty)
                {
                    continue;
                }

                var kind = KindOf(type);
                if (kind is null)
                {
                    continue;
                }

                // Lexically first declaration (ordinal) is the row's file; other partial-type files are ignored in v1.
                var filePath = type.DeclaringSyntaxReferences
                    .Select(r => r.SyntaxTree.FilePath)
                    .Where(p => !string.IsNullOrEmpty(p))
                    .OrderBy(p => p, StringComparer.Ordinal)
                    .FirstInOrderOrDefault() ?? string.Empty;
                var key = TypeUseWalker.KeyOf(type);
                declared.TryAdd(key, new DeclaredTypeBuilder(key, filePath, kind.Value, type.TypeKind == TypeKind.Delegate));
            }
        }

        return declared;
    }

    /// <summary>Maps a type symbol to its listing kind; record class and record struct are records, a delegate gets the <see cref="ListAllKind.all"/> placeholder, anything else is not a declared type.</summary>
    private static ListAllKind? KindOf(INamedTypeSymbol type)
    {
        return type.TypeKind switch
        {
            TypeKind.Class => type.IsRecord ? ListAllKind.record : ListAllKind.@class,
            TypeKind.Struct => type.IsRecord ? ListAllKind.record : ListAllKind.@struct,
            TypeKind.Interface => ListAllKind.@interface,
            TypeKind.Enum => ListAllKind.@enum,
            TypeKind.Delegate => ListAllKind.all,
            _ => null,
        };
    }

    /// <summary>Walks every non-generated document of a project in parallel and returns the distinct type uses found.</summary>
    private static async Task<HashSet<TypeUse>> CollectUsesAsync(Project project, Compilation compilation, IAssemblySymbol declaringAssembly, ParallelOptions parallelOptions)
    {
        var uses = new HashSet<TypeUse>();
        var gate = new object();
        await Parallel.ForEachAsync(project.Documents, parallelOptions, async (document, token) =>
        {
            if (document.FilePath is not null && RoslynSentinel.Engines.Core.Support.GeneratedPaths.IsGeneratedPath(document.FilePath))
            {
                return;
            }

            var tree = await document.GetSyntaxTreeAsync(token);
            if (tree is null)
            {
                return;
            }

            var root = await tree.GetRootAsync(token);
            var found = TypeUseWalker.Collect(compilation.GetSemanticModel(tree), root, declaringAssembly, token);
            if (found.Count == 0)
            {
                return;
            }

            lock (gate)
            {
                foreach (var use in found)
                {
                    uses.Add(use);
                }
            }
        });
        return uses;
    }

    /// <summary>Mutable per-type accumulator filled while the project documents are scanned; becomes a <see cref="DeclaredTypeUsage"/> for the planner.</summary>
    private sealed class DeclaredTypeBuilder
    {
        public DeclaredTypeBuilder(string typeName, string filePath, ListAllKind kind, bool isDelegate)
        {
            TypeName = typeName;
            FilePath = filePath;
            Kind = kind;
            IsDelegate = isDelegate;
        }

        public string TypeName
        {
            get;
        }

        public string FilePath
        {
            get;
        }

        public ListAllKind Kind
        {
            get;
        }

        public bool IsDelegate
        {
            get;
        }

        public HashSet<string> ProductionConsumers { get; } = new(StringComparer.Ordinal);

        public HashSet<string> TestConsumers { get; } = new(StringComparer.Ordinal);

        public HashSet<string> UsedByTypes { get; } = new(StringComparer.Ordinal);

        public bool UsedByUnattributedCode
        {
            get; set;
        }
    }
}
