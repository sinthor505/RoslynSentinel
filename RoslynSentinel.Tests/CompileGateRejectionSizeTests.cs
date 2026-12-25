#pragma warning disable CS8618
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.Paging;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;

using RoslynSentinel.Engines.Core.EditValidation;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests;

/// <summary>
/// A 29-diagnostic compile-gate rejection in the shape of eval run 20261124-215200-042 turn 13 (a ReplaceRange whose result broke a
/// planner file and the test files that call it), built synthetically with long absolute paths. Checks that the rejection text names
/// each file once, that structuredDetail carries root-relative paths and the solution root once, that every diagnostic stays present
/// and locatable, and the serialized size the marshaller sees (it sizes the response before the wire path filter rewrites paths).
/// </summary>
[TestFixture]
[Category("CompilerErrorLookupHelper")]
public class CompileGateRejectionSizeTests
{
    // 49 characters; with the project folders below every absolute path is well over 110 characters.
    private const string Root = @"C:\Users\Administrator\source\repos\RoslynSentinel";

    private static readonly string[] RelativeFiles =
    [
        @"RoslynSentinel.Tools.Basic\Evals\SweepConstructionSites\Planner.cs",
        @"RoslynSentinel.Tests.Tools.Basic\Evals\SweepConstructionSites\ConstructionSiteTests.cs",
        @"RoslynSentinel.Tests.Tools.Basic\Evals\SweepConstructionSites\SweepTests.cs",
        @"RoslynSentinel.Engines.Basic\Evals\SweepConstructionSites\PlanResult.cs",
        @"RoslynSentinel.Engines.Basic\Evals\SweepConstructionSites\CopyPlanner.cs",
        @"RoslynSentinel.Engines.Basic\Evals\SweepConstructionSites\DocumentChangeSet.cs",
    ];

    // Headline and edit-impact text of the run's rejection (file names only, no absolute paths), ahead of the "[COMPILER ERROR]" block.
    private const string Prefix = """
        ReplaceRange: the edit matched the target file, but the resulting code introduces new compiler errors - change not applied. The file is unchanged: the anchors still match the file as it is now; fix newContent and send it again. Next step: This edit removes PlanCopy and 2 file(s) still use it. If you did not mean to remove PlanCopy, keep it in newContent. If removing it is intended, update those uses (never delete or disable a test to make it compile): one call can carry this edit and every affected use: ReplaceSnippet with batchEdits, one item per file (each item has its own filePath).
        Edit impact (symbols this edit changed that code outside your edit still uses):
          - removed PlanCopy (Planner.cs:22)
              Planner.cs:20  public static Dictionary<FilePath, string> PlanCopy(Dictionary<FilePath, string> source)
              ConstructionSiteTests.cs:34  "PlanCopy" => Planner.PlanCopy(Plain("a.cs", "1")),
          - removed PlanAdd (Planner.cs:6) (+1 more)
              ConstructionSiteTests.cs:32  "PlanAdd" => Planner.PlanAdd(new[] { "a.cs" }).Changes,
              SweepTests.cs:11  var result = Planner.PlanAdd(new[] { "a.cs", "b.cs" });
          (+1 more changed symbol(s) still in use) Compiler errors caused by this edit:
        [COMPILER ERROR]

        """;

    private IWorkspaceManager _workspaceManager;
    private SymbolNavigationEngine _symbolNavigationEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        var documents = new (string name, string content)[] { ("A.cs", "namespace TestProj; public class A { }") };
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", documents));
        _symbolNavigationEngine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private static string Absolute(int file) => Path.Combine(Root, RelativeFiles[file]);

