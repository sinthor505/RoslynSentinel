using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.Basic;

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
    public Task<TypeConsumersResult> AnalyzeAsync(string projectName, IReadOnlyCollection<ListAllKind>? kinds, bool includeTests, IReadOnlyCollection<string>? treatAsTestProjects, IProgress<EngineProgress>? progress, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO implement (Step 9)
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
    public static Task<TypeConsumersResult> AnalyzeSolutionAsync(Solution solution, string projectName, IReadOnlyCollection<ListAllKind>? kinds, bool includeTests, IReadOnlyCollection<string>? treatAsTestProjects, IProgress<EngineProgress>? progress, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO implement (Step 9)
    }

    /// <summary>Suggests the placement of the types declared in the named projects.</summary>
    /// <param name="projectNames">The projects whose types are placed.</param>
    /// <param name="cancellationToken">Cancels the suggestion.</param>
    /// <returns>The placement suggestion result.</returns>
    public Task<SuggestTypePlacementResult> SuggestPlacementAsync(IReadOnlyCollection<string> projectNames, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO implement (Step 9)
    }

    /// <summary>Suggests the placement of the types declared in the named projects within a given solution.</summary>
    /// <param name="solution">The solution to analyze.</param>
    /// <param name="projectNames">The projects whose types are placed.</param>
    /// <returns>The placement suggestion result.</returns>
    public static SuggestTypePlacementResult SuggestPlacementForSolution(Solution solution, IReadOnlyCollection<string> projectNames)
    {
        throw new NotImplementedException(); // TODO implement (Step 9)
    }
}
