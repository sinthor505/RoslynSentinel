using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.WorkspaceManagement;

namespace RoslynSentinel.Tests.Common;

// CompilationWarmupOptions reads process-wide static settings and real environment variables, so this fixture is not
// parallel. Configure with no arguments and the variables cleared restores the built-in defaults; that is the reset
// here, because the settings have no internal reset visible to this assembly.
[TestFixture]
[NonParallelizable]
public class CompilationWarmupOptionsTests
{
    private const string DepthEnv = "ROSLYNSENTINEL_WARMUP_DEPTH";
    private const string OnReloadEnv = "ROSLYNSENTINEL_WARMUP_ON_RELOAD";
    private const string DebounceEnv = "ROSLYNSENTINEL_WARMUP_RELOAD_DEBOUNCE_MS";

    private static readonly string[] EnvNames = [DepthEnv, OnReloadEnv, DebounceEnv];

    private readonly Dictionary<string, string?> _saved = new();

    [SetUp]
    public void SetUp()
    {
        foreach (var name in EnvNames)
        {
            _saved[name] = Environment.GetEnvironmentVariable(name);
        }

        ClearEnv();
        ResetToDefaults();
    }

    [TearDown]
    public void TearDown()
    {
        ClearEnv();
        ResetToDefaults();
        foreach (var name in EnvNames)
        {
            Environment.SetEnvironmentVariable(name, _saved[name]);
        }
    }

    private static void ClearEnv()
    {
        foreach (var name in EnvNames)
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    private static void ResetToDefaults()
    {
        CompilationWarmupOptions.Configure(Array.Empty<string>());
    }

    [Test]
    public void Defaults_AreModelsDepthReloadPassAndTheConstantDebounce()
    {
        CompilationWarmupOptions.Configure(Array.Empty<string>());

        Assert.That(CompilationWarmupOptions.Depth, Is.EqualTo(CompilationWarmupDepth.Models));
        Assert.That(CompilationWarmupOptions.OnReload, Is.True);
        Assert.That(CompilationWarmupOptions.ReloadDebounceMs, Is.EqualTo(CompilationWarmupOptions.DefaultReloadDebounceMs));
    }

    [Test]
    public void FlagArgs_SetDepthOnReloadAndDebounce()
    {
        CompilationWarmupOptions.Configure(new[]
        {
            "--warmup-depth=compilations", "--warmup-on-reload", "--warmup-reload-debounce-ms=1500",
        });

        Assert.That(CompilationWarmupOptions.Depth, Is.EqualTo(CompilationWarmupDepth.Compilations));
        Assert.That(CompilationWarmupOptions.OnReload, Is.True);
        Assert.That(CompilationWarmupOptions.ReloadDebounceMs, Is.EqualTo(1500));
    }

    [Test]
    public void EnvironmentVars_SetDepthOnReloadAndDebounce_WhenNoArgs()
    {
        Environment.SetEnvironmentVariable(DepthEnv, "compilations");
        Environment.SetEnvironmentVariable(OnReloadEnv, "true");
        Environment.SetEnvironmentVariable(DebounceEnv, "1500");

        CompilationWarmupOptions.Configure(Array.Empty<string>());

        Assert.That(CompilationWarmupOptions.Depth, Is.EqualTo(CompilationWarmupDepth.Compilations));
        Assert.That(CompilationWarmupOptions.OnReload, Is.True);
        Assert.That(CompilationWarmupOptions.ReloadDebounceMs, Is.EqualTo(1500));
    }

    [Test]
    public void BogusDepthValue_ReportsOneInvalidValueProblemAndKeepsDefault()
    {
        var problems = StartupSettings.ConfigureGroup(typeof(CompilationWarmupOptions), new[] { "--warmup-depth=bogus" });

        Assert.That(problems, Has.Count.EqualTo(1));
        Assert.That(problems[0].Kind, Is.EqualTo(ConfigurationProblemKind.InvalidValue));
        Assert.That(problems[0].Flag, Is.EqualTo("--warmup-depth"));
        Assert.That(problems[0].RawValue, Is.EqualTo("bogus"));
        Assert.That(CompilationWarmupOptions.Depth, Is.EqualTo(CompilationWarmupDepth.Models));
    }

    [Test]
    public void DebounceBelowMinimum_ReportsOneInvalidValueProblemAndKeepsDefault()
    {
        var problems = StartupSettings.ConfigureGroup(typeof(CompilationWarmupOptions), new[] { "--warmup-reload-debounce-ms=-1" });

        Assert.That(problems, Has.Count.EqualTo(1));
        Assert.That(problems[0].Kind, Is.EqualTo(ConfigurationProblemKind.InvalidValue));
        Assert.That(problems[0].Flag, Is.EqualTo("--warmup-reload-debounce-ms"));
        Assert.That(problems[0].RawValue, Is.EqualTo("-1"));
        Assert.That(CompilationWarmupOptions.ReloadDebounceMs, Is.EqualTo(CompilationWarmupOptions.DefaultReloadDebounceMs));
    }

    [Test]
    public void FlagArgs_WinOverEnvironment()
    {
        Environment.SetEnvironmentVariable(DepthEnv, "off");
        Environment.SetEnvironmentVariable(DebounceEnv, "9000");

        CompilationWarmupOptions.Configure(new[] { "--warmup-depth=compilations", "--warmup-reload-debounce-ms=1500" });

        Assert.That(CompilationWarmupOptions.Depth, Is.EqualTo(CompilationWarmupDepth.Compilations));
        Assert.That(CompilationWarmupOptions.ReloadDebounceMs, Is.EqualTo(1500));
    }
}