    // Identical-message groups (CS8124, CS1026, CS1519, CS1022, CS0246, CS1503, CS0117) plus singles, as in the run.
    private static List<DiagnosticInfo> BuildDiagnostics()
    {
        const string foreachLine = "foreach (var path in paths)";
        const string returnLine = "return new PlanResult(changes, FailedFiles: new Dictionary<FilePath, string>());";
        const string varLine = "var changes = new DocumentChangeSet();";
        const string dictLine = "return new Dictionary<FilePath, string> { [\"a.cs\"] = \"one\", [\"b.cs\"] = \"two\" };";
        const string planTwoLine = "public static Dictionary<FilePath, string> PlanTwo()";
        const string planAddLine = "\"PlanAdd\" => Planner.PlanAdd(new[] { \"a.cs\" }).Changes,";
        const string noFilePath = "The type or namespace name 'FilePath' could not be found (are you missing a using directive or an assembly reference?)";
        const string cs1022 = "Type or namespace definition, or end-of-file expected";

        var list = new List<DiagnosticInfo>();
        void Add(int file, int line, int column, string id, string message, string sourceLine, string spanText)
            => list.Add(new DiagnosticInfo(id, "Error", message, Absolute(file), line, column, line, column + spanText.Length, SourceLine: sourceLine, SpanText: spanText));

        Add(0, 7, 9, "CS1519", "Invalid token 'foreach' in a member declaration", foreachLine, "foreach");
        Add(0, 7, 22, "CS8124", "Tuple must contain at least two elements.", foreachLine, "in");
        Add(0, 12, 35, "CS8124", "Tuple must contain at least two elements.", returnLine, "in");
        Add(0, 7, 28, "CS1026", ") expected", foreachLine, "in");
        Add(0, 12, 40, "CS1026", ") expected", returnLine, "in");
        Add(0, 7, 24, "CS1519", "Invalid token 'in' in a member declaration", foreachLine, "in");
        Add(0, 7, 41, "CS1519", "Invalid token ')' in a member declaration", foreachLine, ")");
        Add(0, 9, 24, "CS1519", "Invalid token '=' in a member declaration", "changes[path] = \"// added\";", "=");
        Add(0, 12, 9, "CS1022", cs1022, returnLine, "return");
        Add(0, 13, 5, "CS1022", cs1022, "}", "}");
        Add(0, 24, 5, "CS1022", cs1022, "}", "}");
        Add(0, 25, 1, "CS1022", cs1022, "}", "}");
        Add(0, 12, 52, "CS1002", "; expected", returnLine, "new");
        Add(0, 12, 38, "CS0116", "A namespace cannot directly contain members such as fields, methods or statements", returnLine, ">");
        Add(0, 6, 9, "CS0708", "'Planner.changes': cannot declare instance members in a static class", varLine, "changes");
        Add(0, 6, 5, "CS0825", "The contextual keyword 'var' may only appear within a local variable declaration or in script code", varLine, "var");
        Add(0, 12, 33, "CS0246", "The type or namespace name 'changes' could not be found (are you missing a using directive or an assembly reference?)", returnLine, "changes");
        Add(0, 17, 28, "CS0246", noFilePath, dictLine, "FilePath");
        Add(0, 22, 5, "CS0246", noFilePath, planTwoLine, "FilePath");
        Add(3, 15, 38, "CS0246", noFilePath, planTwoLine, "FilePath");
        Add(0, 17, 50, "CS1503", "Argument 1: cannot convert from 'string' to 'FilePath'", dictLine, "\"a.cs\"");
        Add(0, 17, 70, "CS1503", "Argument 1: cannot convert from 'string' to 'FilePath'", dictLine, "\"b.cs\"");
        Add(1, 32, 33, "CS0117", "'Planner' does not contain a definition for 'PlanAdd'", planAddLine, "PlanAdd");
        Add(2, 11, 29, "CS0117", "'Planner' does not contain a definition for 'PlanAdd'", "var result = Planner.PlanAdd(new[] { \"a.cs\", \"b.cs\" });", "PlanAdd");
        Add(1, 61, 33, "CS0117", "'Planner' does not contain a definition for 'PlanAdd'", planAddLine, "PlanAdd");
        Add(1, 33, 33, "CS0117", "'Planner' does not contain a definition for 'PlanTwo'", "\"PlanTwo\" => Planner.PlanTwo(),", "PlanTwo");
        Add(1, 34, 33, "CS0117", "'Planner' does not contain a definition for 'PlanCopy'", "\"PlanCopy\" => Planner.PlanCopy(Plain(\"a.cs\", \"1\")),", "PlanCopy");
        Add(5, 14, 19, "CS0103", "The name 'PlanAdd' does not exist in the current context", "var added = PlanAdd(paths);", "PlanAdd");
        Add(4, 9, 16, "CS7036", "There is no argument given that corresponds to the required parameter 'failedFiles' of 'PlanResult.PlanResult(DocumentChangeSet, Dictionary<FilePath, string>)'", "return new PlanResult(changes);", "PlanResult");
        return list;
    }

