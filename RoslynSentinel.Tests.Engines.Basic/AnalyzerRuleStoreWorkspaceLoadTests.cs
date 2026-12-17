using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.AnalyzerRules;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests.Engines.Basic;

// PersistentWorkspaceManager.LoadSolutionAsync attaches the analyzer-rule store for the solution root after a successful
// load (AttachAnalyzerRuleStore). This row uses the real TestSolutionFixture load path, like EdgeGateLeaseTests does.
[TestFixture]
public class AnalyzerRuleStoreWorkspaceLoadTests
{
    [Test]
    [CancelAfter(120000)]
    public async Task LoadSolution_AttachesPersistedRuleStore_DisablesListedRuleAsync()
    {
        using var fixture = new TestSolutionFixture();
        var store = new AnalyzerRuleStore(fixture.SolutionDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, "[\"LargeTypes\"]");

        var config = new SentinelConfiguration();
        using var manager = new PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance, analyzerRuleConfig: config);
        manager.DefaultLoadTimeout = TestSolutionFixture.LoadTimeout;
        Assert.That(config.IsRuleEnabled("LargeTypes"), Is.True, "LargeTypes should be enabled before any solution load attaches the store");

        await manager.LoadSolutionAsync(fixture.SolutionPath, null, TestSolutionFixture.LoadTimeout);

        Assert.That(config.IsRuleEnabled("LargeTypes"), Is.False, "LargeTypes should be disabled from the persisted store after the load");
        Assert.That(config.IsRuleEnabled("LargeMethods"), Is.True, "LargeMethods is not listed in the store and should stay enabled");
    }
}
