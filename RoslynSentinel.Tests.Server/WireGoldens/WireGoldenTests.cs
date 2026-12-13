using System.Text;
using System.Text.RegularExpressions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ErrorPolicy;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Snippets;
using RoslynSentinel.Common.WorkspaceManagement;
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
        "A.ReadFile.whole",
        "A.ReadFile.range",
        "A.ReadFile.miss",
        "A.GetFileOutline",
        "A.GetMethodSource.hit",
        "A.GetMethodSource.miss",
        "A.Search.text.hit",
        "A.Search.text.zero",
        "A.Search.symbol.hit",
        "A.Search.symbol.miss",
        "A.LocateSymbol.hit",
        "A.LocateSymbol.miss",
        "A.ListAll",
        "A.SuggestTypePlacement",
        "A.ReplaceSnippet.success",
        "A.ReplaceSnippet.notFound",
        "A.ReplaceSnippet.ledgerBlocked",
        "A.ArgValidation.missingFilePath",
        "A.ArgValidation.missingMode",
        "A.Thrown.GoldenThrow",
        "A.Thrown.RenderFactProbe",
        "A.GoldenHint",
        "Halt.ReadFileAllowed",
        "Halt.SearchRefused",
        "Halt.ReplaceSnippetRefused",
        "Orient.zeroSearch1",
        "Orient.zeroSearch2",
        "Orient.zeroSearch3",
        "Orient.refusedSearch",
        "Orient.refusedGetMethodSource",
        "Orient.allowedListAll",
        "Config.SearchRefused",
        "Big.Paged.GetFileOutline",
        "Big.Offloaded.SearchTextPublic",
        "Big.Offloaded.ListAll",
        "Big.Capped.SearchMethodKind",
        "Big.Paged.GetLargeResult.page2",
        "Echo.ReadFile.range",
        "Echo.Thrown.GoldenThrow",
        "Echo.Halt.SearchRefused",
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
            goldens.AddRange(CollectGoldens(stale));
        }

        // Real tools on a small solution, then the ledger gate, argument validation and the thrown and hint tools.
        await using (var a = await WireGoldenRig.StartAsync("A", SmallFiles))
        {
            string calc = a.DocumentPath("Calculator.cs");
            await a.CallAsync("ReadFile.whole", "ReadFile", new() { ["filePath"] = calc });
            await a.CallAsync("ReadFile.range", "ReadFile", new() { ["filePath"] = calc, ["startLine"] = 5, ["endLine"] = 8 });
            await a.CallAsync("ReadFile.miss", "ReadFile", new() { ["filePath"] = a.DocumentPath("NoSuch.cs") });
            await a.CallAsync("GetFileOutline", "GetFileOutline", new() { ["filePath"] = calc });
            await a.CallAsync("GetMethodSource.hit", "GetMethodSource", new() { ["filePath"] = calc, ["methodName"] = "Add" });
            await a.CallAsync("GetMethodSource.miss", "GetMethodSource", new() { ["filePath"] = calc, ["methodName"] = "Subtract" });
            await a.CallAsync("Search.text.hit", "Search", new() { ["mode"] = "text", ["query"] = "Multiply" });
            await a.CallAsync("Search.text.zero", "Search", new() { ["mode"] = "text", ["query"] = "ZzzNoSuchToken" });
            await a.CallAsync("Search.symbol.hit", "Search", new() { ["mode"] = "symbol", ["query"] = "Calculator" });
            await a.CallAsync("Search.symbol.miss", "Search", new() { ["mode"] = "symbol", ["query"] = "NoSuchType" });
            await a.CallAsync("LocateSymbol.hit", "LocateSymbol", new() { ["symbolName"] = "Greeter" });
            await a.CallAsync("LocateSymbol.miss", "LocateSymbol", new() { ["symbolName"] = "NoSuchType" });
            await a.CallAsync("ListAll", "ListAll", new());
            await a.CallAsync("SuggestTypePlacement", "SuggestTypePlacement", new() { ["projects"] = new[] { "Contoso.Core" } });
            await a.CallAsync("ReplaceSnippet.success", "ReplaceSnippet", new() { ["action"] = "apply", ["filePath"] = a.DocumentPath("Notes.cs"), ["oldContent"] = "public int Count = 1;", ["newContent"] = "public int Count = 2;" });
            await a.CallAsync("ReplaceSnippet.notFound", "ReplaceSnippet", new() { ["action"] = "apply", ["filePath"] = a.DocumentPath("Notes.cs"), ["oldContent"] = "public int Missing = 9;", ["newContent"] = "public int Count = 3;" });

            // An open scoped ledger tracking Greeter.cs refuses an edit of Calculator.cs.
            var ledger = (IScopedOperationLedger)a.Fake;
            bool opened = ledger.TryOpen(
                "GoldenProbe",
                [new CallSiteLedgerEntry { EntryId = "e1", FilePath = a.DocumentPath("Greeter.cs"), Line = 1, BrokenExpression = "x.Foo()", OldStaticType = "T", Status = CallSiteStatus.Ambiguous }],
                out string? rejection);
            Assert.That(opened, Is.True, "ledger open failed: " + rejection);
            await a.CallAsync("ReplaceSnippet.ledgerBlocked", "ReplaceSnippet", new() { ["action"] = "apply", ["filePath"] = calc, ["oldContent"] = "return a + b;", ["newContent"] = "return b + a;" });

            await a.CallAsync("ArgValidation.missingFilePath", "ReadFile", new());
            await a.CallAsync("ArgValidation.missingMode", "Search", new() { ["query"] = "x" });
            await a.CallAsync("Thrown.GoldenThrow", "GoldenThrow", new());
            await a.CallAsync("Thrown.RenderFactProbe", "RenderFactProbe", new());
            await a.CallAsync("GoldenHint", "GoldenHint", new());
            goldens.AddRange(CollectGoldens(a));
        }

        await using (var h = await WireGoldenRig.StartAsync("Halt", SmallFiles, fake => ((IUnrecoverableBreaker)fake).Trip("ReplaceSnippet", "chg-1", "probe diagnostic")))
        {
            await h.CallAsync("ReadFileAllowed", "ReadFile", new() { ["filePath"] = h.DocumentPath("Calculator.cs"), ["startLine"] = 1, ["endLine"] = 3 });
            await h.CallAsync("SearchRefused", "Search", new() { ["mode"] = "text", ["query"] = "Multiply" });
            await h.CallAsync("ReplaceSnippetRefused", "ReplaceSnippet", new() { ["action"] = "apply", ["filePath"] = h.DocumentPath("Notes.cs"), ["oldContent"] = "public int Count = 1;", ["newContent"] = "public int Count = 2;" });
            goldens.AddRange(CollectGoldens(h));
        }

        await using (var o = await WireGoldenRig.StartAsync("Orient", SmallFiles, orientationThreshold: 3))
        {
            for (int i = 0; i < 3; i++)
            {
                await o.CallAsync($"zeroSearch{i + 1}", "Search", new() { ["mode"] = "text", ["query"] = $"ZzzNoSuchToken{i}" });
            }

            await o.CallAsync("refusedSearch", "Search", new() { ["mode"] = "text", ["query"] = "Multiply" });
            await o.CallAsync("refusedGetMethodSource", "GetMethodSource", new() { ["filePath"] = o.DocumentPath("Calculator.cs"), ["methodName"] = "Add" });
            await o.CallAsync("allowedListAll", "ListAll", new());
            goldens.AddRange(CollectGoldens(o));
        }

        // The configuration halt reads the static StartupSettings.LastReport, so the rig is started inside the reset window.
        StartupSettings.ConfigureAll(["--golden-probe-unknown-flag"], Array.Empty<StartupSetting>(), SettingScope.Server | SettingScope.ServerStdio, true);
        try
        {
            await using var c = await WireGoldenRig.StartAsync("Config", SmallFiles);
            await c.CallAsync("SearchRefused", "Search", new() { ["mode"] = "text", ["query"] = "Multiply" });
            goldens.AddRange(CollectGoldens(c));
        }
        finally
        {
            StartupSettings.ConfigureAll([], Array.Empty<StartupSetting>(), SettingScope.Server | SettingScope.ServerStdio, true);
        }

        await using (var b = await WireGoldenRig.StartAsync("Big", [("BigClasses.cs", BigClassesSource())]))
        {
            string big = b.DocumentPath("BigClasses.cs");
            string paged = (await b.CallAsync("Paged.GetFileOutline", "GetFileOutline", new() { ["filePath"] = big })).Blocks[0];
            await b.CallAsync("Offloaded.SearchTextPublic", "Search", new() { ["mode"] = "text", ["query"] = "public void" });
            await b.CallAsync("Offloaded.ListAll", "ListAll", new());
            await b.CallAsync("Capped.SearchMethodKind", "Search", new() { ["mode"] = "method", ["query"] = "BigOneM", ["exactMatch"] = false });
            Match resultId = Regex.Match(paged, "\"resultId\":\"([0-9a-f]{32})\"");
            Assert.That(resultId.Success, Is.True, "the paged outline carries no resultId to page");
            await b.CallAsync("Paged.GetLargeResult.page2", "GetLargeResult", new() { ["resultId"] = resultId.Groups[1].Value, ["offset"] = 100 });
            goldens.AddRange(CollectGoldens(b));
        }

        // Echo on: the same response shape with toolCallId present. Halt has its own rig, as it cannot be undone in one.
        await using (var e = await WireGoldenRig.StartAsync("Echo", SmallFiles, echoOn: true))
        {
            await e.CallAsync("ReadFile.range", "ReadFile", new() { ["filePath"] = e.DocumentPath("Calculator.cs"), ["startLine"] = 5, ["endLine"] = 8 });
            await e.CallAsync("Thrown.GoldenThrow", "GoldenThrow", new());
            goldens.AddRange(CollectGoldens(e));
        }

        await using (var eh = await WireGoldenRig.StartAsync("Echo", SmallFiles, fake => ((IUnrecoverableBreaker)fake).Trip("ReplaceSnippet", "chg-1", "probe diagnostic"), echoOn: true))
        {
            await eh.CallAsync("Halt.SearchRefused", "Search", new() { ["mode"] = "text", ["query"] = "Multiply" });
            goldens.AddRange(CollectGoldens(eh));
        }

        return goldens;
    }

    private static IEnumerable<(string Name, string Text)> CollectGoldens(WireGoldenRig rig) =>
        rig.Captures.Select(capture => (capture.GoldenName, WireGoldenRig.Render(capture, rig.SolutionDir)));

    private static string BigClassesSource()
    {
        var sb = new StringBuilder("namespace Contoso.Core;\n\npublic class BigOne\n{\n");
        for (int i = 0; i < 250; i++)
        {
            sb.Append($"    public void BigOneM{i}() {{ }}\n");
        }

        sb.Append("}\n\npublic class BigTwo\n{\n");
        for (int i = 0; i < 250; i++)
        {
            sb.Append($"    public void BigTwoM{i}() {{ }}\n");
        }

        sb.Append("}\n");
        return sb.ToString();
    }
}
