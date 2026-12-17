using RoslynSentinel.Common;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>
/// Backs TypePlacementTools: validates the tool arguments, runs <see cref="TypeConsumersEngine"/>
/// and shapes its result for the caller.
/// </summary>
public class TypePlacementService
{
    private readonly TypeConsumersEngine _engine;

    public TypePlacementService(TypeConsumersEngine engine)
    {
        _engine = engine;
    }

    public async Task<TypeConsumersResult> TypeConsumersAsync(
        string project,
        IReadOnlyList<ListAllKind>? kinds,
        bool includeTests,
        IReadOnlyList<string>? treatAsTestProjects,
        IProgress<EngineProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (kinds is not null)
        {
            var offending = kinds.Where(kind => !TypeConsumersEngine.AllowedKinds.Contains(kind)).Select(kind => kind.ToString()).ToList();
            if (offending.Count > 0)
            {
                throw new InvalidArgumentException(
                    $"kinds contains {string.Join(", ", offending)}, which is not allowed. Allowed kinds: {string.Join(", ", TypeConsumersEngine.AllowedKinds.Select(kind => kind.ToString()))}.");
            }
        }

        return await _engine.AnalyzeAsync(project, kinds, includeTests, treatAsTestProjects, progress, cancellationToken);
    }

    public async Task<SuggestTypePlacementResult> SuggestTypePlacementAsync(
        IReadOnlyList<string> projects,
        CancellationToken cancellationToken)
    {
        if (projects is null || projects.Count == 0)
        {
            throw new InvalidArgumentException(
                "projects was empty; expected one or more full project names that share a type.");
        }

        return await _engine.SuggestPlacementAsync(projects, cancellationToken);
    }
}
