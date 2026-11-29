using RoslynSentinel.Common;

namespace RoslynSentinel.Tests.Basic;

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

    private static void AssertAllEnabledExcept(SentinelConfiguration config, params string[] disabledNames)
    {
        foreach (var rule in AnalyzerRuleCatalog.All)
        {
            var expected = !disabledNames.Contains(rule.Name);
            Assert.That(config.IsRuleEnabled(rule.Name), Is.EqualTo(expected), $"rule '{rule.Name}' should be enabled={expected}");
        }
    }
}
