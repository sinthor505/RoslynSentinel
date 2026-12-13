using RoslynSentinel.Common.Configuration;

namespace RoslynSentinel.Tests.Engines.Basic;

// TestRunRetentionOptions reads process-wide static settings and real environment variables, so this fixture is not
// parallel. Configure with no arguments and the variables cleared restores the built-in defaults.
[TestFixture]
[NonParallelizable]
public class TestRunRetentionOptionsTests
{
    private const string DaysEnv = "ROSLYNSENTINEL_TESTRUN_RETENTION_DAYS";
    private const string MaxMbEnv = "ROSLYNSENTINEL_TESTRUN_MAX_MB";

    private static readonly string[] EnvNames = [DaysEnv, MaxMbEnv];

    private readonly Dictionary<string, string?> _saved = new();

    [SetUp]
    public void SetUp()
    {
        foreach (var name in EnvNames)
        {
            _saved[name] = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, null);
        }

        TestRunRetentionOptions.Configure(Array.Empty<string>());
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var name in EnvNames)
        {
            Environment.SetEnvironmentVariable(name, null);
        }

        TestRunRetentionOptions.Configure(Array.Empty<string>());
        foreach (var name in EnvNames)
        {
            Environment.SetEnvironmentVariable(name, _saved[name]);
        }
    }

    [Test]
    public void InvalidValueKeepsDefault()
    {
        var problems = StartupSettings.ConfigureGroup(typeof(TestRunRetentionOptions), new[] { "--testrun-retention-days=0", "--testrun-max-mb=lots" });

        Assert.That(problems.Select(p => p.Kind), Is.EqualTo(new[] { ConfigurationProblemKind.InvalidValue, ConfigurationProblemKind.InvalidValue }));
        Assert.That(problems.Select(p => p.Flag), Is.EquivalentTo(new[] { "--testrun-retention-days", "--testrun-max-mb" }));
        Assert.That(TestRunRetentionOptions.RetentionDays, Is.EqualTo(TestRunRetentionOptions.DefaultRetentionDays));
        Assert.That(TestRunRetentionOptions.MaxTotalMb, Is.EqualTo(TestRunRetentionOptions.DefaultMaxTotalMb));
    }
}
