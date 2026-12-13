using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Tests.Harness;

namespace RoslynSentinel.Tests.ModelEval;

/// <summary>
/// Builds one sample's isolated world (a <see cref="ModelEvalMcpEnvironment"/>) with the scenario's staged files. Shared by the
/// live scenario fixture and the model-free tests that need the same world.
/// </summary>
internal static class ScenarioEnvironment
{
    public static Task<ModelEvalMcpEnvironment> CreateAsync(
        ScenarioDefinition scenario,
        string sampleDirectory,
        CancellationToken cancellationToken) =>
        ModelEvalMcpEnvironment.CreateAsync(
            sampleDirectory,
            restorePackages: scenario.RestorePackages,
            beforeLoad: null,
            afterLoad: (fixture, workspaceManager, token) => StageScenarioFilesAsync(scenario, fixture, workspaceManager, token),
            cancellationToken,
            fullToolSchema: scenario.OfferFullToolSchema);

    // The solution reloads once, on the last staged file (no reload when the scenario stages nothing).
    private static async Task StageScenarioFilesAsync(
        ScenarioDefinition scenario,
        RoslynSentinel.Tests.TestSolutionFixture fixture,
        IWorkspaceManager workspaceManager,
        CancellationToken cancellationToken)
    {
        var stagedFiles = scenario.StagedFiles.ToList();
        for (var i = 0; i < stagedFiles.Count; i++)
        {
            var entry = stagedFiles[i];
            await fixture.AddFileToSolution(
                workspaceManager,
                entry.Key.Replace('/', Path.DirectorySeparatorChar),
                entry.Value,
                reloadSolution: i == stagedFiles.Count - 1,
                cancellationToken: cancellationToken);
        }
    }
}
