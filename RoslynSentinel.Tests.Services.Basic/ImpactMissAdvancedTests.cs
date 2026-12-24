using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

// Not-found text of the ImpactAnalyzer lookups that moved onto the shared helpers (plan_not_found_error_orientation, Step 5e slice 2).
// AnalyzeImpactAsync is driven through InspectSymbol(aspect: blastRadius), the tool that reaches it: the file miss (candidate and no-candidate),
// the position miss (a snippet whose innermost node has no symbol: the file and line facts and a GetFileOutline option) and the metadata-symbol
// miss. The tool never writes, so the file text is compared before and after.
// GetDataFlowAsync, FindDerivedTypesAsync and FindImplementationsAsync (through the private FindSymbolRelationsAsync) are not called by any tool, so
// their tests are engine-direct: the file miss and the position miss of the line/column form.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class ImpactMissAdvancedTests
{
    private const string FileName = "Calc.cs";

    private const string AlienName = "Zzzqqq";

    private const string Fixture = """
        namespace Billing.Orders;

        public class OrderPricingCalculator
        {
            public int ComputeTotal(int rate, int tax) => rate + tax;

            public object Make() => new System.Text.StringBuilder();
        }
        """;

    private static void AssertFactsAndOptionsOnly(string message)
    {
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(message, Does.Not.Contain("not found."), "No bare 'not found.' sentence.");
    }

    // Runs one refused InspectSymbol(blastRadius) call: a NotFound error and the file untouched. Returns the error text.
    private static async Task<string> RunBlastRadiusMissAsync(string filePathRelative, string snippet, (string Name, string Source)? extraFile = null, string? outlineFileName = null)
    {
        using var workspace = extraFile is { } extra
            ? InMemoryWorkspace.Create((FileName, Fixture), (extra.Name, extra.Source))
            : InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var r = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Core.Navigation.SymbolNavigationService>(workspace.Manager).InspectSymbol(reason: "test message", filePath: workspace.PathOf(filePathRelative), contextSnippet: snippet, aspect: InspectSymbolAspect.blastRadius));
        Assert.That(r.IsError, Is.True, r.ErrorData?.Message);
        Assert.That(r.ErrorData?.ErrorCode.ToString(), Is.EqualTo(nameof(FailureCode.NotFound)), r.ErrorData?.Message);
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused lookup must not write the file.");
        if (outlineFileName is not null)
        {
            var hints = r.Facts.OfType<DeclarationNotFoundHint>().ToList();
            Assert.That(hints, Has.Count.EqualTo(1));
            Assert.That(hints[0].Key, Is.EqualTo(DeclarationNotFoundHintKey.NoSimilarName));
            Assert.That(hints[0].FilePath, Is.EqualTo(workspace.PathOf(outlineFileName)));
        }
        return r.ErrorData?.Message ?? string.Empty;
    }

    // ---- InspectSymbol(blastRadius): AnalyzeImpactAsync ----

    [Test]
    [Category("ImpactAnalyzer")]
    public async Task InspectSymbolBlastRadius_MisspeltFile_OffersTheNearFileAsync()
    {
        var message = await RunBlastRadiusMissAsync("Calcs.cs", "ComputeTotal");
        Assert.That(message, Does.Contain("was not found in the loaded solution"));
        Assert.That(message, Does.Contain("Did you mean one of these?"));
        Assert.That(message, Does.Contain("Calc.cs"));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("ImpactAnalyzer")]
    public async Task InspectSymbolBlastRadius_NoSimilarFile_StatesTheNoCandidateFactAsync()
    {
        var message = await RunBlastRadiusMissAsync(AlienName + ".cs", "ComputeTotal");
        Assert.That(message, Does.Contain("No file in the solution has a similar name."));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("ImpactAnalyzer")]
    public async Task InspectSymbolBlastRadius_SnippetOnNodeWithoutSymbol_StatesFileLineAndNodeAndOffersTheOutlineAsync()
    {
        var message = await RunBlastRadiusMissAsync("Usings.cs", "using", ("Usings.cs", "using System;\n"), outlineFileName: "Usings.cs");
        Assert.That(message, Does.Contain("at line 1 of"));
        Assert.That(message, Does.Contain("Usings.cs"));
        Assert.That(message, Does.Contain("innermost node (UsingDirectiveSyntax)"));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("ImpactAnalyzer")]
    public async Task InspectSymbolBlastRadius_SnippetOnLibraryConstructor_StatesTheSymbolIsNotDeclaredInTheSolutionAsync()
    {
        // One name only: the whole creation expression names System, Text and StringBuilder and is Ambiguous.
        var message = await RunBlastRadiusMissAsync(FileName, "StringBuilder()");
        Assert.That(message, Does.Contain("is not declared in this solution"));
        Assert.That(message, Does.Contain("metadata"));
        Assert.That(message, Does.Contain("System.Text.StringBuilder"), "The error names what the snippet resolved to.");
        AssertFactsAndOptionsOnly(message);
    }

    // An exception that is not a ToolException is not written for callers: the error carries its sanitised form only.
    [Test]
    [Category("ImpactAnalyzer")]
    [Category("MessageTextSubject")] // what the error string does and does not carry is the behaviour under test
    public async Task AnalyzeImpact_UnexpectedException_DoesNotLeakItsPathAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var service = new RoslynSentinel.Services.Core.Navigation.SymbolNavigationService(
            Support.Basic.TestTools.Create<SymbolNavigationEngine>(workspace.Manager),
            Support.Basic.TestEngines.ImpactAnalyzer(workspace.Manager, new ThrowingInformationLogger()),
            workspace.Manager,
            NullLogger<RoslynSentinel.Services.Core.Navigation.SymbolNavigationService>.Instance);

        // The engine no longer catches: the raw exception reaches the tool boundary, which is where the sanitised error is made.
        var result = await TestCall.Run(() => service.InspectSymbol(reason: "test message", workspace.PathOf(FileName), "ComputeTotal", InspectSymbolAspect.blastRadius));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Exception));
        Assert.That(result.ErrorData.Message, Does.Not.Contain(@"C:\secret"));
    }

    // An unexpected failure inside the analyzer is not a lookup miss, so InspectSymbol must not report NotFound.
    [Test]
    [Category("ImpactAnalyzer")]
    public async Task InspectSymbolBlastRadius_UnexpectedException_ReportsExceptionCodeAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var service = new RoslynSentinel.Services.Core.Navigation.SymbolNavigationService(
            Support.Basic.TestTools.Create<SymbolNavigationEngine>(workspace.Manager),
            Support.Basic.TestEngines.ImpactAnalyzer(workspace.Manager, new ThrowingInformationLogger()),
            workspace.Manager,
            NullLogger<RoslynSentinel.Services.Core.Navigation.SymbolNavigationService>.Instance);

        var result = await TestCall.Run(() => service.InspectSymbol(reason: "test message", workspace.PathOf(FileName), "ComputeTotal", InspectSymbolAspect.blastRadius));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Exception));
    }

    private sealed class ThrowingInformationLogger : Microsoft.Extensions.Logging.ILogger<ImpactAnalyzer>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == Microsoft.Extensions.Logging.LogLevel.Information)
            {
                throw new InvalidOperationException(@"Cannot open C:\secret\folder\internal.bin");
            }
        }
    }

    // A missing file is a document-kind not-found: the engine throws it with the kind the boundary records.
    [Test]
    [Category("ImpactAnalyzer")]
    public async Task AnalyzeImpact_MisspeltFile_ThrowsNotFoundAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var analyzer = Support.Basic.TestTools.Create<ImpactAnalyzer>(workspace.Manager);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await analyzer.AnalyzeImpactAsync(workspace.PathOf("Calcs.cs"), "ComputeTotal"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Document));
    }

    // ---- Engine-direct: no tool calls these three ----

    [Test]
    [Category("ImpactAnalyzer")]
    public async Task GetDataFlow_MisspeltFile_OffersTheNearFileAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var analyzer = Support.Basic.TestTools.Create<ImpactAnalyzer>(workspace.Manager);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await analyzer.GetDataFlowAsync(workspace.PathOf("Calcs.cs"), 5, 5, 5, 20));

        Assert.That(ex!.Message, Does.Contain("Did you mean one of these?"));
        Assert.That(ex.Message, Does.Contain("Calc.cs"));
        AssertFactsAndOptionsOnly(ex.Message);
    }

    [Test]
    [Category("ImpactAnalyzer")]
    public async Task FindDerivedTypes_NoSimilarFile_StatesTheNoCandidateFactAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var analyzer = Support.Basic.TestTools.Create<ImpactAnalyzer>(workspace.Manager);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await analyzer.FindDerivedTypesAsync(workspace.PathOf(AlienName + ".cs"), 3, 14));

        Assert.That(ex!.Message, Does.Contain("No file in the solution has a similar name."));
        Assert.That(ex.Message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(ex.Message);
    }

    [Test]
    [Category("ImpactAnalyzer")]
    public async Task FindImplementations_PositionWithoutSymbol_StatesFileAndPositionAndOffersTheOutlineAsync()
    {
        // A comment-only file has no declaration above the position, so the walk up from the token finds no symbol.
        using var workspace = InMemoryWorkspace.Create(("Empty.cs", "// nothing is declared here\n"));
        var analyzer = Support.Basic.TestTools.Create<ImpactAnalyzer>(workspace.Manager);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await analyzer.FindImplementationsAsync(workspace.PathOf("Empty.cs"), 1, 1));

        Assert.That(ex!.Message, Does.Contain("No symbol was found at line 1, column 1 of"));
        Assert.That(ex.Message, Does.Contain("Empty.cs"));
        Assert.That(ex.Facts.OfType<RoslynSentinel.Common.NotFound.DeclarationNotFoundHint>().Single().Key, Is.EqualTo(RoslynSentinel.Common.NotFound.DeclarationNotFoundHintKey.NoSimilarName));
        AssertFactsAndOptionsOnly(ex.Message);
    }
}
