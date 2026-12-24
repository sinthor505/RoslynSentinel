using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Basic;

// InspectSymbol's not-found returns record the missing-target kind on the error-policy side channel. A missing file records "document"
// through DocumentLookupResult.ToResultError. A snippet that does not resolve to a symbol records "symbol" on the info and blastRadius
// paths (blastRadius only when the analyzer reports ToolErrorCode.NotFound). The returned ResultError text is unchanged; the last test pins it.
[TestFixture]
public class ErrorPolicyInspectSymbolRouteTests
{
    // Line 2 is a comment that no test targets (a snippet on it resolves to the Widget class via its leading trivia).
    private const string Source = "namespace Sample;\n// marker comment\npublic class Widget\n{\n    public int Run() => 1;\n}\n";

    private FakeWorkspaceManager _fake;
    private SymbolNavigationService _symbols;
    private string _dir;

    [SetUp]
    public void Setup()
    {
        _dir = Path.Combine(Path.GetTempPath(), "ErrorPolicyInspectSymbolRoute_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _fake = FakeWorkspaceManager.ReadOnly();
        _symbols = new SymbolNavigationService(
            Support.Basic.TestTools.Create<SymbolNavigationEngine>(_fake),
            Support.Basic.TestTools.Create<ImpactAnalyzer>(_fake),
            _fake,
            NullLogger<SymbolNavigationService>.Instance);
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        _fake.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private void UseSolutionWithDocuments(params (string Path, string Text)[] docs) =>
        _fake.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(_dir, "TestProj.csproj"),
            docs.Select(d => (Path.GetFileName(d.Path), d.Text, d.Path)).ToArray()));

    private static OperationContext StartCall()
    {
        var ctx = new OperationContext(null, null, "InspectSymbol", null, 0);
        OperationContext.Set(ctx);
        return ctx;
    }