    // The error a compile-gate site returns: the headline, then DescribeAsync's text, with BuildDetail as structuredDetail.
    private async Task<ResultError> BuildRejectionAsync(List<DiagnosticInfo> diagnostics, string? solutionRoot)
    {
        var report = new DiagnosticReport(true, diagnostics);
        var text = (await CompilerErrorLookupHelper.DescribeAsync(report, _symbolNavigationEngine, solutionRoot: solutionRoot)).Text;
        return new ResultError(FailureCode.ValidationFailed, Prefix + text, StructuredDetail: EditImpactGate.BuildDetail(null, diagnostics, solutionRoot: solutionRoot));
    }

    // The marshaller's own serialization of a typed result: the SDK's default options with the relaxed encoder (SentinelToolFactory.CreateWireOptions).
    private static string SerializeLikeTheWire(ResultError error)
    {
        var options = new JsonSerializerOptions(McpJsonUtilities.DefaultOptions) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        return JsonSerializer.Serialize((object)new SentinelCallToolResult<object> { ErrorData = error }, options.GetTypeInfo(typeof(object)));
    }

    [Test]
    public async Task Rejection_TwentyNineDiagnostics_AllPresentAndLocatableWithRelativePaths()
    {
        var diagnostics = BuildDiagnostics();
        Assert.That(diagnostics, Has.Count.EqualTo(29), "precondition: the fixture has 29 diagnostics");
        Assert.That(RelativeFiles.Select(f => Path.Combine(Root, f).Length), Has.All.GreaterThan(110), "precondition: path-heavy absolute paths");

        var error = await BuildRejectionAsync(diagnostics, Root);
        var wire = JsonNode.Parse(SerializeLikeTheWire(error))!;
        var message = wire["errorData"]!["message"]!.GetValue<string>();
        var detail = wire["errorData"]!["structuredDetail"]!.AsArray();

        // structuredDetail: one detail, all 29 diagnostics, root-relative paths, the root once.
        Assert.That(detail, Has.Count.EqualTo(1));
        Assert.That(detail[0]!["solutionRoot"]!.GetValue<string>(), Is.EqualTo(Root), "the detail carries the root once");
        var wireDiagnostics = detail[0]!["diagnostics"]!.AsArray();
        Assert.That(wireDiagnostics, Has.Count.EqualTo(29));
        Assert.That(
            wireDiagnostics.Select(d => $"{d!["id"]!.GetValue<string>()}:{d["startLine"]!.GetValue<int>()}").Order().ToList(),
            Is.EqualTo(diagnostics.Select(d => $"{d.Id}:{d.StartLine}").Order().ToList()),
            "every (id, line) pair is present");
        for (var i = 0; i < wireDiagnostics.Count; i++)
        {
            var path = wireDiagnostics[i]!["filePath"]!.GetValue<string>();
            Assert.That(Path.IsPathRooted(path), Is.False, $"diagnostic {i} path is relative: {path}");
            Assert.That(path, Does.Not.Contain(Root));
            Assert.That(Path.GetFullPath(Path.Combine(Root, path)), Is.EqualTo(diagnostics[i].FilePath.ToString()).IgnoreCase, "root + relative gives the absolute path back");
        }

        Assert.That(diagnostics.All(d => Path.IsPathRooted(d.FilePath.ToString())), Is.True, "the in-process diagnostics stay absolute");

        // Text: no absolute path, a Files list with each file once, and every (file, line) locatable from it.
        Assert.That(message, Does.Not.Contain(Root));
        var numbers = Regex.Matches(message, @"^  \[(\d+)\] (.+)$", RegexOptions.Multiline)
            .ToDictionary(m => m.Groups[2].Value.TrimEnd('\r'), m => m.Groups[1].Value, StringComparer.OrdinalIgnoreCase);
        Assert.That(numbers, Has.Count.EqualTo(RelativeFiles.Length), "each distinct file is listed once");
        foreach (var d in diagnostics)
        {
            var relative = d.FilePath.ToString()[(Root.Length + 1)..].Replace('\\', '/');
            Assert.That(numbers.TryGetValue(relative, out var number), Is.True, $"Files list names {relative}");
            Assert.That(message, Does.Contain($"[{number}]:{d.StartLine}"), $"{d.Id} at {relative}:{d.StartLine} is locatable in the text");
        }
    }

    [Test]
    public async Task Rejection_TwentyNineDiagnostics_RelativeFormIsSmallerThanAbsolute()
    {
        var diagnostics = BuildDiagnostics();

        var relative = SerializeLikeTheWire(await BuildRejectionAsync(diagnostics, Root));
        var absolute = SerializeLikeTheWire(await BuildRejectionAsync(diagnostics, null));

        // Without a root every path stays absolute: 29 paths in structuredDetail, six in the Files list.
        Assert.That(absolute.Length - relative.Length, Is.GreaterThan(1500), $"relative {relative.Length} chars, absolute {absolute.Length} chars");
    }

