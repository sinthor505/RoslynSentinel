using System.Text;
using System.Text.RegularExpressions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Envelope;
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
        "Stale.ArgValidation",
        "Stale.latch1",
        "Stale.latch2",
        "Stale.latch3",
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
        "A.ReadFile.alias",
        "Halt.ReadFileAllowed",
        "Halt.SearchRefused",
        "Halt.ReplaceSnippetRefused",
        "Halt.ArgValidation",
        "Halt.latchSearch1",
        "Halt.latchSearch2",
        "Halt.latchSearch3",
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
        "Latch.miss1",
        "Latch.miss2",
        "Latch.miss3",
        "ErrorPolicy.ReadFile.miss",
        "Both.ReadFile",
        "Mutation.ReadFile",
        "ExternalDrift.ReadFile",
        "Fresh.ReadFile",
        "Offload.Search.offloaded",
        "Omit.GoldenOversize",
        "Omit.GetLargeResult.path",
    ];

    /// <summary>The single-data wire shape goldens: the GoldenNames captures that SingleData_Responses_MatchTheGoldens keeps, with a Shape. prefix.</summary>
    private static readonly string[] ShapedGoldenNames =
    [
        "Shape.A.ReadFile.range",
        "Shape.A.ReadFile.miss",
        "Shape.A.ReplaceSnippet.ledgerBlocked",
        "Shape.A.Thrown.GoldenThrow",
        "Shape.Halt.SearchRefused",
        "Shape.Big.Paged.GetLargeResult.page2",
        "Shape.Offload.Search.offloaded",
        "Shape.Omit.GoldenOversize",
        "Shape.Omit.GetLargeResult.path",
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

        CompareOrUpdateGoldens(goldens);
    }

    [Test]
    public async Task SingleData_Responses_MatchTheGoldens()
    {
        Assert.That(ErrorPolicyOptions.Mode, Is.EqualTo(ErrorPolicyMode.Off));
        Assert.That(WirePathOptions.Enabled, Is.True);
        Assert.That(NearMissRecorder.IsActive, Is.False);

        var goldens = await RunRigsAsync(WireShapeKind.SingleData);
        var shaped = goldens
            .Where(g => ShapedGoldenNames.Contains("Shape." + g.Name))
            .Select(g => (Name: "Shape." + g.Name, g.Text))
            .ToList();
        Assert.That(shaped.Select(g => g.Name), Is.EqualTo(ShapedGoldenNames));

        CompareOrUpdateGoldens(shaped);
    }

    private static void CompareOrUpdateGoldens(List<(string Name, string Text)> goldens)
    {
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

        Assert.That(files, Is.EquivalentTo(GoldenNames.Concat(ShapedGoldenNames)));
    }

    private static string GoldenFolder() =>
        Path.Combine(RepoRootLocator.Find(AppContext.BaseDirectory), "RoslynSentinel.Tests.Server", "Resources", "Golden", "wire");

    private static async Task<List<(string Name, string Text)>> RunRigsAsync(WireShapeKind? wireShape = null)
    {
        var goldens = new List<(string Name, string Text)>();

        await using (var stale = await WireGoldenRig.StartAsync(
                         "Stale",
                         SmallFiles,
                         fake => fake.ReloadFailure = StaleReloadFailure(), wireShape: wireShape))
        {
            await stale.CallAsync("ReadFile", "ReadFile", new() { ["filePath"] = stale.DocumentPath("Calculator.cs"), ["startLine"] = 1, ["endLine"] = 3 });
            await stale.CallAsync("SearchHit", "Search", new() { ["mode"] = "text", ["query"] = "Multiply" });
            await stale.CallAsync("GetMethodSourceMiss", "GetMethodSource", new() { ["filePath"] = stale.DocumentPath("Calculator.cs"), ["methodName"] = "Nope" });
            await stale.CallAsync("ArgValidation", "ReadFile", new());
            LoopLatchOptions.Configure(["--loop-latch"]);
            try
            {
                for (int i = 1; i <= 3; i++)
                {
                    await stale.CallAsync($"latch{i}", "GetMethodSource", new() { ["filePath"] = stale.DocumentPath("Calculator.cs"), ["methodName"] = "Nope" });
                }
            }
            finally
            {
                LoopLatchOptions.Configure([]);
            }

            goldens.AddRange(CollectGoldens(stale));
        }

        // Real tools on a small solution, then the ledger gate, argument validation and the thrown and hint tools.
        await using (var a = await WireGoldenRig.StartAsync("A", SmallFiles, wireShape: wireShape))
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
            await a.CallAsync("ReadFile.alias", "ReadFile", new() { ["file_path"] = calc });
            goldens.AddRange(CollectGoldens(a));
        }

        await using (var h = await WireGoldenRig.StartAsync("Halt", SmallFiles, fake => fake.Breakers.Unrecoverable.Trip("ReplaceSnippet", "chg-1", "probe diagnostic"), wireShape: wireShape))
        {
            await h.CallAsync("ReadFileAllowed", "ReadFile", new() { ["filePath"] = h.DocumentPath("Calculator.cs"), ["startLine"] = 1, ["endLine"] = 3 });
            await h.CallAsync("SearchRefused", "Search", new() { ["mode"] = "text", ["query"] = "Multiply" });
            await h.CallAsync("ReplaceSnippetRefused", "ReplaceSnippet", new() { ["action"] = "apply", ["filePath"] = h.DocumentPath("Notes.cs"), ["oldContent"] = "public int Count = 1;", ["newContent"] = "public int Count = 2;" });
            await h.CallAsync("ArgValidation", "ReadFile", new());
            LoopLatchOptions.Configure(["--loop-latch"]);
            try
            {
                for (int i = 1; i <= 3; i++)
                {
                    await h.CallAsync($"latchSearch{i}", "Search", new() { ["mode"] = "text", ["query"] = "Multiply" });
                }
            }
            finally
            {
                LoopLatchOptions.Configure([]);
            }

            goldens.AddRange(CollectGoldens(h));
        }

        await using (var o = await WireGoldenRig.StartAsync("Orient", SmallFiles, orientationThreshold: 3, wireShape: wireShape))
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
            await using var c = await WireGoldenRig.StartAsync("Config", SmallFiles, wireShape: wireShape);
            await c.CallAsync("SearchRefused", "Search", new() { ["mode"] = "text", ["query"] = "Multiply" });
            goldens.AddRange(CollectGoldens(c));
        }
        finally
        {
            StartupSettings.ConfigureAll([], Array.Empty<StartupSetting>(), SettingScope.Server | SettingScope.ServerStdio, true);
        }

        await using (var b = await WireGoldenRig.StartAsync("Big", [("BigClasses.cs", BigClassesSource())], wireShape: wireShape))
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
        await using (var e = await WireGoldenRig.StartAsync("Echo", SmallFiles, echoOn: true, wireShape: wireShape))
        {
            await e.CallAsync("ReadFile.range", "ReadFile", new() { ["filePath"] = e.DocumentPath("Calculator.cs"), ["startLine"] = 5, ["endLine"] = 8 });
            await e.CallAsync("Thrown.GoldenThrow", "GoldenThrow", new());
            goldens.AddRange(CollectGoldens(e));
        }

        await using (var eh = await WireGoldenRig.StartAsync("Echo", SmallFiles, fake => fake.Breakers.Unrecoverable.Trip("ReplaceSnippet", "chg-1", "probe diagnostic"), echoOn: true, wireShape: wireShape))
        {
            await eh.CallAsync("Halt.SearchRefused", "Search", new() { ["mode"] = "text", ["query"] = "Multiply" });
            goldens.AddRange(CollectGoldens(eh));
        }

        // Latch on a fresh rig: ReadFile misses until the third call is refused.
        LoopLatchOptions.Configure(["--loop-latch"]);
        try
        {
            await using var latch = await WireGoldenRig.StartAsync("Latch", SmallFiles, wireShape: wireShape);
            for (int i = 1; i <= 3; i++)
            {
                await latch.CallAsync($"miss{i}", "ReadFile", new() { ["filePath"] = latch.DocumentPath("NoSuch.cs") });
            }

            goldens.AddRange(CollectGoldens(latch));
        }
        finally
        {
            LoopLatchOptions.Configure([]);
        }

        // Pointer mode registers its filter at rig start, so the mode is set before StartAsync.
        ErrorPolicyOptions.Configure(["--error-policy-mode=pointer"]);
        try
        {
            await using (var ep = await WireGoldenRig.StartAsync("ErrorPolicy", SmallFiles, wireShape: wireShape))
            {
                await ep.CallAsync("ReadFile.miss", "ReadFile", new() { ["filePath"] = ep.DocumentPath("NoSuch.cs") });
                goldens.AddRange(CollectGoldens(ep));
            }
        }
        finally
        {
            ErrorPolicyOptions.Configure([]);
        }

        await using (var both = await WireGoldenRig.StartAsync("Both", SmallFiles, fake =>
                         {
                             fake.ReloadFailure = StaleReloadFailure();
                             fake.Breakers.Unrecoverable.Trip("ReplaceSnippet", "chg-1", "probe diagnostic");
                         }, wireShape: wireShape))
        {
            await ReadCalculatorHeadAsync(both, "ReadFile");
            goldens.AddRange(CollectGoldens(both));
        }

        await using (var mutation = await WireGoldenRig.StartAsync("Mutation", SmallFiles, fake => fake.Breakers.Manual.RecordBatchOutcome(0, 21, 0, 0), wireShape: wireShape))
        {
            await ReadCalculatorHeadAsync(mutation, "ReadFile");
            goldens.AddRange(CollectGoldens(mutation));
        }

        await using (var drift = await WireGoldenRig.StartAsync("ExternalDrift", SmallFiles, fake => fake.SessionHalted = true, wireShape: wireShape))
        {
            await ReadCalculatorHeadAsync(drift, "ReadFile");
            goldens.AddRange(CollectGoldens(drift));
        }

        await using (var fresh = await WireGoldenRig.StartAsync("Fresh", SmallFiles, echoOn: true, wireShape: wireShape))
        {
            Program.isFreshStartup = true;
            await ReadCalculatorHeadAsync(fresh, "ReadFile");
            goldens.AddRange(CollectGoldens(fresh));
        }

        // Offload pointer: with the marshaller off, the oversize body reaches the offload backstop, which stores it and
        // returns the pointer (offloaded:true). The mode is restored before the rig is disposed.
        Environment.SetEnvironmentVariable(ResultMarshallerOptions.EnvVarName, "off");
        try
        {
            await using var off = await WireGoldenRig.StartAsync("Offload", [("BigClasses.cs", BigClassesSource())], wireShape: wireShape);
            await off.CallAsync("Search.offloaded", "Search", new() { ["mode"] = "text", ["query"] = "public void" });
            goldens.AddRange(CollectGoldens(off));
        }
        finally
        {
            Environment.SetEnvironmentVariable(ResultMarshallerOptions.EnvVarName, "on");
        }

        // Oversize body on the fit path (marshaller on): the dictionary is cut and listed in largeResult.omitted[]. A path-based
        // GetLargeResult then pages the cut part, taking the resultId and the omitted[].path from the first response.
        await using (var om = await WireGoldenRig.StartAsync("Omit", SmallFiles, wireShape: wireShape))
        {
            string cut = (await om.CallAsync("GoldenOversize", "GoldenOversize", new())).Blocks[0];
            Match cutResultId = Regex.Match(cut, "\"resultId\":\"([0-9a-f]{32})\"");
            Assert.That(cutResultId.Success, Is.True, "the cut body carries no resultId to page");
            Match cutPath = Regex.Match(cut, "\"omitted\":\\[\\{\"path\":\"([^\"]+)\"");
            Assert.That(cutPath.Success, Is.True, "the cut body lists no omitted[] path");
            await om.CallAsync("GetLargeResult.path", "GetLargeResult", new() { ["resultId"] = cutResultId.Groups[1].Value, ["path"] = cutPath.Groups[1].Value });
            goldens.AddRange(CollectGoldens(om));
        }

        return goldens;
    }

    private static WorkspaceReloadFailure StaleReloadFailure() => new WorkspaceReloadFailure(
        WorkspaceReloadTriggerKind.SolutionFileChange,
        "Golden.sln",
        new DateTime(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc),
        1,
        true,
        "probe cause");

    private static async Task ReadCalculatorHeadAsync(WireGoldenRig rig, string caseName)
    {
        await rig.CallAsync(caseName, "ReadFile", new() { ["filePath"] = rig.DocumentPath("Calculator.cs"), ["startLine"] = 1, ["endLine"] = 3 });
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