    [Test]
    public async Task InspectSymbol_MissingFile_RecordsFileKind()
    {
        var present = Path.Combine(_dir, "Widget.cs");
        var missing = Path.Combine(_dir, "Missing.cs");
        UseSolutionWithDocuments((present, Source));
        var ctx = StartCall();

        var result = await TestCall.Run(() => _symbols.InspectSymbol(
            reason: "test error policy missing file kind", missing, "public class Widget", InspectSymbolAspect.info));

        Assert.That(result.IsError, Is.True);
        Assert.That(ctx.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Document));
    }

    [Test]
    public async Task InspectSymbol_InfoSnippetNotInFile_RecordsTheThrownMissKind()
    {
        var path = Path.Combine(_dir, "Widget.cs");
        UseSolutionWithDocuments((path, Source));
        var ctx = StartCall();

        var result = await TestCall.Run(() => _symbols.InspectSymbol(
            reason: "test error policy info snippet not in file", path, "this snippet is not in the file", InspectSymbolAspect.info));

        // The throw comes from SnippetErrorFormatter.BuildNoMatch (RoslynSentinel.Common/SnippetMatching/SnippetErrorFormatter.cs), which
        // passes MissingTargetKinds.Snippet. ToolErrorMapper.ToResultError records it and ToolCallContext.RecordMissingTarget stores it.
        // The kind has no error-policy key (it is in MissingTargetKinds.UnmappedKinds).
        Assert.That(result.IsError, Is.True);
        Assert.That(ctx.MissingTargetKind, Is.EqualTo("snippet"));
    }

    [Test]
    public async Task InspectSymbol_InfoSnippetOnNonSymbolNode_RecordsSymbolKind()
    {
        var path = Path.Combine(_dir, "Widget.cs");
        UseSolutionWithDocuments((path, Source));
        var ctx = StartCall();

        // "=> 1" matches the arrow clause of Run, whose node has no declared or referenced symbol: GetSymbolInfoAsync returns an Error hover (branch b).
        var result = await TestCall.Run(() => _symbols.InspectSymbol(
            reason: "test error policy info snippet on arrow clause", path, "=> 1", InspectSymbolAspect.info));

        Assert.That(result.IsError, Is.True);
        Assert.That(ctx.MissingTargetKind, Is.EqualTo("symbol"));
    }

    [Test]
    public async Task InspectSymbol_BlastRadiusSymbolMiss_RecordsSymbolKind()
    {
        var path = Path.Combine(_dir, "Widget.cs");
        UseSolutionWithDocuments((path, Source));
        var ctx = StartCall();

        // "int" binds to the predefined type, which has no source declaration: AnalyzeImpactAsync returns ErrorCode NotFound (branch c, metadata path).
        var result = await TestCall.Run(() => _symbols.InspectSymbol(
            reason: "test error policy blast radius symbol miss", path, "int", InspectSymbolAspect.blastRadius));

        Assert.That(result.IsError, Is.True);
        Assert.That(ctx.MissingTargetKind, Is.EqualTo("symbol"));
    }

    [Test]
    public async Task InspectSymbol_MissingFile_ErrorTextIsUnchanged()
    {
        var present = Path.Combine(_dir, "Widget.cs");
        var missing = Path.Combine(_dir, "Missing.cs");
        UseSolutionWithDocuments((present, Source));
        StartCall();

        var result = await TestCall.Run(() => _symbols.InspectSymbol(
            reason: "test error policy missing file text", missing, "public class Widget", InspectSymbolAspect.info));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode.ToString(), Is.EqualTo(nameof(FailureCode.NotFound)));
        Assert.That(result.ErrorData?.Message, Does.Contain("Missing.cs"));
    }

    [Test]
    public async Task InspectSymbol_SnippetNoMatch_KeepsFacts()
    {
        // Sixty long lines: the closest window alone exceeds the message budget, so the candidate is shortened and the
        // typed facts carry CandidateTruncated (same trick as SnippetFactTests.TruncatedCandidate_Fact).
        var padding = new string('x', 200);
        var longLines = Enumerable.Range(0, 60).Select(i => $"    var value{i} = Compute(\"{padding}\");").ToArray();
        var fileLines = (string[])longLines.Clone();
        fileLines[30] = "    var value30 = Compute(\"changed in the file\");";
        var snippetLines = (string[])longLines.Clone();
        snippetLines[10] = "    var value10 = Compute(\"changed in the snippet\");";
        var path = Path.Combine(_dir, "Long.cs");
        UseSolutionWithDocuments((path, "public class C\n{\n    public void M()\n    {\n" + string.Join("\n", fileLines) + "\n    }\n}"));
        StartCall();

        var result = await TestCall.Run(() => _symbols.InspectSymbol(
            reason: "test error policy snippet miss keeps facts", path, string.Join("\n", snippetLines), InspectSymbolAspect.info));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.Facts.OfType<RoslynSentinel.Engines.Core.SnippetMatching.SnippetHint>().Select(h => h.Key),
            Does.Contain(RoslynSentinel.Engines.Core.SnippetMatching.SnippetHintKey.CandidateTruncated));
    }

    [Test]
    public async Task InfoMiss_And_BlastRadiusMiss_ThrowNotFound()
    {
        var path = Path.Combine(_dir, "Widget.cs");
        UseSolutionWithDocuments((path, Source));

        // The service throws instead of returning an error DTO. A snippet on no symbol (info) and a metadata symbol (blastRadius)
        // are kind symbol; a snippet that matches nothing in the file is kind snippet. All three carry the outline hint for the file.
        var info = await Assert.ThrowsAsync<NotFoundException>(async () => await _symbols.InspectSymbol(
            reason: "test error policy info miss throws", path, "=> 1", InspectSymbolAspect.info));
        var blastRadius = await Assert.ThrowsAsync<NotFoundException>(async () => await _symbols.InspectSymbol(
            reason: "test error policy blast radius miss throws", path, "int", InspectSymbolAspect.blastRadius));
        var snippet = await Assert.ThrowsAsync<NotFoundException>(async () => await _symbols.InspectSymbol(
            reason: "test error policy snippet miss throws", path, "this snippet is not in the file", InspectSymbolAspect.info));

        Assert.That(info.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(info.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Symbol));
        Assert.That(blastRadius.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(blastRadius.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Symbol));
        Assert.That(snippet.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(snippet.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Snippet));

        foreach (var ex in new[] { info, blastRadius, snippet })
        {
            var hints = ex.Facts.OfType<DeclarationNotFoundHint>().ToList();
            Assert.That(hints, Has.Count.EqualTo(1));
            Assert.That(hints[0].Key, Is.EqualTo(DeclarationNotFoundHintKey.NoSimilarName));
            Assert.That(hints[0].FilePath, Is.EqualTo(path));
        }
    }
}