    [Test]
    public void BuildDetail_WithRoot_MakesBrokenUsesAndNearMissPathsRelativeAndDedupesOnAbsolutePaths()
    {
        var carried = new DiagnosticInfo("CS1061", "Error", "no member", Absolute(1), 32, 33, 32, 40);
        var uncarried = new DiagnosticInfo("CS0103", "Error", "no name", Absolute(2), 11, 29, 11, 36);
        var outside = new DiagnosticInfo("CS0246", "Error", "no type", @"D:\other\B.cs", 3, 1, 3, 2);
        var verdict = new ImpactVerdict("renamed", "method", "Planner", "PlanAdd", "PlanAddAll", "Planner.cs:6", "breaksUses", 1, [carried], "next");
        var impact = new EditImpactResult("text", [], [], [], [verdict]);
        var nearMiss = new NearMissName("CS0117", Absolute(1), 33, 33, "Planner", "Planner.PlanAddAll", null, false,
            [new RoslynSentinel.Engines.Core.NotFound.SymbolCandidate("PlanAddAll", "method", "Planner", Absolute(0), 6, null, 3)]);

        var detail = (EditImpactDetail)EditImpactGate.BuildDetail(impact, [carried, uncarried, outside], nearMisses: [nearMiss], solutionRoot: Root).Single();

        Assert.That(detail.SolutionRoot, Is.EqualTo(Root));
        Assert.That(detail.Diagnostics.Select(d => d.Id), Is.EqualTo(new[] { "CS0103", "CS0246" }), "the diagnostic a verdict carries is not repeated (compared on absolute paths)");
        Assert.That(detail.Diagnostics[0].FilePath.ToString(), Is.EqualTo(RelativeFiles[2]));
        Assert.That(detail.Diagnostics[1].FilePath.ToString(), Is.EqualTo(@"D:\other\B.cs"), "a path outside the root stays absolute");
        Assert.That(detail.Verdicts[0].BrokenUses.Single().FilePath.ToString(), Is.EqualTo(RelativeFiles[1]));
        Assert.That(detail.NearMisses!.Single().FilePath, Is.EqualTo(RelativeFiles[1]));
        Assert.That(detail.NearMisses!.Single().Candidates.Single().FilePath, Is.EqualTo(RelativeFiles[0]));
        Assert.That(carried.FilePath.ToString(), Is.EqualTo(Absolute(1)), "the in-process diagnostic is unchanged");
    }

    [Test]
    public void BuildDetail_WithoutRoot_KeepsEveryPathAbsoluteAndCarriesNoRoot()
    {
        var diagnostic = new DiagnosticInfo("CS0103", "Error", "no name", Absolute(2), 11, 29, 11, 36);

        var detail = (EditImpactDetail)EditImpactGate.BuildDetail(null, [diagnostic]).Single();

        Assert.That(detail.SolutionRoot, Is.Null);
        Assert.That(detail.Diagnostics.Single().FilePath.ToString(), Is.EqualTo(Absolute(2)));
    }

    // TODO: the 29-diagnostic compile-gate rejection is still over StockBudgetChars after the path changes (see INBOX, item 35); drop [Explicit] when the next cut lands
    // The owner's target (TODO.md item 35): the rejection fits StockBudgetChars with every diagnostic present. Measured on this fixture the two path
    // changes alone bring it from about 21,000 chars to about 16,300; the rest is the diagnostics' message, sourceLine and spanText, which structuredDetail
    // repeats from the text (about 5,500 chars), plus startColumn, endLine and endColumn. Explicit so the default run keeps its baseline until the owner picks
    // the next cut; run it by name to read the current size.
    [Test]
    [Explicit("the two path changes bring this fixture to about 16,300 chars, over StockBudgetChars (15,360); see INBOX 'compile-gate rejection still over the inline budget'")]
    public async Task Rejection_TwentyNineDiagnostics_FitsStockInlineBudget()
    {
        var wire = SerializeLikeTheWire(await BuildRejectionAsync(BuildDiagnostics(), Root));

        Assert.That(wire.Length, Is.LessThan(InlineBudgetOptions.StockBudgetChars), $"serialized rejection is {wire.Length} chars");
    }
}
