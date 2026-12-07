using System.Text;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ErrorPolicy;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Server.Advanced;

namespace RoslynSentinel.Tests.Server;

// Pins complete tool responses through the real filters and marshaller (Q5, Q6, Q12). Goldens are rewritten only by the
// update switch; a changed golden is reviewed in the step that lists it.
[TestFixture]
[NonParallelizable]
// writes Environment.SetEnvironmentVariable (ROSLYNSENTINEL_RESULT_MARSHALLER), Program.isFreshStartup and StartupSettings.LastReport (ConfigureAll)
public sealed class WireGoldenTests
{
    private const string UpdateEnvVar = "ROSLYNSENTINEL_UPDATE_WIRE_GOLDENS";

    private const string CalculatorSource =
        "namespace Contoso.Core;\n\npublic class Calculator\n{\n    public int Add(int a, int b)\n    {\n        return a + b;\n    }\n\n    public int Multiply(int a, int b)\n    {\n        return a * b;\n    }\n\n    public string Describe() => \"Calculator\";\n}\n";

    private const string GreeterSource =
        "namespace Contoso.Core;\n\npublic class Greeter\n{\n    public string Greet(string name) => \"Hello \" + name;\n}\n";

    private const string NotesSource =
        "namespace Contoso.Core;\n\npublic class Notes\n{\n    public int Count = 1;\n}\n";

    private static readonly (string FileName, string Content)[] SmallFiles =
    [
        ("Calculator.cs", CalculatorSource),
        ("Greeter.cs", GreeterSource),
        ("Notes.cs", NotesSource),
    ];

    /// <summary>Every golden the rigs produce, as file stems. EveryGoldenFile_HasACase compares the folder with this list.</summary>
    private static readonly string[] GoldenNames =
    [
        "Stale.ReadFile",
        "Stale.SearchHit",
        "Stale.GetMethodSourceMiss",
    ];

    private string? savedMarshaller;
    private bool savedFreshStartup;

    [SetUp]
    public void SetUp()
    {
        savedMarshaller = Environment.GetEnvironmentVariable(ResultMarshallerOptions.EnvVarName);
        savedFreshStartup = Program.isFreshStartup;
        Environment.SetEnvironmentVariable(ResultMarshallerOptions.EnvVarName, "on");
        Program.isFreshStartup = false;
        StartupSettings.ConfigureAll([], Array.Empty<StartupSetting>(), SettingScope.Server | SettingScope.ServerStdio, true);
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(ResultMarshallerOptions.EnvVarName, savedMarshaller);
        Program.isFreshStartup = savedFreshStartup;
        StartupSettings.ConfigureAll([], Array.Empty<StartupSetting>(), SettingScope.Server | SettingScope.ServerStdio, true);
    }

    [Test]
    public async Task Responses_MatchTheGoldens()
    {
        Assert.That(ErrorPolicyOptions.Mode, Is.EqualTo(ErrorPolicyMode.Off));
        Assert.That(WirePathOptions.Enabled, Is.True);
        Assert.That(NearMissRecorder.IsActive, Is.False);

        var goldens = await RunRigsAsync();
        Assert.That(goldens.Select(g => g.Name), Is.EqualTo(GoldenNames));

        string folder = GoldenFolder();
        bool update = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(UpdateEnvVar));
        var mismatched = new List<string>();
        foreach (var (name, text) in goldens)
        {
            string path = Path.Combine(folder, name + ".txt");
            if (update)
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(path, text, new UTF8Encoding(false));
                continue;
            }

            if (!File.Exists(path) || File.ReadAllText(path).Replace("\r\n", "\n") != text)
            {
                mismatched.Add(name);
            }
        }

        if (update)
        {
            Assert.Fail("goldens rewritten: " + string.Join(", ", goldens.Select(g => g.Name)));
        }

        Assert.That(mismatched, Is.Empty, "golden mismatch; regenerate with " + UpdateEnvVar + "=1");
    }

    [Test]
    public void EveryGoldenFile_HasACase()
    {
        string folder = GoldenFolder();
        IEnumerable<string> files = Directory.Exists(folder)
            ? Directory.GetFiles(folder, "*.txt").Select(Path.GetFileNameWithoutExtension).Where(f => f is not null).Cast<string>()
            : Enumerable.Empty<string>();

        Assert.That(files, Is.EquivalentTo(GoldenNames));
    }

    private static string GoldenFolder() =>
        Path.Combine(RepoRootLocator.Find(AppContext.BaseDirectory), "RoslynSentinel.Tests.Server", "Resources", "Golden", "wire");

    private static async Task<List<(string Name, string Text)>> RunRigsAsync()
    {
        var goldens = new List<(string Name, string Text)>();

        await using (var stale = await WireGoldenRig.StartAsync(
                         "Stale",
                         SmallFiles,
                         fake => fake.ReloadFailure = new WorkspaceReloadFailure(
                             WorkspaceReloadTriggerKind.SolutionFileChange,
                             "Golden.sln",
                             new DateTime(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc),
                             1,
                             true,
                             "probe cause")))
        {
            await stale.CallAsync("ReadFile", "ReadFile", new() { ["filePath"] = stale.DocumentPath("Calculator.cs"), ["startLine"] = 1, ["endLine"] = 3 });
            await stale.CallAsync("SearchHit", "Search", new() { ["mode"] = "text", ["query"] = "Multiply" });
            await stale.CallAsync("GetMethodSourceMiss", "GetMethodSource", new() { ["filePath"] = stale.DocumentPath("Calculator.cs"), ["methodName"] = "Nope" });
            goldens.AddRange(stale.Captures.Select(c => (c.GoldenName, WireGoldenRig.Render(c, stale.SolutionDir))));
        }

        return goldens;
    }
}
