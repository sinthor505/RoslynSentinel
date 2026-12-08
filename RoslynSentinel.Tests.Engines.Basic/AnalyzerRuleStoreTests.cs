using RoslynSentinel.Common.AnalyzerRules;
using RoslynSentinel.Common.Configuration;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
public class AnalyzerRuleStoreTests
{
    private string _tempRoot = null!;

    [SetUp]
    public void SetUp()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(_tempRoot);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Test]
    public void RoundTrip_DisabledRulePersistsToSecondConfiguration()
    {
        var first = new SentinelConfiguration();
        first.AttachStore(new AnalyzerRuleStore(_tempRoot));
        first.SetRuleStatus("LargeTypes", false);

        var second = new SentinelConfiguration();
        second.AttachStore(new AnalyzerRuleStore(_tempRoot));

        Assert.That(second.IsRuleEnabled("LargeTypes"), Is.False, "LargeTypes should stay disabled after reattach");
        AssertAllEnabledExcept(second, "LargeTypes");
    }

    [Test]
    public void BatchUpdate_PersistsBothDisabledRules()
    {
        var names = AnalyzerRuleCatalog.All.Take(2).Select(rule => rule.Name).ToList();

        var first = new SentinelConfiguration();
        first.AttachStore(new AnalyzerRuleStore(_tempRoot));
        first.BatchUpdateRuleStatus(names.Select(name => new KeyValuePair<string, bool>(name, false)).ToList());

        var second = new SentinelConfiguration();
        second.AttachStore(new AnalyzerRuleStore(_tempRoot));

        Assert.That(second.IsRuleEnabled(names[0]), Is.False, $"{names[0]} should be disabled after batch update and reattach");
        Assert.That(second.IsRuleEnabled(names[1]), Is.False, $"{names[1]} should be disabled after batch update and reattach");
        AssertAllEnabledExcept(second, names.ToArray());
    }

    [Test]
    public void ReEnable_WritesEmptyListAndSecondConfigurationSeesEnabled()
    {
        var first = new SentinelConfiguration();
        first.AttachStore(new AnalyzerRuleStore(_tempRoot));
        first.SetRuleStatus("LargeTypes", false);
        first.SetRuleStatus("LargeTypes", true);

        var store = new AnalyzerRuleStore(_tempRoot);
        var disabled = store.LoadDisabled();
        Assert.That(disabled, Is.Not.Null, "store file should exist after a save");
        Assert.That(disabled!, Is.Empty, "file should contain no disabled names after re-enabling");

        var second = new SentinelConfiguration();
        second.AttachStore(new AnalyzerRuleStore(_tempRoot));
        Assert.That(second.IsRuleEnabled("LargeTypes"), Is.True, "LargeTypes should be enabled after reattach");
    }

    [Test]
    public void UnknownNameInFile_IsIgnored()
    {
        var store = new AnalyzerRuleStore(_tempRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, "[\"LargeTypes\",\"NoSuchRule\"]");

        var config = new SentinelConfiguration();
        Assert.DoesNotThrow(() => config.AttachStore(new AnalyzerRuleStore(_tempRoot)), "attach should not throw on an unknown name in the file");

        Assert.That(config.IsRuleEnabled("LargeTypes"), Is.False, "LargeTypes should be disabled from the file");
        AssertAllEnabledExcept(config, "LargeTypes");
    }

    [Test]
    public void MissingFile_AllRulesOn()
    {
        var config = new SentinelConfiguration();
        config.AttachStore(new AnalyzerRuleStore(_tempRoot));

        AssertAllEnabledExcept(config);
    }

    [Test]
    public void CorruptFile_AllRulesOn()
    {
        var store = new AnalyzerRuleStore(_tempRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, "not json");

        var config = new SentinelConfiguration();
        Assert.DoesNotThrow(() => config.AttachStore(new AnalyzerRuleStore(_tempRoot)), "attach should not throw on a corrupt file");

        AssertAllEnabledExcept(config);
    }

    [Test]
    public void NoStoreAttached_WritesNothing()
    {
        var config = new SentinelConfiguration();
        config.SetRuleStatus("LargeTypes", false);

        Assert.That(Directory.Exists(Path.Combine(_tempRoot, ".roslynsentinel")), Is.False, "no .roslynsentinel folder should be created without an attached store");
    }

    [Test]
    public void SwitchingStores_ResetsPreviousStoresDisabledRules()
    {
        var rootB = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(rootB);
        try
        {
            var config = new SentinelConfiguration();
            config.AttachStore(new AnalyzerRuleStore(_tempRoot));
            config.SetRuleStatus("LargeTypes", false);
            Assert.That(config.IsRuleEnabled("LargeTypes"), Is.False, "LargeTypes should be disabled before switching");

            config.AttachStore(new AnalyzerRuleStore(rootB));

            AssertAllEnabledExcept(config);
            var persisted = new AnalyzerRuleStore(_tempRoot).LoadDisabled();
            Assert.That(persisted, Is.Not.Null, "the first store's file should still exist");
            Assert.That(persisted!, Does.Contain("LargeTypes"), "the first store should still list LargeTypes as disabled");
        }
        finally
        {
            if (Directory.Exists(rootB))
            {
                Directory.Delete(rootB, recursive: true);
            }
        }
    }

    [Test]
    public void SwitchingToMissingStore_ReEnablesAllRules()
    {
        var first = new SentinelConfiguration();
        first.AttachStore(new AnalyzerRuleStore(_tempRoot));
        first.SetRuleStatus("LargeTypes", false);

        var config = new SentinelConfiguration();
        config.AttachStore(new AnalyzerRuleStore(_tempRoot));
        Assert.That(config.IsRuleEnabled("LargeTypes"), Is.False, "LargeTypes should be disabled after attaching the persisted store");

        var emptyRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(emptyRoot);
        try
        {
            config.AttachStore(new AnalyzerRuleStore(emptyRoot));

            AssertAllEnabledExcept(config);
        }
        finally
        {
            Directory.Delete(emptyRoot, recursive: true);
        }
    }

    private static void AssertAllEnabledExcept(SentinelConfiguration config, params string[] disabledNames)
    {
        foreach (var rule in AnalyzerRuleCatalog.All)
        {
            var expected = !disabledNames.Contains(rule.Name);
            Assert.That(config.IsRuleEnabled(rule.Name), Is.EqualTo(expected), $"rule '{rule.Name}' should be enabled={expected}");
        }
    }
}
